using WeatherSim.Grid;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Compute;

// The physics is written once, one cell at a time, and runs on the CPU or on a graphics card.
//
//   ICell     what happens in one cell: a small struct with one method
//   IWorld    how that method reaches the world: ordinary arrays on the CPU, the card's own memory on the GPU
//   IRunner   does a cell job for all cells: OnCpu with a loop over the rows, OnGpu by starting a program on the card
//
// Code inside a cell job must stay simple, or it will not translate for the card: numbers, structs, loops and MathF only. No arrays, classes,
// strings, exceptions, doubles or Math.Clamp (use Physics.Clamp). A job may write only to its own cell, and must not read a neighbour's value
// that the same job is changing.

/// <summary>A field of the world. One index for a flat field, two (level first) for a stack of them.</summary>
public interface IField
{
    ref float this[int i] { get; }
    ref float this[int k, int i] { get; }
}

/// <summary>Everything a cell job can read and write. Names match <see cref="World"/>. Index with f (field) or c (cell) exactly as there.</summary>
public interface IWorld<F> where F : struct, IField
{
    F U { get; } F V { get; } F Theta { get; } F Q { get; } F Mixing { get; } F Ps { get; } F ExnerS { get; } F GroundPhi { get; }
    F SunNow { get; } F SunTop { get; } F SunGround { get; } F SkyGlow { get; } F HeatOut { get; } F SunReflected { get; } F Cloud { get; } F ConvCloud { get; } F Ash { get; }
    F Albedo { get; } F SurfaceT { get; } F GroundGlow { get; } F AirT { get; } F StressX { get; } F StressY { get; } F Friction { get; } F Sensible { get; } F Evaporation { get; }
    F Rain { get; } F Snow { get; }
    F SkinT { get; } F SoilT { get; } F SoilWater { get; } F SnowPack { get; } F Greenness { get; } F TileAirT { get; } F TileRain { get; } F TileSnow { get; }
    F SeaT { get; } F MixDepth { get; } F SeaSlab { get; } F SeaGain { get; } F SunBelow { get; } F WindStir { get; } F DeepT { get; }
    F SeaU { get; } F SeaV { get; } F SeaDepth { get; } F DriftU { get; } F DriftV { get; } F StressDayX { get; } F StressDayY { get; }
    F Ice { get; } F IceT { get; } F IceHeat { get; }

    // the ground, fixed unless mountains are switched
    F Height { get; } F Roughness { get; } F SeaFloor { get; } F LandFraction { get; } F WallEast { get; } F WallNorth { get; }
    F TileReflects { get; } F TileSoilRoom { get; } F TileHeatStorage { get; }
    F TileHeight { get; } F ClimbFromWest { get; } F ClimbFromEast { get; } F ClimbFromSouth { get; } F ClimbFromNorth { get; }
    bool IsLand(int c); bool IsLake(int c); int TileStart(int c); bool TileIsLand(int t); bool TileIsIceSheet(int t);
    /// <summary>False where the ground stays bare whatever the climate.</summary>
    bool TileGrowsPlants(int t);

    /// <summary>Monthly averages: [12 x set + month], sets in the order of <see cref="Climate"/>: rain, wind east, wind north, air, pressure, sea.</summary>
    F Months { get; }
    /// <summary>Sums since the last daily average.</summary>
    F DaySums { get; }
    /// <summary>Wind changes of the last two steps, for the time stepping: [set x levels + k], sets u1, v1, u2, v2.</summary>
    F Pushes { get; }
    /// <summary>Surface pressure in still air.</summary>
    F Still { get; }
    /// <summary>What a <see cref="Forecast"/> writes down about the day.</summary>
    F Diary { get; }
    /// <summary>Scratch space. Holds nothing from one layer to the next.</summary>
    F Work { get; }
    /// <summary>Where the sea is open to currents, see <see cref="Coast"/>.</summary>
    F Coasts { get; }
    /// <summary>One value per row, [set, j], and single values for the whole globe, see <see cref="Total"/>.</summary>
    F RowSums { get; } F Totals { get; }

    // tables
    /// <summary>Radius compared with Earth's: the lengths below are Earth's, see <see cref="World.Size"/>.</summary>
    float Size { get; }
    float Gravity { get; }
    float Lat(int j); float Dx(int j); float DxFace(int j); float SinFace(int j); float Area(int j);
    /// <summary>Coriolis strength in the sea, at row centres and at north faces.</summary>
    float SeaTurn(int j); float SeaTurnFace(int j);
    float Thick(int k); float Mid(int k); float ExnerK(int k); float Edge(int k); float SlabEdge(int k);

    /// <summary>The neighbour to the west and east, across the date line if need be. North and south are f + Stride and f - Stride.</summary>
    int West(int f); int East(int f);
}

