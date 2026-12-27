using WeatherSim.Grid;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Geography;

/// <summary>
/// The ground the weather runs over. A cell is land or ocean. Cells on coastlines and in mountains are refined
/// into 4 x 4 subcells ("tiles", fewer on finer grids), each with its own height, surface type, temperature, soil and snow.
/// </summary>
public sealed class Terrain
{
    const int SX = NX * Sub, SY = NY * Sub;

    /// <summary>Depth of the sea in each of the 768 x 376 subcells, m. 0 = land or lake.</summary>
    public readonly short[] SubDepth = new short[SX * SY];
    public bool IsSea(float lat, float lon) => SubDepth[Math.Clamp((int)((lat + 90) / 180 * SY), 0, SY - 1) * SX + Math.Clamp((int)((lon + 180) / 360 * SX), 0, SX - 1)] > 0;

    public readonly bool[] IsLand = new bool[Cells];
    public readonly float[] LandFraction = new float[Cells];
    /// <summary>Tiles of cell c are [TileStart[c], TileStart[c + 1]): one if uniform, Sub x Sub if refined.</summary>
    public readonly int[] TileStart = new int[Cells + 1];
    public readonly int TileCount;
    public readonly bool[] TileIsLand;
    public readonly bool[] TileIsIceSheet;
    /// <summary>Number of its type in <see cref="PlanetData.GroundTypes"/> plus one, or 0 for ordinary soil.</summary>
    public readonly byte[] TileGround;
    /// <summary>The values of that type: sunlight reflected when bare, room for water in mm, and heat storage compared with soil.</summary>
    public readonly float[] TileReflects, TileSoilRoom, TileHeatStorage;
    readonly GroundType[] _types;
    internal GroundType TypeOf(byte number) => _types[number];
    public GroundType GroundOf(int tile) => _types[TileGround[tile]];
    public readonly float[] TileHeight;             // m above sea level, current
    /// <summary>Highest ground inside each tile, m. This is what the wind has to get over; <see cref="TileHeight"/> is the average.</summary>
    public readonly float[] TileRidge;
    /// <summary>Climb per metre into this tile for wind arriving from the west, east, south and north.</summary>
    public readonly float[] ClimbFromWest, ClimbFromEast, ClimbFromSouth, ClimbFromNorth;
    public readonly short[] TileRange;              // index into Ranges, or -1
    public readonly List<MountainRange> Ranges;

    /// <summary>Cell-mean height the atmosphere flows over.</summary>
    public readonly float[] Height = new float[Cells];
    public readonly float[] Roughness = new float[Cells];
    /// <summary>Deepest water in each cell, m. Straits and shelf seas are too shallow for the warm currents below the surface.</summary>
    public readonly float[] SeaFloor = new float[Cells];
    /// <summary>Cells whose water is a lake: no currents, no salt.</summary>
    public readonly bool[] IsLake = new bool[Cells];
    /// <summary>Crest height (m) of the wall on each cell's east / north face. Zero where no range stands.</summary>
    public readonly float[] WallEast = new float[FieldSize], WallNorth = new float[FieldSize];
    public int Version { get; private set; }

    readonly float[] _fullHeight, _fullRidge;

