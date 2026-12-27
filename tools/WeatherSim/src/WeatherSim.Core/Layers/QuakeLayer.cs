using WeatherSim.Geography;
using WeatherSim.Grid;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>An earthquake. Depth in km, Hour is the clock hour it struck.</summary>
public sealed record Quake(string Zone, float Lat, float Lon, float Size, float Depth, long Hour)
{
    /// <summary>The tsunami it caused, or null.</summary>
    public Tsunami? Tsunami { get; internal set; }
}

/// <summary>An eruption. Size is the explosivity index (VEI), 2 to 8: each step throws out ten times more. Pinatubo 1991 was a 6.</summary>
public sealed record Eruption(string Volcano, string Zone, float Lat, float Lon, int Size, long Hour)
{
    /// <summary>How long it blows ash into the air, hours. Nothing for size 2, which only marks the map.</summary>
    public int Lasts => Size switch { <= 2 => 0, 3 => 6, 4 => 12, 5 => 24, 6 => 36, 7 => 60, _ => 120 };
    /// <summary>Ash that stays up for days, as the area it would cover with optical depth 1, m2.</summary>
    internal float Ash => Size <= 2 ? 0 : MathF.Pow(10, 8 + Size);
}

/// <summary>
/// Earthquakes at sea along the plate edges, and volcanoes. Pure chance: every hour each zone in <see cref="QuakeZone"/> gets a draw with its own
/// percentages, which come from what really happened there. No stress builds up and quakes do not set off others.
///
/// A quake that lifts the sea floor makes a <see cref="Tsunami"/>. It is worked out at once, and every cell with a coast in its path gets a warning
/// with height and arrival time: <see cref="World.TsunamiHeight"/> and <see cref="World.TsunamiArrives"/>. An eruption of size 3 or more puts ash in
/// the air, which drifts with the wind, falls or rains out over some days, and takes sunlight away in <see cref="RadiationLayer"/>.
/// </summary>
public sealed class QuakeLayer : ILayer
{
    public string Name => "Quakes and volcanoes";
    public Cadence Every => Cadence.Hourly;

    /// <summary>Days an event stays in the lists.</summary>
    const int Remember = 30;
    /// <summary>Levels whose wind carries the ash, about 5 to 10 km up, and the days until two thirds has fallen.</summary>
    const int Top = 2, Bottom = 4;
    const float FallDays = 4f;
    /// <summary>Share of a breaking tsunami's energy that mixes the sea instead of ending as heat and moved sand. A guess; for wind waves it is a few percent.</summary>
    const float Mixes = 0.05f;
    readonly float[] _next = new float[Cells];

    public bool Idle(World w) => !w.Options.Quakes && w.Quakes.Count + w.Eruptions.Count + w.Tsunamis.Count == 0 && !w.AshInAir;
    public IEnumerable<float[]> Reads(World w) => [.. w.U[Top..(Bottom + 1)], .. w.V[Top..(Bottom + 1)], w.Rain, w.Snow, w.Ash, w.WindStir];
    public IEnumerable<float[]> Writes(World w) => [w.Ash, w.WindStir];

    public void Update(World w)
    {
        if (w.Options.Quakes)
        {
            var dice = new Dice(w.Options.Seed, w.Clock.Hour);
            foreach (var z in w.Options.Planet.Zones)
            {
                if (RollQuake(dice, z, w.Options.QuakeRate, w.Terrain) is { } q) Strike(w, q.Lat, q.Lon, q.Size, q.Depth, q.Lift);
                if (RollEruption(dice, z, w.Options.QuakeRate) is { } e) Erupt(w, e.Volcano, e.Size);
            }
        }
        if (w.Quakes.Count + w.Eruptions.Count + w.Tsunamis.Count == 0 && !w.AshInAir) return;
        w.Quakes.RemoveAll(q => w.Clock.Hour - q.Hour > Remember * 24); w.Eruptions.RemoveAll(e => w.Clock.Hour - e.Hour > Remember * 24);
        MoveAsh(w);
        Waves(w);
    }

    // --- chance ---

