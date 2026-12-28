using System.Collections.Immutable;
using System.Text.Json.Serialization;
using SimEngine.Game.Weather;

namespace SimEngine.WorldEditor;

/// <summary>A kind of ground, such as sand. The fields are those of <c>groundTypes</c> in <c>geography.json</c>.</summary>
/// <param name="Reflects">Share of sunlight that dry, bare ground sends back.</param>
/// <param name="HeatStorage">Heat needed to warm it, compared with ordinary soil.</param>
/// <param name="Plants">False = stays bare however much it rains.</param>
public sealed record Ground(string Name, double Reflects, double SoilWaterMm, double HeatStorage, bool Plants)
{
    public static Ground Sand { get; } = new("Sand", 0.4, 60, 0.7, false);
}

/// <summary>What was painted on one cell of the grid. Null = ordinary soil, or the usual height of the land.</summary>
public sealed record SurfaceOverride(uint CellId, string? Ground, int? ElevationM);

public readonly record struct MapPoint(double Longitude, double Latitude);

/// <summary>A mountain range: a line across the map, highest in the middle and sloping down to both sides.</summary>
/// <param name="CrestM">0 = it only names land that is already high, as on an imported height map.</param>
public sealed record MountainLine(string Name, int CrestM, double HalfWidthKm, ImmutableArray<MapPoint> Line)
{
    public const int UsualFootM = 300;

    /// <summary>Land from this height on belongs to the range.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? FootM { get; init; }
}

/// <summary>What the simulated weather of a planet needs besides its land. All scenarios of a project share it.</summary>
public sealed record PlanetSpec
{
    public int YearDays { get; init; } = 365;
    public SimulatedWeatherSettings Weather { get; init; } = SimulatedWeatherSettings.EarthLike;

    /// <summary>Height of land where nothing else is painted.</summary>
    public int LandHeightM { get; init; } = 200;
    public ImmutableArray<Ground> Grounds { get; init; } = [Ground.Sand];
    public ImmutableArray<SurfaceOverride> Cells { get; init; } = [];
    public ImmutableArray<MountainLine> Mountains { get; init; } = [];

    /// <summary>Lakes, ice, seas, plates and volcanoes. The order counts: where two lakes or zones overlap, the first wins.</summary>
    public ImmutableArray<PlanetFeature> Features { get; init; } = [];

    /// <summary>Water that sinks at most, in million m3/s, and the difference in degrees between warm and sinking water that gives it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SinkingStrength? Sinking { get; init; }

    /// <summary>The ground of the installed planet that this is a copy of. What is painted goes on top. Null = all of it is painted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HeightMap? HeightMap { get; init; }

    public IEnumerable<PlanetFeature> Of(FeatureKind kind) => Features.Where(f => f.Kind == kind);

    public const int MaxHeightM = 9000;

    internal void Validate(string file, EnvironmentProfile grid, int radiusKm)
    {
        void Require(bool ok, string problem)
        {
            if (!ok) throw new InvalidDataException($"{file}: {problem}");
        }
        Require(Weather != null && !Grounds.IsDefault && !Cells.IsDefault && !Mountains.IsDefault && !Features.IsDefault &&
            Grounds.All(g => g != null) && Cells.All(c => c != null) && Mountains.All(m => m != null), "the planet lacks a list or has an empty entry.");
        if (Weather!.Invalid() is var (field, problem)) Require(false, $"{field} {problem}");
        Require(radiusKm is >= SimulatedWeatherSettings.MinRadiusKm and <= SimulatedWeatherSettings.MaxRadiusKm,
            $"the radius of a planet must be {SimulatedWeatherSettings.MinRadiusKm} to {SimulatedWeatherSettings.MaxRadiusKm} km.");
        Require(YearDays is >= 30 and <= 5000 && Weather.DayHours * 3 <= YearDays * 24, "a year needs 30 to 5000 days, and at least 3 days of the planet.");
        Require(LandHeightM is >= 1 and <= MaxHeightM, $"land must be 1 to {MaxHeightM} m high.");
        Require(Grounds.Length <= 255 && Grounds.DistinctBy(g => g.Name).Count() == Grounds.Length, "use at most 255 kinds of ground, each with its own name.");
        foreach (var g in Grounds)
            Require(!string.IsNullOrWhiteSpace(g.Name) && g is { Reflects: >= 0.02 and <= 0.9, SoilWaterMm: >= 1 and <= 500, HeatStorage: >= 0.2 and <= 5 },
                $"ground '{g.Name}' needs a name, reflects 0.02 to 0.9, soil water 1 to 500 mm and heat storage 0.2 to 5.");
        var ids = grid.Cells.Select(c => c.CellId).ToHashSet();
        var grounds = Grounds.Select(g => g.Name).ToHashSet(StringComparer.Ordinal);
        Require(Cells.DistinctBy(c => c.CellId).Count() == Cells.Length, "a cell is painted twice.");
        foreach (var c in Cells)
            Require(ids.Contains(c.CellId) && (c.Ground == null || grounds.Contains(c.Ground)) && c.ElevationM is null or (>= 1 and <= MaxHeightM) &&
                c is not { Ground: null, ElevationM: null }, $"cell {c.CellId} is painted with an unknown ground or height.");
        Require(Mountains.DistinctBy(m => m.Name).Count() == Mountains.Length, "two mountain ranges have the same name.");
        foreach (var m in Mountains)
            Require(!string.IsNullOrWhiteSpace(m.Name) && m is { CrestM: 0 or >= 300 and <= MaxHeightM, HalfWidthKm: >= 10 and <= 2000, FootM: null or >= 0 and <= MaxHeightM,
                    Line: { IsDefault: false, Length: >= 2 } } &&
                m.Line.All(p => p is { Longitude: >= -180 and <= 180, Latitude: >= -90 and <= 90 }),
                $"mountain range '{m.Name}' needs a line of two or more points, a crest of 300 to {MaxHeightM} m (or 0 to leave the land as it is), a half width of 10 to 2000 km and a foot of 0 to {MaxHeightM} m.");
        Require(Sinking is null or { Strength: > 0 and <= 200, Contrast: > 0 and <= 60 }, "the sinking sea needs a strength from 0 to 200 and a contrast from 0 to 60.");
        Require(Features.All(f => f != null && Enum.IsDefined(f.Kind)), "the planet has an empty or unknown feature.");
        if (Features.GroupBy(f => (f.Kind, f.Name)).FirstOrDefault(g => g.Count() > 1) is { } twice)
            Require(false, $"{twice.First().Type.Title}: two are called '{twice.Key.Name}'.");
        foreach (var f in Features)
            if (f.Type.Invalid(f, this) is { } mistake) Require(false, $"{f.Type.Title}: '{f.Name}' {mistake}");
        HeightMap?.Check(file);
    }
}

public sealed record SinkingStrength(double Strength, double Contrast)
{
    /// <summary>As in the North Atlantic.</summary>
    public static SinkingStrength Usual { get; } = new(17, 13);
}
