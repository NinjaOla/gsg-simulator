using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using NetTopologySuite.Geometries;
using SimEngine.Game.Weather;
using WeatherSim.Geography;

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
public sealed record MountainLine(string Name, int CrestM, int HalfWidthKm, ImmutableArray<MapPoint> Line);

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

    public const int MaxHeightM = 9000;

    internal void Validate(string file, EnvironmentProfile grid, int radiusKm)
    {
        void Require(bool ok, string problem)
        {
            if (!ok) throw new InvalidDataException($"{file}: {problem}");
        }
        Require(Weather != null && !Grounds.IsDefault && !Cells.IsDefault && !Mountains.IsDefault &&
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
            Require(!string.IsNullOrWhiteSpace(m.Name) && m is { CrestM: >= 300 and <= MaxHeightM, HalfWidthKm: >= 50 and <= 1000, Line: { IsDefault: false, Length: >= 2 } } &&
                m.Line.All(p => p is { Longitude: >= -180 and <= 180, Latitude: >= -90 and <= 90 }),
                $"mountain range '{m.Name}' needs a line of two or more points, a crest of 300 to {MaxHeightM} m and a half width of 50 to 1000 km.");
    }
}

/// <summary>Writes what was painted as the files that the simulated weather reads.</summary>
public static class PlanetFiles
{
    private const int Width = PlanetData.Width, Height = PlanetData.Height, SeaDepthM = 4000, EarthRadiusKm = 6371;
    private const double Degree = 360d / Width;

    /// <summary>Average ground of a mountain range compared with its crest, about as on Earth.</summary>
    private const double Fullness = 0.6;

