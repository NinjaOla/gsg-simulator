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

/// <summary>Shared daily buffers, deterministic streams and water settlement for one body.</summary>
public abstract class WeatherEngine : IWeatherEngine
{
    private protected readonly ImmutableArray<WeatherRegion> _regions;
    private protected readonly Xoshiro256StarStar _local;
    private protected readonly IDeterministicRandom _regional;
    private protected readonly Xoshiro256StarStar _gulf;
    private protected readonly WeatherObservation[] _observations;
    private protected WeatherDay[] _today;
    private protected WeatherDay[] _next;

    private protected WeatherEngine(ImmutableArray<WeatherRegion> regions, DateOnly start, ulong seed, bool planetary)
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
    public int GulfHurricaneDay { get; private protected set; }
    public ReadOnlySpan<WeatherDay> Today => _today;
    public ReadOnlySpan<WeatherObservation> Observations => _observations;

    WeatherSnapshot IWeatherEngine.Capture(BodyMap body) => Capture(body);
    void IWeatherEngine.Restore(BodyMap body, WeatherSnapshot saved, DateOnly date) => Restore(body, saved, date);

    internal virtual WeatherSnapshot Capture(BodyMap body) => new(body.Id, 0, 0, 0,
        GulfHurricaneDay, false, StreamPosition.Capture(_local), StreamPosition.Capture(_regional),
        StreamPosition.Capture(_gulf), [.. body.Cells.Select((c, i) => new CellSnapshot(c.CellId, _today[i], _observations[i]))]);

    private protected virtual int SoilLimit(int i) => 1500;

    internal virtual void Restore(BodyMap body, WeatherSnapshot saved, DateOnly date)
    {
        if (saved.BodyId != body.Id || saved.Cells.Length != _today.Length || saved.Episode is < 0 or > 3 ||
            (saved.Near && saved.Episode == 0) || saved.Pulse is < -200 or > 200 ||
            saved.Upstream is < -1500 or > 1500 || saved.Atlantic is < -1500 or > 1500)
            throw new InvalidDataException("Invalid regional weather state.");
        for (var i = 0; i < _today.Length; i++)
        {
            var (id, day, observation) = saved.Cells[i];
            var soilLimit = SoilLimit(i);
            if (!body.Materials.IsEmpty && (saved.Episode != 0 || observation.NormalC10 !=
                (_regions[i].Months.IsEmpty ? null : _regions[i].Months[date.Month - 1].TemperatureC10)))
                throw new InvalidDataException($"Invalid planetary observation {id}.");
            if (id != body.Cells[i].CellId || day.SoilMm10 < 0 || day.SoilMm10 > soilLimit || day.RainMm10 < 0 ||
                day.SnowfallMm10 < 0 || (_regions[i].Surface == ThermalSurface.Ocean
                    ? day.SnowpackMm10 != 0 || day.SoilMm10 != 0 || day.RunoffMm10 != 0 || day.DrySoilDays != 0
                    : day.SnowpackMm10 < (body.Planet == null ? day.SnowfallMm10 : 0)) ||
                (day.TemperatureC10 <= 0 ? day.RainMm10 != 0 : day.SnowfallMm10 != 0) ||
                (body.Planet == null && day.TemperatureC10 is < -2500 or > 2500) || day.AnomalyC10 is < -700 or > 700 ||
                day.RunoffMm10 < 0 || day.EvaporationMm10 < 0 || day.DrySoilDays < 0 ||
                day.HurricaneExposure != IsExposed(_regions[i], saved.Episode, saved.Near) ||
                observation.WetChanceE6 is < 0 or > Climate.One || observation.RollE6 is < 0 or >= Climate.One)
                throw new InvalidDataException($"Invalid saved weather cell {id}.");
            _today[i] = day;
            _observations[i] = observation;
        }
        NextDate = date.AddDays(1);
        GulfHurricaneDay = saved.Episode;
        saved.Local.Restore(_local);
        saved.Regional.Restore(_regional);
        saved.Gulf.Restore(_gulf);
    }

    /// <summary>The returned buffer is borrowed; copy any history before further steps.</summary>
    public ReadOnlySpan<WeatherDay> Step() => Step(default);

    public ReadOnlySpan<WeatherDay> Step(Climate climate) => Step(climate.Resolve(), [], climate.StormRiskE6);

    ReadOnlySpan<WeatherDay> IWeatherEngine.Step(WeatherFactors global, ReadOnlySpan<WeatherFactors> local, long riskE6) =>
        Step(global, local, riskE6);

    private ReadOnlySpan<WeatherDay> Step(WeatherFactors global, ReadOnlySpan<WeatherFactors> local, long riskE6)
    {
        var date = NextDate;
        NextDate = date.AddDays(1);
        CalculateDay(date, global, local, riskE6);
        (_today, _next) = (_next, _today);
        return _today;
    }

    private protected abstract void CalculateDay(DateOnly date, WeatherFactors global, ReadOnlySpan<WeatherFactors> local, long riskE6);

    private protected static bool IsExposed(WeatherRegion region, int episode, bool nearLouisiana) =>
        (nearLouisiana && region.LouisianaCoast) || (episode > 0 && region.Surface == ThermalSurface.Ocean &&
        region.LatitudeE6 is >= 22_000_000 and <= 30_000_000 && region.LongitudeE6 is >= -97_000_000 and <= -87_000_000);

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
