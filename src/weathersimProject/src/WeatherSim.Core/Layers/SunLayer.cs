using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>Where the sun stands. The only energy source in the model: seasons, day length and time zones all come from here.</summary>
public sealed class SunLayer : ILayer
{
    public string Name => "Sun";
    public Cadence Every => Cadence.Hourly;

    /// <summary>Latitude where the sun is overhead, in radians.</summary>
    public static float Declination(double dayOfYear, float tiltDegrees)
    {
        // Earth moves faster when closer to the sun, so solve for its true position along the orbit.
        const double e = 0.0167, perihelionDay = 3.0, solsticeAngle = 12.9 * Math.PI / 180;
        double m = 2 * Math.PI * (dayOfYear - perihelionDay) / 365.25;
        double trueAnomaly = m + 2 * e * Math.Sin(m) + 1.25 * e * e * Math.Sin(2 * m);
        return -(float)Math.Asin(Math.Sin(tiltDegrees * Math.PI / 180) * Math.Cos(trueAnomaly + solsticeAngle));
    }

    /// <summary>Sunlight strength relative to the yearly mean (+3.4% in early January, -3.3% in early July).</summary>
    public static float DistanceFactor(double dayOfYear) => 1 + 0.0334f * (float)Math.Cos(2 * Math.PI * (dayOfYear - 3) / 365.25);

    /// <summary>Hours between sunrise and sunset. horizonDegrees = -0.833 matches almanacs (refraction and the sun's disc).</summary>
    public static float DayLength(float latDeg, double dayOfYear, float tilt = 23.44f, float horizonDegrees = -0.833f)
    {
        float phi = latDeg * MathF.PI / 180, d = Declination(dayOfYear, tilt);
        float cosH = (MathF.Sin(horizonDegrees * MathF.PI / 180) - MathF.Sin(phi) * MathF.Sin(d)) / (MathF.Cos(phi) * MathF.Cos(d));
        return cosH <= -1 ? 24 : cosH >= 1 ? 0 : 24 / MathF.PI * MathF.Acos(cosH);
    }

    public void Update(World w)
    {
        double day = w.Clock.DayOfYear;
        float decl = Declination(day, w.Options.AxialTilt), strength = Physics.SolarConstant * DistanceFactor(day);
        float utc = (float)w.Clock.Now.TimeOfDay.TotalHours;
        for (int j = 0; j < NY; j++)
        {
            float a = MathF.Sin(Lat[j]) * MathF.Sin(decl), b = MathF.Cos(Lat[j]) * MathF.Cos(decl);
            float sunset = MathF.Acos(Math.Clamp(-a / b, -1, 1));       // hour angle of sunset, 0..pi
            for (int i = 0; i < NX; i++)
            {
                float h0 = (utc - 12) / 24 * 2 * MathF.PI + LonDeg(i) * MathF.PI / 180;
                h0 -= 2 * MathF.PI * MathF.Floor((h0 + MathF.PI) / (2 * MathF.PI));
                float h1 = h0 + MathF.PI / 12;
                // Exact average over the hour, counting only the part when the sun is up.
                float cos = Daylight(h0, h1) + Daylight(h0 - 2 * MathF.PI, h1 - 2 * MathF.PI);
                int c = C(i, j);
                w.SunNow[c] = MathF.Max(0, cos / (MathF.PI / 12));
                w.SunTop[c] = w.SunNow[c] * strength;

                float Daylight(float from, float to)
                {
                    from = MathF.Max(from, -sunset); to = MathF.Min(to, sunset);
                    return to <= from ? 0 : a * (to - from) + b * (MathF.Sin(to) - MathF.Sin(from));
                }
            }
        }
    }
}
