using System.Globalization;
using System.Text.Json.Nodes;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;

namespace SimEngine.Game.Packs;

/// <summary>The contents of <c>countries/&lt;tag&gt;.json</c>.</summary>
internal sealed record CountrySpec(string Name, uint Capital, long? TreasuryE2 = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? GuardSettlement = null);

/// <summary>One entry of <c>bodies/&lt;id&gt;/provinces.json</c>, which lists every province of the map.</summary>
internal sealed record ProvinceSpec(long Population);

/// <summary>The contents of <c>rules.json</c>. Core sets all but the start date, which the playable pack sets.</summary>
internal sealed record GameRules(DateOnly StartDate, int AnnualGrowthRateE6, int MonthlyProductionE2, long InitialTreasuryE2);

/// <summary>
/// The combined result of a stack of packs. Events, materials and labels have their own rules and are not here.
/// The map itself is only read and checked when a game loads.
/// </summary>
internal sealed record PackContent(GameRules Rules, UniverseFiles Universe,
    SortedDictionary<string, CountrySpec> Countries, SortedDictionary<uint, string> Owners,
    SortedDictionary<uint, ProvinceSpec> Provinces)
{
    /// <summary>Provinces that a pack defined and a higher one took away. Lower packs may still mention them.</summary>
    public required IReadOnlySet<uint> RemovedProvinces { get; init; }
    public required MapLayers Layers { get; init; }
    public required RoadDefinitions Infrastructure { get; init; }
    public required IReadOnlyDictionary<string, SettlementType> SettlementTypes { get; init; }
    public required IReadOnlyDictionary<string, GroundUnitType> UnitTypes { get; init; }

    /// <summary>The simulated weather of the home body, or null if it is not offered.</summary>
    public SimulatedWeatherFiles? SimulatedWeather { get; init; }
    /// <summary>Every <c>climate/regional/normals.json</c> of the home body, lowest pack first.</summary>
    public IReadOnlyList<string> NormalFiles { get; init; } = [];
    /// <summary>From <c>climate/regional/climateZones.json</c>. Where the areas of two overlap, the last one wins.</summary>
    public OrderedDictionary<string, ClimateZone> ClimateZones { get; init; } = [];
    /// <summary>From <c>climate/regional/layers.json</c>.</summary>
    public OrderedDictionary<string, WeatherLayer> WeatherLayers { get; init; } = [];

    private static readonly string[] KnownFiles = ["pack.json", "universe.json", "rules.json", "ownership.json"];
    private static readonly string[] KnownFolders = ["bodies", "countries", "events", "infrastructure", "localization", "settlements", "units"];

    public static PackContent Load(IReadOnlyList<InstalledPack> stack)
    {
        var rules = new LayeredRecord();
        var universe = new LayeredRecord();
        var bodies = new SortedDictionary<string, LayeredRecord>(StringComparer.Ordinal);
        var countries = new SortedDictionary<string, LayeredRecord>(StringComparer.Ordinal);
        var knownTags = new HashSet<string>(StringComparer.Ordinal);
        var owners = new SortedDictionary<uint, (string Tag, string File)>();
        var provinces = new SortedDictionary<string, SortedDictionary<uint, LayeredRecord>>(StringComparer.Ordinal); // by body
        var climates = new SortedDictionary<string, ClimateLayers>(StringComparer.Ordinal); // by body
        var overlays = new Dictionary<string, MapLayers>(StringComparer.Ordinal);
        var settlementTypes = new LayeredRecord();
        var unitTypes = new LayeredRecord();
        // The pack that added each province, and the last file to mention it.
        var knownProvinces = new Dictionary<uint, (string Pack, string File)>();
        foreach (var pack in stack)
        {
            CheckNames(pack.Root);
            var manifest = Path.Combine(pack.Root, "pack.json");
            foreach (var kind in pack.Manifest.Clear ?? [])
            {
                if (kind is not ("countries" or "ownership" or "universe"))
                    throw new InvalidDataException($"{manifest}: cannot clear '{kind}'. Use countries, ownership or universe.");
                if (kind == "universe")
                {
                    universe = new LayeredRecord();
                    bodies.Clear();
                    provinces.Clear();
                    climates.Clear();
                    overlays.Clear();
                    knownProvinces.Clear();
                    owners.Clear();
                    continue;
                }
                owners.Clear();
                if (kind == "countries") countries.Clear();
            }
            foreach (var tag in pack.Manifest.Disable?.Countries ?? [])
            {
                if (!knownTags.Contains(tag))
                    throw new InvalidDataException($"{manifest}: cannot disable unknown country '{tag}'.");
                countries.Remove(tag);
                foreach (var province in owners.Where(o => o.Value.Tag == tag).Select(o => o.Key).ToArray())
                    owners.Remove(province);
            }

            MergeFile(rules, "rules.json");
            MergeFile(settlementTypes, Path.Combine("settlements", "types.json"));
            MergeFile(unitTypes, Path.Combine("units", "types.json"));
            if (Optional("universe.json") is { } universeFile)
            {
                var changes = LayeredRecord.ReadObject(universeFile);
                AddBodies(universe, changes, universeFile);
                universe.Merge(changes, universeFile);
            }
            foreach (var folder in PackFiles.Directories(Path.Combine(pack.Root, "bodies")))
            {
                if (PackFiles.IsEmpty(folder)) continue;
                var file = Path.Combine(folder, "body.json");
                var list = Path.Combine(folder, "provinces.json");
                var climate = Path.Combine(folder, "climate");
                var hasClimate = Directory.Exists(climate) && !PackFiles.IsEmpty(climate);
                var id = PackFiles.Identifier(Path.GetFileName(folder));
                var changes = File.Exists(file) ? LayeredRecord.ReadObject(file) : new JsonObject();
                if (!overlays.TryGetValue(id, out var maps))
                    overlays.Add(id, maps = new MapLayers());
                maps.Merge(folder, changes);
                if (!File.Exists(file) && (!bodies.ContainsKey(id) || changes.Count == 0 && !File.Exists(list) && !hasClimate))
                    throw new InvalidDataException($"{folder}: body.json is missing.");
                if (!bodies.TryGetValue(id, out var body)) bodies.Add(id, body = new LayeredRecord());
                if (File.Exists(file) || changes.Count > 0) body.Merge(changes, file);
                climates.TryGetValue(id, out var layers);
                if (changes.ContainsKey("climate")) layers?.ReplaceGrid();
                if (hasClimate)
                {
                    if (layers == null) climates.Add(id, layers = new ClimateLayers());
                    layers.Merge(climate);
                }
                if (File.Exists(list)) MergeProvinces(id, list, pack.Id);
            }
            foreach (var file in PackFiles.Json(Path.Combine(pack.Root, "countries")))
            {
                var tag = Path.GetFileNameWithoutExtension(file);
                if (knownTags.FirstOrDefault(t => t != tag && t.Equals(tag, StringComparison.OrdinalIgnoreCase)) is { } similar)
                    throw new InvalidDataException($"{file}: differs from country '{similar}' only in upper and lower case.");
                Merge(countries, tag, file);
                knownTags.Add(tag);
            }
            if (Optional("ownership.json") is { } ownership) MergeOwners(ownership);

            string? Optional(string name) => Path.Combine(pack.Root, name) is var path && File.Exists(path) ? path : null;

            void MergeFile(LayeredRecord record, string name)
            {
                if (Optional(name) is { } file) record.Merge(LayeredRecord.ReadObject(file), file);
            }
        }

        var files = BuildUniverse(universe, bodies);
        var home = files.Universe.Home;
        if (provinces.Keys.FirstOrDefault(id => id != home && files.Bodies.ContainsKey(id)) is { } unmapped)
            throw new InvalidDataException($"{bodies[unmapped].FileOf(null)}: only the home body can have provinces.json so far.");
        var listed = provinces.GetValueOrDefault(home) ?? [];
        if (listed.Count == 0)
            throw new InvalidDataException($"{bodies[home].FileOf("provinces")}: provinces.json beside it must list the provinces of the map.");
        // An owner from a lower pack goes with its province. A misspelled one is an error.
        var removed = knownProvinces.Keys.Where(id => !listed.ContainsKey(id)).ToHashSet();
        foreach (var id in removed) owners.Remove(id);
        files.Bodies[home] = files.Bodies[home] with { Gateway = files.Bodies[home].Gateway ?? listed.Keys.First() };

        var result = new PackContent(rules.Build(LayerJson.Default.GameRules), files,
            new(countries.ToDictionary(c => c.Key, c => c.Value.Build(LayerJson.Default.CountrySpec)), StringComparer.Ordinal),
            new(owners.ToDictionary(o => o.Key, o => o.Value.Tag)),
            new(listed.ToDictionary(p => p.Key, p => p.Value.Build(LayerJson.Default.ProvinceSpec))))
        {
            RemovedProvinces = removed,
            Layers = overlays[home],
            Infrastructure = RoadDefinitions.Load(stack),
            SettlementTypes = SettlementType.Build(settlementTypes),
            UnitTypes = files.Bodies[home].GroundUnits ? GroundUnitType.Build(unitTypes) : new Dictionary<string, GroundUnitType>(),
            ClimateZones = climates.GetValueOrDefault(home)?.BuildZones() ?? [],
            WeatherLayers = climates.GetValueOrDefault(home)?.BuildLayers() ?? [],
            NormalFiles = climates.GetValueOrDefault(home)?.Normals ?? [],
            SimulatedWeather = !files.Bodies[home].SimulatedWeather ? null :
                climates.TryGetValue(home, out var weather) ? weather.Build(files.Bodies[home]) : throw Invalid(bodies[home], "simulatedWeather", "needs a folder climate."),
        };
        foreach (var (id, province) in result.Provinces)
            if (province.Population < 0) throw Invalid(listed[id], "population", $"of {id} must not be negative.");
        if (files.Bodies[home].Gateway is { } gateway && !listed.ContainsKey(gateway))
            throw Invalid(bodies[home], "gateway", $"{gateway} {Missing(gateway)}");
        if (result.Rules.MonthlyProductionE2 < 0) throw Invalid(rules, "monthlyProductionE2", "must not be negative.");
        if (result.Rules.AnnualGrowthRateE6 < -1_000_000) throw Invalid(rules, "annualGrowthRateE6", "must be at least -1000000.");
        foreach (var (province, (tag, file)) in owners)
            if (!listed.ContainsKey(province))
                throw new InvalidDataException($"{file}: unknown province {province}.");
            else if (!countries.ContainsKey(tag))
                throw new InvalidDataException($"{file}: province {province} belongs to unknown country '{tag}'.");
        foreach (var (tag, country) in result.Countries)
        {
            if (string.IsNullOrWhiteSpace(country.Name)) throw Invalid(countries[tag], "name", "must not be empty.");
            if (!listed.ContainsKey(country.Capital)) throw Invalid(countries[tag], "capital", $"{country.Capital} {Missing(country.Capital)}");
            if (result.Owners.GetValueOrDefault(country.Capital) != tag)
                throw Invalid(countries[tag], "capital", $"{country.Capital} is not owned by {tag}" +
                    (owners.TryGetValue(country.Capital, out var other) ? $", but by {other.Tag} in {other.File}." : "."));
        }
        return result;

        string Missing(uint province) => knownProvinces.TryGetValue(province, out var known)
            ? $"was removed by {known.File}." : "is not a province of the home body.";

        void MergeProvinces(string body, string file, string pack)
        {
            if (!provinces.TryGetValue(body, out var records))
                provinces.Add(body, records = new SortedDictionary<uint, LayeredRecord>());
            foreach (var (key, value) in LayeredRecord.ReadObject(file))
            {
                var id = ProvinceId(key, file);
                var isKnown = knownProvinces.TryGetValue(id, out var known);
                switch (value)
                {
                    case null when isKnown:
                        records.Remove(id);
                        knownProvinces[id] = (known.Pack, file);
                        break;
                    case JsonObject fields:
                        if (isKnown && !BuildsOn(pack, known.Pack))
                            throw new InvalidDataException($"{file}: province ID {id} is already used by the pack '{known.Pack}'. " +
                                $"Use another ID, or list '{known.Pack}' in requires or targets to change its province.");
                        if (!records.TryGetValue(id, out var record)) records.Add(id, record = new LayeredRecord());
                        record.Merge(fields, file);
                        knownProvinces[id] = (isKnown ? known.Pack : pack, file);
                        break;
                    default:
                        throw new InvalidDataException($"{file}: province {id} " + (value == null
                            ? "is null, but no pack below has this province." : "needs an object such as { \"population\": 1000 }."));
                }
            }
        }

        // Changing a province on purpose is fine. Two packs that do not know of each other adding the same ID is not.
        bool BuildsOn(string pack, string other)
        {
            var on = new HashSet<string>(StringComparer.Ordinal) { pack };
            // Downwards only: two add-ons can target each other.
            foreach (var layer in stack.Reverse().SkipWhile(p => p.Id != pack))
                if (on.Contains(layer.Id)) on.UnionWith((layer.Manifest.Requires ?? []).Concat(layer.Manifest.Targets ?? []));
            return on.Contains(other);
        }

        static uint ProvinceId(string key, string file) =>
            uint.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) &&
            id is > 0 and < Worlds.Universe.ProvincesPerBody && key == id.ToString(CultureInfo.InvariantCulture) ? id
                : throw new InvalidDataException($"{file}: '{key}' is not a province ID from 1 to {Worlds.Universe.ProvincesPerBody - 1}.");

        void MergeOwners(string file)
        {
            foreach (var (key, value) in LayeredRecord.ReadObject(file))
            {
                var id = ProvinceId(key, file);
                if (value == null) owners.Remove(id);
                else if (value is JsonValue text && text.TryGetValue(out string? tag)) owners[id] = (tag, file);
                else throw new InvalidDataException($"{file}: province {key} needs a country tag, or null for no owner.");
            }
        }
    }

    private static void Merge(SortedDictionary<string, LayeredRecord> records, string id, string file)
    {
        if (!records.TryGetValue(PackFiles.Identifier(id), out var record)) records.Add(id, record = new LayeredRecord());
        record.Merge(LayeredRecord.ReadObject(file), file);
    }

    /// <summary>Turns <c>addBodies</c> into the full <c>bodies</c> list, so that two packs can each add one.</summary>
    private static void AddBodies(LayeredRecord universe, JsonObject changes, string file)
    {
        if (!changes.Remove("addBodies", out var added)) return;
        var list = (changes["bodies"] ?? universe.Get("bodies"))?.DeepClone() as JsonArray ?? [];
        if (added is not JsonArray ids || !ids.All(IsText))
            throw new InvalidDataException($"{file}: addBodies must be a list of body names.");
        foreach (var id in ids)
            if (!list.Any(existing => JsonNode.DeepEquals(existing, id))) list.Add(id!.DeepClone());
        changes["bodies"] = list;

        static bool IsText(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? _);
    }

    private static UniverseFiles BuildUniverse(LayeredRecord universe, SortedDictionary<string, LayeredRecord> bodies)
    {
        var defined = new SortedDictionary<string, BodySpec>(StringComparer.Ordinal);
        foreach (var (id, record) in bodies)
        {
            var body = record.Build(LayerJson.Default.BodySpec);
            defined.Add(id, body with
            {
                Provinces = Asset(body.Provinces, "provinces"),
                PhysicalLand = Asset(body.PhysicalLand, "physicalLand"),
                Climate = Asset(body.Climate, "climate"),
                Marine = Asset(body.Marine, "marine"),
            });

            // A path is relative to the file that wrote it, which can be in another pack than the rest of the body.
            string? Asset(string? path, string field) =>
                path == null ? null : PackFiles.Asset(Path.GetDirectoryName(record.FileOf(field))!, path);
        }
        return Worlds.Universe.Check(universe.Build(LayerJson.Default.UniverseSpec), defined, universe.FileOf(null),
            id => bodies[id].FileOf(null));
    }

    internal static InvalidDataException Invalid(LayeredRecord record, string field, string problem) =>
        new($"{record.FileOf(field)}: {field} {problem}");

    /// <summary>A misspelled file or folder would otherwise be ignored without a word.</summary>
    private static void CheckNames(string root)
    {
        foreach (var path in Directory.EnumerateFiles(root, "*.json").Where(p => !KnownFiles.Contains(Path.GetFileName(p)))
            .Concat(Directory.EnumerateDirectories(root).Where(p => !Path.GetFileName(p).StartsWith('.') &&
                !KnownFolders.Contains(Path.GetFileName(p)) && !PackFiles.IsEmpty(p)))
            .Order(StringComparer.Ordinal))
            throw new InvalidDataException($"{path}: not part of a pack. Files: {string.Join(", ", KnownFiles)}. " +
                $"Folders: {string.Join(", ", KnownFolders)}.");
    }
}
