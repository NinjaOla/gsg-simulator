using SimEngine.Events;
using SimEngine.Ids;

namespace SimEngine.Game.Events;

public readonly record struct VitalStatisticsEvent(
    EntityId Province, long Births, long Deaths, long Population, DateTimeOffset Date) : ISimulationEvent;

public readonly record struct PopulationChangedEvent(
    EntityId Province,
    long Delta,
    long Population,
    DateTimeOffset Date) : ISimulationEvent;