/// <summary>Planes of <see cref="IWorld{F}.Coasts"/>, 1 or 0 unless noted.</summary>
public static class Coast
{
    public const int OpenE = 0, OpenN = 1, RootE = 2, RootN = 3, MixE = 4, MixN = 5, Wet = 6, SillE = 7 /* m */, SillN = 8 /* m */, Salty = 9, Sinks = 10 /* m2 */, Returns = 11 /* m2 */, WarmSea = 12, StirsDeep = 13, Count = 14;
}

/// <summary>Places in <see cref="IWorld{F}.Totals"/>.</summary>
public static class Total
{
    public const int ColdWater = 0, Wanted = 1, Strength = 2, ReturnPerDay = 3, SinkShare = 4, SinkRise = 5, Air = 6, Bites = 7, Count = 16;
}

/// <summary>The numbers a job needs besides the world: each layer decides what they mean.</summary>
public struct Now
{
    public float A, B, C, D, E;
    public int I, J, K;
}

/// <summary>One job for one cell (or row, or cell and level: whatever the runner counts).</summary>
public interface ICell
{
    void At<W, A>(W w, Now n, int c) where W : struct, IWorld<A> where A : struct, IField;
}

/// <summary>One number per level, for working on a column of air. <see cref="Slabs"/> is the longest it can hold.</summary>
public unsafe struct Column
{
    public const int Slabs = 10;
    fixed float _v[Slabs];
    public float this[int k] { get => _v[k]; set => _v[k] = value; }
}

/// <summary>One number per subcell of a cell.</summary>
public unsafe struct SubCells
{
    fixed float _v[Sub * Sub];
    public float this[int k] { get => _v[k]; set => _v[k] = value; }
}

public interface IRunner
{
    World World { get; }
    bool OnGpu { get; }
    /// <summary>Does a job for every cell.</summary>
    void Cells<T>(Now n = default) where T : struct, ICell;
    /// <summary>Does a job for 0, 1, ... count - 1.</summary>
    void Each<T>(int count, Now n = default) where T : struct, ICell;
    void Clear(params float[][] fields);
    /// <summary>Copies the edge cells around the globe, after a job changed these fields. The GPU has no need of it.</summary>
    void Wrap(params float[][] fields);
    /// <summary>Ordinary code is about to read these fields of <see cref="World"/>, or has just changed them. Only matters on the GPU.</summary>
    void Reading(params float[][] fields);
    void Changed(params float[][] fields);
}

/// <summary>A layer made of cell jobs. It runs on the CPU and the GPU alike.</summary>
public interface ICellLayer : ILayer
{
    void Run(IRunner run);
}

/// <summary>Spreads the rows over the CPU's cores.</summary>
public sealed class OnCpu(World world) : IRunner
{
    public World World => world;
    public bool OnGpu => false;
    public void Cells<T>(Now n = default) where T : struct, ICell => Rows.Parallel((j0, j1) =>
    {
        var w = new HostWorld(world); var job = default(T);
        for (int c = j0 * NX; c < j1 * NX; c++) job.At<HostWorld, HostField>(w, n, c);
    });
    public void Each<T>(int count, Now n = default) where T : struct, ICell
    {
        var w = new HostWorld(world); var job = default(T);
        for (int c = 0; c < count; c++) job.At<HostWorld, HostField>(w, n, c);
    }
    public void Clear(params float[][] fields) { foreach (var a in fields) Array.Clear(a); }
    public void Wrap(params float[][] fields) { foreach (var a in fields) FillHalo(a); }
    public void Reading(params float[][] fields) { }
    public void Changed(params float[][] fields) { }
}

public readonly struct HostField : IField
{
    readonly float[] _one; readonly float[][] _many;
    public HostField(float[] one) { _one = one; _many = null!; }
    public HostField(float[][] many) { _one = null!; _many = many; }
    public ref float this[int i] => ref _one[i];
    public ref float this[int k, int i] => ref _many[k][i];
}

