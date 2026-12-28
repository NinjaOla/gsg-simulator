using System.Collections.Immutable;
using System.Text.Json.Serialization;
using NetTopologySuite.Geometries;

namespace SimEngine.WorldEditor;

[JsonConverter(typeof(JsonStringEnumConverter<FeatureKind>))]
public enum FeatureKind { GroundArea, Ridge, Lake, IceSheet, HurricaneSea, CurrentFront, SinkingSea, LandBridge, SeaWall, Plate, QuakeZone, Volcano }

/// <summary>A box is kept as its south-west and north-east corner. Its east can be over 180.</summary>
public enum FeatureShape { Area, Line, Points, Box }

/// <summary>Something drawn on a planet for its simulated weather. <see cref="FeatureType"/> says what each kind consists of.</summary>
/// <param name="Name">Unique among features of the same kind.</param>
public sealed record PlanetFeature(FeatureKind Kind, string Name, ImmutableArray<MapPoint> Points)
{
    /// <summary>What it belongs to: a kind of ground, a mountain range, a quake zone, a kind of plate edge or a part of the sinking sea.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Group { get; init; }

    /// <summary>By <see cref="FeatureField.Name"/>. A missing one has its usual value.</summary>
    public ImmutableSortedDictionary<string, double> Values { get; init; } = ImmutableSortedDictionary<string, double>.Empty;

    /// <summary>The first value again, but for each point: heights along a ridge, or speeds along a plate edge. Empty = the same everywhere.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<double> Along { get; init; }

    [JsonIgnore] public FeatureType Type => FeatureType.Of(Kind);
    [JsonIgnore] public MapPoint SouthWest => Points[0];
    [JsonIgnore] public MapPoint NorthEast => Points[1];

    public double Value(string field) => Values.TryGetValue(field, out var value) ? value : Type.Fields.First(f => f.Name == field).Usual;
    /// <summary>Whether an outline runs along the whole edge of the map, as around a pole.</summary>
    [JsonIgnore] public bool SpansMap => Points.Zip(Points.Skip(1).Append(Points[0])).Any(e => Math.Abs(e.First.Longitude - e.Second.Longitude) > 180);

    /// <summary>The same feature elsewhere. With another number of points, values along it are replaced by their average.</summary>
    public PlanetFeature WithPoints(ImmutableArray<MapPoint> points) => this with
    {
        Points = points, Along = Along.IsDefaultOrEmpty || Along.Length == points.Length ? Along : default,
        Values = Along.IsDefaultOrEmpty || Along.Length == points.Length ? Values : Values.SetItem(Type.Fields[0].Name, Math.Round(Along.Average(), 1)),
    };

    internal double ValueAt(int point) => Along.IsDefaultOrEmpty ? Value(Type.Fields[0].Name) : Along[point];
}

public sealed record FeatureField(string Name, string Label, double Min, double Max, double Usual, bool YesNo = false);

