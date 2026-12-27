using WeatherSim.Compute;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>Turns the heat owed by or to the sea ice into thickness.</summary>
public sealed class SeaIceLayer : ICellLayer
{
    public string Name => "Sea ice";
    public Cadence Every => Cadence.Daily;

    public void Update(World w) => Run(new OnCpu(w));
    public void Run(IRunner run) => run.Cells<Freeze>();

    struct Freeze : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            const float meltHeat = 917f * Physics.Lf;
            int f = F(c % NX, c / NX);
            if (w.LandFraction[c] > 0.97f) return;
            float ice = w.Ice[c] - w.IceHeat[c] / meltHeat;
            w.IceHeat[c] = 0;
            float freezing = w.IsLake(c) ? Physics.Freezing : Physics.SeaFreezing;
            if (w.SeaT[f] < freezing)
            {
                if (ice <= 0) w.IceT[c] = freezing;
                float missing = (freezing - w.SeaT[f]) * WarmSeaLayer.HeatPerMetre * w.MixDepth[f];
                ice += missing / meltHeat;
                WarmSeaLayer.Warm<W, A>(w, f, missing);
            }
            if (ice < 0) { WarmSeaLayer.Warm<W, A>(w, f, ice * meltHeat); ice = 0; }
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
public sealed class OceanLayer : ICellLayer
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

    // Scratch planes. The first set is used while the currents move, the second while they carry heat.
    const int EddyU = 0, EddyV = 1, FlowE = 2, FlowN = 3, PushE = 4, PushN = 5;
    const int East = 0 /* two layers */, North = 2, WaterE = 4, WaterN = 6, Temp = 8, Was = 10, New = 12, Slabs = 14;

