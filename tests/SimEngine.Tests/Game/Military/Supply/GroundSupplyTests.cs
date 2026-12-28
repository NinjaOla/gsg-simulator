using SimEngine.Game.Packs;
using SimEngine.Game.Units;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Movement;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class GroundSupplyTests
{
    private readonly SimulationState _state = new();
    private readonly EntityId _province;
    private readonly EntityId _country;

    public GroundSupplyTests()
    {
        _province = _state.Entities.Create();
        _country = _state.Entities.Create();
        _state.Relationships.Add(_country, RelationshipLabel.Owns, _province);
    }

    [Fact]
    public void OwnedCapitalFeedsRoadAndNearbyRailSubjectToCapacityDistanceAndClosure()
    {
        _state.Relationships.Add(_country, RelationshipLabel.HasCapital, _province);
        var local = Deploy(new(0.5, 0.5));
        var near = Deploy(new(4, 1.1));
        var far = Deploy(new(4, 1.3));
        var heavy = Deploy(new(4, 1), "heavy");
        var engine = Start(
            new("bridge", "bridge", [new(0.9, 1), new(2, 1)], 2, true),
            new("road", "normal", [new(2, 1), new(3, 1)], 10, false),
            new("rail", "rail", [new(3.01, 1), new(5, 1)], 10, true));
        var supply = _state.GetOrCreateExtension<GroundSupply>();
        Assert.True(supply.IsSupplied(local));
        Assert.True(supply.IsSupplied(near));
        Assert.False(supply.IsSupplied(far));
        Assert.False(supply.IsSupplied(heavy));

        var navigation = _state.GetOrCreateExtension<GroundNavigation>();
        navigation.SetClosed(_state, "bridge", true);
        engine.Step();
        Assert.False(supply.IsSupplied(near));
        navigation.SetClosed(_state, "bridge", false);
        engine.Step();
        Assert.True(supply.IsSupplied(near));
        _state.Relationships.Remove(_country, RelationshipLabel.Owns, _province);
        engine.Step();
        Assert.False(supply.IsSupplied(local));
        Assert.False(supply.IsSupplied(near));
    }

    [Theory]
    [InlineData("port")]
    [InlineData("airport")]
    public void OnlyOpenOwnedHubsFeedNearbyRoads(string kind)
    {
        var unit = Deploy(new(3, 1));
        var engine = Start(
            new("hub", kind, [new(0.9, 1)], 5, true),
            new("road", "normal", [new(0.91, 1), new(3, 1)], 10, false),
            new("foreign", kind, [new(3, 1)], 5, true));
        var supply = _state.GetOrCreateExtension<GroundSupply>();
        Assert.True(supply.IsSupplied(unit));
        _state.GetOrCreateExtension<GroundNavigation>().SetClosed(_state, "hub", true);
        engine.Step();
        Assert.False(supply.IsSupplied(unit));
    }

    private EntityId Deploy(GroundPoint point, string type = GroundUnit.DefaultType)
    {
        var id = _state.Entities.Create();
        _state.Entities.Attach(id, new GroundUnit(_country, point, [], TypeId: type));
        return id;
    }

    private SimulationEngine Start(params TransportLink[] links)
    {
        using var provinces = new MemoryStream("""
            {"type":"FeatureCollection","features":[{"type":"Feature","properties":{"province_id":1},
              "geometry":{"type":"Polygon","coordinates":[[[0,0],[1,0],[1,2],[0,2],[0,0]]]}}]}
            """u8.ToArray());
        var map = new GroundMap("""{"type":"Polygon","coordinates":[[[0,0],[6,0],[6,2],[0,2],[0,0]]]}""", [], provinces);
        var router = new GroundRouter(map, [], 6371, links: links);
        var types = new Dictionary<string, GroundUnitType>
        {
            [GroundUnit.DefaultType] = new(1, 1, 1, 1, 1),
            ["heavy"] = new(1, 1, 1, 1, 4),
        };
        return new SimulationEngine(new SimulationEngineOptions
        {
            StartDate = DateTimeOffset.UnixEpoch, Seed = 1, InitialState = _state,
        }, [new GroundSupplySystem(router, 6371, types), new GroundUnitSystem(router)]);
    }
}
