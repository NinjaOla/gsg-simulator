using WeatherSim.Grid;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>
/// Turbulent mixing, thunderstorm convection, large-scale condensation and mountain rain, then the split into rain
/// and snow for every tile. Condensing water releases its heat into the air, which feeds the storms that made it.
/// </summary>
public sealed class RainLayer : ILayer
{
    public string Name => "Clouds, rain and snow";
    public Cadence Every => Cadence.Hourly;

    const float Dt = 3600, ConvectionTime = 7200;
    /// <summary>
    /// Share of a rising storm replaced by surrounding air per km (entrainment). Dry surroundings weaken a storm, humid ones feed it.
    /// </summary>
    const float StormMixing = 0.10f;
    /// <summary>Share of the water lifted up a slope that falls there as rain.</summary>
    const float MountainRain = 0.5f;
    /// <summary>A cloud must be this deep, as a fraction of surface pressure, before it rains: thicker over land than over sea, as in Tiedtke (1989).</summary>
    const float RainDepthSea = 0.13f, RainDepthLand = 0.22f;
    /// <summary>How fast shallow clouds and turbulence carry damp ground-level air upward. Too high and the sea wind arrives in India half dry.</summary>
    const float Vent = 0.35f;
    /// <summary>Ground-level air drier than this (relative humidity) gives storms nothing to feed on; Feed is the share they take when it is humid.</summary>
    const float DesertAir = 0.36f, Feed = 0.09f;

    /// <summary>Relative humidity that showers leave behind: moist near the ground, drier aloft.</summary>
    static float HumidityAfterRain(int k) => Physics.Lerp(0.60f, 0.84f, Physics.Saturate((World.Mid[k] - 0.5f) / 0.4f));

    readonly float[][] _heat = Levels(), _wet = Levels();       // change made by showers this hour, times air mass and area
    readonly float[] _showers = new float[FieldSize];
    static float[][] Levels() => [.. Enumerable.Range(0, World.Levels).Select(_ => new float[FieldSize])];

    public void Update(World w)
    {
        int n = World.Levels;
        BlendParcels(w);
        Rows.Parallel((j0, j1) =>
        {
            Span<float> t = stackalloc float[n], q = stackalloc float[n], ex = stackalloc float[n], p = stackalloc float[n], mass = stackalloc float[n],
                phi = stackalloc float[n], tRef = stackalloc float[n], qRef = stackalloc float[n], t0 = stackalloc float[n], q0 = stackalloc float[n];
            for (int j = j0; j < j1; j++)
                for (int i = 0; i < NX; i++)
                {
                    int f = F(i, j);
                    ReadColumn(w, f, q, ex, p, mass, n);
                    MixUnstableAir(w, f, q, mass, n);
                    for (int k = 0; k < n; k++) { t[k] = t0[k] = w.Theta[k][f] * ex[k]; q0[k] = w.Q[k][f] = q[k]; }
                    phi[n - 1] = Physics.Cp * t[n - 1] / ex[n - 1] * (w.ExnerS[f] - ex[n - 1]);
                    for (int k = n - 2; k >= 0; k--) phi[k] = phi[k + 1] + 0.5f * Physics.Cp * (t[k] / ex[k] + t[k + 1] / ex[k + 1]) * (ex[k + 1] - ex[k]);
                    _showers[f] = Convect(t, q, p, mass, phi, tRef, qRef, n, _parcel[f], Thermals(w, C(i, j)), w.Terrain.IsLand[C(i, j)] ? RainDepthLand : RainDepthSea) * Area[j];
                    for (int k = 0; k < n; k++) { _heat[k][f] = (t[k] - t0[k]) * mass[k] * Area[j]; _wet[k][f] = (q[k] - q0[k]) * mass[k] * Area[j]; }
                }
        });
        for (int k = 0; k < n; k++) { FillHalo(_heat[k]); FillHalo(_wet[k]); }
        FillHalo(_showers);
        Rows.Parallel((j0, j1) =>
        {
            Span<float> t = stackalloc float[n], q = stackalloc float[n], ex = stackalloc float[n], p = stackalloc float[n], mass = stackalloc float[n],
                qs = stackalloc float[n], tileWeight = stackalloc float[Sub * Sub];
            for (int j = j0; j < j1; j++)
                for (int i = 0; i < NX; i++)
                {
                    int c = C(i, j), f = F(i, j);
                    ReadColumn(w, f, q, ex, p, mass, n);
                    for (int k = 0; k < n; k++)
                    {
                        t[k] = w.Theta[k][f] * ex[k] + Spread(_heat[k], f, j) / (mass[k] * Area[j]);
                        q[k] = MathF.Max(1e-7f, q[k] + Spread(_wet[k], f, j) / (mass[k] * Area[j]));
                    }
                    float showers = MathF.Max(0, Spread(_showers, f, j) / Area[j]);
                    float steady = Condense(t, q, p, mass, qs, n);
                    float mountain = LiftOverMountains(w, c, f, t, q, p, mass, n, tileWeight);

                    for (int k = 0; k < n; k++) { w.Theta[k][f] = t[k] / ex[k]; w.Q[k][f] = q[k]; }
                    w.ConvCloud[c] = 0.8f * w.ConvCloud[c] + 0.2f * MathF.Min(0.7f, 0.55f * MathF.Sqrt(showers));
                    Deposit(w, c, showers + steady, mountain, tileWeight);
                    w.Theta[n - 1][f] += w.Snow[c] * Physics.Lf / (Physics.Cp * mass[n - 1]) / ex[n - 1];   // freezing gives off heat
                }
        });
    }