    readonly float _radiusKm;
    public Terrain(SimOptions options)
    {
        _radiusKm = options.RadiusKm;
        var planet = options.Planet;
        Ranges = [.. planet.Ranges.Select(r => r with { })];
        foreach (var r in Ranges)
            if (options.RemovedRanges.Contains(r.Name) || options.RemoveAllMountains) { r.Enabled = false; r.Standing = 0; }

        var (elev, land, ridge) = (planet.Elevation.ToArray(), planet.Land.ToArray(), planet.Ridge.ToArray());
        if (options.AllOcean) { Array.Clear(elev); Array.Clear(land); Array.Clear(ridge); }

        var lakeAt = new Lake?[SX * SY];
        if (options.Lakes && !options.AllOcean)
            for (int s = 0; s < lakeAt.Length; s++)
                if (land[s] >= 128 && planet.Lakes.FirstOrDefault(l => l.Contains(LatOf(s), LonOf(s))) is { } lake) { lakeAt[s] = lake; land[s] = 0; }

        for (int s = 0; s < SubDepth.Length; s++)
            if (land[s] < 128 && lakeAt[s] == null) SubDepth[s] = options.AllOcean ? (short)4000 : (short)Math.Max(10, -elev[s]);
        if (!options.AllOcean)
            foreach (var wall in planet.SeaWalls)
                for (int x = (int)((wall.West + 180) / 360 * SX); x <= (int)((wall.East + 180) / 360 * SX); x++) SubDepth[Math.Min(SY - 1, (int)((wall.Latitude + 90) / 180 * SY)) * SX + x] = 0;

        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                float f = 0;
                for (int k = 0; k < Sub * Sub; k++) f += land[SubIndex(i, j, k)] / 255f;
                LandFraction[C(i, j)] = f / (Sub * Sub);
            }
        if (!options.AllOcean)
            foreach (var (lat, lon) in planet.LandBridges)
                LandFraction[CellAt(lat, lon)] = MathF.Max(LandFraction[CellAt(lat, lon)], 0.55f);

