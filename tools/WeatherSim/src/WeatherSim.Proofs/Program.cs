using WeatherSim;
using WeatherSim.Proofs;

// dotnet run -c Release --project src/WeatherSim.Proofs            quick proofs, about a minute
// dotnet run -c Release --project src/WeatherSim.Proofs -- full    also re-runs Earth with one cause removed at a time
// dotnet run -c Release --project src/WeatherSim.Proofs -- full sinking    only that rerun (seasons, mountains, ghats, sinking or currents)
// dotnet run -c Release --project src/WeatherSim.Proofs -- gpu            tests the graphics card and measures how fast it is
// dotnet run -c Release --project src/WeatherSim.Proofs -- spinup 6 [out.state] [gpu] [from.state]    makes a new starting state
var report = new Report();
switch (args.FirstOrDefault() ?? "quick")
{
    case "quick":
        QuickProofs.Run(report);
        ClimateProofs.Baseline(report);
        break;
    case "full":
        QuickProofs.Run(report);
        ClimateProofs.Baseline(report);
        ClimateProofs.Counterfactuals(report, args.Skip(1).FirstOrDefault());
        break;
    case "gpu":
        GpuProofs.Run(report, args.Skip(1).FirstOrDefault() ?? "");
        break;
    case "spinup":
        var files = args.Skip(2).Where(a => a != "gpu").ToArray();
        string file = files.FirstOrDefault() ?? Path.Combine("src/WeatherSim.Web/data", WeatherSim.Grid.SphereGrid.StateName);
        if (!int.TryParse(args.ElementAtOrDefault(1), out int years) || years < 0) { Console.WriteLine("Use: spinup <years> [file] [gpu] [file to start from]"); return 2; }
        if (files.Length == 0 && File.Exists(file)) { Console.WriteLine($"{file} is already there. To replace it, give its name: spinup {years} {file}"); return 2; }
        if (Path.GetDirectoryName(Path.GetFullPath(file)) is { } folder && !Directory.Exists(folder)) { Console.WriteLine($"There is no folder {folder}. Run this from tools/WeatherSim."); return 2; }
        SpinUp.Run(years, file, files.ElementAtOrDefault(1), args.Skip(2).Contains("gpu"));
        return 0;
    default:
        Console.WriteLine("Use: quick, full, gpu [name of the card], or spinup <years> [file] [gpu]");
        return 2;
}
return report.Finish();

namespace WeatherSim.Proofs
{
    public sealed class Report
    {
        int _passed, _failed;

        public void Title(string text) => Console.WriteLine($"\n{text}\n{new string('-', text.Length)}");
        public void Note(string text) => Console.WriteLine($"     {text}");
        public void Check(string claim, bool ok, string evidence)
        {
            if (ok) _passed++; else _failed++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {claim}\n     {evidence}");
        }
        public int Finish()
        {
            Console.WriteLine($"\n{_passed} passed, {_failed} failed");
            return _failed == 0 ? 0 : 1;
        }
    }

    public static class SpinUp
    {
        /// <summary>Runs from still air to a settled climate. Currents get extra passes, because real gyres take decades to form.</summary>
        public static void Run(int years, string file, string? from, bool gpu)
        {
            var sim = new Simulation(new SimOptions { UseGpu = gpu });
            if (from != null) sim.World.Load(from);
            Layers.OceanLayer.SpinUpFactor = 8;
            if (gpu) { sim.ChooseDevice(); Console.WriteLine(sim.GpuNote); }
            var end = sim.World.Clock.Now.AddYears(years);
            while (sim.World.Clock.Now < end)
            {
                sim.RunDays(Math.Min(30, (end - sim.World.Clock.Now).TotalDays));
                var w = sim.World;
                Console.WriteLine($"{w.Clock.Now:yyyy-MM-dd}  air {Grid.SphereGrid.GlobalMean(c => w.AirT[c]) - 273.15f:F1} C  rain {Grid.SphereGrid.GlobalMean(c => w.Climate.Rain[w.Clock.Now.AddDays(-1).Month - 1][c]):F2} mm/day");
                w.Save(file + ".partial");        // so a long run can be picked up again
            }
            // Finish on 1 January and stamp it with the usual start date.
            while (sim.World.Clock.Now.Day != 1 || sim.World.Clock.Now.Month != 1 || sim.World.Clock.Now.Hour != 0) sim.Tick();
            sim.World.SetDate(new SimOptions().Start);
            sim.World.Save(file);
            File.Delete(file + ".partial");
            Console.WriteLine($"Saved {file}, {new FileInfo(file).Length / 1e6:F1} MB");
        }
    }
}
