using SimEngine.Events;
using SimEngine.Ids;
using SimEngine.State;

namespace SimEngine;

/// <summary>Game-defined order constructed by the simulation authority, never deserialized from a client.</summary>
public interface IEntityCommand : ISimulationEvent
{
    EntityId Issuer { get; }
    string? Validate(SimulationState state);
    void Apply(SimulationState state);
}

public sealed record EntityCommandRejected(EntityId Issuer, string Reason) : ISimulationEvent;
