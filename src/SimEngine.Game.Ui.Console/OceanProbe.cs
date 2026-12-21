using System.Diagnostics;
using static SimEngine.Game.Ui.Console.OceanBasin;

namespace SimEngine.Game.Ui.Console;

internal static class OceanProbe
{
    internal static void Run()
    {
        System.Console.WriteLine("Isolated ocean, no atmospheric feedback. Coastal changes relative to stationary water; rainfall unavailable.");
        foreach (bool peninsula in new[] { false, true })
        foreach (bool slow in new[] { false, true })
        foreach (bool reverse in new[] { false, true })
        {
            var basin = new OceanBasin((x, y) => peninsula && x <= 9 && y is 8 or 9, reverse, slow);
            var cells = basin.Water;
            double opening = basin.HeatJ;
            var samples = new double[365];
            for (int day = -30; day < samples.Length; day++)
            {
                long start = Stopwatch.GetTimestamp();
                basin.Advance(1);
                if (day >= 0) samples[day] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Array.Sort(samples);
            double Boundary(int x) => cells.Where(i => i % Width == x).Average(basin.North);
            double coast = cells.Where(basin.Coastal).Average(i => Math.Abs(basin.Temperature(i) - InitialC(i)));
            double northTW = basin.NorthJoules / (395 * Day * 1e12);
            System.Console.WriteLine($"peninsula={peninsula} slow={slow} reverse={reverse} steps={basin.Steps} p95_ms={samples[346]:F4} " +
                $"west_north_ms={Boundary(1):F4} east_north_ms={Boundary(Width - 2):F4} north_TW={northTW:F3} " +
                $"coast_abs_C={coast:F3} mean_height_m={cells.Average(basin.HeightM):E2} heat_drift_fraction={(basin.HeatJ - opening) / opening:E2}");
        }
    }
}
