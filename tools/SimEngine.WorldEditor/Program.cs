using System.Globalization;
using SimEngine.WorldEditor;

switch (args)
{
    case ["start-weather", var file, var years, .. var gpu] when gpu is [] or ["gpu"]:
    {
        var project = WorldProject.Load(file);
        var output = StartingWeatherFile.PathFor(project, file);
        using var builder = new PreviewBuilder();
        builder.Schedule(project, project.Scenarios[0], new(42, 0, true)
        {
            StartingWeather = StartingWeatherFile.Find(project, file), StartingYears = int.Parse(years, CultureInfo.InvariantCulture),
            SaveStartingWeather = output, UseGpu = gpu.Length > 0,
        });
        for (var shown = ""; builder.Busy && builder.Poll() == null; Thread.Sleep(200))
            if (builder.Progress != shown) Console.WriteLine(shown = builder.Progress);
        Console.WriteLine($"Saved {output}");
        break;
    }
    case ["planetary", var id, var radius, var columns, var file]:
        WorldProject.CreatePlanetary(id, int.Parse(radius, CultureInfo.InvariantCulture),
            int.Parse(columns, CultureInfo.InvariantCulture)).Save(file);
        break;
    case ["divide", var file]:
        Divide.Create().Save(file);
        break;
    case ["new", var id, var radius, var columns, var file]:
        WorldProject.Create(id, int.Parse(radius, CultureInfo.InvariantCulture),
            int.Parse(columns, CultureInfo.InvariantCulture)).Save(file);
        break;
    case ["fork", var source, var id, var file]:
        WorldProject.Fork(source, id).SaveCopy(file);
        break;
    case ["export", var file, var output, .. var root] when root.Length <= 1:
    {
        var project = WorldProject.Load(file);
        var start = StartingWeatherFile.Find(project, file);
        Console.WriteLine(PackExporter.Export(project, output, root.FirstOrDefault(), start));
        if (start == null && project.Simulated)
            Console.WriteLine("With regional weather only. For simulated weather too, run start-weather first.");
        break;
    }
    default:
        Console.Error.WriteLine("new|planetary ID RADIUS_KM COLUMNS FILE | divide FILE | fork SCENARIO ID FILE | export FILE OUTPUT [WORLDS_ROOT] | start-weather FILE YEARS [gpu]");
        return 2;
}
return 0;
