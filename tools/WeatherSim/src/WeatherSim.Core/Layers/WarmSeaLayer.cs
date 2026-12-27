using WeatherSim.Compute;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>
/// The stirred top of the sea (the mixed layer). Wind stirs it deeper, sunshine makes it light and shallow, and winter
/// cooling makes it sink into the water below. A shallow layer warms fast, which is why the Arabian Sea is hottest in May.
///
/// The top 150 m is kept as ten slabs. <see cref="World.MixDepth"/> of it has the temperature of the surface; each slab
/// holds the temperature of its water below that depth. The 450 m under the top 50 m (<see cref="World.DeepT"/>) includes
/// slabs six to ten, so heat is never counted twice. After Kraus and Turner (1967) and Niiler and Kraus (1977).
/// </summary>
public sealed class WarmSeaLayer : ICellLayer
{
    public string Name => "Warm sea layer";
    public Cadence Every => Cadence.Daily;

    public static readonly float[] Edge = [0, 10, 20, 30, 40, 50, 65, 80, 100, 125, 150];
    public const int Slabs = 10, TopSlabs = 5;
    public const float Top = 50, Below = 450, HeatPerMetre = Physics.RhoWater * Physics.CpWater;
    const float Shallowest = 12;
    public const float Deepest = 150;
    /// <summary>Share of the wind's stirring that lifts heavy water, the depth over which stirring fades, and the share of sinking motion that digs deeper.</summary>
    const float Stirring = 0.8f, Digging = 0.2f, Fade = 60;
    /// <summary>Blue light: share of sunlight that reaches past the first metres, and the depth over which it fades, m.</summary>
    const float Blue = 0.42f, BlueDepth = 18f;
    const float Seepage = 2e-5f;                                                        // slow mixing between slabs, m2/s

    /// <summary>Share of absorbed sunlight that passes through the stirred layer and warms the water below.</summary>
    public static float PassesThrough(float depth) => Blue * MathF.Exp(-depth / BlueDepth);

    /// <summary>Adds heat (J/m2) to the stirred layer and keeps the deep store in step where the layer reaches into it.</summary>
    public static void Warm<W, A>(W w, int f, float heat) where W : struct, IWorld<A> where A : struct, IField
    {
        float h = w.MixDepth[f];
        w.SeaT[f] += heat / (HeatPerMetre * h);
        if (h > Top) w.DeepT[f] += heat * (h - Top) / h / (HeatPerMetre * Below);
    }

    /// <summary>A first guess for worlds saved without slabs: warm on top, cooler with depth.</summary>
    public static void Start(World w)
    {
        for (int f = 0; f < FieldSize; f++)
        {
            w.MixDepth[f] = 45;
            for (int k = 0; k < Slabs; k++)
            {
                float z = 0.5f * (Edge[k] + Edge[k + 1]);
                w.SeaSlab[k][f] = z < 45 ? w.SeaT[f] : w.DeepT[f] + (w.SeaT[f] - w.DeepT[f]) * MathF.Exp(-(z - 45) / 90);
            }
        }
    }

    /// <summary>Heat between two slab edges, in degrees times metres.</summary>
    static float Heat<W, A>(W w, int f, int from, int to) where W : struct, IWorld<A> where A : struct, IField
    {
        float h = w.MixDepth[f], t = w.SeaT[f], sum = 0;
        for (int k = from; k < to; k++)
        {
            float mixed = Physics.Clamp(h - w.SlabEdge(k), 0, w.SlabEdge(k + 1) - w.SlabEdge(k));
            sum += mixed * t + (w.SlabEdge(k + 1) - w.SlabEdge(k) - mixed) * w.SeaSlab[k, f];
        }
        return sum;
    }

    /// <summary>Heat in the slabs from 50 to 150 m, in degrees times metres.</summary>
    public static float SlabHeat<W, A>(W w, int f) where W : struct, IWorld<A> where A : struct, IField => Heat<W, A>(w, f, TopSlabs, Slabs);
    public static float SlabHeat(World w, int f) => SlabHeat<HostWorld, HostField>(new(w), f);

