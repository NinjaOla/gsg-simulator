using WeatherSim.Geography;
using WeatherSim.Grid;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim;

/// <summary>
/// The whole state of the planet as flat arrays. Layers read and write this; nothing else is shared.
/// Air fields are [level][field index], level 0 at the top. Surface fields are [cell] or [tile].
/// </summary>
public sealed class World
{
    /// <summary>Level edges as a fraction of surface pressure. The lowest level is roughly the lowest 850 m. Eight levels are the fewest that give storm tracks at the right latitude.</summary>
    public static readonly float[] Edge = [0f, 0.09f, 0.19f, 0.31f, 0.46f, 0.62f, 0.77f, 0.90f, 1f];
    public const int LevelCount = 8;
    public static readonly int Levels = Edge.Length - 1;
    public static readonly float[] Thick = new float[Levels];   // share of the air mass in each level
    public static readonly float[] Mid = new float[Levels];     // mid-level pressure fraction
    /// <summary>Exner function of a level = ExnerK[k] * (ps/p0)^kappa. T = theta * Exner.</summary>
    public static readonly float[] ExnerK = new float[Levels];

    /// <summary>Can be swapped while running, to switch rotation, seasons or currents on and off.</summary>
    public SimOptions Options { get; set; }
    /// <summary>Hours between two runs of a daily layer: 24, or 1 with <see cref="SimOptions.EverythingHourly"/>. Daily layers scale their rates by it.</summary>
    public int SlowHours => Options.EverythingHourly ? 1 : 24;
    /// <summary>Speed of rotation, 1 = Earth's. Follows <see cref="SimOptions.Rotation"/> over ten days so the air can adjust.</summary>
    public float Spin { get; internal set; }
    public readonly SimClock Clock;
    public readonly Terrain Terrain;

    // --- air ---
    public readonly float[][] U = Field3D(), V = Field3D();     // wind on cell faces, m/s (U eastward, V northward)
    public readonly float[][] Theta = Field3D();                // potential temperature, K
    public readonly float[][] Q = Field3D();                    // specific humidity, kg/kg
    public readonly float[] Ps = new float[FieldSize];          // surface pressure, Pa
    public readonly float[] ExnerS = new float[FieldSize];      // (ps/p0)^kappa
    public readonly float[] GroundPhi = new float[Cells];       // terrain height x gravity
    /// <summary>Fraction of the momentum contrast across the edge below level k that turbulence mixes away per hour.</summary>
    public readonly float[][] Mixing = Field3D();

    // --- sun and sky ---
    public readonly float[] SunNow = new float[Cells];          // mean cos(zenith) over this hour; 0 at night
    public readonly float[] SunTop = new float[Cells];          // sunlight arriving at the top of the air, W/m2
    public readonly float[] SunGround = new float[Cells];       // sunlight reaching the ground, W/m2 (before reflection)
    public readonly float[] SkyGlow = new float[Cells];         // infrared from the sky to the ground, W/m2
    public readonly float[] HeatOut = new float[Cells];         // infrared escaping to space, W/m2
    public readonly float[] SunReflected = new float[Cells];    // sunlight sent back to space, W/m2
    public readonly float[] Cloud = new float[Cells];           // total cloud cover 0..1
    public readonly float[] ConvCloud = new float[Cells];

    // --- surface, per cell ---
    public readonly float[] Albedo = new float[Cells], SurfaceT = new float[Cells];
    /// <summary>Surface infrared emission averaged over tiles, W/m2.</summary>
    public readonly float[] GroundGlow = new float[Cells];
    public readonly float[] AirT = new float[Cells];            // 2 m air temperature, K
    public readonly float[] StressX = new float[Cells], StressY = new float[Cells]; // wind drag on the surface, N/m2
    /// <summary>Share of the lowest level's momentum lost to surface friction per hour.</summary>
    public readonly float[] Friction = new float[Cells];
    public readonly float[] Sensible = new float[Cells], Evaporation = new float[Cells]; // W/m2, mm/h
    public readonly float[] Rain = new float[Cells], Snow = new float[Cells];       // mm water this hour

