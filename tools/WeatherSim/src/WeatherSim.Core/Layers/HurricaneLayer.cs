using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>A sea area where hurricanes are looked for, in degrees. East may be beyond 180 to cross the date line.</summary>
public sealed record HurricaneBasin(string Name, float South, float North, float West, float East)
{
    /// <summary>The seas where nature makes them. The South Atlantic is left out: it is too cool and windy aloft.</summary>
    public static readonly HurricaneBasin[] Earth =
    [
        new("North Atlantic", 8, 32, -97, -18), new("East Pacific", 7, 25, -140, -84), new("West Pacific", 5, 30, 103, 180),
        new("North Indian", 5, 25, 50, 100), new("South Indian", -25, -5, 35, 135), new("South Pacific", -25, -5, 135, 210),
    ];
    public bool Contains(float lat, float lon) => lat >= South && lat <= North && (lon >= West && lon <= East || lon + 360 <= East);
}

/// <summary>One storm. Its eye is far smaller than a cell, so it is followed as a point.</summary>
public sealed class Hurricane
{
    public required string Name { get; init; }
    public required string Basin { get; init; }
    public float Lat { get; internal set; }
    public float Lon { get; internal set; }
    /// <summary>Strongest sustained wind near the eye, m/s, and the strongest so far.</summary>
    public float Wind { get; internal set; }
    public float Peak { get; internal set; }
    public int Hours { get; internal set; }
    public bool OverLand { get; internal set; }
    /// <summary>What it felt last hour: how fast it moves (m/s), wind shear (m/s), sea temperature (C) and humidity halfway up.</summary>
    public float MoveEast { get; internal set; }
    public float MoveNorth { get; internal set; }
    public float Shear { get; internal set; }
    public float Sea { get; internal set; }
    public float Humidity { get; internal set; }
    /// <summary>Where it has been, every six hours.</summary>
    public List<(float Lat, float Lon, float Wind)> Track { get; } = [];

    /// <summary>Saffir-Simpson category, 1 to 5. 0 = tropical storm, -1 = weaker than that.</summary>
    public int Category => CategoryOf(Wind);
    public static int CategoryOf(float wind) => wind switch { >= 70 => 5, >= 58 => 4, >= 50 => 3, >= 43 => 2, >= 33 => 1, >= 17.5f => 0, _ => -1 };
    /// <summary>Pressure in the eye, hPa (Atkinson and Holliday 1977).</summary>
    public float Pressure => 1010 - MathF.Pow(Wind * 1.944f / 6.7f, 1 / 0.644f);

    /// <summary>Distance from the eye to the strongest wind, and to where the storm ends, m.</summary>
    public const float EyeWall = 40_000f, Reach = 900_000f;
    /// <summary>Wind around the eye at this distance, m/s: rises to the eye wall, then falls with the square root of distance.</summary>
    public float WindAt(float metres) => Profile(metres, EyeWall);
    internal float Profile(float r, float calm)
    {
        float v = Wind * MathF.Sqrt(EyeWall / MathF.Max(r, calm)) * MathF.Min(1, r / calm);
        return v * Physics.Saturate((Reach - r) / (0.4f * Reach));
    }
    /// <summary>East and north distance from the eye, m.</summary>
    public (float East, float North) Offset(float lat, float lon)
    {
        float d = ((lon - Lon) % 360 + 540) % 360 - 180;
        return (d * HurricaneLayer.Degree * MathF.Cos(0.5f * (lat + Lat) * MathF.PI / 180), (lat - Lat) * HurricaneLayer.Degree);
    }
}

