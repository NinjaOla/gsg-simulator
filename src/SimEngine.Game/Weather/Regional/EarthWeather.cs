using System.Collections.Immutable;
using WeatherSim;

namespace SimEngine.Game.Weather;

/// <summary>Monthly climate normals with seeded daily departures and regional persistence.</summary>
public sealed class EarthWeather : WeatherEngine
{
    private readonly bool _hasGulf;
    private readonly int _yearDays;
    private int _upstreamC100;
    private int _monsoonPulse;
    private bool _nearLouisiana;
    public int NorthAtlanticC100 { get; private set; }

    public EarthWeather(ImmutableArray<WeatherRegion> regions, DateOnly start, ulong seed, bool hasGulf = true,
        int yearDays = YearPart.Earth) : base(regions, start, seed, planetary: false) => (_hasGulf, _yearDays) = (hasGulf, yearDays);

    internal override WeatherSnapshot Capture(BodyMap body) => base.Capture(body) with
    {
        Upstream = _upstreamC100, Atlantic = NorthAtlanticC100, Pulse = _monsoonPulse, Near = _nearLouisiana,
    };

    internal override void Restore(BodyMap body, WeatherSnapshot saved, DateOnly date)
    {
        if (saved.VapourMm10 != null || saved.VapourRemainder != null || saved.Heat != null ||
            saved.Wind != null || saved.AdvectedPressurePa != null)
            throw new InvalidDataException("Physics state cannot be loaded by the climate baseline.");
        base.Restore(body, saved, date);
        _upstreamC100 = saved.Upstream;
        NorthAtlanticC100 = saved.Atlantic;
        _monsoonPulse = saved.Pulse;
        _nearLouisiana = saved.Near;
    }

    private protected override void CalculateDay(DateOnly date, WeatherFactors global, ReadOnlySpan<WeatherFactors> local, long riskE6)
    {
        var (month, day, days) = YearPart.Of(date, _yearDays);
        var offset = 2 * day - days - 1;
        // Rain and hurricanes are given per month. With another year they stay as frequent, and are not spread thin or squeezed together.
        var monthDays = _yearDays == YearPart.Earth ? days : 30;
        var adjacent = (month + (offset < 0 ? 11 : 1)) % 12;
        UpdateRegionalPatterns(month, monthDays, riskE6);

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
            var maritime = NorthAtlanticC100 * region.AtlanticExposurePercent / 1_000;
            var temperature = seasonal + anomaly + maritime;
            if (factors.ShiftMC != 0)
                temperature = WeatherFactors.Round(temperature * 100 + factors.ShiftMC, 100);
            var precipitation = Precipitation(region, month, monthDays, prior.Wet, in factors, seasonal, maritime, out _observations[i]);
            var exposed = IsExposed(region, GulfHurricaneDay, _nearLouisiana);
            if (exposed)
            {
                // Moisture capacity proxy for storm rain, not a change in encounter frequency.
                var moistureE6 = Climate.One + 70 * Math.Clamp(factors.ShiftMC, -5_000, 5_000);
                precipitation = Math.Max(precipitation, WeatherFactors.Adjust(300, moistureE6));
            }

            _next[i] = region.Surface == ThermalSurface.Ocean
                ? new WeatherDay(temperature, anomaly, temperature > 0 ? precipitation : 0,
                    temperature <= 0 ? precipitation : 0, 0, 0, 0, 0, 0, 0, exposed)
                : SettleWater(in prior, temperature, anomaly, precipitation, exposed, region.Monsoon ? 20 : 50,
                    factors.EvaporationE6);
        }
    }

    private void UpdateRegionalPatterns(int month, int days, long riskE6)
    {
        // Transport deviations only: the mean maritime influence is already in the normals.
        NorthAtlanticC100 += (_upstreamC100 - NorthAtlanticC100) / 30;
        _upstreamC100 = 98 * _upstreamC100 / 100 + _regional.NextInt32(-30, 31);
        _monsoonPulse = Math.Clamp(4 * _monsoonPulse / 5 + _regional.NextInt32(-80, 81), -200, 200);

        if (!_hasGulf) return;
        // HURDAT2, 1991-2020: first hurricane encounter per storm in the Gulf box.
        ReadOnlySpan<int> encounters = [0, 0, 0, 0, 0, 1, 7, 7, 10, 6, 1, 0];
        if (GulfHurricaneDay == 0)
        {
            var roll = _gulf.NextInt32(0, 30 * days, out var fraction);
            var threshold = encounters[month] * Int128.Max(0, (Int128)Climate.One + riskE6);
            if (roll * Climate.One + ((long)fraction * Climate.One >> 32) < threshold)
            {
                GulfHurricaneDay = 1;
                _nearLouisiana = _gulf.NextInt32(0, 32) < 9;
            }
        }
        else
        {
            var continues = GulfHurricaneDay switch
            {
                1 => _gulf.NextInt32(0, 32) < 18,
                2 => _gulf.NextInt32(0, 18) < 6,
                _ => false,
            };
            GulfHurricaneDay = continues ? GulfHurricaneDay + 1 : 0;
            _nearLouisiana &= continues;
        }
    }

    private int Precipitation(WeatherRegion region, int month, int days, bool wasWet, in WeatherFactors factors,
        int seasonal, int maritime, out WeatherObservation observation)
    {
        // Per thousand. Persistence clusters wet days without adding a second seasonal multiplier.
        static int WetRate(int total, int days) => total == 0 ? 0 : Math.Clamp(total * 1_000 / (124 * days), 10, 800);
        var total = region.Months[month].PrecipitationMm10;
        var baseline = WetRate(total, days);
        // Longer active/break spells in the local monsoon season, not a second rainfall multiplier.
        var persistence = region.Monsoon ? 300 + baseline / 4 : 300;
        var chance = ((1_000 - persistence) * baseline + (wasWet ? persistence * 1_000 : 0)) / 1_000;
        var pulse = region.Monsoon ? _monsoonPulse : 0;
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
        observation = new(seasonal, maritime, chance * 1_000, chanceE6, rollE6);
        if (rollE6 >= chanceE6)
        {
            return 0;
        }

        var amount = total == 0 ? region.NewWetDayMm10 * intensity / 1_000 : total * intensity / (days * baseline);
        return WeatherFactors.Adjust(Math.Max(1, amount), factors.IntensityE6);
    }
}
