using WeatherSim.Grid;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Layers;

/// <summary>
/// Sunlight down, infrared up. Clouds and bright ground reflect sunlight; water vapour, CO2 and clouds trap infrared.
/// Infrared uses two bands: one the greenhouse gases absorb, and a "window" that only clouds and very humid air close.
/// </summary>
public sealed class RadiationLayer : ILayer
{
    public string Name => "Radiation and clouds";
    public Cadence Every => Cadence.Hourly;

    /// <summary>Share of sunlight a thick cloud reflects.</summary>
    const float Bright = 0.78f;
    /// <summary>Sunlight taken up by ozone high in the air, and how much more the lower air takes up than water vapour alone (Lacis and Hansen 1974): cloud drops, dust and soot.</summary>
    const float Ozone = 0.035f, SunInAir = 1.3f;
    /// <summary>The bottom of the lowest layer is warmer than its middle, so it glows a little more toward the ground.</summary>
    const float WarmBottom = 0.02f;
    const float WindowShare = 0.33f;       // part of surface infrared that escapes straight to space in clear, dry air
    const float VapourAbsorption = 0.14f;  // m2/kg
    const float Co2Absorption = 1.5e-4f;   // m2/kg of air

    public void Update(World w)
    {
        int n = World.Levels;
        float dt = 3600;
        Rows.Parallel((j0, j1) =>
        {
            Span<float> t = stackalloc float[n], eps = stackalloc float[n], epsW = stackalloc float[n], heat = stackalloc float[n], vap = stackalloc float[n];
            for (int j = j0; j < j1; j++)
                for (int i = 0; i < NX; i++)
                {
                    int c = C(i, j), f = F(i, j);
                    float ps = w.Ps[f], clear = 1, thickness = 0, previous = 0, water = 0;
                    for (int k = 0; k < n; k++)
                    {
                        t[k] = w.ThetaToT(k, f);
                        float p = World.Mid[k] * ps, q = w.Q[k][f], mass = World.Thick[k] * ps / Physics.Gravity;
                        float qs = Physics.Qsat(t[k], p), rh = q / qs;
                        // cloud: grows as the air nears saturation; thin where the air is too cold to hold much water
                        float critical = k == n - 1 ? 0.80f : World.Mid[k] < 0.25f ? 0.85f : 0.60f;
                        float cloud = Physics.Saturate((rh - critical) / (1.02f - critical)); cloud *= cloud;
                        if (World.Mid[k] is > 0.12f and < 0.9f) cloud = MathF.Max(cloud, 0.8f * w.ConvCloud[c]);
                        if (k == 0) cloud = 0;
                        if (k == n - 1)
                        {
                            // stratocumulus: cool sea under a warm lid
                            float lid = w.Theta[k - 1][f] - w.Theta[k][f];
                            if (!w.Terrain.IsLand[c]) cloud = MathF.Max(cloud, 0.65f * Physics.Saturate((lid - 4f) / 8f) * Physics.Saturate((rh - 0.5f) / 0.25f));
                        }
                        float opacity = qs / (qs + 6e-4f);
                        clear *= (1 - MathF.Max(cloud, previous)) / (1 - MathF.Min(previous, 0.99f));   // touching layers overlap, separate ones do not
                        previous = cloud;
                        thickness += cloud * opacity * World.Thick[k];
                        vap[k] = q * mass; water += vap[k];
                        float x = (VapourAbsorption * q * (0.3f + 0.7f * World.Mid[k]) + Co2Absorption) * mass;
                        float ce = cloud * (0.15f + 0.8f * opacity);
                        eps[k] = 1 - MathF.Exp(-x) * (1 - ce);
                        epsW[k] = 1 - (1 - ce) * (1 - MathF.Min(0.5f, 18f * q * q * mass));
                        heat[k] = 0;
                    }
                    float cover = w.Cloud[c] = Physics.Saturate(1 - clear);
                    float dense = cover > 0.01f ? thickness / cover : 0;

                    // --- sunlight ---
                    float top = w.SunTop[c], ash = 0;
                    if (w.Ash[c] > 0 && top > 0)
                    {
                        // Ash scatters most light onward; about a third of what it meets does not get through. It reflects some of that and is warmed by the rest.
                        ash = top * (1 - MathF.Exp(-0.35f * w.Ash[c] / MathF.Max(0.25f, w.SunNow[c]))); top -= ash;
                        for (int k = 2; k <= 4; k++) heat[k] += 0.2f * ash;
                    }
                    if (top > 0)
                    {
                        float path = 1 / MathF.Max(0.12f, w.SunNow[c]);                 // slanted light crosses more air
                        float y = water * 0.1f * path;                                  // cm of water along the path
                        float absorbed = MathF.Min(0.4f, SunInAir * 2.9f * y / (MathF.Pow(1 + 141.5f * y, 0.635f) + 5.925f * y)) + 0.035f;
                        float cloudAlbedo = cover * Bright * dense / (dense + 0.09f), haze = 0.045f + 0.012f * path;
                        float down = top * (1 - Ozone) * (1 - haze) * (1 - cloudAlbedo) * (1 - absorbed);
                        down /= 1 - w.Albedo[c] * (0.6f * cloudAlbedo + 0.06f);         // light bouncing between ground and cloud
                        w.SunGround[c] = down;
                        float inAir = top * (1 - Ozone) * (1 - haze) * (1 - 0.5f * cloudAlbedo) * absorbed;
                        w.SunReflected[c] = MathF.Max(0, top - top * Ozone - inAir - down * (1 - w.Albedo[c]));
                        heat[0] += top * Ozone;                                         // ozone
                        for (int k = 0; k < n; k++) heat[k] += inAir * (0.75f * vap[k] / water + 0.25f * World.Thick[k]);
                    }
                    else { w.SunGround[c] = 0; w.SunReflected[c] = 0; }
                    if (ash > 0) w.SunReflected[c] += 0.4f * ash;

                    // --- infrared ---
                    float glow = w.GroundGlow[c], sky = 0, outgoing = 0;
                    for (int band = 0; band < 2; band++)
                    {
                        float share = band == 0 ? 1 - WindowShare : WindowShare;
                        var e = band == 0 ? eps : epsW;
                        float flux = 0;
                        for (int k = 0; k < n; k++)
                        {
                            float b = share * Physics.StefanBoltzmann * t[k] * t[k] * t[k] * t[k];
                            float next = flux * (1 - e[k]) + e[k] * b;
                            heat[k] += flux - next; flux = next;
                        }
                        // The ground sees the warmer bottom of the lowest layer, not its middle. The layer pays for that extra glow.
                        float extra = e[n - 1] * share * Physics.StefanBoltzmann * t[n - 1] * t[n - 1] * t[n - 1] * t[n - 1] * WarmBottom;
                        sky += flux + extra; heat[n - 1] -= extra;
                        flux = share * glow;
                        for (int k = n - 1; k >= 0; k--)
                        {
                            float b = share * Physics.StefanBoltzmann * t[k] * t[k] * t[k] * t[k];
                            float next = flux * (1 - e[k]) + e[k] * b;
                            heat[k] += flux - next; flux = next;
                        }
                        outgoing += flux;
                    }
                    w.SkyGlow[c] = sky; w.HeatOut[c] = outgoing;

                    for (int k = 0; k < n; k++)
                        w.Theta[k][f] += heat[k] * dt * Physics.Gravity / (Physics.Cp * World.Thick[k] * ps) / (World.ExnerK[k] * w.ExnerS[f]);
                }
        });
    }
}
