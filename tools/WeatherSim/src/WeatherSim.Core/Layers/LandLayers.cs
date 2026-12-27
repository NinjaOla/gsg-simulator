using WeatherSim.Compute;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>Raises or flattens mountain ranges that were toggled, over about ten days so the air has time to adjust.</summary>
public sealed class TerrainLayer : ILayer
{
    public string Name => "Mountain ranges";
    public Cadence Every => Cadence.Hourly;

    public bool Idle(World w) => w.Terrain.Ranges.TrueForAll(r => r.Standing == (r.Enabled ? 1 : 0));
    public IEnumerable<float[]> Reads(World w) => [w.Ps, w.ExnerS, w.Theta[^1]];
    public IEnumerable<float[]> Writes(World w) => [w.Ps, w.ExnerS, w.GroundPhi];

    public void Update(World w)
    {
        var before = (float[])w.Terrain.Height.Clone();
        if (!w.Terrain.MoveRanges(1 / 240f)) return;
        int low = World.Levels - 1;
        for (int j = 0; j < NY; j++)
        {
            for (int i = 0; i < NX; i++)
            {
                int c = C(i, j), f = F(i, j);
                float rise = w.Terrain.Height[c] - before[c];
                if (rise == 0) continue;
                w.GroundPhi[c] = w.Terrain.Height[c] * w.Gravity;
                w.Ps[f] *= MathF.Exp(-w.Gravity * rise / (Physics.Rd * w.ThetaToT(low, f)));  // less air above higher ground
                w.ExnerS[f] = MathF.Pow(w.Ps[f] / Physics.P0, Physics.Kappa);
            }
            FillHalo(w.Ps, j); FillHalo(w.ExnerS, j);
        }
    }
}

/// <summary>
/// Plants follow the climate, not the week: ground that gets enough rain over a year for its temperature stays green and
/// dark, the rest turns to bright desert. "Enough" is Koppen's dryness limit for summer rain, 20 x temperature + 280 mm.
/// </summary>
public sealed class VegetationLayer : ICellLayer
{
    public string Name => "Vegetation";
    public Cadence Every => Cadence.Daily;

    public void Update(World w) => Run(new OnCpu(w));
    public void Run(IRunner run) => Grow(run, run.World.SlowHours / 24f / 120);           // about four months of memory

    public static void Grow(World w, float step) => Grow(new OnCpu(w), step);
    static void Grow(IRunner run, float step)
    {
        if (run.World.Climate.DaysRecorded < ClimateLayer.FullYear(run.World.Options)) return;               // needs a year of rain to judge by
        run.Cells<Greening>(new Now { A = step });
    }

    struct Greening : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            if (w.LandFraction[c] == 0) return;
            const int air = 3 * Climate.Months;
            float warmth = 0, summer = 0, rain = 0;
            for (int m = 0; m < 12; m++) { warmth += w.Months[air + m, c] / 12; summer = MathF.Max(summer, w.Months[air + m, c] - Physics.Freezing); rain += w.Months[m, c]; }
            rain = rain / 12 * 365;                                                   // mm in 365 days, also where the year is longer
            float goal = Physics.Saturate(rain / (20 * MathF.Max(0, warmth - Physics.Freezing) + 280));
            goal *= Physics.Saturate(summer / 10);                                    // tundra and high plateaus stay nearly bare: Koppen's 10 C tree line
            for (int t = w.TileStart(c); t < w.TileStart(c + 1); t++)
                if (w.TileIsLand(t)) w.Greenness[t] += ((w.TileIsIceSheet(t) || !w.TileGrowsPlants(t) ? 0 : goal) - w.Greenness[t]) * now.A;
        }
    }
}
