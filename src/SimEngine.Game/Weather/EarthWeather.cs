using System.Collections.Immutable;
using System.Text.Json.Serialization;
using SimEngine.Random;

namespace SimEngine.Game.Weather;

[method: JsonConstructor]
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
    ThermalSurface Surface = ThermalSurface.Grassland,
    int NewWetDayMm10 = 0);

[method: JsonConstructor]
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
    public WeatherHazards Hazards =>
        (Drought ? WeatherHazards.Drought : 0) | (FloodRisk ? WeatherHazards.Flood : 0) |
        (Snowstorm ? WeatherHazards.Snowstorm : 0) | (Heatwave ? WeatherHazards.Heatwave : 0) |
        (ColdSnap ? WeatherHazards.ColdSnap : 0) | (HurricaneExposure ? WeatherHazards.Hurricane : 0);
}

/// <summary>One current-day update per call. See docs/world-weather-model.md for units and assumptions.</summary>
public sealed partial class EarthWeather
{
    private readonly ImmutableArray<WeatherRegion> _regions;
    private readonly Xoshiro256StarStar _local;
    private readonly IDeterministicRandom _regional;
    private readonly Xoshiro256StarStar _gulf;
    private readonly bool _hasGulf;
    private readonly WeatherObservation[] _observations;
    private WeatherDay[] _today;
    private WeatherDay[] _next;
    private int _upstreamC100;
    private int _monsoonPulse;
    private bool _nearLouisiana;

    public EarthWeather(ImmutableArray<WeatherRegion> regions, DateOnly start, ulong seed, bool hasGulf = true)
        : this(regions, start, seed, hasGulf, false) { }

    private EarthWeather(ImmutableArray<WeatherRegion> regions, DateOnly start, ulong seed, bool hasGulf, bool planetary)
    {
        if (regions.IsDefaultOrEmpty)
        {
            throw new ArgumentException("Weather needs at least one region.", nameof(regions));
        }

        foreach (var region in regions)
        {
            if (region.Months.IsDefault || region.Months.Length != 12 && !(planetary && region.Months.IsEmpty) ||
                region.Months.Any(m => m.PrecipitationMm10 is < 0 or > 100_000 ||
                    m.TemperatureC10 is < -1_000 or > 600) ||
                region.LongitudeE6 is < -180_000_000 or > 180_000_000 || region.LatitudeE6 is < -90_000_000 or > 90_000_000 ||
                region.NewWetDayMm10 is < 0 or > 100_000 || !Enum.IsDefined(region.Surface) ||
                region.UpwindIndex < -1 || region.UpwindIndex >= regions.Length ||
                region.RidgeBlockPercent is < 0 or > 100 || region.AtlanticExposurePercent is < 0 or > 100)
            {
                throw new ArgumentException($"Invalid weather profile for {region.Name}.", nameof(regions));
            }
        }

        _regions = regions;
        _hasGulf = hasGulf;
        _local = new Xoshiro256StarStar(seed);
        _regional = _local.Fork(1);
        _gulf = (Xoshiro256StarStar)_local.Fork(2);
        _observations = new WeatherObservation[regions.Length];
        NextDate = start;
        _today = new WeatherDay[regions.Length];
        _next = new WeatherDay[regions.Length];
        Array.Fill(_today, new WeatherDay { SoilMm10 = 750 });
        for (var i = 0; i < regions.Length; i++)
            if (regions[i].Surface == ThermalSurface.Ocean) _today[i] = default;
    }

    public DateOnly NextDate { get; private set; }
    public int NorthAtlanticC100 { get; private set; }
    public int GulfHurricaneDay { get; private set; }
    public ReadOnlySpan<WeatherDay> Today => _today;
    public ReadOnlySpan<WeatherObservation> Observations => _observations;

