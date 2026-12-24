using WeatherSim.Compute;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>Where the sun stands. The only energy source in the model: seasons, day length and time zones all come from here.</summary>
public sealed class SunLayer : ICellLayer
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

    public void Update(World w) => Run(new OnCpu(w));
    public void Run(IRunner run)
    {
        var w = run.World; double day = w.Clock.DayOfYear;
        run.Cells<Shine>(new Now { A = Declination(day, w.Options.AxialTilt), B = Physics.SolarConstant * DistanceFactor(day), C = (float)w.Clock.Now.TimeOfDay.TotalHours });
    }

    /// <summary>Now: A = declination, B = strength, C = time of day in UTC.</summary>
    struct Shine : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int i = c % NX, j = c / NX;
            float a = MathF.Sin(w.Lat(j)) * MathF.Sin(now.A), b = MathF.Cos(w.Lat(j)) * MathF.Cos(now.A);
            float sunset = MathF.Acos(Physics.Clamp(-a / b, -1, 1));                // hour angle of sunset, 0..pi
            float h0 = (now.C - 12) / 24 * 2 * MathF.PI + LonDeg(i) * MathF.PI / 180;
            h0 -= 2 * MathF.PI * MathF.Floor((h0 + MathF.PI) / (2 * MathF.PI));
            float h1 = h0 + MathF.PI / 12;
            // Exact average over the hour, counting only the part when the sun is up.
            float cos = Daylight(h0, h1, sunset, a, b) + Daylight(h0 - 2 * MathF.PI, h1 - 2 * MathF.PI, sunset, a, b);
            float mean = MathF.Max(0, cos / (MathF.PI / 12));
            w.SunNow[c] = mean; w.SunTop[c] = mean * now.B;
        }

        static float Daylight(float from, float to, float sunset, float a, float b)
        {
            from = MathF.Max(from, -sunset); to = MathF.Min(to, sunset);
            return to <= from ? 0 : a * (to - from) + b * (MathF.Sin(to) - MathF.Sin(from));
        }
    }
}