    // --- surface, per tile ---
    public readonly float[] SkinT, SoilT, SoilWater, SnowPack, Greenness, TileAirT, TileRain, TileSnow;

    // --- sea ---
    public readonly float[] SeaT = new float[FieldSize];        // mixed-layer temperature, K
    public readonly float[] MixDepth = new float[FieldSize];    // depth the wind keeps stirred, m; SeaT is its temperature
    public readonly float[][] SeaSlab = [.. Enumerable.Range(0, Layers.WarmSeaLayer.Slabs).Select(_ => new float[FieldSize])]; // water below it, K
    public readonly float[] SeaGain = new float[FieldSize], SunBelow = new float[FieldSize], WindStir = new float[FieldSize];  // today's heat, light and stirring
    public readonly float[] DeepT = new float[FieldSize];       // thermocline layer below it, K
    public readonly float[] SeaU = new float[FieldSize], SeaV = new float[FieldSize]; // upper-ocean current, faces
    public readonly float[] SeaDepth = new float[FieldSize];    // thickness of the warm upper ocean, m
    public readonly float[] DriftU = new float[FieldSize], DriftV = new float[FieldSize]; // surface = current + wind drift
    public readonly float[] StressDayX = new float[Cells], StressDayY = new float[Cells];
    public readonly float[] Ice = new float[Cells], IceT = new float[Cells], IceHeat = new float[Cells]; // m, K, J/m2 owed

    // --- hurricanes ---
    public readonly List<Layers.Hurricane> Hurricanes = [];
    /// <summary>Cells with the eye of a hurricane or tropical storm in them.</summary>
    public readonly bool[] HurricaneCentre = new bool[Cells];
    /// <summary>Storms so far in this year, for their names.</summary>
    internal int HurricanesBorn, HurricaneYear;

    // --- quakes and volcanoes ---
    /// <summary>Events of the last 30 days, and tsunamis still under way.</summary>
    public readonly List<Layers.Quake> Quakes = [];
    public readonly List<Layers.Eruption> Eruptions = [];
    public readonly List<Layers.Tsunami> Tsunamis = [];
    /// <summary>Tsunami warning per cell, set when the quake strikes: expected height at the coast, m (0 = no warning), and the clock hour the first wave arrives.</summary>
    public readonly float[] TsunamiHeight = new float[Cells];
    public readonly double[] TsunamiArrives = new double[Cells];
    /// <summary>Volcanic ash in the air, as optical depth: 1 hides the sun's disc behind a thick haze.</summary>
    public readonly float[] Ash = new float[Cells];
    public bool AshInAir { get; internal set; }

    public readonly Climate Climate = new();

    // --- kept for the layers between hours (see Compute/Cells.cs for what they hold) ---
    internal readonly float[][] DaySums = Planes(5, Cells), Pushes = Planes(4 * Levels, FieldSize), Coasts = Planes(Compute.Coast.Count, FieldSize), SeaTurn = Planes(2, NY + 1);
    internal readonly float[] Still = new float[FieldSize];
    internal readonly float[][] Diary = Planes(Layers.DiaryLayer.Pages, Cells);
    internal int SumHours, WindSteps;
    /// <summary>Radius compared with Earth's. The distances and areas in <see cref="SphereGrid"/> are Earth's: multiply them by this, or its square.</summary>
    public readonly float Size;
    public readonly float Gravity;
    /// <summary>How fast the planet turns, compared with Earth.</summary>
    public float Turn => 24 / Options.DayHours;
    internal double DryAir;
    /// <summary>Scratch space, free for any layer while it runs.</summary>
    internal readonly float[][] Work = Planes(18, FieldSize), RowSums = Planes(4, NY);
    internal readonly float[] Totals = new float[Compute.Total.Count];
    /// <summary>Goes up when a saved world is loaded, so copies elsewhere know they are out of date.</summary>
    internal int Loads { get; private set; }