    /// <summary>Average temperature of the top 50 m, the water that the currents carry.</summary>
    public static float TopTemperature<W, A>(W w, int f) where W : struct, IWorld<A> where A : struct, IField => Heat<W, A>(w, f, 0, TopSlabs) / Top;
    public static float TopTemperature(World w, int f) => TopTemperature<HostWorld, HostField>(new(w), f);

    /// <summary>Spreads a change made by the currents over the slabs without losing heat.</summary>
    public static void Shift<W, A>(W w, int f, float top, float below) where W : struct, IWorld<A> where A : struct, IField
    {
        float h = w.MixDepth[f], slabs = SlabHeat<W, A>(w, f);
        w.SeaT[f] += h <= Top ? top : (top * Top + below * (h - Top)) / h;
        for (int k = 0; k < Slabs; k++) w.SeaSlab[k, f] += k < TopSlabs ? top : below;
        // A layer stirred past 50 m shares the change with the water below. DeepT already has its own part; give it what crossed over.
        w.DeepT[f] += (SlabHeat<W, A>(w, f) - slabs - below * (Deepest - Top)) / Below;
    }

    SimOptions? _for;
    public void Update(World w) => Run(new OnCpu(w));
    public void Run(IRunner run)
    {
        var w = run.World;
        if (!ReferenceEquals(_for, w.Options))
        {
            _for = w.Options; float[] deep = w.Coasts[Coast.StirsDeep]; var salty = w.Options.AtlanticSinking ? w.Options.Planet.Sinking?.Salty ?? [] : [];
            for (int j = 0; j < NY; j++) for (int i = 0; i < NX; i++) deep[F(i, j)] = SinkingSea.In(salty, LatDeg(j), LonDeg(i)) ? 1 : 0;
            run.Changed(w.Coasts);
        }
        run.Cells<StirSea>(new Now { A = w.SlowHours * 3600f });
        run.Clear(w.SunBelow);
        // Depth follows the balance of a whole day: digging is quick and shrinking slow, so judging each night on its own would ratchet the layer
        // ever deeper. Run hourly, gain and stirring therefore fade out as running sums over about a day instead of starting again from zero.
        float keep = 1 - w.SlowHours / 24f;
        if (keep == 0) run.Clear(w.SeaGain, w.WindStir); else run.Cells<FadeSums>(new Now { A = keep });
        run.Wrap(w.SeaT, w.DeepT);
    }

