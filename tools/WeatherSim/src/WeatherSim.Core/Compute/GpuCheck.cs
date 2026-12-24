using System.Diagnostics;
using ILGPU.Runtime;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Compute;

/// <summary>
/// Tries a card before it is trusted: one copy of the world runs on the card, another on the CPU, with every layer switched on, and the results must agree.
/// Drivers differ, and a wrong one would otherwise show only as strange weather.
/// </summary>
public static class GpuCheck
{
    /// <summary>Largest differences accepted, averaged over the globe (root mean square). Rounding alone gives a small part of them.</summary>
    const float MaxAir = 0.05f, MaxWind = 0.1f, MaxPressure = 5f, MaxRain = 0.05f, MaxSea = 0.01f;
    static readonly Dictionary<Accelerator, string?> Known = [];

    /// <summary>How far the card's world is from the CPU's.</summary>
    public readonly record struct Gap(float Air, float Wind, float Pressure, float Rain, float Sea)
    {
        public bool Small => Air < MaxAir && Wind < MaxWind && Pressure < MaxPressure && Rain < MaxRain && Sea < MaxSea;       // false for NaN too
        public override string ToString() => $"air {Air:0.0000} C, wind {Wind:0.0000} m/s, pressure {Pressure:0.000} Pa, rain {Rain:0.0000} mm/h, sea {Sea:0.00000} C";
    }

    internal static string? Problem(Simulation sim, Accelerator device)
    {
        lock (Known)
        {
            if (Known.TryGetValue(device, out var known)) return known;
            string? problem;
            try
            {
                var (gap, _, _) = Compare(sim, device, 1);
                problem = gap.Small ? null : $"its result differs too much from the CPU's ({gap}).";
            }
            catch (Exception e) { problem = $"it failed the test run ({(e.InnerException ?? e).Message})."; }
            return Known[device] = problem;
        }
    }

    /// <summary>Runs copies of a world on a card and on the CPU for some hours. Also gives the time per hour for each, in ms, without the first hour.</summary>
    static (Gap Gap, double Card, double Cpu) Compare(Simulation sim, Accelerator device, int hours)
    {
        Simulation a = sim.Copy(), b = sim.Copy();
        a.World.Options = b.World.Options = sim.World.Options with { EverythingHourly = true, UseGpu = false };
        b.Use(device);
        a.Run(1); b.Run(1);
        double Time(Simulation s) { var t = Stopwatch.StartNew(); s.Run(hours - 1); return t.Elapsed.TotalMilliseconds / (hours - 1); }
        double cpu = 0, card = 0;
        if (hours > 1) { cpu = Time(a); card = Time(b); }
        var gap = Between(a.World, b.World);
        b.LeaveCard();
        return (gap, card, cpu);
    }

    /// <summary>For the "gpu" proof: the same with a card chosen by name.</summary>
    public static (string Card, Gap Gap, double CardMs, double CpuMs)? Try(Simulation sim, string name, int hours, out string note)
    {
        if (Gpu.Open(name, out note) is not { } device) return null;
        var (gap, card, cpu) = Compare(sim, device, hours);
        return (note, gap, card, cpu);
    }

    public static Gap Between(World a, World b)
    {
        double air = 0, wind = 0, pressure = 0, rain = 0, sea = 0, area = 0;
        for (int j = 0; j < NY; j++)
            for (int i = 0; i < NX; i++)
            {
                int f = F(i, j), c = C(i, j); float s = Area[j]; area += s;
                for (int k = 0; k < World.Levels; k++)
                {
                    double t = a.ThetaToT(k, f) - b.ThetaToT(k, f), u = a.U[k][f] - b.U[k][f], v = a.V[k][f] - b.V[k][f];
                    air += s * t * t / World.Levels; wind += s * (u * u + v * v) / World.Levels;
                }
                double p = a.Ps[f] - b.Ps[f], r = a.Precip(c) - b.Precip(c), w = a.SeaT[f] - b.SeaT[f];
                pressure += s * p * p; rain += s * r * r; sea += s * w * w;
            }
        float Root(double x) => (float)Math.Sqrt(x / area);
        return new(Root(air), Root(wind), Root(pressure), Root(rain), Root(sea));
    }
}
