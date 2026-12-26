using System.Text.Json;
using SimEngine.Game.Packs;
using SimEngine.Game.Seeding;
using SimEngine.Game.Weather;
using SimEngine.State.Loading;
using SimEngine.State.Loading.GeoJson;

namespace SimEngine.Game.Worlds;

/// <summary>
/// A game that can be started: a playable pack with everything below it, and the add-ons that change it.
/// <see cref="WorldId"/> is the ID of the playable pack. Clients pass it in <c>SessionProtocol.Initialize</c>
/// and saves store it, so it must never change for a shipped pack.
/// </summary>
public sealed record WorldAssetInfo
{
    internal WorldAssetInfo(InstalledPack playable, IReadOnlyList<InstalledPack> stack)
    {
        Content = PackContent.Load(stack);
        Universe = new Universe(Content.Universe);
        WorldId = playable.Id;
        DisplayName = playable.Manifest.Name ?? playable.Id;
        var home = Content.Universe.Bodies[Universe.Home.Id];
        MapPath = home.Provinces!;
        PhysicalLandPath = home.PhysicalLand;
        EnvironmentPath = home.Climate;
        MarinePath = home.Marine;
        SupportsPhysicalWeather = home.PhysicalWeather;
        Countries = [.. Content.Countries.Select(c => new CountryDefinition(c.Key, c.Value.Name, new(c.Value.Capital),
            [.. Content.Owners.Where(o => o.Value == c.Key).Select(o => new Ids.ProvinceId(o.Key))]) { TreasuryE2 = c.Value.TreasuryE2 })];
        PackVersions = [.. stack.Select(p => $"{p.Id}@{p.Manifest.Version}")];
        TargetedPacks = [.. stack.Where(p => p.Manifest.Targets != null).Select(p => p.Id)];
        EventFiles = [.. stack.SelectMany(p => PackFiles.Json(Path.Combine(p.Root, "events")))];
        MaterialFiles = [.. stack.Select(p => Path.Combine(p.Root, "materials.json")).Where(File.Exists)];
        LocalizationRoots = [.. stack.Select(p => Path.Combine(p.Root, "localization")).Where(Directory.Exists)];
    }

    internal PackContent Content { get; }
    public string WorldId { get; }
    public string DisplayName { get; }
    public Universe Universe { get; }
    public UniverseFiles UniverseFiles => Content.Universe;
    public IReadOnlyList<CountryDefinition> Countries { get; }
    public DateOnly StartDate => Content.Rules.StartDate;
    public int RadiusKm => Universe.Home.RadiusKm;

    /// <summary>GeoJSON with the provinces of the home body.</summary>
    public string MapPath { get; init; }
    public string? PhysicalLandPath { get; }
    public string? EnvironmentPath { get; }
    public string? MarinePath { get; }

    /// <summary>All packs as <c>id@version</c>, lowest layer first.</summary>
    public IReadOnlyList<string> PackVersions { get; }
    public IReadOnlyList<string> TargetedPacks { get; }
    public IReadOnlyList<string> LocalizationRoots { get; }
    public IReadOnlyList<string> MaterialFiles { get; }
    internal IReadOnlyList<string> EventFiles { get; }
    internal IReadOnlyList<string> DefaultFeatures => EnvironmentPath == null ? ["movement"] : ["movement", "environment"];

    /// <summary>Whether a game here can use the physical weather simulation instead of the model in the climate file.</summary>
    public bool SupportsPhysicalWeather { get; }

    /// <summary>The features of a new game. Not part of the content hash: every client has the files for both kinds of weather.</summary>
    public IReadOnlyList<string> FeaturesFor(bool physicalWeather) =>
        !physicalWeather ? DefaultFeatures :
        SupportsPhysicalWeather ? [.. DefaultFeatures, GameFeatures.PhysicalWeather] :
        throw new ArgumentException($"{DisplayName} has no physical weather simulation.", nameof(physicalWeather));

    public EnvironmentProfile? ReadEnvironment()
    {
        if (EnvironmentPath == null) return null;
        var profile = EnvironmentProfile.Read(EnvironmentPath) with { WorldId = WorldId };
        if (profile.Version != 2 || MaterialFiles.Count == 0) return profile;
        var materials = profile.Materials.IsDefault ? [] : profile.Materials;
        foreach (var path in MaterialFiles)
        {
            materials = materials.AddRange(EnvironmentProfile.ReadMaterials(path));
            SurfaceMaterial.Validate(materials, path);
        }
        return profile with { Materials = materials };
    }

    public EnvironmentMap? LoadEnvironment()
    {
        if (ReadEnvironment() is not { } profile) return null;
        var map = new EnvironmentMap(profile, EnvironmentPath!);
        if (map.Planet is { } planet && planet.RadiusKm != RadiusKm)
            throw new InvalidDataException($"{EnvironmentPath}: planet radiusKm differs from the body's.");
        return map;
    }
}

/// <summary>
/// The games that can be started, shared by server and clients: the server loads one to simulate it, and each
/// client loads the same files locally as static data (only the content hash crosses the wire).
/// </summary>
public static class WorldCatalog
{
    private static string Root => Path.Combine(AppContext.BaseDirectory, "Worlds");
    private static readonly Lazy<Catalog> Installed = new(() => Discover(Root));

