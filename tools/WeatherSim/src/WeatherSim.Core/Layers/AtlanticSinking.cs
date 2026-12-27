using WeatherSim.Compute;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>
/// The deep half of the Atlantic circulation, without simulating the deep sea. Cold, salty water leaves the upper ocean
/// in the far north, as if it had sunk, and the same amount returns, just as cold, in the far south.
///
/// The planet says where this happens, see <see cref="SinkingSea"/>. It only takes water out and puts water back. It never says where the currents go: water flows in to fill the gap,
/// and rotation and the coastlines decide the route. Water and heat are conserved.
/// </summary>
public sealed class AtlanticSinking
{
    /// <summary>Sinking stops where the warm layer gets this thin (m), so it cannot dig a hole and starve itself.</summary>
    const float MinDepth = 250f;

    readonly World _world;
    readonly SinkingSea _sea;
    readonly float[] _sinks, _returns;                          // m2 of sea taking part, per cell
    readonly float[] _warm;
    readonly double _returnArea;
    float _wanted;

    /// <summary>Water sinking now, million m3/s.</summary>
    public float Strength => _world.Totals[Total.Strength];
    /// <summary>Temperature of the water that sinks, K.</summary>
    public float ColdWater => _world.Totals[Total.ColdWater];

    /// <summary>Null if the planet has no such sea, or its land leaves no water in one of the areas.</summary>
    public static AtlanticSinking? For(World w)
    {
        if (!w.Options.AtlanticSinking || !w.Options.OceanCurrents || w.Options.AllOcean || w.Options.Planet.Sinking is not { } sea) return null;
        var sinking = new AtlanticSinking(w, sea);
        return sinking._returnArea > 0 && sinking._sinks.Any(a => a > 0) && sinking._warm.Any(a => a > 0) ? sinking : null;
    }

    AtlanticSinking(World w, SinkingSea sea)
    {
        _world = w; _sea = sea; _warm = w.Coasts[Coast.WarmSea]; _sinks = w.Coasts[Coast.Sinks]; _returns = w.Coasts[Coast.Returns];
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                if (w.Terrain.IsLand[C(i, j)]) continue;
                int f = F(i, j); float lat = LatDeg(j), lon = LonDeg(i);
                w.Coasts[Coast.Salty][f] = SinkingSea.In(sea.Salty, lat, lon) ? 1 : 0; _warm[f] = SinkingSea.In(sea.WarmSea, lat, lon) ? 1 : 0;
                if (SinkingSea.In(sea.Sinks, lat, lon)) _sinks[f] = Area[j];
                if (SinkingSea.In(sea.Returns, lat, lon)) { _returns[f] = Area[j]; _returnArea += Area[j]; }
            }
    }

    /// <summary>The colder the north is compared with the subtropics, the heavier its water and the more of it sinks.</summary>
    public void Update(IRunner run)
    {
        var w = run.World;
        if (run.OnGpu) { run.Each<SumWater>(NY); run.Each<Want>(1, new Now { A = _sea.Strength, B = _sea.Contrast }); return; }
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
                if (_warm[f] > 0) { warm += w.DeepT[f] * Area[j]; warmArea += Area[j]; }
            }
        w.Totals[Total.ColdWater] = (float)(cold / coldArea);
        _wanted = _sea.Strength * Math.Clamp((float)(warm / warmArea - ColdWater) / _sea.Contrast, 0, 1.5f);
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
            float cold = 0, coldArea = 0, warm = 0, warmArea = 0, area = w.Area(j);
            for (int i = 0; i < NX; i++)
            {
                int f = F(i, j);
                if (w.Coasts[Coast.Sinks, f] > 0) { float weight = MathF.Max(0, w.SeaDepth[f] - MinDepth) + 1; cold += w.DeepT[f] * weight; coldArea += weight; }
                if (w.Coasts[Coast.WarmSea, f] > 0) { warm += w.DeepT[f]; warmArea += 1; }
            }
            w.RowSums[0, j] = cold * area; w.RowSums[1, j] = coldArea * area; w.RowSums[2, j] = warm * area; w.RowSums[3, j] = warmArea * area;
        }
    }

    /// <summary>Now: A = usual strength, B = usual contrast.</summary>
    struct Want : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            float cold = 0, coldArea = 0, warm = 0, warmArea = 0;
            for (int j = 0; j < NY; j++) { cold += w.RowSums[0, j]; coldArea += w.RowSums[1, j]; warm += w.RowSums[2, j]; warmArea += w.RowSums[3, j]; }
            w.Totals[Total.ColdWater] = cold / coldArea;
            w.Totals[Total.Wanted] = now.A * Physics.Clamp((warm / warmArea - cold / coldArea) / now.B, 0, 1.5f);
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

/// <summary>Where salty water sinks into the deep sea, and where it comes back up.</summary>
/// <param name="Strength">Usual flow, million m3/s, at the usual contrast.</param>
/// <param name="Contrast">How much warmer the warm sea usually is than the water that sinks, C. With less, less sinks.</param>
/// <param name="Sinks">Where the water leaves.</param>
/// <param name="Returns">Where as much comes back.</param>
/// <param name="WarmSea">The warm water that <paramref name="Contrast"/> is about.</param>
/// <param name="Salty">Polar sea without the light, fresh lid that other polar seas have. Winter stirs it deep.</param>
public sealed record SinkingSea(float Strength, float Contrast, SeaBox[] Sinks, SeaBox[] Returns, SeaBox[] WarmSea, SeaBox[] Salty)
{
    public static bool In(SeaBox[] boxes, float lat, float lon) => boxes.Any(b => lat > b.South && lat < b.North && lon > b.West && lon < b.East);
    internal bool IsValid => Strength is > 0 and <= 200 && Contrast is > 0 and <= 60 && new[] { Sinks, Returns, WarmSea, Salty }.All(boxes => boxes.All(b =>
        b is { South: >= -90, North: <= 90, West: >= -180, East: <= 180 } && b.South < b.North && b.West < b.East));
}

/// <summary>Cannot cross the date line: use two.</summary>
public sealed record SeaBox(float South, float North, float West, float East);
