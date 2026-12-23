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

    readonly float[] _sinks = new float[FieldSize], _returns = new float[FieldSize];   // m2 of sea taking part, per cell
    readonly bool[] _salty = new bool[FieldSize];
    readonly double _returnArea;
    float _wanted;

    /// <summary>Water sinking now, million m3/s.</summary>
    public float Strength { get; private set; }
    /// <summary>Temperature of the water that sinks, K.</summary>
    public float ColdWater { get; private set; } = Physics.Freezing;

    public AtlanticSinking(World w)
    {
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                if (w.Terrain.IsLand[C(i, j)]) continue;
                int f = F(i, j); float lat = LatDeg(j), lon = LonDeg(i);
                _salty[f] = Salty(lat, lon);
                if (_salty[f] && lat is > 56 and < 76) _sinks[f] = Area[j];
                if (lat is > -60 and < -45 && lon is > -65 and < 20) { _returns[f] = Area[j]; _returnArea += Area[j]; }
            }
    }

    public static bool Salty(float lat, float lon) => lat is > 50 and < 79 && lon > -60 && lon < (lat > 66 ? 45 : 12);

    /// <summary>Salty water has no fresh lid, so winter cooling can stir it all the way down.</summary>
    public bool IsSalty(int f) => _salty[f];

    /// <summary>The colder the north is compared with the subtropics, the heavier its water and the more of it sinks.</summary>
    public void Update(World w)
    {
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
        ColdWater = (float)(cold / coldArea);
        _wanted = Observed * Math.Clamp((float)(warm / warmArea - ColdWater) / TypicalContrast, 0, 1.5f);
    }

    public void Step(float[] depth, float dt)
    {
        double spare = 0;
        for (int f = 0; f < FieldSize; f++) if (_sinks[f] > 0) spare += MathF.Max(0, depth[f] - MinDepth) * _sinks[f];
        float share = spare <= 0 ? 0 : (float)Math.Min(_wanted * 1e6 / spare, 1 / (5 * 86400.0));                // per second
        Strength = (float)(share * spare / 1e6);
        float rise = (float)(Strength * 1e6 * dt / _returnArea);
        for (int f = 0; f < FieldSize; f++)
        {
            if (_sinks[f] > 0) depth[f] -= share * dt * MathF.Max(0, depth[f] - MinDepth);
            else if (_returns[f] > 0) depth[f] += rise;
        }
    }

    /// <summary>Metres of returning cold water added to this cell per day.</summary>
    public float ReturnPerDay(int f) => _returns[f] > 0 ? (float)(Strength * 1e6 * 86400 / _returnArea) : 0;
}
