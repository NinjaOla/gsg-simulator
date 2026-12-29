using System.Collections.Concurrent;
using System.Diagnostics;
using SimEngine.Client;
using SimEngine.Contracts;
using SimEngine.Contracts.Wire;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.Networking;
using Xunit;

namespace SimEngine.Server.Tests;

/// <summary>
/// The client gateway over a transport: handshake, identity bound
/// to the connection, authorization, save-name sanitizing, streaming with
/// end-to-end acks, and session end on host leave/disconnect. Runs once per transport.
/// </summary>
public abstract class GatewayTests : IAsyncLifetime
{
    private const string WorldId = "test-square";
    private static readonly DateTimeOffset StartDate = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(20);

    private ServerTestHarness _harness = null!;
    private string _contentHash = null!;

    public async ValueTask InitializeAsync()
    {
        _harness = await StartHarnessAsync();
        _contentHash = StaticWorld.Load(WorldId).ContentHash;
    }

    public async ValueTask DisposeAsync()
    {
        await _harness.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected abstract Task<ServerTestHarness> StartHarnessAsync();

    private async Task<(GameClient Client, SessionClient Session)> HostGameAsync(GameSettings? settings = null)
    {
        var host = await _harness.ConnectAsync("Host", Ct);
        var listing = await host.CreateGameAsync(new CreateGameRequest { Name = "test", WorldId = WorldId, StartDate = StartDate, Seed = 42 }, Ct);
        var session = await host.JoinGameAsync(listing.SessionId, _contentHash, Ct);
        await session.UpdateSettingsAsync(settings ?? new GameSettings { AllowDebugCommands = true }, Ct);
        return (host, session);
    }

    [Fact]
    public async Task NorwayUnitsAreControlledReplicatedAndResumeTheirJourneyAfterLoad()
    {
        var world = StaticWorld.Load("minimal-demo");
        var host = await _harness.ConnectAsync("Host", Ct);
        var listing = await host.CreateGameAsync(new CreateGameRequest
        {
            Name = "ground", WorldId = world.WorldId, StartDate = StartDate, Seed = 42,
        }, Ct);
        var session = await host.JoinGameAsync(listing.SessionId, world.ContentHash, Ct);
        await session.UpdateSettingsAsync(new GameSettings { AllowDebugCommands = true }, Ct);
        var guest = await _harness.ConnectAsync("Observer", Ct);
        var other = await guest.JoinGameAsync(listing.SessionId, world.ContentHash, Ct);
        await using var view = await other.SubscribeAsync(Ct);
        var country = view.Cache.Countries.Single(c => c.Tag == "NOR").ControllableEntityId;
        var finnmark = view.Cache.Countries.Single(c => c.Tag == "XFM");
        Assert.Equal(1, finnmark.ProvinceCount);
        Assert.Equal("Alta", view.Cache.Units.Single(u => u.Owner == finnmark.ControllableEntityId).Defending);
        await session.SendCommandAsync(new SelectEntityCommand(country), Ct);
        await session.StartGameAsync(paused: true, Ct);
        var deploy = new DeployUnitIntent(10.746, 59.913, "armored");
        var closure = new SetLinkClosedIntent("hub:no-air-engm", true);
        await Assert.ThrowsAsync<CommandRejectedException>(() => other.SendCommandAsync(closure, Ct));
        await session.SendCommandAsync(closure, Ct);
        await Assert.ThrowsAsync<CommandRejectedException>(() => other.SendCommandAsync(deploy, Ct));
        await Assert.ThrowsAsync<CommandRejectedException>(() => session.SendCommandAsync(deploy with { TypeId = "unknown" }, Ct));
        await Assert.ThrowsAsync<CommandRejectedException>(() => session.SendCommandAsync(new DeployUnitIntent(0, 0), Ct));
        await session.SendCommandAsync(deploy, Ct);
        Assert.Equal(2, view.Cache.Units.Count);
        await session.DebugStepAsync(1, Ct);
        Assert.True(view.Cache.WaitForTick(1, WaitTimeout));
        var unit = view.Cache.Units.Single(u => u.TypeId == "armored");
        Assert.Equal("Oslo", unit.Defending);
        Assert.Contains(closure.LinkId, view.Cache.ClosedLinks);
        Assert.Equal(country, unit.Owner);
        Assert.Equal(deploy.TypeId, unit.TypeId);
        Assert.True(unit.Supplied);
        var move = new MoveUnitIntent(unit.Id, 10.74, 61.11);
        await Assert.ThrowsAsync<CommandRejectedException>(() => other.SendCommandAsync(move, Ct));
        await session.SendCommandAsync(move, Ct);
        await session.DebugStepAsync(1, Ct);
        Assert.True(view.Cache.WaitForTick(2, WaitTimeout));
        await session.SendCommandAsync(new MoveUnitIntent(unit.Id, deploy.Longitude, deploy.Latitude, Append: true), Ct);
        await session.DebugStepAsync(1, Ct);
        Assert.True(view.Cache.WaitForTick(3, WaitTimeout));
        var moving = view.Cache.Units.Single(u => u.Id == unit.Id);
        Assert.Equal(deploy.TypeId, moving.TypeId);
        Assert.True(moving.Moving);
        Assert.NotEqual(unit.Latitude, moving.Latitude);
        Assert.Contains(new RoutePoint(move.Longitude, move.Latitude), moving.Route);
        Assert.Equal(new RoutePoint(deploy.Longitude, deploy.Latitude), moving.Route[^1]);
        Assert.True(moving.Remaining > TimeSpan.Zero);
        await session.SaveAsync("march", Ct);
        var stop = new StopUnitIntent(unit.Id);
        await Assert.ThrowsAsync<CommandRejectedException>(() => other.SendCommandAsync(stop, Ct));
        await session.SendCommandAsync(stop, Ct);
        await session.DebugStepAsync(1, Ct);
        Assert.True(view.Cache.WaitForTick(4, WaitTimeout));
        var stopped = view.Cache.Units.Single(u => u.Id == unit.Id);
        Assert.Equal(deploy.TypeId, stopped.TypeId);
        Assert.Empty(stopped.Route);
        Assert.Equal(TimeSpan.Zero, stopped.Remaining);
        var loader = await _harness.ConnectAsync("Loader", Ct);
        var saved = await loader.LoadGameAsync("reloaded", "march", Ct);
        var restored = await loader.JoinGameAsync(saved.SessionId, world.ContentHash, Ct);
        await using var restoredView = await restored.SubscribeAsync(Ct);
        Assert.Equivalent(moving, restoredView.Cache.Units.Single(u => u.Id == unit.Id), strict: true);
        Assert.Contains(closure.LinkId, restoredView.Cache.ClosedLinks);
        await restored.StartGameAsync(paused: true, Ct);
        await restored.DebugStepAsync(24, Ct);
        Assert.True(restoredView.Cache.WaitForTick(27, WaitTimeout));
        var arrived = restoredView.Cache.Units.Single(u => u.Id == unit.Id);
        Assert.Equal(deploy.TypeId, arrived.TypeId);
        Assert.False(arrived.Moving);
        Assert.Equal((deploy.Longitude, deploy.Latitude), (arrived.Longitude, arrived.Latitude));
    }

    [Fact]
    public async Task EnvironmentReplicatesOnlyPublicReadingsToBothClients()
    {
        var world = StaticWorld.Load("valleys");
        var host = await _harness.ConnectAsync("Host", Ct);
        var listing = await host.CreateGameAsync(new CreateGameRequest
        {
            Name = "weather",
            WorldId = world.WorldId,
            StartDate = StartDate,
            Seed = 9,
        }, Ct);
        var session = await host.JoinGameAsync(listing.SessionId, world.ContentHash, Ct);
        await session.UpdateSettingsAsync(new GameSettings { AllowDebugCommands = true }, Ct);
        var guest = await _harness.ConnectAsync("guest", Ct);
        var other = await guest.JoinGameAsync(listing.SessionId, world.ContentHash, Ct);
        await session.StartGameAsync(paused: true, Ct);
        await using var first = await session.SubscribeAsync(Ct);
        await using var second = await other.SubscribeAsync(Ct);
        Assert.Equal(new DateOnly(2000, 1, 1), first.Cache.Weather!.Date);
        var tick = await session.DebugStepAsync(25, Ct);
        Assert.True(first.Cache.WaitForTick(tick.TickNumber, WaitTimeout));
        Assert.True(second.Cache.WaitForTick(tick.TickNumber, WaitTimeout));
        var summary = first.Cache.Weather!;
        Assert.Equal(new DateOnly(2000, 1, 2), summary.Date);
        Assert.Equal(4, summary.Stations.Length);
        Assert.All(summary.Stations, s => Assert.Equal("magic.dark_corruption", Assert.Single(s.Sources).SourceId));
        Assert.NotEqual(0, summary.Stations.Single(s => s.CellId == 40).AppliedShiftMC);
        static byte[] Encode(WeatherSummary? w) =>
            WireCodec.Encode(new ServerMessages.StreamUpdatePush(new SessionStreamUpdate { Weather = w }));
        Assert.Equal(Encode(summary), Encode(second.Cache.Weather));
    }

    [Fact]
    public async Task SimulatedWeatherIsChosenAtCreation_AndSendsMapsOnRequest()
    {
        var world = StaticWorld.Load("earth-old");
        var host = await _harness.ConnectAsync("Host", Ct);
        var worlds = await host.ListWorldsAsync(Ct);
        Assert.True(worlds.Single(w => w.WorldId == world.WorldId).SupportsSimulatedWeather);
        Assert.False(worlds.Single(w => w.WorldId == WorldId).SupportsSimulatedWeather);
        await Assert.ThrowsAsync<ArgumentException>(() => host.CreateGameAsync(new CreateGameRequest
        {
            Name = "flat", WorldId = WorldId, StartDate = StartDate, SimulatedWeather = true,
        }, Ct));

        var listing = await host.CreateGameAsync(new CreateGameRequest
        {
            Name = "weather", WorldId = world.WorldId, StartDate = StartDate, Seed = 9, SimulatedWeather = true,
        }, Ct);
        Assert.True(listing.SimulatedWeather);
        var session = await host.JoinGameAsync(listing.SessionId, world.ContentHash, Ct);
        await session.UpdateSettingsAsync(new GameSettings { AllowDebugCommands = true }, Ct);
        await session.StartGameAsync(paused: true, Ct);
        await using var stream = await session.SubscribeAsync(Ct);
        Assert.True(stream.Cache.SimulatedWeather);
        Assert.Equal(new DateOnly(2000, 1, 1), stream.Cache.Weather!.Date);
        await session.DebugStepAsync(3, Ct);

        var map = await session.GetWeatherMapAsync("temperature", Ct);
        Assert.Equal(StartDate.AddHours(3).UtcDateTime, map.Head.Time);
        Assert.True(map.Value(5, 20) > map.Value(75, 100));
        var place = await session.GetWeatherPlaceAsync(48.85f, 2.35f, Ct);
        Assert.InRange(place.AirT, -25, 25);
        await Assert.ThrowsAsync<ArgumentException>(() => session.GetWeatherMapAsync("nonsense", Ct));
    }

    [Fact]
    public async Task GpuOption_RunsSimulatedWeather_WithOrWithoutACard()
    {
        await using var server = await ServerTestHarness.StartAsync(new SessionRuntimeOptions { UseGpu = true }, Ct);
        var world = StaticWorld.Load("earth-old");
        var host = await server.ConnectAsync("Host", Ct);
        var listing = await host.CreateGameAsync(new CreateGameRequest
        {
            Name = "weather", WorldId = world.WorldId, StartDate = StartDate, Seed = 9, SimulatedWeather = true,
        }, Ct);
        var session = await host.JoinGameAsync(listing.SessionId, world.ContentHash, Ct);
        await session.UpdateSettingsAsync(new GameSettings { AllowDebugCommands = true }, Ct);
        await session.StartGameAsync(paused: true, Ct);
        await session.DebugStepAsync(2, Ct);
        var map = await session.GetWeatherMapAsync("temperature", Ct);
        Assert.Equal(StartDate.AddHours(2).UtcDateTime, map.Head.Time);
    }

    [Fact]
    public async Task GpuOption_DecidesTheWeatherOfNewGames_AndTellsClients()
    {
        await using var server = await ServerTestHarness.StartAsync(new SessionRuntimeOptions { UseGpu = true }, Ct);
        var client = await server.ConnectAsync("Host", Ct);
        var worlds = await client.ListWorldsAsync(Ct);
        Assert.All(worlds, w => Assert.Equal(w.SupportsSimulatedWeather, w.AlwaysSimulatedWeather));
        Assert.Contains(worlds, w => w.AlwaysSimulatedWeather);

        // Not asked for by the client.
        async Task<GameListing> Create(string world) => await client.CreateGameAsync(
            new CreateGameRequest { Name = world, WorldId = world, StartDate = StartDate, Seed = 9 }, Ct);
        Assert.True((await Create("earth-old")).SimulatedWeather);
        Assert.False((await Create("test-square")).SimulatedWeather);

        var other = await _harness.ConnectAsync("Other", Ct);
        // Without the option only a planet that has no other weather.
        Assert.Equal(["divide"], (await other.ListWorldsAsync(Ct)).Where(w => w.AlwaysSimulatedWeather).Select(w => w.WorldId));
        Assert.True((await other.CreateGameAsync(new CreateGameRequest { Name = "divide", WorldId = "divide", StartDate = StartDate, Seed = 9 }, Ct)).SimulatedWeather);
    }

    [Fact]
    public async Task OneServerRunsGamesWithDifferentAddOns_AndTheirSavesKeepThem()
    {
        var hashes = new List<string>();
        foreach (string[] addOns in new string[][] { [], ["quiet-summer"] })
        {
            // A client is in one game at a time, and a game ends when its host leaves.
            var client = await _harness.ConnectAsync($"Host{addOns.Length}", Ct);
            var second = await _harness.ConnectAsync($"Reload{addOns.Length}", Ct);
            var created = await client.CreateGameAsync(
                new CreateGameRequest { Name = "game", WorldId = WorldId, AddOns = addOns, StartDate = StartDate, Seed = 9 }, Ct);
            Assert.Equal(addOns, created.AddOns);
            WorldCatalog.RequirePacks(created.Packs);
            var world = StaticWorld.Load(WorldId, created.AddOns);
            hashes.Add(world.ContentHash);
            var session = await client.JoinGameAsync(created.SessionId, world.ContentHash, Ct);
            await using var view = await session.SubscribeAsync(Ct);
            Assert.Equal(addOns, view.Cache.AddOns);
            var name = $"game{addOns.Length}";
            await session.SaveAsync(name, Ct);

            var loaded = await second.LoadGameAsync(name, name, Ct);
            Assert.Equal(created.Packs, loaded.Packs);
            Assert.Equal(addOns, loaded.AddOns);
            await second.JoinGameAsync(loaded.SessionId, world.ContentHash, Ct);
        }

        Assert.NotEqual(hashes[0], hashes[1]);
        // Both games are still there, and the one with the add-on refuses a client without it.
        var guest = await _harness.ConnectAsync("Guest", Ct);
        var games = (await guest.ListGamesAsync(Ct)).Where(g => g.Name == "game").ToArray();
        Assert.Equal(2, games.Length);
        await Assert.ThrowsAsync<ContentMismatchException>(() =>
            guest.JoinGameAsync(games.Single(g => g.AddOns.Length == 1).SessionId, hashes[0], Ct));
    }

    [Fact]
    public async Task SaveNamesThePacksThatAreMissing()
    {
        var (client, session) = await HostGameAsync();
        await session.SaveAsync("changed", Ct);
        var path = Path.Combine(_harness.SaveDirectory, "changed.json");
        var json = await File.ReadAllTextAsync(path, Ct);
        Assert.Contains("content.climate", json, StringComparison.Ordinal); // what changing packs of a save will need
        await File.WriteAllTextAsync(path, json.Replace("test-square@", "winter@1.0,test-square@", StringComparison.Ordinal), Ct);
        var error = await Assert.ThrowsAnyAsync<Exception>(() => client.LoadGameAsync("changed", "changed", Ct));
        Assert.Contains("winter 1.0 (not installed)", error.Message, StringComparison.Ordinal);

        error = await Assert.ThrowsAnyAsync<Exception>(() => client.CreateGameAsync(
            new CreateGameRequest { Name = "x", WorldId = WorldId, AddOns = ["winter"], StartDate = StartDate, Seed = 1 }, Ct));
        Assert.Contains("'winter'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WeatherMapsAreRefusedByOtherWeatherModels()
    {
        var (_, session) = await HostGameAsync();
        await Assert.ThrowsAsync<CommandRejectedException>(() => session.GetWeatherMapAsync("temperature", Ct));
        await Assert.ThrowsAsync<CommandRejectedException>(() => session.GetWeatherPlaceAsync(0, 0, Ct));
    }

    [Fact]
    public async Task DivideWeatherMatchesOfflineSettlementAcrossSaveAndReplay()
    {
        var world = StaticWorld.Load("divide");
        var start = new DateTimeOffset(2023, 12, 31, 0, 0, 0, TimeSpan.Zero);
        var reference = EnvironmentModel.Simulate(world.Environment!, DateOnly.FromDateTime(start.UtcDateTime), 42);
        var host = await _harness.ConnectAsync("Host", Ct);
        var listing = await host.CreateGameAsync(new CreateGameRequest
        {
            Name = "divide", WorldId = world.WorldId, StartDate = start, Seed = 42,
        }, Ct);
        var session = await host.JoinGameAsync(listing.SessionId, world.ContentHash, Ct);
        await session.UpdateSettingsAsync(new GameSettings { AllowDebugCommands = true }, Ct);
        await session.StartGameAsync(paused: true, Ct);
        await using var original = await session.SubscribeAsync(Ct);
        var first = await session.DebugStepAsync(2 * 24, Ct);
        Assert.True(original.Cache.WaitForTick(first.TickNumber, WaitTimeout));
        reference.AdvanceTo(new(2024, 1, 2));
        var expected = Encode(WeatherProjection.Project(reference));
        Assert.Equal(expected, Encode(original.Cache.Weather));
        await session.SaveAsync("first", Ct);

        var other = await _harness.ConnectAsync("Reload", Ct);
        var loaded = await other.LoadGameAsync("replay", "first", Ct);
        var replay = await other.JoinGameAsync(loaded.SessionId, world.ContentHash, Ct);
        var guest = await _harness.ConnectAsync("Observer", Ct);
        var observer = await guest.JoinGameAsync(loaded.SessionId, world.ContentHash, Ct);
        await replay.StartGameAsync(paused: true, Ct);
        await using var resumed = await replay.SubscribeAsync(Ct);
        await using var shared = await observer.SubscribeAsync(Ct);
        Assert.Equal(expected, Encode(resumed.Cache.Weather));
        Assert.Equal(expected, Encode(shared.Cache.Weather));

        var second = await session.DebugStepAsync(24, Ct);
        var repeated = await replay.DebugStepAsync(24, Ct);
        Assert.Equal(second.TickNumber, repeated.TickNumber);
        reference.AdvanceTo(new(2024, 1, 3));
        expected = Encode(WeatherProjection.Project(reference));
        foreach (var cache in new[] { original.Cache, resumed.Cache, shared.Cache })
        {
            Assert.True(cache.WaitForTick(second.TickNumber, WaitTimeout));
            Assert.Equal(expected, Encode(cache.Weather));
        }

        static byte[] Encode(WeatherSummary? weather) => WireCodec.Encode(
            new ServerMessages.StreamUpdatePush(new SessionStreamUpdate { Weather = weather }));
    }

    [Fact]
    public async Task Handshake_AssignsPlayerIdFromSanitizedName()
    {
        var client = await _harness.ConnectAsync("Al ice/../", Ct);

        Assert.StartsWith("Alice-", client.PlayerId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WireRequests_EmitActivitiesAndMarkErrorReplies()
    {
        var activities = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "SimEngine.Client",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activities.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);
        using var parent = new Activity("telemetry-test").SetIdFormat(ActivityIdFormat.W3C).Start();

        var client = await _harness.ConnectAsync("guest", Ct);
        await Assert.ThrowsAsync<RemoteRequestException>(() => client.JoinGameAsync("no-such-game", _contentHash, Ct));

        var captured = activities.Where(activity => activity.TraceId == parent.TraceId).ToArray();
        Assert.Contains(captured, activity => activity.GetTagItem("simengine.request.type") as string == "Hello");
        Assert.Contains(captured, activity => activity.GetTagItem("simengine.request.type") as string == "JoinGame"
            && activity.Status == ActivityStatusCode.Error);
    }

    [Fact]
    public async Task Commands_EmitIndividualServerActivitiesAndClientEvents()
    {
        var activities = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "SimEngine.Client" or "SimEngine.Server",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activities.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);
        var (_, session) = await HostGameAsync();
        using var parent = new Activity("command-telemetry-test").SetIdFormat(ActivityIdFormat.W3C).Start();

        await Assert.ThrowsAsync<CommandRejectedException>(() => session.SendCommandsAsync(
            [new SelectEntityCommand(null), new PausePlayerCommand()], Ct));

        var request = Assert.Single(activities, activity => activity.TraceId == parent.TraceId
            && activity.GetTagItem("simengine.request.type") as string == "SendCommands");
        Assert.Equal(ActivityStatusCode.Error, request.Status);
        var events = request.Events.ToArray();
        Assert.Equal(2, events.Length);
        Assert.Equal("SelectEntityCommand", events[0].Tags.Single(tag => tag.Key == "simengine.command.type").Value);
        Assert.Equal("PausePlayerCommand", events[1].Tags.Single(tag => tag.Key == "simengine.command.type").Value);
        var commands = activities.Where(activity => activity.OperationName == "session.command"
            && activity.GetTagItem("simengine.session.id") as string == session.SessionId).ToArray();
        Assert.Contains(commands, activity => activity.GetTagItem("simengine.command.type") as string == "SelectEntityCommand"
            && activity.Status != ActivityStatusCode.Error);
        Assert.Contains(commands, activity => activity.GetTagItem("simengine.command.type") as string == "PausePlayerCommand"
            && activity.Status == ActivityStatusCode.Error);
    }

    [Fact]
    public async Task RequestBeforeHello_IsRejectedAndDisconnected()
    {
        var raw = new RawClient(await _harness.ConnectRawAsync(Ct));

        var id = raw.Send(id => new ClientMessages.ListWorlds(id));

        var error = Assert.IsType<ServerMessages.ErrorReply>(await raw.ReceiveAsync());
        Assert.Equal(id, error.RequestId);
        Assert.Equal(WireErrorCode.HandshakeRequired, error.Code);
        Assert.IsType<ServerMessages.DisconnectingPush>(await raw.ReceiveAsync());
        await raw.AssertClosedAsync();
    }

    [Fact]
    public async Task Hello_WithWrongProtocolVersion_IsRejected()
    {
        var raw = new RawClient(await _harness.ConnectRawAsync(Ct));

        raw.Send(id => new ClientMessages.Hello(id, WireProtocol.Version + 1, "old"));

        var error = Assert.IsType<ServerMessages.ErrorReply>(await raw.ReceiveAsync());
        Assert.Equal(WireErrorCode.ProtocolVersionMismatch, error.Code);
        Assert.IsType<ServerMessages.DisconnectingPush>(await raw.ReceiveAsync());
        await raw.AssertClosedAsync();
    }

    [Fact]
    public async Task MalformedMessage_Disconnects()
    {
        var raw = new RawClient(await _harness.ConnectRawAsync(Ct));

        raw.Connection.TrySend("{\"$type\":\"shutdownServer\"}"u8.ToArray());

        Assert.IsType<ServerMessages.DisconnectingPush>(await raw.ReceiveAsync());
        await raw.AssertClosedAsync();
    }

    [Fact]
    public async Task SessionRequest_ForSessionNotJoined_IsRejected()
    {
        var (_, session) = await HostGameAsync();
        var raw = new RawClient(await _harness.ConnectRawAsync(Ct));
        raw.Send(id => new ClientMessages.Hello(id, WireProtocol.Version, "intruder"));
        Assert.IsType<ServerMessages.WelcomeReply>(await raw.ReceiveAsync());

        raw.Send(id => new ClientMessages.StartGame(id, session.SessionId, Paused: false));

        var error = Assert.IsType<ServerMessages.ErrorReply>(await raw.ReceiveAsync());
        Assert.Equal(WireErrorCode.NotJoined, error.Code);
        Assert.Equal(SessionStage.Lobby, (await session.GetStatusAsync(Ct)).Stage);
    }

    [Fact]
    public async Task Join_UnknownSession_IsRejected()
    {
        var client = await _harness.ConnectAsync("guest", Ct);

        var error = await Assert.ThrowsAsync<RemoteRequestException>(() => client.JoinGameAsync("no-such-game", _contentHash, Ct));
        Assert.Equal(WireErrorCode.UnknownSession, error.Code);
    }

    [Fact]
    public async Task Join_WithMismatchedContent_ReportsBothHashes()
    {
        var (_, session) = await HostGameAsync();
        var guest = await _harness.ConnectAsync("guest", Ct);

        var error = await Assert.ThrowsAsync<ContentMismatchException>(() => guest.JoinGameAsync(session.SessionId, "other-hash", Ct));

        Assert.Equal(_contentHash, error.ExpectedHash);
        Assert.Equal("other-hash", error.ActualHash);
    }

    [Fact]
    public async Task NonHost_CannotStartOrChangeSettings()
    {
        var (_, hostSession) = await HostGameAsync();
        var guest = await _harness.ConnectAsync("guest", Ct);
        var guestSession = await guest.JoinGameAsync(hostSession.SessionId, _contentHash, Ct);

        await Assert.ThrowsAsync<CommandRejectedException>(() => guestSession.StartGameAsync(ct: Ct));
        await Assert.ThrowsAsync<CommandRejectedException>(() => guestSession.UpdateSettingsAsync(new GameSettings(), Ct));
        Assert.Equal(hostSession.PlayerId, (await guestSession.GetStatusAsync(Ct)).HostPlayerId);
    }

    [Fact]
    public async Task TwoClients_SeeTheSameTicks()
    {
        var (_, hostSession) = await HostGameAsync();
        var guest = await _harness.ConnectAsync("guest", Ct);
        var guestSession = await guest.JoinGameAsync(hostSession.SessionId, _contentHash, Ct);
        await hostSession.StartGameAsync(paused: true, Ct);
        await using var hostView = await hostSession.SubscribeAsync(Ct);
        await using var guestView = await guestSession.SubscribeAsync(Ct);

        Assert.Equal(TimeSpan.FromHours(1), guestView.Cache.TickDuration);
        var result = await hostSession.DebugStepAsync(31 * 24, Ct);
        Assert.Equal(StartDate.AddMonths(1), result.CurrentDate);

        Assert.True(hostView.Cache.WaitForTick(result.TickNumber, WaitTimeout));
        Assert.True(guestView.Cache.WaitForTick(result.TickNumber, WaitTimeout));
        Assert.Equal(result.CurrentDate, guestView.Cache.CurrentDate);
        Assert.True(guestView.Cache.TryGetCountry("ALP", out var guestAlpha));
        Assert.True(hostView.Cache.TryGetCountry("ALP", out var hostAlpha));
        Assert.True(guestAlpha.FundsE2 > 0);
        Assert.Equal(hostAlpha.FundsE2, guestAlpha.FundsE2);
    }

    [Fact]
    public async Task PauseControl_IsEnforcedForNonHost()
    {
        var (_, hostSession) = await HostGameAsync(new GameSettings { PauseControl = ControlAccess.HostOnly, InitialSpeed = 1 });
        var guest = await _harness.ConnectAsync("guest", Ct);
        var guestSession = await guest.JoinGameAsync(hostSession.SessionId, _contentHash, Ct);
        await hostSession.StartGameAsync(ct: Ct);

        await Assert.ThrowsAsync<CommandRejectedException>(() => guestSession.SendCommandAsync(new PausePlayerCommand(), Ct));
        await hostSession.SendCommandAsync(new PausePlayerCommand(), Ct);

        Assert.Equal(SessionStage.Paused, (await guestSession.GetStatusAsync(Ct)).Stage);
    }

    [Fact]
    public async Task Save_AcceptsPlainNames_AndRejectsPathsAndNonHosts()
    {
        var (_, hostSession) = await HostGameAsync();
        var guest = await _harness.ConnectAsync("guest", Ct);
        var guestSession = await guest.JoinGameAsync(hostSession.SessionId, _contentHash, Ct);

        Assert.Equal("first.json", await hostSession.SaveAsync("first", Ct));
        Assert.True(File.Exists(Path.Combine(_harness.SaveDirectory, "first.json")));

        await Assert.ThrowsAsync<ArgumentException>(() => hostSession.SaveAsync(@"..\escape", Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => hostSession.SaveAsync(Path.Combine(Path.GetTempPath(), "abs.json"), Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => hostSession.SaveAsync("CON", Ct));
        await Assert.ThrowsAsync<CommandRejectedException>(() => guestSession.SaveAsync("guest", Ct));
    }

    [Fact]
    public async Task Load_CreatesLobbyGameFromSave()
    {
        var settings = new GameSettings
        {
            PauseControl = ControlAccess.Anyone,
            SpeedControl = ControlAccess.Anyone,
            AllowDebugCommands = true,
            InitialSpeed = 5,
        };
        var (_, hostSession) = await HostGameAsync(settings);
        await hostSession.StartGameAsync(paused: true, Ct);
        await hostSession.DebugStepAsync(5, Ct);
        await hostSession.SaveAsync("loadme", Ct);
        var other = await _harness.ConnectAsync("other", Ct);

        var listing = await other.LoadGameAsync("loaded", "loadme", Ct);
        var session = await other.JoinGameAsync(listing.SessionId, _contentHash, Ct);

        var status = await session.GetStatusAsync(Ct);
        Assert.Equal(SessionStage.Lobby, status.Stage);
        Assert.Equal(5, status.TickNumber);
        Assert.Equal(other.PlayerId, status.HostPlayerId);
        Assert.Equal(settings, status.Settings);
        Assert.Equal(settings.InitialSpeed, status.Speed);

        var guest = await _harness.ConnectAsync("guest", Ct);
        await guest.JoinGameAsync(listing.SessionId, _contentHash, Ct);
        await session.StartGameAsync(paused: true, Ct);
        Assert.Equal(6, (await session.DebugStepAsync(1, Ct)).TickNumber);
    }

    [Fact]
    public async Task HostLeaving_EndsSessionForEveryone()
    {
        var (_, hostSession) = await HostGameAsync();
        var guest = await _harness.ConnectAsync("guest", Ct);
        var guestSession = await guest.JoinGameAsync(hostSession.SessionId, _contentHash, Ct);
        await using var guestView = await guestSession.SubscribeAsync(Ct);

        await hostSession.LeaveAsync(Ct);

        Assert.True(guestView.Cache.WaitForChange(guestView.Cache.Sequence, WaitTimeout));
        Assert.Equal(SessionStage.Ended, guestView.Cache.Stage);
        Assert.NotNull(guestView.Cache.EndReason);
        Assert.DoesNotContain(await guest.ListGamesAsync(Ct), g => g.SessionId == hostSession.SessionId);
    }

    [Fact]
    public async Task HostDisconnecting_EndsSession()
    {
        var (host, hostSession) = await HostGameAsync();
        var guest = await _harness.ConnectAsync("guest", Ct);
        var guestSession = await guest.JoinGameAsync(hostSession.SessionId, _contentHash, Ct);
        await using var guestView = await guestSession.SubscribeAsync(Ct);

        await host.DisposeAsync();

        Assert.True(guestView.Cache.WaitForChange(guestView.Cache.Sequence, WaitTimeout));
        Assert.Equal(SessionStage.Ended, guestView.Cache.Stage);
    }

    [Fact]
    public async Task GuestDisconnecting_InLobby_RemovesPlayer()
    {
        var (_, hostSession) = await HostGameAsync();
        var guest = await _harness.ConnectAsync("guest", Ct);
        await guest.JoinGameAsync(hostSession.SessionId, _contentHash, Ct);
        Assert.Equal(2, (await hostSession.GetStatusAsync(Ct)).Players.Length);

        await guest.DisposeAsync();

        var deadline = DateTime.UtcNow + WaitTimeout;
        while ((await hostSession.GetStatusAsync(Ct)).Players.Length != 1 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, Ct);
        }

        Assert.Equal([hostSession.PlayerId], (await hostSession.GetStatusAsync(Ct)).Players.Select(p => p.Id));
    }

    [Fact]
    public async Task Lobby_PushesPlayerNamesAndSettingsToSubscribers()
    {
        var (_, hostSession) = await HostGameAsync();
        await using var hostView = await hostSession.SubscribeAsync(Ct);
        var guest = await _harness.ConnectAsync("Guest Player", Ct);

        await guest.JoinGameAsync(hostSession.SessionId, _contentHash, Ct);

        await WaitUntilAsync(() => hostView.Cache.Players.Count == 2);
        Assert.Contains(hostView.Cache.Players, p => p.Id == guest.PlayerId && p.Name == "Guest Player" && p.Connected);

        await hostSession.UpdateSettingsAsync(new GameSettings { InitialSpeed = 4 }, Ct);
        await WaitUntilAsync(() => hostView.Cache.Settings.InitialSpeed == 4);
    }

    [Fact]
    public async Task Lobby_ControlIsExclusive_ReplicatedAndLockedAtStart()
    {
        var (_, host) = await HostGameAsync();
        var guest = await _harness.ConnectAsync("guest", Ct);
        var other = await guest.JoinGameAsync(host.SessionId, _contentHash, Ct);
        await using var view = await host.SubscribeAsync(Ct);
        var alpha = view.Cache.Countries.Single(c => c.Tag == "ALP");
        Assert.NotNull(alpha.ControllableEntityId);
        var select = new SelectEntityCommand(alpha.ControllableEntityId);

        await other.SendCommandAsync(select, Ct);
        await WaitUntilAsync(() => view.Cache.GetControlledCountry(guest.PlayerId)?.Tag == "ALP");
        await Assert.ThrowsAsync<CommandRejectedException>(() => host.SendCommandAsync(select, Ct));
        await Assert.ThrowsAsync<CommandRejectedException>(() => other.SendCommandAsync(new SelectEntityCommand(0), Ct));
        Assert.Equal(alpha.ControllableEntityId, (await host.GetStatusAsync(Ct)).Players.Single(p => p.Id == guest.PlayerId).ControlledEntityId);

        await other.SendCommandAsync(new SelectEntityCommand(null), Ct);
        await host.SendCommandAsync(select, Ct);
        await host.StartGameAsync(paused: true, Ct);
        await Assert.ThrowsAsync<CommandRejectedException>(() => host.SendCommandAsync(new SelectEntityCommand(null), Ct));
        await WaitUntilAsync(() => view.Cache.GetControlledCountry(host.PlayerId)?.Tag == "ALP");
        Assert.Null(view.Cache.GetControlledCountry(guest.PlayerId));
    }

    [Fact]
    public async Task GuestDisconnecting_AfterStart_StaysMemberMarkedDisconnected()
    {
        var (_, hostSession) = await HostGameAsync();
        var guest = await _harness.ConnectAsync("guest", Ct);
        var session = await guest.JoinGameAsync(hostSession.SessionId, _contentHash, Ct);
        await using var hostView = await hostSession.SubscribeAsync(Ct);
        var id = hostView.Cache.Countries[0].ControllableEntityId;
        Assert.NotNull(id);
        await session.SendCommandAsync(new SelectEntityCommand(id), Ct);
        await hostSession.StartGameAsync(paused: true, Ct);

        await guest.DisposeAsync();

        await WaitUntilAsync(() => hostView.Cache.Players.Any(p => p.Id == guest.PlayerId && !p.Connected));
        Assert.Null(hostView.Cache.Players.Single(p => p.Id == guest.PlayerId).ControlledEntityId);
        Assert.Equal(SessionStage.Paused, hostView.Cache.Stage);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the condition.");
            await Task.Delay(20, Ct);
        }
    }

    [Fact]
    public async Task ClientThatStopsAcking_GetsMergedCatchUpAfterAck()
    {
        const int maxUnacked = 10; // SessionRuntimeOptions.Default
        var (_, hostSession) = await HostGameAsync();
        var raw = new RawClient(await _harness.ConnectRawAsync(Ct));
        raw.Send(id => new ClientMessages.Hello(id, WireProtocol.Version, "lagger"));
        Assert.IsType<ServerMessages.WelcomeReply>(await raw.ReceiveAsync());
        raw.Send(id => new ClientMessages.JoinGame(id, hostSession.SessionId, _contentHash));
        Assert.IsType<ServerMessages.OkReply>(await raw.ReceiveAsync());
        await hostSession.StartGameAsync(paused: true, Ct);
        raw.Send(id => new ClientMessages.Subscribe(id, hostSession.SessionId));
        await raw.ReceiveUntilAsync<ServerMessages.SnapshotReply>();

        await hostSession.DebugStepAsync(30, Ct);

        var updates = new List<SessionStreamUpdate>();
        for (var i = 0; i < maxUnacked; i++)
        {
            updates.Add(Assert.IsType<ServerMessages.StreamUpdatePush>(await raw.ReceiveAsync()).Update);
        }

        await Task.Delay(200, Ct);
        Assert.False(raw.Connection.Incoming.TryPeek(out _));

        raw.Send(new ClientMessages.AckUpdate(hostSession.SessionId, updates[^1].Sequence));

        var merged = Assert.IsType<ServerMessages.StreamUpdatePush>(await raw.ReceiveAsync()).Update;
        Assert.Equal(30, merged.Tick.TickNumber);
        Assert.Equal(30 - maxUnacked, merged.Tick.TicksExecuted);
    }

    private sealed class RawClient(ITransportConnection connection)
    {
        private long _nextId;

        public ITransportConnection Connection { get; } = connection;

        public long Send(Func<long, ClientMessage> create)
        {
            var id = ++_nextId;
            Send(create(id));
            return id;
        }

        public void Send(ClientMessage message) => Assert.True(Connection.TrySend(WireCodec.Encode(message)));

        public async Task<ServerMessage> ReceiveAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(WaitTimeout);
            var data = await Connection.Incoming.ReadAsync(timeout.Token);
            return WireCodec.DecodeServer(data.Span);
        }

        public async Task<T> ReceiveUntilAsync<T>()
            where T : ServerMessage
        {
            while (true)
            {
                if (await ReceiveAsync() is T match)
                {
                    return match;
                }
            }
        }

        public async Task AssertClosedAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(WaitTimeout);
            Assert.False(await Connection.Incoming.WaitToReadAsync(timeout.Token));
        }
    }
}

/// <summary>Gateway scenarios over the in-process transport (single-player path).</summary>
public sealed class InProcGatewayTests : GatewayTests
{
    protected override Task<ServerTestHarness> StartHarnessAsync() => ServerTestHarness.StartAsync(Ct);
}

/// <summary>Gateway scenarios over TCP loopback (multiplayer path).</summary>
public sealed class TcpGatewayTests : GatewayTests
{
    protected override Task<ServerTestHarness> StartHarnessAsync() => ServerTestHarness.StartTcpAsync(Ct);
}
