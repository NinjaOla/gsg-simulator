using WeatherSim;
using WeatherSim.Geography;

namespace SimEngine.Game.Weather;

/// <summary>
/// The contents of <c>bodies/&lt;id&gt;/climate/simulated/simulation.json</c>: the planet's values for the simulated weather.
/// Packs change single fields. <see cref="SimOptions"/> explains what each one does.
/// </summary>
/// <param name="Gravity">m/s2.</param>
/// <param name="DayHours">From noon to noon. The calendar keeps days of 24 hours.</param>
/// <param name="Eccentricity">0 = a round orbit.</param>
/// <param name="PerihelionDay">Day of the year closest to the sun, 0 to 365 however long the year is.</param>
/// <param name="AxialTilt">Degrees.</param>
/// <param name="SunlightWm2">Above the air, averaged over the year.</param>
/// <param name="QuakeRate">1 = as often as in nature.</param>
public sealed record SimulatedWeatherSettings(double Gravity, double DayHours, double Eccentricity, double PerihelionDay, double AxialTilt, double SunlightWm2, double Co2Ppm, bool Rotation,
    bool OceanCurrents, bool AtlanticSinking, bool Hurricanes, bool Quakes, double QuakeRate)
{
    public static SimulatedWeatherSettings EarthLike { get; } = new(9.81, 24, 0.0167, 3, 23.44, 1361, 420, true, true, AtlanticSinking: false, true, Quakes: false, 1);

    public const int MinRadiusKm = 3000, MaxRadiusKm = 9000;
    private const int MinGravity = 6, MaxGravity = 14, MinDay = 12, MaxDay = 240;

    /// <summary>The first value outside the allowed range. The ends of the ranges were tried together for four simulated months.</summary>
    public (string Field, string Problem)? Invalid() =>
        Gravity is not (>= MinGravity and <= MaxGravity) ? ("gravity", $"must be {MinGravity} to {MaxGravity} m/s2.") :
        DayHours is not (>= MinDay and <= MaxDay) ? ("dayHours", $"must be {MinDay} to {MaxDay}.") :
        Eccentricity is not (>= 0 and <= 0.1) ? ("eccentricity", "must be 0 to 0.1.") :
        PerihelionDay is not (>= 0 and <= 365) ? ("perihelionDay", "must be 0 to 365.") :
        AxialTilt is not (>= 0 and <= 45) ? ("axialTilt", "must be 0 to 45 degrees.") :
        SunlightWm2 is not (>= 1225 and <= 1500) ? ("sunlightWm2", "must be 1225 to 1500.") :
        Co2Ppm is not (>= 100 and <= 5000) ? ("co2Ppm", "must be 100 to 5000.") :
        QuakeRate is not (>= 0 and <= 100) ? ("quakeRate", "must be 0 to 100.") : null;

    public SimOptions Options(PlanetData planet, int seed, DateTime start, double radiusKm = 6371, int yearDays = YearPart.Earth) => new()
    {
        Planet = planet, RadiusKm = (float)radiusKm, YearDays = yearDays, Gravity = (float)Gravity, DayHours = (float)DayHours,
        Eccentricity = Eccentricity, PerihelionDay = PerihelionDay,
        Seed = seed, Start = start, AxialTilt = (float)AxialTilt, Sunlight = (float)SunlightWm2, Co2Ppm = (float)Co2Ppm,
        Rotation = Rotation, OceanCurrents = OceanCurrents, AtlanticSinking = AtlanticSinking,
        Hurricanes = Hurricanes, Quakes = Quakes, QuakeRate = (float)QuakeRate,
    };
}
