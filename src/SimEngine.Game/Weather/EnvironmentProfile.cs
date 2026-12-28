using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SimEngine.Game.Weather;

[method: JsonConstructor]
public readonly record struct Intersection(uint ProvinceId, long AreaM2);
[method: JsonConstructor]
public readonly record struct Link(uint CellId, long Weight);
[method: JsonConstructor]
public readonly record struct Knot(long X, int MC);
[method: JsonConstructor]
public readonly record struct Deposit(uint CellId, long Units);
public sealed record ClimateCell(uint CellId, uint BodyId, string Region, long AreaM2, string? Normal,
    int LatitudeE6, int LongitudeE6, ThermalSurface Surface, ImmutableArray<Intersection> Provinces,
    ImmutableArray<Link> Neighbors, uint? Upwind = null, int RidgeBlockPercent = 0,
    bool Monsoon = false, int NewWetDayMm10 = 0,
    string? StationName = null)
{
    /// <summary>Display only. A coastline can cross a cell with a single authored weather series.</summary>
    public string ClimateAt(bool onLand, ReadOnlySpan<MonthlyNormal> months)
    {
        if (onLand || Region is "Polar ocean" or "Temperate ocean" or "Monsoon ocean" or "Tropical ocean")
            return Region;
        if (months.IsEmpty) return Region;
        if (months.Length != 12) throw new ArgumentException("Expected twelve monthly normals.", nameof(months));
        int coldest = int.MaxValue, warmest = int.MinValue;
        foreach (var month in months)
        {
            coldest = Math.Min(coldest, month.TemperatureC10);
            warmest = Math.Max(warmest, month.TemperatureC10);
        }
        if (warmest < 100) return "Polar ocean";
        if (coldest < 180) return "Temperate ocean";
        return Monsoon ? "Monsoon ocean" : "Tropical ocean";
    }
}
public sealed record NormalSeries(string Id, ImmutableArray<MonthlyNormal> Months);
public sealed record InputBinding(string ProducerId, string InputKind, string Scope, string LayerId);

[JsonDerivedType(typeof(PeriodicCurve), "periodicCurve")]
[JsonDerivedType(typeof(LaggedStock), "laggedStock")]
[JsonDerivedType(typeof(DecayingField), "decayingField")]
[JsonDerivedType(typeof(TimedForce), "timedForce")]
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
public abstract record EnvironmentLayer
{
    public required string Id { get; init; }
    public required string LabelKey { get; init; }
    public required int Version { get; init; }
    public required uint BodyId { get; init; }
    public required string Cadence { get; init; }
    public string? Region { get; init; }
    public ImmutableArray<uint>? CellIds { get; init; }
    public int WeightE6 { get; init; } = Climate.One;
    public bool Hidden { get; init; }
    /// <summary>For the regional weather, as all of <c>climate/regional/layers.json</c>. The simulated weather leaves it out.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RegionalOnly { get; init; }

    internal bool Includes(ClimateCell cell) => BodyId == cell.BodyId && (Region == null || Region == cell.Region)
        && (CellIds is not { } mask || mask.BinarySearch(cell.CellId) >= 0);
    internal Climate Weighted(Climate value) => WeightE6 == Climate.One ? value : value.Scale(WeightE6, Climate.One);
}

public sealed record PeriodicCurve : EnvironmentLayer
{
    public required int InitialPhaseYears { get; init; }
    public required int PeriodYears { get; init; }
    public required int ReferencePhaseYears { get; init; }
    public required ImmutableArray<Knot> Knots { get; init; }
}

public sealed record LaggedStock : EnvironmentLayer
{
    public required long ReferenceTonnes { get; init; }
    public required long InitialTonnes { get; init; }
    public required int InitialResponseMC { get; init; }
    public required int ResponseMonths { get; init; }
    public required long MonthlyUptakeTonnes { get; init; }
    public required ImmutableArray<Knot> Knots { get; init; }
}

public sealed record DecayingField : EnvironmentLayer
{
    public required long CapacityUnitsPerCell { get; init; }
    public required int DecayE6 { get; init; }
    public int SpreadE6 { get; init; }
    public required Climate AtCapacity { get; init; }
    public ImmutableArray<Deposit> Initial { get; init; } = [];
}