    static void ReadColumn(World w, int f, Span<float> q, Span<float> ex, Span<float> p, Span<float> mass, int n)
    {
        float ps = w.Ps[f];
        for (int k = 0; k < n; k++)
        {
            ex[k] = World.ExnerK[k] * w.ExnerS[f]; p[k] = World.Mid[k] * ps; mass[k] = World.Thick[k] * ps / Physics.Gravity;
            q[k] = w.Q[k][f];
        }
    }

    /// <summary>
    /// Storm systems are wider than one cell, so each column's showers are shared with its neighbours (weights 1-2-1).
    /// Without this, rain settles into a checkerboard of cells that always rain next to cells that never do.
    /// </summary>
    static float Spread(float[] x, int f, int j)
    {
        int s = j == 0 ? 0 : Stride, n = j == NY - 1 ? 0 : Stride;
        return (4 * x[f] + 2 * (x[f - 1] + x[f + 1] + x[f - s] + x[f + n]) + x[f - s - 1] + x[f - s + 1] + x[f + n - 1] + x[f + n + 1]) / 16;
    }

    /// <summary>Over sun-baked ground the rising plumes are warmer than the average air around them. That is what sets off afternoon storms.</summary>
    static float Thermals(World w, int c) => Math.Clamp(0.25f * (w.SurfaceT[c] - w.AirT[c]), 0, 1.5f);

    readonly float[] _parcel = new float[FieldSize];
    /// <summary>Storms rise from the damp lower 600 m, not from the average of the kilometre-deep lowest layer.</summary>
    const float DampStart = 0.6f;