    struct FadeSums : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField { int f = F(c % NX, c / NX); w.SeaGain[f] *= now.A; w.WindStir[f] *= now.A; }
    }

    /// <summary>Now: A = seconds since the last run.</summary>
    struct StirSea : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int i = c % NX, j = c / NX;
            if (w.LandFraction[c] >= 0.97f) return;
            float latDeg = w.Lat(j) * 180 / MathF.PI, lat = MathF.Abs(latDeg);
            // Rain, rivers and melting ice put a light, fresh lid on the polar seas. Only salty seas, on Earth the North Atlantic, stir deep there.
            float deepest = lat < 58 || w.Coasts[Coast.StirsDeep, F(i, j)] != 0 ? Deepest : Physics.Lerp(Deepest, 45, Physics.Saturate((lat - 58) / 8));
            float floor = w.SeaFloor[c];
            Stir<W, A>(w, F(i, j), MathF.Min(deepest, MathF.Max(Shallowest + 3, floor)), floor < Deepest, now.A);
        }
    }

    static void Stir<W, A>(W w, int f, float deepest, bool shelf, float dt) where W : struct, IWorld<A> where A : struct, IField
    {
        const float day = 86400;
        float before = Heat<W, A>(w, f, TopSlabs, Slabs), t = w.SeaT[f], h = w.MixDepth[f];

        // Blue light that got past the stirred layer
        float sun = w.SunBelow[f] / HeatPerMetre;
        if (sun > 0)
            for (int k = 0; k < Slabs; k++)
            {
                if (w.SlabEdge(k + 1) <= h) continue;
                float a = MathF.Max(w.SlabEdge(k), h), left = w.SlabEdge(k + 1) - a;
                w.SeaSlab[k, f] += sun * (MathF.Exp(-(a - h) / BlueDepth) - (k == Slabs - 1 ? 0 : MathF.Exp(-(w.SlabEdge(k + 1) - h) / BlueDepth))) / left;
            }
        for (int k = 0; k < Slabs - 1; k++)
        {
            if (w.SlabEdge(k) < h) continue;
            float thick = w.SlabEdge(k + 1) - w.SlabEdge(k), next = w.SlabEdge(k + 2) - w.SlabEdge(k + 1);
            float flow = Seepage * dt * (w.SeaSlab[k, f] - w.SeaSlab[k + 1, f]) / (0.5f * (thick + next));
            w.SeaSlab[k, f] -= flow / thick; w.SeaSlab[k + 1, f] += flow / next;
        }

        // Work left over after the wind has pushed the day's warmth down through the layer
        float swell = (0.6f + 0.095f * Physics.Clamp(t - Physics.Freezing, 0, 32)) * 1e-4f * w.Gravity;             // buoyancy per degree
        float wind = Stirring * w.WindStir[f] / day, gain = swell * w.SeaGain[f] / HeatPerMetre / day;
        float spare = wind * MathF.Exp(-h / Fade) - 0.5f * h * (gain > 0 ? gain : Digging * gain);
        if (spare < 0)
        {
            // Too much sun for this wind: a new, shallower layer forms and leaves its lower part behind
            float x = h;
            for (int n = 0; n < 8; n++) x = 0.5f * (x + MathF.Max(Shallowest, 2 * wind * MathF.Exp(-x / Fade) / gain));
            float stay = MathF.Pow(0.5f, dt / day), rise = MathF.Min(h, MathF.Max(Shallowest, stay * h + (1 - stay) * x));   // halfway there in a day
            for (int k = 0; k < Slabs; k++)
            {
                float a = MathF.Max(w.SlabEdge(k), rise), b = w.SlabEdge(k + 1);
                if (b <= rise || a >= h) continue;
                float mixed = MathF.Min(b, h) - a;
                w.SeaSlab[k, f] = (mixed * t + (b - a - mixed) * w.SeaSlab[k, f]) / (b - a);
            }
            h = rise;
        }
        if (h > deepest)
        {
            for (int k = 0; k < Slabs; k++) if (w.SlabEdge(k + 1) > deepest && w.SlabEdge(k) < h) w.SeaSlab[k, f] = t;
            h = deepest;
        }
        // Water just left behind is as warm as the layer, so it costs nothing to dig back in. A whole day's step is large enough to get past that; an
        // hour's is not, and the layer would never get shallower. So in short steps a shrinking layer does not dig.
        bool shrinking = spare < 0 && dt < day;
        float work = MathF.Max(0, spare) * dt;
        for (int k = 0; k < Slabs && h < deepest && !shrinking; k++)
        {
            if (w.SlabEdge(k + 1) <= h + 1e-3f) continue;
            float lighter = t - w.SeaSlab[k, f], dig = MathF.Min(w.SlabEdge(k + 1), deepest) - h;
            if (lighter > 0)
            {
                float cost = 0.5f * swell * MathF.Max(lighter, 0.1f) * h;               // to lift one metre of cooler water into the layer
                float reach = work / cost;
                if (reach < dig) dig = reach;
                work -= cost * dig;
            }
            t = (t * h + w.SeaSlab[k, f] * dig) / (h + dig); h += dig;
            if (w.SlabEdge(k + 1) > h + 1e-3f) break;
        }
        if (shelf) for (int k = 0; k < Slabs; k++) if (w.SlabEdge(k) >= deepest) w.SeaSlab[k, f] = t;                 // nothing below the floor
        w.SeaT[f] = t; w.MixDepth[f] = h;
        w.DeepT[f] += (Heat<W, A>(w, f, TopSlabs, Slabs) - before) / Below;
    }
}