/// <param name="WorldId">The game this climate is used in. Installed packs do not need it in the file: the ID of the playable pack is used.</param>
public sealed record EnvironmentProfile(int Version, string WorldId, ImmutableArray<NormalSeries> Normals,
    ImmutableArray<ClimateCell> Cells, ImmutableArray<EnvironmentLayer> Layers, ImmutableArray<InputBinding> Bindings)
{
    [JsonConstructor]
    internal EnvironmentProfile(int version, ImmutableArray<ClimateCell> cells, ImmutableArray<EnvironmentLayer> layers,
        ImmutableArray<InputBinding> bindings, string worldId = "", ImmutableArray<NormalSeries> normals = default)
        : this(version, worldId, normals.IsDefault ? [] : normals, cells, layers, bindings)
    {
    }

    public ImmutableArray<uint> Stations { get; init; } = [];
    public ImmutableArray<uint> DisabledProvinces { get; init; } = [];
    public int? GridColumns { get; init; }
    /// <summary>The years the normals describe, for display.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NormalsPeriod { get; init; }
    /// <summary>The kinds of climate that <c>region</c> of a cell can name. A name that is not here is only a label.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OrderedDictionary<string, ClimateZone>? ClimateZones { get; init; }
#pragma warning disable CA1822 // Read from files made for the older physical weather, and not kept.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Simulation { get => null; init { } }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Crossings { get => null; init { } }
#pragma warning restore CA1822

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        AllowOutOfOrderMetadataProperties = true,
        Converters = { new JsonStringEnumConverter<ThermalSurface>(JsonNamingPolicy.CamelCase, false) },
    };

    public static EnvironmentMap Load(string path) => new(Read(path), path);

    /// <summary>
    /// Gives every cell its averages: its own from a <c>normals.json</c>, where a later file replaces the ones it names; without any, those of
    /// the zone in <c>region</c>; and in the areas of a zone always the zone's.
    /// </summary>
    /// <param name="zones">Zones from the packs. They change the ones with the same name in this profile.</param>
    /// <param name="place">False leaves the areas for later, for an editor.</param>
    internal EnvironmentProfile WithAverages(IReadOnlyList<string> files, OrderedDictionary<string, ClimateZone> zones, string path, bool place = true)
    {
        if (files.Count + zones.Count == 0 && ClimateZones == null) return this;
        var all = new OrderedDictionary<string, ClimateZone>(ClimateZones ?? [], StringComparer.Ordinal);
        foreach (var (name, zone) in zones) all[name] = all.TryGetValue(name, out var below) ? below.With(zone) : zone;
        foreach (var (name, zone) in all)
            if (zone.Invalid() is var (field, problem)) throw new InvalidDataException($"{path}: climate zone {name}: {field} {problem}");
            else if (zone.TemperatureC == null && zone.RainMm == null)
                throw new InvalidDataException($"{path}: climate zone {name} needs temperatureC, rainMm or both.");

        var used = Cells.Select(c => c.Normal).ToHashSet(StringComparer.Ordinal);
        var normals = new OrderedDictionary<string, NormalSeries>(StringComparer.Ordinal);
        foreach (var normal in Normals)
            if (!normals.TryAdd(normal.Id, normal)) throw new InvalidDataException($"{path}: duplicate normal '{normal.Id}'.");
        var original = new Dictionary<string, NormalSeries>(normals, StringComparer.Ordinal);
        foreach (var file in files)
            foreach (var normal in ReadNormals(file))
            {
                if (!used.Contains(normal.Id)) throw new InvalidDataException($"{file}: no cell of the weather grid uses '{normal.Id}'.");
                original.TryAdd(normal.Id, normal);
                normals[normal.Id] = normal;
            }

        var placed = all.Where(z => place && z.Value.Areas != null).ToArray();
        var found = new HashSet<string>();
        var cells = Cells.Select(Settle).ToImmutableArray();
        if (placed.FirstOrDefault(z => !found.Contains(z.Key)).Key is { } nowhere)
            throw new InvalidDataException($"{path}: the areas of climate zone {nowhere} hold no cell of the weather grid. Points are [latitude, longitude]; only a zone with surface ocean is for the sea.");
        // The areas are used up: saved again, they must not undo later changes.
        foreach (var (name, zone) in placed) all[name] = zone with { Areas = null };
        return this with { Cells = cells, Normals = [.. normals.Values], ClimateZones = all.Count == 0 ? null : all };

        ClimateCell Settle(ClimateCell cell)
        {
            var south = cell.LatitudeE6 < 0;
            if (cell.Normal == null || !normals.ContainsKey(cell.Normal))
            {
                if (!all.TryGetValue(cell.Region, out var own) || !own.IsWhole)
                    throw new InvalidDataException($"{path}: cell {cell.CellId} has no averages, and its region '{cell.Region}' is no climate zone with temperatureC and rainMm.");
                cell = cell with { Normal = Whole(cell.Region, own, south), Monsoon = own.Monsoon ?? cell.Monsoon };
            }
            else if (original[cell.Normal] is var before && normals[cell.Normal] is var now && before != now &&
                Nearest(cell, now.Months) is { } name && name != Nearest(cell, before.Months))
                cell = Become(cell, name);

            var months = normals[cell.Normal!].Months;
            var over = "";
            foreach (var (name, zone) in placed)
            {
                if (!zone.Covers(cell)) continue;
                found.Add(name);
                months = zone.Over(months, south);
                if (zone.IsWhole)
                {
                    cell = Become(cell, name) with { Normal = Whole(name, zone, south) };
                    over = "";
                }
                else over += $"+{name}";
            }
            if (over.Length == 0) return cell;
            var id = $"{cell.CellId}{over}";
            normals[id] = new(id, months);
            return (Nearest(cell, months) is { } mixed ? Become(cell, mixed) : cell) with { Normal = id };
        }

        string Whole(string name, ClimateZone zone, bool south)
        {
            var id = $"zone:{name}{(south ? ":south" : "")}";
            if (!normals.ContainsKey(id)) normals.Add(id, new(id, zone.Over([], south)));
            return id;
        }

        string? Nearest(ClimateCell cell, ImmutableArray<MonthlyNormal> months) => all.Where(z => z.Value.IsWhole && z.Value.Fits(cell))
            .OrderBy(z => z.Value.Distance(months, cell.LatitudeE6 < 0)).Select(z => z.Key).FirstOrDefault();

        // A coast stays a coast: the sea evens out its days and nights.
        ClimateCell Become(ClimateCell cell, string name) => cell with
        {
            Region = name, Monsoon = all[name].Monsoon ?? false,
            Surface = cell.Surface is ThermalSurface.Coast or ThermalSurface.Ocean ? cell.Surface : all[name].Surface ?? cell.Surface,
        };
    }

    /// <summary>The weather grid of a game: with the areas of its climate zones and with these layers.</summary>
    public EnvironmentProfile WithRegional(OrderedDictionary<string, WeatherLayer>? layers, int radiusKm) =>
        WithAverages([], [], WorldId).WithLayers(layers ?? [], radiusKm, WorldId);

    /// <summary>These cells in a zone, wherever its areas are. Cells that the zone is not for stay as they were: land for a zone of the sea, and the other way round.</summary>
    public EnvironmentProfile WithZone(string name, IReadOnlySet<int> indices)
    {
        ArgumentNullException.ThrowIfNull(indices);
        if (ClimateZones?.GetValueOrDefault(name) is not { } zone) throw new InvalidDataException($"Unknown climate zone: {name}.");
        int[] fit = [.. indices.Where(i => zone.Fits(Cells[i])).Order()];
        if (fit.Length == 0) throw new InvalidDataException($"{name} is for {(zone.Surface == ThermalSurface.Ocean ? "the sea" : "land")}.");
        var zones = new OrderedDictionary<string, ClimateZone>(ClimateZones.Select(z => KeyValuePair.Create(z.Key, z.Value with
        {
            Areas = z.Key == name ? [[[-90, -180], [-90, 180], [90, 180], [90, -180]]] : null,
        })), StringComparer.Ordinal);
        var settled = (this with { Cells = [.. fit.Select(i => Cells[i])], ClimateZones = zones }).WithAverages([], [], WorldId);
        var cells = Cells.ToBuilder();
        for (var i = 0; i < fit.Length; i++) cells[fit[i]] = settled.Cells[i];
        return this with { Cells = cells.MoveToImmutable(), Normals = settled.Normals };
    }

    /// <summary>
    /// This profile with another version of a zone. Cells with exactly the averages of the zone follow it; those with their own keep them.
    /// Its averages are saved as <c>zone:NAME</c>, and shifted by half a year for the south as <c>zone:NAME:south</c>.
    /// </summary>
    /// <param name="old">Null for a new zone, which comes last.</param>
    public EnvironmentProfile ChangeZone(string? old, string name, ClimateZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var before = old == null ? null : ClimateZones?.GetValueOrDefault(old) ?? throw new InvalidDataException($"Unknown climate zone: {old}.");
        if (name != old && ClimateZones?.ContainsKey(name) == true) throw new InvalidDataException($"There already is a climate zone {name}.");
        var zones = new OrderedDictionary<string, ClimateZone>((ClimateZones ?? []).Select(z => z.Key == old ? KeyValuePair.Create(name, zone) : z), StringComparer.Ordinal);
        zones[name] = zone;
        if (before == null) return this with { ClimateZones = zones };

        var normals = Normals.ToDictionary(n => n.Id, n => n.Months, StringComparer.Ordinal);
        var follow = new HashSet<string>(StringComparer.Ordinal);
        if (before.IsWhole)
            foreach (var (id, south) in new[] { (old!, false), ($"zone:{old}", false), ($"zone:{old}:south", true) })
                if (normals.TryGetValue(id, out var months) && months.SequenceEqual(before.Over([], south))) follow.Add(id);
        HashSet<int> cells = [.. Enumerable.Range(0, Cells.Length).Where(i => Cells[i].Region == old && Cells[i].Normal is { } id && follow.Contains(id))];
        var kept = Cells.ToBuilder();
        for (var i = 0; i < kept.Count; i++)
            if (kept[i].Region == old) kept[i] = kept[i] with { Region = name };
        var result = this with
        {
            ClimateZones = zones, Cells = kept.MoveToImmutable(),
            Layers = [.. Layers.Select(l => l.Region == old ? l with { Region = name } : l)],
        };
        if (!zone.IsWhole) return result;
        // Not by surface: a grid that was not laid on the land yet does not know its sea.
        foreach (var south in new[] { false, true })
        {
            var id = $"zone:{name}{(south ? ":south" : "")}";
            int[] here = [.. cells.Where(i => Cells[i].LatitudeE6 < 0 == south)];
            if (here.Length == 0) continue;
            var next = result.Cells.ToBuilder();
            foreach (var i in here)
                next[i] = next[i] with
                {
                    Normal = id, Monsoon = zone.Monsoon ?? false,
                    Surface = next[i].Surface is ThermalSurface.Coast or ThermalSurface.Ocean ? next[i].Surface : zone.Surface ?? next[i].Surface,
                };
            result = result with { Cells = next.MoveToImmutable(), Normals = result.Normals.RemoveAll(n => n.Id == id).Add(new(id, zone.Over([], south))) };
        }
        // For painting, a zone of a new world is also offered as averages.
        var used = result.Cells.Select(c => c.Normal).ToHashSet();
        var series = result.Normals.RemoveAll(n => follow.Contains(n.Id) && !used.Contains(n.Id));
        return result with { Normals = follow.Contains(old!) && !series.Any(n => n.Id == name) ? series.Add(new(name, zone.Over([], false))) : series };
    }

    /// <summary>Adds the layers of <c>layers.json</c>. They change the ones with the same name in this profile.</summary>
    internal EnvironmentProfile WithLayers(OrderedDictionary<string, WeatherLayer> layers, int radiusKm, string path)
    {
        if (layers.Count == 0) return this;
        return this with
        {
            Layers = [.. Layers.Where(l => !layers.ContainsKey(l.Id)), .. layers.Select(l => l.Value.Place(l.Key, Cells, radiusKm, path))],
            Bindings = [.. Bindings.Where(b => !layers.ContainsKey(b.LayerId)), .. layers.SelectMany(l => l.Value.Inputs(l.Key))],
        };
    }

    /// <summary>Reads <c>normals.json</c>: for each ID twelve pairs of degrees Celsius and millimetres a month.</summary>
    internal static NormalSeries[] ReadNormals(string file)
    {
        Dictionary<string, decimal[][]?> read;
        try
        {
            using var stream = File.OpenRead(file);
            read = JsonSerializer.Deserialize<Dictionary<string, decimal[][]?>>(stream, Json) ?? [];
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{file}: {e.Message}", e);
        }
        return [.. read.Select(n => new NormalSeries(n.Key, Months(n.Key, n.Value)))];

        ImmutableArray<MonthlyNormal> Months(string id, decimal[][]? months)
        {
            if (months?.Length != 12 || months.Any(m => m is not [>= -100 and <= 60, >= 0 and <= 10_000]))
                throw new InvalidDataException($"{file}: '{id}' must have 12 pairs of degrees Celsius (-100 to 60) and millimetres (0 to 10000).");
            return [.. months.Select(m => new MonthlyNormal(ClimateZone.Tenths(m[0]), ClimateZone.Tenths(m[1])))];
        }
    }

    /// <summary>The cell with land that is closest to a point.</summary>
    internal uint NearestLand(int latitudeE6, int longitudeE6)
    {
        var (x, y, z) = Direction(latitudeE6, longitudeE6);
        return Cells.Where(c => c.Surface != ThermalSurface.Ocean).DefaultIfEmpty(Cells[0]).MaxBy(c =>
        {
            var (cx, cy, cz) = Direction(c.LatitudeE6, c.LongitudeE6);
            return x * cx + y * cy + z * cz;
        })!.CellId;

        static (double X, double Y, double Z) Direction(int latE6, int lonE6)
        {
            var (lat, lon) = (latE6 / 1e6 * Math.PI / 180, lonE6 / 1e6 * Math.PI / 180);
            return (Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat));
        }
    }

    /// <summary>Drops the links of provinces that a pack removed from the map.</summary>
    internal EnvironmentProfile WithoutProvinces(IReadOnlySet<uint> removed) => removed.Count == 0 ? this : this with
    {
        DisabledProvinces = DisabledProvinces.RemoveAll(removed.Contains),
        Cells = [.. Cells.Select(c => c with { Provinces = c.Provinces.RemoveAll(p => removed.Contains(p.ProvinceId)) })],
    };

    public static EnvironmentProfile Read(string path)
    {
        using var file = File.OpenRead(path);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(file);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{path}: {e.Message}", e);
        }
        using (document)
            return Read(document, path);
    }

    internal static EnvironmentMap Parse(JsonDocument document, string path) => new(Read(document, path), path);

    /// <summary>Whether a grid was made for the physical weather model that existed before the simulated weather.</summary>
    public static bool IsOld(JsonElement profile) => profile.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.Number && version.GetDouble() == 2;
    public const string OldModel = "this weather grid was made for the older physical model, which does not exist any more. Make the planet again with World > New planet in the world editor.";

    private static EnvironmentProfile Read(JsonDocument document, string path)
    {
        if (document.RootElement.ValueKind == JsonValueKind.Object && IsOld(document.RootElement))
            throw new InvalidDataException($"{path}: {OldModel}");
        if (document.RootElement.ValueKind == JsonValueKind.Object &&
            document.RootElement.TryGetProperty("layers", out var layers) && layers.ValueKind == JsonValueKind.Array)
        {
            foreach (var layer in layers.EnumerateArray())
                if (layer.ValueKind == JsonValueKind.Object && !layer.TryGetProperty("kind", out _))
                    throw new InvalidDataException($"{path}: layer '{(layer.TryGetProperty("id", out var id) ? id : "?")}' missing kind.");
        }
        try
        {
            var profile = document.Deserialize<EnvironmentProfile>(Json)
                ?? throw new InvalidDataException("Empty profile.");
            return profile.WorldId.Length > 0 ? profile : profile with { WorldId = Path.GetFileNameWithoutExtension(path) };
        }
        catch (JsonException e)
        {
            var id = "";
            {
                const string prefix = "$.layers[";
                if (e.Path?.StartsWith(prefix, StringComparison.Ordinal) == true &&
                    e.Path.IndexOf(']') is var end && end > prefix.Length &&
                    int.TryParse(e.Path.AsSpan(prefix.Length, end - prefix.Length), out var i) &&
                    document.RootElement.GetProperty("layers")[i] is { ValueKind: JsonValueKind.Object } item &&
                    item.TryGetProperty("id", out var name))
                    id = name.ToString();
            }
            throw new InvalidDataException($"{path}: {id} {e.Path}: {e.Message}", e);
        }
    }
}

