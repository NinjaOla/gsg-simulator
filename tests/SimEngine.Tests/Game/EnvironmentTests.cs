using System.Text.Json;
using SimEngine.Game;
using SimEngine.Game.Seeding;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.Ids;
using SimEngine.Systems;
using SimEngine.Time;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class EnvironmentTests
{
    private static readonly DateTimeOffset EndJanuary = new(2024, 1, 31, 22, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Start = new(2023, 12, 31);

    private static GameDefinition Definition(string id) =>
        GameDefinition.CreateDefault(id, GameContentDefaults.ContentVersion, WorldCatalog.ComputeContentHash(WorldCatalog.Find(id)!));

    private static SimulationEngine Create(GameDefinition game, bool parallel = false) => new(new SimulationEngineOptions
    {
        StartDate = EndJanuary,
        Seed = 42,
        EnableParallelBatches = parallel,
        ComponentCodecs = game.ComponentCodecs,
        StateSectionCodecs = game.StateSectionCodecs,
        SaveMetadata = game.SaveMetadata,
    }, game.Systems);

    private static SimulationEngine Reload(SimulationEngine engine, GameDefinition game)
    {
        using var stream = new MemoryStream();
        engine.Save(stream);
        stream.Position = 0;
        return SimulationEngine.Load(stream, game.Systems, game.ComponentCodecs, game.StateSectionCodecs, game.SaveMetadata);
    }

    [Fact]
    public void WorldRegionsCoverLandButNotSpaceAndFollowLocalSeasons()
    {
        var world = StaticWorld.Load("world_admin1");
        var map = Assert.IsType<EnvironmentMap>(world.Environment);
        var space = Assert.IsType<SpaceMap>(world.Space);
        foreach (var province in world.Provinces)
        {
            var id = province.ProvinceId;
            Assert.Equal(space.BodyOf(id) == "earth", map.ProvinceRegions.ContainsKey(id.Value));
        }
        Assert.Equal("Tropical rainforest", map.ProvinceRegions[472]); // Amazonas
        Assert.Equal("Ice cap", map.ProvinceRegions[148]); // Antarctica
        Assert.True(map.ProvinceNormal(2981, 1).TemperatureC10 < 0); // Oslo
        Assert.True(map.ProvinceNormal(2981, 7).TemperatureC10 > 100);
        Assert.True(map.ProvinceNormal(168, 1).TemperatureC10 > map.ProvinceNormal(168, 7).TemperatureC10); // NSW
        Assert.True(map.ProvinceNormal(472, 1).PrecipitationMm10 > 1_000);

        var definition = GameDefinition.CreateDefault(world.WorldId, GameContentDefaults.ContentVersion, world.ContentHash);
        var start = GameSetup.Load().StartDate;
        var engine = new SimulationEngine(new SimulationEngineOptions
        {
            StartDate = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            Seed = 42,
            ComponentCodecs = definition.ComponentCodecs,
            StateSectionCodecs = definition.StateSectionCodecs,
            SaveMetadata = definition.SaveMetadata,
        }, definition.Systems);
        var view = EnvironmentState.For(engine.State);
        Assert.Equal(start, view.LastSettledDate);
        Assert.Contains(view.Stations, id => map.Region(id).Name == "Manaus");
        var resumed = Reload(engine, definition);
        engine.Step();
        resumed.Step();
        Assert.Equal(view.Exposure(168), EnvironmentState.For(resumed.State).Exposure(168));
        Assert.Equal(start.AddDays(1), view.Exposure(168).Date);
    }

    [Fact]
    public void DisabledWorldAndNeutralSequenceStayUnchanged()
    {
        var game = Definition("grid4");
        Assert.DoesNotContain(game.Systems, s => s is EnvironmentSystem);
        Assert.DoesNotContain(game.StateSectionCodecs, c => c is EnvironmentCodec);
        var weather = new EarthWeather(EarthExamples.Regions, Start, 52);
        var neutral = new EarthWeather(EarthExamples.Regions, Start, 52);
        var warm = new EarthWeather(EarthExamples.Regions, Start, 52);
        for (var i = 0; i < 500; i++)
        {
            var baseline = weather.Step();
            Assert.True(baseline.SequenceEqual(neutral.Step(default(Climate))));
            var shifted = warm.Step(new Climate(2000));
            for (var j = 0; j < shifted.Length; j++)
            {
                Assert.Equal(baseline[j].AnomalyC10, shifted[j].AnomalyC10);
                Assert.Equal(baseline[j].TemperatureC10 + 20, shifted[j].TemperatureC10);
            }
        }
    }

    [Fact]
    public void ComposeBeforeClampingAndSettleAtTheFinalTemperature()
    {
        var region = new WeatherRegion("valley", [.. Enumerable.Repeat(new MonthlyNormal(30, 0), 12)], NewWetDayMm10: 120);
        var cold = new EarthWeather([region], Start, 2);
        var warm = new EarthWeather([region], Start, 2);
        var a = new Climate(-40_000, 2_000_000, 500_000, -1_000_000);
        var b = new Climate(36_832, -1_000_000, -200_000);
        var snow = cold.Step(a + b)[0];
        var rain = warm.Step((b + a) with { MeanTemperatureMC = 0 })[0];
        Assert.Equal(-2, snow.TemperatureC10);
        Assert.True(snow.SnowfallMm10 > 0);
        Assert.Equal(snow.SnowfallMm10, rain.RainMm10);
        Assert.Equal(1_300_000, (a + b).Resolve().IntensityE6);
        Assert.Equal(0, new EarthWeather([region with { NewWetDayMm10 = 0 }], Start, 2).Step(a + b)[0].SnowfallMm10);
        Assert.Equal(3, EarthWeather.SettleWater(new WeatherDay { SoilMm10 = 3 }, 50, 0, 0, false, 50, 3_000_000).EvaporationMm10);
    }

    [Fact]
    public void DeliveredLinesSurviveSaveAndOnlyCloseBeforeMidnight()
    {
        var game = Definition("climate");
        var engine = Create(game);
        var line = new EnvironmentalInput("climate", "fuel", 1, "co2.emittedTonnes", 1, EndJanuary.AddHours(1), 100);
        engine.Events.Publish(line with { SettlementId = 2, CompletedAtUtc = EndJanuary.AddHours(2), Quantity = 20 });
        engine.Events.Publish(line);
        engine.Events.Publish(new EnvironmentalInput("climate", "capture", 1, "co2.removedTonnes", 10, EndJanuary, 100));
        engine.Step(TimeSpan.FromHours(1));
        engine = Reload(engine, game);
        var model = EnvironmentState.For(engine.State);
        Assert.Equal(-4000, model.Inspect(10).Raw.MeanTemperatureMC);
        engine.Step(TimeSpan.FromHours(1));
        Assert.Equal(new CarbonLedger(2_000_000, 100, 100, 0, 2_000_000, 3000, 25, 0, false), model.Ledger("atmosphere"));
        engine.Step();
        engine = Reload(engine, game);
        engine.Step(TimeSpan.FromDays(28));
        model = EnvironmentState.For(engine.State);
        Assert.Equal(new DateOnly(2024, 3, 1), model.LastSettledDate);
        Assert.Equal(new CarbonLedger(2_000_000, 20, 0, 0, 2_000_020, 3000, 49, 95, false), model.Ledger("atmosphere"));
        var inbox = engine.State.GetOrCreateExtension<EnvironmentState>().Current;
        Assert.Throws<InvalidDataException>(() => inbox.Receive(line));
        Assert.Throws<InvalidDataException>(() => inbox.Receive(line with { ProducerId = "unknown" }));
        Assert.Throws<InvalidDataException>(() => inbox.Receive(new("climate", "capture", 2, "co2.removedTonnes", 10,
            EndJanuary.AddMonths(2), 2_000_020)));
    }

    [Fact]
    public void DepositsMoveOneHopRecoverAndReplayThroughLeapDayAndNewYear()
    {
        var game = Definition("valleys");
        var engine = Create(game, parallel: true);
        var other = Create(game);
        var input = new EnvironmentalInput("valleys", "spell", 1, "corruption.depositedUnits", 10, EndJanuary, 100_000);
        foreach (var simulation in new[] { engine, other })
        {
            simulation.Events.Publish(input);
            simulation.Step(TimeSpan.FromHours(1));
            simulation.Step(TimeSpan.FromHours(1));
            var model = EnvironmentState.For(simulation.State);
            var row = Assert.Single(model.Inspect(10).Sources);
            Assert.Equal(396_000, row.Input);
            Assert.Equal(new Climate(-3168, -39600, 198000, 316800), row.Contribution);
            Assert.Equal(49_500, Assert.Single(model.Inspect(20).Sources).Input);
            Assert.Equal(49_500, Assert.Single(model.Inspect(30).Sources).Input);
            Assert.Equal(0, Assert.Single(model.Inspect(40).Sources).Input);
            Assert.Equal(model.Exposure(3), EnvironmentSystem.Exposure.Read(simulation.State, new EntityId(3)));
        }
        engine.Step(TimeSpan.FromDays(20));
        engine = Reload(engine, game);
        engine.Step(TimeSpan.FromDays(320));
        other.StepMany(340);
        var restored = EnvironmentState.For(engine.State);
        var uninterrupted = EnvironmentState.For(other.State);
        foreach (var id in new uint[] { 10, 20, 30, 40 })
        {
            Assert.Equal(uninterrupted.Weather(id), restored.Weather(id));
            Assert.Equal(uninterrupted.Inspect(id).Sources.ToArray(), restored.Inspect(id).Sources.ToArray());
        }
        Assert.Equal(0, restored.Inspect(10).Sources.Single().Input);
        Assert.InRange(restored.Inspect(40).Sources.Single().Input, 1, 20_000);
    }

    [Fact]
    public void PeriodicReferenceWrapAndRegistrationOrderAreIndependent()
    {
        var map = WorldCatalog.Find("climate")!.LoadEnvironment()!;
        var curve = (PeriodicCurve)map.Layers["ice"] with
        {
            PeriodYears = 4,
            InitialPhaseYears = -1,
            ReferencePhaseYears = 1,
            Knots = [new(0, 0), new(2, -4000), new(4, 0)],
        };
        var stock = (LaggedStock)map.Layers["atmosphere"] with { InitialTonnes = 1_000_000 };
        var profile = new EnvironmentProfile(1, "test", [new("valley", map.Region(10).Months)],
            [.. map.Cells.Values], [curve, stock], []);
        var first = new EnvironmentModel(new(profile), Start, 4);
        var second = new EnvironmentModel(new(profile with { Layers = [stock, curve] }), Start, 4);
        Assert.Equal(0, first.Inspect(10).Raw.MeanTemperatureMC);
        first.AdvanceTo(Start.AddDays(1));
        Assert.Equal(2000, first.Inspect(10).Raw.MeanTemperatureMC);
        first.AdvanceTo(Start.AddDays(1).AddYears(2));
        second.AdvanceTo(first.LastSettledDate);
        Assert.Equal(-2000, first.Inspect(10).Raw.MeanTemperatureMC);
        Assert.Equal(first.Weather(10), second.Weather(10));
        Assert.Throws<InvalidDataException>(() => new EnvironmentMap(profile with { Layers = [curve, curve] }));
        Assert.Throws<InvalidDataException>(() => new EnvironmentMap(profile with { Layers = [curve with { PeriodYears = 3 }] }));
    }

    [Fact]
    public void ConsumerReadsTodayButItsCompletedInputsWaitForTomorrow()
    {
        var map = WorldCatalog.Find("valleys")!.LoadEnvironment()!;
        var producer = new SettledSpells(map);
        var environment = new EnvironmentSystem(map);
        ISimulationSystem[] systems = [producer, environment];
        Assert.Contains(environment.Name, SystemDependencyGraph.Build(systems).Dependencies[producer.Name]);
        var engine = new SimulationEngine(new SimulationEngineOptions
        {
            StartDate = EndJanuary,
            Seed = 10,
            StateSectionCodecs = [new EnvironmentCodec(map)],
        }, systems);
        var reports = new List<EnvironmentalInput>();
        using var subscription = engine.Events.Subscribe<EnvironmentalInput>(reports.Add);
        engine.Step();
        var view = EnvironmentState.For(engine.State);
        Assert.Equal(new DateOnly(2024, 2, 1), producer.Exposure.Date);
        Assert.Equal(view.Exposure(1), producer.Exposure);
        Assert.Equal(316_800, view.Inspect(10).Sources.Single().Input);
        Assert.Collection(reports,
            a => Assert.Equal(new EnvironmentalInput("valleys", "spell", 1, "corruption.depositedUnits", 10,
                EndJanuary.AddDays(1), 100_000), a),
            b => Assert.Equal(20u, b.ScopeId));
        engine.Step();
        Assert.Equal(330_106, view.Inspect(10).Sources.Single().Input);
    }

    private sealed class SettledSpells(EnvironmentMap map) : ISimulationSystem
    {
        public string Name => "Spell settlement";
        public string Key => "test.spells";
        public TickCadence Cadence => TickCadence.Daily;
        public int Order => 0;
        public IReadOnlyCollection<StateKey> Reads => EnvironmentSystem.Exposure.Reads;
        public IReadOnlyCollection<StateKey> Writes => [];
        public ProvinceExposure Exposure { get; private set; }

        public void Execute(in SimulationContext ctx)
        {
            Exposure = EnvironmentSystem.Exposure.Read(ctx.State, new EntityId(1));
            if (ctx.TickNumber != 1) return;
            const string kind = "corruption.depositedUnits";
            map.ReportCompleted(ctx, "spell", 0, [new(kind, 20, 2), new(kind, 10, 50_000),
                new(kind, 10, 50_000), new(kind, 30, 0)]);
        }
    }

    [Fact]
    public void UnknownChannelReportsFileLayerAndField()
    {
        var path = WorldCatalog.Find("valleys")!.EnvironmentPath!;
        using var document = JsonDocument.Parse(File.ReadAllText(path).Replace("wetChanceE6", "wetPercent", StringComparison.Ordinal));
        var error = Assert.Throws<InvalidDataException>(() => EnvironmentProfile.Parse(document, path));
        Assert.Contains("valleys.json", error.Message, StringComparison.Ordinal);
        Assert.Contains("magic.dark_corruption", error.Message, StringComparison.Ordinal);
        Assert.Contains("wetPercent", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AStormInProgressResumesWithoutNewDrawsAndCorruptStreamsFail()
    {
        var profile = WorldCatalog.Find("climate")!.LoadEnvironment()!;
        var field = new DecayingField
        {
            Id = "storm",
            LabelKey = "risk",
            BodyId = 0,
            Version = 1,
            Cadence = "daily",
            CapacityUnitsPerCell = 1,
            Initial = [new(10, 1)],
            DecayE6 = 10000,
            BasinAggregation = "coastalAreaMean",
            AtCapacity = new(StormRiskE6: 1_000_000_000),
        };
        var map = new EnvironmentMap(new EnvironmentProfile(1, "test", [new("valley", profile.Region(10).Months)],
            [.. profile.Cells.Values], [field], []));
        var start = new DateOnly(2024, 6, 1);
        var model = new EnvironmentModel(map, start, 7);
        var saved = EnvironmentSnapshot.Capture(model);
        Assert.Equal(1, Assert.Single(saved.Bodies).Episode);
        var restored = new EnvironmentModel(map, start, 0, saved);
        for (var i = 1; i <= 100; i++)
        {
            model.AdvanceTo(start.AddDays(i));
            restored.AdvanceTo(start.AddDays(i));
            Assert.Equal(model.Weather(10), restored.Weather(10));
        }
        Assert.Equal(0, restored.Inspect(10).Sources.Single().Input);
        saved.Bodies[0] = saved.Bodies[0] with { Gulf = default };
        Assert.Throws<InvalidDataException>(() => new EnvironmentModel(map, start, 0, saved));
    }

    [Fact]
    public void WeightedRoundingIsConservativeAndBreaksTiesByCellId()
    {
        Dictionary<uint, Material> field = [];
        LayerState.Distribute(field, [new(30, 10), new(20, 10), new(10, 30)], 8);
        Assert.Equal(5, field[10].Units);
        Assert.Equal(2, field[20].Units);
        Assert.Equal(1, field[30].Units);
    }
}
