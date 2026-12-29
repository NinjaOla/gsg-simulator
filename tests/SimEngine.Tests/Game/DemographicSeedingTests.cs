using SimEngine.Game;
using SimEngine.Game.Components;
using SimEngine.Game.Events;
using SimEngine.Game.Population;
using SimEngine.Game.Seeding;
using SimEngine.Game.Systems;
using SimEngine.Game.Worlds;
using SimEngine.Ids;
using SimEngine.State.Loading;
using SimEngine.Systems;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class DemographicSeedingTests(ITestOutputHelper output)
{
    [Fact]
    public void NordicGridSeedsOneGroupPerProvinceAndRestoresProjections()
    {
        var asset = WorldCatalog.Find("earth-demo")!;
        var definition = GameDefinition.CreateDefault(asset.WorldId, "test", WorldCatalog.ComputeContentHash(asset));
        var world = WorldCatalog.LoadWorld(asset);
        var state = WorldLoaders.LoadIntoState(world);
        GameWorldSeeder.Seed(state, world, asset);
        var ledger = state.GetOrCreateExtension<DemographicState>().Ledger;
        Assert.Equal(65, ledger.Groups.Count);
        Assert.Equal(244905, ledger.Cells.Count);
        var residents = ledger.Cells.Values.GroupBy(c => c.Regime).ToDictionary(g => g.Key, g => g.Sum(c => c.Residents));
        foreach (var (regime, group) in ledger.Groups)
        {
            Assert.Equal(regime.Origin, regime.Province);
            Assert.Equal(101, group.Ages.Length);
            Assert.Equal(residents[regime], group.Total);
            Assert.Equal(group.Total, PopulationVariables.ProvincePopulation.Read(state, new EntityId((uint)regime.Province)));
        }
        var totals = state.Entities.Query<CountryComponent>()
            .ToDictionary(c => c.Component.Tag, c => PopulationVariables.TotalPopulation.Read(state, c.Id));
        Assert.Equal(5_380_985, totals["NOR"]);
        Assert.Equal(10_439_811, totals["SWE"]);
        Assert.Equal(5_464_801, totals["FIN"]);
        var finnmark = Assert.Single(ledger.Groups, g => g.Key.Province == 1062).Value;
        Assert.Equal(74_395, finnmark.Total);
        Assert.InRange(finnmark.Ages[0], 733, 734);
        Assert.InRange(finnmark.Ages[100], 17, 18);

        var engine = new SimulationEngine(new()
        {
            InitialState = state,
            Seed = 42,
            StartDate = new DateTimeOffset(2000, 1, 31, 23, 0, 0, TimeSpan.Zero),
            DefaultTickDelta = GameDefinition.DefaultTickDelta,
            ComponentCodecs = definition.ComponentCodecs,
            StateSectionCodecs = definition.StateSectionCodecs,
            SaveMetadata = definition.SaveMetadata,
        }, definition.Systems);
        var events = new List<VitalStatisticsEvent>();
        using var subscription = engine.Events.Subscribe<VitalStatisticsEvent>(events.Add);
        engine.Step();
        Assert.Equal(65, events.Count);
        Assert.Equal(64, Assert.Single(events, e => e.Province.Value == 1062).Births);
        Assert.Equal(21_285_597 + events.Sum(e => e.Births - e.Deaths),
            state.Entities.Query<PopulationComponent>().Sum(e => e.Component.Population));
        using var stream = new MemoryStream();
        engine.Save(stream);
        stream.Position = 0;
        var restored = SimulationEngine.Load(stream, definition.Systems, definition.ComponentCodecs,
            definition.StateSectionCodecs, definition.SaveMetadata);
        var resumed = restored.State.GetOrCreateExtension<DemographicState>().Ledger;
        foreach (var (regime, group) in ledger.Groups)
        {
            Assert.Equal(group.Id, resumed.Groups[regime].Id);
            Assert.Equal(group.Ages.AsSpan(), resumed.Groups[regime].Ages.AsSpan());
            Assert.Equal(group.BirthCarry, resumed.Groups[regime].BirthCarry);
            Assert.Equal(group.MortalityCarry.AsSpan(), resumed.Groups[regime].MortalityCarry.AsSpan());
        }

        var growth = new PopulationSystem(new Modifier<int>("bonus", PopulationVariables.ProvincePopulation.Select(_ => 12_000)));
        var next = new SimulationEngine(new()
        {
            InitialState = restored.State,
            Seed = 42,
            StartDate = new DateTimeOffset(2000, 2, 29, 0, 0, 0, TimeSpan.Zero),
        }, [growth]);
        next.Step();
        Assert.Equal(events.Single(e => e.Province.Value == 1062).Population,
            PopulationVariables.ProvincePopulation.Read(next.State, new EntityId(1062)));

        var pair = ledger.Cells.Values.Where(c => c.Regime.Province == 1062 && c.Residents > 10)
            .DistinctBy(c => (c.East, c.North)).Take(2).ToArray();
        var before = PopulationVariables.ProvinceDistribution.Read(state, new EntityId(1062));
        Assert.Equal(finnmark.Total + events.Single(e => e.Province.Value == 1062).Births -
            events.Single(e => e.Province.Value == 1062).Deaths, before.Squares().Sum(c => c.Residents));
        ledger.MoveResidents(pair[0].Id, pair[1].Id, 1);
        using var changed = new MemoryStream();
        engine.Save(changed);
        changed.Position = 0;
        var loaded = SimulationEngine.Load(changed, definition.Systems, definition.ComponentCodecs,
            definition.StateSectionCodecs, definition.SaveMetadata);
        var after = PopulationVariables.ProvinceDistribution.Read(loaded.State, new EntityId(1062));
        Assert.Equal(before.ResidentsAt(pair[0].East, pair[0].North) - 1, after.ResidentsAt(pair[0].East, pair[0].North));
        Assert.Equal(before.ResidentsAt(pair[1].East, pair[1].North) + 1, after.ResidentsAt(pair[1].East, pair[1].North));
        Assert.Equal(before.Total, after.Squares().Sum(c => c.Residents));
        loaded.Step(TimeSpan.FromDays(30));
        var settled = PopulationVariables.ProvinceDistribution.Read(loaded.State, new EntityId(1062));
        Assert.Equal(PopulationVariables.ProvincePopulation.Read(loaded.State, new EntityId(1062)),
            settled.Squares().Sum(c => c.Residents));
    }

    [Fact]
    public void Occupation_and_month_59_resume_identically_for_two_years()
    {
        var asset = WorldCatalog.Find("earth-demo")!;
        var definition = GameDefinition.CreateDefault(asset.WorldId, "test", WorldCatalog.ComputeContentHash(asset));
        var world = WorldCatalog.LoadWorld(asset);
        var state = WorldLoaders.LoadIntoState(world);
        GameWorldSeeder.Seed(state, world, asset);
        var start = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        ISimulationSystem[] systems = [new PopulationSystem(demographics: true)];
        DemographicCodec[] sections = [new(asset)];
        var engine = new SimulationEngine(new()
        {
            InitialState = state, StartDate = start, Seed = 42,
            ComponentCodecs = definition.ComponentCodecs, StateSectionCodecs = sections,
            SaveMetadata = definition.SaveMetadata
        }, systems);
        var demographics = state.GetOrCreateExtension<DemographicState>();
        var ledger = demographics.Ledger;
        engine.Step(start.AddMonths(1) - start);
        var initial = DemographicSnapshot.Capture("wrong-baseline", ledger, demographics.Baseline);
        Assert.Empty(initial.Tiles);
        var incompatible = System.Text.Json.JsonSerializer.SerializeToElement(initial, DemographicJson.Default.DemographicSnapshot);
        Assert.Throws<InvalidDataException>(() => sections[0].ReadSection(state, incompatible, new()));
        var home = ledger.Groups.Keys.Single(k => k.Province == 1062);
        var destination = ledger.Groups.Keys.Where(k => k.Controller != home.Controller).MinBy(k => k.Province);
        var cells = ledger.Cells.Values.Where(c => c.Regime == home).OrderByDescending(c => c.Residents).Take(3).ToArray();
        ledger.ApplyTerritory(1, 1, [new(cells[0].Id, destination.Province, destination.Controller),
            new(cells[1].Id, home.Province, destination.Controller)]);
        ledger.MoveResidents(cells[2].Id, cells[1].Id, 5);
        engine.Step(start.AddMonths(60) - start.AddMonths(1));
        var intake = home with { Province = destination.Province, Controller = destination.Controller, IntakeMonth = 1 };
        var occupied = home with { Controller = destination.Controller };
        Assert.Equal(59, ledger.Groups[intake].IntegratedMonths);
        using var stream = new MemoryStream();
        engine.Save(stream);
        stream.Position = 0;
        var resumed = SimulationEngine.Load(stream, systems, definition.ComponentCodecs, sections, definition.SaveMetadata);
        var loaded = resumed.State.GetOrCreateExtension<DemographicState>();
        Assert.Equal(1, loaded.Ledger.Revision);
        loaded.Ledger.ApplyTerritory(1, 60, [new(cells[1].Id, home.Province, home.Controller)]);
        Assert.Equal(59, loaded.Ledger.Groups[intake].IntegratedMonths);
        Assert.Equal(ledger.Groups[occupied].Id, loaded.Ledger.Groups[occupied].Id);
        foreach (var province in new[] { home.Province, destination.Province })
        {
            var id = new EntityId((uint)province);
            var population = PopulationVariables.ProvincePopulation.Read(state, id);
            Assert.Equal(population, PopulationVariables.ProvincePopulation.Read(resumed.State, id));
            Assert.Equal(population, loaded.Ages(id.Value).Sum());
            Assert.Equal(population, loaded.Distribution(id.Value).Squares().Sum(s => s.Residents));
        }
        for (var month = 60; month < 84; month++)
        {
            var delta = start.AddMonths(month + 1) - start.AddMonths(month);
            engine.Step(delta);
            resumed.Step(delta);
            Assert.DoesNotContain(intake, loaded.Ledger.Groups.Keys);
            Assert.Equal(ledger.Groups.Count, loaded.Ledger.Groups.Count);
            foreach (var (key, group) in ledger.Groups)
            {
                var other = loaded.Ledger.Groups[key];
                Assert.Equal(group.Id, other.Id);
                Assert.Equal(group.Ages.AsSpan(), other.Ages.AsSpan());
                Assert.Equal(group.BirthCarry, other.BirthCarry);
                Assert.Equal(group.MortalityCarry.AsSpan(), other.MortalityCarry.AsSpan());
            }
        }
        Assert.Equal(ledger.Cells.OrderBy(c => c.Key), loaded.Ledger.Cells.OrderBy(c => c.Key));
    }

    [Fact]
    public void TenYearsOfMonthlySettlementMatchOneLongStepAcrossLeapYears()
    {
        var asset = WorldCatalog.Find("earth-demo")!;
        var world = WorldCatalog.LoadWorld(asset);
        var start = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        SimulationEngine Create()
        {
            var state = WorldLoaders.LoadIntoState(world);
            GameWorldSeeder.Seed(state, world, asset);
            return new SimulationEngine(new() { InitialState = state, StartDate = start, Seed = 1 },
                [new PopulationSystem(demographics: true)]);
        }

        var monthly = Create();
        var fast = Create();
        var events = new List<VitalStatisticsEvent>();
        using var subscription = monthly.Events.Subscribe<VitalStatisticsEvent>(events.Add);
        var weights = monthly.State.GetOrCreateExtension<DemographicState>().Ledger.Cells;
        for (var month = 1; month <= 120; month++)
            monthly.Step(start.AddMonths(month) - start.AddMonths(month - 1));
        fast.Step(start.AddYears(10) - start);
        Assert.Same(weights, monthly.State.GetOrCreateExtension<DemographicState>().Ledger.Cells);
        Assert.Equal(120 * 65, events.Count);
        var births = events.Sum(e => e.Births);
        var deaths = events.Sum(e => e.Deaths);
        var closing = monthly.State.Entities.Query<PopulationComponent>().Sum(e => e.Component.Population);
        Assert.Equal(21_285_597 + births - deaths, closing);
        output.WriteLine($"Ten years: {births:N0} births, {deaths:N0} deaths, {closing:N0} residents.");
        foreach (var (id, province) in monthly.State.Entities.Query<PopulationComponent>())
        {
            var ages = PopulationVariables.ProvinceAges.Read(monthly.State, id);
            Assert.Equal(province.Population, ages.Sum());
            Assert.Equal(ages.AsSpan(), PopulationVariables.ProvinceAges.Read(fast.State, id).AsSpan());
        }
    }

    [Fact]
    public void JanuaryAgesSurvivorsBeforeAddingBirthsAndKeepsTheOpenCohort()
    {
        var ages = new long[101];
        ages[0] = ages[99] = ages[100] = 12;
        var rates = new VitalRates(1000, new int[101]);
        rates.MortalityE6[99] = 1_000_000;
        var result = rates.Settle(new(1, [.. ages]), true, out var births, out var deaths);
        Assert.Equal(3, births);
        Assert.Equal(1, deaths);
        Assert.Equal(3, result.Ages[0]);
        Assert.Equal(12, result.Ages[1]);
        Assert.Equal(0, result.Ages[99]);
        Assert.Equal(23, result.Ages[100]);
    }

    [Fact]
    public void SingleResidentAccumulatesFractionalBirthsAndDeathsOverTenYears()
    {
        var ages = new long[101];
        ages[100] = 1;
        var group = new DemographicGroup(1, [.. ages]);
        var rates = new VitalRates(100, new int[101]);
        rates.MortalityE6[100] = 100_000;
        for (var month = 1; month <= 120; month++)
        {
            group = rates.Settle(group, month % 12 == 0, out var births, out var deaths);
            Assert.Equal(month == 120 ? 1 : 0, births);
            Assert.Equal(births, deaths);
        }
        Assert.Equal(1, group.Ages[0]);
        Assert.Equal(0, group.Ages[100]);
    }

    [Fact]
    public void RegionalWeightsOverrideNationalSharesAndRejectMissingOrInvalidProfiles()
    {
        var national = new long[101];
        national[0] = national[100] = 1;
        var regional = new long[101];
        regional[70] = 1;
        var profiles = new AgeProfiles(2021, new(2021, 1, 1), "fixture",
            new() { ["NOR"] = national }, new() { [1062] = regional });
        Assert.Equal(3, profiles.Allocate(1062, "NOR", 3)[70]);
        Assert.Equal(2, profiles.Allocate(921, "NOR", 3)[0]);
        Assert.Throws<InvalidDataException>(() => profiles.Allocate(194, "SWE", 3));
        regional[70] = -1;
        Assert.Throws<InvalidDataException>(() => profiles.Allocate(1062, "NOR", 3));
    }
}
