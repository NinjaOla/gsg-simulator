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

/// <summary>Plants follow the water: ground that stays moist turns green and dark, dry ground turns to bright desert.</summary>
public sealed class VegetationLayer : ILayer
{
    public string Name => "Vegetation";
    public Cadence Every => Cadence.Daily;

    public void Update(World w)
    {
        for (int t = 0; t < w.Terrain.TileCount; t++)
        {
            if (!w.Terrain.TileIsLand[t]) continue;
            float goal = w.Terrain.TileIsIceSheet[t] ? 0 : Physics.Saturate(w.SoilWater[t] / (0.45f * SurfaceLayer.SoilCapacity));
            w.Greenness[t] += (goal - w.Greenness[t]) / 120f;       // about four months of memory
        }
    }
}
