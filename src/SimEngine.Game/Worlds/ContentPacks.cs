using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace SimEngine.Game.Worlds;

internal sealed record PackSpec(string Id, string Version, string[]? Requires = null, string[]? Targets = null);
internal sealed record MapSpec(string Provinces, string? Universe = null, string? Environment = null, string? Marine = null,
    int RadiusKm = State.SimulationState.DefaultRadiusKm, string? PhysicalLand = null);
internal sealed record ScenarioSpec(string Id, string Name, string World, string Countries,
    string[]? Requires = null, string? Environment = null, DateOnly? StartDate = null, int Order = 100);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true, AllowDuplicateProperties = false)]
[JsonSerializable(typeof(PackSpec))]
[JsonSerializable(typeof(MapSpec))]
[JsonSerializable(typeof(ScenarioSpec))]
[JsonSerializable(typeof(UniverseSpec))]
[JsonSerializable(typeof(BodySpec))]
[JsonSerializable(typeof(string[]))]
internal sealed partial class PackJson : JsonSerializerContext;

internal static class ContentPacks
{
    private sealed record Pack(string Root, PackSpec Spec);

    public static IReadOnlyList<WorldAssetInfo> Discover(string root, string? stagedPack = null)
    {
        var packs = new Dictionary<string, Pack>(StringComparer.Ordinal);
        var enabled = Path.Combine(root, "mods", "enabled.json");
        var mods = File.Exists(enabled) ? Read(enabled, PackJson.Default.StringArray) : [];
        var stagedId = Path.GetFileName(stagedPack);
        if (stagedId != null && !mods.Contains(stagedId)) mods = [.. mods, stagedId];
        var folders = Directories(Path.Combine(root, "packs"))
            .Concat(mods.Select(id => id == stagedId ? stagedPack! : Path.Combine(root, "mods", Identifier(id))));
        foreach (var folder in folders)
        {
            var spec = Read(Path.Combine(folder, "pack.json"), PackJson.Default.PackSpec);
            if (Identifier(spec.Id) != Path.GetFileName(folder) || !Version.TryParse(spec.Version, out _)
                || !packs.TryAdd(spec.Id, new Pack(folder, spec)))
                throw new InvalidDataException($"{folder}: duplicate pack, mismatched id or invalid version.");
        }

        var scenarios = new Dictionary<string, (int Order, WorldAssetInfo Asset)>(StringComparer.Ordinal);
        foreach (var pack in packs.Values)
        foreach (var folder in Directories(Path.Combine(pack.Root, "scenarios")))
        {
            var path = Path.Combine(folder, "scenario.json");
            // Incremental builds can leave empty directories for removed scenarios.
            if (!File.Exists(path) && !Directory.EnumerateFileSystemEntries(folder).Any()) continue;
            var spec = Read(path, PackJson.Default.ScenarioSpec);
            if (!scenarios.TryAdd(Identifier(spec.Id), (spec.Order, Resolve(pack, path, spec, packs, mods))))
                throw new InvalidDataException($"{path}: duplicate scenario '{spec.Id}'.");
        }

        if (scenarios.Count == 0) throw new InvalidDataException($"No scenarios in {root}.");
        return scenarios.Values.OrderBy(x => x.Order).ThenBy(x => x.Asset.WorldId, StringComparer.Ordinal)
            .Select(x => x.Asset).ToArray();
    }

