using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>Turns the heat owed by or to the sea ice into thickness.</summary>
public sealed class SeaIceLayer : ILayer
{
    public string Name => "Sea ice";
    public Cadence Every => Cadence.Daily;

    public void Update(World w)
    {
        const float meltHeat = 917f * Physics.Lf;
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                int c = C(i, j), f = F(i, j);
                if (w.Terrain.LandFraction[c] > 0.97f) continue;
                float ice = w.Ice[c] - w.IceHeat[c] / meltHeat;
                w.IceHeat[c] = 0;
                float freezing = w.Terrain.IsLake[c] ? Physics.Freezing : Physics.SeaFreezing;
                if (w.SeaT[f] < freezing)
                {
                    if (ice <= 0) w.IceT[c] = freezing;
                    float missing = (freezing - w.SeaT[f]) * WarmSeaLayer.HeatPerMetre * w.MixDepth[f];
                    ice += missing / meltHeat;
                    WarmSeaLayer.Warm(w, f, missing);
                }
                if (ice < 0) { WarmSeaLayer.Warm(w, f, ice * meltHeat); ice = 0; }
                w.Ice[c] = MathF.Min(ice, 5f);      // drift and ridging are not simulated; stop runaway thickness
            }
    }
}

/// <summary>
/// Ocean currents from wind alone. The warm upper ocean floats on the cold deep and is pushed by wind, turned by
/// rotation and stopped by coasts (a reduced-gravity shallow-water model). Because the Coriolis effect grows with
/// latitude, the return flow has to squeeze against western shores: the Gulf Stream and the Kuroshio.
///
/// Runs once a day with 24 one-hour steps (shorter on finer grids), driven by the day's average wind. Then the currents carry heat.
/// </summary>
public sealed class OceanLayer : ILayer
{
    public string Name => "Ocean currents";
    public Cadence Every => Cadence.Daily;

    const float Dt = 3600f / Finer, ReducedGravity = 0.025f, Drag = 1e-7f, Viscosity = 9e4f / Finer;
    const float Hm = WarmSeaLayer.Top, DeepLayer = WarmSeaLayer.Below;
    const float DriftDrag = 1 / (1f * 86400);
    /// <summary>
    /// The cold water under the warm upper ocean, K, and how slowly it wells up and mixes in, years. A century matches the 25 to 30 million
    /// m3/s that sinks near the poles and must rise again. Faster would drain more heat from the sea than nature does.
    /// </summary>
    const float Abyss = 277f, DeepYears = 100f;
    /// <summary>Extra dynamics passes per day. Real gyres need decades to spin up; the spin-up run sets this high.</summary>
    public static int SpinUpFactor { get; set; } = 1;

    /// <summary>Faces deep enough for the wind-driven gyres. They are rooted hundreds of metres down and follow the edge of a shelf; only wind drift and eddies cross it.</summary>
    readonly bool[] _rootE = new bool[FieldSize], _rootN = new bool[FieldSize];
    readonly bool[] _openE = new bool[FieldSize], _openN = new bool[FieldSize], _wet = new bool[FieldSize], _mixE = new bool[FieldSize], _mixN = new bool[FieldSize];
    readonly float[] _tx = new float[FieldSize], _ty = new float[FieldSize], _fc = new float[NY + 1], _fv = new float[NY + 1];
    readonly float[] _lu = new float[FieldSize], _lv = new float[FieldSize], _a = new float[FieldSize], _b = new float[FieldSize];
    readonly float[] _sillE = new float[FieldSize], _sillN = new float[FieldSize];       // depth of the deepest way through each face, m
    SimOptions? _for;
    AtlanticSinking? _sinking;

    /// <summary>Water sinking in the North Atlantic, million m3/s. Zero when switched off.</summary>
    public float SinkingStrength => _sinking?.Strength ?? 0;

    /// <summary>The cold sides of the Kuroshio and the Gulf Stream, from where they leave the coast. Water does not cross these lines.</summary>
    static readonly (float Lat, float Lon)[][] Fronts =
    [
        [(35.5f, 140), (35.5f, 150), (37.5f, 160), (39.5f, 170), (41.5f, -180), (43.5f, -165)],
        [(35.5f, -77), (37.5f, -72), (39.5f, -64), (41.5f, -52), (43.5f, -45), (47.5f, -43)],
    ];

