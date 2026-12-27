using WeatherSim.Compute;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>Where the sun stands. The only energy source in the model: seasons, day length and time zones all come from here.</summary>
public sealed class SunLayer : ICellLayer
{
    public string Name => "Sun";
    public Cadence Every => Cadence.Hourly;

    /// <summary>Latitude where the sun is overhead, in radians.</summary>
    public static float Declination(double dayOfYear, SimOptions planet)
    {
        // The December solstice is 12.9 degrees before the point closest to the sun on Earth's orbit. Another orbit keeps its date.
        const double solstice = -9.667;
        double angle = 12.9 * Math.PI / 180 + (Along(solstice, 0.0167, 3) - Along(solstice, planet.Eccentricity, planet.PerihelionDay));
        return -(float)Math.Asin(Math.Sin(planet.AxialTilt * Math.PI / 180) * Math.Cos(Along(dayOfYear, planet.Eccentricity, planet.PerihelionDay) + angle));
    }

    /// <summary>True position along the orbit, as an angle from the point closest to the sun, where a planet moves fastest.</summary>
    static double Along(double dayOfYear, double e, double perihelionDay)
    {
        double m = 2 * Math.PI * (dayOfYear - perihelionDay) / 365.25;
        return m + 2 * e * Math.Sin(m) + 1.25 * e * e * Math.Sin(2 * m);
    }

    /// <summary>Sunlight strength relative to the yearly mean (on Earth +3.4% in early January, -3.3% in early July).</summary>
    public static float DistanceFactor(double dayOfYear, SimOptions planet) => 1 + (float)(2 * planet.Eccentricity) * (float)Math.Cos(2 * Math.PI * (dayOfYear - planet.PerihelionDay) / 365.25);

    /// <summary>Hours between sunrise and sunset. horizonDegrees = -0.833 matches almanacs (refraction and the sun's disc).</summary>
    public static float DayLength(float latDeg, double dayOfYear, SimOptions? planet = null, float horizonDegrees = -0.833f)
    {
        planet ??= new SimOptions();
        float phi = latDeg * MathF.PI / 180, d = Declination(dayOfYear, planet), day = planet.DayHours;
        float cosH = (MathF.Sin(horizonDegrees * MathF.PI / 180) - MathF.Sin(phi) * MathF.Sin(d)) / (MathF.Cos(phi) * MathF.Cos(d));
        return cosH <= -1 ? day : cosH >= 1 ? 0 : day / MathF.PI * MathF.Acos(cosH);
    }

    /// <summary>Hours since midnight at longitude 0, on a planet with days of this length.</summary>
    public static double Clock(DateTime now, double dayHours) => (now - DateTime.UnixEpoch).TotalHours % dayHours;

    public void Update(World w) => Run(new OnCpu(w));
    public void Run(IRunner run)
    {
        var w = run.World; double day = w.Clock.DayOfYear;
        run.Cells<Shine>(new Now { A = Declination(day, w.Options), B = w.Options.Sunlight * DistanceFactor(day, w.Options), C = (float)Clock(w.Clock.Now, w.Options.DayHours), D = w.Options.DayHours });
    }

    /// <summary>Now: A = declination, B = strength, C = time of day at longitude 0, D = hours in a day.</summary>
    struct Shine : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int i = c % NX, j = c / NX;
            float a = MathF.Sin(w.Lat(j)) * MathF.Sin(now.A), b = MathF.Cos(w.Lat(j)) * MathF.Cos(now.A);
            float sunset = MathF.Acos(Physics.Clamp(-a / b, -1, 1));                // hour angle of sunset, 0..pi
            float h0 = (now.C - now.D / 2) / now.D * 2 * MathF.PI + LonDeg(i) * MathF.PI / 180;
            h0 -= 2 * MathF.PI * MathF.Floor((h0 + MathF.PI) / (2 * MathF.PI));
            float step = 2 * MathF.PI / now.D, h1 = h0 + step;
            // Exact average over the hour, counting only the part when the sun is up.
            float cos = Daylight(h0, h1, sunset, a, b) + Daylight(h0 - 2 * MathF.PI, h1 - 2 * MathF.PI, sunset, a, b);
            float mean = MathF.Max(0, cos / step);
            w.SunNow[c] = mean; w.SunTop[c] = mean * now.B;
        }

        static float Daylight(float from, float to, float sunset, float a, float b)
        {
            from = MathF.Max(from, -sunset); to = MathF.Min(to, sunset);
            return to <= from ? 0 : a * (to - from) + b * (MathF.Sin(to) - MathF.Sin(from));
        }
    }
}
