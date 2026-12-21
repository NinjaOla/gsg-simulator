using System.Globalization;
using SimEngine.Game.Weather;
using SimEngine.WorldEditor;

switch (args)
{
    case ["spin-up", var file, var scenarioId, var seed, var cycles, .. var output] when output.Length <= 1:
    {
        var project = WorldProject.Load(file);
        var scenario = project.Scenarios.Single(s => s.Id == scenarioId);
        var profile = ClimateGrid.Resolve(project, scenario) ?? throw new InvalidDataException("Scenario has no weather.");
        var result = ClimateSpinUp.Run(profile, scenario.StartDate, ulong.Parse(seed, CultureInfo.InvariantCulture),
            int.Parse(cycles, CultureInfo.InvariantCulture));
        Console.WriteLine($"settled={result.Converged} cycles={result.Cycles} days_per_cycle={result.DaysPerCycle} " +
            $"heat_MJm2={result.HeatDifferenceMJm2:F4} storage_mm={result.StorageDifferenceMm:F4} wind_m_s={result.WindDifferenceMs:F4}");
        if (!result.Converged) return 1;
        if (output.Length == 1) Console.WriteLine(PackExporter.ExportWarmed(project, output[0], scenarioId, result));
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
        Console.WriteLine(PackExporter.Export(WorldProject.Load(file), output, root.FirstOrDefault()));
        break;
    default:
        Console.Error.WriteLine("new|planetary ID RADIUS_KM COLUMNS FILE | divide FILE | fork SCENARIO ID FILE | export FILE OUTPUT [WORLDS_ROOT] | spin-up FILE SCENARIO SEED CYCLES [OUTPUT]");
        return 2;
}
return 0;
