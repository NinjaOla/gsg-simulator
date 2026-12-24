using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>Raises or flattens mountain ranges that were toggled, over about ten days so the air has time to adjust.</summary>
public sealed class TerrainLayer : ILayer
{
    public string Name => "Mountain ranges";
    public Cadence Every => Cadence.Hourly;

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
                w.GroundPhi[c] = w.Terrain.Height[c] * Physics.Gravity;
                w.Ps[f] *= MathF.Exp(-Physics.Gravity * rise / (Physics.Rd * w.ThetaToT(low, f)));  // less air above higher ground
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
public sealed class VegetationLayer : ILayer
{
    public string Name => "Vegetation";
    public Cadence Every => Cadence.Daily;

    public void Update(World w) => Grow(w, w.SlowHours / 24f / 120);           // about four months of memory

    public static void Grow(World w, float step)
    {
        if (w.Climate.DaysRecorded < 330) return;               // needs a year of rain to judge by
        for (int c = 0; c < Cells; c++)
        {
            if (w.Terrain.LandFraction[c] == 0) continue;
            float warmth = 0, summer = 0;
            for (int m = 0; m < 12; m++) { warmth += w.Climate.AirT[m][c] / 12; summer = MathF.Max(summer, w.Climate.AirT[m][c] - Physics.Freezing); }
            float goal = Physics.Saturate(w.Climate.AnnualRain(c) / (20 * MathF.Max(0, warmth - Physics.Freezing) + 280));
            goal *= Physics.Saturate(summer / 10);                                    // tundra and high plateaus stay nearly bare: Koppen's 10 C tree line
            for (int t = w.Terrain.TileStart[c]; t < w.Terrain.TileStart[c + 1]; t++)
                if (w.Terrain.TileIsLand[t]) w.Greenness[t] += ((w.Terrain.TileIsIceSheet[t] ? 0 : goal) - w.Greenness[t]) * step;
        }
    }
}
