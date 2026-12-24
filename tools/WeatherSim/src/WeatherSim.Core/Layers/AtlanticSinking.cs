using WeatherSim.Compute;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>
/// The deep half of the Atlantic circulation, without simulating the deep sea. Cold, salty water leaves the upper ocean
/// in the far north, as if it had sunk, and the same amount returns, just as cold, in the far south.
///
/// It only takes water out and puts water back. It never says where the currents go: water flows in to fill the gap,
/// and rotation and the coastlines decide the route. Water and heat are conserved.
/// </summary>
public sealed class AtlanticSinking
{
    /// <summary>Observed strength, million m3/s, reached at the typical north-south temperature contrast below.</summary>
    const float Observed = 17f, TypicalContrast = 13f;
    /// <summary>Sinking stops where the warm layer gets this thin (m), so it cannot dig a hole and starve itself.</summary>
    const float MinDepth = 250f;

    readonly World _world;
    readonly float[] _sinks, _returns;                          // m2 of sea taking part, per cell
    readonly double _returnArea;
    float _wanted;

    /// <summary>Water sinking now, million m3/s.</summary>
    public float Strength => _world.Totals[Total.Strength];
    /// <summary>Temperature of the water that sinks, K.</summary>
    public float ColdWater => _world.Totals[Total.ColdWater];

    public AtlanticSinking(World w)
    {
        _world = w; _sinks = w.Coasts[Coast.Sinks]; _returns = w.Coasts[Coast.Returns];
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                if (w.Terrain.IsLand[C(i, j)]) continue;
                int f = F(i, j); float lat = LatDeg(j), lon = LonDeg(i);
                bool salty = Salty(lat, lon); w.Coasts[Coast.Salty][f] = salty ? 1 : 0;
                if (salty && lat is > 56 and < 76) _sinks[f] = Area[j];
                if (lat is > -60 and < -45 && lon is > -65 and < 20) { _returns[f] = Area[j]; _returnArea += Area[j]; }
            }
    }

    public static bool Salty(float lat, float lon) => lat is > 50 and < 79 && lon > -60 && lon < (lat > 66 ? 45 : 12);

    /// <summary>The colder the north is compared with the subtropics, the heavier its water and the more of it sinks.</summary>
    public void Update(IRunner run)
    {
        var w = run.World;
        if (run.OnGpu) { run.Each<SumWater>(NY); run.Each<Want>(1); return; }
        double cold = 0, coldArea = 0, warm = 0, warmArea = 0;
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                int f = F(i, j);
                if (_sinks[f] > 0)
                {
                    double weight = Area[j] * (Math.Max(0, w.SeaDepth[f] - MinDepth) + 1);      // the same water that Step takes
                    cold += w.DeepT[f] * weight; coldArea += weight;
                }
                if (LatDeg(j) is > 15 and < 35 && LonDeg(i) is > -70 and < -25 && !w.Terrain.IsLand[C(i, j)]) { warm += w.DeepT[f] * Area[j]; warmArea += Area[j]; }
            }
        w.Totals[Total.ColdWater] = (float)(cold / coldArea);
        _wanted = Observed * Math.Clamp((float)(warm / warmArea - ColdWater) / TypicalContrast, 0, 1.5f);
    }

    public void Step(IRunner run, float dt)
    {
        if (run.OnGpu) { run.Each<SumSpare>(NY); run.Each<Share>(1, new Now { A = dt, B = (float)_returnArea }); run.Cells<Sink>(new Now { A = dt }); return; }
        float[] depth = _world.SeaDepth;
        double spare = 0;
        for (int f = 0; f < FieldSize; f++) if (_sinks[f] > 0) spare += MathF.Max(0, depth[f] - MinDepth) * _sinks[f];
        float share = spare <= 0 ? 0 : (float)Math.Min(_wanted * 1e6 / spare, 1 / (5 * 86400.0));                // per second
        _world.Totals[Total.Strength] = (float)(share * spare / 1e6);
        _world.Totals[Total.ReturnPerDay] = (float)(Strength * 1e6 * 86400 / _returnArea);
        float rise = (float)(Strength * 1e6 * dt / _returnArea);
        for (int f = 0; f < FieldSize; f++)
        {
            if (_sinks[f] > 0) depth[f] -= share * dt * MathF.Max(0, depth[f] - MinDepth);
            else if (_returns[f] > 0) depth[f] += rise;
        }
    }

    // The same on a graphics card, where adding up the globe takes two rounds: every row first, then the rows.

    struct SumWater : ICell
    {
        public void At<W, A>(W w, Now now, int j) where W : struct, IWorld<A> where A : struct, IField
        {
            float cold = 0, coldArea = 0, warm = 0, warmArea = 0, area = w.Area(j), lat = w.Lat(j) * 180 / MathF.PI;
            for (int i = 0; i < NX; i++)
            {
                int f = F(i, j);
                if (w.Coasts[Coast.Sinks, f] > 0) { float weight = MathF.Max(0, w.SeaDepth[f] - MinDepth) + 1; cold += w.DeepT[f] * weight; coldArea += weight; }
                if (lat > 15 && lat < 35 && LonDeg(i) > -70 && LonDeg(i) < -25 && !w.IsLand(C(i, j))) { warm += w.DeepT[f]; warmArea += 1; }
            }
            w.RowSums[0, j] = cold * area; w.RowSums[1, j] = coldArea * area; w.RowSums[2, j] = warm * area; w.RowSums[3, j] = warmArea * area;
        }
    }

    struct Want : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            float cold = 0, coldArea = 0, warm = 0, warmArea = 0;
            for (int j = 0; j < NY; j++) { cold += w.RowSums[0, j]; coldArea += w.RowSums[1, j]; warm += w.RowSums[2, j]; warmArea += w.RowSums[3, j]; }
            w.Totals[Total.ColdWater] = cold / coldArea;
            w.Totals[Total.Wanted] = Observed * Physics.Clamp((warm / warmArea - cold / coldArea) / TypicalContrast, 0, 1.5f);
        }
    }

    struct SumSpare : ICell
    {
        public void At<W, A>(W w, Now now, int j) where W : struct, IWorld<A> where A : struct, IField
        {
            float spare = 0;
            for (int i = 0; i < NX; i++) { int f = F(i, j); if (w.Coasts[Coast.Sinks, f] > 0) spare += MathF.Max(0, w.SeaDepth[f] - MinDepth); }
            w.RowSums[0, j] = spare * w.Area(j);
        }
    }

    /// <summary>Now: A = seconds, B = area where the water returns.</summary>
    struct Share : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            float spare = 0;
            for (int j = 0; j < NY; j++) spare += w.RowSums[0, j];
            float share = spare <= 0 ? 0 : MathF.Min(w.Totals[Total.Wanted] * 1e6f / spare, 1 / (5 * 86400f)), flow = share * spare;       // m3/s
            w.Totals[Total.SinkShare] = share; w.Totals[Total.Strength] = flow / 1e6f;
            w.Totals[Total.SinkRise] = flow * now.A / now.B; w.Totals[Total.ReturnPerDay] = flow * 86400 / now.B;
        }
    }

    struct Sink : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int f = F(c % NX, c / NX);
            if (w.Coasts[Coast.Sinks, f] > 0) w.SeaDepth[f] -= w.Totals[Total.SinkShare] * now.A * MathF.Max(0, w.SeaDepth[f] - MinDepth);
            else if (w.Coasts[Coast.Returns, f] > 0) w.SeaDepth[f] += w.Totals[Total.SinkRise];
        }
    }
}
