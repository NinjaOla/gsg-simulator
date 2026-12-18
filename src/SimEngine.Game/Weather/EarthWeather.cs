using System.Collections.Immutable;
using SimEngine.Random;

namespace SimEngine.Game.Weather;

public readonly record struct MonthlyNormal(int TemperatureC10, int PrecipitationMm10);

public sealed record WeatherRegion(
    string Name,
    ImmutableArray<MonthlyNormal> Months,
    int UpwindIndex = -1,
    int RidgeBlockPercent = 0,
    int AtlanticExposurePercent = 0,
    bool Monsoon = false,
    bool LouisianaCoast = false,
    int LongitudeE6 = 0,
    int LatitudeE6 = 0,
    ThermalSurface Surface = ThermalSurface.Grassland);

public readonly record struct WeatherDay(
    int TemperatureC10,
    int AnomalyC10,
    int RainMm10,
    int SnowfallMm10,
    int SnowpackMm10,
    int SoilMm10,
    int RunoffMm10,
    int EvaporationMm10,
    int DrySoilDays,
    int ExtremeDays,
    bool HurricaneExposure)
{
    public bool Wet => RainMm10 + SnowfallMm10 > 0;
    public bool Snowstorm => SnowfallMm10 >= 100;
    public bool Drought => DrySoilDays >= 14;
    public bool FloodRisk => RunoffMm10 >= 200;
    public bool Heatwave => ExtremeDays >= 3;
    public bool ColdSnap => ExtremeDays <= -3;
}

/// <summary>One current-day update per call. See docs/world-weather-model.md for units and assumptions.</summary>
public sealed class EarthWeather
{
    private readonly ImmutableArray<WeatherRegion> _regions;
    private readonly Xoshiro256StarStar _local;
    private readonly IDeterministicRandom _regional;
    private readonly IDeterministicRandom _gulf;
    private WeatherDay[] _today;
    private WeatherDay[] _next;
    private int _upstreamC100;
    private int _monsoonPulse;
    private bool _nearLouisiana;

    public EarthWeather(ImmutableArray<WeatherRegion> regions, DateOnly start, ulong seed)
    {
        if (regions.IsDefaultOrEmpty)
        {
            throw new ArgumentException("Weather needs at least one region.", nameof(regions));
        }

        foreach (var region in regions)
        {
            if (region.Months.IsDefaultOrEmpty || region.Months.Length != 12 ||
                region.Months.Any(m => m.PrecipitationMm10 is < 0 or > 100_000 ||
                    m.TemperatureC10 is < -1_000 or > 600) ||
                region.LongitudeE6 is < -180_000_000 or > 180_000_000 || region.LatitudeE6 is < -90_000_000 or > 90_000_000 ||
                region.UpwindIndex < -1 || region.UpwindIndex >= regions.Length ||
                region.RidgeBlockPercent is < 0 or > 100 || region.AtlanticExposurePercent is < 0 or > 100)
            {
                throw new ArgumentException($"Invalid weather profile for {region.Name}.", nameof(regions));
            }
        }

        _regions = regions;
        _local = new Xoshiro256StarStar(seed);
        _regional = _local.Fork(1);
        _gulf = _local.Fork(2);
        NextDate = start;
        _today = new WeatherDay[regions.Length];
        _next = new WeatherDay[regions.Length];
        Array.Fill(_today, new WeatherDay { SoilMm10 = 750 });
    }

    public DateOnly NextDate { get; private set; }
    public int NorthAtlanticC100 { get; private set; }
    public int GulfHurricaneDay { get; private set; }