    /// <summary>One hour's draw for a zone: a quake at sea, or nothing. Small ones are ten times more common for each step down in magnitude.</summary>
    public static (float Lat, float Lon, float Size, float Depth, float Lift)? RollQuake(Dice dice, QuakeZone z, float rate, Terrain ground)
    {
        if (dice.Next() >= z.QuakePercent / 100 / 24 * rate) return null;
        double total = z.Edges.Sum(e => e.Weight);
        for (int n = 0; n < 40; n++)
        {
            float lat, lon, largest = z.LargestQuake, lift = 1, near = 0.2f;
            if (total > 0)
            {
                double pick = dice.Next() * total; PlateEdge edge = z.Edges[^1];
                foreach (var e in z.Edges) if ((pick -= e.Weight) < 0) { edge = e; break; }
                lat = edge.Lat1; lon = edge.Lon1; largest = MathF.Min(largest, edge.Largest); lift = edge.Collides ? 1 : 0.1f; if (edge.Kind == "SUB") near = 0.9f;
            }
            else if (z.Volcanoes.Count > 0) { var v = z.Volcanoes[(int)(dice.Next() * z.Volcanoes.Count)]; lat = v.Lat; lon = v.Lon; near = 0.7f; }     // Hawaii: far from any edge
            else return null;
            lat += near * (float)(2 * dice.Next() - 1); lon = Globe.Wrap(lon + near * (float)(2 * dice.Next() - 1) / MathF.Cos(lat * MathF.PI / 180));
            if (!ground.IsSea(lat, lon)) continue;
            float size = 6 - MathF.Log10(1 - (float)dice.Next() * (1 - MathF.Pow(10, 6 - largest)));
            return (lat, lon, size, 10 + 60 * (float)dice.Next(), lift);
        }
        return null;
    }

    /// <summary>One hour's draw for a zone: an eruption, or nothing. About one in five is a 3 or more, and each step above that is six times rarer, as since 1900.</summary>
    public static (Volcano Volcano, int Size)? RollEruption(Dice dice, QuakeZone z, float rate)
    {
        if (dice.Next() >= z.EruptionPercent / 100 / 24 * rate || z.Volcanoes.Count == 0) return null;
        double pick = dice.Next() * z.Volcanoes.Sum(v => v.Weight); var volcano = z.Volcanoes[^1];
        foreach (var v in z.Volcanoes) if ((pick -= v.Weight) < 0) { volcano = v; break; }
        int size = 2; while (size < z.LargestEruption && dice.Next() < (size == 2 ? 0.22 : 0.16)) size++;
        return (volcano, size);
    }

    // --- by hand ---

    /// <summary>Makes the earth shake here and now, whether or not random quakes are on. A tsunami follows by itself if it is strong, shallow and at sea.</summary>
    public static Quake Strike(World w, float lat, float lon, float size, float depth = 20, float lift = 1)
    {
        lat = Math.Clamp(lat, -89, 89); lon = Globe.Wrap(lon); size = Math.Clamp(size, 1, 9.5f);
        var q = new Quake(w.Options.Planet.ZoneAt(lat, lon)?.Name ?? "", lat, lon, size, depth, w.Clock.Hour);
        w.Quakes.Add(q);
        if ((q.Tsunami = Layers.Tsunami.From(w, q, lift)) is { } t) { w.Tsunamis.Add(t); Warn(w); }
        return q;
    }

    public static Eruption Erupt(World w, Volcano v, int size) => Erupt(w, v.Lat, v.Lon, size, v.Name);
    public static Eruption Erupt(World w, float lat, float lon, int size, string name = "New volcano")
    {
        lat = Math.Clamp(lat, -89, 89); lon = Globe.Wrap(lon);
        var e = new Eruption(name, w.Options.Planet.ZoneAt(lat, lon)?.Name ?? "", lat, lon, Math.Clamp(size, 2, 8), w.Clock.Hour);
        w.Eruptions.Add(e);
        return e;
    }

    // --- tsunamis ---

    static void Waves(World w)
    {
        if (w.Tsunamis.Count == 0) return;
        foreach (var t in w.Tsunamis)
        {
            float now = (float)(w.Clock.Hour - t.Start);
            foreach (var c in t.Coasts)
                if ((int)c.Hours == (int)now) Stir(w, c);
        }
        w.Tsunamis.RemoveAll(t => w.Clock.Hour - t.Start > t.LastHour + Layers.Tsunami.StaysHours);
        Warn(w);
    }

    /// <summary>Breaking waves mix the coastal sea, which brings up cooler water. Uses the same work store as the wind.</summary>
    static void Stir(World w, TsunamiCoast c)
    {
        int i = c.X / Sub, j = c.Y / Sub;
        w.WindStir[F(i, j)] += Mixes * Layers.Tsunami.EnergyAtCoast(c.Height, w.Gravity) * (Dy / Sub) / Area[j] / w.Size / Physics.RhoWater;
    }

