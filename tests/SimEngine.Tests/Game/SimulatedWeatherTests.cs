using System.Reflection;
using SimEngine.Game;
using SimEngine.Game.Seeding;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.State;
using SimEngine.State.Loading;
using WeatherSim;
using WeatherSim.Compute;
using WeatherSim.Geography;
using WeatherSim.Grid;
using WeatherSim.Layers;
using WeatherSim.Maps;
using Xunit;

namespace SimEngine.Tests.Game;

/// <summary>The optional WeatherSim weather, as a system of the engine.</summary>
public sealed class SimulatedWeatherTests
{
    private static readonly DateTimeOffset Start = new(2024, 7, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly WorldAssetInfo Earth = WorldCatalog.Find("earth-old")!;

    private static GameDefinition Define(bool physical) => GameDefinition.CreateDefault(Earth.WorldId, "test",
        WorldCatalog.ComputeContentHash(Earth), Earth.FeaturesFor(physical));

    private static SimulationEngine Create(ulong seed = 42, bool physical = true, DateTimeOffset? start = null)
    {
        var world = WorldCatalog.LoadWorld(Earth);
        var state = WorldLoaders.LoadIntoState(world);
        GameWorldSeeder.Seed(state, world, Earth);
        var definition = Define(physical);
        return new(new()
        {
            StartDate = start ?? Start, DefaultTickDelta = GameDefinition.DefaultTickDelta, Seed = seed, InitialState = state,
            ComponentCodecs = definition.ComponentCodecs, StateSectionCodecs = definition.StateSectionCodecs,
            SaveMetadata = definition.SaveMetadata,
        }, definition.Systems);
    }

    private static int[] Readings(SimulationState state)
    {
        var view = EnvironmentState.For(state);
        return [.. view.WeatherCells.SelectMany(id =>
        {
            var day = view.Weather(id);
            return new[] { day.TemperatureC10, day.RainMm10, day.SnowfallMm10, day.SnowpackMm10, day.SoilMm10, day.RunoffMm10, day.DrySoilDays, day.ExtremeDays };
        })];
    }

    [Fact]
    public void RegionalModelStaysTheDefault()
    {
        Assert.DoesNotContain(GameFeatures.SimulatedWeather, Define(false).Manifest.EnabledFeatures);
        var engine = Create(physical: false);
        Assert.Null(LiveWeather.For(engine.State));
        Assert.Throws<ArgumentException>(() => WorldCatalog.Find("test-square")!.FeaturesFor(simulatedWeather: true));
    }

    [Fact]
    public void ThePackSetsThePlanetsValues()
    {
        var files = Earth.SimulatedWeather!;
        var settings = files.Settings;
        var options = settings.Options(PlanetData.Earth, 5, Start.UtcDateTime);
        // Earth's pack and the values the shipped worlds were made with must agree.
        var made = new SimOptions { Hurricanes = true, Quakes = true, Seed = 5, Start = Start.UtcDateTime, RemovedRanges = options.RemovedRanges };
        Assert.Equal(made, options);

        var (sun, sky) = Noon(settings);
        Assert.Equal(sun * 0.95, Noon(settings with { SunlightWm2 = 1361 * 0.95 }).Sun, sun * 1e-4);
        // Double CO2 traps 3.7 W/m2 before the air has warmed.
        Assert.InRange(sky - Noon(settings with { Co2Ppm = 840 }).ToSpace, 3.2, 4.2);

        (double Sun, double ToSpace) Noon(SimulatedWeatherSettings settings)
        {
            var world = new World(settings.Options(files.Planet, 1, Start.UtcDateTime));
            world.Load(files.Start!);
            world.SetDate(Start.UtcDateTime);
            new SunLayer().Update(world);
            new RadiationLayer().Update(world);
            return (Mean(world.SunTop), Mean(world.HeatOut));
        }

        static double Mean(float[] cells)
        {
            double sum = 0, area = 0;
            for (var c = 0; c < SphereGrid.Cells; c++)
            {
                sum += cells[c] * (double)SphereGrid.Area[c / SphereGrid.NX];
                area += SphereGrid.Area[c / SphereGrid.NX];
            }
            return sum / area;
        }
    }

    [Fact]
    public void APackCanDescribeAnotherPlanet()
    {
        const string geography = """
            {
              "lakes": { "Round Sea": { "surface": 100, "depth": 50, "shore": [[5, -5], [5, 5], [-5, 5], [-5, -5]] } },
              "mountainRanges": { "The Wall": { "halfWidthKm": 200, "minElevation": 100, "spine": [[-15, -15], [15, -15]] } },
              "iceSheets": { "North Ice": { "minElevation": 0, "shore": [[60, -30], [60, 30], [75, 30], [75, -30]] } }
            }
            """;
        var planet = new PlanetData(Continent(), geography,
            new StringReader("Name,RingOfFire,QuakePercent,LargestQuake,EruptionPercent,LargestEruption,South,North,West,East\nWest,yes,1,8,1,6,-30,30,-60,0"),
            null, new StringReader("Zone,Name,Lat,Lon,Weight\nWest,Smoky,10,-20,1"));
        Assert.Equal("Smoky", Assert.Single(planet.ZoneAt(0, -20)!.Volcanoes).Name);
        Assert.Null(planet.ZoneAt(0, 100));

        var simulation = new Simulation(Earth.SimulatedWeather!.Settings.Options(planet, 1, Start.UtcDateTime));
        var ground = simulation.World.Terrain;
        Assert.True(ground.IsLake[SphereGrid.CellAt(0, 0)]);
        Assert.True(ground.IsLand[SphereGrid.CellAt(20, 0)]);
        Assert.False(ground.IsLand[SphereGrid.CellAt(20, 100)]);
        Assert.True(ground.TileIsIceSheet[ground.TileStart[SphereGrid.CellAt(65, 0)]]);
        Assert.True(ground.TileRange[ground.TileStart[SphereGrid.CellAt(0, -15)]] >= 0);

        // From still air. Weather of its own, and not Earth's starting weather.
        simulation.RunDays(3);
        Assert.InRange(SphereGrid.GlobalMean(c => simulation.World.AirT[c]) - 273.15f, 0, 30);
        Assert.True(simulation.World.Rain.Sum() + simulation.World.Snow.Sum() > 0);
        Assert.Throws<InvalidDataException>(() => simulation.World.Load(Earth.SimulatedWeather!.Start!));

        Assert.Contains("fewer than 768 x 376", Assert.Throws<InvalidDataException>(() => new PlanetData(Zip(new byte[10]), "{}")).Message);
        Assert.Contains("Pond", Assert.Throws<InvalidDataException>(() =>
            new PlanetData(Continent(), """{"lakes":{"Pond":{"surface":1,"depth":5,"shore":[[95,0],[0,0],[0,5]]}}}""")).Message);
        Assert.Contains("line 2", Assert.Throws<InvalidDataException>(() => new PlanetData(Continent(), "{}", plates: new StringReader("head\n1,2"))).Message);

        // Land 500 m high from 30 W to 30 E, sea 4 km deep elsewhere.
        static Stream Continent()
        {
            const int n = PlanetData.Width * PlanetData.Height;
            var bytes = new byte[n * 5];
            for (var i = 0; i < n; i++)
            {
                var land = Math.Abs((i % PlanetData.Width + 0.5) * 360 / PlanetData.Width - 180) < 30;
                BitConverter.TryWriteBytes(bytes.AsSpan(i * 2), (short)(land ? 500 : -4000));
                bytes[n * 2 + i] = land ? (byte)255 : (byte)0;
                BitConverter.TryWriteBytes(bytes.AsSpan(n * 3 + i * 2), (short)(land ? 600 : 0));
            }
            return Zip(bytes);
        }

        static Stream Zip(byte[] bytes)
        {
            var stream = new MemoryStream();
            using (var gz = new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true)) gz.Write(bytes);
            stream.Position = 0;
            return stream;
        }
    }

