using SimEngine.Events;
using SimEngine.Game.Packs;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Movement;
using SimEngine.Systems;
using SimEngine.Time;

namespace SimEngine.Game.Units;

public sealed class GroundControl
{
    public static readonly StateKey Key = new("game/ground-control");
    internal static readonly Variable<bool> IsDefending =
        Variable.FromExtension<GroundControl, bool>(Key, (control, id) => control.Defending.ContainsKey(id));
    public Dictionary<EntityId, string> Defending { get; } = [];
    public List<(EntityId Left, EntityId Right)> Fronts { get; } = [];
    internal GroundMap? Map { get; set; }
    internal double KmPerDegree { get; set; }

    internal bool InReach(GroundPoint a, GroundPoint b, double km)
    {
        var dx = (a.Longitude - b.Longitude) * Math.Cos((a.Latitude + b.Latitude) * Math.PI / 360);
        var dy = a.Latitude - b.Latitude;
        return (dx * dx + dy * dy) * KmPerDegree * KmPerDegree <= km * km && Map?.CanWalk(a, b) == true;
    }

    internal bool EnemyPresent(SimulationState state, EntityId owner, GroundPoint point) =>
        state.Entities.Query<GroundUnit>().Any(u => HostilityRules.AreEnemies(owner, u.Component.Owner) &&
            InReach(point, u.Component.Position, 10));
}

internal sealed class GroundControlSystem(GroundMap map, int radiusKm, IReadOnlyList<Settlement> places, IReadOnlyList<TransportHub> hubs)
    : ISimulationSystem
{
    private readonly DefensivePositions _positions = new(places, hubs);

    public string Name => "Ground control";
    public string Key => "game.ground-control.v1";
    public TickCadence Cadence => TickCadence.EveryTick;
    public int Order => 0;
    public IReadOnlyCollection<StateKey> Reads => [ComponentStateKeys.Of<GroundUnit>()];
    public IReadOnlyCollection<StateKey> Writes => [GroundControl.Key];

    public void Initialize(SimulationState state, IEventBus events)
    {
        var control = state.GetOrCreateExtension<GroundControl>();
        control.Map = map;
        control.KmPerDegree = radiusKm * Math.PI / 180;
        events.Subscribe<UnitDefeated>(loss =>
        {
            control.Fronts.RemoveAll(pair => pair.Left == loss.Unit || pair.Right == loss.Unit);
            control.Defending.Remove(loss.Unit);
        });
        Refresh(state);
    }

    public void Execute(in SimulationContext ctx) => Refresh(ctx.State);

    private void Refresh(SimulationState state)
    {
        var control = state.GetOrCreateExtension<GroundControl>();
        control.Defending.Clear();
        control.Fronts.Clear();
        var units = state.Entities.Query<GroundUnit>().ToArray();
        ContactDetection.FindFronts(control, units);
        foreach (var (id, unit) in units)
            if (!unit.Moving && _positions.At(control, unit.Position) is { } location)
                control.Defending[id] = location;
    }
}
