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
    public void PilotHubsSupportDefendersAndHaveAProvince()
    {
        var world = WorldCatalog.Find("norway")!;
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