    internal WeatherSnapshot Capture(BodyMap body) => new(body.Id, _upstreamC100, NorthAtlanticC100, _monsoonPulse,
        GulfHurricaneDay, _nearLouisiana, StreamPosition.Capture(_local), StreamPosition.Capture(_regional),
        StreamPosition.Capture(_gulf), [.. body.Cells.Select((c, i) => new CellSnapshot(c.CellId, _today[i], _observations[i]))])
        {
            VapourMm10 = _vapour == null ? null : [.. _vapour],
            VapourRemainder = _vapour == null ? null : [.. _remainder],
            Heat = Heat?.Capture(),
            Wind = _velocity == null ? null : [.. _velocity],
            AdvectedPressurePa = _advectedPressure?.ToArray(),
        };

    internal void Restore(BodyMap body, WeatherSnapshot saved, DateOnly date)
    {
        if (saved.VapourMm10?.Length != _vapour?.Length || saved.VapourMm10?.Any(v => v is < 0 or > 2000) == true)
            throw new InvalidDataException("Invalid atmospheric moisture or climate model mismatch.");
        saved.VapourMm10?.CopyTo(_vapour!, 0);
        if (saved.VapourRemainder is { } remainder)
        {
            if (_vapour == null || remainder.Length != _area.Length)
                throw new InvalidDataException("Invalid atmospheric remainder length.");
            for (var i = 0; i < remainder.Length; i++)
            {
                if (remainder[i] < 0 || remainder[i] >= _area[i])
                    throw new InvalidDataException("Invalid atmospheric remainder.");
            }
            remainder.CopyTo(_remainder, 0);
        }
        else if (!body.Materials.IsEmpty) throw new InvalidDataException("Missing atmospheric remainders.");
        else Array.Clear(_remainder);
        if (saved.BodyId != body.Id || saved.Cells.Length != _today.Length || saved.Episode is < 0 or > 3 ||
            (saved.Near && saved.Episode == 0) || saved.Pulse is < -200 or > 200 ||
            saved.Upstream is < -1500 or > 1500 || saved.Atlantic is < -1500 or > 1500)
            throw new InvalidDataException("Invalid regional weather state.");
        for (var i = 0; i < _today.Length; i++)
        {
            var (id, day, observation) = saved.Cells[i];
            var soilLimit = _vapour == null ? 1500 : SoilLimit(i);
            if (!body.Materials.IsEmpty && (saved.Episode != 0 || observation.NormalC10 !=
                (_regions[i].Months.IsEmpty ? null : _regions[i].Months[date.Month - 1].TemperatureC10)))
                throw new InvalidDataException($"Invalid planetary observation {id}.");
            if (id != body.Cells[i].CellId || day.SoilMm10 < 0 || day.SoilMm10 > soilLimit || day.RainMm10 < 0 ||
                day.SnowfallMm10 < 0 || (_regions[i].Surface == ThermalSurface.Ocean
                    ? day.SnowpackMm10 != 0 || day.SoilMm10 != 0 || day.RunoffMm10 != 0 || day.DrySoilDays != 0
                    : day.SnowpackMm10 < (Heat == null ? day.SnowfallMm10 : 0)) ||
                (day.TemperatureC10 <= 0 ? day.RainMm10 != 0 : day.SnowfallMm10 != 0) ||
                (Heat == null && day.TemperatureC10 is < -2500 or > 2500) || day.AnomalyC10 is < -700 or > 700 ||
                day.RunoffMm10 < 0 || day.EvaporationMm10 < 0 || day.DrySoilDays < 0 ||
                day.HurricaneExposure != IsExposed(_regions[i], saved.Episode, saved.Near) ||
                observation.WetChanceE6 is < 0 or > Climate.One || observation.RollE6 is < 0 or >= Climate.One)
                throw new InvalidDataException($"Invalid saved weather cell {id}.");
            _today[i] = day;
            _observations[i] = observation;
        }
        if ((saved.Heat == null) != (Heat == null)) throw new InvalidDataException("Heat solver mismatch.");
        if (saved.Wind?.Length != _velocity?.Length || saved.Wind?.Any(v =>
            !double.IsFinite(v.East) || !double.IsFinite(v.North) || Math.Abs(v.East) > 400000 || Math.Abs(v.North) > 400000) == true)
            throw new InvalidDataException("Invalid planetary wind state.");
        saved.Wind?.CopyTo(_velocity!, 0);
        if (saved.AdvectedPressurePa?.Length != _advectedPressure?.Length ||
            saved.AdvectedPressurePa?.Any(p => !double.IsFinite(p) || Math.Abs(p) > 3500.000001) == true)
            throw new InvalidDataException("Invalid advected pressure state.");
        saved.AdvectedPressurePa?.CopyTo(_advectedPressure!, 0);
        Heat?.Restore(saved.Heat!, saved.Cells);
        NextDate = date.AddDays(1);
        _upstreamC100 = saved.Upstream;
        NorthAtlanticC100 = saved.Atlantic;
        _monsoonPulse = saved.Pulse;
        GulfHurricaneDay = saved.Episode;
        _nearLouisiana = saved.Near;
        saved.Local.Restore(_local);
        saved.Regional.Restore(_regional);
        saved.Gulf.Restore(_gulf);
    }

