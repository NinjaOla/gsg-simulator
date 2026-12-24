using WeatherSim.Grid;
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
public sealed class WarmSeaLayer : ILayer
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
    public static void Warm(World w, int f, float heat)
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
    static float Heat(World w, int f, int from, int to)
    {
        float h = w.MixDepth[f], t = w.SeaT[f], sum = 0;
        for (int k = from; k < to; k++)
        {
            float mixed = Math.Clamp(h - Edge[k], 0, Edge[k + 1] - Edge[k]);
            sum += mixed * t + (Edge[k + 1] - Edge[k] - mixed) * w.SeaSlab[k][f];
        }
        return sum;
    }

    /// <summary>Heat in the slabs from 50 to 150 m, in degrees times metres.</summary>
    public static float SlabHeat(World w, int f) => Heat(w, f, TopSlabs, Slabs);

    /// <summary>Average temperature of the top 50 m, the water that the currents carry.</summary>
    public static float TopTemperature(World w, int f) => Heat(w, f, 0, TopSlabs) / Top;

    /// <summary>Spreads a change made by the currents over the slabs without losing heat.</summary>
    public static void Shift(World w, int f, float top, float below)
    {
        float h = w.MixDepth[f], slabs = SlabHeat(w, f);
        w.SeaT[f] += h <= Top ? top : (top * Top + below * (h - Top)) / h;
        for (int k = 0; k < Slabs; k++) w.SeaSlab[k][f] += k < TopSlabs ? top : below;
        // A layer stirred past 50 m shares the change with the water below. DeepT already has its own part; give it what crossed over.
        w.DeepT[f] += (SlabHeat(w, f) - slabs - below * (Edge[Slabs] - Top)) / Below;
    }

    public void Update(World w)
    {
        Rows.Parallel((j0, j1) =>
        {
            for (int j = j0; j < j1; j++)
            {
                float lat = MathF.Abs(LatDeg(j));
                for (int i = 0; i < NX; i++)
                {
                    int f = F(i, j);
                    if (w.Terrain.LandFraction[C(i, j)] >= 0.97f) continue;
                    // Rain, rivers and melting ice put a light, fresh lid on the polar seas. Only the salty North Atlantic stirs deep there.
                    float deepest = lat < 58 || (w.Options.AtlanticSinking && AtlanticSinking.Salty(LatDeg(j), LonDeg(i))) ? Deepest : Physics.Lerp(Deepest, 45, Physics.Saturate((lat - 58) / 8));
                    float floor = w.Terrain.SeaFloor[C(i, j)];
                    Stir(w, f, MathF.Min(deepest, MathF.Max(Shallowest + 3, floor)), floor < Deepest, w.SlowHours * 3600f);
                }
            }
        });
        Array.Clear(w.SunBelow);
        // Depth follows the balance of a whole day: digging is quick and shrinking slow, so judging each night on its own would ratchet the layer
        // ever deeper. Run hourly, gain and stirring therefore fade out as running sums over about a day instead of starting again from zero.
        float keep = 1 - w.SlowHours / 24f;
        if (keep == 0) { Array.Clear(w.SeaGain); Array.Clear(w.WindStir); }
        else for (int f = 0; f < FieldSize; f++) { w.SeaGain[f] *= keep; w.WindStir[f] *= keep; }
        FillHalo(w.SeaT); FillHalo(w.DeepT);
    }

    static void Stir(World w, int f, float deepest, bool shelf, float dt)
    {
        const float day = 86400;
        float before = Heat(w, f, TopSlabs, Slabs), t = w.SeaT[f], h = w.MixDepth[f];
        var slab = w.SeaSlab;

        // Blue light that got past the stirred layer
        float sun = w.SunBelow[f] / HeatPerMetre;
        if (sun > 0)
            for (int k = 0; k < Slabs; k++)
            {
                if (Edge[k + 1] <= h) continue;
                float a = MathF.Max(Edge[k], h), left = Edge[k + 1] - a;
                slab[k][f] += sun * (MathF.Exp(-(a - h) / BlueDepth) - (k == Slabs - 1 ? 0 : MathF.Exp(-(Edge[k + 1] - h) / BlueDepth))) / left;
            }
        for (int k = 0; k < Slabs - 1; k++)
        {
            if (Edge[k] < h) continue;
            float thick = Edge[k + 1] - Edge[k], next = Edge[k + 2] - Edge[k + 1];
            float flow = Seepage * dt * (slab[k][f] - slab[k + 1][f]) / (0.5f * (thick + next));
            slab[k][f] -= flow / thick; slab[k + 1][f] += flow / next;
        }

        // Work left over after the wind has pushed the day's warmth down through the layer
        float swell = (0.6f + 0.095f * Math.Clamp(t - Physics.Freezing, 0, 32)) * 1e-4f * Physics.Gravity;             // buoyancy per degree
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
                float a = MathF.Max(Edge[k], rise), b = Edge[k + 1];
                if (b <= rise || a >= h) continue;
                float mixed = MathF.Min(b, h) - a;
                slab[k][f] = (mixed * t + (b - a - mixed) * slab[k][f]) / (b - a);
            }
            h = rise;
        }
        if (h > deepest)
        {
            for (int k = 0; k < Slabs; k++) if (Edge[k + 1] > deepest && Edge[k] < h) slab[k][f] = t;
            h = deepest;
        }
        // Water just left behind is as warm as the layer, so it costs nothing to dig back in. A whole day's step is large enough to get past that; an
        // hour's is not, and the layer would never get shallower. So in short steps a shrinking layer does not dig.
        bool shrinking = spare < 0 && dt < day;
        float work = MathF.Max(0, spare) * dt;
        for (int k = 0; k < Slabs && h < deepest && !shrinking; k++)
        {
            if (Edge[k + 1] <= h + 1e-3f) continue;
            float lighter = t - slab[k][f], dig = MathF.Min(Edge[k + 1], deepest) - h;
            if (lighter > 0)
            {
                float cost = 0.5f * swell * MathF.Max(lighter, 0.1f) * h;               // to lift one metre of cooler water into the layer
                float reach = work / cost;
                if (reach < dig) dig = reach;
                work -= cost * dig;
            }
            t = (t * h + slab[k][f] * dig) / (h + dig); h += dig;
            if (Edge[k + 1] > h + 1e-3f) break;
        }
        if (shelf) for (int k = 0; k < Slabs; k++) if (Edge[k] >= deepest) slab[k][f] = t;                 // nothing below the floor
        w.SeaT[f] = t; w.MixDepth[f] = h;
        w.DeepT[f] += (Heat(w, f, TopSlabs, Slabs) - before) / Below;
    }
}
