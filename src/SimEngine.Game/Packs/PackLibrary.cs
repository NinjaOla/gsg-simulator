using System.Text.Json;
using System.Text.Json.Serialization;
using SimEngine.Game.Worlds;

namespace SimEngine.Game.Packs;

/// <summary>The contents of <c>pack.json</c>. See docs/pack-structure-plan.md.</summary>
internal sealed record PackManifest(string Id, string Version, string? Name = null, string[]? Requires = null,
    bool Playable = false, string[]? Targets = null, string[]? Clear = null, PackDisable? Disable = null, int Order = 100);

internal sealed record PackDisable(string[]? Countries = null);

internal sealed record InstalledPack(string Root, PackManifest Manifest)
{
    public string Id => Manifest.Id;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true, AllowDuplicateProperties = false)]
[JsonSerializable(typeof(PackManifest))]
[JsonSerializable(typeof(UniverseSpec))]
[JsonSerializable(typeof(BodySpec))]
[JsonSerializable(typeof(CountrySpec))]
[JsonSerializable(typeof(GameRules))]
internal sealed partial class LayerJson : JsonSerializerContext;

/// <summary>Every pack on disk. A broken one is reported and does not hide the others.</summary>
internal sealed class PackLibrary
{
    public const string CoreId = "core";
    private readonly SortedDictionary<string, InstalledPack> _packs = new(StringComparer.Ordinal);
    private readonly List<(string Folder, string Error)> _broken = [];

    public IReadOnlyDictionary<string, InstalledPack> Packs => _packs;
    public IReadOnlyList<(string Folder, string Error)> Broken => _broken;

    public static PackLibrary Scan(string root)
    {
        var library = new PackLibrary();
        foreach (var folder in ContentPacks.Directories(Path.Combine(root, "packs"))
            .Concat(ContentPacks.Directories(Path.Combine(root, "mods"))))
        {
            // Incremental builds can leave empty directories for removed packs.
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) continue;
            try
            {
                var path = Path.Combine(folder, "pack.json");
                var manifest = ContentPacks.Read(path, LayerJson.Default.PackManifest);
                if (ContentPacks.Identifier(manifest.Id) != Path.GetFileName(folder) || !Version.TryParse(manifest.Version, out _))
                    throw new InvalidDataException($"{path}: the id must match the folder, and version must look like 1.0.0.");
                if (manifest is { Playable: true, Targets: not null })
                    throw new InvalidDataException($"{path}: a playable pack cannot have targets.");
                if (!library._packs.TryAdd(manifest.Id, new InstalledPack(folder, manifest)))
                    throw new InvalidDataException($"{path}: '{manifest.Id}' is already installed in {library._packs[manifest.Id].Root}.");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                library._broken.Add((folder, ex.Message));
            }
        }
        return library;
    }

    /// <summary>The packs of one game, lowest layer first: core, dependencies, the playable pack, then add-ons in order.</summary>
    public IReadOnlyList<InstalledPack> Resolve(string playable, params IEnumerable<string> addOns)
    {
        var stack = new List<InstalledPack>();
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        Include(CoreId, "every game");
        if (!Find(playable, "this game").Manifest.Playable)
            throw new InvalidDataException($"Pack '{playable}' is not playable by itself.");
        Include(playable, "this game");
        var chosen = stack.Count;
        foreach (var id in addOns)
        {
            var pack = Find(id, "this game");
            if (pack.Manifest.Targets is not { } targets)
                throw new InvalidDataException($"Pack '{id}' is not an add-on: it has no targets.");
            if (!targets.Any(t => stack.Exists(p => p.Id == t)))
                throw new InvalidDataException($"Add-on '{id}' does not fit '{playable}'. It is made for: {string.Join(", ", targets)}.");
            Include(id, "this game");
        }
        if (stack.Skip(chosen).FirstOrDefault(p => p.Manifest.Playable) is { } second)
            throw new InvalidDataException($"An add-on requires '{second.Id}', which is a game of its own.");
        return stack;

        void Include(string id, string neededBy)
        {
            var pack = Find(id, neededBy);
            if (stack.Contains(pack)) return;
            if (!visiting.Add(id)) throw new InvalidDataException($"Pack '{id}' requires itself through '{neededBy}'.");
            foreach (var dependency in pack.Manifest.Requires ?? []) Include(dependency, id);
            visiting.Remove(id);
            stack.Add(pack);
        }
    }

    private InstalledPack Find(string id, string neededBy)
    {
        if (_packs.TryGetValue(id, out var pack)) return pack;
        var error = _broken.FirstOrDefault(b => Path.GetFileName(b.Folder) == id).Error;
        throw new InvalidDataException($"Pack '{id}', needed by {neededBy}, is {(error == null ? "not installed." : $"broken: {error}")}");
    }
}
