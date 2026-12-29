using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Akka.Actor;
using SimEngine.Contracts;
using SimEngine.Server.Direct;
using Xunit;

namespace SimEngine.Server.Tests;

public sealed class GameSessionActorTests : IAsyncLifetime
{
    private const string WorldId = "test-square";
    private static readonly DateTimeOffset StartDate = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private ServerTestHarness _harness = null!;

    public async ValueTask InitializeAsync()
    {
        _harness = await ServerTestHarness.StartAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _harness.DisposeAsync();
    }

    private ActorSessionClient GetSession(string sessionId) => _harness.Client.GetSession(sessionId);

    private async Task<ActorSessionClient> NewInitializedSessionAsync(string sessionId, ulong seed = 42)
    {
        var session = GetSession(sessionId);
        await session.InitializeForDebugAsync(WorldId, StartDate, seed, TestContext.Current.CancellationToken);
        return session;
    }

    [Fact]
    public async Task InitializeAsync_LoadsWorld_ReturnsSessionInfo()
    {
        var session = GetSession("init-info");

        var info = await session.InitializeAsync(WorldId, StartDate, seed: 42, TestContext.Current.CancellationToken);

        Assert.Equal(4, info.ProvinceCount);
        Assert.True(info.AdjacencyEdgeCount > 0);
        Assert.Equal(0, info.TickNumber);
        Assert.Equal(StartDate, info.CurrentDate);
        Assert.False(string.IsNullOrWhiteSpace(info.WorldName));
    }

