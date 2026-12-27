using WeatherSim.Layers;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Compute;

/// <summary>
/// The steps of <see cref="WindLayer"/> for a graphics card. Same formulas in the same order, one cell and level at a time instead of eight cells
/// per instruction. What differs is only the bookkeeping: a job cannot change what its neighbours still read, so filters and sideways transport
/// write to a second plane. See WindLayer for what each step means.
/// </summary>
static class WindOnGpu
{
    const int N = World.LevelCount, W = GpuWorld.WorkAt;
    const float Dt = WindLayer.Dt, Cp = Physics.Cp;

    // scratch planes, N each
    const int FluxE = W, FluxN = W + 8, Down = W + 16, Div = W + 24, Vort = W + 32, Kin = W + 40, LapU = W + 48, LapV = W + 56, Th = W + 64, Qv = W + 72, Mass = W + 80;
    const int Th2 = W + 88, Qv2 = W + 96, Mass2 = W + 104, Phi = W + 112, Dev = W + 120, Surf = W + 128, Raw = W + 136, Dv = W + 144, Au = W + 152, Av = W + 160, Mass0 = W + 168;

    /// <summary>Rows at each pole where wind can cross more than one cell per step, where air seeps between narrow cells, and where the wind has its detail removed.</summary>
    static readonly int BiteRows = Polar(j => Dx[j] < 1.25f * WindLayer.TopSpeed * Dt / 0.8f), SeepRows = Polar(j => WindLayer.PolarSeep(Dx[j]) > 0), DetailRows = Polar(j => Grid.PolarFilter.Detail.Kernel(j) != null);
    static int Polar(Func<int, bool> needs) { int n = 1; for (int j = 0; j < NY; j++) if (needs(j)) n = Math.Max(n, Math.Min(j, NY - 1 - j) + 1); return n; }

    public static void DropDetail(IRunner run)
    {
        var g = (OnGpu)run; int count = 2 * DetailRows * NX * N;
        g.Start<DetailOut>(count, new Now { I = DetailRows }); g.Start<DetailBack>(count, new Now { I = DetailRows });
    }

    public static void Hour(IRunner run)
    {
        var g = (OnGpu)run; var w = run.World; const int all = Cells * N;
        int bite = 2 * BiteRows * NX * N, seep = 2 * SeepRows * NX * N;
        // How many bites the fastest polar wind needs. The wind can pick up within the hour, so allow for half as much again.
        g.Start<FastestRow>(2 * BiteRows * N, new Now { I = BiteRows }); g.Start<Fastest>(1, new Now { I = BiteRows });
        var totals = g.FetchTotals(); g.CheckAir(totals);
        int bites = (int)Math.Clamp(totals[Total.Bites] * 1.5f + 2, 3, 60) | 1;             // odd: the first bite, then pairs that end on the first plane

        int steps = WindLayer.StepsIn(w);
        for (int s = 0; s < steps; s++)
        {
            g.Start<Fluxes>(all); g.Start<FilterFlux>(all);
            g.Start<VerticalMotion>(Cells);
            g.Start<Turning>(all, new Now { A = w.Spin * w.Turn * w.Size });
            g.Start<CountBites>(2 * BiteRows * N, new Now { I = BiteRows, J = bites });
            g.Start<FirstBite>(all);
            for (int b = 1; b < bites; b++) g.Start<NextBite>(bite, new Now { I = BiteRows, J = b, K = b % 2 });
            g.Start<Seep>(seep, new Now { I = SeepRows }); g.Start<SeepBack>(seep, new Now { I = SeepRows });
            g.Start<FluxNorth>(all);
            g.Start<Settle>(Cells);
            var (b0, b1, b2) = WindLayer.Lean(w.WindSteps);
            g.Start<Push>(all, new Now { A = b0 * Dt, B = b1 * Dt, C = b2 * Dt });
            g.Start<FilterPush>(all);
            g.Start<Move>(all);
            w.WindSteps++;
        }
        g.Start<RowAir>(NY); g.Start<AllAir>(1); g.Start<KeepAir>(Cells, new Now { A = (float)w.DryAir });
    }

    // --- counting: a job number to level, row and column ---

