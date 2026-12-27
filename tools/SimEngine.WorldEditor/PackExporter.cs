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

        var packs = project.Scenarios.Select(s => s.Id).Prepend(project.Id).Distinct(StringComparer.Ordinal).ToArray();
        if (packs.Distinct(StringComparer.OrdinalIgnoreCase).Count() != packs.Length)
            throw new InvalidDataException("A scenario ID differs from the project ID only in upper and lower case.");
        output = Path.GetFullPath(output);
        foreach (var id in packs)
            if (Directory.Exists(Path.Combine(output, id)))
                throw new IOException($"Export already exists: {Path.Combine(output, id)}. Move it or choose another output folder.");
        var staging = Directory.CreateDirectory(Path.Combine(output, $".world-editor-{Guid.NewGuid():N}")).FullName;
        try
        {
            WriteMapPack(project, Path.Combine(staging, project.Id), warmed, initial);
            foreach (var scenario in project.Scenarios.Where(s => s.Id != project.Id))
                WriteScenarioPack(project, scenario, Path.Combine(staging, scenario.Id), warmed, initial);
            foreach (var scenario in project.Scenarios)
                WorldCatalog.ValidateStagedPack(Path.Combine(staging, project.Id), scenario.Id, installedRoot);
            foreach (var id in packs) Directory.Move(Path.Combine(staging, id), Path.Combine(output, id));
            return Path.Combine(output, project.Id);
        }
        finally
        {
            Directory.Delete(staging, true);
        }
    }

    private static readonly string[] MapClears = ["countries", "universe"];
    private static readonly string[] ScenarioClears = ["countries"];

    private static string Version(WorldProject project) => project.Planetary ? "2.0.0" : "1.0.0";
    private static string HomeId(WorldProject project) => project.Universe?.Universe.Home ?? "globe";

    /// <summary>The map and bodies. Playable itself if a scenario has the same ID as the project.</summary>
    private static void WriteMapPack(WorldProject project, string pack, string? warmed, InitialClimate? initial)
    {
        var own = project.Scenarios.FirstOrDefault(s => s.Id == project.Id);
        // Rules, events and materials of the packs below stay. Their map, bodies and countries do not.
        Write(pack, "pack.json", Fields(("id", project.Id), ("name", own?.Name ?? project.Id), ("version", Version(project)),
            ("requires", project.Requires.Length == 0 ? null : project.Requires), ("playable", own != null),
            ("clear", project.Requires.Length == 0 ? null : MapClears)));
        var home = HomeId(project);
        var universe = project.Universe?.Universe ?? new UniverseSpec(home, [home]);
        Write(pack, "universe.json", Fields(("home", universe.Home), ("bodies", universe.Bodies), ("lanes", universe.Lanes)));
        foreach (var (id, body) in project.Universe?.Bodies ?? [])
            if (id != home) Write(Path.Combine(pack, "bodies", id), "body.json",
                Fields(("name", body.Name), ("radiusKm", body.RadiusKm), ("look", body.Look)));

        var folder = Path.Combine(pack, "bodies", home);
        if (project.Planetary && (project.PhysicalLand == null || project.States.Any(s => !project.PhysicalLand.Covers(s.Shape))))
            throw new InvalidDataException("Planetary states must lie inside physical land.");
        if (project.PhysicalLand is { } land)
            Write<NetTopologySuite.Geometries.Geometry>(folder, "land.geojson", land);
        Write(folder, "provinces.json", new SortedDictionary<uint, object>(
            project.States.ToDictionary(s => s.Id, s => (object)new { s.Population })));
        Write(folder, "provinces.geojson", new
        {
            type = "FeatureCollection",
            features = project.States.OrderBy(s => s.Id).Select(s => new
            {
                type = "Feature",
                properties = new { province_id = s.Id, s.Name },
                geometry = s.Shape,
            }),
        });
        var climate = own != null && WriteClimate(project, own, folder, warmed, initial);
        var gateway = project.Universe?.Bodies[home].Gateway;
        Write(folder, "body.json", Fields(("name", project.Universe?.Bodies[home].Name ?? project.Id), ("radiusKm", project.RadiusKm),
            // Lanes must arrive at a state that still exists.
            ("gateway", project.States.Any(s => s.Id == gateway) ? gateway : project.States.Min(s => s.Id)),
            ("look", project.Universe?.Bodies[home].Look), ("provinces", "provinces.geojson"),
            ("physicalLand", project.PhysicalLand == null ? null : "land.geojson"), ("climate", climate ? "climate/cells.json" : null)));
        if (own != null) WriteStart(own, pack);
    }

    /// <summary>Another start on the same map: only its countries, date and climate.</summary>
    private static void WriteScenarioPack(WorldProject project, Scenario scenario, string pack, string? warmed, InitialClimate? initial)
    {
        Write(pack, "pack.json", Fields(("id", scenario.Id), ("name", scenario.Name), ("version", Version(project)),
            ("requires", new[] { project.Id }), ("playable", true), ("clear", ScenarioClears)));
        WriteStart(scenario, pack);
        var folder = Path.Combine(pack, "bodies", HomeId(project));
        if (WriteClimate(project, scenario, folder, warmed, initial))
            Write(folder, "body.json", new { climate = "climate/cells.json" });
        else if (project.Scenarios.Any(s => s.Id == project.Id && s.Environment != null))
            Write(folder, "body.json", new { climate = (string?)null });
    }

    private static void WriteStart(Scenario scenario, string pack)
    {
        Write(pack, "rules.json", new { scenario.StartDate });
        foreach (var nation in scenario.Countries)
        {
            CheckId(nation.Tag);
            Write(Path.Combine(pack, "countries"), $"{nation.Tag}.json",
                Fields(("name", nation.Name), ("capital", nation.Capital), ("treasuryE2", nation.TreasuryE2)));
        }
        Write(pack, "ownership.json", new SortedDictionary<uint, string>(
            scenario.Countries.SelectMany(n => n.Owns.Select(id => (id, n.Tag))).ToDictionary(o => o.id, o => o.Tag)));
    }

    private static bool WriteClimate(WorldProject project, Scenario scenario, string folder, string? warmed, InitialClimate? initial)
    {
        if (ClimateGrid.Resolve(project, scenario) is not { } profile) return false;
        if (scenario.Id == warmed)
        {
            profile = profile with { InitialClimate = initial };
            _ = new EnvironmentModel(new EnvironmentMap(profile), scenario.StartDate, initial!.Seed);
        }
        if (profile.Version == 2 && project.InheritedMaterials is { } inherited)
            profile = profile with { Materials = [.. profile.Materials.Where(m => !inherited.Contains(m.Id))] };
        Write(Path.Combine(folder, "climate"), "cells.json", profile);
        return true;
    }

    /// <summary>Leaves out empty fields: in a pack, null removes what a lower pack set.</summary>
    private static Dictionary<string, object> Fields(params (string Name, object? Value)[] fields) =>
        fields.Where(f => f.Value != null).ToDictionary(f => f.Name, f => f.Value!);

    internal static void CheckId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new InvalidDataException("Use only letters, numbers, '-' or '_' in pack and scenario IDs and country tags.");
    }

    private static void Write<T>(string folder, string file, T value)
    {
        Directory.CreateDirectory(folder);
        using var stream = File.Create(Path.Combine(folder, file));
        JsonSerializer.Serialize(stream, value, WorldProject.Json);
    }
}
