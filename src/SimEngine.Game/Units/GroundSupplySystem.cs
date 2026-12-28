using SimEngine.Events;
using SimEngine.Game.Packs;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Movement;
using SimEngine.Systems;
using SimEngine.Time;

namespace SimEngine.Game.Units;

public sealed class GroundSupply
{
    public static readonly StateKey Key = new("game/ground-supply");
    internal HashSet<EntityId> Supplied { get; } = [];
    public bool IsSupplied(EntityId unit) => Supplied.Contains(unit);
}

public sealed class GroundSupplySystem : ISimulationSystem
{
    private readonly GroundMap _map;
    private readonly TransportNetwork _network;
    private readonly IReadOnlyDictionary<string, GroundUnitType> _types;
    private readonly Dictionary<EntityId, HashSet<TransportLink>> _endpoints = [];

    public GroundSupplySystem(GroundRouter router, int radiusKm, IReadOnlyDictionary<string, GroundUnitType> types)
    {
        _map = router.Map;
        _types = types;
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

    public string Name => "Ground supply";
    public string Key => "game.ground-supply.v1";
    public TickCadence Cadence => TickCadence.EveryTick;
    public int Order => 0;
    public IReadOnlyCollection<StateKey> Reads => [ComponentStateKeys.Of<GroundUnit>(), CoreStateKeys.Relationships];
    public IReadOnlyCollection<StateKey> Writes => [GroundSupply.Key];

    public void Initialize(SimulationState state, IEventBus events) => Refresh(state);
    public void Execute(in SimulationContext ctx) => Refresh(ctx.State);

    private static bool Hub(TransportLink link) => link.Kind is "port" or "airport";

    private void Refresh(SimulationState state)
    {
        var supplied = state.GetOrCreateExtension<GroundSupply>().Supplied;
        supplied.Clear();
        var closed = state.GetOrCreateExtension<GroundNavigation>().Closed;
        var relationships = state.Relationships;
        foreach (var country in state.Entities.Query<GroundUnit>().GroupBy(u => u.Component.Owner))
        {
            var capitals = relationships.GetOutbound(country.Key, RelationshipLabel.HasCapital)
                .Where(p => relationships.Contains(country.Key, RelationshipLabel.Owns, p)).ToHashSet();
            var sources = new List<TransportLink>();
            foreach (var province in relationships.GetOutbound(country.Key, RelationshipLabel.Owns))
                if (_endpoints.TryGetValue(province, out var links))
                    foreach (var link in links)
                        if (Hub(link) || capitals.Contains(province)) sources.Add(link);

            foreach (var group in country.GroupBy(u => _types[u.Component.TypeId].SupplyDemand))
            {
                IReadOnlySet<TransportLink>? reached = null;
                foreach (var (id, unit) in group)
                {
                    var position = unit.Position;
                    if (group.Key == 0 || _map.ProvincesAt(position).Any(p => capitals.Contains(p.AsEntity())) ||
                        _network.InRange(position, reached ??= _network.Reachable(sources, closed, group.Key, l => !Hub(l)), 20))
                        supplied.Add(id);
                }
            }
        }
    }
}
