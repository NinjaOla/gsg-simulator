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
    public void LandMaskWorksWithoutExtraBarriers()
    {
        var map = new GroundMap(Land, []);
        Assert.True(map.CanStand(new(0, 1)));
        Assert.False(map.CanStand(new(-1, 1)));
    }
}
