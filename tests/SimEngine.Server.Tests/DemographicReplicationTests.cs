using SimEngine.Client;
using SimEngine.Contracts;
using SimEngine.Game.Worlds;
using Xunit;

namespace SimEngine.Server.Tests;

public sealed class DemographicReplicationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NordicPopulationMatchesHostObserverLateSubscriptionAndReload(bool tcp)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await (tcp ? ServerTestHarness.StartTcpAsync(ct) : ServerTestHarness.StartAsync(ct));
        var world = StaticWorld.Load("earth-demo");
        var host = await harness.ConnectAsync("Host", ct);
        var listing = await host.CreateGameAsync(new CreateGameRequest
        {
            Name = "population", WorldId = world.WorldId, StartDate = new(2000, 1, 31, 23, 0, 0, TimeSpan.Zero), Seed = 42
        }, ct);
        var session = await host.JoinGameAsync(listing.SessionId, world.ContentHash, ct);
        await session.UpdateSettingsAsync(new GameSettings { AllowDebugCommands = true }, ct);
        var guest = await harness.ConnectAsync("Observer", ct);
        var other = await guest.JoinGameAsync(listing.SessionId, world.ContentHash, ct);
        var late = await harness.ConnectAsync("Late", ct);
        var delayed = await late.JoinGameAsync(listing.SessionId, world.ContentHash, ct);
        await using var first = await session.SubscribeAsync(ct);
        await using var second = await other.SubscribeAsync(ct);
        var opening = Assert.IsType<DemographicView>(first.Cache.Demographics);
        Assert.Equal(21_285_597, opening.Groups.Values.Sum(g => g.Ages.Sum()));
        Assert.Empty(opening.Tiles);
        await session.StartGameAsync(paused: true, ct);
        await session.DebugStepAsync(1, ct);
        Assert.True(first.Cache.WaitForTick(1, TimeSpan.FromSeconds(20)));
        Assert.True(second.Cache.WaitForTick(1, TimeSpan.FromSeconds(20)));
        var closing = Assert.IsType<DemographicView>(first.Cache.Demographics);
        Assert.True(closing.Revision > opening.Revision);
        Assert.Empty(closing.Tiles);
        await using var third = await delayed.SubscribeAsync(ct);
        await session.SaveAsync("population", ct);
        var loader = await harness.ConnectAsync("Loader", ct);
        var saved = await loader.LoadGameAsync("reloaded", "population", ct);
        var restored = await loader.JoinGameAsync(saved.SessionId, world.ContentHash, ct);
        await using var fourth = await restored.SubscribeAsync(ct);
        foreach (var cache in new[] { second.Cache, third.Cache, fourth.Cache })
        {
            var current = Assert.IsType<DemographicView>(cache.Demographics);
            Assert.Equal(closing.Groups.Count, current.Groups.Count);
            foreach (var (id, group) in closing.Groups)
                Assert.Equal(group.Ages.AsSpan(), current.Groups[id].Ages.AsSpan());
        }
        var grid = WorldCatalog.Find(world.WorldId)!.ReadPopulationGrid()!;
        var map = new CampaignPopulation(grid);
        map.Update(opening);
        Assert.Equal(grid.Cells.Count, map.Counts.Count);
        Assert.All(grid.Cells, p => Assert.Equal(p.Value, map.Counts[p.Key]));
        map.Update(closing);
        Assert.Equal(closing.Groups.Values.Sum(g => g.Ages.Sum()), map.Counts.Values.Sum());
        Assert.Contains(grid.Cells, p => p.Value != map.Counts[p.Key]);
    }
}
