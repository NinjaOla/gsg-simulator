using SimEngine.Game.Weather;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class EarthWeatherTests
{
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
