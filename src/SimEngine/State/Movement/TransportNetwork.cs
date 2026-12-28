using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;

namespace SimEngine.State.Movement;

/// <summary>Undirected transport links joined at shared endpoints or nearby interchanges.</summary>
public sealed class TransportNetwork
{
    private readonly STRtree<TransportLink> _index = new();
    private readonly Dictionary<TransportLink, List<TransportLink>> _neighbors = [];
    private readonly double _kmPerDegree;

    public TransportNetwork(IEnumerable<TransportLink> links, int radiusKm, double interchangeKm,
        Func<TransportLink, TransportLink, bool> canInterchange)
    {
        _kmPerDegree = radiusKm * Math.PI / 180;
        foreach (var link in links)
        {
            var bounds = new Envelope();
            foreach (var p in link.Points) bounds.ExpandToInclude(p.Longitude, p.Latitude);
            _index.Insert(bounds, link);
            _neighbors.Add(link, []);
        }
        _index.Build();
        foreach (var (link, neighbors) in _neighbors)
        {
            Connect(link.Points[0]);
            if (link.Points.Length > 1) Connect(link.Points[^1]);

            void Connect(GroundPoint endpoint)
            {
                foreach (var other in Nearby(endpoint, interchangeKm))
                {
                    if (string.CompareOrdinal(link.Id, other.Id) >= 0 || neighbors.Contains(other)) continue;
                    var range = canInterchange(link, other) ? interchangeKm : 0;
                    if (!Within(endpoint, other.Points[0], other.Points[0], range) &&
                        !Within(endpoint, other.Points[^1], other.Points[^1], range)) continue;
                    neighbors.Add(other);
                    _neighbors[other].Add(link);
                }
            }
        }
    }

    public IReadOnlySet<TransportLink> Reachable(IEnumerable<TransportLink> sources,
        IReadOnlySet<string> closed, int minimumCapacity, Func<TransportLink, bool> canTransit)
    {
        var reached = new HashSet<TransportLink>();
        var queue = new Queue<TransportLink>();
        foreach (var source in sources) Visit(source);
        while (queue.TryDequeue(out var link))
            foreach (var next in _neighbors[link])
                if (canTransit(next)) Visit(next);
        return reached;

        void Visit(TransportLink link)
        {
            if (link.Capacity >= minimumCapacity && !closed.Contains(link.Id) && reached.Add(link))
                queue.Enqueue(link);
        }
    }

    public bool InRange(GroundPoint point, IReadOnlySet<TransportLink> reached, double km)
    {
        foreach (var link in Nearby(point, km))
        {
            if (!reached.Contains(link)) continue;
            var previous = link.Points[0];
            foreach (var end in link.Points)
            {
                if (Within(point, previous, end, km)) return true;
                previous = end;
            }
        }
        return false;
    }

    private IList<TransportLink> Nearby(GroundPoint point, double km)
    {
        var bounds = new Envelope(point.Coordinate);
        bounds.ExpandBy(km / LongitudeScale(point), km / _kmPerDegree);
        return _index.Query(bounds);
    }

    private double LongitudeScale(GroundPoint point) => _kmPerDegree * Math.Cos(point.Latitude * Math.PI / 180);

    // Project short distances into local kilometres and clamp to the segment.
    private bool Within(GroundPoint point, GroundPoint a, GroundPoint b, double km)
    {
        var scale = LongitudeScale(point);
        var x = (point.Longitude - a.Longitude) * scale;
        var y = (point.Latitude - a.Latitude) * _kmPerDegree;
        var dx = (b.Longitude - a.Longitude) * scale;
        var dy = (b.Latitude - a.Latitude) * _kmPerDegree;
        var lengthSquared = dx * dx + dy * dy;
        var t = lengthSquared == 0 ? 0 : Math.Clamp((x * dx + y * dy) / lengthSquared, 0, 1);
        x -= t * dx;
        y -= t * dy;
        return x * x + y * y <= km * km;
    }
}