    /// <summary>Writes the folder <c>climate/simulated</c>. Without starting weather no game can begin.</summary>
    public static void Write(WorldProject project, string folder, string? startingWeather)
    {
        ArgumentNullException.ThrowIfNull(project);
        var planet = project.Planet ?? throw new InvalidDataException($"{project.Id} is not a planet with simulated weather.");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "simulation.json"), JsonSerializer.Serialize(planet.Weather, WorldProject.Json));
        File.WriteAllText(Path.Combine(folder, "geography.json"), Geography(project));
        using (var file = File.Create(Path.Combine(folder, "terrain.bin.gz")))
        using (var packed = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.Optimal))
            packed.Write(Terrain(project));
        if (startingWeather != null) File.Copy(startingWeather, Path.Combine(folder, "start.state"));
    }

    /// <summary>What the grid says about the land, for drawing: the height painted or generated in the middle of a cell.</summary>
    public static int HeightOf(PlanetSpec planet, ClimateCell cell)
    {
        ArgumentNullException.ThrowIfNull(planet);
        ArgumentNullException.ThrowIfNull(cell);
        return cell.Surface == ThermalSurface.Ocean ? 0 : planet.Cells.FirstOrDefault(c => c.CellId == cell.CellId)?.ElevationM ?? planet.LandHeightM;
    }

    internal static string Geography(WorldProject project)
    {
        var planet = project.Planet!;
        var file = new OrderedDictionary<string, object>();
        if (!planet.Mountains.IsEmpty)
            file["mountainRanges"] = new OrderedDictionary<string, object>(planet.Mountains.Select(m => KeyValuePair.Create(m.Name, (object)new
            {
                HalfWidthKm = OnEarth(m.HalfWidthKm, project.RadiusKm), MinElevation = 300,
                Spine = m.Line.Select(p => new[] { p.Latitude, p.Longitude }),
            })));
        if (!planet.Grounds.IsEmpty)
            file["groundTypes"] = new OrderedDictionary<string, object>(planet.Grounds.Select(g => KeyValuePair.Create(g.Name, (object)new
            {
                g.Reflects, g.SoilWaterMm, g.HeatStorage, g.Plants, Areas = Areas(project, g.Name),
            })));
        // Where they form is decided by the sea and the air. These belts only leave out the equator, where nothing can turn.
        if (planet.Weather.Hurricanes)
            file["hurricaneSeas"] = new OrderedDictionary<string, object>
            {
                ["Northern sea"] = new { South = 5, North = 33, West = -180, East = 180 },
                ["Southern sea"] = new { South = -33, North = -5, West = -180, East = 180 },
            };
        return JsonSerializer.Serialize(file, WorldProject.Json);
    }

    /// <summary>One box for each run of painted cells along a row.</summary>
    private static List<double[][]> Areas(WorldProject project, string ground)
    {
        var grid = project.Scenarios[0].Environment!;
        var painted = project.Planet!.Cells.Where(c => c.Ground == ground).Select(c => c.CellId).ToHashSet();
        var columns = grid.GridColumns!.Value;
        var half = 180d / columns;
        var areas = new List<double[][]>();
        for (var i = 0; i < grid.Cells.Length; i++)
        {
            if (!painted.Contains(grid.Cells[i].CellId)) continue;
            var first = grid.Cells[i];
            while ((i + 1) % columns != 0 && painted.Contains(grid.Cells[i + 1].CellId)) i++;
            double south = Math.Max(-90, first.LatitudeE6 / 1e6 - half), north = Math.Min(90, first.LatitudeE6 / 1e6 + half),
                west = Math.Max(-180, first.LongitudeE6 / 1e6 - half), east = Math.Min(180, grid.Cells[i].LongitudeE6 / 1e6 + half);
            areas.Add([[south, west], [south, east], [north, east], [north, west]]);
        }
        return areas;
    }

    /// <summary>Heights, land and highest points of 768 x 376 squares, from the south-west corner eastwards.</summary>
    internal static byte[] Terrain(WorldProject project)
    {
        const int n = Width * Height;
        var planet = project.Planet!;
        var grid = project.Scenarios[0].Environment!;
        var columns = grid.GridColumns!.Value;
        var painted = planet.Cells.Where(c => c.ElevationM != null).ToDictionary(c => c.CellId, c => c.ElevationM!.Value);
        var share = Coverage(project.PhysicalLand);
        var land = new byte[n];
        for (var i = 0; i < n; i++) land[i] = (byte)Math.Round(Math.Clamp(share[i], 0, 1) * 255);

        float[] height = new float[n], depth = new float[n];
        for (var i = 0; i < n; i++)
        {
            if (land[i] < 128)
            {
                depth[i] = SeaDepthM;
                continue;
            }
            var row = Math.Min(columns / 2 - 1, (int)((90 - Latitude(i)) * columns / 360));
            var column = (int)((Longitude(i) + 180) * columns / 360);
            height[i] = painted.GetValueOrDefault(grid.Cells[row * columns + column].CellId, planet.LandHeightM);
        }
        // Painted steps become slopes, the land comes down to the coast and the sea gets a shelf.
        Smooth(height);
        Smooth(depth);

        var ranges = planet.Mountains.Select(m => (Range: new MountainRange(m.Name, OnEarth(m.HalfWidthKm, project.RadiusKm), 300,
            [.. m.Line.Select(p => ((float)p.Latitude, (float)p.Longitude))]), m.CrestM)).ToArray();
        short[] ground = new short[n], top = new short[n];
        Parallel.For(0, n, i =>
        {
            if (land[i] < 128)
            {
                ground[i] = (short)-Math.Max(30, depth[i]);
                return;
            }
            double level = Math.Max(1, height[i]), highest = level, average = level;
            foreach (var (range, crest) in ranges)
            {
                var near = 1 - range.DistanceKm((float)Latitude(i), (float)Longitude(i)) / range.HalfWidthKm;
                if (near <= 0 || crest <= level) continue;
                highest = Math.Max(highest, level + (crest - level) * near);
                average = Math.Max(average, level + (crest - level) * near * Fullness);
            }
            ground[i] = (short)Math.Round(average);
            top[i] = (short)Math.Round(highest);
        });
        var bytes = new byte[n * 5];
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(ground.AsSpan()).CopyTo(bytes);
        land.CopyTo(bytes, n * 2);
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(top.AsSpan()).CopyTo(bytes.AsSpan(n * 3));
        return bytes;
    }

    /// <summary>Distances in <c>geography.json</c> are for a planet of Earth's size.</summary>
    private static float OnEarth(double km, int radiusKm) => (float)(km * EarthRadiusKm / radiusKm);

    private static double Latitude(int i) => -90 + (i / Width + 0.5) * 180 / Height;
    private static double Longitude(int i) => -180 + (i % Width + 0.5) * Degree;

    /// <summary>The share of each square inside the shape, from four lines across it.</summary>
    private static float[] Coverage(Geometry? shape)
    {
        const int lines = 4;
        var share = new float[Width * Height];
        if (shape == null) return share;
        var crossings = new List<double>[Height * lines];
        for (var g = 0; g < shape.NumGeometries; g++)
        {
            if (shape.GetGeometryN(g) is not Polygon polygon) continue;
            Ring(polygon.ExteriorRing);
            foreach (var hole in polygon.InteriorRings) Ring(hole);
        }
        for (var line = 0; line < crossings.Length; line++)
        {
            if (crossings[line] is not { } at) continue;
            at.Sort();
            for (var k = 1; k < at.Count; k += 2)
            {
                double from = Math.Max(0, at[k - 1]), to = Math.Min(Width, at[k]);
                for (var x = (int)from; x < to; x++)
                    share[line / lines * Width + x] += (float)((Math.Min(to, x + 1) - Math.Max(from, x)) / lines);
            }
        }
        return share;

        void Ring(LineString ring)
        {
            var points = ring.CoordinateSequence;
            for (var i = 1; i < points.Count; i++)
            {
                double a = (points.GetY(i - 1) + 90) * crossings.Length / 180, b = (points.GetY(i) + 90) * crossings.Length / 180;
                var last = Math.Min(crossings.Length, (int)Math.Ceiling(Math.Max(a, b) - 0.5));
                for (var line = Math.Max(0, (int)Math.Ceiling(Math.Min(a, b) - 0.5)); line < last; line++)
                {
                    var t = (line + 0.5 - a) / (b - a);
                    (crossings[line] ??= []).Add((points.GetX(i - 1) * (1 - t) + points.GetX(i) * t + 180) / Degree);
                }
            }
        }
    }

    /// <summary>Two passes of an average over about 350 km each way at the equator.</summary>
    private static void Smooth(float[] values)
    {
        const int reach = 3, size = 2 * reach + 1;
        var other = new float[values.Length];
        for (var pass = 0; pass < 2; pass++)
        {
            Parallel.For(0, Height, y =>
            {
                for (var x = 0; x < Width; x++)
                {
                    float sum = 0;
                    for (var k = -reach; k <= reach; k++) sum += values[y * Width + (x + k + Width) % Width];
                    other[y * Width + x] = sum / size;
                }
            });
            Parallel.For(0, Height, y =>
            {
                for (var x = 0; x < Width; x++)
                {
                    float sum = 0;
                    for (var k = -reach; k <= reach; k++) sum += other[Math.Clamp(y + k, 0, Height - 1) * Width + x];
                    values[y * Width + x] = sum / size;
                }
            });
        }
    }
}
