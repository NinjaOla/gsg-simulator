using SimEngine.Events;
using SimEngine.Game.Packs;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Movement;
using SimEngine.Systems;
using SimEngine.Time;

namespace SimEngine.Game.Units;

internal readonly record struct SupplyStatus(int Required, int Delivered)
{
    internal bool Satisfied => Delivered >= Required;
}

public sealed class GroundSupply
{
    public static readonly StateKey Key = new("game/ground-supply");
    internal static readonly Variable<bool> Supplied =
        Variable.FromExtension<GroundSupply, bool>(Key, (supply, id) => supply.IsSupplied(id));
    internal Dictionary<EntityId, SupplyStatus> Allocations { get; } = [];
    public bool IsSupplied(EntityId unit) => Allocations.TryGetValue(unit, out var status) && status.Satisfied;
}

public sealed class GroundSupplySystem : ISimulationSystem
{
    private readonly SupplyNetwork _network;
    private readonly IReadOnlyDictionary<string, GroundUnitType> _types;

    public GroundSupplySystem(GroundRouter router, int radiusKm, IReadOnlyDictionary<string, GroundUnitType> types)
    {
        _network = new(router, radiusKm);
        _types = types;
    }

    public string Name => "Ground supply";
    public string Key => "game.ground-supply.v1";
    public TickCadence Cadence => TickCadence.EveryTick;
    public int Order => 0;
    public IReadOnlyCollection<StateKey> Reads => [ComponentStateKeys.Of<GroundUnit>(), CoreStateKeys.Relationships];
    public IReadOnlyCollection<StateKey> Writes => [GroundSupply.Key];

    public void Initialize(SimulationState state, IEventBus events)
    {
        var supply = state.GetOrCreateExtension<GroundSupply>();
        events.Subscribe<UnitDefeated>(loss => supply.Allocations.Remove(loss.Unit));
        Refresh(state);
    }

    public void Execute(in SimulationContext ctx) => Refresh(ctx.State);

    private void Refresh(SimulationState state)
    {
        var allocations = state.GetOrCreateExtension<GroundSupply>().Allocations;
        allocations.Clear();
        var closed = state.GetOrCreateExtension<GroundNavigation>().Closed;
        foreach (var country in state.Entities.Query<GroundUnit>().GroupBy(u => u.Component.Owner))
        {
            var sources = _network.Sources(state.Relationships, country.Key);
            foreach (var group in country.GroupBy(u => _types[u.Component.TypeId].SupplyDemand))
            {
                var covered = _network.Coverage(sources, closed, group.Key);
                foreach (var (id, unit) in group)
                    allocations[id] = new(group.Key, covered(unit.Position) ? group.Key : 0);
            }
        }
    }
}