    static float[][] Planes(int count, int size) => [.. Enumerable.Range(0, count).Select(_ => new float[size])];

    static World()
    {
        if (Levels != LevelCount) throw new InvalidOperationException("LevelCount must match Edge.");
        for (int k = 0; k < Levels; k++)
        {
            Thick[k] = Edge[k + 1] - Edge[k];
            ExnerK[k] = (MathF.Pow(Edge[k + 1], Physics.Kappa + 1) - MathF.Pow(Edge[k], Physics.Kappa + 1)) / ((Physics.Kappa + 1) * Thick[k]);
            Mid[k] = MathF.Pow(ExnerK[k], 1 / Physics.Kappa);
        }
    }

    public World(SimOptions options)
    {
        Options = options;
        Size = options.RadiusKm / (Physics.EarthRadius / 1000); Gravity = options.Gravity;
        Spin = options.Rotation ? 1 : 0;
        Clock = new SimClock(options.Start, options.YearDays);
        Terrain = new Terrain(options);
        int n = Terrain.TileCount;
        SkinT = new float[n]; SoilT = new float[n]; SoilWater = new float[n]; SnowPack = new float[n];
        Greenness = new float[n]; TileAirT = new float[n]; TileRain = new float[n]; TileSnow = new float[n];
        ColdStart();
    }

    static float[][] Field3D()
    {
        var a = new float[Levels][];
        for (int k = 0; k < Levels; k++) a[k] = new float[FieldSize];
        return a;
    }

    public float ThetaToT(int k, int f) => Theta[k][f] * ExnerK[k] * ExnerS[f];
    public float WindEast(int k, int f) => 0.5f * (U[k][f] + U[k][f - 1]);
    public float WindNorth(int k, int f) => 0.5f * (V[k][f] + V[k][f - Stride]);
    public float SeaEast(int f) => 0.5f * (SeaU[f] + SeaU[f - 1] + DriftU[f] + DriftU[f - 1]);
    public float SeaNorth(int f) => 0.5f * (SeaV[f] + SeaV[f - Stride] + DriftV[f] + DriftV[f - Stride]);
    public float Precip(int c) => Rain[c] + Snow[c];

