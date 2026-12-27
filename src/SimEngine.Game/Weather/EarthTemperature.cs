using WeatherSim;

namespace SimEngine.Game.Weather;

public enum ThermalSurface { Ocean, Coast, Forest, Grassland, Desert }

/// <summary>UTC weather sample time. A null hour means the daily mean, not midnight.</summary>
public readonly record struct EarthTemperature
{
    public DateOnly Date { get; }
    public int? UtcHour { get; }
    /// <summary><see cref="EnvironmentMap.YearDays"/>.</summary>
    public int YearDays { get; init; } = YearPart.Earth;
    internal PlanetSettings? Planet { get; }
    internal DateOnly Epoch { get; }

    public EarthTemperature(DateTimeOffset time, TimeSpan tickDuration, PlanetSettings? planet, DateOnly epoch)
        : this(time, tickDuration)
    {
        Planet = planet;
        Epoch = epoch;
    }

    public EarthTemperature(DateTimeOffset time, TimeSpan tickDuration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(tickDuration, TimeSpan.Zero);
        var utc = time.UtcDateTime;
        Date = DateOnly.FromDateTime(utc);
        UtcHour = tickDuration < TimeSpan.FromDays(1) ? utc.Hour : null;
    }

    public int TemperatureC10(WeatherRegion region, in WeatherDay day) =>
        TemperatureC10(region, day.TemperatureC10, day.SoilMm10, day.Wet);

    public int TemperatureC10(WeatherRegion region, int dailyMeanC10, int soilMm10, bool wet)
    {
        ArgumentNullException.ThrowIfNull(region);
        if (UtcHour is null)
            return dailyMeanC10;

        var band = AtLatitude(region.LatitudeE6 / 1_000_000d);
        return dailyMeanC10 + band.Sample(region.LongitudeE6 / 1_000_000d, region.Surface, soilMm10, wet).OffsetC10;
    }

    /// <summary>Reuse the solar geometry across a row of cells at the same latitude.</summary>
    public SolarBand AtLatitude(double latitudeDegrees) => new(this, latitudeDegrees);
}

public readonly struct SolarBand
{
    private readonly int? _hour;
    private readonly double _constant;
    private readonly double _swing;
    private readonly double _heating;
    private readonly double _period;
    private readonly double _solarHour;
    private readonly double _intensity;

    internal SolarBand(EarthTemperature time, double latitudeDegrees)
    {
        if (time.UtcHour is null)
            return;

        _hour = time.UtcHour;
        var yearLength = DateTime.IsLeapYear(time.Date.Year) ? 366 : 365;
        var tilt = time.Planet?.Declination(time.Date, time.Epoch) ??
            23.44 * Math.PI / 180 * Math.Sin(Math.Tau * (time.YearDays == YearPart.Earth ? (time.Date.DayOfYear - 81) / (double)yearLength :
                (YearPart.Season(time.Date.ToDateTime(default), time.YearDays) - 80) / 365.25));
        _period = time.Planet?.DayHours ?? 24;
        _solarHour = time.Planet?.SolarHour(time.Date, time.Epoch, time.UtcHour.Value, 0) ?? time.UtcHour.Value;
        _intensity = (time.Planet?.SolarIrradiance ?? 1361) / 1361;
        var (sinTilt, cosTilt) = Math.SinCos(tilt);
        var latitude = SolarLatitude.At(latitudeDegrees);
        _constant = latitude.Sin * sinTilt;
        _swing = latitude.Cos * cosTilt;

        // First harmonic of max(0, constant + swing * cos(hour angle)), excluding its daily mean.
        if (_constant <= -_swing)
            return;
        if (_constant >= _swing)
        {
            _heating = _swing;
            return;
        }
        var sunset = Math.Acos(-_constant / _swing);
        _heating = (_swing * sunset + _constant * Math.Sin(sunset)) / Math.PI;
    }

    public (int OffsetC10, int SunlightE3) Sample(double longitudeDegrees, ThermalSurface surface,
        int soilMm10 = 750, bool wet = false)
    {
        if (_hour == null)
            return default;

        var angle = ((_solarHour - _period / 2) * (360 / _period) + longitudeDegrees) * Math.PI / 180;
        var (sin, cos) = Math.SinCos(angle);
        var light = Math.Max(0, _constant + _swing * cos);
        var response = surface switch
        {
            ThermalSurface.Desert => 0.35,
            ThermalSurface.Grassland => 0.22,
            ThermalSurface.Forest => 0.15,
            ThermalSurface.Coast => 0.10,
            ThermalSurface.Ocean => 0.03,
            _ => throw new ArgumentOutOfRangeException(nameof(surface)),
        };

        // Periodic solution of T[h] = (1-r) T[h-1] + r cos(angle). No replay of missed hours.
        var memory = 1 - response;
        var real = 1 - memory * Math.Cos(Math.Tau / _period);
        var imaginary = memory * Math.Sin(Math.Tau / _period);
        var lagged = response * (real * cos + imaginary * sin) / (real * real + imaginary * imaginary);
        var moisture = surface == ThermalSurface.Ocean ? 1 : 1.25 - Math.Clamp(soilMm10, 0, 1_500) / 3_000d;
        var offset = 220 * _heating * lagged * moisture * (wet ? 0.6 : 1) * _intensity;
        return ((int)Math.Round(offset), (int)Math.Round(light * 1_000));
    }
}
