using WeatherSim;
using WeatherSim.Geography;

namespace SimEngine.Game.Weather;

/// <summary>
/// The contents of <c>bodies/&lt;id&gt;/climate/simulation.json</c>: the planet's values for the simulated weather.
/// Packs change single fields. <see cref="SimOptions"/> explains what each one does.
/// </summary>
/// <param name="AxialTilt">Degrees.</param>
/// <param name="SunlightWm2">Above the air, averaged over the year.</param>
/// <param name="QuakeRate">1 = as often as in nature.</param>
public sealed record SimulatedWeatherSettings(double AxialTilt, double SunlightWm2, double Co2Ppm, bool Rotation,
    bool OceanCurrents, bool AtlanticSinking, bool Hurricanes, bool Quakes, double QuakeRate)
{
    /// <summary>The first value outside the allowed range. The ends of the ranges were tried together for four simulated months.</summary>
    internal (string Field, string Problem)? Invalid() =>
        AxialTilt is not (>= 0 and <= 45) ? ("axialTilt", "must be 0 to 45 degrees.") :
        SunlightWm2 is not (>= 1225 and <= 1500) ? ("sunlightWm2", "must be 1225 to 1500.") :
        Co2Ppm is not (>= 100 and <= 5000) ? ("co2Ppm", "must be 100 to 5000.") :
        QuakeRate is not (>= 0 and <= 100) ? ("quakeRate", "must be 0 to 100.") : null;

    public SimOptions Options(PlanetData planet, int seed, DateTime start) => new()
    {
        Planet = planet,
        Seed = seed, Start = start, AxialTilt = (float)AxialTilt, Sunlight = (float)SunlightWm2, Co2Ppm = (float)Co2Ppm,
        Rotation = Rotation, OceanCurrents = OceanCurrents, AtlanticSinking = AtlanticSinking,
        Hurricanes = Hurricanes, Quakes = Quakes, QuakeRate = (float)QuakeRate,
    };
}
