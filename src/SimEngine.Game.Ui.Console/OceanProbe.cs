using System.Diagnostics;
using SimEngine.Game.Weather;
using static SimEngine.Game.Ui.Console.OceanBasin;

namespace SimEngine.Game.Ui.Console;

internal static class OceanProbe
{
    internal static void Compare(string? path)
    {
        if (path != null)
        {
            CompareProfile(EnvironmentProfile.Read(path));
            return;
        }
        var worlds = Path.Combine(AppContext.BaseDirectory, "Worlds");
        CompareProfile(EnvironmentProfile.Read(Path.Combine(worlds, "mods", "divide", "scenarios", "divide", "environment.json")));
        var earth = EnvironmentProfile.Read(Path.Combine(worlds, "packs", "earth", "worlds", "world_admin1", "environment", "world_admin1.json"));
        // Use the published surface categories for an Earth-sized cost fixture, never province ownership.
        static ClimateCell FixtureCell(ClimateCell cell)
        {
            int land = cell.Surface switch { ThermalSurface.Ocean => 0, ThermalSurface.Coast => 500000, _ => 1000000 };
            var physical = new PhysicalSurface(land, land == 0 ? "ocean" : "land");
            return cell with { Physical = physical, Surface = physical.Surface, Provinces = [], Normal = null };
        }
        CompareProfile(new(2, "earth-grid-cost-only", [], [.. earth.Cells.Select(FixtureCell)], [], [])
        {
            GridColumns = 192, Planet = new(), Materials = SurfaceMaterial.EarthLike, Stations = earth.Stations,
            Simulation = new() { ClimateBaseline = false, PhysicsFirst = true },
        });
    }

    private static void CompareProfile(EnvironmentProfile profile)
    {
        var start = new DateOnly(2023, 12, 31);
        var map = new EnvironmentMap(profile);
        var control = new EnvironmentModel(map, start, 42);
        var experiment = new EnvironmentModel(EnvironmentMap.ForOceanExperiment(profile), start, 42);
        var coast = profile.Cells.Where(c => c.Surface == ThermalSurface.Coast).ToArray();
        if (coast.Length == 0) throw new InvalidDataException("The comparison requires coastal cells.");
        var warm = new DateOnly(2024, 12, 31);
        control.AdvanceTo(warm);
        experiment.AdvanceTo(warm);
        int days = new DateOnly(2034, 12, 31).DayNumber - warm.DayNumber;
        var baseline = new double[days];
        var coupled = new double[days];
        double area = coast.Sum(c => (double)c.AreaM2);
        double temperature = 0, rain = 0, peak = 0, stress = 0, poleward = 0, volume = 0, residual = 0;
        int steps = 0;
        long bytes = 0;
        static double Measure(EnvironmentModel model, DateOnly date)
        {
            long timestamp = Stopwatch.GetTimestamp();
            model.AdvanceTo(date);
            return Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
        }
        for (int i = 0; i < days; i++)
        {
            var date = warm.AddDays(i + 1);
            baseline[i] = Measure(control, date);
            long opening = GC.GetAllocatedBytesForCurrentThread();
            coupled[i] = Measure(experiment, date);
            bytes += GC.GetAllocatedBytesForCurrentThread() - opening;
            var ocean = experiment.Ocean!.Value;
            peak = Math.Max(peak, ocean.PeakSpeedMs);
            stress = Math.Max(stress, ocean.PeakStressPa);
            steps = Math.Max(steps, ocean.Steps);
            poleward += ocean.PolewardWatts;
            volume = Math.Max(volume, ocean.MaxVolumeResidualM);
            residual = Math.Max(residual, Math.Abs(ocean.HeatResidualJm2));
            foreach (var cell in coast)
            {
                var a = control.Weather(cell.CellId);
                var b = experiment.Weather(cell.CellId);
                temperature += Math.Abs(b.TemperatureC10 - a.TemperatureC10) * (double)cell.AreaM2;
                rain += Math.Abs(b.RainMm10 - a.RainMm10) * (double)cell.AreaM2;
            }
        }
        Array.Sort(baseline);
        Array.Sort(coupled);
        int p95 = (int)Math.Ceiling(days * 0.95) - 1;
        System.Console.WriteLine($"{profile.WorldId} cells={profile.Cells.Length} coast={coast.Length} days={days} " +
            $"4A_median_ms={baseline[days / 2]:F4} 4A_p95_ms={baseline[p95]:F4} 4B_median_ms={coupled[days / 2]:F4} " +
            $"4B_p95_ms={coupled[p95]:F4} 4B_bytes_day={bytes / days} max_steps={steps} peak_speed_m_s={peak:F4} stress_Pa={stress:F4} " +
            $"poleward_TW={poleward / days / 1e12:F4} coast_abs_air_C={temperature / area / days / 10:F4} " +
            $"coast_abs_rain_mm_day={rain / area / days / 10:F4} volume_error_m={volume:E3} heat_error_Jm2={residual:E3}");
    }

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
