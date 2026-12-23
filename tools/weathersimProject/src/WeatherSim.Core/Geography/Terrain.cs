using System.IO.Compression;
using System.Runtime.InteropServices;
using WeatherSim.Grid;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Geography;

/// <summary>
/// The ground the weather runs over. A cell is land or ocean. Cells on coastlines and in mountains are refined
/// into 4 x 4 subcells ("tiles"), each with its own height, surface type, temperature, soil and snow.
/// </summary>
public sealed class Terrain
{
    const int SX = NX * Sub, SY = NY * Sub;

    public readonly bool[] IsLand = new bool[Cells];
    public readonly float[] LandFraction = new float[Cells];
    /// <summary>Tiles of cell c are [TileStart[c], TileStart[c + 1]): one if uniform, 16 if refined.</summary>
    public readonly int[] TileStart = new int[Cells + 1];
    public readonly int TileCount;
    public readonly bool[] TileIsLand;
    public readonly bool[] TileIsIceSheet;
    public readonly float[] TileHeight;             // m above sea level, current
    public readonly float[] TileSlopeX, TileSlopeY; // rise per metre eastward / northward
    public readonly short[] TileRange;              // index into Ranges, or -1
    public readonly List<MountainRange> Ranges;

    /// <summary>Cell-mean height the atmosphere flows over.</summary>
    public readonly float[] Height = new float[Cells];
    public readonly float[] Roughness = new float[Cells];
    /// <summary>Crest height (m) of the wall on each cell's east / north face. Zero where no range stands.</summary>
    public readonly float[] WallEast = new float[FieldSize], WallNorth = new float[FieldSize];
    public int Version { get; private set; }

    readonly float[] _fullHeight;

    public Terrain(SimOptions options)
    {
        Ranges = MountainRange.Earth();
        foreach (var r in Ranges)
            if (options.RemovedRanges.Contains(r.Name) || options.RemoveAllMountains) { r.Enabled = false; r.Standing = 0; }

        var (elev, land) = LoadEarth();
        if (options.AllOcean) { Array.Clear(elev); Array.Clear(land); }

        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                float f = 0;
                for (int k = 0; k < Sub * Sub; k++) f += land[SubIndex(i, j, k)] / 255f;
                LandFraction[C(i, j)] = f / (Sub * Sub);
            }
        if (!options.AllOcean)
            // Central America is narrower than a cell; keep the Pacific and Atlantic apart.
            foreach (var (lat, lon) in new[] { (8.6f, -79.7f), (8.6f, -81.6f), (10.5f, -84f) })
                LandFraction[CellAt(lat, lon)] = MathF.Max(LandFraction[CellAt(lat, lon)], 0.55f);