    private sealed record Catalog(IReadOnlyList<WorldAssetInfo> Games, IReadOnlyList<string> Problems);

    public static IReadOnlyList<WorldAssetInfo> All => Installed.Value.Games;

    /// <summary>Packs that were left out, each with the reason.</summary>
    public static IReadOnlyList<string> Problems => Installed.Value.Problems;

    /// <summary>Rescan installed packs without changing the running game's catalog.</summary>
    public static IReadOnlyList<WorldAssetInfo> Browse(string? installedRoot = null) => Discover(installedRoot ?? Root).Games;

    /// <summary>Finds a game by its stable id, or null if unknown.</summary>
    public static WorldAssetInfo? Find(string worldId) =>
        All.FirstOrDefault(w => string.Equals(w.WorldId, worldId, StringComparison.Ordinal));

    /// <summary>
    /// Hashes what the packs add up to, plus the files that are used as they are. Labels, looks and marine borders
    /// are left out: they do not affect the simulation.
    /// </summary>
    public static string ComputeContentHash(WorldAssetInfo asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        var content = JsonSerializer.Serialize(new
        {
            asset.Content.Rules,
            Bodies = asset.Universe.Bodies.Select(b => new { b.Id, b.Name, b.Gateway.Value, b.RadiusKm }),
            asset.UniverseFiles.Universe.Lanes,
            asset.Content.Countries,
            asset.Content.Owners,
            asset.SupportsPhysicalWeather,
        });
        return ContentHasher.ComputeFromFiles(
            [asset.MapPath, .. asset.EventFiles, .. asset.MaterialFiles,
                .. new[] { asset.PhysicalLandPath, asset.EnvironmentPath }.OfType<string>()],
            $"{GameContentDefaults.ContentVersion}:{asset.WorldId}:{string.Join(',', asset.PackVersions)}:{content}", asset.DefaultFeatures);
    }

    public static WorldLoadResult LoadWorld(WorldAssetInfo asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        using var stream = File.OpenRead(asset.MapPath);
        return asset.Universe.AddSurfaces(new GeoJsonWorldLoader().Load(stream)) with { RadiusKm = asset.RadiusKm };
    }

    /// <summary>
    /// Loads and checks a playable pack that is not installed yet. If <paramref name="folder"/> is another pack,
    /// such as the map it needs, the playable pack must be the folder next to it.
    /// </summary>
    public static WorldAssetInfo ValidateStagedPack(string folder, string worldId, string? installedRoot = null)
    {
        var root = installedRoot ?? Root;
        var full = Path.GetFullPath(folder);
        var beside = Path.Combine(Path.GetDirectoryName(full)!, worldId);
        var library = PackLibrary.Scan(root, Path.GetFileName(full) == worldId ? [full] : [full, beside]);
        var asset = Create(library, worldId, EnabledAddOns(root));
        var world = LoadWorld(asset);
        GameWorldSeeder.Seed(WorldLoaders.LoadIntoState(world), world, asset);
        if (asset.LoadEnvironment() is { } map &&
            !world.Provinces.Where(p => Universe.IsHome(p.ProvinceId)).Select(p => p.ProvinceId.Value).ToHashSet().SetEquals(map.Provinces.Keys.Concat(map.DisabledProvinces)))
            throw new InvalidDataException($"{worldId}: missing or unknown province in environment grid.");
        return asset;
    }

    private static Catalog Discover(string root)
    {
        var library = PackLibrary.Scan(root);
        var problems = library.Broken.Select(b => b.Error).ToList();
        var enabled = EnabledAddOns(root);
        problems.AddRange(enabled.Where(id => !library.Packs.ContainsKey(id)).Select(id => $"Enabled mod '{id}' is not installed."));
        var games = new List<WorldAssetInfo>();
        foreach (var pack in library.Packs.Values.Where(p => p.Manifest.Playable)
            .OrderBy(p => p.Manifest.Order).ThenBy(p => p.Id, StringComparer.Ordinal))
        {
            try
            {
                games.Add(Create(library, pack.Id, enabled));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                problems.Add($"{pack.Id}: {ex.Message}");
            }
        }
        return games.Count > 0 ? new Catalog(games, problems)
            : throw new InvalidDataException($"No playable pack in {root}. {string.Join(' ', problems)}");
    }

    private static WorldAssetInfo Create(PackLibrary library, string id, IReadOnlyList<string> enabled)
    {
        var stack = library.Resolve(id);
        var addOns = new List<string>();
        foreach (var addOn in enabled)
        {
            if (!library.Packs.TryGetValue(addOn, out var pack) || pack.Manifest.Targets?.Any(t => stack.Any(p => p.Id == t)) != true)
                continue;
            addOns.Add(addOn);
            stack = library.Resolve(id, addOns);
        }
        return new WorldAssetInfo(library.Packs[id], stack);
    }

    /// <summary>The add-ons every new game uses, in order, until players can choose them per game.</summary>
    private static string[] EnabledAddOns(string root) =>
        Path.Combine(root, "mods", "enabled.json") is var path && File.Exists(path)
            ? PackFiles.Read(path, LayerJson.Default.StringArray) : [];
}
