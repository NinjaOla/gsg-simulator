using ILGPU;
using WeatherSim.Grid;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Compute;

/// <summary>A field in the card's memory: where it starts, and how far apart the levels of a stack are.</summary>
public readonly struct GpuField(ArrayView<float> all, int at, int size) : IField
{
    readonly ArrayView<float> _all = all; readonly int _at = at, _size = size;
    public ref float this[int i] => ref _all[_at + i];
    public ref float this[int k, int i] => ref _all[_at + k * _size + i];
}

/// <summary>
/// The world as cell jobs see it on a graphics card: one long row of numbers, with every field at a fixed place. Fields are kept in planes of
/// <see cref="FieldSize"/>, in the same layout as on the CPU, so copying is simple. The spare columns at both ends of a row are not used here:
/// <see cref="West"/> and <see cref="East"/> go around the globe themselves.
/// </summary>
public readonly struct GpuWorld(ArrayView<float> all) : IWorld<GpuField>
{
    readonly ArrayView<float> _all = all;
    const int N = World.LevelCount, S = FieldSize, Row0 = NY + 1;

    // --- places, in planes ---
    // changed by layers and by whoever uses the simulation: copied at the start and end of every run
    internal const int UAt = 0;
    internal const int VAt = 8;
    internal const int ThetaAt = 16;
    internal const int QAt = 24;
    internal const int SeaSlabAt = 32;
    internal const int PsAt = 42, ExnerSAt = 43, SeaTAt = 44, MixDepthAt = 45, SeaGainAt = 46, SunBelowAt = 47, WindStirAt = 48, DeepTAt = 49, SeaUAt = 50, SeaVAt = 51, SeaDepthAt = 52, DriftUAt = 53, DriftVAt = 54, GroundPhiAt = 55, SunNowAt = 56, SunTopAt = 57, SunGroundAt = 58, SkyGlowAt = 59, HeatOutAt = 60, SunReflectedAt = 61, CloudAt = 62, ConvCloudAt = 63, AshAt = 64, AlbedoAt = 65, SurfaceTAt = 66, GroundGlowAt = 67, AirTAt = 68, StressXAt = 69, StressYAt = 70, FrictionAt = 71, SensibleAt = 72, EvaporationAt = 73, RainAt = 74, SnowAt = 75, StressDayXAt = 76, StressDayYAt = 77, IceAt = 78, IceTAt = 79, IceHeatAt = 80, OpenPlanes = 81;
    // only the layers themselves use these: copied when needed
    internal const int MixingAt = 81, MonthsAt = 89, DaySumsAt = 161, PushesAt = 166, StillAt = 198, DiaryAt = 199;
    // fixed unless mountains or options are switched
    internal const int HeightAt = 208, RoughnessAt = 209, SeaFloorAt = 210, LandFractionAt = 211, WallEastAt = 212, WallNorthAt = 213, IsLandAt = 214, IsLakeAt = 215, TileStartAt = 216, CoastsAt = 217;
    /// <summary>Scratch space. The wind steps need most of it.</summary>
    internal const int WorkAt = CoastsAt + Coast.Count, WorkPlanes = 176, Planes = WorkAt + WorkPlanes;

    // --- places after the planes ---
    /// <summary>Room for one number per subcell.</summary>
    internal const int TilePlane = Cells * Sub * Sub;
    internal const int SkinTAt = Planes * S, SoilTAt = Planes * S + 1 * TilePlane, SoilWaterAt = Planes * S + 2 * TilePlane, SnowPackAt = Planes * S + 3 * TilePlane, GreennessAt = Planes * S + 4 * TilePlane, TileAirTAt = Planes * S + 5 * TilePlane, TileRainAt = Planes * S + 6 * TilePlane, TileSnowAt = Planes * S + 7 * TilePlane, TileHeightAt = Planes * S + 8 * TilePlane, ClimbFromWestAt = Planes * S + 9 * TilePlane, ClimbFromEastAt = Planes * S + 10 * TilePlane, ClimbFromSouthAt = Planes * S + 11 * TilePlane, ClimbFromNorthAt = Planes * S + 12 * TilePlane, TileIsLandAt = Planes * S + 13 * TilePlane, TileIsIceSheetAt = Planes * S + 14 * TilePlane, TileReflectsAt = Planes * S + 15 * TilePlane, TileSoilRoomAt = Planes * S + 16 * TilePlane, TileHeatStorageAt = Planes * S + 17 * TilePlane, TileGrowsPlantsAt = Planes * S + 18 * TilePlane, Tables = Planes * S + 19 * TilePlane;
    internal const int LatAt = Tables, DxAt = LatAt + Row0, DxFaceAt = DxAt + Row0, SinFaceAt = DxFaceAt + Row0, AreaAt = SinFaceAt + Row0, SeaTurnAt = AreaAt + Row0;
    internal const int LevelsAt = SeaTurnAt + 2 * Row0, SlabEdgeAt = LevelsAt + 4 * (N + 1), TotalsAt = SlabEdgeAt + Column.Slabs + 1, RowSumsAt = TotalsAt + Total.Count, BitesAt = RowSumsAt + 4 * NY;
    /// <summary>Weights of the polar filters: per row, the cell itself and then each distance up to half way around. Zero first = row not filtered.</summary>
    internal const int WavesAt = BitesAt + N * NY, DetailAt = WavesAt + NY * (NX / 2 + 1), PlanetAt = DetailAt + NY * (NX / 2 + 1), Length = PlanetAt + 2;

    GpuField Plane(int p) => new(_all, p * S, S);
    GpuField Tile(int at) => new(_all, at, TilePlane);

    public GpuField U => Plane(UAt); public GpuField V => Plane(VAt); public GpuField Theta => Plane(ThetaAt); public GpuField Q => Plane(QAt); public GpuField Mixing => Plane(MixingAt); public GpuField SeaSlab => Plane(SeaSlabAt);
    public GpuField Ps => Plane(PsAt); public GpuField ExnerS => Plane(ExnerSAt); public GpuField SeaT => Plane(SeaTAt); public GpuField MixDepth => Plane(MixDepthAt); public GpuField SeaGain => Plane(SeaGainAt); public GpuField SunBelow => Plane(SunBelowAt);
    public GpuField WindStir => Plane(WindStirAt); public GpuField DeepT => Plane(DeepTAt); public GpuField SeaU => Plane(SeaUAt); public GpuField SeaV => Plane(SeaVAt); public GpuField SeaDepth => Plane(SeaDepthAt); public GpuField DriftU => Plane(DriftUAt);
    public GpuField DriftV => Plane(DriftVAt); public GpuField GroundPhi => Plane(GroundPhiAt); public GpuField SunNow => Plane(SunNowAt); public GpuField SunTop => Plane(SunTopAt); public GpuField SunGround => Plane(SunGroundAt); public GpuField SkyGlow => Plane(SkyGlowAt);
    public GpuField HeatOut => Plane(HeatOutAt); public GpuField SunReflected => Plane(SunReflectedAt); public GpuField Cloud => Plane(CloudAt); public GpuField ConvCloud => Plane(ConvCloudAt); public GpuField Ash => Plane(AshAt); public GpuField Albedo => Plane(AlbedoAt);
    public GpuField SurfaceT => Plane(SurfaceTAt); public GpuField GroundGlow => Plane(GroundGlowAt); public GpuField AirT => Plane(AirTAt); public GpuField StressX => Plane(StressXAt); public GpuField StressY => Plane(StressYAt); public GpuField Friction => Plane(FrictionAt);
    public GpuField Sensible => Plane(SensibleAt); public GpuField Evaporation => Plane(EvaporationAt); public GpuField Rain => Plane(RainAt); public GpuField Snow => Plane(SnowAt); public GpuField StressDayX => Plane(StressDayXAt); public GpuField StressDayY => Plane(StressDayYAt);
    public GpuField Ice => Plane(IceAt); public GpuField IceT => Plane(IceTAt); public GpuField IceHeat => Plane(IceHeatAt);
    public GpuField Height => Plane(HeightAt); public GpuField Roughness => Plane(RoughnessAt); public GpuField SeaFloor => Plane(SeaFloorAt); public GpuField LandFraction => Plane(LandFractionAt); public GpuField WallEast => Plane(WallEastAt); public GpuField WallNorth => Plane(WallNorthAt);
    public GpuField Months => Plane(MonthsAt); public GpuField DaySums => Plane(DaySumsAt); public GpuField Pushes => Plane(PushesAt); public GpuField Still => Plane(StillAt); public GpuField Diary => Plane(DiaryAt); public GpuField Coasts => Plane(CoastsAt);
    public GpuField Work => Plane(WorkAt);
    public GpuField SkinT => Tile(SkinTAt); public GpuField SoilT => Tile(SoilTAt); public GpuField SoilWater => Tile(SoilWaterAt); public GpuField SnowPack => Tile(SnowPackAt); public GpuField Greenness => Tile(GreennessAt);
    public GpuField TileAirT => Tile(TileAirTAt); public GpuField TileRain => Tile(TileRainAt); public GpuField TileSnow => Tile(TileSnowAt); public GpuField TileHeight => Tile(TileHeightAt); public GpuField ClimbFromWest => Tile(ClimbFromWestAt);
    public GpuField ClimbFromEast => Tile(ClimbFromEastAt); public GpuField ClimbFromSouth => Tile(ClimbFromSouthAt); public GpuField ClimbFromNorth => Tile(ClimbFromNorthAt);
    public GpuField RowSums => new(_all, RowSumsAt, NY); public GpuField Totals => new(_all, TotalsAt, 1);

    public bool IsLand(int c) => _all[IsLandAt * S + c] != 0; public bool IsLake(int c) => _all[IsLakeAt * S + c] != 0; public int TileStart(int c) => (int)_all[TileStartAt * S + c];
    public bool TileIsLand(int t) => _all[TileIsLandAt + t] != 0; public bool TileIsIceSheet(int t) => _all[TileIsIceSheetAt + t] != 0; public bool TileGrowsPlants(int t) => _all[TileGrowsPlantsAt + t] != 0;
    public GpuField TileReflects => Tile(TileReflectsAt); public GpuField TileSoilRoom => Tile(TileSoilRoomAt); public GpuField TileHeatStorage => Tile(TileHeatStorageAt);
    public float Size => _all[PlanetAt]; public float Gravity => _all[PlanetAt + 1];
    public float Lat(int j) => _all[LatAt + j]; public float Dx(int j) => _all[DxAt + j]; public float DxFace(int j) => _all[DxFaceAt + j]; public float SinFace(int j) => _all[SinFaceAt + j];
    public float Area(int j) => _all[AreaAt + j]; public float SeaTurn(int j) => _all[SeaTurnAt + j]; public float SeaTurnFace(int j) => _all[SeaTurnAt + Row0 + j];
    public float Thick(int k) => _all[LevelsAt + k]; public float Mid(int k) => _all[LevelsAt + (N + 1) + k]; public float ExnerK(int k) => _all[LevelsAt + 2 * (N + 1) + k]; public float Edge(int k) => _all[LevelsAt + 3 * (N + 1) + k];
    public float SlabEdge(int k) => _all[SlabEdgeAt + k];
    public int West(int f) => f % Stride == Halo ? f + NX - 1 : f - 1;
    public int East(int f) => f % Stride == Halo + NX - 1 ? f - NX + 1 : f + 1;

    // --- only for the wind steps ---
    /// <summary>Any plane by number.</summary>
    internal ref float P(int plane, int f) => ref _all[plane * S + f];
    internal ref float Bites(int k, int j) => ref _all[BitesAt + k * NY + j];
    internal float Weight(int filter, int j, int d) => _all[filter + j * (NX / 2 + 1) + d];

    // --- which array of the ordinary world belongs where ---
    internal static IEnumerable<(float[] Array, int At)> Open(World w)
    {
        foreach (var (set, plane) in new[] { (w.U, UAt), (w.V, VAt), (w.Theta, ThetaAt), (w.Q, QAt), (w.SeaSlab, SeaSlabAt) })
            for (int k = 0; k < set.Length; k++) yield return (set[k], (plane + k) * S);
        yield return (w.Ps, PsAt * S); yield return (w.ExnerS, ExnerSAt * S); yield return (w.SeaT, SeaTAt * S); yield return (w.MixDepth, MixDepthAt * S); yield return (w.SeaGain, SeaGainAt * S);
        yield return (w.SunBelow, SunBelowAt * S); yield return (w.WindStir, WindStirAt * S); yield return (w.DeepT, DeepTAt * S); yield return (w.SeaU, SeaUAt * S); yield return (w.SeaV, SeaVAt * S);
        yield return (w.SeaDepth, SeaDepthAt * S); yield return (w.DriftU, DriftUAt * S); yield return (w.DriftV, DriftVAt * S); yield return (w.GroundPhi, GroundPhiAt * S); yield return (w.SunNow, SunNowAt * S);
        yield return (w.SunTop, SunTopAt * S); yield return (w.SunGround, SunGroundAt * S); yield return (w.SkyGlow, SkyGlowAt * S); yield return (w.HeatOut, HeatOutAt * S); yield return (w.SunReflected, SunReflectedAt * S);
        yield return (w.Cloud, CloudAt * S); yield return (w.ConvCloud, ConvCloudAt * S); yield return (w.Ash, AshAt * S); yield return (w.Albedo, AlbedoAt * S); yield return (w.SurfaceT, SurfaceTAt * S);
        yield return (w.GroundGlow, GroundGlowAt * S); yield return (w.AirT, AirTAt * S); yield return (w.StressX, StressXAt * S); yield return (w.StressY, StressYAt * S); yield return (w.Friction, FrictionAt * S);
        yield return (w.Sensible, SensibleAt * S); yield return (w.Evaporation, EvaporationAt * S); yield return (w.Rain, RainAt * S); yield return (w.Snow, SnowAt * S); yield return (w.StressDayX, StressDayXAt * S);
        yield return (w.StressDayY, StressDayYAt * S); yield return (w.Ice, IceAt * S); yield return (w.IceT, IceTAt * S); yield return (w.IceHeat, IceHeatAt * S);
    }
    internal static IEnumerable<(float[] Array, int At)> OpenTiles(World w)
    {
        yield return (w.SkinT, SkinTAt); yield return (w.SoilT, SoilTAt); yield return (w.SoilWater, SoilWaterAt); yield return (w.SnowPack, SnowPackAt); yield return (w.Greenness, GreennessAt); yield return (w.TileAirT, TileAirTAt); yield return (w.TileRain, TileRainAt); yield return (w.TileSnow, TileSnowAt);
    }
    internal static IEnumerable<(float[] Array, int At)> Private(World w)
    {
        foreach (var (set, plane) in new[] { (w.Mixing, MixingAt), (w.DaySums, DaySumsAt), (w.Pushes, PushesAt), (w.Diary, DiaryAt) })
            for (int k = 0; k < set.Length; k++) yield return (set[k], (plane + k) * S);
        yield return (w.Still, StillAt * S); yield return (w.Totals, TotalsAt);
    }
    internal static IEnumerable<(float[] Array, int At)> Monthly(World w) => w.Climate.All.Select((a, m) => (a, (MonthsAt + m) * S));
    internal static IEnumerable<(float[] Array, int At)> Ground(World w)
    {
        var g = w.Terrain;
        static float[] Bits(bool[] b) => Array.ConvertAll(b, x => x ? 1f : 0f);
        yield return (g.Height, HeightAt * S); yield return (g.Roughness, RoughnessAt * S); yield return (g.SeaFloor, SeaFloorAt * S); yield return (g.LandFraction, LandFractionAt * S); yield return (g.WallEast, WallEastAt * S); yield return (g.WallNorth, WallNorthAt * S);
        yield return (g.TileHeight, TileHeightAt); yield return (g.ClimbFromWest, ClimbFromWestAt); yield return (g.ClimbFromEast, ClimbFromEastAt); yield return (g.ClimbFromSouth, ClimbFromSouthAt); yield return (g.ClimbFromNorth, ClimbFromNorthAt);
        yield return (Bits(g.IsLand), IsLandAt * S); yield return (Bits(g.IsLake), IsLakeAt * S); yield return (Array.ConvertAll(g.TileStart, x => (float)x), TileStartAt * S);
        yield return (Bits(g.TileIsLand), TileIsLandAt); yield return (Bits(g.TileIsIceSheet), TileIsIceSheetAt);
        yield return (g.TileReflects, TileReflectsAt); yield return (g.TileSoilRoom, TileSoilRoomAt); yield return (g.TileHeatStorage, TileHeatStorageAt);
        yield return (Array.ConvertAll(g.TileGround, x => w.Terrain.TypeOf(x).Plants ? 1f : 0f), TileGrowsPlantsAt);
    }
    internal static IEnumerable<(float[] Array, int At)> Sea(World w)
    {
        for (int k = 0; k < w.Coasts.Length; k++) yield return (w.Coasts[k], (CoastsAt + k) * S);
        yield return (w.SeaTurn[0], SeaTurnAt); yield return (w.SeaTurn[1], SeaTurnAt + Row0);
    }
    internal static IEnumerable<(float[] Array, int At)> Constants(World w)
    {
        yield return ([w.Size, w.Gravity], PlanetAt);
        yield return (SphereGrid.Lat, LatAt); yield return (SphereGrid.Dx, DxAt); yield return (SphereGrid.DxFace, DxFaceAt); yield return (SphereGrid.SinFace, SinFaceAt); yield return (SphereGrid.Area, AreaAt);
        yield return (World.Thick, LevelsAt); yield return (World.Mid, LevelsAt + (N + 1)); yield return (World.ExnerK, LevelsAt + 2 * (N + 1)); yield return (World.Edge, LevelsAt + 3 * (N + 1));
        yield return (Layers.WarmSeaLayer.Edge, SlabEdgeAt); yield return (Enumerable.Repeat(1f, N * NY).ToArray(), BitesAt);
        foreach (var (filter, at) in new[] { (PolarFilter.Waves, WavesAt), (PolarFilter.Detail, DetailAt) })
        {
            var weights = new float[NY * (NX / 2 + 1)];
            for (int j = 0; j < NY; j++) if (filter.Kernel(j) is { } row) Array.Copy(row, 0, weights, j * (NX / 2 + 1), NX / 2 + 1);
            yield return (weights, at);
        }
    }
}
