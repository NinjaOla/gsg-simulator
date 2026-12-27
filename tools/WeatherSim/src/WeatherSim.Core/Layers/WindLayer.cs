using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WeatherSim.Compute;
using WeatherSim.Grid;
using static WeatherSim.Grid.SphereGrid;
using Vec = System.Numerics.Vector<float>;

namespace WeatherSim.Layers;

/// <summary>
/// The moving atmosphere: Newton's second law for a thin shell of air on a rotating sphere (the primitive equations).
/// Nothing here knows about trade winds, jet streams or monsoons. Per step of under 4 minutes:
///
///   1. Wind carries air mass, heat and moisture.                  (finite volume, monotone)
///   2. New mass and heat give new pressure differences.           (hydrostatic)
///   3. Pressure differences push the wind; rotation turns it.     (the Coriolis term is <see cref="_coriolis"/>)
///
/// Inner loops use Vector&lt;float&gt;, so 8 cells advance per instruction on AVX2. That does not translate to a graphics card, so the steps are
/// written a second time in <see cref="Compute.WindOnGpu"/>: change both, and run the "gpu" proof to see that they still agree.
/// </summary>
public sealed class WindLayer : ICellLayer
{
    public string Name => "Wind and pressure";
    public Cadence Every => Cadence.Hourly;

    /// <summary>With 12 steps an hour, strong winds over the Antarctic ice could set off ripples that grew until the numbers blew up. 14 is enough to stop it; 16 leaves a margin.</summary>
    public const int StepsPerHour = 16 * Finer;
    internal const float Dt = 3600f / StepsPerHour;
    /// <summary>
    /// Steps in this hour. Wind needs half the time to cross a planet half as wide. In these equations that is the same as an hour of twice as many
    /// steps on Earth's grid, with half the turning in each. So everything here is written, and tuned, for Earth's size.
    /// </summary>
    internal static int StepsIn(World w)
    {
        double each = StepsPerHour / (double)w.Size;
        return (int)(Math.Floor((w.Clock.Hour + 1) * each) - Math.Floor(w.Clock.Hour * each));
    }

    /// <summary>The brakes and the polar seep below were tuned with 5-minute steps. This keeps their strength per hour the same for any step.</summary>
    internal const float StepShare = Dt / 300f * Finer;
    const float Cp = Physics.Cp;
    // Reference column: theta = RefA + RefB x + RefC x^4 with x = 1 - exner, close to the real atmosphere up to 30 km.
    // Subtracting it keeps still air still over steep mountains.
    internal const float RefA = 288f, RefB = 100f, RefC = 900f;

    /// <summary>
    /// Fourth-order smoothing per second. Removes ripples two cells wide in hours, leaves weather systems alone.
    /// It must act on every step: applied once an hour it falls in rhythm with pressure waves and feeds them.
    /// </summary>
    internal const float Smoothing = 0.005f / 3600 * Finer;

    /// <summary>Resists pressure while it is changing fast. Quiets sound-like waves that circle the globe in a day and a half; storms do not notice.</summary>
    internal const float WaveBrake = 0.12f;

    /// <summary>Resists air rushing into or out of a single cell, so rising motion spreads over real weather systems. Stronger near the lid.</summary>
    internal const float SpreadBrake = 0.002f;

    /// <summary>Jet streams peak near 110 m/s. Anything faster is the solver ringing over steep ice, so it is cut off.</summary>
    internal const float TopSpeed = 115f;

    static readonly int N = World.Levels;
    static readonly int VL = Vector<float>.Count;

    readonly float[] _coriolis = new float[NY + 1];             // at row faces
    readonly float[][] _fluxE = New(), _fluxN = New();          // air mass crossing faces in one step
    readonly float[][] _down = New(1);                          // mass sinking through the bottom of each level
    readonly float[][] _div = New(), _vort = New(), _kin = New();
    readonly float[][] _mass = New(), _th = New(), _q = New(), _thN = New(), _qN = New();
    readonly float[][] _phi = New(), _thDev = New(), _mass2 = New(), _lapU = New(), _lapV = New();
    readonly float[][] _au = New(), _av = New();
    readonly float[] _surf = new float[FieldSize], _rise = new float[FieldSize];