    /// <summary>
    /// How many times shorter the steps are than <see cref="Dt"/>. Waves run faster under strong gravity and cross the cells of a small planet sooner,
    /// and a step must not be longer than that takes. On Earth they use less than half of it.
    /// </summary>
    static int Shorter(World w) => Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(w.Gravity / Physics.Gravity) / w.Size / 1.6f));

    SimOptions? _for;
    AtlanticSinking? _sinking;

    /// <summary>Water sinking in the North Atlantic, million m3/s. Zero when switched off.</summary>
    public float SinkingStrength => _sinking?.Strength ?? 0;

    /// <summary>Cells with sea water that currents and eddies can move. Lakes keep their heat to themselves.</summary>
    static bool Carries(World w, int c) => Carries<HostWorld, HostField>(new(w), c);
    static bool Carries<W, A>(W w, int c) where W : struct, IWorld<A> where A : struct, IField => w.LandFraction[c] < 0.97f && !w.IsLake(c);

    void Prepare(World w)
    {
        _for = w.Options;
        bool[] openE = new bool[FieldSize], openN = new bool[FieldSize], wet = new bool[FieldSize], mixE = new bool[FieldSize], mixN = new bool[FieldSize];
        float[] fc = w.SeaTurn[0], fv = w.SeaTurn[1], sillE = w.Coasts[Coast.SillE], sillN = w.Coasts[Coast.SillN];
        Array.Clear(w.Coasts[Coast.Salty]); Array.Clear(w.Coasts[Coast.Sinks]); Array.Clear(w.Coasts[Coast.Returns]);
        _sinking = w.Options.AtlanticSinking && w.Options.OceanCurrents && !w.Options.AllOcean ? new AtlanticSinking(w) : null;
        for (int j = 0; j < NY; j++)
        {
            float f0 = w.Options.OceanBetaEffect ? 2 * Physics.Omega * w.Turn * MathF.Sin(Lat[j]) : 1e-4f * MathF.Tanh(LatDeg(j) / 3f);
            float f1 = w.Options.OceanBetaEffect ? 2 * Physics.Omega * w.Turn * SinFace[j + 1] : 1e-4f * MathF.Tanh((LatDeg(j) + 90f / NY) / 3f);
            fc[j] = w.Options.Rotation ? f0 : 0; fv[j] = w.Options.Rotation ? f1 : 0;
            for (int i = 0; i < NX; i++) wet[F(i, j)] = !w.Terrain.IsLand[C(i, j)] && !w.Terrain.IsLake[C(i, j)] && MathF.Abs(LatDeg(j)) < 80;
        }
        for (int j = 0; j < NY; j++)
            for (int h = 1; h <= Halo; h++) { int r = Row(j); wet[r - h] = wet[r + NX - h]; wet[r + NX - 1 + h] = wet[r + h - 1]; }
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                int f = F(i, j);
                openE[f] = wet[f] && wet[f + 1]; openN[f] = j < NY - 1 && wet[f] && wet[f + Stride];
                float floor = w.Terrain.SeaFloor[C(i, j)];
                sillE[f] = MathF.Min(floor, w.Terrain.SeaFloor[C((i + 1) % NX, j)]);
                sillN[f] = j == NY - 1 ? 0 : MathF.Min(floor, w.Terrain.SeaFloor[C(i, j + 1)]);
                bool Sea(int ii, int jj) => jj < NY && Carries(w, C((ii + NX) % NX, jj));
                mixE[f] = Sea(i, j) && Sea(i + 1, j); mixN[f] = Sea(i, j) && Sea(i, j + 1);
            }
        if (w.Options.CurrentsLeaveCoast && !w.Options.AllOcean)
            foreach (var front in w.Options.Planet.CurrentFronts)
                for (int p = 1; p < front.Length; p++)
                {
                    // the front runs east along the top of a row, across the date line if need be, then steps north to the next stretch
                    int j = RowOf(front[p - 1].Lat), i0 = ColOf(front[p - 1].Lon), i1 = ColOf(front[p].Lon), up = RowOf(front[p].Lat), last = (i1 - 1 + NX) % NX;
                    for (int i = i0; i != i1; i = (i + 1) % NX) { openN[F(i, j)] = false; mixN[F(i, j)] = false; }
                    for (int k = j + 1; k <= up; k++) { openE[F(last, k)] = false; mixE[F(last, k)] = false; }
                }
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                int f = F(i, j);
                // Faces deep enough for the wind-driven gyres. They are rooted hundreds of metres down and follow the edge of a shelf; only wind drift and eddies cross it.
                bool rootE = openE[f] && sillE[f] >= WarmSeaLayer.Deepest, rootN = openN[f] && sillN[f] >= WarmSeaLayer.Deepest;
                if (!rootE) w.SeaU[f] = 0;
                if (!rootN) w.SeaV[f] = 0;
                void Mark(int plane, bool yes) => w.Coasts[plane][f] = yes ? 1 : 0;
                Mark(Coast.OpenE, openE[f]); Mark(Coast.OpenN, openN[f]); Mark(Coast.RootE, rootE); Mark(Coast.RootN, rootN);
                Mark(Coast.MixE, mixE[f]); Mark(Coast.MixN, mixN[f]); Mark(Coast.Wet, wet[f]);
            }
        FillHalo(w.SeaU); FillHalo(w.SeaV);
    }

    public void Update(World w) => Run(new OnCpu(w));
    public void Run(IRunner run)
    {
        var w = run.World;
        if (!ReferenceEquals(_for, w.Options))
        {
            run.Reading(w.SeaU, w.SeaV); Prepare(w); run.Changed(w.SeaU, w.SeaV); run.Changed(w.Coasts); run.Changed(w.SeaTurn);
        }
        int shorter = Shorter(w); var step = new Now { A = Dt / shorter, B = 1f / shorter };
        if (w.Options.OceanCurrents)
        {
            // Wind stress from cell centres to faces, averaged since the last run. Ice shields the water from half of it.
            run.Cells<Stress>(new Now { A = 24f / w.SlowHours }); run.Wrap(w.Work[FlowE], w.Work[FlowN]);
            run.Cells<StressAtFaces>(); run.Wrap(w.Work[PushE], w.Work[PushN]);
            _sinking?.Update(run);
            long first = w.Clock.Hour * Finer * shorter;                          // east-west and north-south take turns to go first, also between runs
            for (int s = 0; s < w.SlowHours * Finer * shorter * SpinUpFactor; s++)
            {
                run.Cells<Eddies>(step);
                if ((first + s) % 2 == 0) { East_(); North_(); } else { North_(); East_(); }
                run.Cells<Flow>(step); run.Wrap(w.Work[FlowE]);
                run.Cells<Level>(step); run.Wrap(w.SeaDepth);
                _sinking?.Step(run, step.A);
            }
            run.Cells<WindDrift>(); run.Wrap(w.DriftU, w.DriftV);
        }
        else run.Clear(w.SeaU, w.SeaV, w.DriftU, w.DriftV);
        CarryHeat(run, shorter);
        run.Clear(w.StressDayX, w.StressDayY);

        void East_() { run.Cells<PushEast>(step); run.Wrap(w.SeaU); }
        void North_() { run.Cells<PushNorth>(step); run.Wrap(w.SeaV); }
    }

    struct Stress : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int f = F(c % NX, c / NX);
            w.Work[FlowE, f] = w.StressDayX[c] * now.A; w.Work[FlowN, f] = w.StressDayY[c] * now.A;
        }
    }

    struct StressAtFaces : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int f = F(c % NX, c / NX);
            w.Work[PushE, f] = w.Coasts[Coast.OpenE, f] != 0 ? 0.5f * (w.Work[FlowE, f] + w.Work[FlowE, w.East(f)]) : 0;
            w.Work[PushN, f] = w.Coasts[Coast.OpenN, f] != 0 ? 0.5f * (w.Work[FlowN, f] + w.Work[FlowN, f + Stride]) : 0;
        }
    }

    struct Eddies : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int j = c / NX, f = F(c % NX, j), s = j == 0 ? 0 : Stride, n = j == NY - 1 ? 0 : Stride, l = w.West(f), e = w.East(f);
            float rx = Dy * Dy / (w.Dx(j) * w.Dx(j)), visc = MathF.Min(Viscosity * now.A / (Dy * Dy) / (w.Size * w.Size), 0.2f / (rx + 1));
            w.Work[EddyU, f] = visc * (rx * (w.SeaU[l] + w.SeaU[e] - 2 * w.SeaU[f]) + w.SeaU[f - s] + w.SeaU[f + n] - 2 * w.SeaU[f]);
            w.Work[EddyV, f] = visc * (rx * (w.SeaV[l] + w.SeaV[e] - 2 * w.SeaV[f]) + w.SeaV[f - s] + w.SeaV[f + n] - 2 * w.SeaV[f]);
        }
    }

    struct PushEast : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int j = c / NX, f = F(c % NX, j);
            if (w.Coasts[Coast.RootE, f] == 0) return;
            int e = w.East(f);
            float vv = 0.25f * (w.SeaV[f] + w.SeaV[e] + w.SeaV[f - Stride] + w.SeaV[e - Stride]), h = w.SeaDepth[f], he = w.SeaDepth[e];
            w.SeaU[f] = (w.SeaU[f] + now.A * (w.SeaTurn(j) * vv - ReducedGravity * (w.Gravity / Physics.Gravity) * (he - h) / (w.Dx(j) * w.Size) + 2 * w.Work[PushE, f] / (Physics.RhoWater * (h + he))) + w.Work[EddyU, f]) / (1 + now.A * Drag);
        }
    }

    struct PushNorth : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int j = c / NX, f = F(c % NX, j);
            if (j == NY - 1 || w.Coasts[Coast.RootN, f] == 0) return;
            int l = w.West(f);
            float uu = 0.25f * (w.SeaU[f] + w.SeaU[l] + w.SeaU[f + Stride] + w.SeaU[l + Stride]), h = w.SeaDepth[f], hn = w.SeaDepth[f + Stride];
            w.SeaV[f] = (w.SeaV[f] + now.A * (-w.SeaTurnFace(j) * uu - ReducedGravity * (w.Gravity / Physics.Gravity) * (hn - h) / (Dy * w.Size) + 2 * w.Work[PushN, f] / (Physics.RhoWater * (h + hn))) + w.Work[EddyV, f]) / (1 + now.A * Drag);
        }
    }

    struct Flow : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int j = c / NX, f = F(c % NX, j);
            w.Work[FlowE, f] = w.Coasts[Coast.RootE, f] != 0 ? now.A * Dy * w.SeaU[f] * MathF.Min(w.Coasts[Coast.SillE, f], 0.5f * (w.SeaDepth[f] + w.SeaDepth[w.East(f)])) : 0;
            w.Work[FlowN, f] = w.Coasts[Coast.RootN, f] != 0 ? now.A * w.DxFace(j + 1) * w.SeaV[f] * MathF.Min(w.Coasts[Coast.SillN, f], 0.5f * (w.SeaDepth[f] + w.SeaDepth[f + Stride])) : 0;
        }
    }

    struct Level : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int j = c / NX, f = F(c % NX, j);
            if (w.Coasts[Coast.Wet, f] == 0) return;
            float inv = 1 / (w.Area(j) * w.Size), h = w.SeaDepth[f];                 // the flow is per Earth-sized face, which leaves one length
            // Slow mixing pulls the layer back toward 500 m over about 15 years, standing in for the deep circulation.
            w.SeaDepth[f] = MathF.Max(60, h - inv * (w.Work[FlowE, f] - w.Work[FlowE, w.West(f)] + w.Work[FlowN, f] - (j == 0 ? 0 : w.Work[FlowN, f - Stride])) + (500f - h) * 7.6e-6f / Finer * now.B);
        }
    }

    /// <summary>The top 50 m slides at an angle to the wind (Ekman drift). Drift away from a coast draws cold water up.</summary>
    struct WindDrift : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int j = c / NX, f = F(c % NX, j), l = w.West(f), e = w.East(f);
            float k = 1 / (Physics.RhoWater * Hm), fu = w.SeaTurn(j), fv = w.SeaTurnFace(j);
            float ty = 0.25f * (w.Work[PushN, f] + w.Work[PushN, e] + w.Work[PushN, f - Stride] + w.Work[PushN, e - Stride]);
            float tx = 0.25f * (w.Work[PushE, f] + w.Work[PushE, l] + w.Work[PushE, f + Stride] + w.Work[PushE, l + Stride]);
            w.DriftU[f] = w.Coasts[Coast.OpenE, f] != 0 ? k * (DriftDrag * w.Work[PushE, f] + fu * ty) / (DriftDrag * DriftDrag + fu * fu) : 0;
            w.DriftV[f] = w.Coasts[Coast.OpenN, f] != 0 ? k * (DriftDrag * w.Work[PushN, f] - fv * tx) / (DriftDrag * DriftDrag + fv * fv) : 0;
        }
    }

    // --- heat ---

    /// <summary>Moves heat with the flow in two layers, plus upwelling, winter overturning and eddy mixing.</summary>
    void CarryHeat(IRunner run, int shorter)
    {
        var w = run.World;
        int parts = Math.Max(1, 4 * Finer * w.SlowHours / 24) * shorter;
        float perDay = parts * 24f / w.SlowHours;                               // steps in a day
        run.Cells<ReadHeat>(); run.Wrap(w.Work[Temp], w.Work[Temp + 1]);
        for (int part = 0; part < parts; part++)
        {
            run.Cells<HeatFlow>(new Now { A = 86400f / perDay }); run.Wrap(w.Work[East..(WaterN + 2)]);
            run.Cells<MixHeat>(new Now { A = perDay, I = _sinking != null ? 1 : 0 });
            run.Cells<TakeHeat>(); run.Wrap(w.Work[Temp], w.Work[Temp + 1]);
        }
        run.Cells<WriteHeat>(); run.Wrap(w.SeaT, w.DeepT);
    }

    struct ReadHeat : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int f = F(c % NX, c / NX);
            float top = WarmSeaLayer.TopTemperature<W, A>(w, f), deep = w.DeepT[f];
            w.Work[Temp, f] = top; w.Work[Was, f] = top; w.Work[Temp + 1, f] = deep; w.Work[Was + 1, f] = deep;
            w.Work[Slabs, f] = WarmSeaLayer.SlabHeat<W, A>(w, f);
        }
    }

    struct HeatFlow : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            const float eddies = 1500f;
            int j = c / NX, f = F(c % NX, j), e = w.East(f), n = f + Stride; float dt = now.A;
            for (int layer = 0; layer < 2; layer++)
            {
                int t = Temp + layer; float depth = layer == 0 ? Hm : DeepLayer;
                float kx = MathF.Min(eddies * dt / (w.Dx(j) * w.Dx(j)) / (w.Size * w.Size), 0.1f) * w.Area(j) * depth, ky = eddies * dt / (Dy * Dy) / (w.Size * w.Size) * MathF.Min(w.Area(j), w.Area(j + 1 < NY ? j + 1 : NY - 1)) * depth;
                float ve = w.SeaU[f] + (layer == 0 ? w.DriftU[f] : 0), vn = w.SeaV[f] + (layer == 0 ? w.DriftV[f] : 0), sillE = w.Coasts[Coast.SillE, f], sillN = w.Coasts[Coast.SillN, f];
                float thickE = layer == 0 ? MathF.Min(Hm, sillE) : Physics.Clamp(sillE - Hm, 0, DeepLayer), thickN = layer == 0 ? MathF.Min(Hm, sillN) : Physics.Clamp(sillN - Hm, 0, DeepLayer);
                float qe = w.Coasts[Coast.OpenE, f] != 0 ? ve * thickE * Dy * dt / w.Size : 0, qn = w.Coasts[Coast.OpenN, f] != 0 ? vn * thickN * w.DxFace(j + 1) * dt / w.Size : 0;
                w.Work[East + layer, f] = qe * (qe > 0 ? w.Work[t, f] : w.Work[t, e]) + (w.Coasts[Coast.MixE, f] != 0 ? kx * thickE / depth * (w.Work[t, f] - w.Work[t, e]) : 0);
                w.Work[North + layer, f] = qn * (qn > 0 ? w.Work[t, f] : w.Work[t, n]) + (w.Coasts[Coast.MixN, f] != 0 ? ky * thickN / depth * (w.Work[t, f] - w.Work[t, n]) : 0);
                w.Work[WaterE + layer, f] = qe; w.Work[WaterN + layer, f] = qn;
            }
        }
    }

    /// <summary>Now: A = steps in a day, I = 1 if water sinks in the North Atlantic.</summary>
    struct MixHeat : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            if (!Carries<W, A>(w, c)) return;
            int j = c / NX, f = F(c % NX, j), l = w.West(f), s = f - Stride; float perDay = now.A;
            float vTop = w.Area(j) * Hm, vDeep = w.Area(j) * DeepLayer, absLat = MathF.Abs(w.Lat(j) * 180 / MathF.PI);
            // Fresh, light water caps the polar seas and keeps the warm water below from reaching the surface.
            float usual = absLat > 66 ? 0.02f : absLat > 60 ? Physics.Lerp(0.25f, 0.02f, (absLat - 60) / 6) : 0.25f;
            float overturn = now.I == 1 && w.Coasts[Coast.Salty, f] != 0 ? 0.25f : usual, top = w.Work[Temp, f], deep = w.Work[Temp + 1, f];
            float up = w.Work[WaterE, f] - w.Work[WaterE, l] + w.Work[WaterN, f] - (j == 0 ? 0 : w.Work[WaterN, s]);       // water leaving the top layer sideways is replaced from below
            float side = w.Work[WaterE + 1, f] - w.Work[WaterE + 1, l] + w.Work[WaterN + 1, f] - (j == 0 ? 0 : w.Work[WaterN + 1, s]);
            // Where the warm layer is thick, upwelling only brings up more warm water. Where it is thin, cold water surfaces.
            bool shelf = w.SeaFloor[c] < WarmSeaLayer.Deepest;           // too shallow for deep water: one stirred column
            float warm = shelf ? 1 : Physics.Clamp(0.65f + (w.SeaDepth[f] - 500f) / 350f, 0, 0.95f) * Physics.Saturate((deep - Abyss) / 4);
            float vert = up * (up > 0 ? deep + warm * MathF.Max(0, top - deep) : top);
            float a = top + (vert - (w.Work[East, f] - w.Work[East, l] + w.Work[North, f] - (j == 0 ? 0 : w.Work[North, s]))) / vTop;
            float b = deep + ((side + up) * deep - vert - (w.Work[East + 1, f] - w.Work[East + 1, l] + w.Work[North + 1, f] - (j == 0 ? 0 : w.Work[North + 1, s]))) / vDeep;
            if (now.I == 1) b += (w.Coasts[Coast.Returns, f] > 0 ? w.Totals[Total.ReturnPerDay] : 0) / perDay / DeepLayer * (w.Totals[Total.ColdWater] - b);
            // Cold water wells up into the 350 m below the slabs. The slabs above it only feel that through the currents.
            float bottom = (b * DeepLayer - w.Work[Slabs, f]) / (DeepLayer - 100);
            if (bottom > Abyss && !shelf) { float chill = (Abyss - bottom) / (DeepYears * 365 * perDay) * (DeepLayer - 100) / DeepLayer; b += chill; w.Work[Was + 1, f] += chill; }
            float mix = a < b ? overturn / perDay : 0.00015f / perDay;
            float swap = mix * (b - a);
            w.Work[New, f] = a + swap; w.Work[New + 1, f] = shelf ? a : b - swap * Hm / DeepLayer;
        }
    }

    struct TakeHeat : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            if (!Carries<W, A>(w, c)) return;
            int f = F(c % NX, c / NX);
            w.Work[Temp, f] = w.Work[New, f]; w.Work[Temp + 1, f] = w.Work[New + 1, f];
        }
    }

    struct WriteHeat : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int f = F(c % NX, c / NX);
            if (!Carries<W, A>(w, c)) return;
            w.DeepT[f] = w.Work[Temp + 1, f];
            WarmSeaLayer.Shift<W, A>(w, f, w.Work[Temp, f] - w.Work[Was, f], w.Work[Temp + 1, f] - w.Work[Was + 1, f]);
        }
    }
}