/// <summary>
/// Hurricanes. The eye of one is about 50 km wide and a cell 200, so the weather itself cannot make them. This layer looks for places where one could
/// form, flags the cell with the eye, and follows it: the simulated winds carry it, the simulated sea feeds it, and it spins up the air of the cells
/// around it. Rain, waves of evaporation and the cold wake in the sea then follow from that wind by themselves.
///
/// Where and when is not scripted beyond the six sea areas in <see cref="HurricaneBasin"/>. Birth needs a warm sea, damp air halfway up, wind that is
/// much the same at all heights, and air that already turns (Gray 1968). Which of the suitable cells gets the storm is drawn by lot.
/// </summary>
public sealed class HurricaneLayer : ILayer
{
    public string Name => "Hurricanes";
    public Cadence Every => Cadence.Hourly;

    internal const float Degree = Physics.EarthRadius * MathF.PI / 180;
    /// <summary>Births per hour and m2 of sea where everything is right. Tuned to give roughly as many storms a year as nature.</summary>
    const float BirthRate = 4.6e-15f;
    const float FirstWind = 13f, Gone = 11f, Apart = 1_200_000f;
    /// <summary>Levels that carry a storm along, about 1.5 to 7 km up, and the two whose difference is the shear.</summary>
    const int CarryTop = 3, CarryBottom = 6, High = 2, Low = 6, Middle = 4;

    public bool Idle(World w) => !w.Options.Hurricanes && w.Hurricanes.Count == 0;
    public IEnumerable<float[]> Reads(World w) => [.. w.U, .. w.V, .. w.Theta, .. w.Q, w.Ps, w.ExnerS, w.SeaT];
    public IEnumerable<float[]> Writes(World w) => w.Hurricanes.Count == 0 ? [] : [.. w.U, .. w.V, .. w.Theta];

    public void Update(World w)
    {
        if (!w.Options.Hurricanes) { if (w.Hurricanes.Count > 0) { w.Hurricanes.Clear(); Array.Clear(w.HurricaneCentre); } return; }
        Birth(w);
        foreach (var s in w.Hurricanes) { Follow(w, s); SpinUp(w, s); }
        w.Hurricanes.RemoveAll(s => s.Wind < Gone || MathF.Abs(s.Lat) > 55);
        Array.Clear(w.HurricaneCentre);
        foreach (var s in w.Hurricanes) w.HurricaneCentre[CellAt(s.Lat, s.Lon)] = true;
    }

    /// <summary>Starts a storm by hand, for experiments.</summary>
    public static Hurricane Plant(World w, float lat, float lon, float wind, string name = "Planted")
    {
        var s = new Hurricane { Name = name, Basin = HurricaneBasin.Earth.FirstOrDefault(b => b.Contains(lat, lon))?.Name ?? "", Lat = lat, Lon = lon, Wind = wind, Peak = wind };
        s.Track.Add((lat, lon, wind)); w.Hurricanes.Add(s);
        return s;
    }

    // --- birth ---

    void Birth(World w)
    {
        if (w.Clock.Now.Year != w.HurricaneYear) { w.HurricaneYear = w.Clock.Now.Year; w.HurricanesBorn = 0; }
        var dice = new Random(unchecked(w.Options.Seed * 7919 + (int)w.Clock.Hour));       // the same world always gets the same storms
        double lot = dice.NextDouble(), sum = 0;
        for (int j = 1; j < NY - 1; j++)
        {
            float lat = LatDeg(j);
            if (MathF.Abs(lat) > 33) continue;
            for (int i = 0; i < NX; i++)
            {
                float lon = LonDeg(i);
                if (HurricaneBasin.Earth.FirstOrDefault(b => b.Contains(lat, lon)) is not { } basin) continue;
                sum += Chance(w, i, j) * BirthRate * Area[j];
                if (lot >= sum) continue;
                float a = lat + ((float)dice.NextDouble() - 0.5f) * 180 / NY, o = lon + ((float)dice.NextDouble() - 0.5f) * 360 / NX;
                if (w.Hurricanes.TrueForAll(s => { var (x, y) = s.Offset(a, o); return x * x + y * y > Apart * Apart; }))
                    Plant(w, a, o, FirstWind, $"{basin.Name} {w.HurricaneYear}-{++w.HurricanesBorn}");
                return;
            }
        }
    }