    /// <summary>The returned buffer is borrowed; copy any history before further steps.</summary>
    public ReadOnlySpan<WeatherDay> Step() => Step(default);

    public ReadOnlySpan<WeatherDay> Step(Climate climate) => Step(climate.Resolve(), [], climate.StormRiskE6);

    internal ReadOnlySpan<WeatherDay> Step(WeatherFactors global, ReadOnlySpan<WeatherFactors> local, long riskE6)
    {
        var date = NextDate;
        NextDate = date.AddDays(1);
        if (_vapour != null) return StepPhysics(date, global, local);
        var month = date.Month - 1;
        var days = DateTime.DaysInMonth(date.Year, date.Month);
        var offset = 2 * date.Day - days - 1;
        var adjacent = (month + (offset < 0 ? 11 : 1)) % 12;
        UpdateRegionalPatterns(month, days, riskE6);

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
            var precipitation = Precipitation(region, month, days, prior.Wet, in factors, seasonal, maritime, out _observations[i]);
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

        (_today, _next) = (_next, _today);
        return _today;
    }

    private static bool IsExposed(WeatherRegion region, int episode, bool nearLouisiana) =>
        (nearLouisiana && region.LouisianaCoast) || (episode > 0 && region.Surface == ThermalSurface.Ocean &&
        region.LatitudeE6 is >= 22_000_000 and <= 30_000_000 && region.LongitudeE6 is >= -97_000_000 and <= -87_000_000);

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

    internal static WeatherDay SettleWater(in WeatherDay prior, int temperature, int anomaly, int precipitation,
        bool exposed, int extremeThreshold, int evaporationE6 = Climate.One, int soilCapacity = 1500,
        int? potentialEvaporation = null, int meltLimit = int.MaxValue)
    {
        var snow = temperature <= 0 ? precipitation : 0;
        var rain = precipitation - snow;
        var melt = Math.Min(meltLimit, Math.Min(prior.SnowpackMm10, 2 * Math.Max(0, temperature)));
        var available = prior.SoilMm10 + rain + melt;
        var evaporation = Math.Min(available, potentialEvaporation ??
            WeatherFactors.Adjust(Math.Max(0, 10 + temperature / 10), evaporationE6));
        var remaining = available - evaporation;
        var soil = Math.Min(soilCapacity, remaining);
        var extremes = anomaly >= extremeThreshold ? Math.Max(0, prior.ExtremeDays) + 1 :
            anomaly <= -extremeThreshold ? Math.Min(0, prior.ExtremeDays) - 1 : 0;
        return new WeatherDay(temperature, anomaly, rain, snow, checked(prior.SnowpackMm10 + snow - melt),
            soil, remaining - soil, evaporation, soil < 300 ? prior.DrySoilDays + 1 : 0, extremes, exposed);
    }
}