    static float[][] New(int extra = 0)
    {
        var a = new float[World.Levels + extra][];
        for (int k = 0; k < a.Length; k++) a[k] = new float[FieldSize];
        return a;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vec Ld(float[] a, int i) => Vector.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(a), (nuint)i);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void St(float[] a, int i, Vec v) => v.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(a), (nuint)i);

    public void Update(World w) => Run(new OnCpu(w));
    public void Run(IRunner run)
    {
        var w = run.World;
        w.Spin = Math.Clamp(w.Spin + (w.Options.Rotation ? 1 : -1) / 240f, 0, 1);
        for (int j = 0; j <= NY; j++) _coriolis[j] = 2 * Physics.Omega * (w.Spin * w.Turn * w.Size) * SinFace[j];

        run.Wrap(w.Mixing); run.Cells<Friction>(new Now { A = w.Spin * Physics.Saturate(1.5f * w.Turn) });
        if (!run.OnGpu) Rows.Parallel((j0, j1) =>
        {
            for (int k = 0; k < N; k++) for (int j = j0; j < j1; j++) { PolarFilter.Detail.Apply(w.U[k], Row(j), j); PolarFilter.Detail.Apply(w.V[k], Row(j), j); }
        });
        else WindOnGpu.DropDetail(run);
        run.Wrap(w.U); run.Wrap(w.V); run.Wrap(w.Work[LoseU..(LoseU + World.LevelCount)]);
        run.Cells<FrictionHeat>(); run.Wrap(w.Theta);

        run.Wrap(w.Q); run.Cells<Eddies>(); run.Wrap(w.Work[StirE..(StirE + World.LevelCount)]);
        run.Cells<TakeEddies>(); run.Wrap(w.Q);

        run.Each<RowWarmth>(NY); run.Cells<StillAir>(); run.Wrap(w.Still);
        if (run.OnGpu) { WindOnGpu.Hour(run); return; }
        for (int s = StepsIn(w); s > 0; s--) Step(w);
        KeepAirMass(w);
    }

    // places in the scratch space
    const int LoseU = 0, LoseV = World.LevelCount, StirE = 0, StirN = World.LevelCount;

    struct RowWarmth : ICell
    {
        public void At<W, A>(W w, Now now, int j) where W : struct, IWorld<A> where A : struct, IField
        {
            const int k = World.LevelCount - 1;
            float mean = 0;
            for (int i = 0; i < NX; i++) { int f = F(i, j); mean += w.Theta[k, f] * w.ExnerK(k) * w.ExnerS[f] / NX; }
            w.RowSums[0, j] = mean;
        }
    }

    struct StillAir : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            float z = w.GroundPhi[c] / w.Gravity;
            w.Still[F(c % NX, c / NX)] = Physics.P0 * MathF.Exp(-w.Gravity * z / (Physics.Rd * (w.RowSums[0, c / NX] + 0.00325f * z)));
        }
    }

    void Step(World w)
    {
        Rows.Parallel((a, b) => FluxesAndSpin(w, a, b));
        Rows.Parallel((a, b) => VerticalMotion(w, a, b));
        Rows.Parallel((a, b) => { Turning(w, a, b); CarryEastWest(w, a, b); });
        Rows.Parallel((a, b) => FluxNorthSouth(a, b));
        Rows.Parallel((a, b) => { CarryNorthSouthAndVertical(w, a, b); Hydrostatic(w, a, b); });
        Rows.Parallel((a, b) => Push(w, a, b));
        w.WindSteps++;
    }

    /// <summary>Mass flux through every face, kinetic energy, and vorticity (how fast the air spins).</summary>
    void FluxesAndSpin(World w, int j0, int j1)
    {
        for (int k = 0; k < N; k++)
        {
            float[] u = w.U[k], v = w.V[k], ps = w.Ps;
            for (int j = j0; j < j1; j++)
            {
                int r = Row(j);
                bool top = j == NY - 1;
                var fe = new Vec(0.5f * Dt * World.Thick[k] * Dy);
                var cx = new Vec(Dt / Dx[j]); var cy = new Vec(Dt / Dy); var cap = new Vec(MathF.Sqrt(0.5f / MathF.Cos(Lat[j])));
                var fn = new Vec(top ? 0 : 0.5f * Dt * World.Thick[k] * DxFace[j + 1]);
                float ks = j == 0 ? 0 : DxFace[j] / (DxFace[j] + DxFace[j + 1]), kn = 1 - ks;
                var ws = new Vec(0.5f * ks); var wn = new Vec(0.5f * kn); var quarter = new Vec(0.25f);
                float area = top ? 1 : Physics.EarthRadius * Physics.EarthRadius * DLon * (MathF.Sin(Lat[Math.Min(j + 1, NY - 1)]) - MathF.Sin(Lat[j]));
                var dy = new Vec(Dy / area); var dxn = new Vec(top ? 0 : Dx[j + 1] / area); var dxs = new Vec(Dx[j] / area);
                for (int i = r; i < r + NX; i += VL)
                {
                    Vec p = Ld(ps, i), uu = Ld(u, i), uw = Ld(u, i - 1), vv = Ld(v, i), vs = Ld(v, i - Stride);
                    // Lean each face value upwind by the distance travelled in a step (Lax-Wendroff). A plain average
                    // makes pressure ripples grow wherever the wind is strong.
                    Vec pe = Ld(ps, i + 1), pn = Ld(ps, i + Stride);
                    Vec ce = Vector.Max(-cap, Vector.Min(cap, uu * cx)), cn = vv * cy;
                    St(_fluxE[k], i, fe * uu * (p + pe - ce * (pe - p)));
                    St(_fluxN[k], i, fn * vv * (p + pn - cn * (pn - p)));
                    St(_kin[k], i, quarter * (uu * uu + uw * uw) + wn * vv * vv + ws * vs * vs);
                    if (!top) St(_vort[k], i, (Ld(v, i + 1) - vv) * dy - (Ld(u, i + Stride) * dxn - uu * dxs));
                }
                if (top) Array.Clear(_vort[k], r, NX);
                Laplace(u, _lapU[k], j); Laplace(v, _lapV[k], j);
                PolarFilter.Waves.Apply(_fluxE[k], r, j);
                SettlePolarRipples(w, k, j);
                FillHalo(_lapU[k], j); FillHalo(_lapV[k], j);
                FillHalo(_fluxE[k], j); FillHalo(_kin[k], j); FillHalo(_vort[k], j);
            }
        }
    }

    /// <summary>
    /// The polar filter hides short ripples from the pressure force, so nothing would stop them growing. Let air seep
    /// sideways between the narrow polar cells to even them out. Works on pressure relative to what the terrain explains.
    /// </summary>
    void SettlePolarRipples(World w, int k, int j)
    {
        float a = PolarSeep(j);
        if (a == 0) return;
        a *= Area[j] * World.Thick[k];
        int r = Row(j);
        for (int i = 0; i < NX; i++)
        {
            int f = r + i, e = i == NX - 1 ? r : f + 1;
            float here = w.Still[f], east = w.Still[e];
            _fluxE[k][f] += a * 0.5f * (here + east) * (w.Ps[f] / here - w.Ps[e] / east);
        }
    }

    static float PolarSeep(int j) => PolarSeep(Dx[j]);
    internal static float PolarSeep(float dx) => 0.2f * StepShare * Physics.Saturate((110_000f - dx * Finer) / 50_000f);

    static void Laplace(float[] a, float[] o, int j)
    {
        int r = Row(j);
        for (int i = r; i < r + NX; i += VL) St(o, i, LaplaceAt(a, i, j));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vec LaplaceAt(float[] a, int i, int j)
    {
        // Cells narrow toward the poles, so the east-west part counts for more there.
        Vec here = Ld(a, i), two = here + here;
        return new Vec(Squeeze[j]) * (Ld(a, i - 1) + Ld(a, i + 1) - two) + Ld(a, j == 0 ? i : i - Stride) + Ld(a, j == NY - 1 ? i : i + Stride) - two;
    }

    static readonly float[] Squeeze = [.. Dx.Select(dx => MathF.Min(3, Dy * Dy / (dx * dx)))];

    /// <summary>Air squeezed together must rise. Integrates the horizontal convergence from the top down.</summary>
    void VerticalMotion(World w, int j0, int j1)
    {
        for (int j = j0; j < j1; j++)
        {
            int r = Row(j);
            var inv = new Vec(1 / Area[j]);
            for (int i = r; i < r + NX; i += VL)
            {
                Vec total = Vec.Zero;
                for (int k = 0; k < N; k++)
                {
                    Vec d = (Ld(_fluxE[k], i) - Ld(_fluxE[k], i - 1) + Ld(_fluxN[k], i) - Ld(_fluxN[k], i - Stride)) * inv;
                    St(_div[k], i, d); total += d;
                }
                Vec sum = Vec.Zero;
                for (int k = 0; k < N - 1; k++)
                {
                    sum += Ld(_div[k], i);
                    St(_down[k], i, new Vec(World.Edge[k + 1]) * total - sum);
                }
            }
            for (int k = 0; k < N; k++) { FillHalo(_down[k], j); FillHalo(_div[k], j); }
        }
    }

    /// <summary>Wind change from rotation (Coriolis + the air's own spin), momentum carried by the flow, and vertical motion.</summary>
    void Turning(World w, int j0, int j1)
    {
        for (int k = 0; k < N; k++)
        {
            float[] u = w.U[k], v = w.V[k], vort = _vort[k], kin = _kin[k];
            for (int j = j0; j < j1; j++)
            {
                int r = Row(j); bool top = j == NY - 1;
                var fN = new Vec(_coriolis[j + 1]); var fS = new Vec(_coriolis[j]);
                var cN = new Vec(0.25f * DxFace[j + 1] / Dx[j]); var cS = new Vec(0.25f * DxFace[j] / Dx[j]);
                var gx = new Vec(1 / Dx[j]); var gy = new Vec(1 / Dy); var q = new Vec(0.25f); var half = new Vec(0.5f);
                var vert = new Vec(0.25f / (Dt * World.Thick[k])); var two = new Vec(2f); var smooth = new Vec(Smoothing);
                var spread = new Vec(SpreadBrake * StepShare * (k == 0 ? 6 : k == 1 ? 3 : 1) * Dy * Dy / (Dt * Dt * World.Thick[k])); float[] div = _div[k];
                for (int i = r; i < r + NX; i += VL)
                {
                    Vec vN = Ld(v, i) + Ld(v, i + 1), vS = Ld(v, i - Stride) + Ld(v, i + 1 - Stride);
                    Vec uu = Ld(u, i), vv = Ld(v, i);
                    Vec eN = fN + Ld(vort, i), eS = j == 0 ? Vec.Zero : fS + Ld(vort, i - Stride);
                    Vec du = cN * eN * vN + cS * eS * vS - (Ld(kin, i + 1) - Ld(kin, i)) * gx;
                    Vec dv = Vec.Zero;
                    if (!top)
                    {
                        Vec uE = uu + Ld(u, i + Stride), uW = Ld(u, i - 1) + Ld(u, i - 1 + Stride);
                        dv = -q * (eN * uE + (fN + Ld(vort, i - 1)) * uW) - (Ld(kin, i + Stride) - Ld(kin, i)) * gy;
                    }
                    Vec p = Ld(w.Ps, i), pe = two / (p + Ld(w.Ps, i + 1)), pn = two / (p + Ld(w.Ps, i + Stride));
                    if (k < N - 1)
                    {
                        Vec d = Ld(_down[k], i);
                        du -= vert * pe * (d + Ld(_down[k], i + 1)) * (Ld(w.U[k + 1], i) - uu);
                        if (!top) dv -= vert * pn * (d + Ld(_down[k], i + Stride)) * (Ld(w.V[k + 1], i) - vv);
                    }
                    if (k > 0)
                    {
                        Vec d = Ld(_down[k - 1], i);
                        du -= vert * pe * (d + Ld(_down[k - 1], i + 1)) * (uu - Ld(w.U[k - 1], i));
                        if (!top) dv -= vert * pn * (d + Ld(_down[k - 1], i + Stride)) * (vv - Ld(w.V[k - 1], i));
                    }
                    Vec squeeze = Ld(div, i);
                    du += spread * gx * pe * half * (Ld(div, i + 1) - squeeze);
                    if (!top) dv += spread * gy * pn * half * (Ld(div, i + Stride) - squeeze);
                    du -= smooth * LaplaceAt(_lapU[k], i, j);
                    if (!top) dv -= smooth * LaplaceAt(_lapV[k], i, j);
                    St(_au[k], i, du); St(_av[k], i, dv);
                }
            }
        }
    }

    static Vec Limited(Vec a, Vec b)
    {
        // van Leer slope: smooth where the field is smooth, zero at a peak, so no false highs or lows appear
        Vec ab = a * b;
        return Vector.ConditionalSelect(Vector.GreaterThan(ab, new Vec(1e-20f)), (ab + ab) / (a + b), Vec.Zero);
    }

    void CarryEastWest(World w, int j0, int j1)
    {
        var slope = new float[Stride]; var face = new float[Stride];
        for (int k = 0; k < N; k++)
            for (int j = j0; j < j1; j++)
            {
                int r = Row(j);
                float inv = 1 / Area[j], thick = World.Thick[k];
                Vec most = Vec.Zero, sigma = new Vec(thick);
                for (int i = r; i < r + NX; i += VL)
                {
                    Vec m = sigma * Ld(w.Ps, i); St(_mass[k], i, m);
                    most = Vector.Max(most, Vector.Abs(Ld(_fluxE[k], i)) / m);
                }
                float worst = 0;
                for (int v = 0; v < VL; v++) worst = MathF.Max(worst, most[v] * inv);
                FillHalo(_mass[k], j);
                // Polar cells are narrow; wind can cross several per step there, so take smaller bites.
                int bites = Math.Clamp((int)MathF.Ceiling(worst / 0.8f), 1, 60);
                Array.Copy(w.Theta[k], r - Halo, _th[k], r - Halo, Stride);
                Array.Copy(w.Q[k], r - Halo, _q[k], r - Halo, Stride);
                for (int bite = 0; bite < bites; bite++)
                {
                    if (bite > 0) { FillHalo(_th[k], j); FillHalo(_q[k], j); FillHalo(_mass[k], j); }
                    float share = 1f / bites;
                    for (int pass = 0; pass < 2; pass++)
                        BiteEastWest(pass == 0 ? _th[k] : _q[k], _mass[k], _fluxE[k], r, inv, share, slope, face);
                    var s = new Vec(share * inv);
                    for (int i = r; i < r + NX; i += VL)
                        St(_mass[k], i, Ld(_mass[k], i) - s * (Ld(_fluxE[k], i) - Ld(_fluxE[k], i - 1)));
                }
                FillHalo(_th[k], j); FillHalo(_q[k], j); FillHalo(_mass[k], j);
                float seep = PolarSeep(j);
                if (seep > 0) { Seep(_th[k], _mass[k], r, seep, face); Seep(_q[k], _mass[k], r, seep, face); }
            }
    }

    static void Seep(float[] x, float[] mass, int r, float amount, float[] flux)
    {
        for (int i = 0; i <= NX; i++) flux[i] = amount * MathF.Min(mass[r + i - 1], mass[r + i]) * (x[r + i - 1] - x[r + i]);
        for (int i = 0; i < NX; i++) x[r + i] += (flux[i] - flux[i + 1]) / mass[r + i];
        for (int h = 1; h <= Halo; h++) { x[r - h] = x[r + NX - h]; x[r + NX - 1 + h] = x[r + h - 1]; }
    }

    static void BiteEastWest(float[] x, float[] mass, float[] flux, int r, float inv, float share, float[] slope, float[] face)
    {
        const int H = Halo;
        for (int i = 0; i < NX; i += VL)
        {
            Vec c = Ld(x, r + i);
            St(slope, H + i, Limited(c - Ld(x, r + i - 1), Ld(x, r + i + 1) - c));
        }
        slope[H - 1] = slope[H + NX - 1]; slope[H + NX] = slope[H];
        var s = new Vec(share); var a = new Vec(inv); var half = new Vec(0.5f);
        for (int i = 0; i < NX; i += VL)
        {
            Vec f = s * Ld(flux, r + i), courant = f * a;
            Vec west = Ld(x, r + i) + half * (Vec.One - courant / Ld(mass, r + i)) * Ld(slope, H + i);
            Vec east = Ld(x, r + i + 1) - half * (Vec.One + courant / Ld(mass, r + i + 1)) * Ld(slope, H + i + 1);
            St(face, H + i, f * Vector.ConditionalSelect(Vector.GreaterThan(f, Vec.Zero), west, east));
        }
        face[H - 1] = face[H + NX - 1];
        for (int i = 0; i < NX; i += VL)
        {
            Vec m = Ld(mass, r + i), f = s * (Ld(flux, r + i) - Ld(flux, r + i - 1));
            St(x, r + i, (Ld(x, r + i) * m - a * (Ld(face, H + i) - Ld(face, H + i - 1))) / (m - a * f));
        }
    }

    /// <summary>Stores heat and moisture crossing each north face, in _div (heat) and _kin (moisture), which are free by now.</summary>
    void FluxNorthSouth(int j0, int j1)
    {
        var half = new Vec(0.5f);
        for (int k = 0; k < N; k++)
            for (int j = j0; j < j1; j++)
            {
                int r = Row(j);
                if (j == NY - 1) { Array.Clear(_div[k], r, NX); Array.Clear(_kin[k], r, NX); continue; }
                var aS = new Vec(1 / Area[j]); var aN = new Vec(1 / Area[j + 1]);
                bool sFlat = j == 0, nFlat = j == NY - 2;
                for (int i = r; i < r + NX; i += VL)
                {
                    Vec f = Ld(_fluxN[k], i), north = Vec.Zero;
                    Vec cS = half * (Vec.One - f * aS / Ld(_mass[k], i)), cN = half * (Vec.One + f * aN / Ld(_mass[k], i + Stride));
                    var up = Vector.GreaterThan(f, Vec.Zero);
                    for (int pass = 0; pass < 2; pass++)
                    {
                        float[] x = pass == 0 ? _th[k] : _q[k];
                        Vec x0 = Ld(x, i), x1 = Ld(x, i + Stride), d = x1 - x0;
                        Vec s0 = sFlat ? Vec.Zero : Limited(x0 - Ld(x, i - Stride), d), s1 = nFlat ? Vec.Zero : Limited(d, Ld(x, i + 2 * Stride) - x1);
                        St(pass == 0 ? _div[k] : _kin[k], i, f * Vector.ConditionalSelect(up, x0 + cS * s0, x1 - cN * s1));
                    }
                }
            }
    }

    void CarryNorthSouthAndVertical(World w, int j0, int j1)
    {
        for (int j = j0; j < j1; j++)
        {
            int r = Row(j);
            var a = new Vec(1 / Area[j]);
            for (int i = r; i < r + NX; i += VL)
            {
                Vec ps = Vec.Zero;
                for (int k = 0; k < N; k++)
                {
                    Vec m = Ld(_mass[k], i), m2 = m - a * (Ld(_fluxN[k], i) - (j == 0 ? Vec.Zero : Ld(_fluxN[k], i - Stride)));
                    Vec sT = j == 0 ? Vec.Zero : Ld(_div[k], i - Stride), sQ = j == 0 ? Vec.Zero : Ld(_kin[k], i - Stride);
                    St(_thN[k], i, (Ld(_th[k], i) * m - a * (Ld(_div[k], i) - sT)) / m2);
                    St(_qN[k], i, (Ld(_q[k], i) * m - a * (Ld(_kin[k], i) - sQ)) / m2);
                    St(_mass2[k], i, m2);
                    ps += m2;
                }
                St(_rise, i, ps - Ld(w.Ps, i));
                St(w.Ps, i, ps);
                Vertical(_thN, w.Theta, i, true); Vertical(_qN, w.Q, i, false);
            }
        }
    }

    /// <summary>
    /// Heat uses the plain average at each level edge because <see cref="Hydrostatic"/> assumes the same; anything else
    /// feeds energy into sound-like ripples. Moisture uses the monotone scheme so it can never go negative.
    /// </summary>
    void Vertical(float[][] x, float[][] result, int i, bool heat)
    {
        var half = new Vec(0.5f);
        Vec above = Vec.Zero, aboveMass = Vec.Zero, s0 = Vec.Zero;
        for (int k = 0; k < N; k++)
        {
            Vec m = Ld(_mass2[k], i), x0 = Ld(x[k], i), f = Vec.Zero, carried = Vec.Zero;
            if (k < N - 1)
            {
                Vec x1 = Ld(x[k + 1], i), m1 = Ld(_mass2[k + 1], i), d = x1 - x0;
                Vec s1 = k + 2 < N ? Limited(d, Ld(x[k + 2], i) - x1) : Vec.Zero;
                f = Ld(_down[k], i);
                Vec fromAbove = x0 + half * (Vec.One - f / m) * s0, fromBelow = x1 - half * (Vec.One + f / m1) * s1;
                carried = f * (heat ? half * (x0 + x1) : Vector.ConditionalSelect(Vector.GreaterThan(f, Vec.Zero), fromAbove, fromBelow));
                s0 = s1;
            }
            St(result[k], i, (x0 * m + above - carried) / (m + aboveMass - f));
            above = carried; aboveMass = f;
        }
    }

    /// <summary>Weight of the air above gives pressure; warm air is thicker. Works on the departure from the reference column.</summary>
    void Hydrostatic(World w, int j0, int j1)
    {
        for (int j = j0; j < j1; j++)
        {
            int r = Row(j);
            for (int i = 0; i < NX; i++)
            {
                float e = MathF.Exp(Physics.Kappa * MathF.Log(w.Ps[r + i] * (1 / Physics.P0)));
                w.ExnerS[r + i] = e;
                float x = 1 - e;
                _surf[r + i] = w.GroundPhi[C(i, j)] - Cp * x * (RefA + x * (0.5f * RefB + 0.2f * RefC * x * x * x))
                    + WaveBrake / StepShare * Physics.Rd * 250f * _rise[r + i] / w.Ps[r + i];
            }
            var half = new Vec(0.5f * Cp); var cp = new Vec(Cp); var ra = new Vec(RefA); var rb = new Vec(RefB); var rc = new Vec(RefC);
            for (int i = r; i < r + NX; i += VL)
            {
                Vec e = Ld(w.ExnerS, i), phi = Vec.Zero, below = Vec.Zero, eBelow = Vec.Zero;
                for (int k = N - 1; k >= 0; k--)
                {
                    Vec ex = new Vec(World.ExnerK[k]) * e, x = Vec.One - ex, x2 = x * x, dev = Ld(w.Theta[k], i) - ra - rb * x - rc * x2 * x2;
                    phi = k == N - 1 ? cp * dev * (e - ex) : phi + half * (dev + below) * (eBelow - ex);
                    St(_thDev[k], i, dev); St(_phi[k], i, phi);
                    below = dev; eBelow = ex;
                }
            }
            FillHalo(w.Ps, j); FillHalo(w.ExnerS, j); FillHalo(_surf, j);
            for (int k = 0; k < N; k++) { FillHalo(_thDev[k], j); FillHalo(_phi[k], j); FillHalo(w.Theta[k], j); FillHalo(w.Q[k], j); }
        }
    }

    /// <summary>How much the last three steps count.</summary>
    internal static (float, float, float) Lean(int steps) => steps == 0 ? (1, 0, 0) : steps == 1 ? (1.5f, -0.5f, 0) : (23 / 12f, -16 / 12f, 5 / 12f);

    /// <summary>Applies the pressure force plus the turning terms (third-order Adams-Bashforth) to the wind.</summary>
    void Push(World w, int j0, int j1)
    {
        var (b0, b1, b2) = Lean(w.WindSteps);
        var c0 = new Vec(b0 * Dt); var c1 = new Vec(b1 * Dt); var c2 = new Vec(b2 * Dt);
        var half = new Vec(0.5f);
        for (int k = 0; k < N; k++)
        {
            float[] phi = _phi[k], th = _thDev[k], u1 = w.Pushes[k], v1 = w.Pushes[N + k], u2 = w.Pushes[2 * N + k], v2 = w.Pushes[3 * N + k];
            var ce = new Vec(Cp * World.ExnerK[k]);
            for (int j = j0; j < j1; j++)
            {
                int r = Row(j); bool top = j == NY - 1;
                var gx = new Vec(Dt / Dx[j]); var gy = new Vec(top ? 0 : Dt / Dy);
                for (int i = r; i < r + NX; i += VL)
                {
                    Vec p = Ld(phi, i) + Ld(_surf, i), t = Ld(th, i), e = Ld(w.ExnerS, i);
                    Vec fu = Ld(phi, i + 1) + Ld(_surf, i + 1) - p + ce * half * (t + Ld(th, i + 1)) * (Ld(w.ExnerS, i + 1) - e);
                    Vec du = Ld(_au[k], i), dv = Ld(_av[k], i);
                    St(_div[k], i, gx * fu);
                    St(_thN[k], i, c0 * du + c1 * Ld(u1, i) + c2 * Ld(u2, i));
                    Vec fv = Vec.Zero;
                    if (!top) fv = Ld(phi, i + Stride) + Ld(_surf, i + Stride) - p + ce * half * (t + Ld(th, i + Stride)) * (Ld(w.ExnerS, i + Stride) - e);
                    St(_qN[k], i, c0 * dv + c1 * Ld(v1, i) + c2 * Ld(v2, i) - gy * fv);
                    St(u2, i, Ld(u1, i)); St(u1, i, du);
                    St(v2, i, Ld(v1, i)); St(v1, i, dv);
                }
                PolarFilter.Waves.Apply(_div[k], r, j);
                for (int i = r; i < r + NX; i += VL) St(_thN[k], i, Ld(_thN[k], i) - Ld(_div[k], i));
                PolarFilter.Detail.Apply(_thN[k], r, j); PolarFilter.Detail.Apply(_qN[k], r, j);
                for (int i = r; i < r + NX; i += VL)
                {
                    St(w.U[k], i, Ld(w.U[k], i) + Ld(_thN[k], i));
                    if (!top) St(w.V[k], i, Ld(w.V[k], i) + Ld(_qN[k], i));
                }
                FillHalo(w.U[k], j); FillHalo(w.V[k], j);
            }
        }
    }

    /// <summary>
    /// Surface drag, turbulent mixing between levels, the brake that mountain walls put on wind below their crest, and wave drag aloft. Now: A = spin.
    /// </summary>
    struct Friction : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            const int N = World.LevelCount;
            Column x = default;
            // Rotation holds fast winds in balance with pressure. Without it they would run away, so the brake bites much sooner.
            float gale = Physics.Lerp(30, 90, now.A), hours = Physics.Lerp(12, 120, now.A), top = Physics.Lerp(65, TopSpeed, now.A);
            int i = c % NX, j = c / NX, f = F(i, j);
            for (int side = 0; side < 2; side++)
            {
                if (side == 1 && j == NY - 1) continue;
                int f2 = side == 0 ? w.East(f) : f + Stride, c2 = side == 0 ? C((i + 1) % NX, j) : c + NX;
                for (int k = 0; k < N; k++) x[k] = side == 0 ? w.U[k, f] : w.V[k, f];
                for (int k = N - 2; k >= 0; k--)
                {
                    float mix = 0.5f * (w.Mixing[k, f] + w.Mixing[k, f2]), a = w.Thick(k), b = w.Thick(k + 1);
                    float ex = mix * a * b / (a + b) * (x[k + 1] - x[k]);
                    x[k] += ex / a; x[k + 1] -= ex / b;
                }
                x[N - 1] /= 1 + 0.5f * (w.Friction[c] + w.Friction[c2]);
                // Mountain and storm waves break in thin, fast upper air and slow it down, sharply so above jet-stream speed.
                for (int k = 0; k < N; k++)
                {
                    float fast = x[k] / (k == 0 ? MathF.Min(50f, gale) : gale); fast *= fast;
                    x[k] /= 1 + MathF.Min(1, ((k == 0 ? 0.4f : 0) + fast * fast) / hours);
                    x[k] = Physics.Clamp(x[k], -top, top);
                }

                float crest = side == 0 ? w.WallEast[f] : w.WallNorth[f];
                if (crest > 0)
                {
                    float ground = 0.5f * (w.Height[c] + w.Height[c2]), scale = 8000f * (Physics.Gravity / w.Gravity);
                    for (int k = N - 1; k >= 1; k--)
                    {
                        float low = ground - scale * MathF.Log(w.Edge(k + 1)), high = ground - scale * MathF.Log(w.Edge(k));
                        float blocked = Physics.Saturate((crest - low) / (high - low));
                        if (blocked <= 0) break;
                        // Fast air has the energy to climb a low ridge; at 10 m/s it clears about 1000 m. Slow air, or a wall like
                        // the Himalaya, stops it (the Froude number: speed / (stability x height)).
                        float clears = MathF.Abs(x[k]) / (0.01f * MathF.Max(100f, crest - ground));
                        x[k] /= 1 + 0.6f * blocked * Physics.Clamp(1 - clears, 0.05f, 1f);
                    }
                }
                for (int k = 0; k < N; k++)
                {
                    float was = side == 0 ? w.U[k, f] : w.V[k, f], lost = 0.5f * (was * was - x[k] * x[k]);
                    if (side == 0) { w.Work[LoseU + k, f] = lost; w.U[k, f] = x[k]; } else { w.Work[LoseV + k, f] = lost; w.V[k, f] = x[k]; }
                }
            }
            if (j == NY - 1) for (int k = 0; k < N; k++) w.Work[LoseV + k, f] = 0;
        }
    }

    /// <summary>Wind energy lost to friction does not vanish: it warms the air, by about 1.6 W/m2 averaged over the globe.</summary>
    struct FrictionHeat : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int j = c / NX, f = F(c % NX, j);
            for (int k = 0; k < World.LevelCount; k++)
            {
                float joules = 0.5f * (w.Work[LoseU + k, f] + w.Work[LoseU + k, w.West(f)] + w.Work[LoseV + k, f] + (j == 0 ? 0 : w.Work[LoseV + k, f - Stride]));
                w.Theta[k, f] += joules / Cp / (w.ExnerK(k) * w.ExnerS[f]);
            }
        }
    }

    /// <summary>Eddies too small for the grid mix moisture between neighbours at similar height.</summary>
    struct Eddies : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            const float share = 0.008f * Finer;                             // per hour between equal neighbours
            int i = c % NX, j = c / NX, f = F(i, j), e = w.East(f); bool top = j == NY - 1;
            float m = share * w.Area(j) * w.Ps[f], z = w.Height[c], levelE = Level(z, w.Height[C((i + 1) % NX, j)]);
            float mn = top ? 0 : MathF.Min(m, share * w.Area(j + 1) * w.Ps[f + Stride]) * Level(z, w.Height[c + NX]);
            for (int k = 1; k < World.LevelCount; k++)
            {
                w.Work[StirE + k, f] = m * levelE * (w.Q[k, f] - w.Q[k, e]);
                w.Work[StirN + k, f] = top ? 0 : mn * (w.Q[k, f] - w.Q[k, f + Stride]);
            }
        }
        static float Level(float a, float b) => Physics.Saturate(1 - MathF.Abs(a - b) / 400f);
    }

    struct TakeEddies : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int j = c / NX, f = F(c % NX, j), l = w.West(f);
            for (int k = 1; k < World.LevelCount; k++)
                w.Q[k, f] -= (w.Work[StirE + k, f] - w.Work[StirE + k, l] + w.Work[StirN + k, f] - (j == 0 ? 0 : w.Work[StirN + k, f - Stride])) / (w.Area(j) * w.Ps[f]);
        }
    }

    /// <summary>Rounding would slowly leak air. Put the total back to what it was at the start.</summary>
    void KeepAirMass(World w)
    {
        double total = 0;
        for (int j = 0; j < NY; j++)
        {
            double row = 0;
            for (int i = 0; i < NX; i++) row += w.Ps[F(i, j)];
            total += row * Area[j];
        }
        if (!double.IsFinite(total)) throw new WeatherUnstableException(w.Clock.Now);
        if (w.DryAir == 0) w.DryAir = total;
        float k = (float)(w.DryAir / total);
        for (int f = 0; f < w.Ps.Length; f++) w.Ps[f] *= k;
    }
}
