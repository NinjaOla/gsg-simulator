using System.Text.Json.Serialization;

namespace SimEngine.Game.Weather;

public sealed record PlanetSettings(int DayHours = 24, int YearDays = 365, double AxialTilt = 23.44,
    double SolarIrradiance = 1361, int Direction = 1, double ReferencePressureHpa = 1013.25,
    double Greenhouse = 0.4, int RadiusKm = 6371)
{
    [JsonIgnore] public double SignedRotationRate => Direction * Math.Tau / (DayHours * 3600);

    public void Validate(string file)
    {
        if (RadiusKm is < 1 or > 800_000)
            throw new InvalidDataException($"{file}: planet radiusKm must be 1..800000.");
        if (DayHours is < 12 or > 48 || YearDays is < 30 or > 5000 || Direction is not (-1 or 1) ||
            AxialTilt is not (>= 0 and <= 90) || SolarIrradiance is not (>= 100 and <= 2500) ||
            ReferencePressureHpa is not (>= 500 and <= 2000) || Greenhouse is not (>= 0 and <= 0.75))
            throw new InvalidDataException($"{file}: invalid planet dayHours (12..48), yearDays (30..5000), direction (+/-1), " +
                "axialTilt (0..90 degrees), solarIrradiance (100..2500 W/m2), referencePressureHpa (500..2000) or greenhouse (0..0.75).");
    }

    public double Season(DateOnly date, DateOnly epoch, int hour = 0)
    {
        if (DayHours == 24 && YearDays == 365)
            return (date.DayOfYear - 81d) / (DateTime.IsLeapYear(date.Year) ? 366 : 365);
        return ((date.DayNumber - epoch.DayNumber) * 24 + hour) % (DayHours * YearDays) / (double)(DayHours * YearDays);
    }

    internal double Declination(DateOnly date, DateOnly epoch) =>
        AxialTilt * Math.PI / 180 * Math.Sin(Math.Tau * Season(date, epoch));

    public double SolarHour(DateOnly date, DateOnly epoch, int utcHour, double longitude)
    {
        var hours = (date.DayNumber - epoch.DayNumber) * 24 + utcHour + longitude * DayHours / 360;
        return (hours % DayHours + DayHours) % DayHours;
    }
}

internal readonly record struct SolarLatitude(double Sin, double Cos)
{
    internal static SolarLatitude At(double degrees)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return new(sin, cos);
    }

    internal double DailyMean(double sinTilt, double cosTilt)
    {
        var constant = Sin * sinTilt;
        var swing = Cos * cosTilt;
        if (constant <= -swing) return 0;
        if (constant >= swing) return constant;
        var sunset = Math.Acos(-constant / swing);
        return (constant * sunset + swing * Math.Sin(sunset)) / Math.PI;
    }
}

public sealed record ThermalEffects(double AlbedoAdd = 0, double HeatCapacityMultiplier = 1,
    double SolarTransmission = 1, double HeatFluxWm2 = 0, double AirHeatFluxWm2 = 0, double EvaporationMultiplier = 1)
{
    public void Validate(string record)
    {
        if (AlbedoAdd is not (>= -1 and <= 1) || HeatCapacityMultiplier is not (>= 0.5 and <= 2) ||
            SolarTransmission is not (>= 0 and <= 1) || HeatFluxWm2 is not (>= -500 and <= 500) ||
            AirHeatFluxWm2 is not (>= -500 and <= 500) || EvaporationMultiplier is not (>= 0 and <= 3))
            throw new InvalidDataException($"{record}: invalid albedoAdd, heatCapacityMultiplier, solarTransmission, " +
                "heatFluxWm2, airHeatFluxWm2 or evaporationMultiplier.");
    }

    internal ThermalDelta At(double strength) => new(AlbedoAdd * strength, (HeatCapacityMultiplier - 1) * strength,
        (SolarTransmission - 1) * strength, HeatFluxWm2 * strength, AirHeatFluxWm2 * strength,
        (EvaporationMultiplier - 1) * strength);
}

public readonly record struct ThermalDelta(double Albedo, double Capacity, double Transmission,
    double SurfaceWm2, double AirWm2, double Evaporation)
{
    public static ThermalDelta operator +(ThermalDelta a, ThermalDelta b) =>
        new(a.Albedo + b.Albedo, a.Capacity + b.Capacity, a.Transmission + b.Transmission,
            a.SurfaceWm2 + b.SurfaceWm2, a.AirWm2 + b.AirWm2, a.Evaporation + b.Evaporation);
}
