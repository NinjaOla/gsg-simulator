using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Movement;

namespace SimEngine.Game.Units;

internal sealed class SupplyNetwork
{
    private readonly GroundMap _map;
    private readonly TransportNetwork _network;
    private readonly Dictionary<EntityId, HashSet<TransportLink>> _endpoints = [];

    internal SupplyNetwork(GroundRouter router, int radiusKm)
    {
        _map = router.Map;
        _network = new TransportNetwork(router.Links.Values, radiusKm, 3,
            (a, b) => Hub(a) || Hub(b) || (a.Kind == "rail") != (b.Kind == "rail"));
        foreach (var link in router.Links.Values)
        {
            Index(link.Points[0]);
            if (!Hub(link)) Index(link.Points[^1]);

            void Index(GroundPoint point)
            {
                foreach (var province in _map.ProvincesAt(point))
                {
                    if (!_endpoints.TryGetValue(province.AsEntity(), out var links))
                        _endpoints.Add(province.AsEntity(), links = []);
                    links.Add(link);
                }
            }
        }
    }

    private static bool Hub(TransportLink link) => link.Kind is "port" or "airport";

    internal SupplySources Sources(RelationshipGraph relationships, EntityId country)
    {
        var capitals = relationships.GetOutbound(country, RelationshipLabel.HasCapital)
            .Where(p => relationships.Contains(country, RelationshipLabel.Owns, p)).ToHashSet();
        var sources = new List<TransportLink>();
        foreach (var province in relationships.GetOutbound(country, RelationshipLabel.Owns))
            if (_endpoints.TryGetValue(province, out var links))
                foreach (var link in links)
                    if (Hub(link) || capitals.Contains(province)) sources.Add(link);
        return new(capitals, sources);
    }

    internal Func<GroundPoint, bool> Coverage(SupplySources sources, IReadOnlySet<string> closed, int demand)
    {
        IReadOnlySet<TransportLink>? reached = null;
        return position => demand == 0 || _map.ProvincesAt(position).Any(p => sources.Capitals.Contains(p.AsEntity())) ||
            _network.InRange(position, reached ??= _network.Reachable(sources.Links, closed, demand, l => !Hub(l)), 20);
    }
}

internal readonly record struct SupplySources(IReadOnlySet<EntityId> Capitals, IReadOnlyList<TransportLink> Links);
