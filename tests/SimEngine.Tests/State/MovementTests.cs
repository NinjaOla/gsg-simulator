using SimEngine.Game;
using SimEngine.Game.Seeding;
using SimEngine.Game.Worlds;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Components;
using SimEngine.State.Loading;
using SimEngine.State.Movement;
using Xunit;

namespace SimEngine.Tests.State;

public sealed class MovementTests
{
    private static readonly ProvinceId A = new(1);
    private static readonly ProvinceId B = new(2);
    private static readonly ProvinceId C = new(3);

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(1000)]
    public void ZoneCountAndTickSplittingDoNotChangeArrival(int zones)
    {
        var network = new MovementNetwork(MovementDomain.Space,
            [new(A, B, 101, zones), new(B, C, 9, zones), new(A, C, 111)]);
        var unit = network.Start(A, C, 55);
        var almost = unit.Advance(TimeSpan.FromHours(2) - TimeSpan.FromTicks(1));
        Assert.Equal(B, almost.Origin);
        Assert.False(almost.Arrived);
        Assert.Equal(C, almost.Advance(TimeSpan.FromTicks(1)).Location);
        Assert.Equal(C, unit.Advance(TimeSpan.FromHours(2)).Location);
    }

    [Fact]
    public void OppositeDirectionsShareZonesAndCanHoldOrRetarget()
    {
        var network = new MovementNetwork(MovementDomain.Space, [new(A, B, 100, 3)]);
        var outbound = network.Start(A, B, 100).OrderZone(3).Advance(TimeSpan.FromHours(2));
        var inbound = network.Start(B, A, 100).OrderZone(3).Advance(TimeSpan.FromHours(1));
        Assert.Equal(3, outbound.Zone);
        Assert.Equal(outbound.Zone, inbound.Zone);
        Assert.Equal(outbound, outbound.Advance(TimeSpan.FromDays(1)));
        var returning = outbound.TurnBack();
        Assert.Equal(outbound.Zone, returning.Zone);
        Assert.Equal(A, returning.Advance(TimeSpan.FromHours(1)).Location);
        var moved = outbound.OrderZone(1).Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, moved.Zone);
        Assert.Equal(B, moved.OrderZone(null).Advance(TimeSpan.FromHours(1)).Location);
    }

    [Fact]
    public void SurfaceDomainsFilterTerrainAndUseEffectiveSpeed()
    {
        var builder = new WorldBuilder();
        var land = builder.AddProvince("Land");
        var port = builder.AddProvince("Port", lonE6: 1_000_000);
        var sea = builder.AddProvince("Sea", Terrain.Sea);
        var bay = builder.AddProvince("Bay", Terrain.Sea);
        builder.AddEdge(land, port);
        builder.AddEdge(port, sea);
        builder.AddEdge(sea, bay);
        var state = builder.Build();
        var ground = MovementNetwork.FromSurface(state, MovementDomain.Land);
        Assert.Equal(111, ground.Start(land, port, 1).CurrentLink.DistanceKm);
        Assert.Throws<InvalidOperationException>(() => ground.Start(land, sea, 1));
        var air = MovementNetwork.FromSurface(state, MovementDomain.Air, (_, _) => 5);
        Assert.Equal(sea, air.Start(land, sea, 10).Advance(TimeSpan.FromHours(1)).Location);
        var fleet = MovementNetwork.FromSurface(state, MovementDomain.Sea, (_, _) => 15)
            .Start(sea, bay, 20).WithFleetSpeeds([20, 5]).Advance(TimeSpan.FromHours(1));
        Assert.False(fleet.Arrived);
        Assert.Equal(bay, fleet.WithSpeed(10).Advance(TimeSpan.FromHours(1)).Location);
    }

    [Fact]
    public void FullWorldSeedsUnownedBodiesAndInstallsSeparateNetworks()
    {
        var asset = Assert.IsType<WorldAssetInfo>(WorldCatalog.Find("world_admin1"));
        var result = WorldCatalog.LoadWorld(asset, out var space);
        Assert.NotNull(space);
        var state = WorldLoaders.LoadIntoState(result);
        GameWorldSeeder.Seed(state, result, WorldCatalog.ResolveCountriesPath(asset));
        var definition = GameDefinition.CreateDefault(asset.WorldId, "dev", WorldCatalog.ComputeContentHash(asset));
        var engine = new SimulationEngine(new SimulationEngineOptions
        {
            StartDate = DateTimeOffset.UnixEpoch,
            Seed = 42,
            InitialState = state,
        }, definition.Systems);
        var networks = engine.State.GetOrCreateExtension<MovementNetworks>();
        var moon = space.Gateway("moon");
        var earth = space.Gateway("earth");
        Assert.Empty(state.Relationships.GetInbound(moon.AsEntity(), RelationshipLabel.Owns));
        Assert.Throws<InvalidOperationException>(() => networks.Land.Start(earth, moon, 10));
        Assert.NotNull(networks.Space);
        var unit = state.Entities.Create();
        state.Entities.Attach(unit, networks.Space.Start(earth, moon, 4000));
        engine.Step(TimeSpan.FromHours(50));
        Assert.Equal(2, state.Entities.GetRef<MovementComponent>(unit).Zone);
    }

    [Fact]
    public void FullWorldHasIsolatedSurfacesAndBidirectionalSpaceRoutes()
    {
        var world = StaticWorld.Load("world_admin1");
        var space = Assert.IsType<Universe>(world.Universe);
        var earth = space.Gateway("earth");
        var moon = space.Gateway("moon");
        var mars = space.Gateway("mars");
        foreach (var id in new[] { moon, mars })
        {
            Assert.True(world.TryGetProvince(id, out var seed));
            Assert.Equal(0, seed.InitialPopulation);
            Assert.Empty(world.Adjacency.NeighborsOf(id));
        }
        var trip = space.Network.Start(earth, moon, 4000);
        Assert.False(trip.Advance(TimeSpan.FromHours(96)).Arrived);
        Assert.Equal(moon, trip.Advance(TimeSpan.FromMinutes(5766)).Location);
        Assert.Equal(6, space.Network.Start(mars, earth, 1).CurrentLink.Zones);
        Assert.Equal(5, space.Network.Start(moon, mars, 1).CurrentLink.Zones);
    }
}