internal sealed record BodyMap(uint Id, ImmutableArray<ClimateCell> Cells, ImmutableArray<WeatherRegion> Regions,
    ImmutableArray<EnvironmentLayer> Layers, int Columns, int YearDays);

/// <summary>Validated, immutable topology shared by simulations and local static views.</summary>
public sealed class EnvironmentMap
{
    /// <summary>The normals are for twelve parts of this year: see <see cref="WeatherSim.YearPart"/>.</summary>
    public int YearDays { get; }
    public IReadOnlyDictionary<string, ClimateZone>? ClimateZones { get; }
    public bool HasNormals { get; }
    /// <summary>The simulated weather, or null if the world does not offer it. A grid without averages works with nothing else.</summary>
    public SimulatedWeatherFiles? SimulatedWeather { get; }
    public ClimateCell Cell(uint cellId) => Cells[cellId];
    public string WorldId { get; }
    public string? NormalsPeriod { get; }
    public ImmutableArray<uint> Stations { get; }
    public ImmutableArray<uint> WeatherCells { get; }
    private readonly double[] _southwardEdges = [];
    private readonly int _columns;
    private readonly double _firstLongitude;
    public IReadOnlyDictionary<uint, string> ProvinceRegions { get; }
    internal ImmutableArray<uint> DisabledProvinces { get; }
    internal ImmutableArray<BodyMap> Bodies { get; }
    internal FrozenDictionary<uint, ClimateCell> Cells { get; }
    internal FrozenDictionary<uint, ImmutableArray<Link>> Provinces { get; }
    internal FrozenDictionary<(string Producer, string Kind), InputBinding> Bindings { get; }
    internal FrozenDictionary<string, EnvironmentLayer> Layers { get; }
    internal FrozenDictionary<uint, (int Body, int Index)> Locations { get; }

