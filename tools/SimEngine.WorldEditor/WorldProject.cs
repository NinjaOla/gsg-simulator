using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Utilities;
using NetTopologySuite.IO;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.State;

namespace SimEngine.WorldEditor;

public sealed record StateShape(uint Id, string Name, long Population, Geometry? Shape)
{
    /// <summary>Not used any more. Older project files still name it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
#pragma warning disable CA1822 // read from files, never kept
    public string? Key { get => null; init { } }
#pragma warning restore CA1822
}
public sealed record Nation(string Tag, string Name, uint Capital, ImmutableArray<uint> Owns,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? TreasuryE2 = null);
public sealed record Scenario(string Id, string Name, DateOnly StartDate, ImmutableArray<Nation> Countries,
    EnvironmentProfile? Environment)
{
    /// <summary>What pushes the regional weather away from its averages, such as monsoons. By name, and never changed in place.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OrderedDictionary<string, WeatherLayer>? WeatherLayers { get; init; }
    public bool RebuildGrid { get; init; }
    [JsonIgnore] internal int GridRevision { get; init; }
    /// <summary>Always empty. Older project files still name it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
#pragma warning disable CA1822 // read from files, never kept
    public ImmutableArray<JsonElement> Overrides { get => default; init { } }
#pragma warning restore CA1822
}

