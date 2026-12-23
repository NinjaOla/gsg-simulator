using WeatherSim.Grid;
using WeatherSim.Layers;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Proofs;

/// <summary>Proofs that take seconds: each isolates one cause and measures one effect.</summary>
public static class QuickProofs
{
    public static void Run(Report r)
    {
        Sunlight(r);
        Coriolis(r);
        WesternBoundaryCurrents(r);
    }

    static void Sunlight(Report r)
    {
        r.Title("Sun, latitude and seasons");
        // Reference values: standard almanac day lengths (sunrise to sunset), rounded to the minute.
        const double june = 171.5, december = 354.5, march = 78.5;
        foreach (var (place, lat, day, date, expected) in new[]
                 { ("Oslo", 59.91f, june, "21 June", 18.83f), ("Oslo", 59.91f, december, "21 December", 5.9f), ("Quito", 0f, june, "21 June", 12.12f), ("Tromso", 69.65f, june, "21 June", 24f), ("Tromso", 69.65f, december, "21 December", 0f) })
        {
            float got = SunLayer.DayLength(lat, day);
            r.Check($"{place} has the right day length on {date}", MathF.Abs(got - expected) < 0.15f, $"{Clock(got)} simulated, {Clock(expected)} in the almanac");
        }
        float Daily(float lat, double day)      // daily mean sunlight at the top of the air
        {
            float d = SunLayer.Declination(day, 23.44f), p = lat * MathF.PI / 180, h = MathF.Acos(Math.Clamp(-MathF.Tan(p) * MathF.Tan(d), -1, 1));
            return Physics.SolarConstant * SunLayer.DistanceFactor(day) / MathF.PI * (h * MathF.Sin(p) * MathF.Sin(d) + MathF.Cos(p) * MathF.Cos(d) * MathF.Sin(h));
        }
        r.Check("Oslo gets far more sun in June than in December", Daily(59.91f, june) > 15 * Daily(59.91f, december), $"{Daily(59.91f, june):F0} against {Daily(59.91f, december):F0} W/m2, averaged over the day");
        r.Check("At the equinox the equator gets the most sun", Daily(0, march) > Daily(30, march) && Daily(30, march) > Daily(60, march), $"{Daily(0, march):F0}, {Daily(30, march):F0} and {Daily(60, march):F0} W/m2 at 0, 30 and 60 degrees");
    }

    static string Clock(float h) => $"{(int)h} h {(int)(h % 1 * 60):00} min";

    /// <summary>Warms two patches of air on a calm water world, one per hemisphere. Air flows in underneath; watch which way it turns.</summary>
    static void Coriolis(Report r)
    {
        r.Title("Coriolis effect");
        var (north, south) = SpinAroundLow(rotation: true);
        var (n0, s0) = SpinAroundLow(rotation: false);
        r.Check("Air circles a northern low anticlockwise", north > 1, $"{north:+0.0;-0.0} m/s after two days (positive = anticlockwise)");
        r.Check("Air circles a southern low clockwise", south < -1, $"{south:+0.0;-0.0} m/s");
        r.Check("Without rotation the air does not circle at all", MathF.Abs(n0) < 0.1f * north && MathF.Abs(s0) < 0.1f * north, $"{n0:+0.00;-0.00} and {s0:+0.00;-0.00} m/s");
    }

    static (float North, float South) SpinAroundLow(bool rotation)
    {
        var w = new World(new SimOptions { AllOcean = true, Rotation = rotation });
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                int f = F(i, j);
                w.Ps[f] = 101000;
                w.ExnerS[f] = MathF.Pow(w.Ps[f] / Physics.P0, Physics.Kappa);
                // the same temperature everywhere, so the two warm patches are the only thing that can move the air
                for (int k = 0; k < World.Levels; k++) w.Theta[k][f] = 285f * MathF.Pow(World.Mid[k], 0.12f) / World.ExnerK[k];
            }
        FillHalo(w.Ps); FillHalo(w.ExnerS); foreach (var t in w.Theta) FillHalo(t);
        var wind = new WindLayer();
        for (int h = 0; h < 48; h++)
        {
            for (int j = 0; j < NY; j++)
                for (int i = 0; i < NX; i++)
                {
                    float km = Distance(LatDeg(j), LonDeg(i), LatDeg(j) > 0 ? 45 : -45, 0);
                    if (km < 2500) for (int k = 2; k < World.Levels - 1; k++) w.Theta[k][F(i, j)] += 10f / 24 * MathF.Exp(-km * km / (600f * 600f));
                }
            foreach (var t in w.Theta) FillHalo(t);
            wind.Update(w);
        }

