using WeatherSim.Geography;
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
        r.Title("Heat in the sea");
        SeaKeepsItsHeat(r, hourly: false);
        SeaKeepsItsHeat(r, hourly: true);
        SkyCreatesNoHeat(r, ash: false);
        SkyCreatesNoHeat(r, ash: true);
        HurricanesFollowTheSea(r);
        QuakesAndTsunamis(r);
        AshDriftsAndFades(r);
        GpuProofs.SameWeather(r);
        GpuProofs.ForecastComesTrue(r);
    }

    /// <summary>A quake like the one of 26 December 2004, one like Chile 1960, and a century of chance.</summary>
    static void QuakesAndTsunamis(Report r)
    {
        r.Title("Quakes and tsunamis");
        var w = new World(new SimOptions());
        (float Hours, float Height) At(Tsunami t, float lat, float lon) => t.Coasts.Where(c => Globe.Distance(lat, lon, c.Lat, c.Lon) < 130_000).Select(c => (c.Hours, c.Height)).DefaultIfEmpty((float.NaN, 0)).MaxBy(c => c.Item2);
        var sumatra = QuakeLayer.Strike(w, 3.3f, 95.98f, 9.1f).Tsunami!;
        var thailand = At(sumatra, 8.3f, 98.2f); var lanka = At(sumatra, 7.3f, 81.9f); var somalia = At(sumatra, 10.4f, 51.2f);
        r.Check("Sumatra 2004: high in Thailand, low in Somalia", thailand.Height is > 5 and < 15 && somalia.Height is > 0.7f and < 4, $"{thailand.Height:F1} m in Thailand (measured about 10), {lanka.Height:F1} in Sri Lanka (5 to 11), {somalia.Height:F1} in Somalia");
        r.Check("It crosses the Indian Ocean in 7 to 8 hours", somalia.Hours is > 6 and < 8.5f, $"Thailand after {thailand.Hours:F1} hours, Sri Lanka {lanka.Hours:F1}, Somalia {somalia.Hours:F1}");
        int c = CellAt(10.4f, 51f); if (w.TsunamiHeight[c] == 0) c = CellAt(10.4f, 51.2f);
        r.Check("Somalia's cell is warned at once, hours ahead", w.TsunamiHeight[c] > 0 && w.TsunamiArrives[c] - w.Clock.Hour > 5, $"{w.TsunamiHeight[c]:F1} m expected in {w.TsunamiArrives[c] - w.Clock.Hour:F1} hours");
        var hilo = At(QuakeLayer.Strike(w, -38.2f, -73.5f, 9.5f).Tsunami!, 19.7f, -155);
        r.Check("Chile 1960 reaches Hawaii after about 15 hours", hilo.Hours is > 13 and < 17, $"{hilo.Hours:F1} hours");
        r.Check("No tsunami from a weak quake or one on land", QuakeLayer.Strike(w, 3.3f, 95.98f, 6).Tsunami == null && QuakeLayer.Strike(w, 28, 84, 8).Tsunami == null, "magnitude 6 off Sumatra, magnitude 8 in Nepal");

        const int years = 100; int six = 0, seven = 0, land = 0, strays = 0, erupt = 0, large = 0; var ring = 0;
        for (long h = 0; h < years * 8766; h++)
        {
            var dice = new Dice(1, h);
            foreach (var z in PlanetData.Earth.Zones)
            {
                if (QuakeLayer.RollQuake(dice, z, 1, w.Terrain) is { } q)
                {
                    six++; if (q.Size >= 7) seven++; if (z.RingOfFire) ring++;
                    if (!w.Terrain.IsSea(q.Lat, q.Lon)) land++;
                    if (z.Edges.Count > 0 && z.Edges.Min(e => Globe.Distance(q.Lat, q.Lon, e.Lat1, e.Lon1)) > 200_000) strays++;
                }
                if (QuakeLayer.RollEruption(dice, z, 1) is { } e) { erupt++; if (e.Size >= 5) large++; }
            }
        }
        r.Check("Chance gives as many quakes at sea as nature", six / years is > 80 and < 96 && seven / (float)years is > 6 and < 9.5f, $"{six / (float)years:F0} a year of 6 or more and {seven / (float)years:F1} of 7 or more; 1976 to 2025 had 88 and 7.5");
        r.Check("All at sea, along the plates", land == 0 && strays == 0, $"{land} on land, {strays} more than 200 km from a plate edge, {100f * ring / six:F0}% on the ring of fire");
        r.Check("And as many eruptions", erupt / (float)years is > 16 and < 23 && large is > 3 and < 20, $"{erupt / (float)years:F1} a year of size 2 or more, {large} a century of size 5 or more; since 1900 it was 19 a year and 10 a century");
    }

    static void AshDriftsAndFades(Report r)
    {
        r.Title("Volcanic ash");
        var with = new Simulation(); var without = new Simulation(); var w = with.World;
        for (int h = 0; h < 24; h++) { with.Tick(); without.Tick(); }
        var e = QuakeLayer.Erupt(w, PlanetData.Earth.FindVolcano("Pinatubo")!, 6); int c = CellAt(e.Lat, e.Lon);
        double sun = 0, usual = 0, most = 0; float drift = 0;
        for (int h = 0; h < 24 * 20; h++)
        {
            with.Tick(); if (h < 48) without.Tick();
            if (h is >= 24 and < 48) { sun += w.SunGround[c]; usual += without.World.SunGround[c]; }
            if (h == 72) { most = Air(); for (int k = 0; k < Cells; k++) if (w.Ash[k] > 0.1f) drift = MathF.Max(drift, Globe.Distance(e.Lat, e.Lon, LatDeg(k / NX), LonDeg(k % NX)) / 1000); }
        }
        double Air() { double sum = 0; for (int k = 0; k < Cells; k++) sum += w.Ash[k] * Area[k / NX]; return sum; }
        r.Check("A big eruption darkens the day nearby", sun < 0.3 * usual, $"{100 * sun / usual:F0}% of the usual sunlight at Pinatubo on the second day");
        r.Check("The wind carries the ash away and it falls out", drift > 1000 && Air() < 0.1 * most, $"up to {drift:F0} km away after three days, {100 * Air() / most:F0}% of it left after twenty");
    }

    /// <summary>Storms started by hand with the same wind: over warm sea in damp air, over warm sea in dry air, over cool sea and over land.</summary>
    static void HurricanesFollowTheSea(Report r)
    {
        r.Title("Hurricanes, started by hand");
        var sim = new Simulation(new SimOptions { Hurricanes = true }); var w = sim.World;
        for (int h = 0; h < 24; h++) sim.Tick();
        w.Hurricanes.Clear();
        // A new world starts with a cool sea in the outer tropics: warm it to 29 C, 50 m deep.
        for (int j = RowOf(-25); j <= RowOf(25); j++)
            for (int i = 0; i < NX; i++) { int f = F(i, j); w.SeaT[f] = Physics.Freezing + 29; w.MixDepth[f] = 50; for (int k = 0; k < WarmSeaLayer.TopSlabs; k++) w.SeaSlab[k][f] = w.SeaT[f]; }
        // It also starts with dry air aloft. Make it damp, except over the eastern Pacific, where one storm gets dry air.
        // In the tropics the wind is also made the same at all heights, so shear stays out of it.
        void Air()
        {
            for (int k = 2; k < World.Levels - 1; k++)
                for (int j = 0; j < NY; j++)
                    for (int i = 0; i < NX; i++) { int f = F(i, j); w.Q[k][f] = (LonDeg(i) is > -165 and < -95 ? 0.25f : 0.75f) * Physics.Qsat(w.ThetaToT(k, f), World.Mid[k] * w.Ps[f]); }
            for (int k = 0; k < World.Levels - 2; k++)
                for (int j = RowOf(-25); j <= RowOf(25); j++) { Array.Copy(w.U[World.Levels - 2], Row(j), w.U[k], Row(j), NX); Array.Copy(w.V[World.Levels - 2], Row(j), w.V[k], Row(j), NX); FillHalo(w.U[k], j); FillHalo(w.V[k], j); }
        }
        var dry = HurricaneLayer.Plant(w, 14, -130, 25);
        var north = HurricaneLayer.Plant(w, 14, 140, 25); var south = HurricaneLayer.Plant(w, -14, 80, 25);
        var cool = HurricaneLayer.Plant(w, 42, -35, 25); var land = HurricaneLayer.Plant(w, 20, 10, 25);
        for (int h = 0; h < 36; h++) { Air(); sim.Tick(); }
        float Turn(Hurricane s)                                      // average wind around the eye, 100 to 500 km out, positive = anticlockwise
        {
            float sum = 0; int n = 0, low = World.Levels - 1;
            for (int j = RowOf(s.Lat - 6); j <= RowOf(s.Lat + 6); j++)
                for (int i = 0; i < NX; i++)
                {
                    var (x, y) = s.Offset(LatDeg(j), LonDeg(i)); float d = MathF.Sqrt(x * x + y * y);
                    if (d is < 100_000 or > 500_000) continue;
                    sum += (-y * w.WindEast(low, F(i, j)) + x * w.WindNorth(low, F(i, j))) / d; n++;
                }
            return sum / n;
        }
        r.Check("Over warm sea they grow", north.Wind > 27 && south.Wind > 27, $"from 25 to {north.Wind:F0} and {south.Wind:F0} m/s in 36 hours");
        r.Check("Dry air halfway up starves them", dry.Wind < 0.8f * north.Wind, $"{dry.Wind:F0} m/s over warm sea with dry air");
        r.Check("Over land and over cool sea they fade", land.Wind < 17 && cool.Wind < 17, $"{land.Wind:F0} m/s over the Sahara, {cool.Wind:F0} in the North Atlantic at 42 N");
        r.Check("The simulated air turns around them, opposite ways in each hemisphere", Turn(north) > 5 && Turn(south) < -5, $"{Turn(north):+0.0;-0.0} m/s in the north, {Turn(south):+0.0;-0.0} in the south (positive = anticlockwise)");
    }

    /// <summary>What sunlight and infrared leave in the air must equal what came in from space and the ground, minus what went out again.</summary>
    static void SkyCreatesNoHeat(Report r, bool ash)
    {
        r.Title(ash ? "Heat in the air, with volcanic ash" : "Heat in the air");
        var sim = new Simulation(); var w = sim.World;
        if (ash) foreach (var v in new[] { "Pinatubo", "Etna", "Krakatau", "Cotopaxi" }) QuakeLayer.Erupt(w, PlanetData.Earth.FindVolcano(v)!, 7);
        for (int h = 0; h < 24; h++) sim.Tick();                     // a day, so there are clouds, winds and warm ground
        double Heat()
        {
            double sum = 0;
            for (int j = 0; j < NY; j++)
                for (int i = 0; i < NX; i++)
                    for (int k = 0; k < World.Levels; k++) sum += (double)Area[j] * Physics.Cp * w.ThetaToT(k, F(i, j)) * World.Thick[k] * w.Ps[F(i, j)] / Physics.Gravity;
            return sum;
        }
        double before = Heat(), area = 0, received = 0;
        new RadiationLayer().Update(w);
        double gained = Heat() - before;
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                int c = C(i, j); area += Area[j];
                received += Area[j] * ((double)w.SunTop[c] - w.SunReflected[c] - w.SunGround[c] * (1 - w.Albedo[c]) + w.GroundGlow[c] - w.SkyGlow[c] - w.HeatOut[c]);
            }
        double extra = gained / (3600 * area) - received / area;
        r.Check("Sunlight and infrared create no heat of their own", Math.Abs(extra) < 0.5, $"{extra:+0.00;-0.00} W/m2 more in the air than it received");
    }

    /// <summary>
    /// A winter sea: stirred to 120 m and 3 degrees colder on top than below, so it overturns. No currents, no sunshine, no wind.
    /// Heat may move, but the total must not change.
    /// </summary>
    static void SeaKeepsItsHeat(Report r, bool hourly)
    {
        var w = new World(new SimOptions { OceanCurrents = false, AtlanticSinking = false, EverythingHourly = hourly });
        for (int c = 0; c < Cells; c++) w.Terrain.SeaFloor[c] = 4000;
        // 40 degrees colder than real, so the slow exchange with the cold deep sea stays out of it
        for (int f = 0; f < FieldSize; f++)
        {
            w.DeepT[f] -= 40; w.SeaT[f] = w.DeepT[f] - 3;
            foreach (var slab in w.SeaSlab) slab[f] = w.SeaT[f];
        }
        Array.Fill(w.MixDepth, 120);
        double area = 0;
        double Heat()
        {
            double sum = 0; area = 0;
            for (int j = 0; j < NY; j++)
                for (int i = 0; i < NX; i++)
                {
                    int f = F(i, j), c = C(i, j);
                    if (w.Terrain.LandFraction[c] >= 0.97f || w.Terrain.IsLake[c]) continue;
                    sum += Area[j] * WarmSeaLayer.HeatPerMetre * ((double)WarmSeaLayer.TopTemperature(w, f) * WarmSeaLayer.Top + (double)w.DeepT[f] * WarmSeaLayer.Below);
                    area += Area[j];
                }
            return sum;
        }
        double before = Heat(); var ocean = new OceanLayer();
        const int days = 10;
        for (int run = 0; run < days * 24 / w.SlowHours; run++) ocean.Update(w);
        double drift = (Heat() - before) / (days * 86400.0 * area);
        r.Check("Mixing moves heat around the sea without losing any" + (hourly ? ", run every hour" : ""), Math.Abs(drift) < 0.3, $"{drift:+0.00;-0.00} W/m2 over ten days");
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
            float d = SunLayer.Declination(day, new SimOptions()), p = lat * MathF.PI / 180, h = MathF.Acos(Math.Clamp(-MathF.Tan(p) * MathF.Tan(d), -1, 1));
            return Physics.SolarConstant * SunLayer.DistanceFactor(day, new SimOptions()) / MathF.PI * (h * MathF.Sin(p) * MathF.Sin(d) + MathF.Cos(p) * MathF.Cos(d) * MathF.Sin(h));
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
