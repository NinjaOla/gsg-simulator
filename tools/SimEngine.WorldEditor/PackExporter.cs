using System.Text.Json;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;

namespace SimEngine.WorldEditor;

public static class PackExporter
{
    public static string Export(WorldProject project, string output, string? installedRoot = null) =>
        Export(project, output, installedRoot, null, null);

    public static string ExportWarmed(WorldProject project, string output, string scenarioId, SpinUpResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Initial == null || !project.Scenarios.Any(s => s.Id == scenarioId && s.Environment != null &&
            s.StartDate == result.Initial.Epoch)) throw new InvalidDataException("Run spin-up for the current scenario before exporting.");
        return Export(project, output, null, scenarioId, result.Initial);
    }

    private static string Export(WorldProject project, string output, string? installedRoot, string? warmed, InitialClimate? initial)
    {
        ArgumentNullException.ThrowIfNull(project);
        CheckId(project.Id);
        foreach (var scenario in project.Scenarios)
        {
            CheckId(scenario.Id);
            if (string.IsNullOrWhiteSpace(scenario.Name))
                throw new InvalidDataException($"{scenario.Id}: enter a scenario name.");
        }
        if (project.Scenarios.DistinctBy(s => s.Id, StringComparer.OrdinalIgnoreCase).Count() != project.Scenarios.Length)
            throw new InvalidDataException("Duplicate scenario ID.");
        foreach (var state in project.States)
            if (state.Shape == null || state.Shape.IsEmpty || state.Population < 0 || string.IsNullOrWhiteSpace(state.Name))
                throw new InvalidDataException($"State {state.Id}: paint land, enter a name and a nonnegative population or remove this state.");

        var destination = Path.Combine(Path.GetFullPath(output), project.Id);
        if (Directory.Exists(destination))
            throw new IOException($"Export already exists: {destination}. Move it or choose another output folder.");
        var staging = Directory.CreateDirectory(Path.Combine(output, $".world-editor-{Guid.NewGuid():N}"));
        try
        {
            var pack = Path.Combine(staging.FullName, project.Id);
            var map = Directory.CreateDirectory(Path.Combine(pack, "worlds", "globe")).FullName;
            var version = project.Scenarios.Any(s => s.Environment?.Planet != null) ? "2.0.0" : "1.0.0";
            Write(pack, "pack.json", new { project.Id, version, project.Requires });
            var universe = project.Universe == null ? null : "universe.json";
            if (project.Planetary)
            {
                if (project.PhysicalLand == null || project.States.Any(s => !project.PhysicalLand.Covers(s.Shape)))
                    throw new InvalidDataException("Planetary states must lie inside physical land.");
                Write(map, "world.json", new { provinces = "states.geojson", project.RadiusKm,
                    physicalLand = "land.geojson", universe });
            }
            else Write(map, "world.json", new { provinces = "states.geojson", project.RadiusKm, universe });
            if (project.PhysicalLand is { } land)
                Write<NetTopologySuite.Geometries.Geometry>(map, "land.geojson", land);
            if (project.Universe is { } copied)
            {
                Write(map, "universe.json", copied.Universe);
                foreach (var (id, body) in copied.Bodies)
                    Write(Directory.CreateDirectory(Path.Combine(map, "bodies", id)).FullName, "body.json",
                        id == copied.Universe.Home ? body with { RadiusKm = project.RadiusKm } : body);
            }
            Write(map, "states.geojson", new
            {
                type = "FeatureCollection",
                features = project.States.OrderBy(s => s.Id).Select(s => new
                {
                    type = "Feature",
                    properties = new { province_id = s.Id, s.Name, s.Population },
                    geometry = s.Shape,
                }),
            });
            foreach (var scenario in project.Scenarios)
            {
                var path = $"scenarios/{scenario.Id}";
                var folder = Directory.CreateDirectory(Path.Combine(pack, path)).FullName;
                Write(folder, "scenario.json", new
                {
                    scenario.Id, scenario.Name, scenario.StartDate, world = $"{project.Id}:globe",
                    countries = $"{path}/countries.json",
                    environment = scenario.Environment == null ? null : $"{path}/environment.json",
                });
                Write(folder, "countries.json", new CountryFile(scenario.Countries));
                if (ClimateGrid.Resolve(project, scenario) is { } profile)
                {
                    if (scenario.Id == warmed)
                    {
                        profile = profile with { InitialClimate = initial };
                        _ = new EnvironmentModel(new EnvironmentMap(profile), scenario.StartDate, initial!.Seed);
                    }
                    if (profile.Version == 2 && project.InheritedMaterials is { } inherited)
                        profile = profile with { Materials = [.. profile.Materials.Where(m => !inherited.Contains(m.Id))] };
                    Write(folder, "environment.json", profile);
                }
            }
            foreach (var scenario in project.Scenarios)
                WorldCatalog.ValidateStagedPack(pack, scenario.Id, installedRoot);
            Directory.Move(pack, destination);
            return destination;
        }
        finally
        {
            staging.Delete(true);
        }
    }

    internal static void CheckId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new InvalidDataException("Use only letters, numbers, '-' or '_' in pack and scenario IDs.");
    }

    private static void Write<T>(string folder, string file, T value)
    {
        using var stream = File.Create(Path.Combine(folder, file));
        JsonSerializer.Serialize(stream, value, WorldProject.Json);
    }
}