    /// <summary>The returned buffer is borrowed; copy any history before further steps.</summary>
    public ReadOnlySpan<WeatherDay> Step()
    {
        var date = NextDate;
        NextDate = date.AddDays(1);
        var month = date.Month - 1;
        var days = DateTime.DaysInMonth(date.Year, date.Month);
        var offset = 2 * date.Day - days - 1;
        var adjacent = (month + (offset < 0 ? 11 : 1)) % 12;
        UpdateRegionalPatterns(month, days);

        for (var i = 0; i < _regions.Length; i++)
        {
            var region = _regions[i];
            var normal = region.Months[month];
            ref readonly var prior = ref _today[i];
            var transfer = region.UpwindIndex < 0 ? 0 :
                _today[region.UpwindIndex].AnomalyC10 * (100 - region.RidgeBlockPercent) / 100;
            var noise = region.Monsoon ? 12 : 35;
            var anomaly = (70 * prior.AnomalyC10 + 15 * transfer) / 100 + _local.NextInt32(-noise, noise + 1);
            var seasonal = normal.TemperatureC10 +
                (region.Months[adjacent].TemperatureC10 - normal.TemperatureC10) * Math.Abs(offset) / (2 * days);
            var temperature = seasonal + anomaly + NorthAtlanticC100 * region.AtlanticExposurePercent / 1_000;
            var precipitation = Precipitation(region, month, days, prior.Wet);
            var exposed = region.LouisianaCoast && _nearLouisiana;
            if (exposed)
            {
                precipitation = Math.Max(precipitation, 300);
            }

            _next[i] = SettleWater(in prior, temperature, anomaly, precipitation, exposed, region.Monsoon ? 20 : 50);
        }

        (_today, _next) = (_next, _today);
        return _today;
    }

    private void UpdateRegionalPatterns(int month, int days)
    {
        // Transport deviations only: the mean maritime influence is already in the normals.
        NorthAtlanticC100 += (_upstreamC100 - NorthAtlanticC100) / 30;
        _upstreamC100 = 98 * _upstreamC100 / 100 + _regional.NextInt32(-30, 31);
        _monsoonPulse = Math.Clamp(4 * _monsoonPulse / 5 + _regional.NextInt32(-80, 81), -200, 200);

        // HURDAT2, 1991-2020: first hurricane encounter per storm in the Gulf box.
        ReadOnlySpan<int> encounters = [0, 0, 0, 0, 0, 1, 7, 7, 10, 6, 1, 0];
        if (GulfHurricaneDay == 0)
        {
            if (_gulf.NextInt32(0, 30 * days) < encounters[month])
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

    private int Precipitation(WeatherRegion region, int month, int days, bool wasWet)
    {
        // Per thousand. Persistence clusters wet days without adding a second seasonal multiplier.
        static int WetRate(int total, int days) => total == 0 ? 0 : Math.Clamp(total * 1_000 / (124 * days), 10, 800);
        var total = region.Months[month].PrecipitationMm10;
        var baseline = WetRate(total, days);
        var chance = (7 * baseline + (wasWet ? 3_000 : 0)) / 10;
        var pulse = region.Monsoon ? _monsoonPulse : 0;
        if (region.UpwindIndex >= 0)
        {
            var upwind = _regions[region.UpwindIndex].Months[month];
            var excess = (_today[region.UpwindIndex].Wet ? 1_000 : 0) - WetRate(upwind.PrecipitationMm10, days);
            pulse += excess * (100 - region.RidgeBlockPercent) / 400;
        }

        chance += pulse * Math.Min(baseline, 1_000 - baseline) / 1_000;
        // Fixed draw count keeps a change in one cell's rain from shifting unrelated cells' weather.
        var roll = _local.NextInt32(0, 1_000);
        var intensity = _local.NextInt32(250, 1_751);
        if (roll >= chance || total == 0)
        {
            return 0;
        }

        return Math.Max(1, total * intensity / (days * baseline));
    }

    internal static WeatherDay SettleWater(in WeatherDay prior, int temperature, int anomaly, int precipitation,
        bool exposed, int extremeThreshold)
    {
        var snow = temperature <= 0 ? precipitation : 0;
        var rain = precipitation - snow;
        var melt = Math.Min(prior.SnowpackMm10, 2 * Math.Max(0, temperature));
        var available = prior.SoilMm10 + rain + melt;
        var evaporation = Math.Min(available, Math.Max(0, 10 + temperature / 10));
        var remaining = available - evaporation;
        var soil = Math.Min(1_500, remaining);
        var extremes = anomaly >= extremeThreshold ? Math.Max(0, prior.ExtremeDays) + 1 :
            anomaly <= -extremeThreshold ? Math.Min(0, prior.ExtremeDays) - 1 : 0;
        return new WeatherDay(temperature, anomaly, rain, snow, checked(prior.SnowpackMm10 + snow - melt),
            soil, remaining - soil, evaporation, soil < 300 ? prior.DrySoilDays + 1 : 0, extremes, exposed);
    }
}
