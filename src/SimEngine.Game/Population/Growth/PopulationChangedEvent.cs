using SimEngine.Events;
using SimEngine.Ids;

namespace SimEngine.Game.Events;

public readonly record struct PopulationChangedEvent(
    EntityId Province,
    long Delta,
    long Population,
    DateTimeOffset Date) : ISimulationEvent;