        float Around(float lat)
        {
            float sum = 0; int n = 0, low = World.Levels - 1;
            for (int j = 0; j < NY; j++)
                for (int i = 0; i < NX; i++)
                {
                    float km = Distance(LatDeg(j), LonDeg(i), lat, 0);
                    if (km is < 200 or > 1000) continue;
                    float x = LonDeg(i) * MathF.Cos(lat * MathF.PI / 180), y = LatDeg(j) - lat, len = MathF.Sqrt(x * x + y * y);
                    sum += (-y * w.WindEast(low, F(i, j)) + x * w.WindNorth(low, F(i, j))) / len; n++;
                }
            return sum / n;
        }
        return (Around(45), Around(-45));
    }

    static float Distance(float lat1, float lon1, float lat2, float lon2)
    {
        float a = lat1 * MathF.PI / 180, b = lat2 * MathF.PI / 180, d = (lon1 - lon2) * MathF.PI / 180;
        return 6371 * MathF.Acos(Math.Clamp(MathF.Sin(a) * MathF.Sin(b) + MathF.Cos(a) * MathF.Cos(b) * MathF.Cos(d), -1, 1));
    }

    /// <summary>
    /// Real coastlines, a motionless sea, and steady textbook winds (easterly trades, westerlies at mid-latitudes) that are
    /// the same at every longitude. Nothing in the setup favours a western shore.
    /// </summary>
    static void WesternBoundaryCurrents(Report r)
    {
        r.Title("Gulf Stream and Kuroshio, from wind and rotation alone");
        var real = SpinOcean(beta: true); var flat = SpinOcean(beta: false); var sinking = SpinOcean(beta: true, sinking: true);
        foreach (var (name, lat, west, east, coast) in Streams)
        {
            var a = CrossSection(real, lat, west, east); var b = CrossSection(flat, lat, west, east);
            r.Check($"{name}: the sea runs poleward in a narrow jet by the western shore", a.WestPeak > 0.07f && a.WestPeak > 4 * a.EastPeak,
                $"{a.WestPeak:F2} m/s off {coast}, at most {a.EastPeak:F2} m/s in the eastern half of the basin");
            r.Check($"{name}: the lopsidedness goes when the Coriolis effect is the same at every latitude", b.WestPeak < 2.5f * b.EastPeak && b.WestPeak < 0.6f * a.WestPeak,
                $"{b.WestPeak:F2} m/s in the west and {b.EastPeak:F2} m/s in the east");
        }

        float Peak(World w, int stream) { var x = Streams[stream]; return CrossSection(w, x.Lat, x.West, x.East).WestPeak; }
        r.Check("Water sinking in the far north speeds up the Gulf Stream", Peak(sinking, 0) > 1.4f * Peak(real, 0), $"{Peak(sinking, 0):F2} m/s after six years, against {Peak(real, 0):F2} from wind alone");
        r.Check("The Kuroshio, in the other ocean, hardly notices", MathF.Abs(Peak(sinking, 1) / Peak(real, 1) - 1) < 0.15f, $"{Peak(sinking, 1):F2} m/s, against {Peak(real, 1):F2}");
    }

    public static readonly (string Name, float Lat, float West, float East, string Coast)[] Streams =
        [("Gulf Stream", 31, -81, -12, "the south-eastern US"), ("Kuroshio", 31, 122, 238, "southern Japan")];

    /// <summary>Fastest current in any direction, 26 to 36 N, near the western shore and in the eastern half. The jets turn east where they leave the coast.</summary>
    public static (float West, float East) Fastest(World w, float west, float east)
    {
        float wp = 0, ep = 0;
        for (int j = RowOf(26); j <= RowOf(36); j++)
            for (float lon = west; lon < east; lon += 360f / NX)
            {
                int f = F(ColOf(lon), j); float share = (lon - west) / (east - west);
                float u = 0.5f * (w.SeaU[f] + w.SeaU[f - 1]), v = 0.5f * (w.SeaV[f] + w.SeaV[f - Stride]), speed = MathF.Sqrt(u * u + v * v);
                if (share < 0.25f) wp = MathF.Max(wp, speed); else if (share > 0.5f) ep = MathF.Max(ep, speed);
            }
        return (wp, ep);
    }

    public static (float WestPeak, float EastPeak) CrossSection(World w, float lat, float west, float east)
    {
        float wp = 0, ep = 0;        // western side: fastest poleward flow; eastern half: fastest flow either way
        for (int j = RowOf(lat) - 1; j <= RowOf(lat) + 1; j++)
            for (float lon = west; lon < east; lon += 360f / NX)
            {
                float v = w.SeaV[F(ColOf(lon), j)], share = (lon - west) / (east - west);
                if (share < 0.2f) wp = MathF.Max(wp, v); else if (share > 0.5f) ep = MathF.Max(ep, MathF.Abs(v));
            }
        return (wp, ep);
    }

    static World SpinOcean(bool beta, bool sinking = false)
    {
        var w = new World(new SimOptions { OceanBetaEffect = beta, AtlanticSinking = sinking, CurrentsLeaveCoast = false });
        var ocean = new OceanLayer();
        for (int day = 0; day < 365 * 6; day++)
        {
            for (int j = 0; j < NY; j++)
                for (int i = 0; i < NX; i++)
                    w.StressDayX[C(i, j)] = -0.09f * MathF.Sin(6 * MathF.Min(MathF.Abs(Lat[j]), MathF.PI / 3));     // N/m2; steady
            ocean.Update(w);
        }
        return w;
    }
}
