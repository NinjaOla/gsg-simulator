using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SimEngine.Game;
using SimEngine.Game.Seeding;
using SimEngine.Game.Ui.Console;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.Ids;
using SimEngine.Systems;
using SimEngine.Time;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class EnvironmentTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset EndJanuary = new(2024, 1, 31, 22, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Start = new(2023, 12, 31);

    private sealed class ProbeLog : ILogger
    {
        internal List<(string? Name, Dictionary<string, object?> Fields)> Rows { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> format)
        {
            var fields = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(state);
            Rows.Add((id.Name, fields.ToDictionary()));
        }
    }

    [Theory]
    [InlineData("true")]
    [InlineData("partial")]
    public void IceProbeReportsMarineStateAndBothPolarHeatImports(string mode)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Worlds", "mods", "divide", "bodies", "globe", "climate", "cells.json");
        var config = new ConfigurationManager
        {
            ["Profile"] = path, ["SeaIce"] = mode, ["Cells"] = "1,85", ["GlobalHeat"] = "true",
            ["DailyFrom"] = "2024-01-31", ["DailyThrough"] = "2024-01-31",
        };
        var log = new ProbeLog();
        WeatherProbe.Run(log, config, false);
        var ice = Assert.Single(log.Rows, r => r.Name == "DailyIce").Fields;
        Assert.Equal(1u, ice["CellId"]);
        Assert.Equal(-1.8, ice["WaterC"]);
        Assert.True(Assert.IsType<double>(ice["ThicknessM"]) > 0);
        var globe = Assert.Single(log.Rows, r => r.Name == "DailyGlobe").Fields;
        var map = EnvironmentMap.ForSeaIceExperiment(EnvironmentProfile.Read(path), mode == "partial");
        var model = new EnvironmentModel(map, Start, 42, detailedHeat: true);
        model.AdvanceTo(new(2024, 1, 31));
        var reference = model.Heat(1)!.Value.Ice!.Value;
        Assert.Equal(reference.Coverage * 100, ice["CoverPercent"]);
        Assert.Equal(reference.FloeThicknessM, ice["FloeThicknessM"]);
        double Import(int sign) => map.WeatherCells.Where(id => sign * map.Cell(id).LatitudeE6 >= 60_000_000)
            .Sum(id => model.Heat(id)!.Value.Budget!.Value.TransportJm2 * map.Cell(id).AreaM2) / 86400;
        Assert.Equal(Import(1), globe["NorthImportW"]);
        Assert.Equal(Import(-1), globe["SouthImportW"]);
        var caps = log.Rows.Where(r => r.Name == "DailyPolarHeat").Select(r => r.Fields).ToArray();
        Assert.Equal(2, caps.Length);
        foreach (var (name, sign) in new[] { ("north", 1), ("south", -1) })
        {
            var cap = Assert.Single(caps, c => Equals(name, c["Cap"]));
            double Read(string field) => Assert.IsType<double>(cap[field]);
            var area = map.WeatherCells.Where(id => sign * map.Cell(id).LatitudeE6 >= 60_000_000)
                .Sum(id => (double)map.Cell(id).AreaM2);
            Assert.Equal(area, Read("AreaM2"));
            Assert.Equal(Import(sign) / area, Read("SensibleImport"), 9);
            Assert.Equal(Read("Absorbed") - Read("Outgoing") + Read("SensibleImport") + Read("External") + Read("Latent"),
                Read("Storage"), 7);
            Assert.InRange(Read("SurfaceReflected"), 0, Read("Sun") - Read("Absorbed"));
        }
    }

    [Fact]
    public void DailyProbeReplaysThroughLeapDayAndReportsOnlyTheSelectedWindow()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Worlds", "mods", "divide", "bodies", "globe", "climate", "cells.json");
        var config = new ConfigurationManager
        {
            ["Profile"] = path, ["Seed"] = "43", ["Cells"] = "82,82", ["Start"] = "2023-12-01",
            ["DailyFrom"] = "2024-02-29", ["DailyThrough"] = "2024-03-01",
        };
        var log = new ProbeLog();
        WeatherProbe.Run(log, config, false);
        var reference = new EnvironmentModel(new(EnvironmentProfile.Read(path)), new(2023, 12, 1), 43, detailedHeat: true);
        reference.EnableMoistureTracking();
        Assert.Equal(9, log.Rows.Count);
        foreach (var date in new[] { new DateOnly(2024, 2, 29), new DateOnly(2024, 3, 1) })
        {
            reference.AdvanceTo(date);
            var iso = date.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
            var rows = log.Rows.Where(row => Equals(row.Fields.GetValueOrDefault("Date"), iso))
                .ToDictionary(row => row.Name!, row => row.Fields);
            Assert.All(rows.Values, fields =>
            {
                Assert.Equal(82u, fields["CellId"]);
                Assert.Equal(43UL, fields["Seed"]);
            });
            Assert.Equal(reference.Weather(82).TemperatureC10 / 10d, rows["DailyWeather"]["AirC"]);
            Assert.Equal(reference.PhysicsBudget(82).ClosingMm10 / 10d, rows["DailyMoisture"]["ClosingMm"]);
            Assert.Equal(reference.Heat(82)!.Value.Budget!.Value.ClosingJm2, rows["DailyHeat"]["ClosingJm2"]);
            Assert.Equal(0d, rows["DailyWater"]["LandResidual"]);
        }
    }

    [Theory]
    [InlineData("2024-03-21", 0)]
    [InlineData("2024-06-21", 1)]
    [InlineData("2024-09-20", 0)]
    [InlineData("2024-12-21", -1)]
    public void DailyGlobeRedistributesSunlightWithoutChangingTheTotal(string date, int season)
    {
        var config = new ConfigurationManager
        {
            ["Profile"] = Path.Combine(AppContext.BaseDirectory, "Worlds", "mods", "divide", "bodies", "globe", "climate", "cells.json"),
            ["DailyFrom"] = date, ["DailyThrough"] = date, ["GlobalHeat"] = "true", ["Cells"] = "82",
        };
        var log = new ProbeLog();
        WeatherProbe.Run(log, config, false);
        var globe = Assert.Single(log.Rows, r => r.Name == "DailyGlobe").Fields;
        double Read(string field) => Assert.IsType<double>(globe[field]);
        // Divide has only 12 latitude bands, sampled at their centres.
        Assert.InRange(Math.Abs(Read("Sun") / Read("Expected") - 1), 0, 0.01);
        double contrast = Read("North") - Read("South");
        if (season == 0) Assert.InRange(Math.Abs(contrast), 0, 1e-6);
        else Assert.True(season * contrast > 200);
        Assert.InRange(Math.Abs(Read("TransportJm2")), 0, 1e-7);
        Assert.Equal(Read("Absorbed") - Read("Outgoing") + Read("External") + Read("Latent"), Read("Storage"), 7);
        Assert.InRange(Read("MaxResidual"), 0, 1e-4);
    }

    [Theory]
    [InlineData("2024-02-29", null)]
    [InlineData("2023-12-31", "2024-01-01")]
    [InlineData("2024-03-01", "2024-02-29")]
    [InlineData("2025-02-29", "2025-03-01")]
    public void DailyProbeRejectsInvalidWindows(string first, string? last)
    {
        var config = new ConfigurationManager { ["DailyFrom"] = first, ["DailyThrough"] = last };
        Assert.Throws<InvalidDataException>(() => WeatherProbe.Run(new ProbeLog(), config, false));
    }

    [Fact]
    public void ClimateSkillSeparatesSignedBiasFromAreaWeightedAbsoluteAndSquaredErrors()
    {
        var errors = new WeatherProbe.ClimateErrors();
        errors.Add(3, -2, 30, 10);
        errors.Add(1, 6, 10, 20);
        var log = new ProbeLog();
        errors.Report(log, "test");
        var mae = Assert.Single(log.Rows, r => r.Name == "Error").Fields;
        Assert.Equal(3d, mae["Heat"]);
        Assert.Equal(17.5, mae["Water"]);
        var skill = Assert.Single(log.Rows, r => r.Name == "Skill").Fields;
        Assert.Equal(0d, skill["Bias"]);
        Assert.Equal(Math.Sqrt(12), skill["Heat"]);
        Assert.Equal(Math.Sqrt(325), skill["Water"]);
        Assert.Equal(-1d, skill["Correlation"]);
    }

    [Fact]
    public void CellTelemetryCountsSnowAsWetAndReportsClosingSoilNotCumulativeSoil()
    {
        var month = new SimEngine.Game.Ui.Console.WeatherProbe.Month();
        month.Observe(new WeatherDay { RainMm10 = 35, EvaporationMm10 = 8, SoilMm10 = 420 });
        month.Observe(new WeatherDay { SnowfallMm10 = 14, SoilMm10 = 420 });
        month.Observe(new WeatherDay { EvaporationMm10 = 10, SoilMm10 = 410 });
        Assert.Equal((35, 14, 2, 18, 410), (month.Rain, month.Snow, month.WetDays, month.Evaporation, month.Soil));
    }

    [Fact]
    public void TrackingClosesDailyMoistureWithoutChangingEitherModel()
    {
        var source = WorldCatalog.Find("climate")!.LoadEnvironment()!;
        var profile = new EnvironmentProfile(1, "test", [new("valley", source.Region(10).Months)],
            [.. source.Cells.Values], [], []) { Simulation = new() { PhysicsFirst = true } };
        var map = new EnvironmentMap(profile);
        var tracked = new EnvironmentModel(map, Start, 42);
        var control = new EnvironmentModel(map, Start, 42);
        tracked.EnableMoistureTracking();
        Assert.Throws<InvalidOperationException>(() => tracked.PhysicsBudget(10));
        var previous = new Dictionary<uint, int>();
        tracked.AdvanceTo(Start.AddDays(70), onDay: current =>
        {
            control.AdvanceTo(current.LastSettledDate);
            foreach (var id in map.Cells.Keys)
            {
                var day = current.ComparisonWeather(id);
                var b = current.PhysicsBudget(id);
                if (previous.TryGetValue(id, out var closing)) Assert.Equal(closing, b.OpeningMm10);
                Assert.Equal(b.OpeningMm10 + b.PrevailingMm10 + b.OnshoreMm10 + b.PressureMixMm10 + day.EvaporationMm10,
                    day.RainMm10 + day.SnowfallMm10 + b.VentilationMm10 + b.OverflowMm10 + b.ClosingMm10);
                previous[id] = b.ClosingMm10;
                Assert.Equal(control.ComparisonWeather(id), day);
                Assert.Equal(control.Weather(id), current.Weather(id));
            }
        });
    }

    [Fact]
    public void ThermalPressureReversesWithTheSeasonAndTurnsInOppositeHemispheres()
    {
        static (MoistureBudget Sea, MoistureBudget Land) Sample(int latitude, int month)
        {
            var normal = new NormalSeries("flat", [.. Enumerable.Repeat(new MonthlyNormal(200, 0), 12)]);
            var profile = new EnvironmentProfile(1, "breeze", [normal],
                [new(1, 0, "sea", 100, normal.Id, latitude, 179000000, ThermalSurface.Ocean, [], [new(2, 1)]),
                 new(2, 0, "land", 100, normal.Id, latitude, -179000000, ThermalSurface.Grassland,
                     [new(1, 100)], [new(1, 1)])], [], [])
            {
                Simulation = new() { ClimateBaseline = false, PhysicsFirst = true },
            };
            var start = new DateOnly(2024, month, 20);
            var model = new EnvironmentModel(new(profile), start, 42);
            model.EnableMoistureTracking();
            model.AdvanceTo(start.AddDays(1));
            return (model.PhysicsBudget(1), model.PhysicsBudget(2));
        }
        var summer = Sample(30000000, 6);
        var winter = Sample(30000000, 12);
        var south = Sample(-30000000, 12);
        Assert.True(summer.Sea.PressureHpa10 > summer.Land.PressureHpa10);
        Assert.True(summer.Land.EastMs10 > 0 && summer.Land.NorthMs10 < 0);
        Assert.True(winter.Sea.PressureHpa10 < winter.Land.PressureHpa10);
        Assert.True(winter.Land.EastMs10 < 0 && winter.Land.NorthMs10 > 0);
        Assert.True(south.Land.EastMs10 > 0 && south.Land.NorthMs10 > 0);
    }

    [Fact]
    public void ForcedAscentFollowsFlowAndRequiresMoistureAndTransmission()
    {
        var normal = new NormalSeries("flat", [.. Enumerable.Repeat(new MonthlyNormal(200, 0), 12)]);
        EnvironmentModel Run(bool reverse, int block, ThermalSurface surface)
        {
            ClimateCell Cell(uint id, uint other) => new(id, 0, "test", 100, normal.Id, 0, (int)id * 1000000,
                surface, [new(id, 100)], [new(other, 1)], (id == 1) == reverse ? other : null);
            var profile = new EnvironmentProfile(1, "test", [normal], [Cell(1, 2), Cell(2, 1)], [], [])
            {
                Simulation = new() { ClimateBaseline = false, PhysicsFirst = true },
                Crossings = [new(1, 2, block, 1500)],
            };
            var model = new EnvironmentModel(new(profile), Start, 42);
            model.EnableMoistureTracking();
            model.AdvanceTo(Start.AddDays(1));
            return model;
        }
        var eastward = Run(false, 0, ThermalSurface.Grassland);
        var westward = Run(true, 0, ThermalSurface.Grassland);
        Assert.True(eastward.PhysicsBudget(1).UpliftMm10 > 0);
        Assert.Equal(0, eastward.PhysicsBudget(2).UpliftMm10);
        Assert.True(westward.PhysicsBudget(2).UpliftMm10 > 0);
        Assert.Equal(0, westward.PhysicsBudget(1).UpliftMm10);
        Assert.Equal(0, Run(false, 100, ThermalSurface.Grassland).PhysicsBudget(1).UpliftMm10);
        Assert.Equal(0, Run(false, 0, ThermalSurface.Desert).PhysicsBudget(1).UpliftMm10);
    }

    [Fact]
    public void TransportConservesVolumeAcrossUnequalAreasAndRestoresFractionalDepths()
    {
        var normal = new NormalSeries("flat", [.. Enumerable.Repeat(new MonthlyNormal(200, 0), 12)]);
        var profile = new EnvironmentProfile(1, "transport", [normal],
            [new(1, 0, "sea", 101, normal.Id, 15000000, 0, ThermalSurface.Ocean, [], [new(2, 1)]),
             new(2, 0, "coast", 307, normal.Id, 15000000, 1000000, ThermalSurface.Coast,
                 [new(1, 100)], [new(1, 1), new(3, 1)], 1),
             new(3, 0, "forest", 211, normal.Id, 15000000, 2000000, ThermalSurface.Forest,
                 [new(2, 211)], [new(2, 1)], 2)], [], [])
        {
            Crossings = [new(2, 3, 20, 1000)],
        };
        var body = Assert.Single(new EnvironmentMap(profile).Bodies);
        var weather = PhysicsWeatherEngine.Create(body, Start, 42);
        long Volume(WeatherSnapshot state) => body.Cells.Select((cell, i) =>
            cell.AreaM2 * state.VapourMm10![i] + state.VapourRemainder![i]).Sum();
        var expected = Volume(weather.Capture(body));
        for (var day = 0; day < 90; day++)
        {
            var today = weather.Step();
            for (var i = 0; i < today.Length; i++)
            {
                var net = today[i].EvaporationMm10 - today[i].RainMm10 - today[i].SnowfallMm10;
                expected += net * body.Cells[i].AreaM2;
            }
            Assert.Equal(expected, Volume(weather.Capture(body)));
        }
        var snapshot = weather.Capture(body);
        Assert.Contains(snapshot.VapourRemainder!, r => r > 0);
        var restored = PhysicsWeatherEngine.Create(body, Start, 42);
        restored.Restore(body, snapshot, weather.NextDate.AddDays(-1));
        for (var day = 0; day < 30; day++)
            Assert.Equal(weather.Step().ToArray(), restored.Step().ToArray());
        Assert.Equal(Volume(weather.Capture(body)), Volume(restored.Capture(body)));
    }

    [Fact]
    public void ShippedEarthUsesOnlySeededMonthlyNormals()
    {
        // Without its layers, which have tests of their own.
        var map = new EnvironmentMap(WorldCatalog.Find("earth")!.ReadEnvironment()! with { Layers = [], Bindings = [] });
        var model = new EnvironmentModel(map, Start, 42);
        var body = Assert.Single(map.Bodies);
        var reference = new EarthWeather(body.Regions, Start, 42);
        var through = new DateOnly(2024, 2, 29);
        while (reference.NextDate <= through) reference.Step();
        model.AdvanceTo(through);
        Assert.Equal(reference.Today.ToArray(), body.Cells.Select(c => model.Weather(c.CellId)));
        Assert.False(model.HasComparison);
        Assert.Throws<InvalidOperationException>(model.EnableMoistureTracking);
        var saved = EnvironmentSnapshot.Capture(model);
        Assert.Null(saved.Comparison);
        Assert.Null(Assert.Single(saved.Bodies).VapourMm10);
        var resumed = new EnvironmentModel(map, Start, 42, saved);
        resumed.AdvanceTo(through.AddDays(1));
        Assert.Equal(reference.Step().ToArray(), body.Cells.Select(c => resumed.Weather(c.CellId)));
    }

    [Fact]
    public void PhysicsSeparatesSummerCoastalRainFromDryInteriors()
    {
        var map = WorldCatalog.Find("earth")!.LoadEnvironment()!;
        var earth = Assert.Single(map.Bodies);
        var run = new BodyState(earth, Start, 42, new() { ClimateBaseline = false, PhysicsFirst = true });
        var coast = map.WeatherCellIndex(73.125, 18.095);
        var desert = map.WeatherCellIndex(9.375, 23.809);
        var inland = map.WeatherCells.IndexOf(136041u);
        uint[] controls = [136041, 137040, 131041, 148160, 147013, 126141, 120010, 134005];
        var indices = controls.Select(id => map.WeatherCells.IndexOf(id)).ToArray();
        var precipitation = new int[controls.Length];
        var inlandJuly = 0;
        int january = 0, july = 0, sahara = 0, wetDays = 0;
        while (run.Weather.NextDate.Year <= 2026)
        {
            var date = run.Weather.NextDate;
            var today = run.Weather.Step();
            if (date.Year > 2024)
            {
                for (var i = 0; i < indices.Length; i++)
                {
                    var sample = today[indices[i]];
                    precipitation[i] += sample.RainMm10 + sample.SnowfallMm10;
                }
                continue;
            }
            if (date.Year != 2024) continue;
            if (date.Month == 1) january += today[coast].RainMm10;
            if (date.Month == 7)
            {
                july += today[coast].RainMm10;
                inlandJuly += today[inland].RainMm10;
                if (today[coast].Wet) wetDays++;
            }
            sahara += today[desert].RainMm10;
        }
        var totals = $"Mumbai Jan {january / 10m} mm, Jul {july / 10m} mm ({wetDays} wet days); Sahara {sahara / 10m} mm/year";
        output.WriteLine($"{totals}; inland July {inlandJuly / 10m} mm");
        Assert.True(inlandJuly >= 750, "Onshore moisture should reach inland Maharashtra.");
        Assert.True(july > 2 * january && wetDays >= 10, totals);
        Assert.True(sahara < 1000, totals);
        for (var i = 0; i < controls.Length; i++)
        {
            var yearly = precipitation[i] / 20d;
            var normal = map.Region(controls[i]).Months.Sum(m => m.PrecipitationMm10) / 10d;
            output.WriteLine($"{controls[i]}: 2025-26 mean {yearly} mm/year; normal {normal}");
            if (indices[i] == desert) Assert.InRange(yearly, 0, 100);
            else Assert.InRange(yearly, normal * 0.4, normal * 2.5);
        }
    }

    [Fact]
    public void ComparingClimateModelsPreservesBothSequencesAndGameplayAcrossSave()
    {
        var source = WorldCatalog.Find("climate")!.LoadEnvironment()!;
        var profile = new EnvironmentProfile(1, "test", [new("valley", source.Region(10).Months)],
            [.. source.Cells.Values], [], []);
        var dual = new EnvironmentMap(profile with { Simulation = new() { PhysicsFirst = true } });
        var baseline = new EnvironmentModel(new(profile), Start, 42);
        var physics = new EnvironmentModel(new(profile with
        {
            Simulation = new() { ClimateBaseline = false, PhysicsFirst = true },
            Normals = [new("valley", [.. Enumerable.Repeat(new MonthlyNormal(-600, 0), 12)])],
        }), Start, 42);
        var options = new SimulationEngineOptions
        {
            StartDate = new DateTimeOffset(Start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            Seed = 42, StateSectionCodecs = [new EnvironmentCodec(dual)],
        };
        var engine = new SimulationEngine(options, [new EnvironmentSystem(dual)]);
        engine.Step(TimeSpan.FromDays(30));
        using var stream = new MemoryStream();
        engine.Save(stream);
        stream.Position = 0;
        var loaded = SimulationEngine.Load(stream, [new EnvironmentSystem(dual)], options.ComponentCodecs,
            options.StateSectionCodecs, options.SaveMetadata);
        loaded.Step(TimeSpan.FromDays(40));
        var both = EnvironmentState.For(loaded.State);
        Assert.Equal(Start.AddDays(70), both.LastSettledDate);
        baseline.AdvanceTo(both.LastSettledDate);
        physics.AdvanceTo(both.LastSettledDate);
        Assert.NotEqual(baseline.Weather(10), physics.Weather(10));
        foreach (var id in dual.Cells.Keys)
        {
            Assert.Equal(baseline.Weather(id), both.Weather(id));
            Assert.Equal(physics.Weather(id), both.ComparisonWeather(id));
        }
        foreach (var id in dual.Provinces.Keys) Assert.Equal(baseline.Exposure(id), both.Exposure(id));
        Assert.Throws<InvalidDataException>(() => new EnvironmentMap(profile with
        {
            Simulation = new() { ClimateBaseline = false },
        }));
    }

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
    public void IcelandCoastShowsSeparateLandAndWaterWithoutReplacingItsNormals()
    {
        var map = WorldCatalog.Find("earth")!.LoadEnvironment()!;
        var id = map.WeatherCells[map.WeatherCellIndex(-21.94, 64.15)];
        var cell = map.Cell(id);
        var months = map.Region(id).Months;
        Assert.Equal(ThermalSurface.Coast, cell.Surface);
        Assert.Equal("Oceanic", cell.ClimateAt(true, months.AsSpan()));
        Assert.Equal("Temperate ocean", cell.ClimateAt(false, months.AsSpan()));
        Assert.Equal(10444, months.Sum(m => m.PrecipitationMm10));
    }

    [Theory]
    [InlineData(99, false, "Polar ocean")]
    [InlineData(100, false, "Temperate ocean")]
    [InlineData(180, false, "Tropical ocean")]
    [InlineData(180, true, "Monsoon ocean")]
    public void WaterTintDoesNotUseThePaintedLandPreset(int temperature, bool monsoon, string expected)
    {
        var cell = new ClimateCell(1, 0, "Dry coast", 100, "dry", 0, 0, ThermalSurface.Coast, [new(1, 1)], [], Monsoon: monsoon);
        var months = Enumerable.Repeat(new MonthlyNormal(temperature, 0), 12).ToArray();
        Assert.Equal("Dry coast", cell.ClimateAt(true, months));
        Assert.Equal(expected, cell.ClimateAt(false, months));
    }

    [Fact]
    public void WorldRegionsCoverLandButNotSpaceAndFollowLocalSeasons()
    {
        var world = StaticWorld.Load("earth");
        var map = Assert.IsType<EnvironmentMap>(world.Environment);
        var universe = Assert.IsType<Universe>(world.Universe);
        foreach (var province in world.Provinces)
        {
            var id = province.ProvinceId;
            Assert.Equal(universe.BodyOf(id) == "earth", map.ProvinceRegions.ContainsKey(id.Value));
        }
        Assert.Equal("Tropical rainforest", map.ProvinceRegions[592]); // Amazonas
        Assert.Equal("Ice cap", map.ProvinceRegions[90002]); // Antarctica
        Assert.True(map.ProvinceNormal(921, 1).TemperatureC10 < 0); // Oslo
        Assert.True(map.ProvinceNormal(921, 7).TemperatureC10 > 100);
        Assert.True(map.ProvinceNormal(2654, 1).TemperatureC10 > map.ProvinceNormal(2654, 7).TemperatureC10); // NSW
        Assert.True(map.ProvinceNormal(592, 1).PrecipitationMm10 > 1_000);

        var definition = GameDefinition.CreateDefault(world.WorldId, GameContentDefaults.ContentVersion, world.ContentHash);
        var start = WorldCatalog.Find("earth")!.StartDate;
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
        Assert.Equal(view.Exposure(2654), EnvironmentState.For(resumed.State).Exposure(2654));
        Assert.Equal(start.AddDays(1), view.Exposure(2654).Date);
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
        Assert.Contains(path, error.Message, StringComparison.Ordinal);
        Assert.Contains("magic.dark_corruption", error.Message, StringComparison.Ordinal);
        Assert.Contains("wetPercent", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AStormInProgressResumesWithoutNewDrawsAndCorruptStreamsFail()
    {
        var profile = WorldCatalog.Find("climate")!.LoadEnvironment()!;
        var field = new DecayingField
        {
            Id = "risk", LabelKey = "risk", BodyId = 0, Version = 1, Cadence = "daily", CapacityUnitsPerCell = 1,
            Initial = [new(10, 1)], DecayE6 = 10000, AtCapacity = new(StormRiskE6: 1_000_000_000),
        };
        var storm = new TimedForce
        {
            Id = "storm", LabelKey = "storm", BodyId = 0, Version = 1, Cadence = "daily", CellIds = [10], Force = new(StormRainMm10: 300),
            ChancePerMonthE6 = [.. Enumerable.Repeat(33_000, 12)], ShortestStorm = 1, LongestStorm = 3, StormRadius = 0.001,
        };
        var map = new EnvironmentMap(new EnvironmentProfile(1, "test", [new("valley", profile.Region(10).Months)],
            [.. profile.Cells.Values], [field, storm], []));
        var start = new DateOnly(2024, 6, 1);
        var model = new EnvironmentModel(map, start, 7);
        var saved = EnvironmentSnapshot.Capture(model);
        Assert.Equal(1, saved.Layers.Single(l => l.Id == "storm").Timing!.StormDay);
        Assert.True(model.Weather(10).HurricaneExposure);
        Assert.False(model.Weather(20).HurricaneExposure);
        var restored = new EnvironmentModel(map, start, 0, saved);
        for (var i = 1; i <= 100; i++)
        {
            model.AdvanceTo(start.AddDays(i));
            restored.AdvanceTo(start.AddDays(i));
            Assert.Equal(model.Weather(10), restored.Weather(10));
        }
        Assert.Equal(0, restored.Inspect(10).Sources.Single(s => s.Id == "risk").Input);
        saved.Bodies[0] = saved.Bodies[0] with { Local = default };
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
