using System.Text.Json;
using System.Text.Json.Nodes;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;

namespace SimEngine.WorldEditor;

public static class PackExporter
{
    /// <param name="startingWeather">What <see cref="StartingWeatherFile.Find"/> returns. A planet without averages needs one. Without it, one with averages is exported with those only.</param>
    public static string Export(WorldProject project, string output, string? installedRoot = null, string? startingWeather = null)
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
        if (project.Planetary && startingWeather == null)
            throw new InvalidDataException("Games on this planet need weather to start from. Make it in Preview, and again when the land or heights change.");
        output = Path.GetFullPath(output);
        foreach (var id in packs)
            if (Directory.Exists(Path.Combine(output, id)))
                throw new IOException($"Export already exists: {Path.Combine(output, id)}. Move it or choose another output folder.");
        var staging = Directory.CreateDirectory(Path.Combine(output, $".world-editor-{Guid.NewGuid():N}")).FullName;
        try
        {
            WriteMapPack(project, Path.Combine(staging, project.Id), startingWeather);
            foreach (var scenario in project.Scenarios.Where(s => s.Id != project.Id))
                WriteScenarioPack(project, scenario, Path.Combine(staging, scenario.Id));
            foreach (var scenario in project.Scenarios)
            {
                var asset = WorldCatalog.ValidateStagedPack(Path.Combine(staging, project.Id), scenario.Id, installedRoot);
                if (startingWeather != null && project.Simulated && scenario == project.Scenarios[0] && !StartingWeather.Fits(asset.SimulatedWeather!, asset.SimulatedWeather!.Start!))
                    throw new InvalidDataException("The starting weather does not fit the terrain. Make it again in Preview.");
            }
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

    private static string Version(WorldProject project) => project.Planetary ? "3.0.0" : "1.0.0";
    private static string HomeId(WorldProject project) => project.Universe?.Universe.Home ?? "globe";

    /// <summary>The map and bodies. Playable itself if a scenario has the same ID as the project.</summary>
    private static void WriteMapPack(WorldProject project, string pack, string? startingWeather)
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
        var climate = own != null && WriteClimate(project, own, folder);
        var simulated = project.Simulated && startingWeather != null;
        if (simulated) PlanetFiles.Write(project, Path.Combine(folder, "climate", "simulated"), startingWeather);
        var gateway = project.Universe?.Bodies[home].Gateway;
        Write(folder, "body.json", Fields(("name", project.Universe?.Bodies[home].Name ?? project.Id), ("radiusKm", project.RadiusKm),
            // Lanes must arrive at a state that still exists.
            ("gateway", project.States.Any(s => s.Id == gateway) ? gateway : project.States.Min(s => s.Id)),
            ("look", project.Universe?.Bodies[home].Look), ("provinces", "provinces.geojson"),
            ("physicalLand", project.PhysicalLand == null ? null : "land.geojson"), ("climate", climate ? "climate/cells.json" : null),
            ("yearDays", project.Planet?.YearDays), ("simulatedWeather", simulated ? true : null)));
        if (own != null) WriteStart(own, pack);
    }

    /// <summary>Another start on the same map: only its countries, date and climate.</summary>
    private static void WriteScenarioPack(WorldProject project, Scenario scenario, string pack)
    {
        Write(pack, "pack.json", Fields(("id", scenario.Id), ("name", scenario.Name), ("version", Version(project)),
            ("requires", new[] { project.Id }), ("playable", true), ("clear", ScenarioClears)));
        WriteStart(scenario, pack);
        var folder = Path.Combine(pack, "bodies", HomeId(project));
        if (WriteClimate(project, scenario, folder, project.Scenarios.FirstOrDefault(s => s.Id == project.Id)))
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

    /// <param name="below">The scenario of the pack below, whose zones and layers would otherwise stay.</param>
    private static bool WriteClimate(WorldProject project, Scenario scenario, string folder, Scenario? below = null)
    {
        if (ClimateGrid.Resolve(project, scenario) is not { } profile) return false;
        var regional = Path.Combine(folder, "climate", "regional");
        if (!project.Planetary && Changes(scenario.WeatherLayers, below?.WeatherLayers) is { Count: > 0 } layers) Write(regional, "layers.json", layers);
        if (project.Simulated && !project.Planetary)
        {
            // On top of another pack the order of overlapping areas could change, so they are placed here.
            if (below != null) profile = profile.WithRegional(null, project.RadiusKm);
            // Averages in files of their own tell the game that this planet has both kinds of weather.
            var used = profile.Cells.Select(c => c.Normal).ToHashSet();
            Write(regional, "normals.json", profile.Normals.Where(n => used.Contains(n.Id))
                .ToDictionary(n => n.Id, n => n.Months.Select(m => new[] { m.TemperatureC10 / 10m, m.PrecipitationMm10 / 10m })));
            if (Changes(profile.ClimateZones, below?.Environment?.ClimateZones) is { Count: > 0 } zones) Write(regional, "climateZones.json", zones);
            profile = profile with { Normals = [], ClimateZones = null };
        }
        Write(Path.Combine(folder, "climate"), "cells.json", profile);
        return true;
    }

    /// <summary>What a pack must say to get these records on top of those of a pack below: only what differs, and null for what is gone.</summary>
    private static JsonObject Changes<T>(OrderedDictionary<string, T>? records, OrderedDictionary<string, T>? below)
    {
        return Difference(Compact(records), Compact(below));

        static JsonObject Compact(OrderedDictionary<string, T>? from)
        {
            var json = JsonSerializer.SerializeToNode(from ?? [], WorldProject.Json)!.AsObject();
            foreach (var (_, record) in json) Drop(record!.AsObject());
            return json;
        }

        // Empty fields and usual values say nothing. Two amounts have no usual value and must stay.
        static void Drop(JsonObject json)
        {
            foreach (var (key, value) in json.ToArray())
                if (value is JsonObject nested) Drop(nested);
                else if (value == null || value is JsonValue number && number.TryGetValue(out decimal amount) && amount == 0 && key is not ("fadePerDay" or "full")) json.Remove(key);
        }

        static JsonObject Difference(JsonObject now, JsonObject before)
        {
            var result = new JsonObject();
            foreach (var (key, _) in before)
                if (!now.ContainsKey(key)) result.Add(key, null);
            foreach (var (key, value) in now)
                if (value is JsonObject nested && before[key] is JsonObject old)
                {
                    if (Difference(nested, old) is { Count: > 0 } changes) result.Add(key, changes);
                }
                else if (!JsonNode.DeepEquals(value, before[key])) result.Add(key, value?.DeepClone());
            return result;
        }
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