        var tileLand = new List<bool>(); var tileH = new List<float>(); var tileRange = new List<short>();
        var tileIce = new List<bool>(); var sx = new List<float>(); var sy = new List<float>();
        var rangeCells = new HashSet<int>[Ranges.Count];
        for (int r = 0; r < Ranges.Count; r++) rangeCells[r] = [];
        Span<short> range = stackalloc short[Sub * Sub];

        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                int c = C(i, j);
                IsLand[c] = LandFraction[c] > 0.5f;
                TileStart[c] = tileLand.Count;
                float lo = float.MaxValue, hi = float.MinValue; int wet = 0; bool inRange = false;
                for (int k = 0; k < Sub * Sub; k++)
                {
                    int s = SubIndex(i, j, k);
                    bool isLand = land[s] >= 128;
                    if (!isLand) wet++;
                    float h = isLand ? MathF.Max(1, elev[s]) : 0;
                    lo = MathF.Min(lo, h); hi = MathF.Max(hi, h);
                    range[k] = isLand ? FindRange(s, h) : (short)-1;
                    if (range[k] >= 0) { inRange = true; rangeCells[range[k]].Add(c); }
                }
                bool refine = inRange || wet is > 0 and < Sub * Sub || hi - lo > 300;
                for (int k = 0; k < (refine ? Sub * Sub : 1); k++)
                {
                    int s = SubIndex(i, j, k);
                    bool isLand = refine ? land[s] >= 128 : IsLand[c];
                    float h = refine ? MathF.Max(1, elev[s]) : (lo + hi) / 2;
                    tileLand.Add(isLand);
                    tileH.Add(isLand ? h : 0);
                    tileRange.Add(refine ? range[k] : (short)-1);
                    tileIce.Add(isLand && IsIceSheet(LatDeg(j), LonDeg(i), h));
                    sx.Add(0); sy.Add(0);
                }
            }
        TileStart[Cells] = TileCount = tileLand.Count;
        TileIsLand = [.. tileLand]; _fullHeight = [.. tileH]; TileRange = [.. tileRange]; TileIsIceSheet = [.. tileIce];
        TileHeight = new float[TileCount]; TileSlopeX = [.. sx]; TileSlopeY = [.. sy];
        for (int r = 0; r < Ranges.Count; r++) Ranges[r].CellCount = rangeCells[r].Count;
        Rebuild();
    }

    static bool IsIceSheet(float lat, float lon, float h) =>
        lat < -62 || lat > 59 && lon is > -73 and < -12 && h > 500 && !(lat < 67 && lon > -25) && !(lon < -56 && lat < 74);

    static int SubIndex(int i, int j, int k) => (j * Sub + k / Sub) * SX + i * Sub + k % Sub;

    short FindRange(int s, float h)
    {
        float lat = -90 + (s / SX + 0.5f) * 180f / SY, lon = -180 + (s % SX + 0.5f) * 360f / SX;
        for (short r = 0; r < Ranges.Count; r++)
            if (h >= Ranges[r].MinElevation && Ranges[r].Contains(lat, lon)) return r;
        return -1;
    }

    static (short[] Elevation, byte[] Land) LoadEarth()
    {
        using var raw = typeof(Terrain).Assembly.GetManifestResourceStream("earth.bin.gz")!;
        using var gz = new GZipStream(raw, CompressionMode.Decompress);
        var bytes = new byte[SX * SY * 3];
        gz.ReadExactly(bytes);
        return (MemoryMarshal.Cast<byte, short>(bytes.AsSpan(0, SX * SY * 2)).ToArray(), bytes[(SX * SY * 2)..]);
    }

    /// <summary>Which tile covers subcell (sx, sy) of the 768 x 376 map.</summary>
    public int TileAt(int x, int y)
    {
        int c = C(x / Sub, y / Sub), start = TileStart[c];
        return TileStart[c + 1] - start == 1 ? start : start + y % Sub * Sub + x % Sub;
    }

    /// <summary>Raises or lowers toggled ranges by a small step. Returns true if the ground moved.</summary>
    public bool MoveRanges(float step)
    {
        bool moved = false;
        foreach (var r in Ranges)
        {
            float goal = r.Enabled ? 1 : 0;
            if (r.Standing == goal) continue;
            r.Standing = goal > r.Standing ? MathF.Min(goal, r.Standing + step) : MathF.Max(goal, r.Standing - step);
            moved = true;
        }
        if (moved) Rebuild();
        return moved;
    }

    public void Rebuild()
    {
        Version++;
        for (int t = 0; t < TileCount; t++)
        {
            float full = _fullHeight[t];
            float s = TileRange[t] >= 0 ? Ranges[TileRange[t]].Standing : 1;
            float flat = MathF.Min(full, MountainRange.PlainsHeight);
            TileHeight[t] = flat + (full - flat) * s;
        }

        var raw = new float[Cells];
        for (int c = 0; c < Cells; c++)
        {
            int a = TileStart[c], b = TileStart[c + 1];
            float mean = 0, sq = 0;
            for (int t = a; t < b; t++) { mean += TileHeight[t]; sq += TileHeight[t] * TileHeight[t]; }
            mean /= b - a;
            raw[c] = mean;
            Roughness[c] = MathF.Sqrt(MathF.Max(0, sq / (b - a) - mean * mean));
        }
        // One smoothing pass: single-cell spikes would ring in the wind field.
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                float sum = 0, w = 0;
                for (int dj = -1; dj <= 1; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        if (j + dj < 0 || j + dj >= NY) continue;
                        float k = (dj == 0 ? 2 : 1) * (di == 0 ? 2 : 1);
                        sum += k * raw[C((i + di + NX) % NX, j + dj)]; w += k;
                    }
                Height[C(i, j)] = 0.35f * raw[C(i, j)] + 0.65f * sum / w;
            }

        // Match the terrain to what the polar filter lets the wind see, or the air ripples over it.
        for (int j = 0; j < NY; j++)
        {
            PolarFilter.Detail.Apply(Height, C(0, j), j);
            for (int n = 0; n < 3; n++) PolarFilter.Waves.Apply(Height, C(0, j), j);
        }
        for (int c = 0; c < Cells; c++) Height[c] = MathF.Max(0, Height[c]);

        float H(int x, int y) => TileHeight[TileAt((x + SX) % SX, Math.Clamp(y, 0, SY - 1))];
        for (int j = 0; j < NY; j++)
        {
            float dx = Dx[j] / Sub, dy = Dy / Sub;
            for (int i = 0; i < NX; i++)
            {
                int c = C(i, j), start = TileStart[c];
                if (TileStart[c + 1] - start == 1) continue;
                for (int k = 0; k < Sub * Sub; k++)
                {
                    int x = i * Sub + k % Sub, y = j * Sub + k / Sub;
                    TileSlopeX[start + k] = (H(x + 1, y) - H(x - 1, y)) / (2 * dx);
                    TileSlopeY[start + k] = (H(x, y + 1) - H(x, y - 1)) / (2 * dy);
                }
            }
        }
        BuildWalls(H);
    }

    /// <summary>
    /// A wall's crest is the highest ground met when crossing from one cell centre to the next, averaged over the
    /// four subcell lanes. Only named, standing ranges make walls.
    /// </summary>
    void BuildWalls(Func<int, int, float> h)
    {
        bool Mountain(int x, int y) => TileRange[TileAt((x + SX) % SX, Math.Clamp(y, 0, SY - 1))] >= 0;
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                float east = 0, north = 0;
                for (int lane = 0; lane < Sub; lane++)
                {
                    float e = 0, n = 0;
                    for (int s = 0; s < Sub; s++)
                    {
                        int x = i * Sub + Sub / 2 + s, y = j * Sub + lane;
                        if (Mountain(x, y)) e = MathF.Max(e, h(x, y));
                        x = i * Sub + lane; y = j * Sub + Sub / 2 + s;
                        if (Mountain(x, y)) n = MathF.Max(n, h(x, y));
                    }
                    east += e / Sub; north += n / Sub;
                }
                WallEast[F(i, j)] = east; WallNorth[F(i, j)] = north;
            }
    }
}