    /// <summary>A storm draws air from its surroundings, so rising parcels carry the average moisture of the 3 x 3 cells around them.</summary>
    void BlendParcels(World w)
    {
        float[] q = w.Q[World.Levels - 1], up = w.Q[World.Levels - 2], h = w.Terrain.Height;
        Rows.Parallel((j0, j1) =>
        {
            for (int j = j0; j < j1; j++)
                for (int i = 0; i < NX; i++)
                {
                    float sum = 0, weight = 0, z = h[C(i, j)];
                    for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++)
                        {
                            if (j + dj < 0 || j + dj >= NY) continue;
                            float k = (dj == 0 ? 2 : 1) * (di == 0 ? 2 : 1);
                            if (MathF.Abs(h[C((i + di + NX) % NX, j + dj)] - z) > 300) continue;
                            int g = F(i + di, j + dj);
                            sum += k * (q[g] + DampStart * MathF.Max(0, q[g] - up[g])); weight += k;
                        }
                    int f = F(i, j), b = World.Levels - 1;
                    _parcel[f] = MathF.Max(q[f], MathF.Min(sum / weight, 0.95f * Physics.Qsat(w.Theta[b][f] * w.ExnerS[f], w.Ps[f])));
                }
        });
    }

    /// <summary>Hot air under cooler air overturns until the column is neutral. Also sets how strongly wind mixes vertically.</summary>
    static void MixUnstableAir(World w, int f, Span<float> q, Span<float> mass, int n)
    {
        for (int k = n - 2; k >= 0; k--)
        {
            float above = w.Theta[k][f], below = w.Theta[k + 1][f];
            float stable = above - below;
            // a little mixing always happens near the ground, less when a warm lid sits on top
            float mix = (k == n - 2 ? 0.12f * Vent : k == n - 3 ? 0.05f * Vent : k == n - 4 ? 0.012f : 0.001f) / (1 + MathF.Max(0, stable) * 0.3f);
            w.Mixing[k][f] = stable < 0.5f ? 0.8f : mix;
            float exchange = mix * MathF.Min(mass[k], mass[k + 1]) * (q[k + 1] - q[k]);
            q[k] += exchange / mass[k]; q[k + 1] -= exchange / mass[k + 1];
            if (stable >= 0) continue;
            float sumM = 0, sumT = 0, sumQ = 0; int bottom = k, l = k;
            for (; l < n; l++)
            {
                if (l > k && w.Theta[l][f] <= sumT / sumM) break;
                sumM += mass[l]; sumT += mass[l] * w.Theta[l][f]; sumQ += mass[l] * q[l]; bottom = l;
            }
            for (l = k; l <= bottom; l++) { w.Theta[l][f] = sumT / sumM; q[l] = sumQ / sumM; }
        }
    }

    /// <summary>
    /// Simplified Betts-Miller convection. Lift a parcel of near-surface air; where it stays warmer than its
    /// surroundings, nudge the column toward the parcel's profile and rain out the surplus. Returns mm this hour.
    /// </summary>
    static float Convect(Span<float> t, Span<float> q, Span<float> p, Span<float> mass, Span<float> phi, Span<float> tRef, Span<float> qRef, int n, float parcelQ, float thermals, float rainDepth)
    {
        int b = n - 1;
        float dry = Physics.Cp * (t[b] + thermals) + phi[b], moist = dry + Physics.Lv * parcelQ;
        int top = b, cloudBase = b; float cape = 0; bool inCloud = false;
        for (int k = b - 1; k >= 1; k--)
        {
            if (inCloud)
            {
                float share = 1 - MathF.Exp(-StormMixing * (phi[k] - phi[k + 1]) / (Physics.Gravity * 1000));
                dry += share * (Physics.Cp * t[k] + phi[k] - dry); parcelQ += share * (q[k] - parcelQ);
                moist = dry + Physics.Lv * parcelQ;
            }
            float tp = (dry - phi[k]) / Physics.Cp, qp = Physics.Qsat(tp, p[k]);
            if (qp >= parcelQ && !inCloud) cloudBase = k;
            else
            {
                inCloud = true;
                // saturated parcel: solve cp T + phi + L qsat(T) = moist static energy
                tp = MathF.Max(tp, t[k] - 5);
                for (int it = 0; it < 4; it++)
                {
                    float s = Physics.Qsat(tp, p[k]);
                    tp -= (Physics.Cp * tp + phi[k] + Physics.Lv * s - moist) / (Physics.Cp + Physics.Lv * Physics.DqsatDt(tp, s));
                }
            }
            float buoyancy = tp - t[k];
            if (buoyancy < (top == b ? -2f : tp - t[k] < 0 && k >= n - 3 ? -1.5f : 0)) break;       // a small lid can be punched through
            tRef[k] = tp; top = k; cape += buoyancy * World.Thick[k] / World.Mid[k];
        }
        if (top == b || cape <= 0) return 0;

        tRef[b] = t[b];
        float rainQ = 0, rainT = 0, m = 0, sumQ = 0, sumRef = 0;
        for (int k = top; k <= b; k++)
        {
            qRef[k] = HumidityAfterRain(k) * Physics.Qsat(tRef[k], p[k]);
            // Storms feed on the air below cloud base and swap it for drier downdraughts. Over desert the rain evaporates before it lands.
            if (k >= cloudBase) qRef[k] = MathF.Min(qRef[k], (1 - Feed * Physics.Saturate((q[k] / Physics.Qsat(t[k], p[k]) - DesertAir) / 0.25f)) * q[k]);
            rainQ += (q[k] - qRef[k]) * mass[k]; rainT += (tRef[k] - t[k]) * mass[k] * Physics.Cp / Physics.Lv;
            m += mass[k]; sumQ += q[k] * mass[k]; sumRef += qRef[k] * mass[k];
        }
        if (rainT <= 0) return 0;
        float rate = Dt / ConvectionTime, rain = 0;
        if (rainQ > 0 && World.Mid[cloudBase] - World.Mid[top] >= rainDepth)
        {
            float shift = (rainQ - rainT) * Physics.Lv / (Physics.Cp * m);          // conserve energy
            for (int k = top; k <= b; k++) tRef[k] += shift;
            rain = rainQ * rate;
        }
        else
        {
            // too dry to rain: shallow cumulus only stirs heat and moisture through the lowest levels
            top = Math.Max(top, n - 3); rainT = m = sumQ = sumRef = 0;
            for (int k = top; k <= b; k++)
            {
                rainT += (tRef[k] - t[k]) * mass[k] * Physics.Cp / Physics.Lv;
                m += mass[k]; sumQ += q[k] * mass[k]; sumRef += qRef[k] * mass[k];
            }
            float shift = -rainT * Physics.Lv / (Physics.Cp * m), scale = sumQ / sumRef;
            for (int k = top; k <= b; k++) { tRef[k] += shift; qRef[k] *= scale; }
            rate *= 0.3f * Vent;
        }
        for (int k = top; k <= b; k++) { t[k] += (tRef[k] - t[k]) * rate; q[k] += (qRef[k] - q[k]) * rate; }
        return rain;
    }

    /// <summary>Air pushed past saturation drops the excess; some of it evaporates again on the way down.</summary>
    static float Condense(Span<float> t, Span<float> q, Span<float> p, Span<float> mass, Span<float> qs, int n)
    {
        float falling = 0;
        for (int k = 0; k < n; k++)
        {
            qs[k] = Physics.Qsat(t[k], p[k]);
            float limit = 0.96f * qs[k], gain = 1 + Physics.Lv / Physics.Cp * Physics.DqsatDt(t[k], qs[k]);
            if (q[k] > limit)
            {
                float d = (q[k] - limit) / gain;
                q[k] -= d; t[k] += d * Physics.Lv / Physics.Cp; falling += d * mass[k];
            }
            else if (falling > 0 && q[k] < 0.8f * qs[k])
            {
                float d = MathF.Min(0.2f * falling * (1 - q[k] / (0.8f * qs[k])) / mass[k], (0.8f * qs[k] - q[k]) / gain);
                q[k] += d; t[k] -= d * Physics.Lv / Physics.Cp; falling -= d * mass[k];
            }
        }
        return falling;
    }

    /// <summary>
    /// Wind blowing uphill lifts and cools the air: extra rain on the windward tiles, a rain shadow on the lee side.
    /// Fills <paramref name="weight"/> with each tile's share. Returns the extra rain, averaged over the cell.
    /// </summary>
    static float LiftOverMountains(World w, int c, int f, Span<float> t, Span<float> q, Span<float> p, Span<float> mass, int n, Span<float> weight)
    {
        var land = w.Terrain;
        int a = land.TileStart[c], count = land.TileStart[c + 1] - a;
        if (count == 1 && Sub > 1) { weight[0] = 1; return 0; }
        int k1 = n - 1, k2 = n - 2;
        float u = 0.5f * (w.WindEast(k1, f) + w.WindEast(k2, f)), v = 0.5f * (w.WindNorth(k1, f) + w.WindNorth(k2, f));
        float rh = Physics.Saturate((q[k1] / Physics.Qsat(t[k1], p[k1]) - 0.55f) / 0.35f);
        float vapour = 0.5f * (q[k1] + q[k2]) * p[k1] / (Physics.Rd * t[k1]);       // kg water per m3
        float lifted = 0, sum = 0;
        for (int s = 0; s < count; s++)
        {
            float rise = (u > 0 ? u * land.ClimbFromWest[a + s] : -u * land.ClimbFromEast[a + s])
                       + (v > 0 ? v * land.ClimbFromSouth[a + s] : -v * land.ClimbFromNorth[a + s]);       // m/s upward
            lifted += MathF.Max(0, rise);
            weight[s] = Math.Clamp(1 + rise / 0.04f, 0.3f, 4f); sum += weight[s];
        }
        for (int s = 0; s < count; s++) weight[s] *= count / sum;
        float rain = MountainRain * rh * vapour * lifted / count * Dt;
        rain = MathF.Min(rain, 0.12f * (q[k1] * mass[k1] + q[k2] * mass[k2]));
        for (int k = k2; k <= k1; k++)
        {
            float d = rain * q[k] / (q[k1] * mass[k1] + q[k2] * mass[k2]);
            q[k] -= d;
        }
        float warm = rain * Physics.Lv / (Physics.Cp * (mass[k1] + mass[k2]));
        t[k1] += warm; t[k2] += warm;
        return rain;
    }

    static void Deposit(World w, int c, float broad, float mountain, Span<float> weight)
    {
        var land = w.Terrain;
        int a = land.TileStart[c], b = land.TileStart[c + 1];
        float rain = 0, snow = 0, total = broad + mountain;
        for (int t = a; t < b; t++)
        {
            float fall = total * weight[t - a], frozen = Physics.Saturate((275.2f - w.TileAirT[t]) / 2.5f);
            w.TileSnow[t] = fall * frozen; w.TileRain[t] = fall - w.TileSnow[t];
            rain += w.TileRain[t]; snow += w.TileSnow[t];
            if (!land.TileIsLand[t]) continue;
            w.SnowPack[t] += w.TileSnow[t];
            w.SoilWater[t] = MathF.Min(SurfaceLayer.SoilCapacity, w.SoilWater[t] + w.TileRain[t]);
        }
        w.Rain[c] = rain / (b - a); w.Snow[c] = snow / (b - a);
    }
}
