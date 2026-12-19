using SimEngine.Game.Weather;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class EarthWeatherTests
{
    [Fact]
    public void SameInstantUsesUtcAndPutsOppositeLongitudesInDayAndNight()
    {
        var instant = new DateTimeOffset(2024, 3, 21, 12, 0, 0, TimeSpan.Zero);
        var noon = new EarthTemperature(instant, TimeSpan.FromHours(1));
        Assert.Equal(noon, new EarthTemperature(instant.ToOffset(TimeSpan.FromHours(13)), TimeSpan.FromHours(1)));

        var equator = noon.AtLatitude(0);
        var greenwich = equator.Sample(0, ThermalSurface.Grassland);
        var opposite = equator.Sample(180, ThermalSurface.Grassland);
        Assert.True(greenwich.SunlightE3 > 990);
        Assert.Equal(0, opposite.SunlightE3);
        Assert.True(greenwich.OffsetC10 > 0);
        Assert.Equal(-greenwich.OffsetC10, opposite.OffsetC10);
        Assert.Equal(opposite, equator.Sample(-180, ThermalSurface.Grassland));

        var morning = new EarthTemperature(instant.AddHours(-6), TimeSpan.FromHours(1));
        Assert.Equal(greenwich, morning.AtLatitude(0).Sample(90, ThermalSurface.Grassland));
    }

    [Fact]
    public void DailyTicksReturnTheMeanAndHourlySamplingPreservesIt()
    {
        var instant = new DateTimeOffset(2024, 6, 21, 0, 0, 0, TimeSpan.Zero);
        var region = EarthExamples.Regions[2];
        var day = new WeatherDay { TemperatureC10 = 282, SoilMm10 = 500 };
        var daily = new EarthTemperature(instant, TimeSpan.FromDays(1));
        Assert.Null(daily.UtcHour);
        Assert.Equal(daily, new EarthTemperature(instant.AddHours(15), TimeSpan.FromDays(7)));
        Assert.Equal(day.TemperatureC10, daily.TemperatureC10(region, day));

        var total = 0;
        for (var h = 0; h < 24; h++)
        {
            var hourly = new EarthTemperature(instant.AddHours(h), TimeSpan.FromHours(1));
            total += hourly.TemperatureC10(region, day);
        }
        Assert.Equal(24 * day.TemperatureC10, total);
    }

    [Fact]
    public void AfternoonHeatingLagsNoonAndIsDampedByWaterAndWetWeather()
    {
        var instant = new DateTimeOffset(2024, 3, 21, 12, 0, 0, TimeSpan.Zero);
        var noon = new EarthTemperature(instant, TimeSpan.FromHours(1)).AtLatitude(0);
        var afternoon = new EarthTemperature(instant.AddHours(3), TimeSpan.FromHours(1)).AtLatitude(0);
        var inland = afternoon.Sample(0, ThermalSurface.Grassland);
        Assert.True(inland.OffsetC10 > noon.Sample(0, ThermalSurface.Grassland).OffsetC10);
        Assert.True(inland.OffsetC10 > afternoon.Sample(0, ThermalSurface.Ocean).OffsetC10);
        Assert.True(inland.OffsetC10 < afternoon.Sample(0, ThermalSurface.Desert).OffsetC10);
        Assert.True(inland.OffsetC10 > afternoon.Sample(0, ThermalSurface.Grassland, wet: true).OffsetC10);
        Assert.True(inland.OffsetC10 > afternoon.Sample(0, ThermalSurface.Grassland, soilMm10: 1_500).OffsetC10);
    }

    [Fact]
    public void ArcticMidnightSunAndPolarNightReverseInDecember()
    {
        var solstice = new DateTimeOffset(2024, 6, 21, 0, 0, 0, TimeSpan.Zero);
        var june = new EarthTemperature(solstice, TimeSpan.FromHours(1));
        var december = new EarthTemperature(solstice.AddMonths(6), TimeSpan.FromHours(1));
        Assert.True(june.AtLatitude(75).Sample(0, ThermalSurface.Ocean).SunlightE3 > 0);
        Assert.True(december.AtLatitude(-75).Sample(0, ThermalSurface.Ocean).SunlightE3 > 0);
        Assert.Equal((0, 0), june.AtLatitude(-75).Sample(180, ThermalSurface.Ocean));
        Assert.Equal((0, 0), december.AtLatitude(75).Sample(180, ThermalSurface.Ocean));
    }

    [Fact]
    public void ReplayAcrossLeapDayConservesWaterAndKeepsUnlinkedCellsIndependent()
    {
        var profiles = EarthExamples.Regions;
        var arid = profiles[0] with { Months = [.. profiles[0].Months.Select(m => m with { PrecipitationMm10 = 0 })] };
        var start = new DateOnly(2024, 1, 1);
        var model = new EarthWeather(profiles, start, 17);
        var replay = new EarthWeather(profiles, start, 17);
        var modified = new EarthWeather(profiles.SetItem(0, arid), start, 17);
        var water = Enumerable.Repeat(750, profiles.Length).ToArray();

        for (var i = 0; i < 366; i++)
        {
            var days = model.Step();
            Assert.True(days.SequenceEqual(replay.Step()));
            Assert.True(days[2..].SequenceEqual(modified.Step()[2..]));
            for (var j = 0; j < days.Length; j++)
            {
                var day = days[j];
                water[j] += day.RainMm10 + day.SnowfallMm10 - day.EvaporationMm10 - day.RunoffMm10;
                Assert.Equal(water[j], day.SoilMm10 + day.SnowpackMm10);
                Assert.InRange(day.SoilMm10, 0, 1_500);
            }
        }

        Assert.Equal(new DateOnly(2025, 1, 1), model.NextDate);
    }

    [Fact]
    public void FrozenPrecipitationWaitsForThawAndDroughtRequiresPersistentDrySoil()
    {
        var day = new WeatherDay { SoilMm10 = 280 };
        for (var i = 0; i < 13; i++)
        {
            day = EarthWeather.SettleWater(day, -20, 0, 0, false, 50);
        }

        Assert.False(day.Drought);
        day = EarthWeather.SettleWater(day, -20, 0, 160, false, 50);
        Assert.True(day.Drought);
        Assert.True(day.Snowstorm);
        Assert.Equal(160, day.SnowpackMm10);
        day = EarthWeather.SettleWater(day, 100, 0, 0, false, 50);
        Assert.False(day.Drought);
        Assert.Equal(0, day.SnowpackMm10);
        Assert.Equal(308, day.SoilMm10);
    }

    [Fact]
    public void RainMapShiftsNorthInSummerAndKeepsStormRainLocal()
    {
        static float Rain(int month) => Enumerable.Range(1, 30).Sum(day =>
            new EarthRainfall(new DateOnly(2024, month, day), 0).Sample(102, 15, ThermalSurface.Forest));

        Assert.True(Rain(7) > 3 * Rain(1));
        var date = new DateOnly(2024, 9, 10);
        var storm = new EarthRainfall(date, 1);
        var quiet = new EarthRainfall(date, 0);
        Assert.True(storm.Sample(-92, 27, ThermalSurface.Ocean) > quiet.Sample(268, 27, ThermalSurface.Ocean) + 30);
        Assert.Equal(quiet.Sample(110, 12, ThermalSurface.Ocean), storm.Sample(110, 12, ThermalSurface.Ocean));
    }

    [Fact]
    public void OpenWaterReceivesStormRainAndSnowWithoutLandStorage()
    {
        var gulf = EarthExamples.Regions[4] with
        {
            Surface = ThermalSurface.Ocean, LatitudeE6 = 26_000_000, LouisianaCoast = false,
        };
        var polar = gulf with
        {
            LatitudeE6 = 85_000_000, Months = [.. Enumerable.Repeat(new MonthlyNormal(-300, 2000), 12)],
        };
        var weather = new EarthWeather([gulf, polar], new DateOnly(2024, 9, 1), 7);
        var days = weather.Step(new Climate(WetChanceE6: 1_000_000, StormRiskE6: 100_000_000));
        Assert.True(days[0].HurricaneExposure);
        Assert.True(days[0].RainMm10 >= 300);
        Assert.False(days[1].HurricaneExposure);
        Assert.True(days[1].SnowfallMm10 > 0);
        foreach (var day in days)
            Assert.Equal((0, 0, 0, 0), (day.SoilMm10, day.RunoffMm10, day.DrySoilDays, day.SnowpackMm10));
    }

    [Fact]
    public void WarmerCoastGetsMoreStormRainWithoutExtraEncounters()
    {
        var start = new DateOnly(1991, 1, 1);
        var control = new EarthWeather(EarthExamples.Regions, start, 91);
        var warm = new EarthWeather(EarthExamples.Regions, start, 91);
        var increased = false;
        while (control.NextDate.Year <= 2020)
        {
            var reference = control.Step()[4];
            var changed = warm.Step(new Climate(MeanTemperatureMC: 2_000))[4];
            Assert.Equal(control.GulfHurricaneDay, warm.GulfHurricaneDay);
            if (reference.HurricaneExposure && changed.RainMm10 > reference.RainMm10)
                increased = true;
        }
        Assert.True(increased);
    }

    [Fact]
    public void RegionalSeasonsAndHurricanesEmergeWithoutAnnualQuotas()
    {
        var weather = new EarthWeather(EarthExamples.Regions, new DateOnly(1991, 1, 1), 91);
        var rain = new long[5, 13];
        var encounters = 0;
        var exposures = 0;
        var snowstorms = 0;
        while (weather.NextDate.Year <= 2020)
        {
            var month = weather.NextDate.Month;
            var days = weather.Step();
            for (var i = 0; i < days.Length; i++)
            {
                rain[i, month] += days[i].RainMm10;
            }

            if (weather.GulfHurricaneDay == 1)
            {
                Assert.InRange(month, 6, 11);
                encounters++;
            }

            if (days[4].HurricaneExposure)
            {
                Assert.InRange(weather.GulfHurricaneDay, 1, 3);
                Assert.True(days[4].RainMm10 >= 300);
                exposures++;
            }

            if (days[1].Snowstorm)
            {
                snowstorms++;
            }
        }

        Assert.InRange(encounters, 10, 60);
        Assert.True(exposures > 0);
        Assert.True(snowstorms > 0);
        Assert.True(rain[2, 9] > 5 * rain[2, 1]);
        Assert.True(rain[3, 12] > 2 * rain[3, 2]);
        Assert.InRange(rain[2, 9] / 300m, 270m, 415m);
    }
}
