using System.Collections.Immutable;
using WeatherSim;

namespace SimEngine.Game.Weather;

/// <summary>Monthly climate normals with seeded daily departures and regional persistence.</summary>
public sealed class EarthWeather : WeatherEngine
{
    private readonly int _yearDays;

    public EarthWeather(ImmutableArray<WeatherRegion> regions, DateOnly start, ulong seed, int yearDays = YearPart.Earth)
        : base(regions, start, seed, planetary: false) => _yearDays = yearDays;

    internal override void Restore(BodyMap body, WeatherSnapshot saved, DateOnly date)
    {
        if (saved.VapourMm10 != null || saved.VapourRemainder != null || saved.Heat != null ||
            saved.Wind != null || saved.AdvectedPressurePa != null)
            throw new InvalidDataException("Physics state cannot be loaded by the climate baseline.");
        base.Restore(body, saved, date);
    }

    private protected override void CalculateDay(DateOnly date, WeatherFactors global, ReadOnlySpan<WeatherFactors> local)
    {
        var (month, day, days) = YearPart.Of(date, _yearDays);
        var offset = 2 * day - days - 1;
        // Rain is given per month. With another year it stays as frequent, and is not spread thin or squeezed together.
        var monthDays = _yearDays == YearPart.Earth ? days : 30;
        var adjacent = (month + (offset < 0 ? 11 : 1)) % 12;

        for (var i = 0; i < _regions.Length; i++)
        {
            var region = _regions[i];
            ref readonly var factors = ref (local.IsEmpty ? ref global : ref local[i]);
            var normal = region.Months[month];
            ref readonly var prior = ref _today[i];
            var transfer = region.UpwindIndex < 0 ? 0 :
                _today[region.UpwindIndex].AnomalyC10 * (100 - region.RidgeBlockPercent) / 100;
            var noise = region.Monsoon || region.Surface == ThermalSurface.Ocean ? 12 : 35;
            var innovation = WeatherFactors.Adjust(_local.NextInt32(-noise, noise + 1), factors.VariabilityE6);
            var anomaly = (70 * prior.AnomalyC10 + 15 * transfer) / 100 + innovation;
            var seasonal = normal.TemperatureC10 +
                (region.Months[adjacent].TemperatureC10 - normal.TemperatureC10) * Math.Abs(offset) / (2 * days);
            var temperature = seasonal + anomaly;
            if (factors.ShiftMC != 0)
                temperature = WeatherFactors.Round(temperature * 100 + factors.ShiftMC, 100);
            var precipitation = Precipitation(region, month, monthDays, prior.Wet, in factors, seasonal, out _observations[i]);
            var exposed = factors.StormRainMm10 > 0;
            if (exposed)
            {
                // Moisture capacity proxy for storm rain, not a change in encounter frequency.
                var moistureE6 = Climate.One + 70 * Math.Clamp(factors.ShiftMC, -5_000, 5_000);
                precipitation = Math.Max(precipitation, WeatherFactors.Adjust(factors.StormRainMm10, moistureE6));
            }

            _next[i] = region.Surface == ThermalSurface.Ocean
                ? new WeatherDay(temperature, anomaly, temperature > 0 ? precipitation : 0,
                    temperature <= 0 ? precipitation : 0, 0, 0, 0, 0, 0, 0, exposed)
                : SettleWater(in prior, temperature, anomaly, precipitation, exposed, region.Monsoon ? 20 : 50,
                    factors.EvaporationE6);
        }
    }

    private int Precipitation(WeatherRegion region, int month, int days, bool wasWet, in WeatherFactors factors,
        int seasonal, out WeatherObservation observation)
    {
        // Per thousand. Persistence clusters wet days without adding a second seasonal multiplier.
        static int WetRate(int total, int days) => total == 0 ? 0 : Math.Clamp(total * 1_000 / (124 * days), 10, 800);
        var total = region.Months[month].PrecipitationMm10;
        var baseline = WetRate(total, days);
        // Longer active/break spells in the local monsoon season, not a second rainfall multiplier.
        var persistence = region.Monsoon ? 300 + baseline / 4 : 300;
        var chance = ((1_000 - persistence) * baseline + (wasWet ? persistence * 1_000 : 0)) / 1_000;
        var pulse = factors.RainSpellE6 / 1_000;
        if (region.UpwindIndex >= 0)
        {
            var upwind = _regions[region.UpwindIndex].Months[month];
            var excess = (_today[region.UpwindIndex].Wet ? 1_000 : 0) - WetRate(upwind.PrecipitationMm10, days);
            pulse += excess * (100 - region.RidgeBlockPercent) / 400;
        }

        chance += pulse * Math.Min(baseline, 1_000 - baseline) / 1_000;
        // Fixed draw count keeps a change in one cell's rain from shifting unrelated cells' weather.
        var roll = _local.NextInt32(0, 1_000, out var fraction);
        var rollE6 = roll * 1_000 + (int)((long)fraction * 1_000 >> 32);
        var intensity = _local.NextInt32(250, 1_751);
        var chanceE6 = total == 0 && region.NewWetDayMm10 == 0 ? 0 :
            Math.Clamp(chance * 1_000 + factors.ChancePointsE6, 0, Climate.One);
        observation = new(seasonal, chance * 1_000, chanceE6, rollE6);
        if (rollE6 >= chanceE6)
        {
            return 0;
        }

        var amount = total == 0 ? region.NewWetDayMm10 * intensity / 1_000 : total * intensity / (days * baseline);
        return WeatherFactors.Adjust(Math.Max(1, amount), factors.IntensityE6);
    }
}
