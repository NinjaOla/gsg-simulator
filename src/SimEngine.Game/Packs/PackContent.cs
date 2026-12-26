using System.Globalization;
using System.Text.Json.Nodes;
using SimEngine.Game.Worlds;

namespace SimEngine.Game.Packs;

/// <summary>The contents of <c>countries/&lt;tag&gt;.json</c>.</summary>
internal sealed record CountrySpec(string Name, uint Capital, long? TreasuryE2 = null);

/// <summary>The contents of <c>rules.json</c>. Core sets all but the start date, which the playable pack sets.</summary>
internal sealed record GameRules(DateOnly StartDate, int AnnualGrowthRateE6, int MonthlyProductionE2, long InitialTreasuryE2);

/// <summary>
/// The combined result of a stack of packs. Events, materials and labels have their own rules and are not here.
/// Province numbers are not checked against the map.
/// </summary>
internal sealed record PackContent(GameRules Rules, UniverseFiles Universe,
    SortedDictionary<string, CountrySpec> Countries, SortedDictionary<uint, string> Owners)
{
    private static readonly string[] KnownFiles = ["pack.json", "universe.json", "rules.json", "ownership.json", "materials.json"];
    private static readonly string[] KnownFolders = ["bodies", "countries", "events", "localization"];

    public static PackContent Load(IReadOnlyList<InstalledPack> stack)
    {
        var rules = new LayeredRecord();
        var universe = new LayeredRecord();
        var bodies = new SortedDictionary<string, LayeredRecord>(StringComparer.Ordinal);
        var countries = new SortedDictionary<string, LayeredRecord>(StringComparer.Ordinal);
        var knownTags = new HashSet<string>(StringComparer.Ordinal);
        var owners = new SortedDictionary<uint, (string Tag, string File)>();
        foreach (var pack in stack)
        {
            CheckNames(pack.Root);
            var manifest = Path.Combine(pack.Root, "pack.json");
            foreach (var kind in pack.Manifest.Clear ?? [])
            {
                if (kind is not ("countries" or "ownership"))
                    throw new InvalidDataException($"{manifest}: cannot clear '{kind}'. Use countries or ownership.");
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
            if (Optional("universe.json") is { } universeFile)
            {
                var changes = LayeredRecord.ReadObject(universeFile);
                AddBodies(universe, changes, universeFile);
                universe.Merge(changes, universeFile);
            }
            foreach (var folder in ContentPacks.Directories(Path.Combine(pack.Root, "bodies")))
            {
                if (!Directory.EnumerateFileSystemEntries(folder).Any()) continue;
                var file = Path.Combine(folder, "body.json");
                if (!File.Exists(file)) throw new InvalidDataException($"{folder}: body.json is missing.");
                Merge(bodies, Path.GetFileName(folder), file);
            }
            foreach (var file in Files(Path.Combine(pack.Root, "countries")))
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

        var result = new PackContent(rules.Build(LayerJson.Default.GameRules), BuildUniverse(universe, bodies),
            new(countries.ToDictionary(c => c.Key, c => c.Value.Build(LayerJson.Default.CountrySpec)), StringComparer.Ordinal),
            new(owners.ToDictionary(o => o.Key, o => o.Value.Tag)));
        if (result.Rules.MonthlyProductionE2 < 0) throw Invalid(rules, "monthlyProductionE2", "must not be negative.");
        if (result.Rules.AnnualGrowthRateE6 < -1_000_000) throw Invalid(rules, "annualGrowthRateE6", "must be at least -1000000.");
        foreach (var (province, (tag, file)) in owners)
            if (!countries.ContainsKey(tag))
                throw new InvalidDataException($"{file}: province {province} belongs to unknown country '{tag}'.");
        foreach (var (tag, country) in result.Countries)
        {
            if (string.IsNullOrWhiteSpace(country.Name)) throw Invalid(countries[tag], "name", "must not be empty.");
            if (result.Owners.GetValueOrDefault(country.Capital) != tag)
                throw Invalid(countries[tag], "capital", $"{country.Capital} is not owned by {tag}" +
                    (owners.TryGetValue(country.Capital, out var other) ? $", but by {other.Tag} in {other.File}." : "."));
        }
        return result;

        void MergeOwners(string file)
        {
            foreach (var (key, value) in LayeredRecord.ReadObject(file))
            {
                if (!uint.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var province) || province == 0 ||
                    key != province.ToString(CultureInfo.InvariantCulture))
                    throw new InvalidDataException($"{file}: '{key}' is not a province number.");
                if (value == null) owners.Remove(province);
                else if (value is JsonValue text && text.TryGetValue(out string? tag)) owners[province] = (tag, file);
                else throw new InvalidDataException($"{file}: province {key} needs a country tag, or null for no owner.");
            }
        }
    }

    private static void Merge(SortedDictionary<string, LayeredRecord> records, string id, string file)
    {
        if (!records.TryGetValue(ContentPacks.Identifier(id), out var record)) records.Add(id, record = new LayeredRecord());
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
                path == null ? null : ContentPacks.Asset(Path.GetDirectoryName(record.FileOf(field))!, path);
        }
        return Worlds.Universe.Check(universe.Build(LayerJson.Default.UniverseSpec), defined, universe.FileOf(null),
            id => bodies[id].FileOf(null));
    }

    private static InvalidDataException Invalid(LayeredRecord record, string field, string problem) =>
        new($"{record.FileOf(field)}: {field} {problem}");

    /// <summary>A misspelled file or folder would otherwise be ignored without a word.</summary>
    private static void CheckNames(string root)
    {
        foreach (var path in Directory.EnumerateFiles(root, "*.json").Where(p => !KnownFiles.Contains(Path.GetFileName(p)))
            .Concat(Directory.EnumerateDirectories(root).Where(p => !Path.GetFileName(p).StartsWith('.') &&
                !KnownFolders.Contains(Path.GetFileName(p)) && Directory.EnumerateFileSystemEntries(p).Any()))
            .Order(StringComparer.Ordinal))
            throw new InvalidDataException($"{path}: not part of a pack. Files: {string.Join(", ", KnownFiles)}. " +
                $"Folders: {string.Join(", ", KnownFolders)}.");
    }

    private static IEnumerable<string> Files(string folder) => Directory.Exists(folder)
        ? Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal) : [];
}
