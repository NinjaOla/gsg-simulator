using SimEngine.State.Loading;
using SimEngine.State.Loading.GeoJson;
using SimEngine.Game.Weather;
using SimEngine.Game.Seeding;

namespace SimEngine.Game.Worlds;

/// <summary>
/// A playable world. <see cref="WorldId"/> is the stable identifier
/// clients pass in <c>SessionProtocol.Initialize</c>; it is also used as
/// the scenario id in save metadata, so it must never change for a shipped world.
/// </summary>
public sealed record WorldAssetInfo(string WorldId, string DisplayName, string ProvinceFileName, string CountryFileName)
{
    public int RadiusKm { get; init; } = State.SimulationState.DefaultRadiusKm;
    public string? SpacePath { get; init; }
    public string? MarinePath { get; init; }
    public DateOnly? StartDate { get; init; }
    public IReadOnlyList<string> PackVersions { get; init; } = [];
    public IReadOnlyList<string> TargetedPacks { get; init; } = [];
    public IReadOnlyList<string> LocalizationRoots { get; init; } = [];
    internal IReadOnlyList<string> EventFiles { get; init; } = [];
    internal IReadOnlyList<string> ManifestFiles { get; init; } = [];
    internal string? DefaultsPath { get; init; }
    public DateOnly DefaultStartDate => StartDate ?? GameSetup.Load(DefaultsPath ?? WorldCatalog.SetupPath).StartDate;
    public string? EnvironmentPath { get; init; }
    public string? PhysicalLandPath { get; init; }
    public IReadOnlyList<string> MaterialFiles { get; init; } = [];
    internal IReadOnlyList<string> DefaultFeatures => EnvironmentPath == null ? ["movement"] : ["movement", "environment"];

    /// <summary>Whether a game here can use the physical weather simulation instead of the model in the world's profile.</summary>
    public bool SupportsPhysicalWeather => EnvironmentPath != null && WorldId == "world_admin1";

    /// <summary>The features of a new game. Not part of the content hash: every client has the files for both kinds of weather.</summary>
    public IReadOnlyList<string> FeaturesFor(bool physicalWeather) =>
        !physicalWeather ? DefaultFeatures :
        SupportsPhysicalWeather ? [.. DefaultFeatures, GameFeatures.PhysicalWeather] :
        throw new ArgumentException($"{DisplayName} has no physical weather simulation.", nameof(physicalWeather));

    public EnvironmentProfile? ReadEnvironment()
    {
        if (EnvironmentPath == null) return null;
        var profile = EnvironmentProfile.Read(EnvironmentPath);
        if (profile.Version != 2 || MaterialFiles.Count == 0) return profile;
        var materials = profile.Materials.IsDefault ? [] : profile.Materials;
        foreach (var path in MaterialFiles)
        {
            materials = materials.AddRange(EnvironmentProfile.ReadMaterials(path));
            SurfaceMaterial.Validate(materials, path);
        }
        profile = profile with { Materials = materials };
        return profile;
    }

    public EnvironmentMap? LoadEnvironment()
    {
        if (ReadEnvironment() is not { } profile) return null;
        var map = new EnvironmentMap(profile, EnvironmentPath!);
        if (map.Planet is { } planet && planet.RadiusKm != RadiusKm)
            throw new InvalidDataException($"{EnvironmentPath}: planet radiusKm differs from world geometry.");
        return map.WorldId == WorldId ? map : throw new InvalidDataException($"{EnvironmentPath}: incorrect worldId.");
    }
}

/// <summary>
/// Catalog of loadable worlds, shared by server and clients: the server loads
/// a world to simulate it, and each client loads the same files locally as
/// static data (only the content hash crosses the wire).
/// </summary>
public static class WorldCatalog
{
    private static string Root => Path.Combine(AppContext.BaseDirectory, "Worlds");
    public static string SetupPath => Path.Combine(Root, "packs", "core", "setup", "defaults.json");

    public static string ComputeContentHash(WorldAssetInfo asset) =>
        ContentHasher.ComputeFromFiles(
            [ResolvePath(asset), ResolveCountriesPath(asset), asset.DefaultsPath ?? SetupPath, .. asset.EventFiles, .. asset.ManifestFiles,
                .. asset.MaterialFiles, .. asset.PhysicalLandPath is { } land ? new[] { land } : Array.Empty<string>(),
                .. asset.SpacePath is { } path ? new[] { path } : Array.Empty<string>(),
                .. asset.EnvironmentPath is { } profile ? new[] { profile } : Array.Empty<string>()],
            $"{GameContentDefaults.ContentVersion}:{asset.WorldId}:{string.Join(',', asset.PackVersions)}", asset.DefaultFeatures);

    public static WorldLoadResult LoadWorld(WorldAssetInfo asset, out SpaceMap? space)
    {
        using var stream = File.OpenRead(ResolvePath(asset));
        var surface = new GeoJsonWorldLoader().Load(stream);
        space = SpaceMap.Load(asset);
        return (space?.AddSurfaces(surface) ?? surface) with { RadiusKm = asset.RadiusKm };
    }

    private static readonly Lazy<IReadOnlyList<WorldAssetInfo>> Catalog = new(() => ContentPacks.Discover(Root));
    public static IReadOnlyList<WorldAssetInfo> All => Catalog.Value;

    /// <summary>Rescan installed scenarios without changing the running game's catalog.</summary>
    public static IReadOnlyList<WorldAssetInfo> Browse(string? installedRoot = null) =>
        ContentPacks.Discover(installedRoot ?? Root);

    public static WorldAssetInfo ValidateStagedPack(string folder, string scenarioId, string? installedRoot = null)
    {
        var asset = ContentPacks.Discover(installedRoot ?? Root, folder).Single(a => a.WorldId == scenarioId);
        var world = LoadWorld(asset, out _);
        GameWorldSeeder.Seed(WorldLoaders.LoadIntoState(world), world, ResolveCountriesPath(asset), GameSetup.Load(asset.DefaultsPath!));
        if (asset.LoadEnvironment() is { } map &&
            !world.Provinces.Select(p => p.ProvinceId.Value).ToHashSet().SetEquals(map.Provinces.Keys.Concat(map.DisabledProvinces)))
            throw new InvalidDataException($"{scenarioId}: missing or unknown province in environment grid.");
        return asset;
    }

    /// <summary>Finds a world by its stable id, or null if unknown.</summary>
    public static WorldAssetInfo? Find(string worldId) =>
        All.FirstOrDefault(w => string.Equals(w.WorldId, worldId, StringComparison.Ordinal));

    /// <summary>Resolves the on-disk GeoJSON path for a catalog entry.</summary>
    public static string ResolvePath(WorldAssetInfo asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return Path.Combine(AppContext.BaseDirectory, "Worlds", asset.ProvinceFileName);
    }

    /// <summary>Resolves the on-disk country definitions path for a catalog entry.</summary>
    public static string ResolveCountriesPath(WorldAssetInfo asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return Path.Combine(AppContext.BaseDirectory, "Worlds", asset.CountryFileName);
    }

    /// <summary>Legacy Earth overlay. New callers should use the selected asset's MarinePath.</summary>
    public static string ResolveMarineRegionsPath() =>
        Find("world_admin1")?.MarinePath ?? throw new InvalidDataException("Earth marine overlay is not installed.");
}