        var tileLand = new List<bool>(); var tileH = new List<float>(); var tileRange = new List<short>();
        var tileIce = new List<bool>(); var tileTop = new List<float>(); var tileGround = new List<byte>();
        var rangeCells = new HashSet<int>[Ranges.Count];
        for (int r = 0; r < Ranges.Count; r++) rangeCells[r] = [];
        Span<short> range = stackalloc short[Sub * Sub];
        _types = [GroundType.Soil, .. planet.GroundTypes]; var ground = GroundMap(planet);

        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                int c = C(i, j);
                IsLand[c] = LandFraction[c] > 0.5f;
                TileStart[c] = tileLand.Count;
                float lo = float.MaxValue, hi = float.MinValue; int wet = 0; bool inRange = false, salt = false; float lakeDepth = 0;
                for (int k = 0; k < Sub * Sub; k++)
                {
                    int s = SubIndex(i, j, k);
                    bool isLand = land[s] >= 128;
                    if (!isLand) { wet++; if (lakeAt[s] == null) { salt = true; SeaFloor[c] = MathF.Max(SeaFloor[c], options.AllOcean ? 4000 : -elev[s]); } else lakeDepth = MathF.Max(lakeDepth, lakeAt[s]!.Depth); }
                    float h = isLand ? MathF.Max(1, elev[s]) : lakeAt[s]?.Surface ?? 0;
                    lo = MathF.Min(lo, h); hi = MathF.Max(hi, h);
                    range[k] = isLand ? FindRange(s, MathF.Max(h, ridge[s])) : (short)-1;
                    if (range[k] >= 0) { inRange = true; rangeCells[range[k]].Add(c); }
                }
                if (!salt && lakeDepth > 0) { IsLake[c] = true; SeaFloor[c] = lakeDepth; }
                else if (salt) SeaFloor[c] = MathF.Max(SeaFloor[c], 15);
                bool refine = inRange || wet > 0 && wet < Sub * Sub || hi - lo > 300;
                for (int k = 0; k < (refine ? Sub * Sub : 1); k++)
                {
                    int s = SubIndex(i, j, k);
                    bool isLand = refine ? land[s] >= 128 : IsLand[c];
                    float h = lakeAt[s]?.Surface ?? (refine ? MathF.Max(1, elev[s]) : (lo + hi) / 2);
                    tileLand.Add(isLand);
                    tileH.Add(isLand || lakeAt[s] != null ? h : 0);
                    float top = !isLand ? lakeAt[s]?.Surface ?? 0 : refine ? MathF.Max(h, ridge[s]) : h;
                    if (isLand && refine && range[k] >= 0) top = MathF.Max(top, Ranges[range[k]].RidgeAt(LatOf(s), LonOf(s)));
                    tileTop.Add(top);
                    tileRange.Add(refine ? range[k] : (short)-1);
                    tileIce.Add(isLand && planet.IceSheets.Any(sheet => sheet.Covers(LatDeg(j), LonDeg(i), h)));
                    // Cells are not split for the ground, or a pack that only adds a type would need new starting weather.
                    tileGround.Add(!isLand ? (byte)0 : refine ? ground[s] : Commonest(ground, i, j));
                }
            }
        TileStart[Cells] = TileCount = tileLand.Count;
        TileIsLand = [.. tileLand]; _fullHeight = [.. tileH]; _fullRidge = [.. tileTop]; TileRange = [.. tileRange]; TileIsIceSheet = [.. tileIce]; TileGround = [.. tileGround];
        TileReflects = [.. TileGround.Select(g => _types[g].Reflects)]; TileSoilRoom = [.. TileGround.Select(g => _types[g].SoilWater)]; TileHeatStorage = [.. TileGround.Select(g => _types[g].HeatStorage)];
        TileHeight = new float[TileCount]; TileRidge = new float[TileCount];
        ClimbFromWest = new float[TileCount]; ClimbFromEast = new float[TileCount]; ClimbFromSouth = new float[TileCount]; ClimbFromNorth = new float[TileCount];
        for (int r = 0; r < Ranges.Count; r++) Ranges[r].CellCount = rangeCells[r].Count;
        Rebuild();
    }

    static byte[] GroundMap(PlanetData planet)
    {
        var map = new byte[SX * SY];
        for (int type = 0; type < planet.GroundTypes.Count; type++)
            foreach (var area in planet.GroundTypes[type].Areas)
            {
                float south = area.Min(p => p.Lat), north = area.Max(p => p.Lat);
                for (int s = 0; s < map.Length; s++) if (LatOf(s) >= south && LatOf(s) <= north && Outline.Contains(area, LatOf(s), LonOf(s))) map[s] = (byte)(type + 1);
            }
        return map;
    }

    static byte Commonest(byte[] ground, int i, int j)
    {
        Span<byte> here = stackalloc byte[Sub * Sub];
        for (int k = 0; k < here.Length; k++) here[k] = ground[SubIndex(i, j, k)];
        byte best = 0; int most = 0;
        foreach (byte type in here) if (here.Count(type) > most) { best = type; most = here.Count(type); }
        return best;
    }

    static int SubIndex(int i, int j, int k) => (j * Sub + k / Sub) * SX + i * Sub + k % Sub;

    static float LatOf(int s) => -90 + (s / SX + 0.5f) * 180f / SY;
    static float LonOf(int s) => -180 + (s % SX + 0.5f) * 360f / SX;

    short FindRange(int s, float h)
    {
        float lat = LatOf(s), lon = LonOf(s);
        for (short r = 0; r < Ranges.Count; r++)
            if (h >= Ranges[r].MinElevation && Ranges[r].Contains(lat, lon)) return r;
        return -1;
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
            float top = _fullRidge[t], low = MathF.Min(top, MountainRange.PlainsHeight);
            TileRidge[t] = low + (top - low) * s;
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
        for (int c = 0; c < Cells; c++)
        {
            Height[c] = MathF.Max(0, Height[c]);
            // Smoothing spills coastal hills onto the sea next to them. Take it back, or air starts to rise, and rain, offshore.
            if (!IsLand[c]) Height[c] = MathF.Max(raw[c], Height[c] - 150f);
        }

        float H(int x, int y) => TileRidge[TileAt((x + SX) % SX, Math.Clamp(y, 0, SY - 1))];
        for (int j = 0; j < NY; j++)
        {
            float size = _radiusKm / (Physics.EarthRadius / 1000), dx = Dx[j] * size / Sub, dy = Dy * size / Sub;
            for (int i = 0; i < NX; i++)
            {
                int c = C(i, j), start = TileStart[c];
                if (TileStart[c + 1] - start == 1 && Sub > 1) continue;
                for (int k = 0; k < Sub * Sub; k++)
                {
                    int x = i * Sub + k % Sub, y = j * Sub + k / Sub;
                    // Compare with the tile the wind comes from, so the climb belongs to the slope and not to the water in front of it.
                    float here = H(x, y);
                    ClimbFromWest[start + k] = (here - H(x - 1, y)) / dx; ClimbFromEast[start + k] = (here - H(x + 1, y)) / dx;
                    ClimbFromSouth[start + k] = (here - H(x, y - 1)) / dy; ClimbFromNorth[start + k] = (here - H(x, y + 1)) / dy;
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
