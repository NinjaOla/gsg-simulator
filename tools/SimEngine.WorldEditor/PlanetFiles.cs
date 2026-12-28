using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using NetTopologySuite.Geometries;
using SimEngine.Game.Weather;
using WeatherSim.Geography;

namespace SimEngine.WorldEditor;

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
        WriteTable("quake-zones.csv", "Name,RingOfFire,QuakePercent,LargestQuake,EruptionPercent,LargestEruption,South,North,West,East",
            planet.Of(FeatureKind.QuakeZone).Select(z => new object[]
            {
                z.Name, z.Value("ringOfFire") > 0 ? "yes" : "no", z.Value("quakePercent"), z.Value("largestQuake"), z.Value("eruptionPercent"), z.Value("largestEruption"),
                z.SouthWest.Latitude, z.NorthEast.Latitude, z.SouthWest.Longitude, z.NorthEast.Longitude,
            }));
        WriteTable("plates.csv", "Lat1,Lon1,Lat2,Lon2,Kind,Speed", planet.Of(FeatureKind.Plate).SelectMany(Pieces));
        WriteTable("volcanoes.csv", "Zone,Name,Lat,Lon,Weight",
            planet.Of(FeatureKind.Volcano).Select(v => new object[] { v.Group!, v.Name, v.Points[0].Latitude, v.Points[0].Longitude, v.Value("weight") }));
        using (var file = File.Create(Path.Combine(folder, "terrain.bin.gz")))
        using (var packed = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.Optimal))
            packed.Write(Terrain(project));
        if (startingWeather != null) File.Copy(startingWeather, Path.Combine(folder, "start.state"));

        void WriteTable(string name, string heading, IEnumerable<object[]> rows)
        {
            var lines = rows.Select(r => string.Join(',', r.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)))).ToList();
            if (lines.Count > 0) File.WriteAllLines(Path.Combine(folder, name), lines.Prepend(heading));
        }
    }

    /// <summary>A quake strikes near the start of a piece, so long lines are cut up. Those of Bird 2003 are at most 110 km.</summary>
    private static IEnumerable<object[]> Pieces(PlanetFeature edge)
    {
        for (var i = 1; i < edge.Points.Length; i++)
        {
            var (a, b) = (edge.Points[i - 1], edge.Points[i]);
            var km = Globe.Distance((float)a.Latitude, (float)a.Longitude, (float)b.Latitude, (float)b.Longitude) / 1000;
            var pieces = km <= 120 ? 1 : (int)Math.Ceiling(km / 50);
            var width = Math.IEEERemainder(b.Longitude - a.Longitude, 360);
            for (var k = 0; k < pieces; k++)
            {
                var (from, to) = (At(k), At(k + 1));
                yield return [from.Latitude, from.Longitude, to.Latitude, to.Longitude, edge.Group!, edge.ValueAt(i - 1)];
            }

            MapPoint At(int k) => k == 0 ? a : k == pieces ? b : new(Math.Round(Math.IEEERemainder(a.Longitude + width * k / pieces, 360), 3),
                Math.Round(a.Latitude + (b.Latitude - a.Latitude) * k / pieces, 3));
        }
    }

    /// <summary>What the grid says about the land, for drawing: the height painted or generated in the middle of a cell.</summary>
    public static int HeightOf(PlanetSpec planet, ClimateCell cell, SurfaceOverride? painted, int columns)
    {
        ArgumentNullException.ThrowIfNull(planet);
        ArgumentNullException.ThrowIfNull(cell);
        return cell.Surface == ThermalSurface.Ocean ? 0 : painted?.ElevationM ?? planet.HeightMap?.Average(cell, columns) ?? planet.LandHeightM;
    }

    internal static string Geography(WorldProject project)
    {
        var planet = project.Planet!;
        var file = new OrderedDictionary<string, object>();
        if (!planet.Mountains.IsEmpty)
            file["mountainRanges"] = new OrderedDictionary<string, object>(planet.Mountains.Select(m => KeyValuePair.Create(m.Name, (object)new
            {
                HalfWidthKm = OnEarth(m.HalfWidthKm, project.RadiusKm), MinElevation = m.FootM ?? MountainLine.UsualFootM,
                Spine = Corners(m.Line), Ridge = Ridge(planet, m.Name),
            })));
        if (!planet.Grounds.IsEmpty)
            file["groundTypes"] = new OrderedDictionary<string, object>(planet.Grounds.Select(g => KeyValuePair.Create(g.Name, (object)new
            {
                g.Reflects, g.SoilWaterMm, g.HeatStorage, g.Plants, Areas = Areas(project, g.Name).Concat(planet.Of(FeatureKind.GroundArea).Where(f => f.Group == g.Name).Select(f => Corners(f.Points))),
            })));
        // Where they form is decided by the sea and the air. These belts only leave out the equator, where nothing can turn.
        Add("hurricaneSeas", FeatureKind.HurricaneSea, Box);
        if (planet.Weather.Hurricanes && !planet.Of(FeatureKind.HurricaneSea).Any())
            file["hurricaneSeas"] = new OrderedDictionary<string, object>
            {
                ["Northern sea"] = new { South = 5, North = 33, West = -180, East = 180 },
                ["Southern sea"] = new { South = -33, North = -5, West = -180, East = 180 },
            };
        Add("lakes", FeatureKind.Lake, l => new { Surface = l.Value("surface"), Depth = l.Value("depth"), Shore = Corners(l.Points) });
        Add("iceSheets", FeatureKind.IceSheet, i => new { MinElevation = i.Value("minElevation"), Shore = Corners(i.Points) });
        Add("landBridges", FeatureKind.LandBridge, b => Corners(b.Points));
        Add("seaWalls", FeatureKind.SeaWall, w => new { w.Points[0].Latitude, West = w.Points[0].Longitude, East = w.Points[1].Longitude });
        Add("currentFronts", FeatureKind.CurrentFront, f => Corners(f.Points));
        if (planet.Of(FeatureKind.SinkingSea).Any())
        {
            var (strength, contrast) = planet.Sinking ?? SinkingStrength.Usual;
            object[] Part(string name) => [.. planet.Of(FeatureKind.SinkingSea).Where(b => b.Group == name).Select(Box)];
            file["sinkingSea"] = new { strength, contrast, sinks = Part("sinks"), returns = Part("returns"), warmSea = Part("warmSea"), salty = Part("salty") };
        }
        return JsonSerializer.Serialize(file, Plain);

        void Add(string name, FeatureKind kind, Func<PlanetFeature, object> value)
        {
            var items = planet.Of(kind).Select(f => KeyValuePair.Create(f.Name, value(f))).ToArray();
            if (items.Length > 0) file[name] = new OrderedDictionary<string, object>(items);
        }
        static object Box(PlanetFeature f) => new
        {
            South = f.SouthWest.Latitude, North = f.NorthEast.Latitude, West = f.SouthWest.Longitude, East = f.NorthEast.Longitude,
        };
    }

    /// <summary>The game does not take null for a list that is missing.</summary>
    private static readonly JsonSerializerOptions Plain = new(WorldProject.Json) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private static double[][] Corners(IEnumerable<MapPoint> points) => [.. points.Select(p => new[] { p.Latitude, p.Longitude })];

    /// <summary>The game works out the height between two points from their latitudes, so those must differ.</summary>
    private static double[][]? Ridge(PlanetSpec planet, string range)
    {
        var points = new List<double[]>();
        foreach (var ridge in planet.Of(FeatureKind.Ridge).Where(r => r.Group == range))
            for (var i = 0; i < ridge.Points.Length; i++)
            {
                var latitude = ridge.Points[i].Latitude;
                if (points.Count > 0 && points[^1][0] == latitude) latitude += latitude > 89 ? -0.01 : 0.01;
                points.Add([latitude, ridge.Points[i].Longitude, ridge.ValueAt(i)]);
            }
        return points.Count == 0 ? null : [.. points];
    }

    /// <summary>One box for each run of painted cells along a row, cut at the date line.</summary>
    private static List<double[][]> Areas(WorldProject project, string ground)
    {
        var grid = project.Scenarios[0].Environment!;
        var painted = project.Planet!.Cells.Where(c => c.Ground == ground).Select(c => c.CellId).ToHashSet();
        var areas = new List<double[][]>();
        if (painted.Count == 0) return areas;
        var columns = grid.GridColumns!.Value;
        var half = 180d / columns;
        for (var row = 0; row < grid.Cells.Length / columns; row++)
        {
            var (south, north) = Row(grid, columns, row);
            var pieces = new List<(double West, double East)>();
            foreach (var cell in grid.Cells.AsSpan(row * columns, columns))
            {
                if (!painted.Contains(cell.CellId)) continue;
                var middle = Math.IEEERemainder(cell.LongitudeE6 / 1e6, 360);
                pieces.Add((Math.Max(-180, middle - half), Math.Min(180, middle + half)));
                if (middle - half < -180.0001) pieces.Add((middle - half + 360, 180));
                if (middle + half > 180.0001) pieces.Add((-180, middle + half - 360));
            }
            pieces.Sort();
            for (var i = 0; i < pieces.Count; i++)
            {
                var (west, east) = pieces[i];
                while (i + 1 < pieces.Count && pieces[i + 1].West <= east + 0.0001) east = pieces[++i].East;
                areas.Add([[south, west], [south, east], [north, east], [north, west]]);
            }
        }
        return areas;
    }

    /// <summary>The latitudes between which a row of cells lies. The rows of Earth's grid are not all equally high.</summary>
    private static (double South, double North) Row(EnvironmentProfile grid, int columns, int row) =>
        ((row + 1) * columns >= grid.Cells.Length ? -90 : (grid.Cells[row * columns].LatitudeE6 + grid.Cells[(row + 1) * columns].LatitudeE6) / 2e6,
            row == 0 ? 90 : (grid.Cells[row * columns].LatitudeE6 + grid.Cells[(row - 1) * columns].LatitudeE6) / 2e6);

    /// <summary>Heights, land and highest points of 768 x 376 squares, from the south-west corner eastwards.</summary>
    internal static byte[] Terrain(WorldProject project)
    {
        const int n = Width * Height;
        var planet = project.Planet!;
        var grid = project.Scenarios[0].Environment!;
        var columns = grid.GridColumns!.Value;
        var painted = planet.Cells.Where(c => c.ElevationM != null).ToDictionary(c => c.CellId, c => c.ElevationM!.Value);
        var land = project.Planetary && project.PhysicalLand == null ? new byte[n] : Land(project.States, project.Planetary ? project.PhysicalLand : null);
        var map = planet.HeightMap;

        // The height painted on each square, or 0.
        var paint = new float[n];
        if (painted.Count > 0)
        {
            var west = Math.Round(grid.Cells[0].LongitudeE6 / 1e6 - 180d / columns, 5);
            for (int i = 0, row = 0; i < n; i++)
            {
                if (i % Width == 0)
                    for (row = 0; (row + 1) * columns < grid.Cells.Length && Latitude(i) <= Row(grid, columns, row).South; row++) { }
                var column = (int)((Longitude(i) - west + 720) % 360 * columns / 360) % columns;
                paint[i] = painted.GetValueOrDefault(grid.Cells[row * columns + column].CellId);
            }
        }
        float[] height = new float[n], highest = new float[n], depth = new float[n];
        if (map == null)
        {
            for (var i = 0; i < n; i++)
                if (land[i] < 128) depth[i] = SeaDepthM;
                else height[i] = paint[i] > 0 ? paint[i] : planet.LandHeightM;
            // Painted steps become slopes, the land comes down to the coast and the sea gets a shelf.
            Smooth(height, 3);
            for (var i = 0; i < n; i++) highest[i] = height[i] = Math.Max(1, height[i]);
        }
        else
        {
            var share = new float[n];
            for (var i = 0; i < n; i++)
            {
                var changed = map.CoastChanged(i, land[i]);
                if (!changed) land[i] = map.Land[i];
                var (dry, was) = (land[i] >= 128, map.Land[i] >= 128);
                height[i] = dry == was ? map.Height[i] : dry ? planet.LandHeightM : 0;
                highest[i] = dry == was ? map.Top[i] : height[i];
                if (!dry && was) depth[i] = SeaDepthM;
                if (dry && paint[i] > 0) share[i] = 1;
                else paint[i] = 0;
            }
            // Painted cells blend into the land around them. Small cells need narrower slopes, or little of the painted height would be left.
            var slope = Math.Clamp(Width / columns / 4, 1, 3);
            Smooth(share, slope);
            Smooth(paint, slope);
            for (var i = 0; i < n; i++)
                if (share[i] > 0 && land[i] >= 128)
                {
                    height[i] = Math.Max(1, height[i] * (1 - share[i]) + paint[i]);
                    highest[i] = Math.Max(height[i], highest[i] * (1 - share[i]) + paint[i]);
                }
        }
        Smooth(depth, 3);

        var ranges = planet.Mountains.Where(m => m.CrestM > 0).Select(m => (Range: new MountainRange(m.Name, OnEarth(m.HalfWidthKm, project.RadiusKm), 300,
            [.. m.Line.Select(p => ((float)p.Latitude, (float)p.Longitude))]), m.CrestM)).ToArray();
        short[] ground = new short[n], top = new short[n];
        Parallel.For(0, n, i =>
        {
            if (land[i] < 128)
            {
                var old = map != null && map.Land[i] < 128;
                ground[i] = old ? map!.Height[i] : (short)-Math.Max(30, depth[i]);
                if (old) top[i] = map!.Top[i];
                return;
            }
            double level = height[i], average = level, crest = highest[i];
            foreach (var (range, crestM) in ranges)
            {
                var near = 1 - range.DistanceKm((float)Latitude(i), (float)Longitude(i)) / range.HalfWidthKm;
                if (near <= 0 || crestM <= level) continue;
                crest = Math.Max(crest, level + (crestM - level) * near);
                average = Math.Max(average, level + (crestM - level) * near * Fullness);
            }
            ground[i] = (short)Math.Round(average);
            top[i] = (short)Math.Round(crest);
        });
        return HeightMap.Join(ground, land, top);
    }

    /// <summary>The share of each square that is land, 0 to 255. Without a separate land shape the states are the land.</summary>
    internal static byte[] Land(ImmutableArray<StateShape> states, Geometry? land) =>
        [.. Coverage(land == null ? states.Select(s => s.Shape) : [land]).Select(s => (byte)Math.Round(Math.Clamp(s, 0, 1) * 255))];

    /// <summary>Distances in <c>geography.json</c> are for a planet of Earth's size.</summary>
    private static float OnEarth(double km, int radiusKm) => (float)(km * EarthRadiusKm / radiusKm);

    private static double Latitude(int i) => -90 + (i / Width + 0.5) * 180 / Height;
    private static double Longitude(int i) => -180 + (i % Width + 0.5) * Degree;

    /// <summary>The share of each square inside the shapes, which do not overlap, from four lines across it.</summary>
    private static float[] Coverage(IEnumerable<Geometry?> shapes)
    {
        const int lines = 4;
        var share = new float[Width * Height];
        var crossings = new List<double>[Height * lines];
        foreach (var shape in shapes.OfType<Geometry>())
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

    /// <summary>Two passes of an average over this many squares each way. One is about 50 km at the equator.</summary>
    private static void Smooth(float[] values, int reach)
    {
        var size = 2 * reach + 1;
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
