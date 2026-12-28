using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Movement;

namespace SimEngine.Game.Units;

public sealed record DeployUnitCommand(EntityId Issuer, GroundPoint Location) : IEntityCommand
{
    public string? Validate(SimulationState state)
    {
        var map = state.GetOrCreateExtension<GroundNavigation>().Router?.Map;
        return map?.CanStand(Location) == true && map.ProvincesAt(Location)
            .Any(p => state.Relationships.Contains(Issuer, RelationshipLabel.Owns, p.AsEntity()))
            ? null : "Deploy on passable land owned by your country.";
    }

    public void Apply(SimulationState state) =>
        state.Entities.Attach(state.Entities.Create(), new GroundUnit(Issuer, Location, []));
}

public sealed record MoveUnitCommand(EntityId Issuer, EntityId UnitId, GroundPoint Destination) : IEntityCommand
{
    private GroundLeg[]? _route;
    public string? Validate(SimulationState state)
    {
        if (!state.Entities.TryGet<GroundUnit>(UnitId, out var unit) || unit.Owner != Issuer)
            return "Select one of your units.";
        if (unit.Moving) return "The unit is already moving.";
        if (unit.Position == Destination) return "Choose a different destination.";
        _route = state.GetOrCreateExtension<GroundNavigation>().Router?.Route(unit.Position, Destination);
        return _route == null ? "No passable route to that destination." : null;
    }

    public void Apply(SimulationState state)
    {
        ref var unit = ref state.Entities.GetRef<GroundUnit>(UnitId);
        unit = new(Issuer, unit.Position, [.. _route ?? throw new InvalidOperationException("Missing validated route.")]);
    }
}
