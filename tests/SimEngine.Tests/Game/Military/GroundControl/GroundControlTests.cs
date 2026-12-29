using SimEngine.Game.Units;
using SimEngine.Game.Worlds;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Movement;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class GroundControlTests
{
    [Fact]
    public void IndexedContactsMatchOrderedPairsAcrossHighLatitudeAndMixedOwners()
    {
        var map = new GroundMap("""{"type":"Polygon","coordinates":[[[-5,78],[5,78],[5,82],[-5,82],[-5,78]]]}""", []);
        var state = new SimulationState();
        var owners = new[] { state.Entities.Create(), state.Entities.Create(), state.Entities.Create() };
        for (var i = 0; i < 36; i++)
        {
            var position = new GroundPoint((i * 17 % 36 - 18) * 0.2, 80 + i % 4 * 0.06);
            state.Entities.Attach(state.Entities.Create(), new GroundUnit(owners[i % 3], position, []));
        }

        var control = state.GetOrCreateExtension<GroundControl>();
        control.Map = map;
        control.KmPerDegree = 6371 * Math.PI / 180;
        var units = state.Entities.Query<GroundUnit>().ToArray();
        var expected = new List<(EntityId, EntityId)>();
        foreach (var (id, unit) in units)
            foreach (var (otherId, other) in units)
                if (otherId.Value < id.Value && other.Owner != unit.Owner && control.InReach(unit.Position, other.Position, 20))
                    expected.Add((otherId, id));

        ContactDetection.FindFronts(control, units);
        Assert.NotEmpty(expected);
        Assert.Equal(expected, control.Fronts);
    }

    [Fact]
    public void PilotHubsSupportDefendersAndHaveAProvince()
    {
        var world = WorldCatalog.Find("minimal-demo")!;
        var map = world.LoadGroundRouter().Map;
        foreach (var hub in world.ReadHubs())
        {
            GroundPoint point = new(hub.Longitude, hub.Latitude);
            Assert.True(map.CanStand(point), hub.Name);
            Assert.NotEmpty(map.ProvincesAt(point));
        }
    }

    [Fact]
    public void ContactDeniesDeploymentAndMovingBreaksDefense()
    {
        var map = new GroundMap("""{"type":"Polygon","coordinates":[[[0,0],[3,0],[3,3],[0,3],[0,0]]]}""", []);
        var state = new SimulationState();
        var a = state.Entities.Create();
        var b = state.Entities.Create();
        var guard = state.Entities.Create();
        var enemy = state.Entities.Create();
        state.Entities.Attach(guard, new GroundUnit(a, new(1, 1), []));
        state.Entities.Attach(enemy, new GroundUnit(b, new(1.05, 1), []));
        var engine = new SimulationEngine(new SimulationEngineOptions
        {
            StartDate = DateTimeOffset.UnixEpoch, Seed = 1, InitialState = state,
        }, [new GroundControlSystem(map, 6371, [], [new("pier", "Pier", false, "industrial", 1, 1)])]);
        var control = state.GetOrCreateExtension<GroundControl>();
        Assert.Equal("Pier port", control.Defending[guard]);
        Assert.Equal((guard, enemy), Assert.Single(control.Fronts));
        Assert.True(control.EnemyPresent(state, a, new(1, 1)));
        state.Entities.GetRef<GroundUnit>(guard) = new GroundUnit(a, new(1, 1), [new(new(2, 1), TimeSpan.TicksPerDay, false)]);
        state.Entities.GetRef<GroundUnit>(enemy) = new GroundUnit(b, new(2, 2), []);
        engine.Step();
        Assert.Empty(control.Defending);
        Assert.Empty(control.Fronts);
    }
}
