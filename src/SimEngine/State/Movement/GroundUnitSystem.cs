using SimEngine.Events;
using SimEngine.Systems;
using SimEngine.Time;

namespace SimEngine.State.Movement;

public sealed class GroundUnitSystem(GroundRouter router) : ISimulationSystem
{
    public string Name => "Ground units";
    public string Key => "engine.ground-units.v1";
    public TickCadence Cadence => TickCadence.EveryTick;
    public int Order => 0;
    public IReadOnlyCollection<StateKey> Reads => [ComponentStateKeys.Of<GroundUnit>()];
    public IReadOnlyCollection<StateKey> Writes => Reads;

    public void Initialize(SimulationState state, IEventBus events) =>
        state.GetOrCreateExtension<GroundNavigation>().Router = router;

    public void Execute(in SimulationContext ctx)
    {
        foreach (var (id, unit) in ctx.State.Entities.Query<GroundUnit>())
            if (unit.Moving)
                ctx.State.Entities.GetRef<GroundUnit>(id) = unit.Advance(ctx.TickEnd - ctx.TickStart);
    }
}

public sealed class GroundNavigation
{
    public GroundRouter? Router { get; internal set; }
    public SortedSet<string> Closed { get; } = new(StringComparer.Ordinal);

    public void SetClosed(SimulationState state, string id, bool closed)
    {
        if (!closed)
        {
            Closed.Remove(id);
            return;
        }
        if (!Closed.Add(id)) return;
        foreach (var (unitId, unit) in state.Entities.Query<GroundUnit>())
            if (unit.Moving)
                state.Entities.GetRef<GroundUnit>(unitId) = unit.Reroute(Router!, Closed);
    }
}