    [Fact]
    public async Task InitializeAsync_UnknownWorldId_Throws()
    {
        var session = GetSession("init-unknown-world");

        await Assert.ThrowsAsync<ArgumentException>(
            () => session.InitializeAsync("no-such-world", StartDate, seed: 42, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task InitializeAsync_CalledTwice_Throws()
    {
        var session = await NewInitializedSessionAsync("init-twice");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.InitializeAsync(WorldId, StartDate, seed: 42, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DebugStep_RecordsTickMetrics()
    {
        long ticks = 0;
        var durations = new ConcurrentQueue<double>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "SimEngine.Server")
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
        {
            if (instrument.Name == "simengine.tick.count")
            {
                Interlocked.Add(ref ticks, value);
            }
        });
        listener.SetMeasurementEventCallback<double>((instrument, value, _, _) =>
        {
            if (instrument.Name == "simengine.tick.duration")
            {
                durations.Enqueue(value);
            }
        });
        listener.Start();

        var session = await NewInitializedSessionAsync("step-metrics");
        await session.StepAsync(3, TestContext.Current.CancellationToken);

        Assert.True(Interlocked.Read(ref ticks) >= 3);
        Assert.True(durations.Count >= 3);
        Assert.All(durations, duration => Assert.True(duration >= 0));
    }

    [Fact]
    public async Task DebugStep_AdvancesTickNumber()
    {
        var session = await NewInitializedSessionAsync("step-1");

        var result = await session.StepAsync(1, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.TickNumber);
        Assert.Equal(1, result.TicksExecuted);
    }

    [Fact]
    public async Task DebugStep_Batched_ExecutesAllTicksServerSide()
    {
        var session = await NewInitializedSessionAsync("step-batch");

        var result = await session.StepAsync(40, TestContext.Current.CancellationToken);

        Assert.Equal(40, result.TickNumber);
        Assert.Equal(40, result.TicksExecuted);
        Assert.Equal(StartDate.AddHours(40), result.CurrentDate);
    }

    [Fact]
    public async Task DebugStep_MultipleSteps_AccumulatesTicks()
    {
        var session = await NewInitializedSessionAsync("step-multi");

        await session.StepAsync(1, TestContext.Current.CancellationToken);
        await session.StepAsync(1, TestContext.Current.CancellationToken);
        var result = await session.StepAsync(1, TestContext.Current.CancellationToken);

        Assert.Equal(3, result.TickNumber);
    }

    [Fact]
    public async Task GetCurrentDate_ReturnsAdvancedDate()
    {
        var session = await NewInitializedSessionAsync("date");

        await session.StepAsync(1, TestContext.Current.CancellationToken);
        var date = await _harness.Sessions.Ask<DateTimeOffset>(
            new SessionProtocol.GetCurrentDate("date"),
            TimeSpan.FromMinutes(1),
            TestContext.Current.CancellationToken);

        Assert.True(date > StartDate);
    }

    [Fact]
    public async Task GetSnapshotAsync_ReturnsWorldSummaryAndSeededCountry()
    {
        var session = await NewInitializedSessionAsync("snapshot-fresh");

        var snapshot = await session.GetSnapshotAsync(TestContext.Current.CancellationToken);

        Assert.Equal(4, snapshot.ProvinceCount);
        Assert.True(snapshot.AdjacencyEdgeCount > 0);
        Assert.Equal(0, snapshot.TickNumber);
        Assert.Equal(StartDate, snapshot.CurrentDate);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.WorldName));

        Assert.Equal(2, snapshot.Countries.Length);
        Assert.Contains(snapshot.Countries, c => c.Tag == "ALP" && c.FundsE2 == 0L);
        Assert.Contains(snapshot.Countries, c => c.Tag == "BET" && c.FundsE2 == 0L);
    }

    [Fact]
    public async Task GetSnapshotAsync_IncludesWorldIdContentHashAndOwnership()
    {
        var session = await NewInitializedSessionAsync("snapshot-identity");

        var snapshot = await session.GetSnapshotAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WorldId, snapshot.WorldId);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.ContentHash));
        Assert.Equal(2, snapshot.Countries.Single(c => c.Tag == "ALP").ProvinceCount);
        Assert.Equal(1, snapshot.Countries.Single(c => c.Tag == "BET").ProvinceCount);
    }

    [Fact]
    public async Task GetSnapshotAsync_AfterSteps_ReflectsAdvancedTreasury()
    {
        var session = await NewInitializedSessionAsync("snapshot-stepped");

        const int januaryHours = 31 * 24;
        await session.StepAsync(januaryHours - 1, TestContext.Current.CancellationToken);
        var before = await session.GetSnapshotAsync(TestContext.Current.CancellationToken);
        Assert.All(before.Countries, country => Assert.Equal(0, country.FundsE2));
        await session.StepAsync(1, TestContext.Current.CancellationToken);
        var snapshot = await session.GetSnapshotAsync(TestContext.Current.CancellationToken);

        Assert.Equal(januaryHours, snapshot.TickNumber);
        Assert.Equal(StartDate.AddMonths(1), snapshot.CurrentDate);
        Assert.Equal(2, snapshot.Countries.Length);
        Assert.All(snapshot.Countries, country => Assert.True(country.FundsE2 > 0));
    }

    [Fact]
    public async Task ShutdownAsync_ReleasesEngine()
    {
        var session = await NewInitializedSessionAsync("shutdown");
        await session.ShutdownAsync(TestContext.Current.CancellationToken);

        // The next call hits a fresh activation with no engine.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _harness.Sessions.Ask<long>(
                new SessionProtocol.GetTickNumber("shutdown"),
                TimeSpan.FromMinutes(1),
                TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SaveAsync_ThenInitializeFromSave_ResumesAtSameTickAndDate()
    {
        var savePath = TempSavePath();
        try
        {
            var original = await NewInitializedSessionAsync("save-source");
            var beforeSave = await original.StepAsync(10, TestContext.Current.CancellationToken);
            await original.SaveAsync(savePath, TestContext.Current.CancellationToken);

            var restored = GetSession("save-restored");
            var info = await restored.InitializeFromSaveAsync(savePath, TestContext.Current.CancellationToken);

            Assert.Equal(beforeSave.TickNumber, info.TickNumber);
            Assert.Equal(beforeSave.CurrentDate, info.CurrentDate);
            Assert.Equal(4, info.ProvinceCount);

            await restored.PrepareForDebugAsync(info.ContentHash, TestContext.Current.CancellationToken);
            var resumed = await restored.StepAsync(5, TestContext.Current.CancellationToken);
            Assert.Equal(15, resumed.TickNumber);
        }
        finally
        {
            File.Delete(savePath);
        }
    }

    [Fact]
    public async Task ResumeFromSave_IsDeterministic_AgainstContinuedSession()
    {
        var savePath = TempSavePath();
        var continuedPath = TempSavePath();
        var resumedPath = TempSavePath();
        try
        {
            // Save after the first monthly update and cross another in both branches.
            var original = await NewInitializedSessionAsync("det-continued");
            await original.StepAsync(40 * 24, TestContext.Current.CancellationToken);
            await original.SaveAsync(savePath, TestContext.Current.CancellationToken);

            // Branch A: keep stepping the original session.
            await original.StepAsync(25 * 24, TestContext.Current.CancellationToken);
            await original.SaveAsync(continuedPath, TestContext.Current.CancellationToken);

            // Branch B: reload from the save and step the same amount.
            var restored = GetSession("det-resumed");
            var info = await restored.InitializeFromSaveAsync(savePath, TestContext.Current.CancellationToken);
            await restored.PrepareForDebugAsync(info.ContentHash, TestContext.Current.CancellationToken);
            await restored.StepAsync(25 * 24, TestContext.Current.CancellationToken);
            await restored.SaveAsync(resumedPath, TestContext.Current.CancellationToken);

            Assert.Equal(
                await File.ReadAllTextAsync(continuedPath, TestContext.Current.CancellationToken),
                await File.ReadAllTextAsync(resumedPath, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(savePath);
            File.Delete(continuedPath);
            File.Delete(resumedPath);
        }
    }

    [Fact]
    public async Task InitializeFromSave_WithoutContentHash_IsRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var savePath = TempSavePath();
        try
        {
            var original = await NewInitializedSessionAsync("legacy-source");
            await original.SaveAsync(savePath, ct);
            var root = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(savePath, ct))!;
            foreach (var entry in root["saveMetadata"]!.AsArray())
            {
                if ((string?)entry!["key"] == "contentHash")
                {
                    entry["value"] = "dev";
                }
            }

            await File.WriteAllTextAsync(savePath, root.ToJsonString(), ct);

            var error = await Assert.ThrowsAsync<InvalidDataException>(
                () => GetSession("legacy-restored").InitializeFromSaveAsync(savePath, ct));
            Assert.Contains("older version", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(savePath);
        }
    }

    private static string TempSavePath() =>
        Path.Combine(Path.GetTempPath(), $"simengine-actor-test-{Guid.NewGuid():N}.json");
}
