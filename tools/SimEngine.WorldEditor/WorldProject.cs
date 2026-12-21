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

public sealed record StateShape(uint Id, string Name, long Population, Geometry? Shape);
public sealed record Nation(string Tag, string Name, uint Capital, ImmutableArray<uint> Owns);
public sealed record SurfaceOverride(uint CellId, string? MaterialId, int? ElevationM);
public sealed record Scenario(string Id, string Name, DateOnly StartDate, ImmutableArray<Nation> Countries,
    EnvironmentProfile? Environment)
{
    public bool RebuildGrid { get; init; }
    [JsonIgnore] internal int GridRevision { get; init; }
    public ImmutableArray<SurfaceOverride> Overrides { get; init; } = [];
}

public sealed partial record WorldProject(int Version, string Id, int RadiusKm, uint NextId,
    ImmutableArray<StateShape> States, ImmutableArray<Scenario> Scenarios)
{
    public string? Source { get; init; }
    public string[] Requires { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? InheritedMaterials { get; init; }
    public JsonElement? Space { get; init; }
    public bool RebuildGrid { get; init; }
    public Geometry? PhysicalLand { get; init; }
    [JsonIgnore] public bool Planetary => Scenarios[0].Environment?.Version == 2;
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
                ClimateGrid.Create(id, columns, planetary: true))]) { RebuildGrid = true };

    public static WorldProject Fork(string source, string id)
    {
        var asset = WorldCatalog.Find(source) ?? throw new InvalidDataException($"Unknown scenario: {source}");
        using var stream = File.OpenRead(WorldCatalog.ResolvePath(asset));
        using var features = JsonDocument.Parse(stream);
        var reader = new GeoJsonReader();
        var states = features.RootElement.GetProperty("features").EnumerateArray().Select(f =>
        {
            var props = f.GetProperty("properties");
            var key = props.GetProperty("province_id").GetUInt32();
            var name = props.TryGetProperty("name", out var label) ? label.GetString() : null;
            var shape = reader.Read<Geometry>(f.GetProperty("geometry").GetRawText());
            return new StateShape(key, name ?? $"State {key}", props.GetProperty("population").GetInt64(), shape);
        }).OrderBy(s => s.Id).ToImmutableArray();
        var countries = Read<CountryFile>(WorldCatalog.ResolveCountriesPath(asset));
        var profile = asset.ReadEnvironment() is not { } original ? null : original with
        {
            WorldId = id,
            InitialClimate = null,
        };
        if (source == "world_admin1" && profile != null) profile = profile with { GridColumns = 192 };
        var space = SpaceMap.Load(asset);
        var last = Math.Max(states.Max(s => s.Id), space?.Bodies.Values.Max(b => b.Gateway) ?? 0);
        return new(1, id, asset.RadiusKm, checked(last + 1), states,
            [new(id, $"{asset.DisplayName} - {id}", asset.StartDate ?? Game.Seeding.GameSetup.Load().StartDate,
                countries.Countries, profile)])
        {
            Source = source,
            PhysicalLand = asset.PhysicalLandPath == null ? null : Read<Geometry>(asset.PhysicalLandPath),
            Requires = [.. asset.PackVersions.Select(p => p.Split('@')[0]).Where(p => p != "core")],
            InheritedMaterials = asset.MaterialFiles.Count == 0 ? null :
                [.. asset.MaterialFiles.SelectMany(file => EnvironmentProfile.ReadMaterials(file)).Select(m => m.Id)],
            Space = asset.SpacePath == null ? null : Read<JsonElement>(asset.SpacePath),
        };
    }

    public void Save(string path)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var output = File.Create(temp)) JsonSerializer.Serialize(output, this, Json);
            File.Move(temp, path, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public static WorldProject Load(string path)
    {
        var project = Read<WorldProject>(path);
        if (project.Version != 1 || project.Scenarios.IsDefaultOrEmpty || project.States.IsDefaultOrEmpty ||
            project.States.Any(s => s == null || s.Id == 0 || s.Shape is not (null or Polygon or MultiPolygon)) ||
            project.States.DistinctBy(s => s.Id).Count() != project.States.Length ||
            project.NextId <= project.States.Max(s => s.Id) || project.RadiusKm is < 1 or > 800_000 ||
            project.Scenarios.Any(s => s == null || s.Countries.IsDefaultOrEmpty) ||
            project.Layers.IsDefault || project.Layers.Any(s => s == null || s.Opacity is < 0 or > 100) ||
            project.Layers.DistinctBy(s => s.Layer).Count() != project.Layers.Length)
            throw new InvalidDataException($"{path}: invalid project version, states, scenario or radius.");
        foreach (var scenario in project.Scenarios)
        {
            if ((scenario.Environment?.Version == 2) != project.Planetary)
                throw new InvalidDataException($"{path}: cannot mix planetary and legacy geography.");
            if (scenario.Environment is not { } profile) continue;
            if (project.Planetary)
            {
                profile.Planet?.Validate(path);
                if (project.PhysicalLand is not (null or Polygon or MultiPolygon) || scenario.Overrides.IsDefault ||
                    profile.WorldId != scenario.Id || profile.GridColumns is not >= 3 || profile.Cells.IsDefaultOrEmpty ||
                    profile.Materials.IsDefaultOrEmpty || profile.Materials.Any(m => m == null) ||
                    profile.Crossings.IsDefault || profile.Cells.Any(c => c?.Physical == null || c.Neighbors.IsDefault))
                    throw new InvalidDataException($"{path}: invalid planetary grid or land.");
                _ = new EnvironmentMap(ClimateGrid.Resolve(project, scenario)!, path);
                continue;
            }
            if (profile.Version != 1 || profile.Normals.IsDefaultOrEmpty || profile.Normals.Any(n => n.Months.Length != 12) ||
                profile.Cells.IsDefaultOrEmpty || profile.GridColumns is { } columns &&
                (columns < 3 || profile.Cells.Length % columns != 0))
                throw new InvalidDataException($"{path}: invalid climate grid or monthly normals.");
        }
        return project;
    }

    private static T Read<T>(string path)
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(stream, Json) ?? throw new InvalidDataException($"Empty file: {path}");
    }

    public WorldProject AddState(string name, long population) => this with
    {
        NextId = checked(NextId + 1),
        States = States.Add(new(NextId, name, population, null)),
    };

    public WorldProject SetScenario(int index, Scenario scenario) =>
        this with { Scenarios = Scenarios.SetItem(index, scenario) };

    public WorldProject ReplaceGrid(int index, int columns)
    {
        var current = Scenarios[index];
        foreach (var layer in EditLayer.Grid(current)) WorldEdits.Require(this, layer, "replace grid");
        if (Planetary && (!current.Overrides.IsEmpty || !current.Environment!.Crossings.IsEmpty ||
            current.Environment.Stations.Length > 0))
            throw new InvalidDataException("Reset surface overrides, crossings and report cells before replacing the grid.");
        var profile = columns == 0 && !Planetary ? null : ClimateGrid.Create(current.Id, columns, Planetary);
        if (profile != null && current.Environment is { Version: 2 } existing)
            profile = profile with { Planet = existing.Planet, Materials = existing.Materials };
        if (profile != null && Space is { } space)
            profile = profile with
            {
                DisabledProvinces = [.. space.GetProperty("bodies").EnumerateArray()
                    .Where(b => b.GetProperty("id").GetString() != "earth").Select(b => b.GetProperty("gateway").GetUInt32())],
            };
        return SetScenario(index, current with
        {
            Environment = profile, RebuildGrid = true, GridRevision = current.GridRevision + 1,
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
            return new GeoJsonReader().Read<Geometry>(doc.RootElement.GetRawText());
        }

        public override void Write(Utf8JsonWriter writer, Geometry value, JsonSerializerOptions options) =>
            writer.WriteRawValue(new GeoJsonWriter().Write(value));
    }
}

internal sealed record CountryFile(ImmutableArray<Nation> Countries);