    /// <summary>Cells with sea water that currents and eddies can move. Lakes keep their heat to themselves.</summary>
    static bool Carries(World w, int c) => w.Terrain.LandFraction[c] < 0.97f && !w.Terrain.IsLake[c];

    void Prepare(World w)
    {
        _for = w.Options;
        _sinking = w.Options.AtlanticSinking && w.Options.OceanCurrents && !w.Options.AllOcean ? new AtlanticSinking(w) : null;
        for (int j = 0; j < NY; j++)
        {
            float f0 = w.Options.OceanBetaEffect ? 2 * Physics.Omega * MathF.Sin(Lat[j]) : 1e-4f * MathF.Tanh(LatDeg(j) / 3f);
            float f1 = w.Options.OceanBetaEffect ? 2 * Physics.Omega * SinFace[j + 1] : 1e-4f * MathF.Tanh((LatDeg(j) + 90f / NY) / 3f);
            _fc[j] = w.Options.Rotation ? f0 : 0; _fv[j] = w.Options.Rotation ? f1 : 0;
            for (int i = 0; i < NX; i++) _wet[F(i, j)] = !w.Terrain.IsLand[C(i, j)] && !w.Terrain.IsLake[C(i, j)] && MathF.Abs(LatDeg(j)) < 80;
        }
        for (int j = 0; j < NY; j++)
            for (int h = 1; h <= Halo; h++) { int r = Row(j); _wet[r - h] = _wet[r + NX - h]; _wet[r + NX - 1 + h] = _wet[r + h - 1]; }
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                int f = F(i, j);
                _openE[f] = _wet[f] && _wet[f + 1]; _openN[f] = j < NY - 1 && _wet[f] && _wet[f + Stride];
                float floor = w.Terrain.SeaFloor[C(i, j)];
                _sillE[f] = MathF.Min(floor, w.Terrain.SeaFloor[C((i + 1) % NX, j)]);
                _sillN[f] = j == NY - 1 ? 0 : MathF.Min(floor, w.Terrain.SeaFloor[C(i, j + 1)]);
                bool Sea(int ii, int jj) => jj < NY && Carries(w, C((ii + NX) % NX, jj));
                _mixE[f] = Sea(i, j) && Sea(i + 1, j); _mixN[f] = Sea(i, j) && Sea(i, j + 1);
            }
        if (w.Options.CurrentsLeaveCoast && !w.Options.AllOcean)
            foreach (var front in Fronts)
                for (int p = 1; p < front.Length; p++)
                {
                    // the front runs east along the top of a row, across the date line if need be, then steps north to the next stretch
                    int j = RowOf(front[p - 1].Lat), i0 = ColOf(front[p - 1].Lon), i1 = ColOf(front[p].Lon), up = RowOf(front[p].Lat), last = (i1 - 1 + NX) % NX;
                    for (int i = i0; i != i1; i = (i + 1) % NX) { _openN[F(i, j)] = false; _mixN[F(i, j)] = false; }
                    for (int k = j + 1; k <= up; k++) { _openE[F(last, k)] = false; _mixE[F(last, k)] = false; }
                }
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                int f = F(i, j);
                _rootE[f] = _openE[f] && _sillE[f] >= WarmSeaLayer.Deepest; _rootN[f] = _openN[f] && _sillN[f] >= WarmSeaLayer.Deepest;
                if (!_rootE[f]) w.SeaU[f] = 0;
                if (!_rootN[f]) w.SeaV[f] = 0;
            }
        FillHalo(w.SeaU); FillHalo(w.SeaV);
    }

    public void Update(World w)
    {
        if (!ReferenceEquals(_for, w.Options)) Prepare(w);
        if (w.Options.OceanCurrents)
        {
            // Wind stress from cell centres to faces, averaged since the last run. Ice shields the water from half of it.
            float perRun = 24f / w.SlowHours;
            for (int j = 0; j < NY; j++)
                for (int i = 0; i < NX; i++) { _a[F(i, j)] = w.StressDayX[C(i, j)] * perRun; _b[F(i, j)] = w.StressDayY[C(i, j)] * perRun; }
            FillHalo(_a); FillHalo(_b);
            for (int j = 0; j < NY; j++)
                for (int i = 0; i < NX; i++)
                {
                    int f = F(i, j);
                    _tx[f] = _openE[f] ? 0.5f * (_a[f] + _a[f + 1]) : 0;
                    _ty[f] = _openN[f] ? 0.5f * (_b[f] + _b[f + Stride]) : 0;
                }
            FillHalo(_tx); FillHalo(_ty);
            _sinking?.Update(w);
            long first = w.Clock.Hour * Finer;                          // east-west and north-south take turns to go first, also between runs
            for (int s = 0; s < w.SlowHours * Finer * SpinUpFactor; s++)
            {
                StepCurrents(w, (first + s) % 2 == 0);
                _sinking?.Step(w.SeaDepth, Dt);
            }
            WindDrift(w);
        }
        else foreach (var a in new[] { w.SeaU, w.SeaV, w.DriftU, w.DriftV }) Array.Clear(a);
        CarryHeat(w);
        Array.Clear(w.StressDayX); Array.Clear(w.StressDayY);
    }

    void StepCurrents(World w, bool uFirst)
    {
        float[] u = w.SeaU, v = w.SeaV, h = w.SeaDepth;
        for (int j = 0; j < NY; j++)
        {
            float rx = Dy * Dy / (Dx[j] * Dx[j]), visc = MathF.Min(Viscosity * Dt / (Dy * Dy), 0.2f / (rx + 1));
            int r = Row(j), s = j == 0 ? 0 : Stride, n = j == NY - 1 ? 0 : Stride;
            for (int f = r; f < r + NX; f++)
            {
                _lu[f] = visc * (rx * (u[f - 1] + u[f + 1] - 2 * u[f]) + u[f - s] + u[f + n] - 2 * u[f]);
                _lv[f] = visc * (rx * (v[f - 1] + v[f + 1] - 2 * v[f]) + v[f - s] + v[f + n] - 2 * v[f]);
            }
        }
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 0 == uFirst)
                for (int j = 0; j < NY; j++)
                {
                    int r = Row(j);
                    for (int f = r; f < r + NX; f++)
                    {
                        if (!_rootE[f]) continue;
                        float vv = 0.25f * (v[f] + v[f + 1] + v[f - Stride] + v[f + 1 - Stride]);
                        u[f] = (u[f] + Dt * (_fc[j] * vv - ReducedGravity * (h[f + 1] - h[f]) / Dx[j] + 2 * _tx[f] / (Physics.RhoWater * (h[f] + h[f + 1]))) + _lu[f]) / (1 + Dt * Drag);
                    }
                    FillHalo(u, j);
                }
            else
                for (int j = 0; j < NY - 1; j++)
                {
                    int r = Row(j);
                    for (int f = r; f < r + NX; f++)
                    {
                        if (!_rootN[f]) continue;
                        float uu = 0.25f * (u[f] + u[f - 1] + u[f + Stride] + u[f - 1 + Stride]);
                        v[f] = (v[f] + Dt * (-_fv[j] * uu - ReducedGravity * (h[f + Stride] - h[f]) / Dy + 2 * _ty[f] / (Physics.RhoWater * (h[f] + h[f + Stride]))) + _lv[f]) / (1 + Dt * Drag);
                    }
                    FillHalo(v, j);
                }
        }
        for (int j = 0; j < NY; j++)
        {
            int r = Row(j);
            for (int f = r; f < r + NX; f++)
            {
                _a[f] = _rootE[f] ? Dt * Dy * u[f] * MathF.Min(_sillE[f], 0.5f * (h[f] + h[f + 1])) : 0;
                _b[f] = _rootN[f] ? Dt * DxFace[j + 1] * v[f] * MathF.Min(_sillN[f], 0.5f * (h[f] + h[f + Stride])) : 0;
            }
            FillHalo(_a, j);
        }
        for (int j = 0; j < NY; j++)
        {
            int r = Row(j); float inv = 1 / Area[j];
            for (int f = r; f < r + NX; f++)
                // Slow mixing pulls the layer back toward 500 m over about 15 years, standing in for the deep circulation.
                if (_wet[f]) h[f] = MathF.Max(60, h[f] - inv * (_a[f] - _a[f - 1] + _b[f] - (j == 0 ? 0 : _b[f - Stride])) + (500f - h[f]) * 7.6e-6f / Finer);
            FillHalo(h, j);
        }
    }

    /// <summary>The top 50 m slides at an angle to the wind (Ekman drift). Drift away from a coast draws cold water up.</summary>
    void WindDrift(World w)
    {
        for (int j = 0; j < NY; j++)
        {
            float k = 1 / (Physics.RhoWater * Hm), fu = _fc[j], fv = _fv[j];
            for (int i = 0; i < NX; i++)
            {
                int f = F(i, j);
                float ty = 0.25f * (_ty[f] + _ty[f + 1] + _ty[f - Stride] + _ty[f + 1 - Stride]);
                float tx = 0.25f * (_tx[f] + _tx[f - 1] + _tx[f + Stride] + _tx[f - 1 + Stride]);
                w.DriftU[f] = _openE[f] ? k * (DriftDrag * _tx[f] + fu * ty) / (DriftDrag * DriftDrag + fu * fu) : 0;
                w.DriftV[f] = _openN[f] ? k * (DriftDrag * _ty[f] - fv * tx) / (DriftDrag * DriftDrag + fv * fv) : 0;
            }
            FillHalo(w.DriftU, j); FillHalo(w.DriftV, j);
        }
    }

    /// <summary>Moves heat with the flow in two layers, plus upwelling, winter overturning and eddy mixing.</summary>
    void CarryHeat(World w)
    {
        const float eddies = 1500f;
        int parts = Math.Max(1, 4 * Finer * w.SlowHours / 24);
        float perDay = parts * 24f / w.SlowHours, dt = 86400f / perDay;           // steps in a day, and seconds in a step
        float[] top = _top, deep = w.DeepT;
        for (int f = 0; f < FieldSize; f++) { top[f] = _topWas[f] = WarmSeaLayer.TopTemperature(w, f); _deepWas[f] = deep[f]; _slabs[f] = WarmSeaLayer.SlabHeat(w, f); }
        FillHalo(top); FillHalo(deep);
        for (int part = 0; part < parts; part++)
        {
            for (int layer = 0; layer < 2; layer++)
            {
                float[] t = layer == 0 ? top : deep, east = layer == 0 ? _a : _lu, north = layer == 0 ? _b : _lv;
                float depth = layer == 0 ? Hm : DeepLayer;
                for (int j = 0; j < NY; j++)
                {
                    int r = Row(j);
                    float kx = MathF.Min(eddies * dt / (Dx[j] * Dx[j]), 0.1f) * Area[j] * depth, ky = eddies * dt / (Dy * Dy) * MathF.Min(Area[j], Area[Math.Min(j + 1, NY - 1)]) * depth;
                    for (int f = r; f < r + NX; f++)
                    {
                        float ve = w.SeaU[f] + (layer == 0 ? w.DriftU[f] : 0), vn = w.SeaV[f] + (layer == 0 ? w.DriftV[f] : 0);
                        float thickE = layer == 0 ? MathF.Min(Hm, _sillE[f]) : Math.Clamp(_sillE[f] - Hm, 0, DeepLayer), thickN = layer == 0 ? MathF.Min(Hm, _sillN[f]) : Math.Clamp(_sillN[f] - Hm, 0, DeepLayer);
                        float qe = _openE[f] ? ve * thickE * Dy * dt : 0, qn = _openN[f] ? vn * thickN * DxFace[j + 1] * dt : 0;
                        east[f] = qe * (qe > 0 ? t[f] : t[f + 1]) + (_mixE[f] ? kx * thickE / depth * (t[f] - t[f + 1]) : 0);
                        north[f] = qn * (qn > 0 ? t[f] : t[f + Stride]) + (_mixN[f] ? ky * thickN / depth * (t[f] - t[f + Stride]) : 0);
                        (layer == 0 ? _tx : _phiE)[f] = qe; (layer == 0 ? _ty : _phiN)[f] = qn;
                    }
                    FillHalo(east, j); FillHalo(north, j); FillHalo(layer == 0 ? _tx : _phiE, j); FillHalo(layer == 0 ? _ty : _phiN, j);
                }
            }
            for (int j = 0; j < NY; j++)
            {
                int r = Row(j);
                float vTop = Area[j] * Hm, vDeep = Area[j] * DeepLayer, absLat = MathF.Abs(LatDeg(j));
                // Fresh, light water caps the polar seas and keeps the warm water below from reaching the surface.
                float usual = absLat > 66 ? 0.02f : absLat > 60 ? Physics.Lerp(0.25f, 0.02f, (absLat - 60) / 6) : 0.25f;
                for (int f = r; f < r + NX; f++)
                {
                    if (!Carries(w, f - r + j * NX)) continue;
                    int s = f - Stride;
                    float overturn = _sinking != null && _sinking.IsSalty(f) ? 0.25f : usual;
                    float up = _tx[f] - _tx[f - 1] + _ty[f] - (j == 0 ? 0 : _ty[s]);       // water leaving the top layer sideways is replaced from below
                    float side = _phiE[f] - _phiE[f - 1] + _phiN[f] - (j == 0 ? 0 : _phiN[s]);
                    // Where the warm layer is thick, upwelling only brings up more warm water. Where it is thin, cold water surfaces.
                    bool shelf = w.Terrain.SeaFloor[f - r + j * NX] < WarmSeaLayer.Deepest;           // too shallow for deep water: one stirred column
                    float warm = shelf ? 1 : Math.Clamp(0.65f + (w.SeaDepth[f] - 500f) / 350f, 0, 0.95f) * Physics.Saturate((deep[f] - Abyss) / 4);
                    float vert = up * (up > 0 ? deep[f] + warm * MathF.Max(0, top[f] - deep[f]) : top[f]);
                    float a = top[f] + (vert - (_a[f] - _a[f - 1] + _b[f] - (j == 0 ? 0 : _b[s]))) / vTop;
                    float b = deep[f] + ((side + up) * deep[f] - vert - (_lu[f] - _lu[f - 1] + _lv[f] - (j == 0 ? 0 : _lv[s]))) / vDeep;
                    if (_sinking != null) b += _sinking.ReturnPerDay(f) / perDay / DeepLayer * (_sinking.ColdWater - b);
                    // Cold water wells up into the 350 m below the slabs. The slabs above it only feel that through the currents.
                    float bottom = (b * DeepLayer - _slabs[f]) / (DeepLayer - 100);
                    if (bottom > Abyss && !shelf) { float chill = (Abyss - bottom) / (DeepYears * 365 * perDay) * (DeepLayer - 100) / DeepLayer; b += chill; _deepWas[f] += chill; }
                    float mix = a < b ? overturn / perDay : 0.00015f / perDay;
                    float swap = mix * (b - a);
                    _th0[f] = a + swap; _th1[f] = shelf ? a : b - swap * Hm / DeepLayer;
                }
            }
            for (int j = 0; j < NY; j++)
            {
                int r = Row(j);
                for (int f = r; f < r + NX; f++)
                    if (Carries(w, f - r + j * NX)) { top[f] = _th0[f]; deep[f] = _th1[f]; }
                FillHalo(top, j); FillHalo(deep, j);
            }
        }
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++) { int f = F(i, j); if (Carries(w, C(i, j))) WarmSeaLayer.Shift(w, f, top[f] - _topWas[f], deep[f] - _deepWas[f]); }
        FillHalo(w.SeaT); FillHalo(w.DeepT);
    }
    readonly float[] _top = new float[FieldSize], _topWas = new float[FieldSize], _deepWas = new float[FieldSize], _slabs = new float[FieldSize];
    readonly float[] _phiE = new float[FieldSize], _phiN = new float[FieldSize], _th0 = new float[FieldSize], _th1 = new float[FieldSize];
}