    public EnvironmentMap(EnvironmentProfile profile, string file = "environment")
        : this(profile, file, null)
    {
    }

    /// <summary>A grid for the simulated weather, such as one from the world editor.</summary>
    public EnvironmentMap(EnvironmentProfile profile, SimulatedWeatherFiles weather, string file = "environment")
        : this(profile, file, null, (weather ?? throw new ArgumentNullException(nameof(weather))).YearDays, weather)
    {
    }

    /// <param name="added">Provinces that the profile does not mention, each with the cell whose weather it gets.</param>
    internal EnvironmentMap(EnvironmentProfile profile, string file, IReadOnlyDictionary<uint, uint>? added, int yearDays = WeatherSim.YearPart.Earth,
        SimulatedWeatherFiles? simulated = null)
    {
        YearDays = yearDays;
        SimulatedWeather = simulated;
        ArgumentNullException.ThrowIfNull(profile);
        void Require(bool ok, string field)
        {
            if (!ok) throw new InvalidDataException($"{file}: invalid {field}.");
        }

        Require(profile.Version == 1 && !string.IsNullOrWhiteSpace(profile.WorldId), "version/worldId");
        ClimateZones = profile.ClimateZones;
        WorldId = profile.WorldId;
        HasNormals = !profile.Normals.IsDefaultOrEmpty;
        Require(!profile.Cells.IsDefaultOrEmpty && !profile.Normals.IsDefault && (HasNormals || simulated != null) &&
            !profile.Layers.IsDefault && !profile.Bindings.IsDefault, "cells/normals/layers/bindings");
        Require(profile.Cells.All(c => c != null) && profile.Layers.All(l => l != null) &&
            profile.Normals.All(n => n != null) && profile.Bindings.All(b => b != null), "null entry");
        var normals = new Dictionary<string, ImmutableArray<MonthlyNormal>>(StringComparer.Ordinal);
        foreach (var n in profile.Normals)
            Require(!string.IsNullOrWhiteSpace(n.Id) && normals.TryAdd(n.Id, n.Months) && !n.Months.IsDefault && n.Months.Length == 12 &&
                n.Months.All(m => m.PrecipitationMm10 is >= 0 and <= 100_000 && m.TemperatureC10 is >= -1000 and <= 600),
                $"normal {n.Id} months");

        Require(profile.Cells.DistinctBy(c => c.CellId).Count() == profile.Cells.Length, "duplicate cellId");
        Cells = profile.Cells.ToFrozenDictionary(c => c.CellId);
        NormalsPeriod = profile.NormalsPeriod;
        _columns = profile.GridColumns ?? 0;
        Require(profile.GridColumns is null or >= 3, "gridColumns");
        WeatherCells = _columns > 0 ? [.. Cells.Keys.Order()] : [];
        if (!WeatherCells.IsEmpty)
        {
            Require(WeatherCells.Length % _columns == 0 && WeatherCells.Length <= 65_536, "grid size");
            var first = Cells[WeatherCells[0]];
            _firstLongitude = first.LongitudeE6 / 1e6;
            for (var i = 0; i < WeatherCells.Length; i++)
            {
                var c = Cells[WeatherCells[i]];
                var col = i % _columns;
                var expected = _firstLongitude + col * 360d / _columns;
                Require(c.BodyId == first.BodyId && c.LatitudeE6 == Cells[WeatherCells[i - col]].LatitudeE6 &&
                    (i < _columns || c.LatitudeE6 < Cells[WeatherCells[i - _columns]].LatitudeE6) &&
                    Math.Abs(Math.IEEERemainder(c.LongitudeE6 / 1e6 - expected, 360)) < 0.000002, $"grid cell {c.CellId}");
            }
            _southwardEdges = new double[WeatherCells.Length / _columns - 1];
            for (var row = 0; row < _southwardEdges.Length; row++)
                _southwardEdges[row] = -(Cells[WeatherCells[row * _columns]].LatitudeE6 +
                    Cells[WeatherCells[(row + 1) * _columns]].LatitudeE6) / 2e6;
        }
        Require(profile.Stations.All(Cells.ContainsKey) && profile.Stations.Distinct().Count() == profile.Stations.Length,
            "stations");
        Stations = [.. profile.Stations.Order()];
        var provinces = new Dictionary<uint, List<Link>>();
        foreach (var cell in profile.Cells.OrderBy(c => c.CellId))
        {
            var id = $"cell {cell.CellId}";
            bool Linked(uint other) => other != cell.CellId && Cells.TryGetValue(other, out var c) && c.BodyId == cell.BodyId;
            Require(cell.AreaM2 > 0 && !string.IsNullOrWhiteSpace(cell.Region) &&
                (HasNormals ? cell.Normal != null && normals.ContainsKey(cell.Normal) : cell.Normal == null),
                $"{id} areaM2/region/normal");
            Require(cell.LatitudeE6 is >= -90_000_000 and <= 90_000_000 && cell.LongitudeE6 is >= -180_000_000 and <= 180_000_000 &&
                Enum.IsDefined(cell.Surface), $"{id} latitudeE6/longitudeE6/surface");
            Require(cell.NewWetDayMm10 is >= 0 and <= 100_000 && cell.RidgeBlockPercent is >= 0 and <= 100,
                $"{id} newWetDayMm10/ridgeBlockPercent");
            Require(!cell.Neighbors.IsDefault && (cell.Upwind is not { } upwind || Linked(upwind)) && cell.Neighbors.All(n => Linked(n.CellId) && n.Weight > 0)
                && cell.Neighbors.DistinctBy(n => n.CellId).Count() == cell.Neighbors.Length, $"{id} upwind/neighbors");
            Require(!cell.Provinces.IsDefault && (!HasNormals || !cell.Provinces.IsEmpty || cell.Surface == ThermalSurface.Ocean) &&
                cell.Provinces.All(p => p.ProvinceId > 0 && p.AreaM2 > 0) &&
                cell.Provinces.Sum(p => (decimal)p.AreaM2) <= cell.AreaM2 &&
                cell.Provinces.DistinctBy(p => p.ProvinceId).Count() == cell.Provinces.Length, $"{id} provinces/areaM2");
            foreach (var p in cell.Provinces)
            {
                if (!provinces.TryGetValue(p.ProvinceId, out var links))
                    provinces.Add(p.ProvinceId, links = []);
                Require(links.Count == 0 || Cells[links[0].CellId].BodyId == cell.BodyId, $"{id} province bodyId");
                links.Add(new(cell.CellId, p.AreaM2));
            }
        }
        foreach (var (province, cell) in added ?? new Dictionary<uint, uint>())
            provinces.Add(province, [new(cell, 1)]);
        Require(profile.Cells.GroupBy(c => c.BodyId).All(b => b.Sum(c => (decimal)c.AreaM2) <= long.MaxValue),
            "total body areaM2");
        Provinces = provinces.ToFrozenDictionary(p => p.Key, p => p.Value.ToImmutableArray());
        Require(profile.DisabledProvinces.All(id => id > 0 && !Provinces.ContainsKey(id)) &&
            profile.DisabledProvinces.Distinct().Count() == profile.DisabledProvinces.Length, "disabledProvinces");
        DisabledProvinces = profile.DisabledProvinces;
        // A display label only. Weather and exposure still use every intersecting cell.
        ProvinceRegions = Provinces.ToFrozenDictionary(p => p.Key, p => p.Value
            .GroupBy(link => Cells[link.CellId].Region, StringComparer.Ordinal)
            .OrderByDescending(group => group.Sum(link => link.Weight))
            .ThenBy(group => group.Key, StringComparer.Ordinal).First().Key);

        var layers = new Dictionary<string, EnvironmentLayer>(StringComparer.Ordinal);
        foreach (var layer in profile.Layers)
        {
            var id = $"layer '{layer.Id}'";
            Require(!string.IsNullOrWhiteSpace(layer.Id) && layers.TryAdd(layer.Id, layer), $"{id} duplicate/blank id");
            Require(layer.Version == 1 && !string.IsNullOrWhiteSpace(layer.LabelKey), $"{id} version/labelKey");
            if (layer.CellIds is { } mask)
                Require(!mask.IsDefaultOrEmpty && mask.SequenceEqual(mask.Distinct().Order()) &&
                    mask.All(key => Cells.TryGetValue(key, out var cell) && layer.Includes(cell)), $"{id} cellIds");
            Require(layer.WeightE6 is >= 0 and <= Climate.One && profile.Cells.Any(layer.Includes), $"{id} weightE6/bodyId/region");
            static bool Curve(ImmutableArray<Knot> knots) => !knots.IsDefaultOrEmpty && knots.Length >= 2 &&
                knots[0].X >= 0 && knots.Zip(knots.Skip(1)).All(pair => pair.First.X < pair.Second.X);
            switch (layer)
            {
                case PeriodicCurve c:
                    Require(c.Cadence == "yearly" && c.PeriodYears > 0 && c.ReferencePhaseYears >= 0 &&
                        c.ReferencePhaseYears < c.PeriodYears, $"{id} cadence/periodYears/referencePhaseYears");
                    Require(Curve(c.Knots) && c.Knots[0].X == 0 && c.Knots[^1].X == c.PeriodYears &&
                        c.Knots[0].MC == c.Knots[^1].MC, $"{id} knots");
                    break;
                case LaggedStock s:
                    Require(s.Cadence == "monthly" && s.InitialTonnes > 0 && s.ResponseMonths >= 1 &&
                        s.MonthlyUptakeTonnes >= 0 && s.MonthlyUptakeTonnes < s.InitialTonnes,
                        $"{id} cadence/initialTonnes/responseMonths/monthlyUptakeTonnes");
                    Require(s.ReferenceTonnes is > 0 and <= long.MaxValue / 2 && Curve(s.Knots) && s.Knots[0].X > 0 &&
                        s.Knots.Contains(new(s.ReferenceTonnes, 0)) && s.Knots.Any(k => k.X == 2 * s.ReferenceTonnes),
                        $"{id} knots/referenceTonnes");
                    break;
                case DecayingField f:
                    Require(f.Cadence == "daily" && f.CapacityUnitsPerCell > 0 && f.DecayE6 is >= 0 and <= Climate.One &&
                        f.SpreadE6 is >= 0 and <= Climate.One, $"{id} cadence/capacityUnitsPerCell/decayE6/spreadE6");
                    Require(!f.Initial.IsDefault && f.Initial.All(d => d.Units > 0 && Cells.TryGetValue(d.CellId, out var cell) && f.Includes(cell))
                        && f.Initial.DistinctBy(d => d.CellId).Count() == f.Initial.Length, $"{id} initial");
                    break;
                case TimedForce t:
                    Require(t.IsValid(), $"{id} strengths or timing");
                    break;
                default:
                    throw new InvalidDataException($"{file}: {id} unknown kind.");
            }
        }
        Layers = layers.ToFrozenDictionary(StringComparer.Ordinal);
        var bindings = new Dictionary<(string, string), InputBinding>();
        foreach (var b in profile.Bindings)
        {
            Require(!string.IsNullOrWhiteSpace(b.ProducerId) && b.Scope is "cell" or "province" &&
                layers.TryGetValue(b.LayerId, out var owner) && (owner, b.InputKind) is
                    (LaggedStock, "co2.emittedTonnes" or "co2.removedTonnes") or (DecayingField, "corruption.depositedUnits")
                && bindings.TryAdd((b.ProducerId, b.InputKind), b), $"layer '{b.LayerId}' binding {b.InputKind}/producerId/scope");
        }
        Bindings = bindings.ToFrozenDictionary();
        Bodies = [.. profile.Cells.GroupBy(c => c.BodyId).OrderBy(g => g.Key).Select(group =>
        {
            var cells = group.OrderBy(c => c.CellId).ToImmutableArray();
            var indices = cells.Select((c, i) => (c.CellId, i)).ToDictionary(x => x.CellId, x => x.i);
            var regions = cells.Select(c => new WeatherRegion(c.StationName ?? c.Region, c.Normal == null ? [] : normals[c.Normal],
                c.Upwind is { } u ? indices[u] : -1, c.RidgeBlockPercent, c.Monsoon,
                c.LongitudeE6, c.LatitudeE6, c.Surface, c.NewWetDayMm10)).ToImmutableArray();
            return new BodyMap(group.Key, cells, regions,
                [.. layers.Values.Where(l => l.BodyId == group.Key).OrderBy(l => l.Id, StringComparer.Ordinal)], _columns, yearDays);
        })];
        Locations = Bodies.SelectMany((b, body) => b.Cells.Select((c, index) => (c.CellId, body, index)))
            .ToFrozenDictionary(x => x.CellId, x => (x.body, x.index));
    }

