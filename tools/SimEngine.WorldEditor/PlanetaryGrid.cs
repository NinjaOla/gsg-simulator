using System.Collections.Immutable;
using NetTopologySuite.Geometries;
using SimEngine.Game.Weather;

namespace SimEngine.WorldEditor;

public static class PlanetaryGrid
{
    internal static EnvironmentProfile Compile(EnvironmentProfile profile, ImmutableArray<SurfaceOverride> overrides)
    {
        var cells = profile.Cells.ToBuilder();
        var indices = new Dictionary<uint, int>();
        for (var i = 0; i < cells.Count; i++)
            if (!indices.TryAdd(cells[i].CellId, i)) throw new InvalidDataException($"Duplicate cell {cells[i].CellId}.");
        var changed = new HashSet<uint>();
        foreach (var edit in overrides)
        {
            if (edit == null || !indices.TryGetValue(edit.CellId, out var i) || !changed.Add(edit.CellId) ||
                edit is { ElevationM: null, MaterialId: null } ||
                edit.ElevationM is < 0 or > 9000 || edit.MaterialId != null &&
                !profile.Materials.Any(m => !m.Ocean && m.Id == edit.MaterialId))
                throw new InvalidDataException($"Invalid surface override for cell {edit?.CellId}.");
            var physical = cells[i].Physical!;
            if (physical.LandFractionE6 == 0) continue;
            cells[i] = cells[i] with { Physical = physical with
            {
                ElevationM = edit.ElevationM ?? physical.ElevationM,
                MaterialId = edit.MaterialId ?? physical.MaterialId,
            } };
        }
        var edges = new Dictionary<(uint, uint), AirCrossing>();
        foreach (var edge in profile.Crossings)
        {
            if (edge == null || !indices.TryGetValue(edge.A, out var i) ||
                !cells[i].Neighbors.Any(n => n.CellId == edge.B) ||
                !edges.TryAdd(Pair(edge.A, edge.B), edge))
                throw new InvalidDataException($"Duplicate or missing crossing link: {edge}.");
        }
        foreach (var a in cells)
        foreach (var link in a.Neighbors)
        {
            if (a.CellId >= link.CellId) continue;
            if (!indices.TryGetValue(link.CellId, out var index))
                throw new InvalidDataException($"Unknown neighbour {link.CellId}.");
            var b = cells[index];
            var first = a.Physical!.ElevationM;
            var second = b.Physical!.ElevationM;
            var relief = Math.Abs(first - second);
            if (relief >= 500)
                edges.TryAdd((a.CellId, b.CellId), new(a.CellId, b.CellId, Math.Min(70, relief / 40), 0)
                    { CrestM = Math.Max(first, second) });
        }
        return profile with { Cells = cells.MoveToImmutable(), Crossings = [.. edges.OrderBy(e => e.Key).Select(e => e.Value)] };
    }

    internal static (uint, uint) Pair(uint a, uint b) => a < b ? (a, b) : (b, a);

    public static IReadOnlyCollection<(uint A, uint B)> CrossedLinks(EnvironmentProfile profile, IReadOnlyList<Coordinate> path)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(path);
        if (path.Count < 2 || path.Any(p => p.X is not (>= -180 and <= 180) || p.Y is not (>= -90 and <= 90)))
            throw new InvalidDataException("Draw a range with at least two longitude/latitude points.");
        var cells = profile.Cells.ToDictionary(c => c.CellId);
        var result = new HashSet<(uint, uint)>();
        static double Near(double x, double origin) => origin + Math.IEEERemainder(x - origin, 360);
        for (var k = 1; k < path.Count; k++)
        {
            var start = path[k - 1];
            var end = new Coordinate(Near(path[k].X, start.X), path[k].Y);
            var line = new LineSegment(start, end);
            foreach (var a in profile.Cells)
            foreach (var link in a.Neighbors)
            {
                if (link.CellId <= a.CellId) continue;
                var b = cells[link.CellId];
                var x = Near(a.LongitudeE6 / 1e6, (start.X + end.X) / 2);
                var left = new Coordinate(x, a.LatitudeE6 / 1e6);
                var right = new Coordinate(Near(b.LongitudeE6 / 1e6, x), b.LatitudeE6 / 1e6);
                if (line.OrientationIndex(left) * line.OrientationIndex(right) < 0 &&
                    line.Intersection(new LineSegment(left, right)) != null)
                    result.Add((a.CellId, b.CellId));
            }
        }
        return result;
    }
}
