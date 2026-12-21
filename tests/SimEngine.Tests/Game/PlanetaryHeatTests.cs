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

    [Theory]
    [InlineData(1, 5, false)]
    [InlineData(-1, 5, false)]
    [InlineData(1, -5, false)]
    [InlineData(-1, -5, false)]
    [InlineData(1, 5, true)]
    [InlineData(-1, -5, true)]
    public void ATemperaturePulseTravelsDownwindAcrossTheSeamWithoutCreatingHeat(int direction, int pulse, bool moving)
    {
        const int columns = 48;
        uint Id(int i) => (uint)((i + columns) % columns + 1);
        var profile = Profile() with
        {
            GridColumns = columns, Crossings = [], Stations = [],
            Cells = [.. Enumerable.Range(0, columns).Select(i => new ClimateCell(Id(i), 0, "Sea", 1000000, null,
                0, -180000000 + i * 7500000, ThermalSurface.Ocean, [],
                [new(Id(i - 1), 1), new(Id(i + 1), 1)]) { Physical = new(0, "ocean") })],
        };
        var map = EnvironmentMap.ForAirExperiment(profile, moving);
        var saved = EnvironmentSnapshot.Capture(new EnvironmentModel(map, Start, 42, detailedHeat: true));
        var body = saved.Bodies.Single();
        Array.Fill(body.Wind!, new WindVelocity(direction * 40, 0));
        SetOceanPulse(body, pulse);
        var model = new EnvironmentModel(map, Start, 42, saved, detailedHeat: true);
        model.AdvanceTo(Start.AddDays(1));
        Assert.Equal(direction, Math.Sign(model.Heat(Id(0))!.Value.Air.EastMs10));
        double Transfer(int i) => model.Heat(Id(i))!.Value.Budget!.Value.TransportJm2;
        Assert.InRange(Math.Abs(Enumerable.Range(0, columns).Sum(Transfer)), 0, 1e-6);
        Assert.True(Transfer(direction) * Math.Sign(pulse) > 2 * Math.Abs(Transfer(-direction)));
        Assert.InRange(-Transfer(0) / (pulse * 10_000_000), 0, 1);
        if (moving)
        {
            var pressure = EnvironmentSnapshot.Capture(model).Bodies.Single().AdvectedPressurePa!;
            // A warm pulse carries a low; a cold pulse carries a high.
            Assert.True((pressure[Id(-direction) - 1] - pressure[Id(direction) - 1]) * pulse > 0);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AirExperimentResumesWithoutLosingPressureOrMixingSolvers(bool moving)
    {
        var profile = Profile();
        var map = EnvironmentMap.ForAirExperiment(profile, moving);
        var model = new EnvironmentModel(map, Start, 42);
        var resumed = WorldEditorTests.Reload(map, Start, 31);
        var save = EnvironmentSnapshot.Capture(resumed);
        var other = EnvironmentMap.ForAirExperiment(profile, !moving);
        Assert.Throws<InvalidDataException>(() => new EnvironmentModel(other, Start, 42, save));
        if (moving)
        {
            var pressure = save.Bodies.Single().AdvectedPressurePa!;
            Assert.Contains(pressure, value => Math.Abs(value) > 1);
            pressure[0] = double.NaN;
            Assert.Throws<InvalidDataException>(() => new EnvironmentModel(map, Start, 42, save));
        }
        model.AdvanceTo(Start.AddDays(213));
        resumed.AdvanceTo(model.LastSettledDate);
        Assert.Equal(model.WeatherCells.Select(model.Weather), resumed.WeatherCells.Select(resumed.Weather));
        Assert.Equal(model.WeatherCells.Select(model.Heat), resumed.WeatherCells.Select(resumed.Heat));
    }

    [Theory]
    [InlineData(-89)]
    [InlineData(30)]
    public void ThermalWaveDrivesResolvedWindAcrossTheLongitudeSeam(int latitude)
    {
        const int columns = 48;
        var planet = new PlanetSettings();
        uint Id(int i) => (uint)((i + columns) % columns + 1);
        var profile = Profile() with
        {
            Planet = planet, GridColumns = columns, Crossings = [], Stations = [],
            Cells = [.. Enumerable.Range(0, columns).Select(i => new ClimateCell(Id(i), 0, "Sea", 1000000, null,
                latitude * 1000000, -180000000 + i * 7500000, ThermalSurface.Ocean, [],
                [new(Id(i - 1), 1), new(Id(i + 1), 1)]) { Physical = new(0, "ocean") })],
        };
        var map = new EnvironmentMap(profile);
        var saved = EnvironmentSnapshot.Capture(new EnvironmentModel(map, Start, 42));
        var body = saved.Bodies.Single();
        Array.Clear(body.VapourMm10!);
        var opening = body.Cells[0].Day;
        var heat = body.Heat!;
        var store = heat.Stores[0];
        // A repeating 0, +10, 0, -10 K wave: identical pressure slope at the seam and in the interior.
        for (var i = 0; i < columns; i++)
        {
            int delta = (i % 4) switch { 1 => 10, 3 => -10, _ => 0 };
            var day = opening with { TemperatureC10 = opening.TemperatureC10 + delta * 10 };
            body.Cells[i] = body.Cells[i] with { Day = day };
            heat.Stores[i] = store with { Air = store.Air + delta * 10_000_000 };
            heat.Water[i] = heat.Water[0];
        }
        var model = new EnvironmentModel(map, Start, 42, saved);
        model.AdvanceTo(Start.AddDays(1));
        var wind = model.Heat(Id(0))!.Value.Air;
        Assert.Equal(wind, model.Heat(Id(4))!.Value.Air);
        Assert.True(wind.EastMs10 > 0 && Math.Sign(wind.NorthMs10) == -Math.Sign(latitude));
        Assert.Equal(-wind.NorthMs10, model.Heat(Id(2))!.Value.Air.NorthMs10);

        // The four-cell wave is an eigenmode of the second difference with eigenvalue -2/dx².
        double radians = latitude * Math.PI / 180;
        double dx = Math.Tau * planet.RadiusKm * 1000 * Math.Cos(radians) / columns;
        double f = 2 * planet.SignedRotationRate * Math.Sin(radians);
        double length = 50 / Math.Sqrt(f * f + Math.Pow(1d / 43200, 2));
        double amplitudePa = 700 / (1 + 2 * Math.Pow(length / dx, 2));
        WindVelocity rest = default;
        var expected = new PlanetaryWind(planet.SignedRotationRate, latitude, 0.1)
            .Advance(ref rest, amplitudePa / (1.2 * dx), 0);
        Assert.Equal((int)Math.Round(expected.East / 8640), wind.EastMs10);
        Assert.Equal((int)Math.Round(expected.North / 8640), wind.NorthMs10);
    }

    [Fact]
    public void PressureAdjustmentRedistributesAnImpulseWithoutChangingTheSphericalMean()
    {
        var body = new EnvironmentMap(Profile()).Bodies.Single();
        var pressure = new PlanetaryPressure(body);
        var p = pressure.AnomalyPa;
        Array.Fill(p, 100d);
        pressure.Adjust();
        Assert.All(p, value => Assert.Equal(100d, value));
        p[0] += 500;
        pressure.Adjust();
        Assert.InRange(p[body.Columns], 100.0001, p[0]);
        double excess = 0;
        for (int i = 0; i < p.Length; i++)
            excess += (p[i] - 100) * body.Cells[i].AreaM2;
        Assert.InRange(Math.Abs(excess / body.Cells[0].AreaM2 - 500), 0, 0.001);
    }

    [Fact]
    public void WindTurnsAcrossHemispheresAndDragDissipatesMomentum()
    {
        var rotation = new PlanetSettings().SignedRotationRate;
        var north = new PlanetaryWind(rotation, 45, 0);
        var south = new PlanetaryWind(rotation, -45, 0);
        WindVelocity a = default, b = default;
        Assert.Equal((0d, 0d), north.Advance(ref a, 0, 0));
        var travel = north.Advance(ref a, 0.001, 0);
        var mirrored = south.Advance(ref b, 0.001, 0);
        Assert.True(travel.East > 0 && travel.North < 0);
        Assert.Equal((travel.East, -travel.North), mirrored);
        var rough = a;
        north.Advance(ref a, 0, 0);
        new PlanetaryWind(rotation, 45, 1).Advance(ref rough, 0, 0);
        static double Speed(WindVelocity v) => Math.Sqrt(v.East * v.East + v.North * v.North);
        Assert.True(Speed(rough) < Speed(a) && Speed(a) < Speed(b));
    }

    [Fact]
    public void DailyWindDistanceMatchesMinuteIntegration()
    {
        var rotation = new PlanetSettings(DayHours: 30).SignedRotationRate;
        var velocity = new WindVelocity(4, -3);
        var travel = new PlanetaryWind(rotation, 52, 0.4).Advance(ref velocity, 0.0004, -0.0002);
        double u = 4, v = -3, x = 0, y = 0;
        double f = 2 * rotation * Math.Sin(52 * Math.PI / 180);
        const double drag = 2.2 / 43200;
        for (int minute = 0; minute < 1440; minute++)
        {
            double midU = u + 30 * (0.0004 + f * v - drag * u);
            double midV = v + 30 * (-0.0002 - f * u - drag * v);
            x += 60 * midU;
            y += 60 * midV;
            u += 60 * (0.0004 + f * midV - drag * midU);
            v += 60 * (-0.0002 - f * midU - drag * midV);
        }
        Assert.InRange(Math.Abs(x - travel.East), 0, 1);
        Assert.InRange(Math.Abs(y - travel.North), 0, 1);
    }

    private static EnvironmentProfile Profile()
    {
        var divide = Divide.Create();
        return ClimateGrid.Resolve(divide, divide.Scenarios[0])!;
    }

    [Fact]
    public void SphericalFacesCloseAtBothPolesAndWrapAcrossTheSeam()
    {
        var body = EnvironmentMap.ForFaceExperiment(Profile()).Bodies.Single();
        int n = body.Columns, last = body.Cells.Length - 1;
        double step = Math.Tau * body.Planet!.RadiusKm * 1000 / n;
        Assert.Equal(step, PhysicsWeatherEngine.FaceLengthM(body, 0, n - 1), 6);
        Assert.Equal(step, PhysicsWeatherEngine.FaceLengthM(body, last, last - 1), 6);
        Assert.Equal(step * Math.Sin(Math.Tau / n), PhysicsWeatherEngine.FaceLengthM(body, 0, n), 6);
        Assert.Equal(PhysicsWeatherEngine.FaceLengthM(body, 0, n), PhysicsWeatherEngine.FaceLengthM(body, n, 0));
        Assert.Throws<InvalidDataException>(() => PhysicsWeatherEngine.FaceLengthM(body, 0, n + 1));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(-40)]
    [InlineData(600)]
    public void SphericalTransportUsesTheSharedArcWithoutExceedingTheFaceBudget(int speed)
    {
        var profile = Profile() with { Crossings = [new AirCrossing(1, 25, 0, 0) { CrestM = 0 }] };
        var map = EnvironmentMap.ForFaceExperiment(profile);
        var save = EnvironmentSnapshot.Capture(new EnvironmentModel(map, Start, 42));
        Array.Fill(save.Bodies.Single().Wind!, new WindVelocity(speed, 0));
        var model = new EnvironmentModel(map, Start, 42, save);
        model.AdvanceTo(Start.AddDays(1));
        var actual = Assert.Single(model.CrossingFlows.ToArray()).FromAToBPermille;
        // Divide's outer ring ends at 75 degrees. The direction is southward.
        double length = 6_371_000 * Math.PI / 12 * Math.Cos(75 * Math.PI / 180);
        double velocity = -(model.Heat(1)!.Value.Air.NorthMs10 + model.Heat(25)!.Value.Air.NorthMs10) / 20d;
        double swept = velocity * 86400 * length / map.Cell(1).AreaM2;
        Assert.InRange(Math.Abs(actual), 1, 150);
        // Allow for 0.1 m/s reporting and per-mille rounding.
        Assert.InRange(Math.Abs(actual - Math.Clamp(swept, -1, 1) * 150), 0, 1.5);
        if (speed == 600) Assert.Equal(150, actual);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void SphericalFacesReplayOnlyWithMatchingGeometry(bool fourHours, bool saturation, bool moistAscent)
    {
        var profile = Profile();
        var map = moistAscent ? EnvironmentMap.ForMoistAscentExperiment(profile) :
            saturation ? EnvironmentMap.ForSaturationExperiment(profile) :
            fourHours ? EnvironmentMap.ForFourHourExperiment(profile) : EnvironmentMap.ForFaceExperiment(profile);
        var resumed = WorldEditorTests.Reload(map, Start, 31);
        var control = moistAscent ? EnvironmentMap.ForSaturationExperiment(profile) :
            saturation ? EnvironmentMap.ForFourHourExperiment(profile) :
            fourHours ? EnvironmentMap.ForFaceExperiment(profile) : EnvironmentMap.ForSeaIceExperiment(profile, partialCover: true);
        Assert.Throws<InvalidDataException>(() => new EnvironmentModel(control, Start, 42, EnvironmentSnapshot.Capture(resumed)));
        var model = new EnvironmentModel(map, Start, 42);
        model.AdvanceTo(Start.AddDays(213));
        resumed.AdvanceTo(model.LastSettledDate);
        Assert.Equal(model.WeatherCells.Select(model.Weather), resumed.WeatherCells.Select(resumed.Weather));
        Assert.Equal(model.WeatherCells.Select(model.Heat), resumed.WeatherCells.Select(resumed.Heat));
    }

    [Fact]
    public void ReversingWindMovesUpliftToTheIncomingSideOnly()
    {
        static (int West, int East) Run(double speed, int moisture, int blocking)
        {
            var profile = Profile() with { Crossings = [new AirCrossing(84, 85, blocking, 0) { CrestM = 6000 }] };
            var map = new EnvironmentMap(profile);
            var saved = EnvironmentSnapshot.Capture(new EnvironmentModel(map, Start, 42));
            var body = saved.Bodies.Single();
            Array.Fill(body.Wind!, new WindVelocity(speed, 0));
            Array.Fill(body.VapourMm10!, moisture);
            var model = new EnvironmentModel(map, Start, 42, saved);
            model.EnableMoistureTracking();
            model.AdvanceTo(Start.AddDays(1));
            var flow = Assert.Single(model.CrossingFlows.ToArray());
            Assert.Equal(blocking == 100 ? 0 : Math.Sign(speed), Math.Sign(flow.FromAToBPermille));
            Assert.Equal(model.PhysicsBudget(84).UpliftMm10 + model.PhysicsBudget(85).UpliftMm10, flow.UpliftMm10);
            return (model.PhysicsBudget(84).UpliftMm10, model.PhysicsBudget(85).UpliftMm10);
        }
        Assert.True(Run(40, 400, 0) is (> 0, 0));
        Assert.True(Run(-40, 400, 0) is (0, > 0));
        Assert.Equal((0, 0), Run(40, 0, 0));
        Assert.Equal((0, 0), Run(40, 400, 100));
    }

    [Fact]
    public void CoastalPrecipitationAndEvaporationCloseSeparateSurfaceAccounts()
    {
        var map = new EnvironmentMap(Profile());
        var model = new EnvironmentModel(map, Start, 42);
        var storage = map.WeatherCells.ToDictionary(id => id, id => (long)model.Weather(id).SoilMm10 + model.Weather(id).SnowpackMm10);
        bool split = false, runoff = false, marine = false;
        model.AdvanceTo(Start.AddDays(366), onDay: current =>
        {
            foreach (var id in map.WeatherCells)
            {
                var water = current.Heat(id)!.Value.Water;
                var day = current.Weather(id);
                Assert.Equal(storage[id], water.OpeningLandMm10);
                storage[id] = (long)day.SoilMm10 + day.SnowpackMm10;
                Assert.Equal(storage[id], water.ClosingLandMm10);
                Assert.Equal(0, water.LandResidualMm10);
                Assert.Equal(day.RunoffMm10, water.RunoffMm10);
                Assert.Equal(day.RainMm10 + day.SnowfallMm10, water.LandPrecipitationMm10 + water.MarinePrecipitationMm10);
                Assert.Equal(day.EvaporationMm10, water.LandEvaporationMm10 + water.MarineEvaporationMm10);
                var fraction = map.Cell(id).Physical!.LandFractionE6 / 1e6;
                Assert.InRange(Math.Abs(water.LandPrecipitationMm10 - fraction * (day.RainMm10 + day.SnowfallMm10)), 0, 0.500001);
                split |= water.MarinePrecipitationMm10 > 0 && water.LandPrecipitationMm10 > 0;
                runoff |= water.RunoffMm10 > 0;
                marine |= fraction == 0 && water.MarineNetMm10 < 0;
            }
        });
        Assert.True(split && runoff && marine);
    }

    [Fact]
    public void SeaIceSpendsFusionEnergyBeforeWarmingWaterAndKeepsSurplusAfterThaw()
    {
        const double capacity = 205_000_000;
        const double threshold = -1.8 * capacity;
        double water = threshold - 334_000 * 100;
        var ice = SeaIce.Partition(ref water, capacity, 0);
        Assert.Equal(threshold, water);
        Assert.Equal(100, ice.MassKgM2);
        water += ice.EnergyJm2 + 334_000 * 40;
        ice = SeaIce.Partition(ref water, capacity, 0);
        Assert.Equal(60, ice.MassKgM2);
        Assert.Equal(threshold, water);
        water += ice.EnergyJm2 + 334_000 * 60 + capacity;
        Assert.Equal(default, SeaIce.Partition(ref water, capacity, 0));
        Assert.Equal(-0.8, water / capacity, 10);
    }

    [Fact]
    public void PartialIceSpreadsFromOpenWaterFreezingButBasalGrowthOnlyThickensFloes()
    {
        const double capacity = 205_000_000;
        var forming = new SeaIce(91.7, 0).WithCoverage(default, 91.7 * 334_000, capacity);
        Assert.Equal(0.2, forming.Coverage, 10);
        var thicker = new SeaIce(183.4, 0).WithCoverage(forming, 0, capacity);
        Assert.Equal(forming.Coverage, thicker.Coverage);
        Assert.Equal(2 * forming.FloeThicknessM, thicker.FloeThicknessM, 10);
        var retreat = new SeaIce(45.85, 0).WithCoverage(thicker, 0, capacity);
        Assert.True(retreat.Coverage < thicker.Coverage && retreat.FloeThicknessM < thicker.FloeThicknessM);
        Assert.Equal(retreat.MassKgM2, 917 * retreat.FloeThicknessM * retreat.Coverage, 9);
        Assert.Equal(0, default(SeaIce).WithCoverage(retreat, 0, capacity).Coverage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CoupledIceGrowsAndMeltsWithContinuousHeatAndReloadsOnlyInItsOwnMode(bool partialCover)
    {
        var profile = Profile();
        var map = EnvironmentMap.ForSeaIceExperiment(profile, partialCover);
        var model = new EnvironmentModel(map, Start, 42, detailedHeat: true);
        var opening = model.Heat(1)!.Value.Ice!.Value;
        Assert.True(partialCover ? opening.Coverage is > 0 and < 1 : opening.Coverage == 1);
        var closing = model.WeatherCells.ToDictionary(id => id, id => model.Heat(id)!.Value.Budget!.Value.ClosingJm2);
        double maximum = 0;
        bool cooling = false, melting = false;
        model.AdvanceTo(Start.AddDays(366), onDay: current =>
        {
            foreach (var id in current.WeatherCells)
            {
                var heat = current.Heat(id)!.Value;
                var budget = heat.Budget!.Value;
                Assert.Equal(closing[id], budget.OpeningJm2);
                closing[id] = budget.ClosingJm2;
                Assert.InRange(Math.Abs(budget.ResidualJm2), 0, 0.0001);
                if (id == 1 && current.LastSettledDate == Start.AddDays(1))
                    Assert.Equal(0.4 * opening.Coverage + 0.06 * (1 - opening.Coverage), budget.Albedo, 10);
                if (heat.Ice is not { } ice) continue;
                Assert.True(heat.WaterC10 >= -18);
                if (ice.MassKgM2 > 0) Assert.Equal(-18, heat.WaterC10);
                if (id != 1) continue;
                cooling |= ice.ColdJm2 > 0 && heat.SurfaceC10 < heat.WaterC10;
                melting |= ice.MassKgM2 < maximum;
                maximum = Math.Max(maximum, ice.MassKgM2);
            }
        });
        Assert.True(cooling && melting);
        var resumed = WorldEditorTests.Reload(map, Start, 31);
        Assert.True(resumed.Heat(1)!.Value.Ice!.Value.ColdJm2 > 0);
        resumed.AdvanceTo(model.LastSettledDate);
        foreach (var id in map.WeatherCells)
        {
            Assert.Equal(model.Weather(id), resumed.Weather(id));
            Assert.Equal(model.Heat(id)!.Value.Ice, resumed.Heat(id)!.Value.Ice);
        }
        var snapshot = EnvironmentSnapshot.Capture(resumed);
        Assert.Throws<InvalidDataException>(() => new EnvironmentModel(new(profile), Start, 42, snapshot));
        var other = EnvironmentMap.ForSeaIceExperiment(profile, !partialCover);
        Assert.Throws<InvalidDataException>(() => new EnvironmentModel(other, Start, 42, snapshot));
        if (partialCover)
        {
            var ice = snapshot.Bodies[0].Heat!.Ice!;
            ice[0] = ice[0] with { Concentration = 1.1 };
            Assert.Throws<InvalidDataException>(() => new EnvironmentModel(map, Start, 42, snapshot));
        }
        snapshot.Bodies[0].Heat!.Ice![0] = new(-1, 0);
        Assert.Throws<InvalidDataException>(() => new EnvironmentModel(map, Start, 42, snapshot));
    }

    [Fact]
    public void TurbulentExchangeTransfersSensibleHeatEvenAtRest()
    {
        // Initial thermal departures vanish, but adjacent latitudes have different temperatures.
        var profile = Profile();
        var model = new EnvironmentModel(new(profile), Start, 42, detailedHeat: true);
        var cold = model.Heat(1)!.Value;
        Assert.Equal((0, 0), (cold.Air.EastMs10, cold.Air.NorthMs10));
        Assert.True(cold.Budget!.Value.TransportJm2 > 0);
        var blocked = profile with
        {
            Crossings = [.. profile.Cells.Single(c => c.CellId == 1).Neighbors.Select(n =>
                new AirCrossing(1, n.CellId, 100, 0) { CrestM = 0 })],
        };
        var isolated = new EnvironmentModel(new(blocked), Start, 42, detailedHeat: true);
        Assert.Equal(0, isolated.Heat(1)!.Value.Budget!.Value.TransportJm2);
    }

    private static void SetOceanPulse(WeatherSnapshot body, int pulse, int backgroundShift = 0)
    {
        var heat = body.Heat!;
        var opening = body.Cells[0].Day;
        var store = heat.Stores[0];
        var report = heat.Reports[0];
        for (int i = 0; i < body.Cells.Length; i++)
        {
            int delta = backgroundShift + (i == 0 ? pulse : 0);
            int temperature = opening.TemperatureC10 + 10 * delta;
            int precipitation = opening.RainMm10 + opening.SnowfallMm10;
            var day = opening with { TemperatureC10 = temperature, RainMm10 = temperature > 0 ? precipitation : 0,
                SnowfallMm10 = temperature <= 0 ? precipitation : 0 };
            body.Cells[i] = body.Cells[i] with { Day = day };
            heat.Stores[i] = store with { Air = store.Air + delta * 10_000_000 };
            heat.Reports[i] = report with
            {
                OpeningJm2 = report.OpeningJm2 + delta * 10_000_000,
                ClosingJm2 = report.ClosingJm2 + delta * 10_000_000,
            };
            heat.Water[i] = heat.Water[0];
        }
    }

    private static EnvironmentProfile OceanRing()
    {
        // A ring with realistic band area and one warm, moist column. Daily
        // pressure is not a source of heat or vapour for the second neighbour.
        const int columns = 192;
        uint Id(int i) => (uint)((i + columns) % columns + 1);
        return Profile() with
        {
            GridColumns = columns, Crossings = [], Stations = [],
            Cells = [.. Enumerable.Range(0, columns).Select(i => new ClimateCell(Id(i), 0, "Sea",
                2_656_585_791_197, null, 0, -180000000 + i * 1875000, ThermalSurface.Ocean, [],
                [new(Id(i - 1), 1), new(Id(i + 1), 1)]) { Physical = new(0, "ocean") })],
        };
    }

    [Fact]
    public void FourHourTransportCarriesHeatAndVapourPastTheFirstNeighbourInOneDay()
    {
        var profile = OceanRing();
        (double Heat, int Water, int Passes, double Sun, StreamPosition Random) Run(EnvironmentMap map)
        {
            var saved = EnvironmentSnapshot.Capture(new EnvironmentModel(map, Start, 42, detailedHeat: true));
            var body = saved.Bodies.Single();
            Array.Fill(body.Wind!, new WindVelocity(40, 0));
            Array.Clear(body.VapourMm10!);
            Array.Clear(body.VapourRemainder!);
            body.VapourMm10![0] = 400;
            SetOceanPulse(body, 5);
            var model = new EnvironmentModel(map, Start, 42, saved, detailedHeat: true);
            model.EnableMoistureTracking();
            model.AdvanceTo(Start.AddDays(1));
            var budget = model.Heat(3)!.Value.Budget!.Value;
            return (budget.TransportJm2, model.PhysicsBudget(3).PressureMixMm10, model.TransportPasses,
                budget.AbsorbedWm2, EnvironmentSnapshot.Capture(model).Bodies.Single().Local);
        }
        var daily = Run(EnvironmentMap.ForFaceExperiment(profile));
        var faster = Run(EnvironmentMap.ForFourHourExperiment(profile));
        var saturated = Run(EnvironmentMap.ForSaturationExperiment(profile));
        Assert.Equal(0, daily.Heat);
        Assert.Equal(0, daily.Water);
        Assert.True(faster.Heat > 0 && faster.Water > 0);
        Assert.True(faster.Passes > 6);
        Assert.Equal(daily.Sun, faster.Sun);
        Assert.Equal(daily.Random, faster.Random);
        Assert.Equal(faster.Sun, saturated.Sun);
        Assert.Equal(faster.Random, saturated.Random);
    }

    [Fact]
    public void UniformUnsaturatedAirStaysUniformAcrossConvergingFaces()
    {
        var map = EnvironmentMap.ForSaturationExperiment(OceanRing());
        var saved = EnvironmentSnapshot.Capture(new EnvironmentModel(map, Start, 42, detailedHeat: true));
        var body = saved.Bodies.Single();
        SetOceanPulse(body, 0);
        Array.Fill(body.VapourMm10!, 100);
        Array.Clear(body.VapourRemainder!);
        Array.Clear(body.Wind!);
        body.Wind![0] = new WindVelocity(40, 0);
        var model = new EnvironmentModel(map, Start, 42, saved, detailedHeat: true);
        var trace = model.TrackMoistureIntervals(2);
        var upwind = model.TrackMoistureIntervals(192);
        model.AdvanceTo(Start.AddDays(1));
        Assert.True(trace.Span[^1].ConvergencePermille > 0);
        Assert.True(trace.Span[0].LowLevelMm10 > 0);
        Assert.True(upwind.Span[0].ReturnMm10 > 0);
        Assert.Equal(trace.Span[0].LowLevelMm10, upwind.Span[0].ReturnMm10, 8);
        Assert.All(trace.ToArray(), row => Assert.Equal(0d, row.LowLevelMm10 + row.ReturnMm10 + row.MixingMm10, 8));
        Assert.All(trace.ToArray(), row => Assert.Equal(100d, row.AvailableMm10, 8));
    }

    [Fact]
    public void WarmPulseCannotCarryCondensableExcessThroughColdAir()
    {
        var map = EnvironmentMap.ForSaturationExperiment(OceanRing());
        var saved = EnvironmentSnapshot.Capture(new EnvironmentModel(map, Start, 42, detailedHeat: true));
        var body = saved.Bodies.Single();
        Array.Fill(body.Wind!, new WindVelocity(40, 0));
        Array.Clear(body.VapourMm10!);
        Array.Clear(body.VapourRemainder!);
        body.VapourMm10![0] = 500;
        SetOceanPulse(body, 40, backgroundShift: -40);
        var model = new EnvironmentModel(map, Start, 42, saved, detailedHeat: true);
        var trace = model.TrackMoistureIntervals(2);
        model.EnableMoistureTracking();
        model.AdvanceTo(Start.AddDays(1));
        var rows = trace.ToArray();
        Assert.True(rows[0].OpeningAirC10 < 0 && rows[0].AirC10 > rows[0].OpeningAirC10);
        Assert.True(model.PhysicsBudget(3).PressureMixMm10 > 0);
        Assert.True(model.PhysicsBudget(3).PressureMixMm10 > model.PhysicsBudget(191).PressureMixMm10);
        Assert.Equal(0, rows.Sum(r => r.ExcessExportMm10));
        Assert.True(rows[0].SaturationMm10 >= 1);
        Assert.Equal(0, model.PhysicsBudget(2).UpliftMm10);
        var day = model.Weather(2);
        int precipitation = day.RainMm10 + day.SnowfallMm10;
        Assert.True(precipitation >= (int)rows[^1].SaturationMm10);
        Assert.Equal(precipitation * 250_000d, model.Heat(2)!.Value.Budget!.Value.CondensationJm2);
    }

    [Fact]
    public void MoistAscentReservesCondensateOnlyOnTheWetWindwardSide()
    {
        static double Lift(bool moist, int vapour, int block, int wind, uint cell)
        {
            var profile = OceanRing() with { Crossings = [new AirCrossing(1, 2, block, 0) { CrestM = 2500 }] };
            var map = moist ? EnvironmentMap.ForMoistAscentExperiment(profile) : EnvironmentMap.ForSaturationExperiment(profile);
            var saved = EnvironmentSnapshot.Capture(new EnvironmentModel(map, Start, 42, detailedHeat: true));
            var body = saved.Bodies.Single();
            SetOceanPulse(body, 0);
            Array.Fill(body.Wind!, new WindVelocity(wind, 0));
            Array.Fill(body.VapourMm10!, vapour);
            Array.Clear(body.VapourRemainder!);
            var model = new EnvironmentModel(map, Start, 42, saved, detailedHeat: true);
            var rows = model.TrackMoistureIntervals(cell);
            model.AdvanceTo(Start.AddDays(1));
            return rows.Span[0].RidgeMm10;
        }
        double windward = Lift(true, 400, 0, 40, 1);
        Assert.True(windward > Lift(false, 400, 0, 40, 1));
        Assert.Equal(windward, Lift(true, 400, 0, -40, 2), 7);
        Assert.Equal(0, Lift(true, 400, 0, 40, 2));
        Assert.Equal(0, Lift(true, 1, 0, 40, 1));
        Assert.Equal(0, Lift(true, 400, 100, 40, 1));
    }

    [Fact]
    public void MoistAscentConservesHeatAndWaterAcrossUnequalAreas() =>
        CheckTransfers(EnvironmentMap.ForMoistAscentExperiment(Profile()));

    [Fact]
    public void SaturationConservesHeatAndWaterAcrossUnequalAreas() =>
        CheckTransfers(EnvironmentMap.ForSaturationExperiment(Profile()));

    [Fact]
    public void FourHourTransportConservesHeatAndWaterAcrossUnequalAreas() =>
        CheckTransfers(EnvironmentMap.ForFourHourExperiment(Profile()));

    [Theory]
    [InlineData(null, false)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(null, true)]
    public void WindExchangesHeatAndWaterAcrossUnequalAreasWithoutCreatingEither(bool? movingPressure, bool faces)
    {
        var map = faces ? EnvironmentMap.ForFaceExperiment(Profile()) :
            movingPressure is bool moving ? EnvironmentMap.ForAirExperiment(Profile(), moving) : new EnvironmentMap(Profile());
        CheckTransfers(map);
    }

    private static void CheckTransfers(EnvironmentMap map)
    {
        var model = new EnvironmentModel(map, Start, 42, detailedHeat: true);
        var opening = EnvironmentSnapshot.Capture(model).Bodies.Single();
        Int128 Volume(WeatherSnapshot state)
        {
            Int128 total = 0;
            for (int i = 0; i < state.Cells.Length; i++)
                total += (Int128)state.VapourMm10![i] * map.Cell(state.Cells[i].CellId).AreaM2 + state.VapourRemainder![i];
            return total;
        }
        var expected = Volume(opening);
        double gross = 0;
        model.AdvanceTo(Start.AddDays(60), onDay: current =>
        {
            double net = 0, area = 0;
            foreach (var id in map.WeatherCells)
            {
                var cellArea = map.Cell(id).AreaM2;
                var day = current.Weather(id);
                expected += (Int128)cellArea * (day.EvaporationMm10 - day.RainMm10 - day.SnowfallMm10);
                double transfer = current.Heat(id)!.Value.Budget!.Value.TransportJm2 * cellArea;
                gross += Math.Abs(transfer);
                net += transfer;
                area += cellArea;
            }
            Assert.InRange(Math.Abs(net / area), 0, 1e-7);
        });
        var closing = EnvironmentSnapshot.Capture(model).Bodies.Single();
        Assert.True(gross > 0);
        Assert.Contains(closing.VapourRemainder!, r => r != 0);
        Assert.Equal(expected, Volume(closing));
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
        Assert.Equal(0, Budget(1).SurfaceReflectedWm2);
        Assert.True(Budget(1).OutgoingWm2 > 0);
        Assert.True(Budget(265).IncidentWm2 > 0);
        Assert.True(Budget(265).SurfaceReflectedWm2 > 0);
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
        var wind = EnvironmentSnapshot.Capture(model).Bodies[0].Wind!;
        Assert.Contains(wind, v => v.East != 0 || v.North != 0);
        Assert.Equal(wind, EnvironmentSnapshot.Capture(restored).Bodies[0].Wind);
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
        Assert.Equal(model.Heat(85)!.Value.Budget!.Value.TransportJm2 / 86400,
            summary.Stations.Single(s => s.CellId == 85).Heat!.TransportWm2);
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
