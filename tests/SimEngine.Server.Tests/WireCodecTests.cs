using SimEngine.Client;
using SimEngine.Contracts;
using SimEngine.Contracts.Wire;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using Xunit;

namespace SimEngine.Server.Tests;

public sealed class WireCodecTests
{
    [Fact]
    public void DemographicDeltasReplaceTilesRemoveGroupsAndRequireResyncOnGaps()
    {
        var local = new PopulationGroupState(1, 1062, 1062, "NOR", "NOR", null, [10]);
        var occupied = new PopulationGroupState(2, null, 1062, "NOR", "FIN", null, [3]);
        var baseline = new SessionSnapshot { Demographics = new(0, 1, [local], [], []) };
        var cache = new SessionStateCache(baseline);
        void Deliver(long sequence, DemographicUpdate delta)
        {
            var update = new SessionStreamUpdate
            {
                Sequence = sequence, DemographicRevision = delta.Revision, Demographics = delta
            };
            var bytes = WireCodec.Encode(new ServerMessages.StreamUpdatePush(update));
            cache.Apply(Assert.IsType<ServerMessages.StreamUpdatePush>(WireCodec.DecodeServer(bytes)).Update);
        }
        Deliver(1, new(1, 2, [local with { Ages = [7] }, occupied], [], [new(0, 0, [new(1, 2, 3)])]));
        var split = Assert.IsType<DemographicView>(cache.Demographics);
        Assert.Equal("FIN", split.Groups[2].Controller);
        Assert.Equal(10, split.Groups.Values.Sum(g => g.Ages.Sum()));
        Assert.Equal(2, split.Tiles[(0, 0)].Cells[0].Group);
        Deliver(2, new(2, 3, [local], [2], [new(0, 0, [])]));
        Assert.Empty(cache.Demographics!.Tiles);
        Assert.Single(cache.Demographics.Groups);
        Assert.Equal(2, split.Groups.Count);
        Deliver(4, new(4, 5, [occupied], [], []));
        Assert.True(cache.NeedsSnapshot);
        Assert.Equal(2, cache.Sequence);
        cache.ApplySnapshot(baseline with { Sequence = 4, Demographics = new(0, 5, [occupied], [], []) });
        Assert.False(cache.NeedsSnapshot);
        Assert.Equal(2, Assert.Single(cache.Demographics!.Groups).Key);
    }

    [Fact]
    public void FullWorldStreamsWeatherBeyondNamedStations()
    {
        var map = Assert.IsType<EnvironmentMap>(StaticWorld.Load("earth-old").Environment);
        var model = new EnvironmentModel(map, new DateOnly(2024, 7, 1), 42);
        var update = new SessionStreamUpdate { Weather = WeatherProjection.Project(model) };
        var encoded = WireCodec.Encode(new ServerMessages.StreamUpdatePush(update));
        var received = Assert.IsType<ServerMessages.StreamUpdatePush>(WireCodec.DecodeServer(encoded));
        var grid = Assert.IsType<WeatherGrid>(received.Update.Weather!.Grid);
        Assert.True(map.WeatherCells.Length > map.Stations.Length);
        Assert.Equal(map.WeatherCells.Length, grid.TemperatureC10.Length);
        var west = map.WeatherCellIndex(-69, -4);
        var east = map.WeatherCellIndex(-60, -3);
        Assert.NotEqual(west, east);
        Assert.DoesNotContain(map.WeatherCells[west], map.Stations);
        Assert.Equal(west, map.WeatherCellIndex(291, -4));
        Assert.Equal(map.WeatherCellIndex(180, 0), map.WeatherCellIndex(-180, 0));
        Assert.Equal(ThermalSurface.Ocean, map.Region(map.WeatherCells[map.WeatherCellIndex(-150, 0)]).Surface);
        for (var i = 0; i < map.WeatherCells.Length; i++)
        {
            var day = model.Weather(map.WeatherCells[i]);
            var region = map.Region(map.WeatherCells[i]);
            Assert.Equal(i, map.WeatherCellIndex(region.LongitudeE6 / 1e6, region.LatitudeE6 / 1e6));
            Assert.Equal(day.TemperatureC10, grid.TemperatureC10[i]);
            Assert.Equal(day.RainMm10 + day.SnowfallMm10, grid.PrecipitationMm10[i]);
            Assert.Equal(day.SoilMm10, grid.SoilMm10[i]);
        }
    }

    [Fact]
    public void Narrative_RoundTripsAndSurvivesEventFloodAndResyncWithoutDuplicates()
    {
        var args = new LocalizationArguments("DEU", "Germany", -12345, 1234);
        var first = new WorldNews(1, DateTimeOffset.UnixEpoch, "olympics.summer", args);
        var second = new WorldNews(2, first.Date.AddDays(1), "olympics.winter", args);
        var pending = new PendingDecision(2, 7, "event.attend", second.Date.AddDays(2),
            new Dictionary<string, string> { ["yes"] = "common.confirm" }, args);
        var snapshot = new SessionSnapshot { News = [first] };
        var cache = new SessionStateCache(Assert.IsType<ServerMessages.SnapshotReply>(
            WireCodec.DecodeServer(WireCodec.Encode(new ServerMessages.SnapshotReply(1, snapshot)))).Snapshot);
        Assert.Equal([first], cache.News);
        var update = new SessionStreamUpdate
        {
            Sequence = 1,
            News = [first, second],
            PendingDecisions = [pending],
            Events = Enumerable.Repeat("income", 200).ToArray(),
        };
        cache.Apply(Assert.IsType<ServerMessages.StreamUpdatePush>(
            WireCodec.DecodeServer(WireCodec.Encode(new ServerMessages.StreamUpdatePush(update)))).Update);
        Assert.Equal([first, second], cache.News);
        var line = LocalizationCatalog.Current.FormatEvent(second);
        Assert.Contains(line, cache.Events);
        var decision = Assert.Single(cache.PendingDecisions);
        Assert.Equal("common.confirm", decision.Options["yes"]);
        Assert.Equal(args, decision.Arguments);

        var choice = new ChooseEventOptionIntent(decision.InstanceId, "yes");
        var request = new ClientMessages.SendCommands(2, "s", [choice]);
        Assert.Equal(choice, Assert.Single(Assert.IsType<ClientMessages.SendCommands>(
            WireCodec.DecodeClient(WireCodec.Encode(request))).Commands));

        cache.ApplySnapshot(snapshot with { Sequence = 2, News = [second] });
        Assert.Empty(cache.PendingDecisions);
        Assert.Equal([second], cache.News);
        Assert.Single(cache.Events, e => e == line);
    }

