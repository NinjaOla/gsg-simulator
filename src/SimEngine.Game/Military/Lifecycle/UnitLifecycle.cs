using SimEngine.Events;
using SimEngine.Ids;
using SimEngine.State;

namespace SimEngine.Game.Units;

internal sealed record UnitDefeated(EntityId Unit) : ISimulationEvent;

internal static class UnitLifecycle
{
    internal static void Initialize(SimulationState state, IEventBus events) =>
        events.Subscribe<UnitDefeated>(loss => state.Entities.Destroy(loss.Unit));
}