    static void Where(int x, out int k, out int j, out int f) { k = x / Cells; int c = x - k * Cells; j = c / NX; f = F(c - j * NX, j); }
    static void WherePolar(int x, int rows, out int k, out int j, out int f)
    {
        int row = x / NX, i = x - row * NX; k = row / (2 * rows); int r = row - k * 2 * rows; j = r < rows ? r : NY - 1 - (r - rows); f = F(i, j);
    }

    /// <summary>One value of a filtered row: every cell of the row counts, less the farther away.</summary>
    static float Filtered(GpuWorld w, int filter, int plane, int f, int j)
    {
        float k0 = w.Weight(filter, j, 0);
        if (k0 == 0) return w.P(plane, f);
        int start = Row(j), i = f - start;
        float sum = k0 * w.P(plane, f);
        for (int d = 1; d < NX / 2; d++)
        {
            int e = i + d, l = i - d; if (e >= NX) e -= NX; if (l < 0) l += NX;
            sum += w.Weight(filter, j, d) * (w.P(plane, start + e) + w.P(plane, start + l));
        }
        int far = i + NX / 2; if (far >= NX) far -= NX;
        return sum + w.Weight(filter, j, NX / 2) * w.P(plane, start + far);
    }

    static float LaplaceAt(GpuWorld w, int plane, int f, int j)
    {
        float here = w.P(plane, f), two = here + here, dx = w.Dx(j), squeeze = MathF.Min(3, Dy * Dy / (dx * dx));
        return squeeze * (w.P(plane, w.West(f)) + w.P(plane, w.East(f)) - two) + w.P(plane, j == 0 ? f : f - Stride) + w.P(plane, j == NY - 1 ? f : f + Stride) - two;
    }

    static float Limited(float a, float b) { float ab = a * b; return ab > 1e-20f ? (ab + ab) / (a + b) : 0; }

    // --- once an hour ---