    /// <summary>Still air, no weather, temperature that depends only on latitude and height. Everything else must emerge.</summary>
    void ColdStart()
    {
        var rng = new Random(Options.Seed);
        for (int j = 0; j < NY; j++)
        {
            float sin2 = MathF.Pow(MathF.Sin(Lat[j]), 2), absLat = MathF.Abs(LatDeg(j));
            float seaLevelT = 300f - 42f * MathF.Pow(sin2, 1.15f);
            for (int i = 0; i < NX; i++)
            {
                int c = C(i, j), f = F(i, j);
                float z = Terrain.Height[c];
                GroundPhi[c] = z * Gravity;
                // Pressure in balance with the temperature profile below, so the air starts at rest over mountains too.
                Ps[f] = 101000f * MathF.Pow(MathF.Max(0.1f, 1 - 0.19f * Gravity * z / (Physics.Rd * seaLevelT)), 1 / 0.19f);
                ExnerS[f] = MathF.Pow(Ps[f] / Physics.P0, Physics.Kappa);
                for (int k = 0; k < Levels; k++)
                {
                    float p = Mid[k] * Ps[f];
                    float t = MathF.Max(seaLevelT * MathF.Pow(p / 101000f, 0.19f), 205f);
                    t += (float)(rng.NextDouble() - 0.5) * 0.5f;
                    Theta[k][f] = t / (ExnerK[k] * ExnerS[f]);
                    Q[k][f] = 0.7f * Mid[k] * Physics.Qsat(t, p);
                }
                SeaT[f] = MathF.Max(301f - 33f * MathF.Pow(sin2, 0.95f), Physics.SeaFreezing);
                // Water below the mixed layer: warm under the subtropics, near freezing at the poles.
                DeepT[f] = MathF.Max(273.15f + 17f * MathF.Exp(-MathF.Pow(absLat / 43f, 4)) + 4f * (1 - sin2) - 1.5f, 271.6f);
                SeaDepth[f] = 500f;
                Ice[c] = seaLevelT < 262f && !Terrain.IsLand[c] ? 1f : 0f;
                IceT[c] = 265f;
                AirT[c] = SurfaceT[c] = seaLevelT;
                for (int t = Terrain.TileStart[c]; t < Terrain.TileStart[c + 1]; t++)
                {
                    float tt = seaLevelT - 0.0065f * (Gravity / Physics.Gravity) * Terrain.TileHeight[t];
                    SkinT[t] = SoilT[t] = TileAirT[t] = tt;
                    SoilWater[t] = 120f; Greenness[t] = 0.7f;
                    SnowPack[t] = Terrain.TileIsIceSheet[t] ? 10000f : tt < 262 ? 50f : 0f;
                    if (Terrain.TileIsIceSheet[t]) SkinT[t] = SoilT[t] = MathF.Min(tt, 270f);
                }
                Albedo[c] = 0.15f;
                GroundGlow[c] = Physics.StefanBoltzmann * MathF.Pow(seaLevelT, 4);
            }
        }
        SettleGround();
        Layers.WarmSeaLayer.Start(this);
        FillHalo(Ps); FillHalo(ExnerS); FillHalo(SeaT); FillHalo(DeepT); FillHalo(SeaDepth);
        for (int k = 0; k < Levels; k++) { FillHalo(Theta[k]); FillHalo(Q[k]); }
    }

    /// <summary>Under other gravity there is more or less air above high ground. Without this the air would rush up or down every mountain.</summary>
    void FitAir(float was)
    {
        for (int c = 0; c < Cells; c++)
        {
            int f = F(c % NX, c / NX); float z = Terrain.Height[c];
            Ps[f] *= MathF.Exp((was - Gravity) * z / (Physics.Rd * (ThetaToT(Levels - 1, f) + 0.00325f * z)));
            float before = ExnerS[f]; ExnerS[f] = MathF.Pow(Ps[f] / Physics.P0, Physics.Kappa);
            for (int k = 0; k < Levels; k++) Theta[k][f] *= before / ExnerS[f];           // the same temperature as before
        }
        FillHalo(Ps); FillHalo(ExnerS); foreach (var t in Theta) FillHalo(t);
    }

    /// <summary>Takes away plants and water that the ground cannot hold: a saved world may come from before a pack changed the ground.</summary>
    internal void SettleGround()
    {
        for (int t = 0; t < Terrain.TileCount; t++)
            if (Terrain.TileGround[t] != 0)
            {
                if (!Terrain.GroundOf(t).Plants) Greenness[t] = 0;
                SoilWater[t] = MathF.Min(SoilWater[t], Terrain.TileSoilRoom[t]);
            }
    }

    IEnumerable<float[]> SeaArrays() => [MixDepth, SeaGain, SunBelow, WindStir, .. SeaSlab];

    IEnumerable<float[]> SavedArrays()
    {
        foreach (var set in new[] { U, V, Theta, Q }) foreach (var a in set) yield return a;
        foreach (var a in new[] { Ps, ExnerS, Cloud, ConvCloud, Albedo, SurfaceT, GroundGlow, AirT, Rain, Snow, SkinT, SoilT, SoilWater,
                     SnowPack, Greenness, TileAirT, SeaT, DeepT, SeaU, SeaV, SeaDepth, DriftU, DriftV, StressDayX, StressDayY, Ice, IceT, IceHeat })
            yield return a;
        foreach (var a in Climate.SavedArrays()) yield return a;
    }

    public void SetDate(DateTime utc) => Clock.Now = utc;

