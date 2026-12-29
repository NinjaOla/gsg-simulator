namespace WeatherSim.Grid;

/// <summary>
/// 192 longitudes x 94 latitudes = 18,048 cells on the normal grid. Build with -p:GridScale=2 or 4 for cells that many times smaller each way.
///
/// Two index spaces:
///   cell index  c = j * NX + i                    used by surface, ocean output, UI
///   field index f = (j + 1) * Stride + Halo + i   used by atmosphere and ocean dynamics; has a wrap-around
///                                                 halo in longitude so inner loops never test for the seam
/// Row 0 is the south pole. Winds are staggered (Arakawa C grid): U[f] sits on the cell's east face and
/// V[f] on its north face, which is what lets pressure differences drive wind without grid noise.
/// </summary>
public static class SphereGrid
{
    /// <summary>How many times finer than the normal grid, each way. Set when building: -p:GridScale=1, 2 or 4. Time steps and small-scale mixing follow it.</summary>
#if GRID4
    public const int Finer = 4;
#elif GRID2
    public const int Finer = 2;
#else
    public const int Finer = 1;
#endif
    public const int NX = 192 * Finer, NY = 94 * Finer, Cells = NX * NY;
    public const int Halo = 4, Stride = NX + 2 * Halo, FieldSize = Stride * (NY + 2);
    /// <summary>Subcells per cell side: a refined cell is 4 x 4 on the normal grid. Subcells stay about 50 km on every grid.</summary>
    public const int Sub = 4 / Finer;
    /// <summary>File name of the saved world for this grid. A world saved on one grid does not load on another.</summary>
    public static readonly string StateName = Finer == 1 ? "earth.state" : $"earth-x{Finer}.state";
    /// <summary>Where that file is, from tools/WeatherSim. The normal grid uses the one of the game's Earth.</summary>
    public static readonly string StatePath = Finer == 1 ? "../../src/SimEngine.Game/data/packs/earth-old/bodies/earth/climate/simulated/start.state" : "src/WeatherSim.Web/data/" + StateName;

    public const float DLon = 2 * MathF.PI / NX, DLat = MathF.PI / NY;
    /// <summary>North-south size of a cell in metres.</summary>
    public const float Dy = Physics.EarthRadius * DLat;

    public static readonly float[] Lat = new float[NY];        // cell centre, radians
    public static readonly float[] Dx = new float[NY];         // east-west size at centre, m
    public static readonly float[] DxFace = new float[NY + 1]; // [j] = length of row j's south face; [j+1] = north face
    public static readonly float[] SinFace = new float[NY + 1];
    public static readonly float[] Area = new float[NY];

    static SphereGrid()
    {
        const float a = Physics.EarthRadius;
        for (int j = 0; j <= NY; j++)
        {
            float lat = -MathF.PI / 2 + j * DLat;
            SinFace[j] = MathF.Sin(lat);
            DxFace[j] = j == 0 || j == NY ? 0 : a * MathF.Cos(lat) * DLon;
        }
        for (int j = 0; j < NY; j++)
        {
            Lat[j] = -MathF.PI / 2 + (j + 0.5f) * DLat;
            Dx[j] = a * MathF.Cos(Lat[j]) * DLon;
            Area[j] = a * a * DLon * (SinFace[j + 1] - SinFace[j]);
        }
    }

    public static int F(int i, int j) => (j + 1) * Stride + Halo + i;
    public static int C(int i, int j) => j * NX + i;
    public static int Row(int j) => (j + 1) * Stride + Halo;
    public static float LatDeg(int j) => Lat[j] * 180 / MathF.PI;
    public static float LonDeg(int i) => -180 + (i + 0.5f) * 360f / NX;
    public static int RowOf(float latDeg) => Math.Clamp((int)((latDeg + 90) * NY / 180), 0, NY - 1);
    public static int ColOf(float lonDeg) => (int)(((lonDeg + 180) % 360 + 360) % 360 * NX / 360) % NX;
    public static int CellAt(float latDeg, float lonDeg) => C(ColOf(lonDeg), RowOf(latDeg));

    public static void FillHalo(float[] a, int j)
    {
        int r = Row(j);
        for (int h = 1; h <= Halo; h++) { a[r - h] = a[r + NX - h]; a[r + NX - 1 + h] = a[r + h - 1]; }
    }

    public static void FillHalo(float[] a)
    {
        for (int j = 0; j < NY; j++) FillHalo(a, j);
    }

    public static float GlobalMean(Func<int, float> cellValue)
    {
        double s = 0, w = 0;
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++) { s += cellValue(C(i, j)) * Area[j]; w += Area[j]; }
        return (float)(s / w);
    }
}

/// <summary>Splits the rows across CPU cores.</summary>
public static class Rows
{
    static readonly int Chunks = Math.Min(Environment.ProcessorCount, 16);

    public static void Parallel(Action<int, int> body)
    {
        if (Chunks == 1) { body(0, SphereGrid.NY); return; }
        System.Threading.Tasks.Parallel.For(0, Chunks, c =>
            body(SphereGrid.NY * c / Chunks, SphereGrid.NY * (c + 1) / Chunks));
    }
}