    private static WorldAssetInfo Resolve(Pack owner, string path, ScenarioSpec scenario,
        Dictionary<string, Pack> packs, string[] mods)
    {
        var active = new List<Pack>();
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var events = new List<string>();
        var folder = Path.GetDirectoryName(path)!;
        Include("core");
        foreach (var id in scenario.Requires ?? []) Include(id);
        Include(owner.Spec.Id);
        AddEvents(folder);

        var reference = scenario.World.Split(':');
        if (reference.Length != 2 || active.Find(p => p.Spec.Id == reference[0]) is not { } source)
            throw new InvalidDataException($"{path}: unknown world or undeclared dependency '{scenario.World}'.");
        var mapRoot = Path.Combine(source.Root, "worlds", Identifier(reference[1]));
        var mapPath = Path.Combine(mapRoot, "world.json");
        var map = Read(mapPath, PackJson.Default.MapSpec);
        if (map.RadiusKm is < 1 or > 800_000)
            throw new InvalidDataException($"{mapPath}: radiusKm must be 1..800000 to fit surface areas in square metres.");
        foreach (var id in mods)
            if (packs[id].Spec.Targets?.Contains(scenario.Id) == true) Include(id);

        return new WorldAssetInfo(scenario.Id, scenario.Name, Asset(mapRoot, map.Provinces), Asset(owner.Root, scenario.Countries))
        {
            RadiusKm = map.RadiusKm,
            PhysicalLandPath = map.PhysicalLand == null ? null : Asset(mapRoot, map.PhysicalLand),
            MaterialFiles = active.Select(p => Path.Combine(p.Root, "materials.json")).Where(File.Exists).ToArray(),
            UniversePath = map.Universe is null ? null : Asset(mapRoot, map.Universe),
            MarinePath = map.Marine is null ? null : Asset(mapRoot, map.Marine),
            EnvironmentPath = scenario.Environment is not null ? Asset(owner.Root, scenario.Environment)
                : map.Environment is null ? null : Asset(mapRoot, map.Environment),
            StartDate = scenario.StartDate,
            EventFiles = events.ToArray(),
            PackVersions = active.Select(p => $"{p.Spec.Id}@{p.Spec.Version}").ToArray(),
            TargetedPacks = active.Where(p => p.Spec.Targets != null).Select(p => p.Spec.Id).ToArray(),
            ManifestFiles = [path, mapPath, .. active.Select(p => Path.Combine(p.Root, "pack.json"))],
            LocalizationRoots = active.Select(p => Path.Combine(p.Root, "localization")).Where(Directory.Exists).ToArray(),
            DefaultsPath = Asset(packs["core"].Root, "setup/defaults.json"),
        };

        void Include(string id)
        {
            if (!packs.TryGetValue(Identifier(id), out var pack) || pack.Spec.Targets?.Contains(scenario.Id) == false)
                throw new InvalidDataException($"{path}: missing or incompatible pack '{id}'.");
            if (active.Contains(pack)) return;
            if (!visiting.Add(id)) throw new InvalidDataException($"{path}: cyclic dependency on '{id}'.");
            foreach (var dependency in pack.Spec.Requires ?? []) Include(dependency);
            visiting.Remove(id);
            active.Add(pack);
            AddEvents(pack.Root);
        }

        void AddEvents(string directory)
        {
            var dir = Path.Combine(directory, "events");
            if (Directory.Exists(dir)) events.AddRange(Directory.EnumerateFiles(dir, "*.json").Order(StringComparer.Ordinal));
        }
    }

    internal static IEnumerable<string> Directories(string path) => Directory.Exists(path)
        ? Directory.EnumerateDirectories(path).Order(StringComparer.Ordinal) : [];

    internal static string Identifier(string id) => !string.IsNullOrEmpty(id)
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
        ? id : throw new InvalidDataException($"Invalid content id '{id}'.");

    internal static string Asset(string root, string file)
    {
        if (file.Contains('\\') || file.Contains(':') || file.Split('/').Any(s => s.Trim() is "" or "." or ".."))
            throw new InvalidDataException($"{root}: invalid relative asset path '{file}'.");
        var path = Path.GetFullPath(file.Replace('/', Path.DirectorySeparatorChar), Path.GetFullPath(root));
        return File.Exists(path) ? path : throw new InvalidDataException($"Missing asset: {path}");
    }

    internal static T Read<T>(string path, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(path), type)
                ?? throw new InvalidDataException($"{path}: expected a manifest.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path}: {ex.Message}", ex);
        }
    }
}