public sealed partial record WorldProject(int Version, string Id, int RadiusKm, uint NextId,
    ImmutableArray<StateShape> States, ImmutableArray<Scenario> Scenarios)
{
    public string? Source { get; init; }
    public string[] Requires { get; init; } = [];
    /// <summary>The ground and values of a planet with simulated weather. Null for a world that only has averages.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlanetSpec? Planet { get; init; }
    /// <summary>Not used any more. Older project files still name it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
#pragma warning disable CA1822 // read from files, never kept
    public string[]? InheritedMaterials { get => null; init { } }
#pragma warning restore CA1822
    public UniverseFiles? Universe { get; init; }
    /// <summary>Only in projects saved before <see cref="Universe"/>: an unedited copy of the source's bodies and lanes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Space { get; init; }
    public bool RebuildGrid { get; init; }
    public Geometry? PhysicalLand { get; init; }
    /// <summary>Whether the weather can be simulated.</summary>
    [JsonIgnore] public bool Simulated => Planet != null;
    /// <summary>Whether all weather is simulated because there are no averages. The land then has its own shape, <see cref="PhysicalLand"/>.</summary>
    [JsonIgnore] public bool Planetary => Planet != null && Scenarios.All(s => s.Environment == null || s.Environment.Normals.IsDefaultOrEmpty);
    public ImmutableArray<LayerSetting> Layers { get; init; } = [];

    public LayerSetting Display(EditLayer layer) => Layers.FirstOrDefault(s => s.Layer == layer) ?? new(layer);

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        AllowOutOfOrderMetadataProperties = true,
        Converters = { new ShapeConverter(), new JsonStringEnumConverter<ThermalSurface>(JsonNamingPolicy.CamelCase, false) },
    };

    public static WorldProject Create(string id, int radiusKm = SimulationState.DefaultRadiusKm, int columns = 72) =>
        new(1, id, radiusKm, 2, [new(1, "Island", 100_000, null)],
            [new(id, id, new DateOnly(2000, 1, 1), [new("ALP", "Alpha", 1, [1])],
                columns == 0 ? null : ClimateGrid.Create(id, columns))]) { RebuildGrid = true };

    public static WorldProject CreatePlanetary(string id, int radiusKm = SimulationState.DefaultRadiusKm, int columns = 24) =>
        new(1, id, radiusKm, 2, [new(1, "Island", 100_000, null)],
            [new(id, id, new DateOnly(2023, 12, 31), [new("ALP", "Alpha", 1, [1])],
                ClimateGrid.Create(id, columns, planetary: true))]) { RebuildGrid = true, Planet = new() };

    public static WorldProject Fork(string source, string id) =>
        Fork(WorldCatalog.Browse().FirstOrDefault(a => a.WorldId == source)
            ?? throw new InvalidDataException($"Unknown scenario: {source}"), id);

    public static WorldProject Fork(WorldAssetInfo asset, string id)
    {
        ArgumentNullException.ThrowIfNull(asset);
        PackExporter.CheckId(id);
        var source = asset.WorldId;
        if (id.Equals(source, StringComparison.OrdinalIgnoreCase) || asset.PackVersions.Any(p =>
            p.Split('@')[0].Equals(id, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"Choose a new ID for the copy of {source}.");
        var states = ReadStates(asset);
        var countries = asset.Countries.Select(c => new Nation(c.Tag, c.DisplayName, c.CapitalProvinceId.Value,
            [.. c.OwnedProvinceIds.Select(p => p.Value)], c.TreasuryE2)).ToImmutableArray();
        var profile = asset.ReadUnplacedEnvironment() is not { } original ? null : original with
        {
            WorldId = id,
        };
        var last = states.Max(s => s.Id);
        // Add-ons target the original and cannot be required by a new ID.
        var project = new WorldProject(1, id, asset.RadiusKm, checked(last + 1), states,
            [new(id, $"{asset.DisplayName} - {id}", asset.StartDate,
                countries, profile) { WeatherLayers = asset.WeatherLayers.Count == 0 || profile == null || asset.OnlySimulatedWeather ? null : asset.WeatherLayers }])
        {
            Source = source,
            PhysicalLand = asset.PhysicalLandPath == null ? null : Read<Geometry>(asset.PhysicalLandPath),
            Requires = [.. asset.PackVersions.Select(p => p.Split('@')[0]).Where(p => p != "core" && !asset.AddOns.Contains(p))],
            Universe = Copy(asset.UniverseFiles),
        };
        if (asset.SimulatedWeather is { } weather && profile != null)
            project = project with
            {
                Planet = PlanetImport.Read(project, weather, asset.UniverseFiles.Bodies[asset.UniverseFiles.Universe.Home].YearDays, asset.OnlySimulatedWeather),
            };
        return Validate(project, source);
    }

    /// <summary>The bodies without their files: the project has its own map and climate, which no longer fit the marine borders or simulated weather.</summary>
    private static UniverseFiles Copy(UniverseFiles files) => files with
    {
        Bodies = new(files.Bodies.ToDictionary(b => b.Key,
            b => new BodySpec(b.Value.Name, b.Value.RadiusKm, b.Value.Gateway, b.Value.Look)), StringComparer.Ordinal),
    };

    private static ImmutableArray<StateShape> ReadStates(WorldAssetInfo asset)
    {
        var path = asset.MapPath;
        using var stream = File.OpenRead(path);
        using var features = JsonDocument.Parse(stream);
        var reader = new GeoJsonReader();
        try
        {
            var states = features.RootElement.GetProperty("features").EnumerateArray().Select(f =>
            {
                var props = f.GetProperty("properties");
                var key = props.GetProperty("province_id").GetUInt32();
                var name = props.TryGetProperty("name", out var label) ? label.GetString() : null;
                var shape = reader.Read<Geometry>(f.GetProperty("geometry").GetRawText());
                return new StateShape(key, name ?? $"State {key}", asset.PopulationOf(key), shape);
            }).OrderBy(s => s.Id).ToImmutableArray();
            if (states.IsEmpty) throw new InvalidDataException($"{path}: no states to copy.");
            return states;
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or Newtonsoft.Json.JsonException)
        {
            throw new InvalidDataException($"{path}: invalid state data: {ex.Message}", ex);
        }
    }

    public static IReadOnlyList<FileSystemInfo> Browse(DirectoryInfo directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        var entries = directory.EnumerateFileSystemInfos()
            .Where(item => item is DirectoryInfo || item.Name.EndsWith(".world.json", StringComparison.OrdinalIgnoreCase) ||
                IsAutosave(item.Name))
            .OrderBy(item => item is DirectoryInfo).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (directory.Parent is { } parent) entries.Insert(0, parent);
        return entries;
    }

    public static void DeleteProject(string path, string openProject)
    {
        var target = Path.GetFullPath(path);
        if (!target.EndsWith(".world.json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Only saved world projects can be deleted.");
        if (target.Equals(Path.GetFullPath(openProject), OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("Open another project before deleting this one.");
        _ = Load(target);
        File.Move(target, target + ".deleted", overwrite: false);
    }

    public static bool IsAutosave(string path) => path.EndsWith(".world.json.autosave", StringComparison.OrdinalIgnoreCase);

    public static void DeleteAutosave(string path, string openProject)
    {
        var target = Path.GetFullPath(path);
        if (!IsAutosave(target)) throw new InvalidDataException("Select a world project backup.");
        if (target.Equals(Path.GetFullPath(openProject), OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("Use Save as or open another project before deleting this backup.");
        var deleted = target + ".deleted";
        for (var i = 2; Path.Exists(deleted); i++) deleted = $"{target}.{i}.deleted";
        File.Move(target, deleted, overwrite: false);
    }

    public void Save(string path) => Save(path, overwrite: true);

    /// <summary>Also copies the starting weather that was made for the project at <paramref name="from"/>.</summary>
    public void SaveCopy(string path, string from)
    {
        SaveCopy(path);
        if (Simulated && StartingWeatherFile.PathFor(this, from) is var old && File.Exists(old))
            File.Copy(old, StartingWeatherFile.PathFor(this, path), overwrite: true);
    }

    public void SaveCopy(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (Path.Exists(path + ".autosave")) throw new IOException($"Backup already exists for {path}.");
        Save(path, overwrite: false);
    }

    private void Save(string path, bool overwrite)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var output = File.Create(temp)) JsonSerializer.Serialize(output, this, Json);
            File.Move(temp, path, overwrite);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public static WorldProject Load(string path)
    {
        var project = Read<WorldProject>(path);
        // Projects from before packs replaced scenarios and worlds.
        project = project with
        {
            Source = project.Source == "world_admin1" ? "earth" : project.Source,
            Requires = [.. project.Requires.Select(id => id == "test-worlds" ? "grid4" : id).Distinct()],
        };
        if (project.Space is { ValueKind: not JsonValueKind.Null })
        {
            var source = WorldCatalog.Browse().FirstOrDefault(a => a.WorldId == project.Source)
                ?? throw new InvalidDataException($"{path}: the bodies of its source '{project.Source}' are not installed.");
            // The climate used to list the provinces of the other bodies.
            project = project with
            {
                Universe = Copy(source.UniverseFiles),
                Scenarios = [.. project.Scenarios.Select(s => s.Environment is not { } old ? s :
                    s with { Environment = old with { DisabledProvinces = [] } })],
            };
        }
        return Validate(project with { Space = null }, path);
    }

    private static WorldProject Validate(WorldProject project, string path)
    {
        if (!project.States.IsDefault && project.States.Where(s => s != null).GroupBy(s => s.Id).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new InvalidDataException($"{path}: state ID {twice.Key} is used by {string.Join(" and ", twice.Select(s => s.Name))}.");
        if (project.Version != 1 || project.Scenarios.IsDefaultOrEmpty || project.States.IsDefaultOrEmpty ||
            project.States.Any(s => s == null || s.Id == 0 || s.Shape is not (null or Polygon or MultiPolygon)) ||
            project.NextId <= project.States.Max(s => s.Id) || project.RadiusKm is < 1 or > 800_000 ||
            project.Scenarios.Any(s => s == null || string.IsNullOrWhiteSpace(s.Id) || s.Countries.IsDefaultOrEmpty ||
                s.Countries.Any(n => n == null || n.Owns.IsDefault) ||
                s.Countries.SelectMany(n => n.Owns).Count() != s.Countries.SelectMany(n => n.Owns).Distinct().Count() ||
                s.Environment != null && s.Environment.WorldId != s.Id) ||
            project.Scenarios.DistinctBy(s => s.Id, StringComparer.OrdinalIgnoreCase).Count() != project.Scenarios.Length ||
            project.Layers.IsDefault || project.Layers.Any(s => s == null || s.Opacity is < 0 or > 100) ||
            project.Layers.DistinctBy(s => s.Layer).Count() != project.Layers.Length)
            throw new InvalidDataException($"{path}: invalid project version, states, scenario or radius.");
        if (project.States.Max(s => s.Id) >= SimEngine.Game.Worlds.Universe.ProvincesPerBody)
            throw new InvalidDataException($"{path}: state IDs must be below {SimEngine.Game.Worlds.Universe.ProvincesPerBody}.");
        foreach (var scenario in project.Scenarios)
        {
            if (scenario.Environment is not { } profile)
            {
                if (project.Simulated) throw new InvalidDataException($"{path}: {scenario.Id} has no grid. Simulated weather needs one.");
                continue;
            }
            if (project.Simulated)
            {
                if (project.PhysicalLand is not (null or Polygon or MultiPolygon) || profile.Version != 1 ||
                    profile.GridColumns is not >= 4 || profile.Cells.IsDefaultOrEmpty || profile.Cells.Length % profile.GridColumns != 0 ||
                    profile.Cells.Any(c => c == null || c.Neighbors.IsDefault || c.Normal != null && project.Planetary) ||
                    !EditChanges.SameLayout(profile, project.Scenarios[0].Environment!))
                    throw new InvalidDataException($"{path}: invalid grid or land. All scenarios of a planet need the same grid.");
                project.Planet!.Validate(path, profile, project.RadiusKm);
                if (project.Planetary) continue;
            }
            if (profile.Version != 1 || profile.Normals.IsDefaultOrEmpty || profile.Normals.Any(n => n == null || n.Months.Length != 12) ||
                profile.Cells.IsDefaultOrEmpty || profile.Cells.Any(c => c == null) || profile.GridColumns is { } columns &&
                (columns < 3 || profile.Cells.Length % columns != 0))
                throw new InvalidDataException($"{path}: invalid climate grid or monthly normals.");
            var normals = profile.Normals.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
            if (normals.Count != profile.Normals.Length || profile.GridColumns != null &&
                profile.Cells.Any(c => c.Normal == null || !normals.Contains(c.Normal)))
                throw new InvalidDataException($"{path}: duplicate or missing climate preset.");
            CheckRegional(path, profile, scenario.WeatherLayers);
        }
        return project;
    }

    private static T Read<T>(string path)
    {
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream);
        if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("scenarios", out var scenarios) && scenarios.ValueKind == JsonValueKind.Array &&
            scenarios.EnumerateArray().Any(s => s.ValueKind == JsonValueKind.Object && s.TryGetProperty("environment", out var grid) && grid.ValueKind == JsonValueKind.Object && EnvironmentProfile.IsOld(grid)))
            throw new InvalidDataException($"{path}: {EnvironmentProfile.OldModel}");
        return document.Deserialize<T>(Json) ?? throw new InvalidDataException($"Empty file: {path}");
    }

    public WorldProject AddState(string name, long population) => this with
    {
        NextId = checked(NextId + 1),
        States = States.Add(new(NextId, name, population, null)),
    };

    public WorldProject SetScenario(int index, Scenario scenario) =>
        this with { Scenarios = Scenarios.SetItem(index, scenario) };

    public WorldProject CloneScenario(int index, string id)
    {
        PackExporter.CheckId(id);
        if (Scenarios.Any(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Choose a unique scenario ID.");
        var source = Scenarios[index];
        var clone = source with
        {
            Id = id, Name = id,
            Environment = source.Environment is { } profile ? profile with { WorldId = id } : null,
        };
        return this with { Scenarios = Scenarios.Add(clone) };
    }

    public WorldProject DeleteScenario(int index)
    {
        if (Scenarios.Length <= 1) throw new InvalidDataException("A project must keep at least one scenario.");
        var id = Scenarios[index].Id;
        return this with
        {
            Scenarios = Scenarios.RemoveAt(index),
            Layers = Layers.RemoveAll(setting => setting.Layer.Scenario == id),
        };
    }

    public WorldProject ReplaceGrid(int index, int columns)
    {
        var current = Scenarios[index];
        foreach (var layer in EditLayer.Grid(current)) WorldEdits.Require(this, layer, "replace grid");
        if (Planet is { } planet)
        {
            if (!planet.Cells.IsEmpty) throw new InvalidDataException("Reset the painted heights and ground before replacing the grid.");
            if (columns == 0) throw new InvalidDataException("Simulated weather needs a grid.");
            // The ground is the same in all scenarios, so they share the grid too.
            return this with
            {
                Scenarios = [.. Scenarios.Select(s => s with
                {
                    Environment = ClimateGrid.Create(s.Id, columns, Planetary), RebuildGrid = true, GridRevision = s.GridRevision + 1,
                })],
            };
        }
        var profile = columns == 0 ? null : ClimateGrid.Create(current.Id, columns);
        return SetScenario(index, current with
        {
            Environment = profile, WeatherLayers = profile == null ? null : current.WeatherLayers, RebuildGrid = true, GridRevision = current.GridRevision + 1,
        });
    }

    public WorldProject Assign(int scenario, uint state, int country, bool capital)
    {
        var current = Scenarios[scenario];
        WorldEdits.Require(this, new(LayerKind.Ownership, current.Id), "assign state");
        var nations = current.Countries.Select((n, i) => n with
        {
            Owns = i == country ? [.. n.Owns.Append(state).Distinct().Order()] : n.Owns.Remove(state),
            Capital = i == country && (capital || n.Capital == 0) ? state : n.Capital,
        }).ToImmutableArray();
        return SetScenario(scenario, current with { Countries = nations });
    }

    public WorldProject Paint(Geometry stroke, uint? stateId, bool landOnly = false, bool unassigned = false)
    {
        ArgumentNullException.ThrowIfNull(stroke);
        var mask = PhysicalLand;
        if (Planetary)
        {
            if (landOnly)
            {
                if (mask == null || PolygonPart(mask.Intersection(stroke)) is not { } clipped)
                    throw new InvalidDataException("Paint inside physical land.");
                stroke = clipped;
            }
            else
            {
                WorldEdits.Require(this, new(LayerKind.Land), "paint land");
                mask = stateId != null || unassigned ? mask?.Union(stroke) ?? stroke :
                    mask == null ? null : PolygonPart(mask.Difference(stroke));
                if (unassigned) return this with { PhysicalLand = mask, RebuildGrid = true };
            }
        }
        WorldEdits.CheckGeography(this, !landOnly);
        var states = States.ToBuilder();
        var target = -1;
        for (var i = 0; i < states.Count; i++)
            if (states[i].Id == stateId) target = i;
        if (stateId != null && target < 0) throw new ArgumentException("Select a state.", nameof(stateId));
        Geometry? area = landOnly && !Planetary ? null : stroke;
        for (var i = 0; i < states.Count; i++)
        {
            if (i == target || states[i].Shape is not { } shape || !shape.EnvelopeInternal.Intersects(stroke.EnvelopeInternal)) continue;
            if (!shape.IsValid) shape = GeometryFixer.Fix(shape);
            if (!shape.Intersects(stroke)) continue;
            if (landOnly && !Planetary && PolygonPart(shape.Intersection(stroke)) is { } piece)
                area = area == null ? piece : area.Union(piece);
            states[i] = states[i] with { Shape = PolygonPart(shape.Difference(stroke)) };
        }
        if (target >= 0 && area != null)
        {
            var current = states[target];
            var old = current.Shape;
            if (old is { IsValid: false }) old = GeometryFixer.Fix(old);
            states[target] = current with { Shape = old == null ? area : old.Union(area) };
        }
        return this with { States = states.MoveToImmutable(), PhysicalLand = mask, RebuildGrid = true };
    }

    private static Geometry? PolygonPart(Geometry shape)
    {
        if (shape.IsEmpty || shape.Area == 0) return null;
        if (shape is Polygon or MultiPolygon) return shape;
        return shape.Factory.BuildGeometry(PolygonExtracter.GetPolygons(shape).Cast<Geometry>().ToList());
    }

    private sealed class ShapeConverter : JsonConverter<Geometry>
    {
        public override Geometry Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            try
            {
                return new GeoJsonReader().Read<Geometry>(doc.RootElement.GetRawText());
            }
            catch (Newtonsoft.Json.JsonException ex)
            {
                throw new JsonException($"Invalid project geometry: {ex.Message}", ex);
            }
        }

        public override void Write(Utf8JsonWriter writer, Geometry value, JsonSerializerOptions options) =>
            writer.WriteRawValue(new GeoJsonWriter().Write(value));
    }
}