    /// <summary>How good this cell is for a new storm, 0 to 1. Every condition can veto it.</summary>
    public static float Chance(World w, int i, int j)
    {
        int c = C(i, j), f = F(i, j);
        if (w.Terrain.LandFraction[c] > 0.1f) return 0;
        float warm = Physics.Saturate((w.SeaT[f] - Physics.Freezing - 26f) / 2.5f);
        if (warm == 0) return 0;
        float calm = Physics.Saturate((15f - Apartness(w, f)) / 10f), damp = Physics.Saturate((Moist(w, f) - 0.4f) / 0.3f);
        if (calm * damp == 0) return 0;
        float turn = (w.WindNorth(Low, F(i + 1, j)) - w.WindNorth(Low, F(i - 1, j))) / (2 * Dx[j]) - (w.WindEast(Low, f + Stride) - w.WindEast(Low, f - Stride)) / (2 * Dy);
        return warm * calm * damp * Physics.Saturate(turn * MathF.Sign(LatDeg(j)) / 3e-5f);
    }

    static float Apartness(World w, int f)
    {
        float e = w.WindEast(High, f) - w.WindEast(Low, f), n = w.WindNorth(High, f) - w.WindNorth(Low, f);
        return MathF.Sqrt(e * e + n * n);
    }
    static float Moist(World w, int f) => w.Q[Middle][f] / Physics.Qsat(w.ThetaToT(Middle, f), World.Mid[Middle] * w.Ps[f]);

    // --- life ---

    static void Follow(World w, Hurricane s)
    {
        // The air around the storm, 300 to 900 km from the eye. Its own winds cancel out over the ring.
        double area = 0, e = 0, n = 0, eShear = 0, nShear = 0, damp = 0;
        foreach (var (i, j, r) in Near(s))
        {
            if (r < 300_000) continue;
            int f = F(i, j); double a = Area[j], thick = 0, ce = 0, cn = 0;
            for (int k = CarryTop; k <= CarryBottom; k++) { ce += World.Thick[k] * w.WindEast(k, f); cn += World.Thick[k] * w.WindNorth(k, f); thick += World.Thick[k]; }
            area += a; e += a * ce / thick; n += a * cn / thick;
            eShear += a * (w.WindEast(High, f) - w.WindEast(Low, f)); nShear += a * (w.WindNorth(High, f) - w.WindNorth(Low, f)); damp += a * Moist(w, f);
        }
        s.Shear = (float)(Math.Sqrt(eShear * eShear + nShear * nShear) / area); s.Humidity = (float)(damp / area);
        // Storms also push themselves west and toward the pole, because the Coriolis effect grows with latitude (beta drift).
        float drift = w.Options.Rotation ? 1.4f : 0;
        s.MoveEast = (float)(e / area) - drift; s.MoveNorth = (float)(n / area) + drift * MathF.Sign(s.Lat);
        s.Lat += s.MoveNorth * 3600 / Degree;
        s.Lon = ((s.Lon + s.MoveEast * 3600 / (Degree * MathF.Cos(s.Lat * MathF.PI / 180)) + 180) % 360 + 360) % 360 - 180;

        int cell = CellAt(s.Lat, s.Lon), here = F(ColOf(s.Lon), RowOf(s.Lat));
        int tile = w.Terrain.TileAt(Math.Clamp((int)((s.Lon + 180) / 360 * NX * Sub), 0, NX * Sub - 1), Math.Clamp((int)((s.Lat + 90) / 180 * NY * Sub), 0, NY * Sub - 1));
        s.OverLand = w.Terrain.TileIsLand[tile] || w.Terrain.LandFraction[cell] >= 0.97f;
        if (s.OverLand)
            s.Wind -= 0.095f * MathF.Max(0.5f, s.Wind - 13.7f);                    // dies within a day or two over land (Kaplan and DeMaria 1995)
        else
        {
            s.Sea = w.SeaT[here] - Physics.Freezing;
            // Growth towards the strongest storm this sea can feed (DeMaria and Kaplan 1994; DeMaria 2009)
            float most = 28.2f + 55.8f * MathF.Exp(0.1813f * (s.Sea - 30)), growth = 0.032f * (1 - s.Shear / 15f);
            if (growth > 0) growth *= Physics.Saturate((s.Humidity - 0.35f) / 0.25f);
            growth = MathF.Max(-0.06f, growth - 0.01f * MathF.Max(0, 26 - s.Sea));
            s.Wind += s.Wind * (growth - MathF.Pow(s.Wind / most, 2.5f) / 24);
        }
        s.Peak = MathF.Max(s.Peak, s.Wind);
        if (++s.Hours % 6 == 0) s.Track.Add((s.Lat, s.Lon, s.Wind));
    }

