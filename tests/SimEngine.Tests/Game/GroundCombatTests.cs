using SimEngine.Game.Packs;
using SimEngine.Game.Units;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Movement;
using SimEngine.State.Serialization;
using SimEngine.Systems;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class GroundCombatTests
{
    [Fact]
    public void DefendersTakeLessDamageAndFightResumesAfterLoad()
    {
        var state = new SimulationState();
        var defender = Deploy(state, 1);
        var attacker = Deploy(state, 1.05);
        var map = new GroundMap("""{"type":"Polygon","coordinates":[[[0,0],[3,0],[3,3],[0,3],[0,0]]]}""", []);
        var router = new GroundRouter(map, [], 6371);
        var types = new Dictionary<string, GroundUnitType> { ["infantry"] = new(1, 1, 6, 6, 0) };
        ISimulationSystem[] systems = [new GroundCombatSystem(types), new GroundControlSystem(map, 6371, [],
            [new("field", "Field", true, "military", 1, 1)]), new GroundSupplySystem(router, 6371, types), new GroundUnitSystem(router)];
        IComponentSectionCodec[] components = [new GroundUnitCodec(router)];
        IStateSectionCodec[] sections = [new GroundCombatCodec()];
        var engine = new SimulationEngine(new SimulationEngineOptions
        {
            InitialState = state, ComponentCodecs = components, StateSectionCodecs = sections,
            StartDate = DateTimeOffset.UnixEpoch, Seed = 1, DefaultTickDelta = TimeSpan.FromHours(1),
        }, systems);
        engine.Step();
        var battle = state.GetOrCreateExtension<GroundCombat>();
        Assert.InRange(battle.Strength(attacker), 1, 99);
        Assert.InRange(battle.Strength(defender), battle.Strength(attacker) + 1, 99);
        using var stream = new MemoryStream();
        engine.Save(stream);
        stream.Position = 0;
        var resumed = SimulationEngine.Load(stream, systems, components, sections);
        Assert.Equal(battle.Strength(attacker), resumed.State.GetOrCreateExtension<GroundCombat>().Strength(attacker));
        for (var i = 0; i < 30; i++) resumed.Step();
        Assert.Equal(defender, Assert.Single(resumed.State.Entities.Query<GroundUnit>()).Id);
        Assert.Empty(resumed.State.GetOrCreateExtension<GroundControl>().Fronts);
    }

    private static EntityId Deploy(SimulationState state, double longitude)
    {
        var country = state.Entities.Create();
        var id = state.Entities.Create();
        state.Entities.Attach(id, new GroundUnit(country, new(longitude, 1), []));
        return id;
    }
}
