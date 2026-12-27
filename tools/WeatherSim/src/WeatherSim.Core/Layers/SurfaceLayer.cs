using WeatherSim.Compute;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>
/// Heat and moisture trading between ground and air, tile by tile. Land heats and cools within hours because only a
/// thin skin takes part; the sea has 50 m of water to warm. That contrast is what powers sea breezes and monsoons.
/// </summary>
public sealed class SurfaceLayer : ICellLayer
{
    public string Name => "Surface heat and moisture";
    public Cadence Every => Cadence.Hourly;

    const float SkinHeat = 1.6e5f, SoilHeat = 3.0e6f, SoilConduction = 3.5f;        // J/m2K, J/m2K, W/m2K
    /// <summary>Share of sunlight reflected by ground covered in plants.</summary>
    const float Green = 0.35f - 0.20f;               // written so that ordinary soil gives exactly 0.20 less
    const float Dt = 3600, Sigma = Physics.StefanBoltzmann;

    public void Update(World w) => Run(new OnCpu(w));
    public void Run(IRunner run) => run.Cells<Trade>();

    struct Trade : ICell
    {
        public void At<W, A>(W w, Now now, int c) where W : struct, IWorld<A> where A : struct, IField
        {
            int n = World.LevelCount - 1, f = F(c % NX, c / NX), a = w.TileStart(c), b = w.TileStart(c + 1);
            float ps = w.Ps[f], exS = w.ExnerS[f];
            float air = w.Theta[n, f] * exS, q = w.Q[n, f];                             // lowest-level air brought down to the ground
            float u = 0.5f * (w.U[n, f] + w.U[n, w.West(f)]), v = 0.5f * (w.V[n, f] + w.V[n, f - Stride]);
            float heavy = w.Gravity / Physics.Gravity, speed = MathF.Sqrt(u * u + v * v + 4f), rho = ps / (Physics.Rd * air);
            float sun = w.SunGround[c], sky = w.SkyGlow[c];

            float sumH = 0, sumE = 0, sumLatent = 0, sumAlbedo = 0, sumGlow = 0, sumT = 0, sumT2 = 0, sumStress = 0;
            int seaTiles = 0;
            for (int t = a; t < b; t++)
            {
                if (!w.TileIsLand(t)) { seaTiles++; continue; }
                float dz = w.TileHeight[t] - w.Height[c];
                float ta = air - 0.0065f * heavy * dz, p = ps * (1 - dz * (1.2e-4f * heavy)), qa = MathF.Min(q, Physics.Qsat(ta, p));
                float ts = w.SkinT[t], snow = w.SnowPack[t], green = w.Greenness[t], bare = w.TileReflects[t], room = w.TileSoilRoom[t], skinHeat = SkinHeat * w.TileHeatStorage[t];

                float cover = snow / (snow + 12f);
                float melting = Physics.Saturate((ts - 268f) / 5f);
                float snowAlbedo = w.TileIsIceSheet(t) ? 0.81f - 0.12f * melting : Physics.Lerp(0.72f, 0.42f, green) - 0.12f * melting;
                float albedo = Physics.Lerp(bare - (bare - Green) * green, snowAlbedo, cover);
                float cd = 0.0035f + MathF.Min(0.008f, w.Roughness[c] * 1.2e-5f);
                float ch = 0.0032f * Stability(ta - ts, speed, w.Gravity);

                float qs = Physics.Qsat(ts, p), dqs = Physics.DqsatDt(ts, qs);
                float wet = snow > 1 ? 1 : MathF.Min(1, w.SoilWater[t] / (0.45f * room));
                if (snow <= 1) wet /= 1 + LeafResistance * ch * speed;                       // plants and soil hold water back, s/m
                if (qs < qa) wet = 1;                                                   // dew or frost
                float latent = snow > 1 ? Physics.Ls : Physics.Lv;
                float gH = rho * Physics.Cp * ch * speed, gE = rho * ch * speed * wet;
                float conduct = 1 / (1 / SoilConduction + MathF.Min(snow, 600f) * 0.012f);

                float net = sun * (1 - albedo) + sky - Sigma * ts * ts * ts * ts - gH * (ts - ta) - latent * gE * (qs - qa) - conduct * (ts - w.SoilT[t]);
                float slope = 4 * Sigma * ts * ts * ts + gH + latent * gE * dqs + conduct;
                float dT = net * Dt / (skinHeat + slope * Dt);
                float tn = ts + dT;
                float h = gH * (tn - ta), e = gE * (qs + dqs * dT - qa) * Dt;           // e in mm (kg/m2) this hour
                float glow = Sigma * ts * ts * ts * (ts + 4 * dT);
                w.SoilT[t] += conduct * (tn - w.SoilT[t]) * Dt / (SoilHeat * w.TileHeatStorage[t]);

                // Never evaporate more water than is there.
                float store = snow > 1 ? snow : w.SoilWater[t];
                if (e > store) { tn += (e - store) * latent / skinHeat; e = store; }
                if (snow > 1) snow -= e; else w.SoilWater[t] -= e;
                if (snow > 0 && tn > Physics.Freezing)
                {
                    float melt = MathF.Min(snow, skinHeat * (tn - Physics.Freezing) / Physics.Lf);
                    tn -= melt * Physics.Lf / skinHeat; snow -= melt; w.SoilWater[t] += melt;
                }
                w.SoilWater[t] = MathF.Min(w.SoilWater[t], room);               // the rest runs off in rivers
                w.SnowPack[t] = MathF.Max(0, snow); w.SkinT[t] = tn;
                w.TileAirT[t] = 0.55f * ta + 0.45f * tn;

                sumH += h; sumE += e; sumLatent += e * latent; sumAlbedo += albedo; sumGlow += glow; sumT += tn;
                sumT2 += w.TileAirT[t]; sumStress += cd;
            }

            if (seaTiles > 0)
            {
                float ice = MathF.Min(1, w.Ice[c] / 0.3f), open = 1 - ice, sst = w.SeaT[f], freezing = w.IsLake(c) ? Physics.Freezing : Physics.SeaFreezing;
                float sea10 = 0.87f * speed, below = 0, seaFlux = 0, h = 0, e = 0, latentHeat = 0, albedo = 0, glow = 0, skin = 0;
                if (open > 0)
                {
                    var (ch, wind10) = SeaExchange(speed); ch *= Stability(air - sst, speed, w.Gravity); sea10 = wind10;
                    float g = rho * ch * speed, damp = NearSea(q, w.Q[n - 1, f], air, ps);
                    float al = 0.05f + 0.10f * MathF.Pow(1 - MathF.Min(1, w.SunNow[c] + 0.15f), 2);
                    float hh = g * Physics.Cp * (sst - air), ee = g * (0.98f * Physics.Qsat(sst, ps) - damp), gl = Sigma * sst * sst * sst * sst;
                    below = w.SeaFloor[c] < WarmSeaLayer.Deepest ? 0 : open * sun * (1 - al) * WarmSeaLayer.PassesThrough(w.MixDepth[f]);   // shallow water keeps it all
                    seaFlux = open * (sun * (1 - al) + sky - gl - hh - ee * Physics.Lv);
                    h += open * hh; e += open * ee * Dt; latentHeat += open * ee * Dt * Physics.Lv;
                    albedo += open * al; glow += open * gl; skin += open * sst;
                }
                if (ice > 0)
                {
                    float ti = w.IceT[c], thick = MathF.Max(w.Ice[c], 0.1f), k = 1 / (thick / 2.2f + 0.25f); // 0.25: a little snow on top
                    float al = ti > 271.5f ? 0.48f : 0.64f;
                    float g = rho * 0.0013f * Stability(air - ti, speed, w.Gravity) * speed, qs = Physics.Qsat(ti, ps), dqs = Physics.DqsatDt(ti, qs);
                    float net = sun * (1 - al) + sky - Sigma * ti * ti * ti * ti - g * Physics.Cp * (ti - air) - g * Physics.Ls * (qs - q) - k * (ti - freezing);
                    float slope = 4 * Sigma * ti * ti * ti + g * Physics.Cp + g * Physics.Ls * dqs + k;
                    float heatCap = 2.0e5f, dT = net * Dt / (heatCap + slope * Dt), tn = ti + dT;
                    w.IceHeat[c] += k * (tn - freezing) * Dt;                // negative: ice grows below
                    if (tn > Physics.Freezing) { w.IceHeat[c] += (tn - Physics.Freezing) * heatCap; tn = Physics.Freezing; }
                    float ee = g * (qs + dqs * dT - q);
                    h += ice * g * Physics.Cp * (tn - air); e += ice * ee * Dt; latentHeat += ice * ee * Dt * Physics.Ls;
                    albedo += ice * al; glow += ice * Sigma * ti * ti * ti * (ti + 4 * dT); skin += ice * tn;
                    w.IceT[c] = tn;
                    float melt = 20f * MathF.Max(0, sst - freezing);         // warm water eats the ice from below
                    w.IceHeat[c] += melt * Dt; seaFlux -= ice * melt;
                }
                float pull = rho * (0.0008f + 0.000065f * sea10) * sea10 * sea10 / Physics.RhoWater;       // wind drag felt by the water
                w.WindStir[f] += open * pull * MathF.Sqrt(pull) * Dt; w.SunBelow[f] += below * Dt; w.SeaGain[f] += (seaFlux - below) * Dt;
                WarmSeaLayer.Warm<W, A>(w, f, (seaFlux - below) * Dt);
                float t2 = 0.55f * air + 0.45f * skin;
                for (int t = a; t < b; t++) if (!w.TileIsLand(t)) { w.SkinT[t] = skin; w.TileAirT[t] = t2; }
                sumH += h * seaTiles; sumE += e * seaTiles; sumLatent += latentHeat * seaTiles; sumAlbedo += albedo * seaTiles;
                sumGlow += glow * seaTiles; sumT += skin * seaTiles; sumT2 += t2 * seaTiles;
                sumStress += (0.0008f + 0.000065f * sea10) * (sea10 / speed) * (sea10 / speed) * seaTiles;
            }

            float inv = 1f / (b - a), mass = w.Thick(n) * ps / w.Gravity;
            float drag = rho * sumStress * inv * speed;
            w.StressX[c] = drag * u; w.StressY[c] = drag * v;
            w.StressDayX[c] += w.StressX[c] / 24; w.StressDayY[c] += w.StressY[c] / 24;
            w.Friction[c] = drag * Dt / mass;
            w.Sensible[c] = sumH * inv; w.Evaporation[c] = sumE * inv;
            w.Albedo[c] = sumAlbedo * inv; w.GroundGlow[c] = sumGlow * inv; w.SurfaceT[c] = sumT * inv; w.AirT[c] = sumT2 * inv;
            w.Theta[n, f] += sumH * inv * Dt / (Physics.Cp * mass) / (w.ExnerK(n) * exS);
            w.Q[n, f] = MathF.Max(1e-7f, q + sumE * inv / mass);
        }
    }

