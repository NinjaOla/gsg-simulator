using SimEngine.State.Movement;
using Xunit;

namespace SimEngine.Tests.State;

public sealed class GroundMapTests
{
    private const string Land = """{"type":"Polygon","coordinates":[[[0,0],[9,0],[9,9],[0,9],[0,0]],[[2,2],[3,2],[3,3],[2,3],[2,2]]]}""";

    [Fact]
    public void WalkingChecksTheWholeSegmentAgainstWaterAndIce()
    {
        var map = new GroundMap(Land, ["""{"type":"Polygon","coordinates":[[[5,5],[6,5],[6,6],[5,6],[5,5]]]}"""]);
        Assert.False(map.CanStand(new(2.5, 2.5)));
        Assert.False(map.CanStand(new(5, 5)));
        Assert.False(map.CanWalk(new(1, 2.5), new(4, 2.5)));
        Assert.False(map.CanWalk(new(4, 5.5), new(7, 5.5)));
        Assert.True(map.CanWalk(new(1, 4), new(8, 4)));
    }

    [Fact]
    public void RoutingRequiresAMappedCrossingAndChargesWalkingForAccess()
    {
        var map = new GroundMap(Land, []);
        GroundPoint start = new(1, 2.5), goal = new(4, 2.5);
        Assert.Null(new GroundRouter(map, [], 6371).Route(start, goal));
        var router = new GroundRouter(map, [new GroundRoad([new(1.1, 2.5), new(3.9, 2.5)], 32)], 6371);
        var route = router.Route(start, goal)!;
        Assert.Equal([false, true, false], route.Select(l => l.OnRoad));
        Assert.Null(router.Route(start, new(2.5, 2.5)));
        var walk = Assert.Single(router.Route(start, new(1.1, 2.5))!);
        Assert.False(walk.OnRoad);
        Assert.InRange(TimeSpan.FromTicks(walk.DurationTicks).TotalHours, 3.6, 3.8);
    }

    [Fact]
    public void LandMaskWorksWithoutExtraBarriers()
    {
        var map = new GroundMap(Land, []);
        Assert.True(map.CanStand(new(0, 1)));
        Assert.False(map.CanStand(new(-1, 1)));
    }
}