    [Fact]
    public void GroundTypesChangeTheWeatherAboveThem()
    {
        // Sahara and Congo forest. The last type wins where they overlap.
        const string box = """ "plants":false,"areas":[[[15,5],[15,25],[30,25],[30,5]]] """;
        var geographies = new[]
        {
            "{}",
            "{\"groundTypes\":{\"Lava\":{\"reflects\":0.08," + box + "}}}",
            "{\"groundTypes\":{\"Lava\":{\"reflects\":0.08," + box + "},\"Salt\":{\"reflects\":0.7," + box + "}}}",
        };
        var runs = new Simulation[3];
        Parallel.For(0, 3, i => runs[i] = Run(geographies[i], 7));
        var (normal, dark, bright) = (runs[0], runs[1], runs[2]);
        var sahara = SphereGrid.CellAt(23, 15);
        Assert.Equal(0.08f, dark.World.Albedo[sahara], 0.001f);
        Assert.Equal(0.7f, bright.World.Albedo[sahara], 0.001f);
        Assert.True(Warmth(dark) > Warmth(normal) + 0.5f && Warmth(normal) > Warmth(bright) + 0.5f);
        Assert.Contains("Salt", PlaceReport.For(bright.World, 23, 15).Subtitle());

        var rock = Run("""{"groundTypes":{"Rock":{"soilWaterMm":20,"plants":false,"heatStorage":2,"areas":[[[-8,14],[-8,28],[5,28],[5,14]]]}}}""", 1);
        var tile = rock.World.Terrain.TileStart[SphereGrid.CellAt(-1, 22)];
        Assert.True(normal.World.Greenness[tile] > 0.5f);
        Assert.Equal(0, rock.World.Greenness[tile]);
        Assert.InRange(rock.World.SoilWater[tile], 0, 20);
        // The graphics card runs the same rules.
        Assert.True(GpuCheck.Try(rock, "test", 2, out var note) is { Gap.Small: true }, note);

        Assert.Contains("Mirror needs reflects", Assert.Throws<InvalidDataException>(() => Planet("""{"groundTypes":{"Mirror":{"reflects":1}}}""")).Message);

        float Warmth(Simulation simulation)
        {
            var ground = simulation.World.Terrain;
            var cells = Enumerable.Range(0, SphereGrid.Cells).Where(c => ground.IsLand[c] &&
                SphereGrid.LatDeg(c / SphereGrid.NX) is > 17 and < 28 && SphereGrid.LonDeg(c % SphereGrid.NX) is > 7 and < 23);
            return cells.Average(c => simulation.World.AirT[c]);
        }

        static Simulation Run(string geography, int days)
        {
            var files = Earth.SimulatedWeather!;
            // The shipped starting weather still fits.
            var simulation = new Simulation(files.Settings.Options(Planet(geography), 1, Start.UtcDateTime));
            simulation.World.Load(files.Start!);
            simulation.World.SetDate(Start.UtcDateTime);
            simulation.RunDays(days);
            return simulation;
        }

        static PlanetData Planet(string ground)
        {
            var folder = Path.GetDirectoryName(Earth.SimulatedWeather!.Start)!;
            var geography = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "geography.json")))!.AsObject();
            foreach (var (name, value) in System.Text.Json.Nodes.JsonNode.Parse(ground)!.AsObject()) geography[name] = value!.DeepClone();
            using var terrain = File.OpenRead(Path.Combine(folder, "terrain.bin.gz"));
            return new PlanetData(terrain, geography.ToJsonString());
        }
    }

    [Fact]
    public void AModCanAddThinGround_WhichIsNotAlwaysInDrought()
    {
        var root = Directory.CreateTempSubdirectory("ground-").FullName;
        try
        {
            CopyPacks(Path.Combine(AppContext.BaseDirectory, "Worlds", "packs"), Path.Combine(root, "packs"));
            var climate = Directory.CreateDirectory(Path.Combine(root, "mods", "rock", "bodies", "earth", "climate", "simulated")).FullName;
            File.WriteAllText(Path.Combine(root, "mods", "rock", "pack.json"), """{"id":"rock","version":"1.0","targets":["earth-old"]}""");
            File.WriteAllText(Path.Combine(climate, "geography.json"),
                """{"groundTypes":{"Rock":{"soilWaterMm":20,"areas":[[[-8,14],[-8,28],[5,28],[5,14]]]}}}""");
            var small = Directory.CreateDirectory(Path.Combine(root, "mods", "small", "bodies", "earth", "climate", "simulated")).FullName;
            File.WriteAllText(Path.Combine(root, "mods", "small", "pack.json"), """{"id":"small","version":"1.0","targets":["earth-old"]}""");
            File.WriteAllText(Path.Combine(root, "mods", "small", "bodies", "earth", "body.json"), """{"radiusKm":5000,"yearDays":500}""");
            File.WriteAllText(Path.Combine(small, "simulation.json"), """{"gravity":8,"dayHours":30}""");
            var catalog = new GameCatalog(root);
            var planet = catalog.Find("earth-old", ["small"])!.LoadEnvironment()!.SimulatedWeather!.Options(1, Start.UtcDateTime);
            Assert.Equal((5000f, 8f, 30f, 500, 23.44f), (planet.RadiusKm, planet.Gravity, planet.DayHours, planet.YearDays, planet.AxialTilt));
            Assert.Equal(500, catalog.Find("earth-old", ["small"])!.LoadEnvironment()!.YearDays);

            var averages = Directory.CreateDirectory(Path.Combine(root, "mods", "averages", "bodies", "earth", "climate", "regional")).FullName;
            File.WriteAllText(Path.Combine(root, "mods", "averages", "pack.json"), """{"id":"averages","version":"1.0","targets":["earth-old"]}""");
            void Averages(string id, int months) => File.WriteAllText(Path.Combine(averages, "normals.json"),
                $$"""{"{{id}}":[{{string.Join(",", Enumerable.Repeat("[-1.5,20]", months))}}]}""");
            Averages("100000", 12);
            var earth = catalog.Find("earth-old")!;
            var changed = new GameCatalog(root).Find("earth-old", ["averages"])!;
            Assert.NotEqual(WorldCatalog.ComputeContentHash(earth), WorldCatalog.ComputeContentHash(changed));
            Assert.Contains("1 climate average changed", new GameCatalog(root).ChangesBy("earth-old", [], "averages"));
            var normals = earth.ReadEnvironment()!.Normals;
            var mixed = changed.ReadEnvironment()!.Normals;
            Assert.Equal(new MonthlyNormal(-15, 200), mixed[0].Months[11]);
            Assert.Equal(normals.Length, mixed.Length);
            Assert.Equal(normals[1].Months.ToArray(), mixed[1].Months.ToArray());
            Averages("100000", 11);
            Assert.Contains("12 pairs", Assert.Throws<InvalidDataException>(changed.ReadEnvironment).Message);
            Averages("5", 12);
            Assert.Contains("uses '5'", Assert.Throws<InvalidDataException>(changed.ReadEnvironment).Message);

            var game = catalog.Find("earth-old", ["rock"])!;
            Assert.NotEqual(WorldCatalog.ComputeContentHash(catalog.Find("earth-old")!), WorldCatalog.ComputeContentHash(game));

            var map = game.LoadEnvironment()!;
            var date = new DateOnly(2024, 7, 1);
            using var live = new LiveWeather();
            live.Start(map, date, 42);
            var weather = new SimulatedWeatherEngine(map.Bodies[0], date, live);
            weather.Step();
            // Rain fills 20 mm soon. Measured against 200 mm it would never count as more than a tenth full.
            var fullest = 0;
            for (var i = 0; i < map.Bodies[0].Cells.Length; i++)
                if (map.Bodies[0].Cells[i] is { LatitudeE6: > -6_000_000 and < 3_000_000, LongitudeE6: > 16_000_000 and < 26_000_000 }) fullest = Math.Max(fullest, weather.Today[i].SoilMm10);
            Assert.InRange(fullest, 1000, 1500);
        }
        finally { Directory.Delete(root, true); }

        static void CopyPacks(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.EnumerateFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
            foreach (var folder in Directory.EnumerateDirectories(from)) CopyPacks(folder, Path.Combine(to, Path.GetFileName(folder)));
        }
    }

    [Fact]
    public void SizeGravityDayAndOrbitComeFromThePack()
    {
        var files = Earth.SimulatedWeather!;
        var noon = new DateTime(2024, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        var greenwich = SphereGrid.CellAt(10, 0);
        var earth = Run(new(), 1);

        // Days of 30 hours: the sun is highest 15 hours after midnight, and midnight comes 30 hours after the last one.
        var slow = new Simulation(files.Options(1, noon) with { DayHours = 30 });
        var sun = new List<float>();
        slow.World.SetDate(DateTime.UnixEpoch);
        for (var hour = 0; hour < 60; hour++) { slow.Layers[0].Update(slow.World); sun.Add(slow.World.SunNow[greenwich]); slow.World.SetDate(slow.World.Clock.Now.AddHours(1)); }
        Assert.InRange(sun.IndexOf(sun.Max()) % 30, 14, 15);
        Assert.All(Enumerable.Range(0, 30), hour => Assert.Equal(sun[hour], sun[hour + 30], 0.01f));
        Assert.Equal(15, SunLayer.DayLength(0, 80, slow.World.Options, 0), 0.01f);

        // The orbit moves the strongest sunlight and not the seasons.
        var oval = new SimOptions { Eccentricity = 0.1, PerihelionDay = 200 };
        Assert.True(SunLayer.DistanceFactor(200, oval) > 1.19f && SunLayer.DistanceFactor(17, oval) < 0.81f);
        var longest = Enumerable.Range(0, 365).MinBy(day => SunLayer.Declination(day, oval));
        Assert.InRange(longest, 353, 358);

        // Half the way round, twice the steps of wind. Under other gravity the start keeps the temperature and fits the pressure.
        var small = Run(new() { RadiusKm = 3185.5f }, 1);
        Assert.Equal(2 * Steps(earth), Steps(small));
        var tibet = SphereGrid.F(SphereGrid.ColOf(88), SphereGrid.RowOf(33));
        var light = Run(new() { Gravity = 6 }, 0);
        var start = Run(new(), 0);
        Assert.True(light.World.Ps[tibet] > start.World.Ps[tibet] + 10_000);
        Assert.Equal(start.World.ThetaToT(7, tibet), light.World.ThetaToT(7, tibet), 0.01f);

        // The graphics card runs the same planet.
        var odd = Run(new() { RadiusKm = 4500, Gravity = 8, DayHours = 30 }, 1);
        Assert.True(GpuCheck.Try(odd, "test", 1, out var note) is { Gap.Small: true }, note);

        Assert.Equal("gravity", (files.Settings with { Gravity = 1 }).Invalid()?.Field);
        Assert.Equal("dayHours", (files.Settings with { DayHours = 500 }).Invalid()?.Field);

        static int Steps(Simulation simulation) => (int)typeof(World).GetField("WindSteps", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(simulation.World)!;

        Simulation Run(SimOptions planet, int days)
        {
            var simulation = new Simulation(planet with { Seed = 1, Start = noon.Date });
            simulation.World.Load(files.Start!);
            simulation.World.SetDate(noon.Date);
            if (days > 0) simulation.RunDays(days);
            return simulation;
        }
    }

    [Fact]
    public void AYearOfAnyLengthHasTwelveParts()
    {
        Assert.Equal(new YearPart(1, 29, 29), YearPart.Of(new(2024, 2, 29), YearPart.Earth));
        foreach (var year in new[] { 30, 365 + 1, 500, 5000 })
        {
            var days = Enumerable.Range(0, year).Select(d => YearPart.Of(new DateOnly(2000, 1, 1).AddDays(d), year)).ToArray();
            Assert.Equal(new(0, 1, days[0].Days), days[0]);
            Assert.All(days.GroupBy(p => p.Index), part => Assert.Equal(Enumerable.Range(1, part.First().Days), part.Select(p => p.Day)));
            Assert.Equal(12, days.Select(p => p.Index).Distinct().Count());
            Assert.Equal(days[^1], YearPart.Of(new(1999, 12, 31), year));
        }

        // The sun: a year of 500 days from one summer to the next.
        double Tilt(int day) => SunLayer.Declination(YearPart.Season(new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(day), 500), new SimOptions());
        Assert.InRange(Enumerable.Range(0, 500).MaxBy(Tilt), 230, 242);
        Assert.Equal(Tilt(100), Tilt(600), 1e-6);

        // Regional weather: the seasons stretch, a day's rain does not.
        var short_ = Regional(YearPart.Earth, 365 * 8);
        var long_ = Regional(730, 730 * 4);
        Assert.InRange(long_.Average(d => d.RainMm10 + d.SnowfallMm10) / short_.Average(d => d.RainMm10 + d.SnowfallMm10), 0.9, 1.1);
        Assert.Equal(Mean(short_, 180, 30, 365), Mean(long_, 360, 60, 730), 12.0);
        Assert.Equal(Mean(short_, 0, 30, 365), Mean(long_, 0, 60, 730), 12.0);
        Assert.True(Math.Abs(Mean(long_, 360, 60, 730) - Mean(long_, 0, 60, 730)) > 80);

        static WeatherDay[] Regional(int yearDays, int days)
        {
            var region = EarthExamples.Regions[0];
            var weather = new EarthWeather([region], new(2000, 1, 1), 5, yearDays);
            return [.. Enumerable.Range(0, days).Select(_ => weather.Step()[0])];
        }

        static double Mean(WeatherDay[] days, int from, int count, int year) =>
            days.Where((_, i) => i % year >= from && i % year < from + count).Average(d => d.TemperatureC10);
    }

    [Fact]
    public void DaysFollowTheClock_AndTheSeedChangesTheWeather()
    {
        var engine = Create();
        var live = LiveWeather.For(engine.State)!;
        var view = EnvironmentState.For(engine.State);
        Assert.Equal(Start, live.Now);
        Assert.Equal(new DateOnly(2024, 7, 1), view.LastSettledDate);
        engine.StepMany(5);
        Assert.Equal(Start.AddHours(5), live.Now);
        Assert.Equal(new DateOnly(2024, 7, 1), view.LastSettledDate);
        engine.StepMany(19);
        Assert.Equal(new DateOnly(2024, 7, 2), view.LastSettledDate);

        // One long tick settles every day in it.
        engine.Step(TimeSpan.FromDays(3));
        Assert.Equal(new DateOnly(2024, 7, 5), view.LastSettledDate);
        Assert.Equal(engine.Time.Current, live.Now);

        var other = Create(seed: 43);
        other.Step(TimeSpan.FromDays(4));
        Assert.NotEqual(Readings(engine.State), Readings(other.State));
        var same = Create();
        same.Step(TimeSpan.FromDays(4));
        Assert.Equal(Readings(engine.State), Readings(same.State));
    }

    [Fact]
    public void SaveInTheMiddleOfADay_ContinuesTheSameWeather()
    {
        var engine = Create();
        engine.StepMany(31);
        var expected = LiveWeather.For(engine.State)!;
        using var saved = new MemoryStream();
        engine.Save(saved);
        var path = Path.Combine(Path.GetTempPath(), $"weathersim-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllBytes(path, saved.ToArray());
            var definition = GameSaves.ReadDefinition(path);
            Assert.Contains(GameFeatures.SimulatedWeather, definition.Manifest.EnabledFeatures);
            var loaded = SimulationEngine.Load(path, definition.Systems, definition.ComponentCodecs, definition.StateSectionCodecs,
                definition.SaveMetadata);
            Assert.Equal(expected.Now, LiveWeather.For(loaded.State)!.Now);
            Assert.Equal(Readings(engine.State), Readings(loaded.State));
            engine.StepMany(48);
            loaded.StepMany(48);
            Assert.Equal(Readings(engine.State), Readings(loaded.State));
            Assert.Equal(expected.Map("temperature"), LiveWeather.For(loaded.State)!.Map("temperature"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(7, false)]
    public void ProvincesHaveTheRightSeason(int month, bool northernWinter)
    {
        var engine = Create(start: new(2024, month, 1, 0, 0, 0, TimeSpan.Zero));
        engine.Step(TimeSpan.FromDays(2));
        var map = LiveWeather.For(engine.State)!;
        var frame = MapFrame.Unpack(map.Map("temperature"));
        Assert.Equal(engine.Time.Current.UtcDateTime, frame.Head.Time);
        float moscow = frame.Value(55.75f, 37.6f), sydney = frame.Value(-33.5f, 150f), congo = frame.Value(0, 23);
        Assert.InRange(moscow, northernWinter ? -35 : 8, northernWinter ? 5 : 38);
        Assert.InRange(sydney, northernWinter ? 12 : 0, northernWinter ? 45 : 24);
        Assert.InRange(congo, 15, 36);

        // The daily readings of the game come from the same place as the map.
        var view = EnvironmentState.For(engine.State);
        var profile = Earth.LoadEnvironment()!;
        var daily = view.Weather(profile.WeatherCells[profile.WeatherCellIndex(37.6, 55.75)]).TemperatureC10 / 10f;
        Assert.InRange(daily, moscow - 14, moscow + 14);
        Assert.All(engine.State.Entities.Query<SimEngine.State.Components.ProvinceComponent>().Take(200)
            .Where(p => profile.ProvinceRegions.ContainsKey(p.Id.Value)), p => Assert.InRange(view.Exposure(p.Id.Value).TemperatureC10, -800, 600));
    }

    [Fact]
    public void EveryMapCanBeDrawnAndDescribed()
    {
        var engine = Create();
        var live = LiveWeather.For(engine.State)!;
        foreach (var layer in MapLayer.All)
        {
            var frame = MapFrame.Unpack(live.Map(layer.Id));
            Assert.Equal((192 * 4, 94 * 4), (frame.SX, frame.SY));
            Assert.Same(layer, frame.Layer);
            Assert.NotEmpty(frame.Describe(20, 0));
        }
        var place = PlaceReport.Decode(live.Place(48.85f, 2.35f));
        Assert.True(place.Land);
        Assert.Equal(12, place.MonthlyRain.Length);
        Assert.Throws<ArgumentException>(() => live.Map("nonsense"));
        Assert.Throws<ArgumentException>(() => live.Place(float.NaN, 0));
        Assert.Throws<InvalidDataException>(() => MapFrame.Unpack([1, 2, 3]));
    }

    [Fact]
    public void GraphicsCard_CalculatesTheSameWeather_AndItsSavesLoadWithoutOne()
    {
        var engine = Create();
        var live = LiveWeather.For(engine.State)!;
        Assert.False(live.OnGpu);
        Assert.Empty(live.GpuNote);
        live.UseGpu(Gpu.Test);
        Assert.True(live.OnGpu, live.GpuNote);
        var reference = Create();
        engine.StepMany(3);
        reference.StepMany(3);
        Assert.True(live.OnGpu, live.GpuNote);
        var card = MapFrame.Unpack(live.Map("temperature"));
        var cpu = MapFrame.Unpack(LiveWeather.For(reference.State)!.Map("temperature"));
        foreach (var (latitude, longitude) in new[] { (55.75f, 37.6f), (-33.5f, 150f), (0f, 23f), (40f, -40f) })
            Assert.Equal(cpu.Value(latitude, longitude), card.Value(latitude, longitude), 0.3f);

        var saved = new LiveWeather();
        saved.Load(Earth.LoadEnvironment()!, live.Seed, live.Save());
        Assert.False(saved.OnGpu);
        Assert.Equal(live.Now, saved.Now);
        Assert.Equal(live.Map("temperature"), saved.Map("temperature"));
        live.Dispose();
        Assert.False(live.OnGpu);
    }

    [Fact]
    public void MissingGraphicsCard_LeavesTheWeatherOnTheCpu()
    {
        var engine = Create();
        var live = LiveWeather.For(engine.State)!;
        live.UseGpu("no such card");
        Assert.False(live.OnGpu);
        Assert.NotEmpty(live.GpuNote);
        var reference = Create();
        engine.StepMany(2);
        reference.StepMany(2);
        Assert.Equal(LiveWeather.For(reference.State)!.Map("temperature"), live.Map("temperature"));
    }

    [Fact]
    public void GraphicsCardThatFails_HasItsDayCalculatedAgainOnTheCpu()
    {
        var engine = Create();
        var live = LiveWeather.For(engine.State)!;
        live.UseGpu(Gpu.Test);
        engine.StepMany(2);
        Assert.True(live.OnGpu, live.GpuNote);

        // An error in the middle of a run on the card. The copy that the day starts again from does not have this layer.
        var simulation = (Simulation)typeof(LiveWeather)
            .GetField("_simulation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(live)!;
        simulation.AddOnTop(new BrokenCard());
        engine.StepMany(1);
        Assert.False(live.OnGpu);
        Assert.Contains("stopped working", live.GpuNote, StringComparison.Ordinal);

        // The whole day is on the CPU now, so it equals a game that never had a card.
        engine.StepMany(23);
        var reference = Create();
        reference.StepMany(26);
        Assert.Equal(Readings(reference.State), Readings(engine.State));
        Assert.Equal(LiveWeather.For(reference.State)!.Map("temperature"), live.Map("temperature"));
    }

    private sealed class BrokenCard : ILayer
    {
        public string Name => "Broken card";
        public Cadence Every => Cadence.Hourly;
        public void Update(World world) => throw new InvalidOperationException("device lost");
    }
}