/// <summary>How one kind of feature is drawn, and which values it has.</summary>
/// <param name="One">What a single one is called.</param>
/// <param name="GroupLabel">Set if each belongs to something. <see cref="GroupsOf"/> lists the choices.</param>
/// <param name="PerPoint">Whether the first value can differ from point to point.</param>
public sealed record FeatureType(FeatureKind Kind, string Title, string One, FeatureShape Shape, int Least, int Most, string Hint,
    ImmutableArray<FeatureField> Fields, string? GroupLabel = null, bool PerPoint = false)
{
    /// <summary>Kinds of plate edge (Bird 2003).</summary>
    private static readonly ImmutableArray<string> Edges = ["SUB", "OCB", "CCB", "OTF", "CTF", "OSR", "CRB"];
    private static readonly ImmutableArray<string> SinkingParts = ["sinks", "returns", "warmSea", "salty"];

    public static ImmutableArray<FeatureType> All { get; } =
    [
        new(FeatureKind.GroundArea, "Ground outlines", "Outline", FeatureShape.Area, 3, 500,
            "Click the corners of an area with one kind of ground. It lies on top of painted cells of the same kind.", [], "Ground"),
        new(FeatureKind.Ridge, "Ridges", "Ridge", FeatureShape.Line, 2, 200,
            "Click along the crest of a mountain range that is too thin for the height map. It should not run exactly east.",
            [new("height", "Height (m)", 0, 9000, 1500)], "Mountains", PerPoint: true),
        new(FeatureKind.Lake, "Lakes", "Lake", FeatureShape.Area, 3, 500,
            "Click the shore, on land. Squares are about 50 km, so a narrower lake does not show.",
            [new("surface", "Surface (m)", -500, 9000, 100), new("depth", "Depth (m)", 1, 10000, 50)]),
        new(FeatureKind.IceSheet, "Ice sheets", "Ice", FeatureShape.Area, 3, 500,
            "Click an outline. All land in it above the height is ice that never melts.", [new("minElevation", "Above (m)", 0, 9000, 0)]),
        new(FeatureKind.HurricaneSea, "Hurricane seas", "Sea", FeatureShape.Box, 2, 2,
            "Click two corners. Hurricanes can start here if the sea is warm enough. Without any, two belts north and south of the equator are used.", []),
        new(FeatureKind.CurrentFront, "Current fronts", "Front", FeatureShape.Line, 2, 200,
            "Click a line from west to east that never turns south. Sea water does not cross it: a warm current leaves its coast there.", []),
        new(FeatureKind.SinkingSea, "Sinking sea", "Box", FeatureShape.Box, 2, 2,
            "Click two corners. Cold water sinks in one part and returns in another, and pulls warm water after it. It needs sinks, returns and warmSea.", [], "Part"),
        new(FeatureKind.LandBridge, "Land bridges", "Bridge", FeatureShape.Points, 1, 200,
            "Click points on land that is too narrow for the 200 km grid but keeps two seas apart.", []),
        new(FeatureKind.SeaWall, "Sea walls", "Wall", FeatureShape.Line, 2, 2,
            "Click the west and east end. Waves cannot cross the line between them, which runs straight east.", []),
        new(FeatureKind.Plate, "Plate edges", "Edge", FeatureShape.Line, 2, 5000,
            "Click along the edge of two plates. Quakes also need a quake zone around it. SUB, OCB and CCB collide, OTF and CTF slide, OSR and CRB move apart.",
            [new("speed", "Speed (mm/year)", 0, 300, 40)], "Kind", PerPoint: true),
        new(FeatureKind.QuakeZone, "Quake zones", "Zone", FeatureShape.Box, 2, 2,
            "Click two corners. The chances are for plate edges and volcanoes inside. Where zones overlap, the first counts.",
            [
                new("quakePercent", "Quakes, %/day", 0, 100, 0.5), new("largestQuake", "Largest quake", 0, 9.5, 8.5),
                new("eruptionPercent", "Eruptions, %/day", 0, 100, 0.1), new("largestEruption", "Largest eruption", 0, 8, 6),
                new("ringOfFire", "Ring of fire", 0, 1, 0, YesNo: true),
            ]),
        new(FeatureKind.Volcano, "Volcanoes", "Volcano", FeatureShape.Points, 1, 1,
            "Click its place. A zone with a chance of eruptions picks one of its volcanoes, those with more weight more often.",
            [new("weight", "Weight", 0.01, 1000, 1)], "Zone"),
    ];

    public static FeatureType Of(FeatureKind kind) => All[(int)kind];

    /// <summary>What a feature of this kind can belong to.</summary>
    public ImmutableArray<string> GroupsOf(PlanetSpec planet)
    {
        ArgumentNullException.ThrowIfNull(planet);
        return Kind switch
        {
            FeatureKind.GroundArea => [.. planet.Grounds.Select(g => g.Name)],
            FeatureKind.Ridge => [.. planet.Mountains.Select(m => m.Name)],
            FeatureKind.Volcano => [.. planet.Of(FeatureKind.QuakeZone).Select(z => z.Name)],
            FeatureKind.SinkingSea => SinkingParts,
            FeatureKind.Plate => Edges,
            _ => [],
        };
    }

    /// <summary>The first mistake in a feature, or null.</summary>
    internal string? Invalid(PlanetFeature feature, PlanetSpec planet)
    {
        if (string.IsNullOrWhiteSpace(feature.Name) || feature.Name.IndexOfAny([',', '\n', '\r']) >= 0) return "needs a name without a comma.";
        if (feature.Points.IsDefault || feature.Points.Length < Least || feature.Points.Length > Most)
            return Least == Most ? $"needs {Least} point{(Least == 1 ? "" : "s")}." : $"needs {Least} to {Most} points.";
        if (feature.Values == null || feature.Values.Keys.FirstOrDefault(k => !Fields.Any(f => f.Name == k)) != null) return "has an unknown value.";
        foreach (var field in Fields)
            if (feature.Value(field.Name) is var value && !(value >= field.Min && value <= field.Max)) return $"needs {field.Label} {field.Min} to {field.Max}.";
        if (!feature.Along.IsDefaultOrEmpty && (!PerPoint || feature.Along.Length != feature.Points.Length ||
            feature.Along.Any(v => !(v >= Fields[0].Min && v <= Fields[0].Max)))) return $"needs one {Fields[0].Label} for each point.";
        if (GroupLabel != null && (feature.Group == null || !GroupsOf(planet).Contains(feature.Group)))
            return Kind switch
            {
                FeatureKind.Volcano => "needs a quake zone. Draw one first.",
                FeatureKind.Ridge => "needs a mountain range. Draw one first.",
                FeatureKind.GroundArea => "needs a kind of ground. Make one first.",
                _ => $"has the unknown {GroupLabel} '{feature.Group}'.",
            };
        if (Shape == FeatureShape.Box)
        {
            var (a, b) = (feature.SouthWest, feature.NorthEast);
            if (!(a.Latitude >= -90 && a.Latitude < b.Latitude && b.Latitude <= 90)) return "needs a south below its north, from -90 to 90.";
            var (west, east) = Kind switch { FeatureKind.SinkingSea => (-180, 180), FeatureKind.HurricaneSea => (-180, 540), _ => (-360, 540) };
            if (!(a.Longitude >= west && a.Longitude < b.Longitude && b.Longitude <= east && b.Longitude - a.Longitude <= 360))
                return $"needs a west below its east, from {west} to {east}." + (Kind == FeatureKind.SinkingSea ? " Use two boxes to cross the date line." : "");
            return Kind == FeatureKind.HurricaneSea && a.Longitude > 180 ? "needs a west of at most 180." : null;
        }
        if (!feature.Points.All(p => p is { Longitude: >= -180 and <= 180, Latitude: >= -90 and <= 90 })) return "has a point outside the map.";
        if (Kind == FeatureKind.CurrentFront)
            for (var i = 1; i < feature.Points.Length; i++)
                if (feature.Points[i].Latitude < feature.Points[i - 1].Latitude ||
                    Math.IEEERemainder(feature.Points[i].Longitude - feature.Points[i - 1].Longitude, 360) <= 0) return "must run east, and never south.";
        if (Kind == FeatureKind.SeaWall && !(feature.Points[0].Longitude < feature.Points[1].Longitude && feature.Points[1].Longitude < 180))
            return "must run from west to east, and cannot cross the date line.";
        return null;
    }

    /// <summary>Turns clicked points into the ones to keep: corners in the right order, and no outline across the date line.</summary>
    public ImmutableArray<MapPoint> Draw(IReadOnlyList<Coordinate> clicked)
    {
        ArgumentNullException.ThrowIfNull(clicked);
        if (clicked.Count < Least) throw new InvalidDataException($"Click {Least} or more points first.");
        if (Shape == FeatureShape.Box)
        {
            var width = Math.IEEERemainder(clicked[1].X - clicked[0].X, 360);
            var west = width > 0 ? clicked[0].X : clicked[1].X;
            return [Point(west, Math.Min(clicked[0].Y, clicked[1].Y)), Point(west + Math.Abs(width), Math.Max(clicked[0].Y, clicked[1].Y))];
        }
        if (Shape == FeatureShape.Area)
        {
            for (var i = 0; i < clicked.Count; i++)
                if (Math.Abs(clicked[i].X - clicked[(i + 1) % clicked.Count].X) > 180)
                    throw new InvalidDataException("An outline cannot cross the date line. Draw one on each side.");
            ClimateGrid.Outline(clicked);
        }
        if (Kind != FeatureKind.SeaWall) return [.. clicked.Select(p => Point(p.X, p.Y))];
        var latitude = (clicked[0].Y + clicked[1].Y) / 2;
        return [Point(Math.Min(clicked[0].X, clicked[1].X), latitude), Point(Math.Max(clicked[0].X, clicked[1].X), latitude)];

        // 0.001 degrees is about 100 m. The rest is only noise from the mouse.
        static MapPoint Point(double x, double y) => new(Math.Round(x, 3), Math.Round(y, 3));
    }
}
