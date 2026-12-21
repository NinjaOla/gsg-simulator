using SimEngine.Contracts;
using SimEngine.Contracts.Wire;
using SimEngine.Game.Weather;
using SimEngine.Server;
using SimEngine.WorldEditor;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class PlanetaryHeatTests
{
    private static readonly DateOnly Start = new(2023, 12, 31);

    private static EnvironmentProfile Profile()
    {
        var divide = Divide.Create();
        return ClimateGrid.Resolve(divide, divide.Scenarios[0])!;
    }

    [Fact]
    public void SeasonsReverseAndEnergyClosesAcrossSnowMeltAndOceanStorage()
    {
        var map = new EnvironmentMap(Profile());
        var model = new EnvironmentModel(map, Start, 42, detailedHeat: true);
        model.EnableMoistureTracking();
        HeatBudget Budget(uint id) => model.Heat(id)!.Value.Budget!.Value;
        var closing = map.WeatherCells.ToDictionary(id => id, id => Budget(id).ClosingJm2);
        double melt = 0, ice = 0;
        void Check(EnvironmentModel current)
        {
            foreach (var id in map.WeatherCells)
            {
                var b = Budget(id);
                var day = current.Weather(id);
                var water = current.PhysicsBudget(id);
                Assert.Equal(closing[id], b.OpeningJm2);
                closing[id] = b.ClosingJm2;
                Assert.InRange(Math.Abs(b.ResidualJm2), 0, 0.0001);
                Assert.Equal(day.EvaporationMm10 * 250_000d, b.EvaporationJm2);
                Assert.Equal((day.RainMm10 + day.SnowfallMm10) * 250_000d, b.CondensationJm2);
                Assert.Equal(day.SnowfallMm10 * 33400d, b.FreezingJm2);
                Assert.Equal(water.OpeningMm10 + water.PrevailingMm10 + water.OnshoreMm10 + water.PressureMixMm10 +
                    day.EvaporationMm10, water.ClosingMm10 + day.RainMm10 + day.SnowfallMm10);
                melt += b.MeltJm2;
                ice += b.FreezingJm2;
            }
        }
        model.AdvanceTo(new(2024, 1, 31), onDay: Check);
        Assert.Equal(0, Budget(1).IncidentWm2);
        Assert.Equal(0, Budget(1).AbsorbedWm2);
        Assert.True(Budget(265).IncidentWm2 > 0);
        Assert.True(model.Weather(85).TemperatureC10 < model.Weather(87).TemperatureC10);
        Assert.True(model.PhysicsBudget(85).PressureHpa10 < model.PhysicsBudget(87).PressureHpa10);
        var january = model.WeatherCells.ToDictionary(id => id, id => model.Heat(id)!.Value.SurfaceC10);
        model.AdvanceTo(new(2024, 7, 31), onDay: Check);
        Assert.True(Budget(1).IncidentWm2 > 0);
        Assert.Equal(0, Budget(265).IncidentWm2);
        Assert.True(model.Weather(85).TemperatureC10 < model.Weather(87).TemperatureC10);
        int Warming(uint id) => model.Heat(id)!.Value.SurfaceC10 - january[id];
        Assert.True(Warming(80) > 0 && Warming(80) < Warming(81) && Warming(81) < Warming(87));
        Assert.True(melt > 0 && ice > 0);
        Assert.Null(model.Heat(80)!.Value.LandC10);
        Assert.NotEqual(model.Heat(81)!.Value.WaterC10, model.Heat(81)!.Value.LandC10);
        Assert.Null(model.Heat(87)!.Value.WaterC10);
    }

    [Fact]
    public void FictionalSolarClockRepeatsIndependentlyOfUtcAndSurvivesReload()
    {
        var planet = new PlanetSettings(DayHours: 30, YearDays: 400, AxialTilt: 32);
        var map = new EnvironmentMap(Profile() with { Planet = planet });
        var model = new EnvironmentModel(map, Start, 42);
        var sun = model.Heat(85)!.Value.Budget!.Value.IncidentWm2;
        var time = new DateTimeOffset(2023, 12, 31, 15, 0, 0, TimeSpan.Zero);
        int Light(int hours) => new EarthTemperature(time.AddHours(hours), TimeSpan.FromHours(1), planet, Start)
            .AtLatitude(0).Sample(0, ThermalSurface.Grassland).SunlightE3;
        Assert.Equal(planet.SolarHour(Start, Start, 15, 0), planet.SolarHour(Start.AddDays(1), Start, 21, 0));
        Assert.Equal(Light(0), Light(30));
        Assert.NotEqual(Light(0), Light(24));
        Assert.Equal(-planet.SignedRotationRate, (planet with { Direction = -1 }).SignedRotationRate);
        model.AdvanceTo(Start.AddDays(150));
        var restored = WorldEditorTests.Reload(map, Start, 150);
        var target = Start.AddDays(500);
        model.AdvanceTo(target);
        restored.AdvanceTo(target);
        Assert.Equal(sun, restored.Heat(85)!.Value.Budget!.Value.IncidentWm2);
        var update = new SessionStreamUpdate { Weather = WeatherProjection.Project(restored) };
        var bytes = WireCodec.Encode(new ServerMessages.StreamUpdatePush(update));
        var summary = Assert.IsType<ServerMessages.StreamUpdatePush>(WireCodec.DecodeServer(bytes)).Update.Weather!;
        Assert.Equal(Start, summary.Grid!.Thermal!.Epoch);
        Assert.Equal(model.WeatherCells.Select(id => model.Heat(id)!.Value.SurfaceC10), summary.Grid.Thermal.SurfaceC10);
        Assert.Equal(model.Heat(85)!.Value.LandC10, summary.Stations.Single(s => s.CellId == 85).Heat!.LandC10);
        foreach (var id in map.WeatherCells)
        {
            Assert.Equal(model.Heat(id), restored.Heat(id));
            Assert.Equal(model.Weather(id), restored.Weather(id));
        }
    }

    [Fact]
    public void GregorianClockUsesTheActualYearAndZeroTiltHasNoSeason()
    {
        var planet = new PlanetSettings();
        Assert.Equal(1d / 366, planet.Season(new(2024, 3, 1), Start) - planet.Season(new(2024, 2, 29), Start), 12);
        Assert.Equal(1d / 365, planet.Season(new(2025, 3, 1), Start) - planet.Season(new(2025, 2, 28), Start), 12);
        Assert.Equal(planet.Season(new(2023, 1, 1), Start), planet.Season(new(2025, 1, 1), Start));
        var profile = Profile();
        var model = new EnvironmentModel(new(profile with { Planet = planet with { AxialTilt = 0 } }), Start, 42);
        var initial = model.Heat(80)!.Value.Budget!.Value.IncidentWm2;
        model.AdvanceTo(new(2024, 7, 1));
        Assert.Equal(initial, model.Heat(80)!.Value.Budget!.Value.IncidentWm2);
        Assert.Throws<InvalidDataException>(() => new EnvironmentMap(profile with { Planet = new(DayHours: 80) }));
        var legacy = new EnvironmentMap(profile with { Planet = null });
        var old = new EnvironmentModel(legacy, Start, 42);
        Assert.Null(WeatherProjection.Project(old).Grid!.Thermal);
        Assert.Throws<InvalidDataException>(() => new EnvironmentModel(legacy, Start, 42, EnvironmentSnapshot.Capture(model)));
    }

    [Fact]
    public void MaterialAndDecayingLayerDeltasAreBoundedOnceAndRestoreAtExpiry()
    {
        var profile = Profile();
        var forest = profile.Materials[0] with
        {
            Albedo = 0.65, EvaporationFactor = 0.3, Effects = new(HeatFluxWm2: 10),
        };
        var field = new DecayingField
        {
            Id = "ash", Version = 1, LabelKey = "ash", BodyId = 0, Cadence = "daily",
            CapacityUnitsPerCell = 8, DecayE6 = 500_000, Initial = [new(85, 8)], AtCapacity = default,
            EffectsAtCapacity = new(AlbedoAdd: -0.15, EvaporationMultiplier: 0.4, HeatFluxWm2: 25,
                HeatCapacityMultiplier: 1.2, SolarTransmission: 0.3, AirHeatFluxWm2: -3),
        };
        var cloud = field with { Id = "cloud", EffectsAtCapacity = new(SolarTransmission: 0.4) };
        var source = profile with { Materials = profile.Materials.SetItem(0, forest), Layers = [cloud, field] };
        var map = new EnvironmentMap(source);
        var model = new EnvironmentModel(map, Start, 42);
        var reversed = new EnvironmentModel(new(source with { Layers = [field, cloud] }), Start, 42);
        HeatBudget Budget() => model.Heat(85)!.Value.Budget!.Value;
        var first = Budget();
        Assert.Equal(0.50, first.Albedo, 8);
        Assert.Equal(0.12, first.EvaporationFactor, 8);
        Assert.Equal(35, first.SurfaceSourceWm2);
        Assert.Equal(-3, first.AirSourceWm2);
        Assert.Equal(0, first.AbsorbedWm2);
        Assert.True(first.Saturated);
        Assert.Equal(10, model.Heat(87)!.Value.Budget!.Value.SurfaceSourceWm2);
        var resumed = WorldEditorTests.Reload(map, Start, 1);
        for (var day = 1; day <= 6; day++)
        {
            var prior = Budget();
            var date = Start.AddDays(day);
            model.AdvanceTo(date);
            reversed.AdvanceTo(date);
            resumed.AdvanceTo(date);
            Assert.Equal(prior.ClosingJm2, Budget().OpeningJm2);
            Assert.InRange(Math.Abs(Budget().ResidualJm2), 0, 0.0001);
            Assert.Equal(model.Heat(85), reversed.Heat(85));
            Assert.Equal(model.Heat(85), resumed.Heat(85));
        }
        Assert.Equal(10, Budget().SurfaceSourceWm2);
        Assert.Equal(1, Budget().Transmission);
        Assert.Equal(forest.HeatCapacityJm2K, Budget().CapacityJm2K);
    }

    [Fact]
    public void DarknessDoesNotCoolPolarNightAndCorruptThermalStateIsRejected()
    {
        var source = Profile();
        var shade = new DecayingField
        {
            Id = "shade", Version = 1, LabelKey = "shade", BodyId = 0, Cadence = "daily",
            CapacityUnitsPerCell = 1, DecayE6 = 0, Initial = [new(1, 1), new(85, 1)], AtCapacity = default,
            EffectsAtCapacity = new(SolarTransmission: 0),
        };
        var map = new EnvironmentMap(source with { Layers = [shade] });
        var dark = new EnvironmentModel(map, Start, 42);
        var control = new EnvironmentModel(new(source), Start, 42);
        Assert.Equal(control.Weather(1), dark.Weather(1));
        Assert.Equal(control.Heat(1), dark.Heat(1));
        Assert.True(dark.Heat(85)!.Value.SurfaceC10 < control.Heat(85)!.Value.SurfaceC10);
        var saved = EnvironmentSnapshot.Capture(dark);
        var stores = saved.Bodies[0].Heat!.Stores;
        stores[0] = stores[0] with { Water = stores[0].Water + 1_000_000_000 };
        Assert.Throws<InvalidDataException>(() => new EnvironmentModel(map, Start, 42, saved));
    }
}
