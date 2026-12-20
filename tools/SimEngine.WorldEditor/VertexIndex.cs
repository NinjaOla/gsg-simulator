using System.Collections.Immutable;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Quadtree;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Union;

namespace SimEngine.WorldEditor;

public readonly record struct RingId(uint State, int Part, int Hole);
public sealed record BorderSegment(RingId Ring, int Index, Coordinate Start, Coordinate End);
public sealed record VertexSelection(Coordinate Point, bool Insert, bool Coastal,
    ImmutableArray<BorderSegment> Segments, ImmutableArray<Coordinate> Neighbors)
{
    public IEnumerable<uint> States => Segments.Select(s => s.Ring.State).Distinct();
}

public sealed class VertexIndex
{
    private const double Scale = 10_000_000; // SharedEdgeAdjacencyBuilder snap grid
    private sealed record Part(Envelope Bounds, Lazy<STRtree<BorderSegment>> Edges);
    private readonly Quadtree<Part> _parts = new();
    private readonly Dictionary<uint, List<Part>> _byState = [];
    private ImmutableArray<StateShape> _states = [];

    public VertexIndex(WorldProject project) => Refresh(project);

    public void Refresh(WorldProject project, EditChanges? edit = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        foreach (var change in EditChanges.Shapes(_states, project.States, edit))
        {
            if (_byState.Remove(change.Id, out var old))
                foreach (var index in old) _parts.Remove(index.Bounds, index);
            if (change.After is not { } shape) continue;
            var parts = _byState[change.Id] = [];
            for (var p = 0; p < shape.NumGeometries; p++)
            {
                var polygon = (Polygon)shape.GetGeometryN(p);
                var part = p;
                var index = new Part(polygon.EnvelopeInternal, new(() => Edges(change.Id, part, polygon)));
                parts.Add(index);
                _parts.Insert(index.Bounds, index);
            }
        }
        _states = project.States;
    }

    private static STRtree<BorderSegment> Edges(uint state, int part, Polygon polygon)
    {
        var edges = new STRtree<BorderSegment>();
        Add(polygon.ExteriorRing, -1);
        for (var h = 0; h < polygon.NumInteriorRings; h++) Add(polygon.GetInteriorRingN(h), h);
        edges.Build();
        return edges;

        void Add(LineString ring, int hole)
        {
            var points = ring.Coordinates;
            for (var i = 0; i + 1 < points.Length; i++)
                if (!points[i].Equals2D(points[i + 1]))
                    edges.Insert(new(points[i], points[i + 1]), new(new(state, part, hole), i, points[i], points[i + 1]));
        }
    }

    public IEnumerable<BorderSegment> Near(Coordinate point, double degrees)
    {
        ArgumentNullException.ThrowIfNull(point);
        var box = new Envelope(point);
        box.ExpandBy(degrees);
        foreach (var edge in Query(box)) yield return edge;
        if (box.MinX <= -180 || box.MaxX >= 180)
        {
            box.Translate(point.X < 0 ? 360 : -360, 0);
            foreach (var edge in Query(box)) yield return edge;
        }
    }

    private IEnumerable<BorderSegment> Query(Envelope box) =>
        _parts.Query(box).Where(p => p.Bounds.Intersects(box)).SelectMany(p => p.Edges.Value.Query(box));

    private static (long X, long Y) Key(Coordinate p) =>
        ((long)Math.Round((p.X == 180 ? -180 : p.X) * Scale), (long)Math.Round(p.Y * Scale));

    private static Coordinate Local(Coordinate point, Coordinate origin) =>
        Math.Abs(point.X - origin.X) <= 180 ? point :
            new(origin.X + Math.IEEERemainder(point.X - origin.X, 360), point.Y);

    private static bool Interior(Coordinate point, BorderSegment edge)
    {
        var a = edge.Start;
        var b = edge.End;
        var p = Local(point, a);
        var ax = (long)Math.Round(a.X * Scale);
        var ay = (long)Math.Round(a.Y * Scale);
        var bx = (long)Math.Round(b.X * Scale);
        var by = (long)Math.Round(b.Y * Scale);
        var x = (long)Math.Round(p.X * Scale);
        var y = (long)Math.Round(p.Y * Scale);
        return x >= Math.Min(ax, bx) && x <= Math.Max(ax, bx) && y >= Math.Min(ay, by) && y <= Math.Max(ay, by)
            && (x, y) != (ax, ay) && (x, y) != (bx, by)
            && (Int128)(x - ax) * (by - ay) == (Int128)(y - ay) * (bx - ax);
    }

    public VertexSelection Select(Coordinate point)
    {
        ArgumentNullException.ThrowIfNull(point);
        var nearby = Near(point, 1e-7).Distinct().ToArray();
        var vertex = nearby.Select(s => s.Start).FirstOrDefault(v => Key(v) == Key(point));
        var anchor = vertex ?? point;
        var incident = new List<BorderSegment>();
        var rays = new List<Coordinate>();
        foreach (var edge in nearby)
        {
            var start = Key(edge.Start) == Key(anchor);
            var end = Key(edge.End) == Key(anchor);
            var distance = new LineSegment(edge.Start, edge.End).Distance(Local(anchor, edge.Start));
            if (!start && !end && !Interior(anchor, edge) && distance > 1e-12)
            {
                if (distance < 1e-7) throw Ambiguous();
                continue;
            }
            if (start && end) throw Ambiguous();
            incident.Add(edge);
            if (!start) rays.Add(Local(edge.Start, anchor));
            if (!end) rays.Add(Local(edge.End, anchor));
        }
        if (incident.Count == 0) throw new InvalidDataException("Select a vertex or edge first.");
        var neighbors = new List<Coordinate>();
        var coastal = false;
        while (rays.Count > 0)
        {
            var nearest = rays.MinBy(p => p.Distance(anchor))!;
            var count = rays.RemoveAll(p => Key(p) == Key(nearest) ||
                Interior(nearest, new(default, 0, anchor, p)));
            if (count > 2) throw Ambiguous();
            coastal |= count == 1;
            neighbors.Add(nearest);
        }
        if (incident.GroupBy(e => e.Ring).Any(g => g.Count() > 2)) throw Ambiguous();
        return new(anchor, vertex == null, coastal, [.. incident], [.. neighbors]);

        static InvalidDataException Ambiguous() => new("Ambiguous boundary. Repair overlapping or nearly coincident edges first.");
    }

