using System.Text.Json;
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
    public void ClosureReplansOutstandingWaypointsOrStopsBeforeAnUnreachableCrossing()
    {
        GroundPoint start = new(1, 2.5), goal = new(4, 2.5), last = new(5, 2.5);
        const string islands = """{"type":"MultiPolygon","coordinates":[[[[0,0],[2,0],[2,5],[0,5],[0,0]]],[[[3,0],[6,0],[6,5],[3,5],[3,0]]]]}""";
        var router = new GroundRouter(new GroundMap(islands, []),
            [new([start, goal], 32, "bridge"), new([start, new(2, 4), goal], 32, "detour")], 6371);
        var unit = new GroundUnit(new(1), start, []).Move(router, goal)!.Value.Move(router, last, true)!.Value;
        Assert.Contains(unit.Route, l => l.LinkId == "bridge");
        var closed = new HashSet<string> { "bridge" };
        var rerouted = unit.Reroute(router, closed);
        Assert.DoesNotContain(rerouted.Route, l => l.LinkId == "bridge");
        Assert.Contains(rerouted.Route, l => l.LinkId == "detour");
        Assert.Equal([goal, last], rerouted.Route.Where(l => l.Waypoint).Select(l => l.End));
        closed.Add("detour");
        Assert.False(unit.Reroute(router, closed).Moving);
    }

    [Fact]
    public void UntypedSavedUnitCanStillMoveAsInfantry()
    {
        var saved = JsonSerializer.Deserialize<GroundUnit>(
            """{"owner":{"value":1},"origin":{"longitude":1,"latitude":4},"route":[]}""", JsonSerializerOptions.Web);
        var router = new GroundRouter(new GroundMap(Land, []), [], 6371);
        var moving = saved.Move(router, new(4, 4))!.Value;
        Assert.Equal("infantry", moving.TypeId);
        Assert.Equal(saved.Origin, moving.Position);
    }

    [Fact]
    public void UnitSpeedChangesWhichRouteWinsIncludingOffRoadAccess()
    {
        GroundPoint start = new(1, 4), goal = new(5, 4);
        var router = new GroundRouter(new GroundMap(Land, []),
            [new GroundRoad([new(2, 4), new(4, 4)], 2)], 6371,
            new Dictionary<string, GroundSpeed> { ["infantry"] = new(1, 1), ["truck"] = new(3, 0.5m) });
        var direct = Assert.Single(router.Route(start, goal)!);
        Assert.False(direct.OnRoad);
        GroundUnit truck = new(new(1), start, [], TypeId: "truck");
        var moving = truck.Move(router, goal)!.Value;
        Assert.Equal([false, true, false], moving.Route.Select(l => l.OnRoad));
        Assert.Equal(router.Route(start, new(2, 4))![0].DurationTicks * 2, moving.Route[0].DurationTicks, 1L);
        Assert.Equal(moving.Route[0].DurationTicks, moving.Route[2].DurationTicks);
        Assert.Equal(direct.DurationTicks / 4, moving.Route[1].DurationTicks, TimeSpan.TicksPerSecond);
    }

    [Fact]
    public void OrdersPreserveProgressUntilRedirectedOrStopped()
    {
        var router = new GroundRouter(new GroundMap(Land, []), [], 6371);
        GroundUnit idle = new(new(1), new(1, 4), []);
        GroundPoint first = new(4, 4), second = new(6, 4);
        var moving = idle.Move(router, first)!.Value.Advance(TimeSpan.FromHours(1));
        var queued = moving.Move(router, second, append: true)!.Value;
        Assert.Equal(moving.Position, queued.Position);
        Assert.Equal(first, queued.Advance(moving.Remaining).Position);
        Assert.Equal(second, queued.Advance(queued.Remaining).Position);
        Assert.Null(queued.Move(router, new(2.5, 2.5)));
        var redirected = queued.Move(router, idle.Position)!.Value;
        Assert.Equal(moving.Position, redirected.Position);
        Assert.Equal(TimeSpan.FromHours(1), redirected.Remaining);
        Assert.Equal(idle.Position, redirected.Advance(redirected.Remaining).Position);
        var stopped = queued.Stop(router.Map);
        Assert.False(stopped.Moving);
        Assert.Equal(moving.Position, stopped.Position);
    }

    [Fact]
    public void StopAndRedirectCompleteOnlyTheUnavoidableCrossing()
    {
        GroundPoint start = new(1, 2.5), exit = new(4, 2.5);
        var router = new GroundRouter(new GroundMap(Land, []),
            [new GroundRoad([start, new(2.5, 2.5), exit], 32)], 6371);
        GroundUnit idle = new(new(1), start, []);
        var moving = idle.Move(router, new(5, 2.5))!.Value;
        var crossing = moving.Advance(TimeSpan.FromTicks(moving.Route[0].DurationTicks));
        Assert.False(router.Map.CanStand(crossing.Position));
        var stopped = crossing.Stop(router.Map);
        Assert.Equal(crossing.Position, stopped.Position);
        Assert.Equal(exit, stopped.Advance(stopped.Remaining).Position);
        var redirected = crossing.Move(router, start)!.Value;
        Assert.Equal(exit, redirected.Advance(stopped.Remaining).Position);
        Assert.Equal(start, redirected.Advance(redirected.Remaining).Position);
    }

    [Fact]
    public void LandMaskWorksWithoutExtraBarriers()
    {
        var map = new GroundMap(Land, []);
        Assert.True(map.CanStand(new(0, 1)));
        Assert.False(map.CanStand(new(-1, 1)));
    }
}
