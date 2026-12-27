using WeatherSim.Geography;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>A 50 km stretch of coast in the path of a tsunami: which subcell, how high the water comes, and hours after the quake.</summary>
public readonly record struct TsunamiCoast(int X, int Y, float Lat, float Lon, float Height, float Hours);

/// <summary>
/// A tsunami, worked out in full the moment the quake strikes: where it goes, when it gets there and how high it is. Coasts are therefore
/// marked long before the water arrives. Runs on the 768 x 376 subcells, so it is the same on every grid size.
///
/// Very basic. The wave takes the quickest way over the sea floor, at the speed sqrt(gravity x depth). Its height at the coast follows
/// Abe's rule from measured tsunamis (1979, 1995): ten times higher for each step in magnitude, lower in proportion to the distance. Long faults
/// send most of it out sideways. Bays, reefs and the shape of the beach are ignored; they easily double or halve the height in one place.
/// </summary>
public sealed class Tsunami
{
    public const int SX = NX * Sub, SY = NY * Sub;
    /// <summary>Lowest height that counts as a warning, m, and how long after the first wave it stays in force.</summary>
    public const float Warn = 0.3f, StaysHours = 6;
    /// <summary>Height at the coast against height in 4 km deep water: the wave slows down and piles up.</summary>
    const float PilesUp = 8;

    public required Quake Quake { get; init; }
    /// <summary>Clock hour of the quake.</summary>
    public required double Start { get; init; }
    /// <summary>Hours until the first wave, per subcell. Infinite where it never comes.</summary>
    public float[] Hours { get; } = new float[SX * SY];
    /// <summary>Height of the wave, m, per subcell: in open water, not at the shore.</summary>
    public float[] AtSea { get; } = new float[SX * SY];
    public IReadOnlyList<TsunamiCoast> Coasts { get; internal set; } = [];
    public float LastHour { get; internal set; }

    public static float LatOf(int y) => -90 + (y + 0.5f) * 180 / SY;
    public static float LonOf(int x) => -180 + (x + 0.5f) * 360 / SX;
    static int XOf(float lon) => (int)((Globe.Wrap(lon) + 180) / 360 * SX) % SX;
    static int YOf(float lat) => Math.Clamp((int)((lat + 90) / 180 * SY), 0, SY - 1);

    /// <summary>Speed of the water itself as the wave passes in the open, m/s. Centimetres a second, back and forth, so it moves no water anywhere.</summary>
    public float WaterSpeed(World w, int s) => AtSea[s] * MathF.Sqrt(w.Gravity / MathF.Max(30, w.Terrain.SubDepth[s]));

    /// <param name="lift">How much of the slip lifts water: 1 where plates collide, little where they slide past each other.</param>
    /// <returns>Null if no coast gets a wave worth a warning.</returns>
    public static Tsunami? From(World w, Quake q, float lift)
    {
        var depth = w.Terrain.SubDepth;
        lift *= Physics.Saturate((70 - q.Depth) / 40);
        float strength = q.Size + MathF.Log10(MathF.Max(1e-3f, lift));
        if (strength < 6.3f) return null;

        // The fault: the plate edges around the quake, over the length a quake of this size breaks (Strasser 2010)
        float length = 1000 * MathF.Pow(10, 0.585f * q.Size - 2.477f);
        var edges = w.Options.Planet.Edges.Where(e => e.Collides && w.Size * Globe.Distance(q.Lat, q.Lon, e.Lat1, e.Lon1) < 0.5f * length).ToList();
        List<(float Lat, float Lon)> fault = [(q.Lat, q.Lon), .. edges.Select(e => (e.Lat1, e.Lon1))];
        // A long fault sends its waves out sideways. Trenches curve, so ask up to ten pieces of it which way they face.
        var faces = edges.Where((_, n) => n % (edges.Count / 10 + 1) == 0).Select(e => (e.Lat1, e.Lon1, Globe.Bearing(e.Lat1, e.Lon1, e.Lat2, e.Lon2))).ToArray();

        var t = new Tsunami { Quake = q, Start = w.Clock.Hour };
        Array.Fill(t.Hours, float.PositiveInfinity);
        var path = new float[SX * SY]; var queue = new PriorityQueue<int, float>();
        foreach (var (lat, lon) in fault)
            foreach (int s in Around(lat, lon, 45_000))
                if (depth[s] > 0 && t.Hours[s] > 0) { t.Hours[s] = 0; queue.Enqueue(s, 0); }
        if (queue.Count == 0) return null;

        var done = new bool[SX * SY]; var coasts = new List<TsunamiCoast>();
        while (queue.TryDequeue(out int s, out float hours))
        {
            if (done[s]) continue;
            done[s] = true;
            int x = s % SX, y = s / SX; float lat = LatOf(y), lon = LonOf(x);
            float height = Height(q, strength, lat, lon, path[s] + 0.25f * length, length, faces, w.Size);
            if (height < 0.5f * Warn) continue;                                       // too low to matter from here on
            t.AtSea[s] = height / PilesUp * MathF.Pow(4000f / MathF.Max(30, depth[s]), 0.25f);
            if (height >= Warn && AtLand(depth, x, y)) { coasts.Add(new(x, y, lat, lon, height, hours)); t.LastHour = hours; }
            for (int n = 0; n < Steps.Length; n++)
            {
                var (dx, dy) = Steps[n]; int yy = y + dy;
                if (yy < 0 || yy >= SY) continue;
                int to = yy * SX + (x + dx + SX) % SX;
                if (done[to] || depth[to] == 0 || !Clear(depth, x, y, dx, dy)) continue;
                float metres = w.Size * Globe.Distance(lat, lon, LatOf(yy), lon + dx * 360f / SX), sea = MathF.Max(30, 0.5f * (depth[s] + depth[to]));
                float then = hours + metres / MathF.Sqrt(w.Gravity * sea) / 3600;
                if (then < t.Hours[to]) { t.Hours[to] = then; path[to] = path[s] + metres; queue.Enqueue(to, then); }
            }
        }
        t.Coasts = coasts;
        return coasts.Count == 0 ? null : t;
    }