    /// <summary>
    /// Pulls the air around the eye toward the storm's winds: fully below 6 km, fading out above. The grid cannot hold the narrow eye wall, so the
    /// strongest wind it sees sits one cell out and is weaker. The energy comes out of the heat of the same air, so none is made.
    /// </summary>
    static void SpinUp(World w, Hurricane s)
    {
        float calm = MathF.Max(Hurricane.EyeWall, 0.8f * Dy), spin = MathF.Sign(s.Lat) * w.Spin;
        float carryE = s.MoveEast, carryN = s.MoveNorth;
        foreach (var (i, j, _) in Near(s))
        {
            int f = F(i, j);
            for (int side = 0; side < 2; side++)
            {
                if (side == 1 && j == NY - 1) continue;
                var (x, y) = side == 0 ? s.Offset(LatDeg(j), LonDeg(i) + 180f / NX) : s.Offset(LatDeg(j) + 90f / NY, LonDeg(i));
                float r = MathF.Sqrt(x * x + y * y) + 1, v = s.Profile(r, calm);
                if (v < 0.5f) continue;
                float want = side == 0 ? carryE - spin * v * y / r : carryN + spin * v * x / r, pull = 0.5f * Physics.Saturate(v / 8);
                for (int k = 1; k < World.Levels; k++)
                {
                    float share = pull * Physics.Saturate((World.Mid[k] - 0.2f) / 0.3f);
                    if (share == 0) continue;
                    var wind = side == 0 ? w.U[k] : w.V[k];
                    float was = wind[f], now = was + share * (want - was);
                    wind[f] = now;
                    w.Theta[k][f] -= 0.5f * (now * now - was * was) / Physics.Cp / (World.ExnerK[k] * w.ExnerS[f]);
                }
            }
        }
        int j0 = Math.Max(0, RowOf(s.Lat - 10)), j1 = Math.Min(NY - 1, RowOf(s.Lat + 10));
        for (int k = 0; k < World.Levels; k++) for (int j = j0; j <= j1; j++) { FillHalo(w.U[k], j); FillHalo(w.V[k], j); FillHalo(w.Theta[k], j); }
    }

    /// <summary>Cells with their centre within reach of the eye, and the distance in m.</summary>
    static IEnumerable<(int I, int J, float Distance)> Near(Hurricane s)
    {
        float reach = Hurricane.Reach + Dy; int j0 = RowOf(s.Lat - reach / Degree), j1 = RowOf(s.Lat + reach / Degree), mid = ColOf(s.Lon);
        for (int j = j0; j <= j1; j++)
        {
            int half = Math.Min(NX / 2 - 1, (int)(reach / Dx[j]) + 1);
            for (int d = -half; d <= half; d++)
            {
                int i = (mid + d + NX) % NX; var (x, y) = s.Offset(LatDeg(j), LonDeg(i)); float r = MathF.Sqrt(x * x + y * y);
                if (r <= reach) yield return (i, j, r);
            }
        }
    }
}
