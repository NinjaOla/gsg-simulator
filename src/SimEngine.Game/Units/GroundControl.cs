using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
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
        state.Entities.Query<GroundUnit>().Any(u => u.Component.Owner != owner && InReach(point, u.Component.Position, 10));
}

internal sealed class GroundControlSystem(GroundMap map, int radiusKm, IReadOnlyList<Settlement> places, IReadOnlyList<TransportHub> hubs)
    : ISimulationSystem
{
    private readonly (string Name, GroundPoint Point, Geometry? Shape)[] _places = places.Select(p =>
        (p.Name, new GroundPoint(p.Longitude, p.Latitude), p.Footprint is { } f ? new GeoJsonReader().Read<Geometry>(f.GetRawText()) : null)).ToArray();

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
        Refresh(state);
    }

    public void Execute(in SimulationContext ctx) => Refresh(ctx.State);

    private void Refresh(SimulationState state)
    {
        var control = state.GetOrCreateExtension<GroundControl>();
        control.Defending.Clear();
        control.Fronts.Clear();
        var units = state.Entities.Query<GroundUnit>().ToArray();
        for (var i = 0; i < units.Length; i++)
        {
            var (id, unit) = units[i];
            var pos = unit.Position;
            for (var j = 0; j < i; j++)
                if (units[j].Component.Owner != unit.Owner && control.InReach(pos, units[j].Component.Position, 20))
                    control.Fronts.Add((units[j].Id, id));
            if (unit.Moving) continue;
            foreach (var hub in hubs)
                if (control.InReach(pos, new(hub.Longitude, hub.Latitude), 2))
                {
                    control.Defending[id] = $"{hub.Name} {(hub.Airport ? "airport" : "port")}";
                    break;
                }
            if (control.Defending.ContainsKey(id)) continue;
            foreach (var place in _places)
                if (place.Shape?.Covers(new Point(pos.Longitude, pos.Latitude)) ?? control.InReach(pos, place.Point, 3))
                {
                    control.Defending[id] = place.Name;
                    break;
                }
        }
    }
}