    static float Height(Quake q, float strength, float lat, float lon, float metres, float length, (float Lat, float Lon, float Along)[] faces, float size)
    {
        float straight = size * Globe.Distance(q.Lat, q.Lon, lat, lon);
        // On a globe waves spread out up to a quarter of the way round, then draw together again. Ridges and islands scatter them, so only partly.
        float round = metres / (size * Physics.EarthRadius), spread = size * Physics.EarthRadius * (round < 0.5f * MathF.PI ? MathF.Sin(round) : MathF.Max(0.65f, MathF.Sin(MathF.Min(MathF.PI, round))));
        // Abe: average height at the coast; the highest places get about twice that. Close to the quake there is a limit.
        float h = MathF.Min(2 * MathF.Pow(10, strength - MathF.Log10(MathF.Max(20, spread / 1000)) - 5.55f), 1.5f * MathF.Pow(10, 0.5f * strength - 3.3f));
        h *= MathF.Exp(-MathF.Max(0, metres - 10_000_000) / 20_000_000);
        if (length > 100_000 && faces.Length > 0)
        {
            float across = 0;
            foreach (var (a, o, along) in faces) { float sin = MathF.Sin(Globe.Bearing(a, o, lat, lon) - along); across += sin * sin / faces.Length; }
            h *= Physics.Lerp(1, 0.5f + 0.9f * across, Physics.Saturate(length / 600_000) * Physics.Saturate(straight / length));
        }
        // Far away, a wave that had to go round a continent has lost most of its height on the way. Close by it bends round islands easily.
        float detour = metres / MathF.Max(straight, 1), far = Physics.Saturate((metres - 1_500_000) / 3_000_000);
        return detour > 1.15f ? h * MathF.Pow(1.15f / detour, 4 * far) : h;
    }

    static IEnumerable<int> Around(float lat, float lon, float metres)
    {
        int x0 = XOf(lon), y0 = YOf(lat), r = 2, rx = Math.Min(SX / 4, (int)(r / MathF.Max(0.1f, MathF.Cos(lat * MathF.PI / 180))) + 1);
        for (int y = Math.Max(0, y0 - r); y <= Math.Min(SY - 1, y0 + r); y++)
            for (int d = -rx; d <= rx; d++)
            {
                int x = (x0 + d + SX) % SX;
                if (Globe.Distance(lat, lon, LatOf(y), LonOf(x)) <= metres) yield return y * SX + x;
            }
    }

    // Straight, diagonal and knight's moves, so that waves spread in near circles.
    static readonly (int, int)[] Steps = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1), (2, 1), (2, -1), (-2, 1), (-2, -1), (1, 2), (1, -2), (-1, 2), (-1, -2)];
    static bool Wet(short[] depth, int x, int y) => y >= 0 && y < SY && depth[y * SX + (x + SX) % SX] > 0;
    static bool Clear(short[] depth, int x, int y, int dx, int dy)
    {
        if (dx == 0 || dy == 0) return true;
        if (Math.Abs(dx) == 1 && Math.Abs(dy) == 1) return Wet(depth, x + dx, y) || Wet(depth, x, y + dy);
        return Math.Abs(dx) == 2 ? Wet(depth, x + dx / 2, y) && Wet(depth, x + dx / 2, y + dy) : Wet(depth, x, y + dy / 2) && Wet(depth, x + dx, y + dy / 2);
    }
    // The rows at the poles have sea or land beyond them on the other side, not a coast.
    static bool AtLand(short[] depth, int x, int y) => !Wet(depth, x - 1, y) || !Wet(depth, x + 1, y) || y > 0 && !Wet(depth, x, y - 1) || y < SY - 1 && !Wet(depth, x, y + 1);

    /// <summary>
    /// Energy the breaking waves leave in the sea of a 1 m wide strip of this coast, J. What arrives is half density x gravity x height^2 x speed,
    /// for about an hour of big waves.
    /// </summary>
    public static float EnergyAtCoast(float height, float gravity = Physics.Gravity) => 0.5f * Physics.RhoWater * gravity * MathF.Pow(height / PilesUp, 2) * MathF.Sqrt(gravity * 4000) * 3600;
}
