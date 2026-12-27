using System.Reflection;
using SimEngine.Game;
using SimEngine.Game.Seeding;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.State;
using SimEngine.State.Loading;
using WeatherSim;
using WeatherSim.Compute;
using WeatherSim.Grid;
using WeatherSim.Layers;
using WeatherSim.Maps;
using Xunit;

namespace SimEngine.Tests.Game;

/// <summary>The optional WeatherSim weather, as a system of the engine.</summary>
public sealed class SimulatedWeatherTests
{
    private static readonly DateTimeOffset Start = new(2024, 7, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly WorldAssetInfo Earth = WorldCatalog.Find("earth")!;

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
        Assert.Throws<ArgumentException>(() => WorldCatalog.Find("grid4")!.FeaturesFor(simulatedWeather: true));
    }

    [Fact]
    public void ThePackSetsThePlanetsValues()
    {
        var settings = Earth.LoadEnvironment()!.SimulatedWeather!;
        var options = settings.Options(5, Start.UtcDateTime);
        // Earth's pack and the values the shipped worlds were made with must agree.
        var made = new SimOptions { Hurricanes = true, Quakes = true, Seed = 5, Start = Start.UtcDateTime, RemovedRanges = options.RemovedRanges };
        Assert.Equal(made, options);

        var (sun, sky) = Noon(settings);
        Assert.Equal(sun * 0.95, Noon(settings with { SunlightWm2 = 1361 * 0.95 }).Sun, sun * 1e-4);
        // Double CO2 traps 3.7 W/m2 before the air has warmed.
        Assert.InRange(sky - Noon(settings with { Co2Ppm = 840 }).ToSpace, 3.2, 4.2);

        static (double Sun, double ToSpace) Noon(SimulatedWeatherSettings settings)
        {
            var world = new World(settings.Options(1, Start.UtcDateTime));
            world.Load(Path.Combine(AppContext.BaseDirectory, "Worlds", "weathersim", "earth-07.state"));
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

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(2, 15, 1)]
    [InlineData(2, 16, 4)]
    [InlineData(6, 1, 7)]
    [InlineData(9, 20, 10)]
    [InlineData(11, 15, 10)]
    [InlineData(12, 31, 1)]
    public void StartsFromTheNearestSeason(int month, int day, int season) =>
        Assert.Equal(season, LiveWeather.NearestSeason(new(2024, month, day)));

    private sealed class BrokenCard : ILayer
    {
        public string Name => "Broken card";
        public Cadence Every => Cadence.Hourly;
        public void Update(World world) => throw new InvalidOperationException("device lost");
    }
}