    /// <summary>
    /// Changes the air temperature by up to this much, at random. Too little to notice, but after two or three weeks the weather is a different one
    /// with the same climate. Without it, every run from the same starting world has the same weather.
    /// </summary>
    public void Nudge(int seed, float degrees = 0.2f)
    {
        var dice = new Random(seed);
        for (int k = 0; k < Levels; k++)
        {
            for (int j = 0; j < NY; j++) for (int i = 0; i < NX; i++) Theta[k][F(i, j)] += (float)(2 * dice.NextDouble() - 1) * degrees;
            FillHalo(Theta[k]);
        }
        Loads++;
    }

    /// <summary>Writes a restart file. Half precision plus an offset per array keeps it small enough to ship.</summary>
    public void Save(string path)
    {
        using var w = new BinaryWriter(new System.IO.Compression.BrotliStream(File.Create(path), System.IO.Compression.CompressionLevel.Optimal));
        w.Write(0x57534D33); w.Write(Clock.Now.Ticks); w.Write(Terrain.TileCount); w.Write(Levels); w.Write(Climate.DaysRecorded); w.Write(Gravity);
        foreach (var a in SavedArrays().Concat(SeaArrays()))
        {
            float lo = a.Min(), hi = a.Max(), scale = hi > lo ? (hi - lo) / 65535f : 1;
            w.Write(lo); w.Write(scale);
            var hiBytes = new byte[a.Length]; var loBytes = new byte[a.Length]; ushort prev = 0;
            for (int i = 0; i < a.Length; i++)
            {
                ushort v = (ushort)Math.Clamp((a[i] - lo) / scale + 0.5f, 0, 65535), d = (ushort)(v - prev);
                prev = v; hiBytes[i] = (byte)(d >> 8); loBytes[i] = (byte)d;
            }
            w.Write(hiBytes); w.Write(loBytes);
        }
    }

    public void Load(string path)
    {
        using var r = new BinaryReader(new System.IO.Compression.BrotliStream(File.OpenRead(path), System.IO.Compression.CompressionMode.Decompress));
        int version = r.ReadInt32() - 0x57534D30;
        if (version is not (1 or 2 or 3)) throw new InvalidDataException($"{path} is not a WeatherSim state file.");
        var now = new DateTime(r.ReadInt64(), DateTimeKind.Utc);
        if (r.ReadInt32() != Terrain.TileCount || r.ReadInt32() != Levels)
            throw new InvalidDataException($"{path} was saved with a different grid or terrain.");
        Climate.DaysRecorded = r.ReadInt32();
        float gravity = version == 3 ? r.ReadSingle() : Physics.Gravity;
        foreach (var a in version >= 2 ? SavedArrays().Concat(SeaArrays()) : SavedArrays())
        {
            float lo = r.ReadSingle(), scale = r.ReadSingle();
            var hiBytes = r.ReadBytes(a.Length); var loBytes = r.ReadBytes(a.Length); ushort prev = 0;
            for (int i = 0; i < a.Length; i++) { prev = (ushort)(prev + (hiBytes[i] << 8 | loBytes[i])); a[i] = lo + prev * scale; }
        }
        if (gravity != Gravity) FitAir(gravity);
        SettleGround();
        if (version == 1) Layers.WarmSeaLayer.Start(this);
        Loads++; Clock.Now = now; Hurricanes.Clear(); Array.Clear(HurricaneCentre);
        Quakes.Clear(); Eruptions.Clear(); Tsunamis.Clear(); AshInAir = false;
        Array.Clear(TsunamiHeight); Array.Clear(TsunamiArrives); Array.Clear(Ash);
        // Otherwise the map of monsoons stays empty until the first of a month
        Array.Clear(Climate.Monsoon); if (Climate.DaysRecorded >= Layers.ClimateLayer.FullYear(Options)) Layers.ClimateLayer.FindMonsoons(Climate);
    }
}
