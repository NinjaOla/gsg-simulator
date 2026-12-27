using System.Collections.Immutable;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Utilities;
using NetTopologySuite.Index.Quadtree;
using SimEngine.Game.Weather;
using Intersection = SimEngine.Game.Weather.Intersection;

namespace SimEngine.WorldEditor;

public static class ClimateGrid
{
    private const double Rad = Math.PI / 180;

    public static EnvironmentProfile Create(string id, int columns, bool planetary = false)
    {
        if (columns is < 4 or > 360 || columns % 2 != 0)
            throw new ArgumentException("Use an even grid width of 4..360.", nameof(columns));
        var cells = ImmutableArray.CreateBuilder<ClimateCell>(columns * columns / 2);
        var step = 360d / columns;
        uint Key(int row, int col) => (uint)(1 + row * columns + (col + columns) % columns);
        for (var row = 0; row < columns / 2; row++)
        for (var col = 0; col < columns; col++)
        {
            var lat = 90 - (row + 0.5) * step;
            var lon = -180 + (col + 0.5) * step;
            List<Link> neighbors = [new(Key(row, col - 1), 1), new(Key(row, col + 1), 1)];
            if (row > 0) neighbors.Add(new(Key(row - 1, col), 1));
            if (row + 1 < columns / 2) neighbors.Add(new(Key(row + 1, col), 1));
            cells.Add(new(Key(row, col), 0, planetary ? "Ocean" : "Oceanic", 0, planetary ? null : "Oceanic",
                (int)Math.Round(lat * 1e6), (int)Math.Round(lon * 1e6),
                planetary ? ThermalSurface.Ocean : ThermalSurface.Grassland, [], [.. neighbors.OrderBy(n => n.CellId)],
                planetary ? null : Key(row, col - 1)) { Physical = planetary ? new(0, "ocean") : null });
        }
        if (planetary)
            return new(2, id, [], cells.MoveToImmutable(), [], [])
            {
                GridColumns = columns, Materials = SurfaceMaterial.EarthLike, Planet = new(),
                Simulation = new() { ClimateBaseline = false, PhysicsFirst = true },
            };
        return new(1, id, [.. Presets.Select(p => Preset(p.Name, p.Celsius, p.Mm))], cells.MoveToImmutable(), [], [])
        {
            GridColumns = columns,
            ClimateZones = new(Presets.Select(p => KeyValuePair.Create(p.Name, new ClimateZone
            {
                Color = p.Color, Surface = p.Surface,
                TemperatureC = [.. Enumerable.Repeat((decimal)p.Celsius, 12)], RainMm = [.. Enumerable.Repeat((decimal)p.Mm, 12)],
            }))),
        };
    }

    private static readonly (string Name, int Celsius, int Mm, ThermalSurface Surface, string Color)[] Presets =
    [
        ("Oceanic", 15, 80, ThermalSurface.Grassland, "#4BA598"), ("Hot desert", 29, 5, ThermalSurface.Desert, "#E39550"),
        ("Cold desert", 5, 10, ThermalSurface.Desert, "#BD9480"),
        ("Tropical rainforest", 27, 240, ThermalSurface.Forest, "#156447"), ("Tundra", -4, 25, ThermalSurface.Grassland, "#ADB8D1"),
    ];

    public static NormalSeries Preset(string id, int celsius, int mm) =>
        new(id, [.. Enumerable.Repeat(new MonthlyNormal(celsius * 10, mm * 10), 12)]);