/// <summary>The world as cell jobs see it on the CPU: the arrays of <see cref="WeatherSim.World"/> themselves.</summary>
public readonly struct HostWorld(World w) : IWorld<HostField>
{
    public HostField U => new(w.U); public HostField V => new(w.V); public HostField Theta => new(w.Theta); public HostField Q => new(w.Q); public HostField Mixing => new(w.Mixing);
    public HostField Ps => new(w.Ps); public HostField ExnerS => new(w.ExnerS); public HostField GroundPhi => new(w.GroundPhi);
    public HostField SunNow => new(w.SunNow); public HostField SunTop => new(w.SunTop); public HostField SunGround => new(w.SunGround); public HostField SkyGlow => new(w.SkyGlow);
    public HostField HeatOut => new(w.HeatOut); public HostField SunReflected => new(w.SunReflected); public HostField Cloud => new(w.Cloud); public HostField ConvCloud => new(w.ConvCloud); public HostField Ash => new(w.Ash);
    public HostField Albedo => new(w.Albedo); public HostField SurfaceT => new(w.SurfaceT); public HostField GroundGlow => new(w.GroundGlow); public HostField AirT => new(w.AirT);
    public HostField StressX => new(w.StressX); public HostField StressY => new(w.StressY); public HostField Friction => new(w.Friction); public HostField Sensible => new(w.Sensible); public HostField Evaporation => new(w.Evaporation);
    public HostField Rain => new(w.Rain); public HostField Snow => new(w.Snow);
    public HostField SkinT => new(w.SkinT); public HostField SoilT => new(w.SoilT); public HostField SoilWater => new(w.SoilWater); public HostField SnowPack => new(w.SnowPack);
    public HostField Greenness => new(w.Greenness); public HostField TileAirT => new(w.TileAirT); public HostField TileRain => new(w.TileRain); public HostField TileSnow => new(w.TileSnow);
    public HostField SeaT => new(w.SeaT); public HostField MixDepth => new(w.MixDepth); public HostField SeaSlab => new(w.SeaSlab); public HostField SeaGain => new(w.SeaGain);
    public HostField SunBelow => new(w.SunBelow); public HostField WindStir => new(w.WindStir); public HostField DeepT => new(w.DeepT);
    public HostField SeaU => new(w.SeaU); public HostField SeaV => new(w.SeaV); public HostField SeaDepth => new(w.SeaDepth); public HostField DriftU => new(w.DriftU); public HostField DriftV => new(w.DriftV);
    public HostField StressDayX => new(w.StressDayX); public HostField StressDayY => new(w.StressDayY); public HostField Ice => new(w.Ice); public HostField IceT => new(w.IceT); public HostField IceHeat => new(w.IceHeat);

    public HostField Height => new(w.Terrain.Height); public HostField Roughness => new(w.Terrain.Roughness); public HostField SeaFloor => new(w.Terrain.SeaFloor); public HostField LandFraction => new(w.Terrain.LandFraction);
    public HostField WallEast => new(w.Terrain.WallEast); public HostField WallNorth => new(w.Terrain.WallNorth); public HostField TileHeight => new(w.Terrain.TileHeight);
    public HostField ClimbFromWest => new(w.Terrain.ClimbFromWest); public HostField ClimbFromEast => new(w.Terrain.ClimbFromEast);
    public HostField ClimbFromSouth => new(w.Terrain.ClimbFromSouth); public HostField ClimbFromNorth => new(w.Terrain.ClimbFromNorth);
    public bool IsLand(int c) => w.Terrain.IsLand[c]; public bool IsLake(int c) => w.Terrain.IsLake[c]; public int TileStart(int c) => w.Terrain.TileStart[c];
    public bool TileIsLand(int t) => w.Terrain.TileIsLand[t]; public bool TileIsIceSheet(int t) => w.Terrain.TileIsIceSheet[t]; public bool TileGrowsPlants(int t) => w.Terrain.GroundOf(t).Plants;
    public HostField TileReflects => new(w.Terrain.TileReflects); public HostField TileSoilRoom => new(w.Terrain.TileSoilRoom); public HostField TileHeatStorage => new(w.Terrain.TileHeatStorage);

    public HostField Months => new(w.Climate.All); public HostField DaySums => new(w.DaySums); public HostField Pushes => new(w.Pushes); public HostField Still => new(w.Still); public HostField Diary => new(w.Diary);
    public HostField Work => new(w.Work); public HostField Coasts => new(w.Coasts); public HostField RowSums => new(w.RowSums); public HostField Totals => new(w.Totals);

    public float Size => w.Size; public float Gravity => w.Gravity;
    public float Lat(int j) => SphereGrid.Lat[j]; public float Dx(int j) => SphereGrid.Dx[j]; public float DxFace(int j) => SphereGrid.DxFace[j];
    public float SinFace(int j) => SphereGrid.SinFace[j]; public float Area(int j) => SphereGrid.Area[j];
    public float SeaTurn(int j) => w.SeaTurn[0][j]; public float SeaTurnFace(int j) => w.SeaTurn[1][j];
    public float Thick(int k) => World.Thick[k]; public float Mid(int k) => World.Mid[k]; public float ExnerK(int k) => World.ExnerK[k]; public float Edge(int k) => World.Edge[k];
    public float SlabEdge(int k) => Layers.WarmSeaLayer.Edge[k];
    public int West(int f) => f - 1;                // the arrays have spare columns at both ends, filled by IRunner.Wrap
    public int East(int f) => f + 1;
}
