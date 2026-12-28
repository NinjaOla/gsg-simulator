namespace SimEngine.State.Movement;

public readonly record struct GroundRoad(IReadOnlyList<GroundPoint> Points, decimal SpeedKph, string? LinkId = null);
public readonly record struct GroundLeg(GroundPoint End, long DurationTicks, bool OnRoad, string? LinkId = null, bool Waypoint = false);
public readonly record struct GroundSpeed(decimal Road, decimal OffRoad);
public sealed record TransportLink(string Id, string Kind, GroundPoint[] Points, int Capacity, bool CanDisable);

/// <summary>Route over mapped links with slower, line-of-sight access across open land.</summary>
public sealed class GroundRouter
{
    private readonly record struct Edge(int To, long Ticks, string? LinkId = null);
    private readonly List<GroundPoint> _points = [];
    private readonly List<List<Edge>> _edges = [];
    private readonly GroundMap _map;
    private readonly Dictionary<string, GroundSpeed> _speeds;
    public GroundMap Map => _map;
    public IReadOnlyDictionary<string, TransportLink> Links { get; }
    private readonly int _radiusKm;
    private const int WalkingKph = 3;

    public GroundRouter(GroundMap map, IEnumerable<GroundRoad> roads, int radiusKm,
        IReadOnlyDictionary<string, GroundSpeed>? speeds = null, IEnumerable<TransportLink>? links = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radiusKm);
        _speeds = speeds == null ? new() { [GroundUnit.DefaultType] = new(1, 1) } : new(speeds, StringComparer.Ordinal);
        if (_speeds.Values.Any(s => s.Road <= 0 || s.OffRoad <= 0))
            throw new ArgumentException("Ground speed factors must be positive.", nameof(speeds));
        _map = map;
        Links = (links ?? []).ToDictionary(l => l.Id, StringComparer.Ordinal);
        _radiusKm = radiusKm;
        var junctions = new Dictionary<GroundPoint, int>();
        foreach (var road in roads)
        {
            if (road.Points.Count < 2 || road.SpeedKph <= 0)
                throw new InvalidDataException("A road needs two points and a positive speed.");
            var previous = -1;
            for (var i = 0; i < road.Points.Count; i++)
            {
                var point = road.Points[i];
                if (!point.IsValid) throw new InvalidDataException("Invalid road coordinate.");
                // A crossing between two polylines is not necessarily a junction.
                var endpoint = i == 0 || i == road.Points.Count - 1;
                if (!endpoint || !junctions.TryGetValue(point, out var node))
                {
                    node = _points.Count;
                    _points.Add(point);
                    _edges.Add([]);
                    if (endpoint) junctions.Add(point, node);
                }
                if (previous >= 0 && previous != node)
                {
                    var time = Duration(_points[previous], point, road.SpeedKph);
                    _edges[previous].Add(new(node, time, road.LinkId));
                    _edges[node].Add(new(previous, time, road.LinkId));
                }
                previous = node;
            }
        }
    }

    public bool Supports(string typeId) => !string.IsNullOrEmpty(typeId) && _speeds.ContainsKey(typeId);

    public GroundLeg[]? Route(GroundPoint start, GroundPoint goal, string typeId = GroundUnit.DefaultType,
        IReadOnlySet<string>? closed = null)
    {
        if (!_speeds.TryGetValue(typeId, out var speed)) return null;
        if (!_map.CanStand(start) || !_map.CanStand(goal)) return null;
        if (start == goal) return [];
        var offRoadKph = WalkingKph * speed.OffRoad;
        var best = _map.CanWalk(start, goal) ? Duration(start, goal, offRoadKph) : long.MaxValue;
        var finish = -1;
        var costs = new long[_points.Count];
        Array.Fill(costs, long.MaxValue);
        var previous = new int[_points.Count];
        var links = new string?[_points.Count];
        Array.Fill(previous, -1);
        var queue = new PriorityQueue<int, (long Cost, int Node)>();
        foreach (var edge in Access(start, offRoadKph))
        {
            costs[edge.To] = edge.Ticks;
            queue.Enqueue(edge.To, (edge.Ticks, edge.To));
        }
        var exits = Access(goal, offRoadKph).ToDictionary(edge => edge.To, edge => edge.Ticks);
        while (queue.TryDequeue(out var node, out var priority) && priority.Cost < best)
        {
            if (priority.Cost != costs[node]) continue;
            if (exits.TryGetValue(node, out var exit) && priority.Cost + exit < best)
            {
                finish = node;
                best = priority.Cost + exit;
            }
            foreach (var edge in _edges[node])
            {
                if (edge.LinkId != null && closed?.Contains(edge.LinkId) == true) continue;
                var ticks = edge.Ticks == 0 ? 0 : Math.Max(1L, (long)(edge.Ticks / speed.Road));
                var cost = priority.Cost + ticks;
                if (cost >= costs[edge.To] || cost >= best) continue;
                costs[edge.To] = cost;
                previous[edge.To] = node;
                links[edge.To] = edge.LinkId;
                queue.Enqueue(edge.To, (cost, edge.To));
            }
        }

        if (best == long.MaxValue) return null;
        if (finish == -1) return [new(goal, best, false)];
        var result = new List<GroundLeg>();
        if (best > costs[finish]) result.Add(new(goal, best - costs[finish], false));
        for (var n = finish; n != -1; n = previous[n])
        {
            var parent = previous[n];
            var ticks = costs[n] - (parent < 0 ? 0 : costs[parent]);
            if (ticks > 0) result.Add(new(_points[n], ticks, parent >= 0, links[n]));
        }
        result.Reverse();
        return result.ToArray();
    }

    private IEnumerable<Edge> Access(GroundPoint point, decimal offRoadKph) =>
        _points.Select((p, i) => new Edge(i, Duration(point, p, offRoadKph)))
            .OrderBy(e => e.Ticks).Take(128).Where(e => _map.CanWalk(point, _points[e.To])).Take(16);

    private long Duration(GroundPoint a, GroundPoint b, decimal kph)
    {
        if (a == b) return 0;
        const double radians = Math.PI / 180;
        var x = (a.Longitude - b.Longitude) * Math.Cos((a.Latitude + b.Latitude) * radians / 2);
        var y = a.Latitude - b.Latitude;
        var metres = Math.Max(1L, (long)Math.Round(Math.Sqrt(x * x + y * y) * radians * _radiusKm * 1000));
        return Math.Max(1L, (long)(metres * (decimal)TimeSpan.TicksPerHour / (1000 * kph)));
    }
}
