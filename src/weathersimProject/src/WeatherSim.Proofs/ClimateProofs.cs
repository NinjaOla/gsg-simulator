using WeatherSim.Grid;
using WeatherSim.Layers;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Proofs;

/// <summary>Reads a year of the simulated climate, then repeats that year with one cause removed at a time.</summary>
public static class ClimateProofs
{
    static readonly int[] Summer = [5, 6, 7, 8], Winter = [11, 0, 1, 2], AllYear = [.. Enumerable.Range(0, 12)];

    static string StateFile()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            foreach (var p in new[] { "earth.state", "src/WeatherSim.Web/data/earth.state" })
                if (File.Exists(Path.Combine(d.FullName, p))) return Path.Combine(d.FullName, p);
        throw new FileNotFoundException("earth.state not found. Make one with: spinup 3 src/WeatherSim.Web/data/earth.state");
    }

    static World Load() { var w = new World(new SimOptions()); w.Load(StateFile()); return w; }

    /// <summary>Area average over a latitude-longitude box. land: true = land cells only, false = sea only.</summary>
    static float Box(Func<int, float> value, float s, float n, float w, float e, bool? land = null, World? world = null)
    {
        double sum = 0, area = 0;
        for (int j = RowOf(s); j <= RowOf(n); j++)
            for (int i = ColOf(w); i <= ColOf(e); i++)
            {
                int c = C(i, j);
                if (land is { } want && world!.Terrain.IsLand[c] != want) continue;
                sum += value(c) * Area[j]; area += Area[j];
            }
        return (float)(sum / area);
    }

    sealed record Region(string Name, float S, float N, float W, float E, bool SouthernSummer, bool? Land = true);
    static readonly Region[] Monsoons =
    [
        new("South Asia with its seas", 8, 22, 60, 95, false, null), new("West Africa", 7, 14, -10, 12, false), new("Northern Australia", -18, -11, 126, 142, true),
    ];

    static (float Wet, float Dry) Seasons(World w, Region r)
    {
        float rain(int[] m) => Box(c => Climate.Season(w.Climate.Rain, c, m), r.S, r.N, r.W, r.E, r.Land, w);
        return r.SouthernSummer ? (rain(Winter), rain(Summer)) : (rain(Summer), rain(Winter));
    }

    static float Rain(World w, float s, float n, float west, float e) => 365 * Box(c => Climate.Season(w.Climate.Rain, c, AllYear), s, n, west, e, true, w);

    static int MonsoonCells(World w) { ClimateLayer.FindMonsoons(w.Climate); return w.Climate.Monsoon.Count(m => m == 2); }

    static (float Coast, float Lee, float Slope, float Interior) Shadows(World w) =>
        (Rain(w, 59, 63, 5, 8), Rain(w, 59, 63, 13, 17), Rain(w, 27, 29.5f, 84, 93), Rain(w, 38, 41, 78, 90));

    public static void Baseline(Report r)
    {
        var w = Load(); var k = w.Climate;
        r.Title("One simulated year of Earth");
        float Zonal(float lat) => Box(c => Climate.Season(k.WindE, c, AllYear), lat - 3, lat + 3, -179, 179);
        r.Note($"World average: {GlobalMean(c => Climate.Season(k.AirT, c, AllYear)) - 273.15f:F1} C, {GlobalMean(c => Climate.Season(k.Rain, c, AllYear)):F1} mm of rain a day. Observed: about 14 to 15 C and 2.7 mm.");
        r.Check("Trade winds blow from the east on both sides of the equator", Zonal(15) < -1.5f && Zonal(-15) < -1.5f, $"{Zonal(15):F1} m/s at 15 N, {Zonal(-15):F1} m/s at 15 S (negative = from the east)");
        r.Check("Westerlies blow at middle latitudes", Zonal(48) > 0.5f && Zonal(-48) > 0.5f, $"{Zonal(48):+0.0;-0.0} m/s at 48 N, {Zonal(-48):+0.0;-0.0} m/s at 48 S. Observed: about 2 and 6, so they are too weak here");

        r.Title("Monsoons");
        foreach (var m in Monsoons)
        {
            var (wet, dry) = Seasons(w, m);
            r.Check($"{m.Name} has a wet summer and a dry winter", wet > 2 * dry && wet - dry > 1.5f, $"{wet:F1} mm/day in summer, {dry:F1} in winter");
        }
        var india = new Region("Indian land", 16, 27, 73, 90, false); var (iw, id) = Seasons(w, india);
        r.Note($"On Indian land alone the contrast is too weak: {iw:F1} mm/day in summer and {id:F1} in winter. Observed: roughly 7 and under 1.");
        float e0 = Box(c => k.WindE[0][c], 8, 20, 55, 72, false, w), n0 = Box(c => k.WindN[0][c], 8, 20, 55, 72, false, w);
        float e1 = Box(c => k.WindE[6][c], 8, 20, 55, 72, false, w), n1 = Box(c => k.WindN[6][c], 8, 20, 55, 72, false, w);
        r.Check("The wind over the Arabian Sea turns around", e0 * e1 + n0 * n1 < 0 && e1 > 0, $"January from the {From(e0, n0)} at {MathF.Sqrt(e0 * e0 + n0 * n0):F1} m/s, July from the {From(e1, n1)} at {MathF.Sqrt(e1 * e1 + n1 * n1):F1} m/s");
        r.Note($"{MonsoonCells(w)} cells meet both the rain test and the wind test for a monsoon.");

        r.Title("Mountains and rain");
        var s = Shadows(w);
        r.Check("The Norwegian coast is much wetter than the land behind the mountains", s.Coast > 1.7f * s.Lee, $"{s.Coast:F0} mm a year in western Norway, {s.Lee:F0} mm in Sweden at the same latitude");
        r.Check("The Himalaya and Tibet leave a desert behind them", s.Slope > 3 * s.Interior, $"{s.Slope:F0} mm a year on the southern slopes, {s.Interior:F0} mm in the Taklamakan");

        r.Title("Currents driven by the simulation's own winds");
        foreach (var (name, lat, west, east, coast) in QuickProofs.Streams)
        {
            var x = QuickProofs.CrossSection(w, lat, west, east);
            r.Check($"{name} is there", x.WestPeak > 0.05f && x.WestPeak > 2.5f * x.EastPeak, $"{x.WestPeak:F2} m/s poleward off {coast}, at most {x.EastPeak:F2} m/s in the eastern half of the basin");
        }
    }

    static string From(float e, float n) => new[] { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" }[(int)MathF.Round(((MathF.Atan2(-e, -n) * 180 / MathF.PI + 360) % 360) / 45) % 8];

    /// <summary>Each run lasts 14 months and is judged on the last 12.</summary>
    static World Rerun(string label, Action<World> change)
    {
        var sim = new Simulation(); sim.World.Load(StateFile()); change(sim.World);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int month = 0; month < 14; month++) { sim.RunDays(30.5); Console.Error.Write($"\r{label}: month {month + 1} of 14, {clock.Elapsed.TotalMinutes:F0} min "); }
        Console.Error.WriteLine();
        return sim.World;
    }

    public static void Counterfactuals(Report r, string? only)
    {
        bool Wanted(string name) => only == null || only == name;
        var earth = Load();
        var south = Monsoons[0]; var (wet, dry) = Seasons(earth, south); var shadow = Shadows(earth); int cells = MonsoonCells(earth);

        if (Wanted("seasons"))
        {
            r.Title("Same 14 months without a tilted axis");
            var upright = Rerun("No seasons", w => w.Options = w.Options with { AxialTilt = 0 });
            var (wet2, dry2) = Seasons(upright, south); int cells2 = MonsoonCells(upright);
            r.Check("The South Asian monsoon disappears", wet2 - dry2 < 0.4f * (wet - dry), $"summer minus winter rain: {wet2 - dry2:+0.0;-0.0} mm/day, against {wet - dry:+0.0;-0.0} with seasons");
            r.Check("Monsoon regions shrink worldwide", cells2 < 0.4f * cells, $"{cells2} cells, against {cells} with seasons");
        }
        if (Wanted("mountains"))
        {
            r.Title("Same 14 months with every mountain range flattened");
            var flat = Rerun("No mountains", w => { foreach (var m in w.Terrain.Ranges) m.Enabled = false; });
            var (wet3, dry3) = Seasons(flat, south); var shadow3 = Shadows(flat);
            r.Check("Norway's wet coast and dry lee side even out", shadow3.Coast / shadow3.Lee < 0.8f * shadow.Coast / shadow.Lee, $"the coast gets {shadow3.Coast / shadow3.Lee:F1} times the rain of the lee side, against {shadow.Coast / shadow.Lee:F1} with mountains");
            r.Check("Rain reaches the Taklamakan", shadow3.Interior > 1.5f * shadow.Interior, $"{shadow3.Interior:F0} mm a year, against {shadow.Interior:F0} with mountains");
            r.Note($"South Asian summer rain: {wet3:F1} mm/day, against {wet:F1} with mountains.");
        }
        if (Wanted("sinking"))
        {
            r.Title("Same 14 months without sinking water in the North Atlantic");
            r.Note("Where the water sinks is an assumption in the model. The effect below is not. The Gulf Stream itself takes years to slow down; the quick proofs cover that.");
            var shut = Rerun("No sinking", w => w.Options = w.Options with { AtlanticSinking = false });
            static float Norway(World w) => Box(c => Climate.Season(w.Climate.AirT, c, 0, 1, 11), 58, 70, 5, 17, true, w) - 273.15f;
            r.Check("Norwegian winters turn colder", Norway(shut) < Norway(earth) - 2, $"{Norway(shut):F1} C from December to February, against {Norway(earth):F1} with sinking");
        }
        if (Wanted("currents"))
        {
            r.Title("Same 14 months with ocean currents stopped");
            var still = Rerun("No currents", w => w.Options = w.Options with { OceanCurrents = false });
            float Sea(World w, float s, float n, float west, float e) => Box(c => Climate.Season(w.Climate.SeaT, c, AllYear), s, n, west, e, false, w) - 273.15f;
            foreach (var (name, s, n, west, e) in new[] { ("Gulf Stream", 33f, 41f, -74f, -55f), ("Kuroshio", 32f, 40f, 141f, 160f) })
                r.Check($"The sea along the {name} cools", Sea(still, s, n, west, e) < Sea(earth, s, n, west, e) - 0.3f, $"{Sea(still, s, n, west, e):F1} C, against {Sea(earth, s, n, west, e):F1} with currents");
            r.Check("The equatorial Pacific loses its cold tongue", Sea(still, -2, 2, -130, -95) > Sea(earth, -2, 2, -130, -95) + 0.5f, $"{Sea(still, -2, 2, -130, -95):F1} C, against {Sea(earth, -2, 2, -130, -95):F1} with currents");
        }
    }
}