    public WorldProject Edit(WorldProject project, VertexSelection selection, Coordinate? destination)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(selection);
        if (_states != project.States) throw new InvalidDataException("Geometry changed. Select the vertex again.");
        WorldEdits.CheckGeography(project, selection.Coastal);
        if (destination == null && selection.Insert) throw new InvalidDataException("Select an existing vertex to delete.");
        if (destination != null && (!(Math.Abs(destination.X) <= 180) || !(Math.Abs(destination.Y) <= 90)))
            throw new InvalidDataException("Move inside the map.");
        var states = project.States.ToBuilder();
        var affected = selection.States.ToHashSet();
        for (var i = 0; i < states.Count; i++)
        {
            if (!affected.Contains(states[i].Id)) continue;
            var shape = states[i].Shape!;
            var parts = new List<Geometry>();
            var wrap = false;
            for (var p = 0; p < shape.NumGeometries; p++)
            {
                var polygon = (Polygon)shape.GetGeometryN(p);
                var segments = selection.Segments.Where(s => s.Ring.State == states[i].Id && s.Ring.Part == p).ToArray();
                if (segments.Length == 0) { parts.Add(polygon); continue; }
                var shell = Update((LinearRing)polygon.ExteriorRing, -1);
                var holes = polygon.Holes.Select(Update).ToArray();
                var changed = polygon.Factory.CreatePolygon(shell, holes);
                if (!changed.IsValid || changed.Area <= 0)
                    throw new InvalidDataException("Invalid ring: check for crossing edges, collapsed islands or holes outside land.");
                var box = changed.EnvelopeInternal;
                if (box.MinX < -180 || box.MaxX > 180)
                {
                    wrap = true;
                    parts.Add(ClimateGrid.Wrap(changed));
                }
                else parts.Add(changed);

                LinearRing Update(LinearRing ring, int hole)
                {
                    var edits = segments.Where(s => s.Ring.Hole == hole).ToDictionary(s => s.Index);
                    if (edits.Count == 0) return ring;
                    var points = ring.Coordinates;
                    var output = new List<Coordinate>();
                    for (var j = 0; j < points.Length - 1; j++)
                    {
                        if (!edits.TryGetValue(j, out var edge)) { output.Add(points[j]); continue; }
                        var start = Key(points[j]) == Key(selection.Point);
                        var end = Key(points[j + 1]) == Key(selection.Point);
                        if (!start) output.Add(points[j]);
                        // Preserve the nearest T-split on each side of an unequal shared segment.
                        var splits = selection.Neighbors.Where(n => Interior(n, edge))
                            .Select(n => Local(n, points[j])).OrderBy(n => n.Distance(points[j])).ToArray();
                        var length = Local(selection.Point, points[j]).Distance(points[j]);
                        output.AddRange(splits.Where(n => n.Distance(points[j]) < length));
                        if (!end && destination != null) output.Add(Local(destination, points[j]));
                        output.AddRange(splits.Where(n => n.Distance(points[j]) > length));
                    }
                    for (var j = output.Count - 1; j > 0; j--)
                        if (Key(output[j]) == Key(output[j - 1])) output.RemoveAt(j);
                    if (output.Count > 1 && Key(output[^1]) == Key(output[0])) output.RemoveAt(output.Count - 1);
                    if (output.DistinctBy(Key).Count() < 3)
                        throw new InvalidDataException("Keep at least three distinct vertices in each ring.");
                    output.Add(output[0]);
                    return ring.Factory.CreateLinearRing([.. output]);
                }
            }
            var result = wrap ? UnaryUnionOp.Union(parts) : shape.Factory.BuildGeometry(parts);
            if (result is not (Polygon or MultiPolygon) || !result.IsValid || result.IsEmpty)
                throw new InvalidDataException("Overlapping or invalid polygon parts.");
            states[i] = states[i] with { Shape = result };
        }
        var next = states.MoveToImmutable();
        var changes = EditChanges.Shapes(project.States, next);
        if (!selection.Coastal && !EditChanges.SameLand(changes))
            throw new InvalidDataException("An inland edit must not open a crack or move the coast.");
        foreach (var change in changes)
        {
            var shape = change.After!;
            foreach (var other in next)
            {
                if (other.Id == change.Id || other.Shape is not { } neighbor ||
                    !shape.EnvelopeInternal.Intersects(neighbor.EnvelopeInternal)) continue;
                if (shape.Intersection(neighbor).Area > 1e-12)
                    throw new InvalidDataException($"Border overlaps state {other.Name}.");
            }
        }
        return project with { States = next, RebuildGrid = true };
    }
}