    /// <summary>Marks every cell with a coast that still has a wave coming: the sea cell and the land behind it.</summary>
    static void Warn(World w)
    {
        Array.Clear(w.TsunamiHeight); Array.Clear(w.TsunamiArrives);
        foreach (var t in w.Tsunamis)
            foreach (var c in t.Coasts)
            {
                if (w.Clock.Hour - t.Start > c.Hours + Layers.Tsunami.StaysHours) continue;
                int last = -1;
                for (int n = 0; n < 5; n++)
                {
                    int x = (c.X + (n == 1 ? 1 : n == 2 ? -1 : 0) + Layers.Tsunami.SX) % Layers.Tsunami.SX, y = Math.Clamp(c.Y + (n == 3 ? 1 : n == 4 ? -1 : 0), 0, Layers.Tsunami.SY - 1), cell = C(x / Sub, y / Sub);
                    if (cell == last || n > 0 && w.Terrain.SubDepth[y * Layers.Tsunami.SX + x] > 0) continue;
                    last = cell;
                    double arrives = t.Start + c.Hours;
                    if (w.TsunamiHeight[cell] == 0 || arrives < w.TsunamiArrives[cell]) w.TsunamiArrives[cell] = arrives;
                    w.TsunamiHeight[cell] = MathF.Max(w.TsunamiHeight[cell], c.Height);
                }
            }
    }

    // --- ash ---

    void MoveAsh(World w)
    {
        foreach (var e in w.Eruptions)
            if (w.Clock.Hour - e.Hour < e.Lasts) { Blow(w, e); w.AshInAir = true; }
        if (!w.AshInAir) return;
        // Look back along the wind to where the air came from an hour ago
        double was = Total(w.Ash);
        Rows.Parallel((j0, j1) =>
        {
            for (int j = j0; j < j1; j++)
                for (int i = 0; i < NX; i++)
                {
                    int f = F(i, j); float e = 0, n = 0;
                    for (int k = Top; k <= Bottom; k++) { e += w.WindEast(k, f) / 3; n += w.WindNorth(k, f) / 3; }
                    float x = i - e * 3600 / (w.Size * MathF.Max(Dx[j], 0.1f * Dy)), y = Math.Clamp(j - n * 3600 / (w.Size * Dy), 0, NY - 1.001f);
                    int xi = (int)MathF.Floor(x), yi = (int)y; float a = x - xi, b = y - yi; int l = (xi % NX + NX) % NX, r = (l + 1) % NX;
                    _next[C(i, j)] = (w.Ash[C(l, yi)] * (1 - a) + w.Ash[C(r, yi)] * a) * (1 - b) + (w.Ash[C(l, yi + 1)] * (1 - a) + w.Ash[C(r, yi + 1)] * a) * b;
                }
        });
        double now = Total(_next); float keep = (now > 0 ? (float)Math.Clamp(was / now, 0.5, 2) : 1) * MathF.Exp(-1 / (24 * FallDays)); bool any = false;
        for (int c = 0; c < Cells; c++)
        {
            float ash = _next[c] * keep * (1 - MathF.Min(0.3f, 0.05f * w.Precip(c)));
            w.Ash[c] = ash < 0.002f ? 0 : ash; any |= ash >= 0.002f;
        }
        w.AshInAir = any;
    }

    static double Total(float[] a) { double s = 0; for (int c = 0; c < Cells; c++) s += a[c] * Area[c / NX]; return s; }

    static void Blow(World w, Eruption e)
    {
        float reach = 120_000 * (e.Size - 1) / w.Size, sum = 0; int span = (int)(2 * reach / Dy) + 1, j0 = RowOf(e.Lat), i0 = ColOf(e.Lon);
        for (int pass = 0; pass < 2; pass++)
            for (int j = Math.Max(0, j0 - span); j <= Math.Min(NY - 1, j0 + span); j++)
            {
                int wide = Math.Min(NX / 2 - 1, (int)(2 * reach / Dx[j]) + 1);
                for (int d = -wide; d <= wide; d++)
                {
                    int i = (i0 + d + NX) % NX; float r = Globe.Distance(e.Lat, e.Lon, LatDeg(j), LonDeg(i)) / reach, share = r > 2 ? 0 : MathF.Exp(-r * r);
                    if (pass == 0) sum += share * Area[j]; else w.Ash[C(i, j)] += e.Ash / e.Lasts * share / sum;
                }
            }
    }
}

/// <summary>Random numbers that depend only on the seed and the hour, so the same world always gets the same events. (SplitMix64)</summary>
public sealed class Dice(int seed, long hour)
{
    ulong _state = unchecked((ulong)hour * 0x9E3779B97F4A7C15UL ^ (ulong)seed * 0xD1B54A32D192ED03UL);
    public double Next()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ z >> 30) * 0xBF58476D1CE4E5B9UL; z = (z ^ z >> 27) * 0x94D049BB133111EBUL;
        return ((z ^ z >> 31) >> 11) * (1.0 / (1UL << 53));
    }
}
