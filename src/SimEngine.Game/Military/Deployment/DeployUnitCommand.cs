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