    [Fact]
    public void ClientMessages_RoundTrip_IncludingPolymorphicCommands()
    {
        ClientMessage[] messages =
        [
            new ClientMessages.Hello(1, WireProtocol.Version, "alice"),
            new ClientMessages.CreateGame(2, new CreateGameRequest { Name = "g", WorldId = "test-square", StartDate = DateTimeOffset.UnixEpoch, Seed = ulong.MaxValue }),
            new ClientMessages.SendCommands(3, "s", [new PausePlayerCommand(), new ResumePlayerCommand(), new SetSpeedPlayerCommand(4)]),
            new ClientMessages.UpdateSettings(4, "s", new GameSettings { PauseControl = ControlAccess.Anyone, InitialSpeed = 2 }),
            new ClientMessages.AckUpdate("s", 99),
        ];

        foreach (var message in messages)
        {
            var decoded = WireCodec.DecodeClient(WireCodec.Encode(message));
            Assert.Equal(message.GetType(), decoded.GetType());
        }

        var commands = Assert.IsType<ClientMessages.SendCommands>(WireCodec.DecodeClient(WireCodec.Encode(messages[2]))).Commands;
        Assert.Equal<PlayerCommand>([new PausePlayerCommand(), new ResumePlayerCommand(), new SetSpeedPlayerCommand(4)], commands);
        Assert.Equal(ulong.MaxValue, Assert.IsType<ClientMessages.CreateGame>(WireCodec.DecodeClient(WireCodec.Encode(messages[1]))).Request.Seed);
    }

    [Fact]
    public void ServerMessages_RoundTrip()
    {
        var snapshot = new SessionSnapshot
        {
            SessionId = "s",
            WorldId = "test-square",
            CurrentDate = new DateTimeOffset(1836, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Countries = [new CountryState { Tag = "ALP", DisplayName = "Alpha", FundsE2 = 12345, ProvinceCount = 2 }],
            Stage = SessionStage.Paused,
            Players = [new PlayerInfo("a", "Alice", Connected: true), new PlayerInfo("b", "Bob", Connected: false)],
            HostPlayerId = "a",
        };
        var update = new SessionStreamUpdate
        {
            SessionId = "s",
            Sequence = 7,
            Tick = new TickResult { TickNumber = 3, TicksExecuted = 1 },
            HostPlayerId = "a",
            Settings = new GameSettings { InitialSpeed = 4 },
            Players = [new PlayerInfo("a", "Alice", Connected: true)],
            Events = ["e"],
            CountryDeltas = [new CountryTreasuryDelta { Tag = "ALP", FundsE2 = 1 }],
        };

        var decodedSnapshot = Assert.IsType<ServerMessages.SnapshotReply>(
            WireCodec.DecodeServer(WireCodec.Encode(new ServerMessages.SnapshotReply(1, snapshot)))).Snapshot;
        var decodedUpdate = Assert.IsType<ServerMessages.StreamUpdatePush>(
            WireCodec.DecodeServer(WireCodec.Encode(new ServerMessages.StreamUpdatePush(update)))).Update;
        var decodedGame = Assert.IsType<ServerMessages.GameReply>(
            WireCodec.DecodeServer(WireCodec.Encode(new ServerMessages.GameReply(2, null))));

        Assert.Equal(snapshot.CurrentDate, decodedSnapshot.CurrentDate);
        Assert.Equal(snapshot.Countries, decodedSnapshot.Countries);
        Assert.Equal(snapshot.Players, decodedSnapshot.Players);
        Assert.Equal(SessionStage.Paused, decodedSnapshot.Stage);
        Assert.Equal(update.Tick, decodedUpdate.Tick);
        Assert.Equal(update.CountryDeltas, decodedUpdate.CountryDeltas);
        Assert.Equal(update.Players, decodedUpdate.Players);
        Assert.Equal(update.Settings, decodedUpdate.Settings);
        Assert.Equal("a", decodedUpdate.HostPlayerId);
        Assert.Null(decodedGame.Game);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"$type\":\"unknown\"}")]
    [InlineData("{\"$type\":\"hello\",\"requestId\":1,\"protocolVersion\":1}")]
    [InlineData("{\"$type\":\"hello\",\"requestId\":1,\"protocolVersion\":1,\"playerName\":null}")]
    public void Decode_RejectsMalformedOrUnknownMessages(string json)
    {
        Assert.Throws<WireFormatException>(() => WireCodec.DecodeClient(System.Text.Encoding.UTF8.GetBytes(json)));
    }
}