    struct DetailOut : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            WherePolar(x, n.I, out int k, out int j, out int f);
            w.P(Au + k, f) = Filtered(w, GpuWorld.DetailAt, GpuWorld.UAt + k, f, j); w.P(Av + k, f) = Filtered(w, GpuWorld.DetailAt, GpuWorld.VAt + k, f, j);
        }
    }
    struct DetailBack : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x) { WherePolar(x, n.I, out int k, out _, out int f); w.U[k, f] = w.P(Au + k, f); w.V[k, f] = w.P(Av + k, f); }
    }

    struct FastestRow : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            WherePolar(x * NX, n.I, out int k, out int j, out int f);
            float most = 0;
            for (int i = 0; i < NX; i++) most = MathF.Max(most, MathF.Abs(w.U[k, f + i]));
            w.Bites(k, j) = most * Dt / w.Dx(j) / 0.8f;
        }
    }
    struct Fastest : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            float most = 0;
            for (int k = 0; k < N; k++) for (int r = 0; r < n.I; r++) most = MathF.Max(most, MathF.Max(w.Bites(k, r), w.Bites(k, NY - 1 - r)));
            w.Totals[Total.Bites] = most;
        }
    }

    struct RowAir : IGpuCell
    {
        public void At(GpuWorld w, Now n, int j) { float sum = 0; for (int i = 0; i < NX; i++) sum += w.Ps[F(i, j)]; w.RowSums[0, j] = sum * w.Area(j); }
    }
    struct AllAir : IGpuCell
    {
        public void At(GpuWorld w, Now n, int c) { float sum = 0; for (int j = 0; j < NY; j++) sum += w.RowSums[0, j]; w.Totals[Total.Air] = sum; }
    }
    struct KeepAir : IGpuCell
    {
        public void At(GpuWorld w, Now n, int c) { if (n.A != 0) w.Ps[F(c % NX, c / NX)] *= n.A / w.Totals[Total.Air]; }
    }

    // --- every step ---

    struct Fluxes : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            Where(x, out int k, out int j, out int f);
            bool top = j == NY - 1; int e = w.East(f);
            float thick = w.Thick(k), dx = w.Dx(j), faceS = w.DxFace(j), faceN = w.DxFace(j + 1), cap = MathF.Sqrt(0.5f / MathF.Cos(w.Lat(j)));
            float p = w.Ps[f], u = w.U[k, f], uw = w.U[k, w.West(f)], v = w.V[k, f], vs = w.V[k, f - Stride], pe = w.Ps[e], pn = w.Ps[f + Stride];
            float ce = MathF.Max(-cap, MathF.Min(cap, u * (Dt / dx))), cn = v * (Dt / Dy);
            w.P(Raw + k, f) = 0.5f * Dt * thick * Dy * u * (p + pe - ce * (pe - p));
            w.P(FluxN + k, f) = top ? 0 : 0.5f * Dt * thick * faceN * v * (p + pn - cn * (pn - p));
            float ks = j == 0 ? 0 : faceS / (faceS + faceN), kn = 1 - ks;
            w.P(Kin + k, f) = 0.25f * (u * u + uw * uw) + 0.5f * kn * v * v + 0.5f * ks * vs * vs;
            if (top) w.P(Vort + k, f) = 0;
            else
            {
                float area = Physics.EarthRadius * Physics.EarthRadius * DLon * (MathF.Sin(w.Lat(j + 1)) - MathF.Sin(w.Lat(j)));
                w.P(Vort + k, f) = (w.V[k, e] - v) * (Dy / area) - (w.U[k, f + Stride] * (w.Dx(j + 1) / area) - u * (dx / area));
            }
            w.P(LapU + k, f) = LaplaceAt(w, GpuWorld.UAt + k, f, j); w.P(LapV + k, f) = LaplaceAt(w, GpuWorld.VAt + k, f, j);
            w.P(Mass0 + k, f) = thick * p;
        }
    }

    struct FilterFlux : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            Where(x, out int k, out int j, out int f);
            float flux = Filtered(w, GpuWorld.WavesAt, Raw + k, f, j), a = WindLayer.PolarSeep(w.Dx(j));
            if (a != 0)
            {
                int e = w.East(f); float here = w.Still[f], east = w.Still[e];
                flux += a * w.Area(j) * w.Thick(k) * 0.5f * (here + east) * (w.Ps[f] / here - w.Ps[e] / east);
            }
            w.P(FluxE + k, f) = flux;
        }
    }

    struct VerticalMotion : IGpuCell
    {
        public void At(GpuWorld w, Now n, int c)
        {
            int j = c / NX, f = F(c % NX, j), l = w.West(f); float inv = 1 / w.Area(j), total = 0, sum = 0;
            for (int k = 0; k < N; k++)
            {
                float d = (w.P(FluxE + k, f) - w.P(FluxE + k, l) + w.P(FluxN + k, f) - w.P(FluxN + k, f - Stride)) * inv;
                w.P(Div + k, f) = d; total += d;
            }
            for (int k = 0; k < N - 1; k++) { sum += w.P(Div + k, f); w.P(Down + k, f) = w.Edge(k + 1) * total - sum; }
        }
    }

    /// <summary>Now: A = spin.</summary>
    struct Turning : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            Where(x, out int k, out int j, out int f);
            int e = w.East(f), l = w.West(f); bool top = j == NY - 1; float dx = w.Dx(j), turn = 2 * Physics.Omega * n.A;
            float fN = turn * w.SinFace(j + 1), fS = turn * w.SinFace(j), gx = 1 / dx, gy = 1 / Dy, thick = w.Thick(k);
            float u = w.U[k, f], v = w.V[k, f], vN = v + w.V[k, e], vS = w.V[k, f - Stride] + w.V[k, e - Stride];
            float eN = fN + w.P(Vort + k, f), eS = j == 0 ? 0 : fS + w.P(Vort + k, f - Stride), kin = w.P(Kin + k, f);
            float du = 0.25f * w.DxFace(j + 1) / dx * eN * vN + 0.25f * w.DxFace(j) / dx * eS * vS - (w.P(Kin + k, e) - kin) * gx, dv = 0;
            if (!top)
            {
                float uE = u + w.U[k, f + Stride], uW = w.U[k, l] + w.U[k, l + Stride];
                dv = -0.25f * (eN * uE + (fN + w.P(Vort + k, l)) * uW) - (w.P(Kin + k, f + Stride) - kin) * gy;
            }
            float p = w.Ps[f], pe = 2 / (p + w.Ps[e]), pn = 2 / (p + w.Ps[f + Stride]), vert = 0.25f / (Dt * thick);
            if (k < N - 1)
            {
                float d = w.P(Down + k, f);
                du -= vert * pe * (d + w.P(Down + k, e)) * (w.U[k + 1, f] - u);
                if (!top) dv -= vert * pn * (d + w.P(Down + k, f + Stride)) * (w.V[k + 1, f] - v);
            }
            if (k > 0)
            {
                float d = w.P(Down + k - 1, f);
                du -= vert * pe * (d + w.P(Down + k - 1, e)) * (u - w.U[k - 1, f]);
                if (!top) dv -= vert * pn * (d + w.P(Down + k - 1, f + Stride)) * (v - w.V[k - 1, f]);
            }
            float spread = WindLayer.SpreadBrake * WindLayer.StepShare * (k == 0 ? 6 : k == 1 ? 3 : 1) * Dy * Dy / (Dt * Dt * thick), squeeze = w.P(Div + k, f);
            du += spread * gx * pe * 0.5f * (w.P(Div + k, e) - squeeze) - WindLayer.Smoothing * LaplaceAt(w, LapU + k, f, j);
            if (!top) dv += spread * gy * pn * 0.5f * (w.P(Div + k, f + Stride) - squeeze) - WindLayer.Smoothing * LaplaceAt(w, LapV + k, f, j);
            w.P(Au + k, f) = du; w.P(Av + k, f) = dv;
        }
    }

    // --- heat and moisture carried east and west, in small bites near the poles ---

    /// <summary>Now: I = rows, J = most bites.</summary>
    struct CountBites : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            WherePolar(x * NX, n.I, out int k, out int j, out int f);
            float most = 0, inv = 1 / w.Area(j);
            for (int i = 0; i < NX; i++) most = MathF.Max(most, MathF.Abs(w.P(FluxE + k, f + i)) / w.P(Mass0 + k, f + i));
            w.Bites(k, j) = Physics.Clamp(MathF.Ceiling(most * inv / 0.8f), 1, n.J);
        }
    }

    /// <summary>What crosses the east face of cell f.</summary>
    static float Face(GpuWorld w, int x, int mass, int fluxE, int f, float inv, float share)
    {
        int e = w.East(f); float here = w.P(x, f), next = w.P(x, e), step = next - here, flux = share * w.P(fluxE, f), courant = flux * inv;
        return flux * (flux > 0 ? here + 0.5f * (1 - courant / w.P(mass, f)) * Limited(here - w.P(x, w.West(f)), step)
                                : next - 0.5f * (1 + courant / w.P(mass, e)) * Limited(step, w.P(x, w.East(e)) - next));
    }

    static void Bite(GpuWorld w, int k, int j, int f, int th, int q, int mass, int th2, int q2, int mass2)
    {
        int l = w.West(f), flux = FluxE + k; float inv = 1 / w.Area(j), share = 1 / w.Bites(k, j), m = w.P(mass, f), m2 = m - inv * (share * (w.P(flux, f) - w.P(flux, l)));
        float heat = (w.P(th, f) * m - inv * (Face(w, th, mass, flux, f, inv, share) - Face(w, th, mass, flux, l, inv, share))) / m2;
        float wet = (w.P(q, f) * m - inv * (Face(w, q, mass, flux, f, inv, share) - Face(w, q, mass, flux, l, inv, share))) / m2;
        w.P(th2, f) = heat; w.P(q2, f) = wet; w.P(mass2, f) = m2;
    }

    struct FirstBite : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            Where(x, out int k, out int j, out int f);
            Bite(w, k, j, f, GpuWorld.ThetaAt + k, GpuWorld.QAt + k, Mass0 + k, Th + k, Qv + k, Mass + k);
        }
    }

    /// <summary>Now: I = rows, J = number of this bite, K = 1 to go from the first planes to the second, 0 back. Rows that need fewer bites are just copied.</summary>
    struct NextBite : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            WherePolar(x, n.I, out int k, out int j, out int f);
            int from = n.K == 1 ? 0 : Th2 - Th, to = n.K == 1 ? Th2 - Th : 0;
            if (n.J < w.Bites(k, j)) Bite(w, k, j, f, Th + from + k, Qv + from + k, Mass + from + k, Th + to + k, Qv + to + k, Mass + to + k);
            else { w.P(Th + to + k, f) = w.P(Th + from + k, f); w.P(Qv + to + k, f) = w.P(Qv + from + k, f); w.P(Mass + to + k, f) = w.P(Mass + from + k, f); }
        }
    }

    struct Seep : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            WherePolar(x, n.I, out int k, out int j, out int f);
            int e = w.East(f), l = w.West(f); float amount = WindLayer.PolarSeep(w.Dx(j)), m = w.P(Mass + k, f), west = amount * MathF.Min(w.P(Mass + k, l), m), east = amount * MathF.Min(m, w.P(Mass + k, e));
            float t = w.P(Th + k, f), q = w.P(Qv + k, f);
            w.P(Th2 + k, f) = t + (west * (w.P(Th + k, l) - t) - east * (t - w.P(Th + k, e))) / m;
            w.P(Qv2 + k, f) = q + (west * (w.P(Qv + k, l) - q) - east * (q - w.P(Qv + k, e))) / m;
        }
    }
    struct SeepBack : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x) { WherePolar(x, n.I, out int k, out _, out int f); w.P(Th + k, f) = w.P(Th2 + k, f); w.P(Qv + k, f) = w.P(Qv2 + k, f); }
    }

    // --- north, south, up and down ---

    /// <summary>Heat and moisture crossing each north face, in Div (heat) and Kin (moisture), which are free by now.</summary>
    struct FluxNorth : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            Where(x, out int k, out int j, out int f);
            if (j == NY - 1) { w.P(Div + k, f) = 0; w.P(Kin + k, f) = 0; return; }
            float flux = w.P(FluxN + k, f), cS = 0.5f * (1 - flux / w.Area(j) / w.P(Mass + k, f)), cN = 0.5f * (1 + flux / w.Area(j + 1) / w.P(Mass + k, f + Stride));
            w.P(Div + k, f) = Crossing(w, Th + k, f, j, flux, cS, cN); w.P(Kin + k, f) = Crossing(w, Qv + k, f, j, flux, cS, cN);
        }
        static float Crossing(GpuWorld w, int x, int f, int j, float flux, float cS, float cN)
        {
            float x0 = w.P(x, f), x1 = w.P(x, f + Stride), d = x1 - x0;
            return flux * (flux > 0 ? x0 + cS * (j == 0 ? 0 : Limited(x0 - w.P(x, f - Stride), d)) : x1 - cN * (j == NY - 2 ? 0 : Limited(d, w.P(x, f + 2 * Stride) - x1)));
        }
    }

    /// <summary>One column: north-south and vertical transport, then the new pressure.</summary>
    struct Settle : IGpuCell
    {
        public void At(GpuWorld w, Now n, int c)
        {
            int j = c / NX, f = F(c % NX, j), s = f - Stride; float a = 1 / w.Area(j), ps = 0;
            for (int k = 0; k < N; k++)
            {
                float m = w.P(Mass + k, f), m2 = m - a * (w.P(FluxN + k, f) - (j == 0 ? 0 : w.P(FluxN + k, s)));
                w.P(Th2 + k, f) = (w.P(Th + k, f) * m - a * (w.P(Div + k, f) - (j == 0 ? 0 : w.P(Div + k, s)))) / m2;
                w.P(Qv2 + k, f) = (w.P(Qv + k, f) * m - a * (w.P(Kin + k, f) - (j == 0 ? 0 : w.P(Kin + k, s)))) / m2;
                w.P(Mass2 + k, f) = m2; ps += m2;
            }
            float rise = ps - w.Ps[f];
            w.Ps[f] = ps;
            Vertical(w, Th2, GpuWorld.ThetaAt, f, true); Vertical(w, Qv2, GpuWorld.QAt, f, false);

            float e = MathF.Exp(Physics.Kappa * MathF.Log(ps * (1 / Physics.P0))), y = 1 - e;
            w.ExnerS[f] = e;
            w.P(Surf, f) = w.GroundPhi[c] - Cp * y * (WindLayer.RefA + y * (0.5f * WindLayer.RefB + 0.2f * WindLayer.RefC * y * y * y)) + WindLayer.WaveBrake / WindLayer.StepShare * Physics.Rd * 250f * rise / ps;
            float phi = 0, below = 0, eBelow = 0;
            for (int k = N - 1; k >= 0; k--)
            {
                float ex = w.ExnerK(k) * e, z = 1 - ex, z2 = z * z, dev = w.Theta[k, f] - WindLayer.RefA - WindLayer.RefB * z - WindLayer.RefC * z2 * z2;
                phi = k == N - 1 ? Cp * dev * (e - ex) : phi + 0.5f * Cp * (dev + below) * (eBelow - ex);
                w.P(Dev + k, f) = dev; w.P(Phi + k, f) = phi; below = dev; eBelow = ex;
            }
        }

        static void Vertical(GpuWorld w, int x, int result, int f, bool heat)
        {
            float above = 0, aboveMass = 0, s0 = 0;
            for (int k = 0; k < N; k++)
            {
                float m = w.P(Mass2 + k, f), x0 = w.P(x + k, f), flux = 0, carried = 0;
                if (k < N - 1)
                {
                    float x1 = w.P(x + k + 1, f), d = x1 - x0, s1 = k + 2 < N ? Limited(d, w.P(x + k + 2, f) - x1) : 0;
                    flux = w.P(Down + k, f);
                    carried = flux * (heat ? 0.5f * (x0 + x1) : flux > 0 ? x0 + 0.5f * (1 - flux / m) * s0 : x1 - 0.5f * (1 + flux / w.P(Mass2 + k + 1, f)) * s1);
                    s0 = s1;
                }
                w.P(result + k, f) = (x0 * m + above - carried) / (m + aboveMass - flux);
                above = carried; aboveMass = flux;
            }
        }
    }

    // --- pressure moves the wind ---

    /// <summary>Now: A, B, C = weight of this step and the two before it.</summary>
    struct Push : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            Where(x, out int k, out int j, out int f);
            int e = w.East(f), up = f + Stride; bool top = j == NY - 1; float ce = 0.5f * Cp * w.ExnerK(k), p = w.P(Phi + k, f) + w.P(Surf, f), t = w.P(Dev + k, f), ex = w.ExnerS[f];
            float du = w.P(Au + k, f), dv = w.P(Av + k, f), u1 = w.Pushes[k, f], v1 = w.Pushes[N + k, f];
            w.P(Div + k, f) = Dt / w.Dx(j) * (w.P(Phi + k, e) + w.P(Surf, e) - p + ce * (t + w.P(Dev + k, e)) * (w.ExnerS[e] - ex));
            float fv = top ? 0 : Dt / Dy * (w.P(Phi + k, up) + w.P(Surf, up) - p + ce * (t + w.P(Dev + k, up)) * (w.ExnerS[up] - ex));
            w.P(Raw + k, f) = n.A * du + n.B * u1 + n.C * w.Pushes[2 * N + k, f];
            w.P(Dv + k, f) = n.A * dv + n.B * v1 + n.C * w.Pushes[3 * N + k, f] - fv;
            w.Pushes[2 * N + k, f] = u1; w.Pushes[k, f] = du; w.Pushes[3 * N + k, f] = v1; w.Pushes[N + k, f] = dv;
        }
    }

    struct FilterPush : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x) { Where(x, out int k, out int j, out int f); w.P(Th2 + k, f) = w.P(Raw + k, f) - Filtered(w, GpuWorld.WavesAt, Div + k, f, j); }
    }

    struct Move : IGpuCell
    {
        public void At(GpuWorld w, Now n, int x)
        {
            Where(x, out int k, out int j, out int f);
            w.U[k, f] += Filtered(w, GpuWorld.DetailAt, Th2 + k, f, j);
            if (j < NY - 1) w.V[k, f] += Filtered(w, GpuWorld.DetailAt, Dv + k, f, j);
        }
    }
}