    public static EnvironmentProfile? Resolve(WorldProject project, Scenario scenario)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(scenario);
        return new GridCache().Resolve(project, scenario);
    }

    internal sealed record Part(uint Id, int Number, Geometry Shape);

    internal static IEnumerable<Part> Project(uint id, Geometry source)
    {
        // Equal-area cylindrical projection, matching tools/world_climate.py.
        var shape = source.Copy();
        shape.Apply(Projection.Instance);
        shape.GeometryChanged();
        if (!shape.IsValid) shape = GeometryFixer.Fix(shape);
        for (var i = 0; i < shape.NumGeometries; i++)
            yield return new(id, i, shape.GetGeometryN(i));
    }

    internal static EnvironmentProfile Compute(EnvironmentProfile profile, int columns, int radiusKm,
        Quadtree<Part> index, EnvironmentProfile source, EnvironmentProfile? previous, HashSet<int> dirty, CancellationToken token)
    {
        var radius = 1000d * radiusKm;
        var cells = profile.Cells.ToBuilder();
        var half = 180d / columns;
        double Edge(int i) => Math.Sin((cells[i].LatitudeE6 + cells[i + columns].LatitudeE6) / 2e6 * Rad);
        for (var i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            token.ThrowIfCancellationRequested();
            if (previous != null && !dirty.Contains(i))
            {
                var cached = previous.Cells[i];
                cells[i] = ReferenceEquals(c, source.Cells[i]) ? cached :
                    Combine(c, cached.AreaM2, cached.Provinces, cached.Physical?.LandFractionE6 ?? 0);
                continue;
            }
            var north = i < columns ? 1 : Edge(i - columns);
            var south = i >= cells.Count - columns ? -1 : Edge(i);
            var lon = cells[0].LongitudeE6 / 1e6 + (i % columns) * 2 * half;
            lon -= 360 * Math.Floor((lon + 180) / 360);
            var area = (long)Math.Round(radius * radius * 2 * half * Rad * (north - south));
            var areas = new Dictionary<uint, double>();
            Intersect(Math.Max(-180, lon - half), Math.Min(180, lon + half));
            if (lon - half < -180) Intersect(lon - half + 360, 180);
            if (lon + half > 180) Intersect(-180, lon + half - 360);
            void Intersect(double west, double east)
            {
                var bounds = new Envelope(west * Rad, east * Rad, south, north);
                var box = GeometryFactory.Default.ToGeometry(bounds);
                foreach (var (key, _, shape) in index.Query(bounds).Where(p => p.Shape.EnvelopeInternal.Intersects(bounds))
                    .OrderBy(p => p.Id).ThenBy(p => p.Number))
                {
                    var overlap = bounds.Contains(shape.EnvelopeInternal) ? shape.Area : shape.Intersection(box).Area;
                    areas[key] = areas.GetValueOrDefault(key) + overlap * radius * radius;
                }
            }
            areas.Remove(0, out var land);
            var fraction = land < 1 ? 0 : Math.Clamp((int)Math.Round(land / area * 1_000_000), 1, 1_000_000);
            var scale = area / Math.Max(area, areas.Values.Sum());
            ImmutableArray<Intersection> links = [.. areas.OrderBy(a => a.Key)
                .Select(a => new Intersection(a.Key, (long)(a.Value * scale))).Where(a => a.AreaM2 > 0)];
            cells[i] = Combine(c, area, links, fraction);
        }

        static ClimateCell Combine(ClimateCell c, long area, ImmutableArray<Intersection> links, int fraction)
        {
            if (c.Physical is { } original)
            {
                var physical = fraction == 0 ? new PhysicalSurface(0, "ocean") :
                    original.LandFractionE6 == 0 ? new PhysicalSurface(fraction, "land") :
                    original with { LandFractionE6 = fraction };
                return c with { AreaM2 = area, Provinces = links, Surface = physical.Surface, Physical = physical,
                    Region = physical.Surface == ThermalSurface.Grassland ? "Land" : physical.Surface.ToString() };
            }
            var surface = links.IsEmpty ? ThermalSurface.Ocean :
                links.Sum(a => a.AreaM2) < area / 2 ? ThermalSurface.Coast :
                c.Surface is ThermalSurface.Ocean or ThermalSurface.Coast ? ThermalSurface.Grassland : c.Surface;
            return c with { AreaM2 = area, Provinces = links, Surface = surface };
        }
        return profile with { Cells = cells.MoveToImmutable() };
    }

    private sealed class Projection : ICoordinateSequenceFilter
    {
        public static readonly Projection Instance = new();
        public bool Done => false;
        public bool GeometryChanged => true;
        public void Filter(CoordinateSequence seq, int i)
        {
            seq.SetX(i, seq.GetX(i) * Rad);
            seq.SetY(i, Math.Sin(seq.GetY(i) * Rad));
        }
    }

    // Sample horizontal slices of a spherical cap, then split it at the date line.
    public static Geometry Brush(double longitude, double latitude, double radiusDegrees)
    {
        if (radiusDegrees is <= 0 or > 90 || Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180)
            throw new ArgumentOutOfRangeException(nameof(radiusDegrees));
        var north = Math.Min(90, latitude + radiusDegrees);
        var south = Math.Max(-90, latitude - radiusDegrees);
        var points = new List<Coordinate>();
        var lat = latitude * Rad;
        for (var i = 0; i <= 32; i++)
        {
            var y = south + (north - south) * (1 - Math.Cos(Math.PI * i / 32)) / 2;
            var cosine = (Math.Cos(radiusDegrees * Rad) - Math.Sin(lat) * Math.Sin(y * Rad)) /
                (Math.Cos(lat) * Math.Cos(y * Rad));
            var dx = Math.Abs(latitude) == 90 ? 180 : Math.Acos(Math.Clamp(cosine, -1, 1)) / Rad;
            points.Insert(0, new(longitude - dx, y));
            points.Add(new(longitude + dx, y));
        }
        points.Add(points[0]);
        return Wrap(GeometryFactory.Default.CreatePolygon(points.ToArray()));
    }

    public static Geometry Outline(IReadOnlyList<Coordinate> vertices)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        if (vertices.Count < 3) throw new InvalidDataException("Add at least three points.");
        var ring = new Coordinate[vertices.Count + 1];
        ring[0] = vertices[0];
        for (var i = 1; i < vertices.Count; i++)
        {
            var previous = ring[i - 1].X;
            ring[i] = new(previous + Math.IEEERemainder(vertices[i].X - previous, 360), vertices[i].Y);
        }
        ring[^1] = ring[0];
        var polygon = GeometryFactory.Default.CreatePolygon(ring);
        if (!polygon.IsValid || polygon.EnvelopeInternal.Width >= 180)
            throw new InvalidDataException("Use a simple polygon less than half a globe wide.");
        return Wrap(polygon);
    }

    internal static Geometry Wrap(Polygon polygon)
    {
        var box = GeometryFactory.Default.ToGeometry(new Envelope(-180, 180, -90, 90));
        if (box.EnvelopeInternal.Contains(polygon.EnvelopeInternal)) return polygon;
        var shift = AffineTransformation.TranslationInstance(polygon.EnvelopeInternal.MinX < -180 ? 360 : -360, 0);
        return polygon.Intersection(box).Union(shift.Transform(polygon).Intersection(box));
    }
}
