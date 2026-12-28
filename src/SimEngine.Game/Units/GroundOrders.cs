using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Movement;

namespace SimEngine.Game.Units;

public sealed record DeployUnitCommand(EntityId Issuer, GroundPoint Location, string TypeId = GroundUnit.DefaultType) : IEntityCommand
{
    public string? Validate(SimulationState state)
    {
        var router = state.GetOrCreateExtension<GroundNavigation>().Router;
        if (router == null || !router.Supports(TypeId)) return "Choose a known ground unit type.";
        if (state.GetOrCreateExtension<GroundControl>().EnemyPresent(state, Issuer, Location))
            return "Cannot deploy inside enemy control.";
        var map = router.Map;
        return map.CanStand(Location) && map.ProvincesAt(Location)
            .Any(p => state.Relationships.Contains(Issuer, RelationshipLabel.Owns, p.AsEntity()))
            ? null : "Deploy on passable land owned by your country.";
    }

    public void Apply(SimulationState state) =>
        state.Entities.Attach(state.Entities.Create(), new GroundUnit(Issuer, Location, [], TypeId: TypeId));
}

public sealed record MoveUnitCommand(EntityId Issuer, EntityId UnitId, GroundPoint Destination, bool Append = false) : IEntityCommand
{
    private GroundUnit? _plan;
    public string? Validate(SimulationState state)
    {
        if (!state.Entities.TryGet<GroundUnit>(UnitId, out var unit) || unit.Owner != Issuer)
            return "Select one of your units.";
        var navigation = state.GetOrCreateExtension<GroundNavigation>();
        _plan = navigation.Router == null ? null : unit.Move(navigation.Router, Destination, Append, navigation.Closed);
        return _plan == null ? "Choose a different, reachable destination." : null;
    }

    public void Apply(SimulationState state) =>
        state.Entities.GetRef<GroundUnit>(UnitId) = _plan ?? throw new InvalidOperationException("Missing validated route.");
}

public sealed record StopUnitCommand(EntityId Issuer, EntityId UnitId) : IEntityCommand
{
    public string? Validate(SimulationState state)
    {
        if (!state.Entities.TryGet<GroundUnit>(UnitId, out var unit) || unit.Owner != Issuer)
            return "Select one of your units.";
        return state.GetOrCreateExtension<GroundNavigation>().Router == null ? "Ground navigation unavailable." : null;
    }

    public void Apply(SimulationState state)
    {
        ref var unit = ref state.Entities.GetRef<GroundUnit>(UnitId);
        unit = unit.Stop(state.GetOrCreateExtension<GroundNavigation>().Router!.Map);
    }
}