    public string LabelKey(string sourceId) => Layers[sourceId].LabelKey;

    /// <summary>Area-weighted normal, not a weather observation. Month 1 is January, or the first twelfth of a year of another length.</summary>
    public MonthlyNormal ProvinceNormal(uint provinceId, int month)
    {
        if (!HasNormals) throw new InvalidOperationException("Reference normals unavailable.");
        ArgumentOutOfRangeException.ThrowIfLessThan(month, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(month, 12);
        var mean = ProvinceMean(provinceId, cell =>
        {
            var normal = Region(cell).Months[month - 1];
            return (normal.TemperatureC10, normal.PrecipitationMm10);
        });
        return new(mean.TemperatureC10, mean.PrecipitationMm10);
    }

    public (int TemperatureC10, int PrecipitationMm10) ProvinceWeather(uint provinceId, int[] temperature, int[] precipitation)
    {
        ArgumentNullException.ThrowIfNull(temperature);
        ArgumentNullException.ThrowIfNull(precipitation);
        if (temperature.Length != WeatherCells.Length || precipitation.Length != WeatherCells.Length || WeatherCells.IsEmpty)
            throw new InvalidDataException("Weather grid does not match the local map.");
        return ProvinceMean(provinceId, cell =>
        {
            var i = Locations[cell].Index;
            return (temperature[i], precipitation[i]);
        });
    }

    private (int TemperatureC10, int PrecipitationMm10) ProvinceMean(uint provinceId, Func<uint, (int Heat, int Water)> read)
    {
        long area = 0;
        Int128 heat = 0, water = 0;
        foreach (var (cell, weight) in Provinces[provinceId])
        {
            var sample = read(cell);
            area += weight;
            heat += (Int128)sample.Heat * weight;
            water += (Int128)sample.Water * weight;
        }
        return ((int)Climate.Round(heat, area), (int)Climate.Round(water, area));
    }

    internal InputBinding Validate(EnvironmentalInput line)
    {
        if (line.WorldId != WorldId || line.Quantity <= 0 || line.SettlementId <= 0 || line.CompletedAtUtc.Offset != TimeSpan.Zero ||
            !Bindings.TryGetValue((line.ProducerId, line.InputKind), out var binding))
            throw new InvalidDataException($"Invalid environmental input: {line}.");
        var rule = Layers[binding.LayerId];
        if (binding.Scope == "province"
            ? !Provinces.TryGetValue(line.ScopeId, out var links) || links.Any(l => !rule.Includes(Cells[l.CellId]))
            : !Cells.TryGetValue(line.ScopeId, out var cell) || !rule.Includes(cell))
            throw new InvalidDataException($"{rule.Id}: invalid {binding.Scope} {line.ScopeId}.");
        return binding;
    }

    /// <summary>Publish one producer's completed interval. Persist the returned line number with that producer.</summary>
    public long ReportCompleted(in SimulationContext ctx, string producerId, long lastId,
        IEnumerable<CompletedAmount> amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        ArgumentOutOfRangeException.ThrowIfNegative(lastId);
        var totals = new Dictionary<(uint ScopeId, string InputKind), long>();
        foreach (var amount in amounts)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(amount.Quantity);
            if (amount.Quantity == 0) continue;
            var key = (amount.ScopeId, amount.InputKind);
            totals[key] = checked(totals.GetValueOrDefault(key) + amount.Quantity);
        }
        var lines = new List<EnvironmentalInput>(totals.Count);
        foreach (var (key, total) in totals.OrderBy(p => p.Key.ScopeId).ThenBy(p => p.Key.InputKind, StringComparer.Ordinal))
        {
            var line = new EnvironmentalInput(WorldId, producerId, checked(++lastId), key.InputKind, key.ScopeId,
                ctx.TickEnd.ToUniversalTime(), total);
            Validate(line);
            lines.Add(line);
        }
        foreach (var line in lines) ctx.Events.Publish(line);
        return lastId;
    }

    public int WeatherCellIndex(double longitude, double latitude)
    {
        if (WeatherCells.IsEmpty) throw new InvalidOperationException("No global weather grid.");
        var row = Array.BinarySearch(_southwardEdges, -latitude);
        if (row < 0) row = ~row;
        var column = (int)Math.Floor(((longitude - _firstLongitude) % 360 + 360) * _columns / 360 + 0.5) % _columns;
        return row * _columns + column;
    }

    public WeatherRegion Region(uint cellId)
    {
        var (body, index) = Locations[cellId];
        return Bodies[body].Regions[index];
    }
}
