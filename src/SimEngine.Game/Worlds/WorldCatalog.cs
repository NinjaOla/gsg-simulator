using SimEngine.State.Loading;
using SimEngine.State.Loading.GeoJson;
using SimEngine.Game.Weather;

namespace SimEngine.Game.Worlds;

/// <summary>
/// A playable world. <see cref="WorldId"/> is the stable identifier
/// clients pass in <c>SessionProtocol.Initialize</c>; it is also used as
/// the scenario id in save metadata, so it must never change for a shipped world.
/// </summary>
public sealed record WorldAssetInfo(string WorldId, string DisplayName, string ProvinceFileName, string CountryFileName)
{
    public string? SpacePath { get; init; }
    public string? EnvironmentPath { get; init; }
    internal IReadOnlyList<string> DefaultFeatures => EnvironmentPath == null ? ["movement"] : ["movement", "environment"];

    public EnvironmentMap? LoadEnvironment()
    {
        if (EnvironmentPath == null) return null;
        var map = EnvironmentProfile.Load(EnvironmentPath);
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
    public static string SetupPath => Path.Combine(AppContext.BaseDirectory, "Worlds", "setup", "defaults.json");

    public static string ComputeContentHash(WorldAssetInfo asset) =>
        ContentHasher.ComputeFromFiles(
            [ResolvePath(asset), ResolveCountriesPath(asset), SetupPath, .. Narrative.EventCatalog.Files(),
                .. asset.SpacePath is { } path ? new[] { path } : Array.Empty<string>(),
                .. asset.EnvironmentPath is { } profile ? new[] { profile } : Array.Empty<string>()],
            GameContentDefaults.ContentVersion, asset.EnvironmentPath == null ? null : asset.DefaultFeatures);

    public static WorldLoadResult LoadWorld(WorldAssetInfo asset, out SpaceMap? space)
    {
        using var stream = File.OpenRead(ResolvePath(asset));
        var surface = new GeoJsonWorldLoader().Load(stream);
        space = SpaceMap.Load(asset);
        return space?.AddSurfaces(surface) ?? surface;
    }

    public static IReadOnlyList<WorldAssetInfo> All { get; } =
    [
        new("grid4", "Grid 4  (2x2 synthetic)", "grid4.geojson", "grid4.countries.json"),
        new("germany_admin1", "Germany  (16 Bundeslander)", "germany_admin1.geojson", "germany_admin1.countries.json"),
        new("europe_west_admin1", "Western Europe  (Germany + neighbors)", "europe_west_admin1.geojson", "europe_west_admin1.countries.json"),
        new("world_admin1", "World  (Earth, Moon, Mars)", "world_admin1.geojson", "world_admin1.countries.json")
        {
            SpacePath = Path.Combine(AppContext.BaseDirectory, "Worlds", "space.json"),
            EnvironmentPath = Path.Combine(AppContext.BaseDirectory, "Worlds", "environment", "world_admin1.json"),
        },
        new("climate", "Grid 4  (carbon and glaciation sandbox)", "grid4.geojson", "grid4.countries.json")
        {
            EnvironmentPath = Path.Combine(AppContext.BaseDirectory, "Worlds", "environment", "climate.json"),
        },
        new("valleys", "Grid 4  (enchanted valleys sandbox)", "grid4.geojson", "grid4.countries.json")
        {
            EnvironmentPath = Path.Combine(AppContext.BaseDirectory, "Worlds", "environment", "valleys.json"),
        },
    ];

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

    /// <summary>
    /// Resolves the on-disk marine-region (EEZ) GeoJSON path. This is a single
    /// global dataset shared by all worlds, used only to draw marine borders.
    /// </summary>
    public static string ResolveMarineRegionsPath() =>
        Path.Combine(AppContext.BaseDirectory, "Worlds", "marineregions", "world_eez.geojson");
}
