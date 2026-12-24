using System.Diagnostics;
using WeatherSim.Compute;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Proofs;

/// <summary>Is the climate the same on a graphics card, and how much faster is it?</summary>
public static class GpuProofs
{
    static Simulation Settled()
    {
        var sim = new Simulation(); string file = Path.Combine("src/WeatherSim.Web/data", StateName);
        if (File.Exists(file)) sim.World.Load(file);
        sim.Run(1);
        return sim;
    }

    /// <summary>All layers through ILGPU's test device, so the programs for the card are checked on every machine, also without a card.</summary>
    public static void SameWeather(Report r)
    {
        r.Title("The graphics card's programs");
        Check(r, Settled(), Gpu.Test);
    }

    static bool Check(Report r, Simulation sim, string card)
    {
        var result = GpuCheck.Try(sim, card, 2, out string note);
        r.Check("Two hours give the same weather as on the CPU", result is { Gap.Small: true }, result is { } x ? $"{note}. Differences: {x.Gap}" : note);
        return result is { Gap.Small: true };
    }

    /// <summary>A copy must take exactly the path of the original, or looking ahead is worth nothing.</summary>
    public static void ForecastComesTrue(Report r)
    {
        r.Title("Looking ahead");
        var sim = Settled(); sim.World.Options = sim.World.Options with { Hurricanes = true, Quakes = true, QuakeRate = 20 };
        const int days = 4; var ahead = Forecast.Start(sim, days);
        while (sim.World.Clock.Now < ahead.From) sim.Run(1);
        ahead.Work.Wait();
        double worst = 0, warmest = 0;
        for (int d = 0; d < days; d++)
        {
            var rain = new float[Cells]; var top = new float[Cells]; Array.Fill(top, -999);
            for (int h = 0; h < 24; h++) { sim.Run(1); for (int c = 0; c < Cells; c++) { rain[c] += sim.World.Precip(c); top[c] = MathF.Max(top[c], sim.World.AirT[c] - Physics.Freezing); } }
            for (int c = 0; c < Cells; c++) { worst = Math.Max(worst, Math.Abs(rain[c] - ahead[Outlook.Rain, d, c]) / Math.Max(1, rain[c])); warmest = Math.Max(warmest, Math.Abs(top[c] - ahead[Outlook.Warmest, d, c])); }
        }
        r.Check("What a forecast says is what happens", worst < 0.002 && warmest < 0.04, $"over {days} days and all cells, daily rain off by at most {worst * 100:F2}%, the day's highest temperature by {warmest:F3} C (rounding in what it writes down)");
        r.Check("Quakes included", ahead.Quakes.Count > 0 && ahead.Quakes.All(q => sim.World.Quakes.Any(p => p.Lat == q.Lat && p.Lon == q.Lon && p.Hour == q.Hour)), $"{ahead.Quakes.Count} foreseen, all of them struck at that hour and place");
    }

    /// <summary>The card in this machine: correct, and how long 1 and 6 months take.</summary>
    public static void Run(Report r, string name)
    {
        r.Title("Graphics card");
        r.Note(Gpu.Summary);
        if (name == "" && !Gpu.Available) { r.Note("So only the programs themselves can be checked, on ILGPU's test device."); SameWeather(r); return; }
        var sim = Settled();
        if (!Check(r, sim, name)) return;
        double Time(bool gpu, int hours)
        {
            using var s = sim.Copy(); s.World.Options = s.World.Options with { UseGpu = gpu, GpuName = name };
            s.Run(24); var t = Stopwatch.StartNew(); s.Run(hours); return t.Elapsed.TotalSeconds / hours;
        }
        double card = Time(true, name == Gpu.Test ? 6 : 240), cpu = Time(false, Finer == 4 ? 6 : 48);
        r.Note($"{NX} x {NY} cells.            Card      CPU, {Environment.ProcessorCount} threads");
        foreach (var (text, hours) in new[] { ("One hour", 1.0), ("One day", 24), ("1 month", 730), ("6 months", 4380) }) r.Note($"{text,-22}{Span(card * hours),10}{Span(cpu * hours),12}");
        r.Check("The card is faster", card < cpu, $"{cpu / card:F1} times as fast");
        static string Span(double s) => s < 1 ? $"{s * 1000:F1} ms" : s < 120 ? $"{s:F1} s" : $"{s / 60:F1} min";
    }
}