    /// <summary>Top of the thin surface layer, m. Above it the lowest air is well mixed; inside it wind and dampness change with the logarithm of height.</summary>
    const float SurfaceLayerTop = 60;
    const float DampBottom = 0.7f;                                                  // 400 m of drier air above 600 m of damp air
    /// <summary>How strongly leaves and drying soil hold water back, s/m. Without it the ground dries out in days and India bakes in its own monsoon.</summary>
    const float LeafResistance = 50;

    /// <summary>
    /// How fast the sea trades heat and moisture with the well-mixed air above the surface layer, and the wind at 10 m.
    /// Ship and buoy formulas (drag 0.0008 + 0.000065 U, moisture 0.0012) hold at 10 m, so they are moved up along the log profile.
    /// </summary>
    static (float Exchange, float Wind10) SeaExchange(float speed)
    {
        float wind10 = 0.87f * speed, root = MathF.Sqrt(0.0008f + 0.000065f * wind10), up = MathF.Log(SurfaceLayerTop / 10);
        float momentum = 0.4f / root, moisture = 0.4f * root / 0.0012f;             // ln(10 m / roughness) for wind and for vapour
        return (0.16f / ((momentum + up) * (moisture + up)), speed * momentum / (momentum + up));
    }

    /// <summary>
    /// Humidity at the top of the surface layer. The lowest model layer is a kilometre deep, but only about its lower 600 m is
    /// stirred and damp, so its average is too dry to use next to the sea.
    /// </summary>
    static float NearSea(float q, float above, float air, float ps) =>
        MathF.Max(q, MathF.Min(q + DampBottom * MathF.Max(0, q - above), 0.92f * Physics.Qsat(air, ps)));

    /// <summary>Share of the usual exchange that is left when cold ground has shut turbulence down.</summary>
    const float Calm = 0.05f;

    /// <summary>Cold ground under warm air shuts turbulence down; hot ground stirs it up.</summary>
    static float Stability(float airMinusGround, float speed, float gravity)
    {
        float ri = gravity * 60f * airMinusGround / (285f * speed * speed);
        return ri > 0 ? MathF.Max(Calm, 1 / ((1 + 5 * ri) * (1 + 5 * ri))) : MathF.Min(2.5f, MathF.Sqrt(1 - 12 * ri));
    }
}
