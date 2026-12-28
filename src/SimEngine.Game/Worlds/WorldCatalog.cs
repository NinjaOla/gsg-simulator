using System.Security.Cryptography;
using System.Text.Json;
using SimEngine.Game.Packs;
using SimEngine.Game.Seeding;
using SimEngine.Game.Weather;
using SimEngine.State.Loading;
using SimEngine.State.Loading.GeoJson;
using SimEngine.State.Movement;

namespace SimEngine.Game.Worlds;

/// <summary>
/// A game that can be started: a playable pack with everything below it, and the add-ons that change it.
/// <see cref="WorldId"/> is the ID of the playable pack. Clients pass it in <c>SessionProtocol.Initialize</c>
/// and saves store it, so it must never change for a shipped pack.
/// </summary>
public sealed record WorldAssetInfo
{
    internal WorldAssetInfo(InstalledPack playable, IReadOnlyList<InstalledPack> stack, IReadOnlyList<string>? addOns = null)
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
        SupportsSimulatedWeather = home.SimulatedWeather;
        OnlySimulatedWeather = SupportsSimulatedWeather && Content.NormalFiles.Count + Content.ClimateZones.Count == 0;
        Countries = [.. Content.Countries.Select(c => new CountryDefinition(c.Key, c.Value.Name, new(c.Value.Capital),
            [.. Content.Owners.Where(o => o.Value == c.Key).Select(o => new Ids.ProvinceId(o.Key))]) { TreasuryE2 = c.Value.TreasuryE2 })];
        PackVersions = [.. stack.Select(p => $"{p.Id}@{p.Manifest.Version}")];
        AddOns = [.. addOns ?? []];
        EventFiles = [.. stack.SelectMany(p => PackFiles.Json(Path.Combine(p.Root, "events")))];

        LocalizationRoots = [.. stack.Select(p => Path.Combine(p.Root, "localization")).Where(Directory.Exists)];
    }

    internal PackContent Content { get; }
    public string WorldId { get; }
    public string DisplayName { get; }
    public Universe Universe { get; }
    public long PopulationOf(uint province) => Content.Provinces.TryGetValue(province, out var found) ? found.Population
        : throw new InvalidDataException($"{MapPath}: provinces.json does not list province {province}.");
    public UniverseFiles UniverseFiles => Content.Universe;
    public IReadOnlyList<CountryDefinition> Countries { get; }
    public DateOnly StartDate => Content.Rules.StartDate;
    public int RadiusKm => Universe.Home.RadiusKm;

    /// <summary>GeoJSON with the provinces of the home body.</summary>
    public string MapPath { get; init; }
    public string? PhysicalLandPath { get; }
    public GeoJsonLayer Rivers => Content.Layers.Rivers;
    public GeoJsonLayer Roads => Content.Layers.Roads;
    public GeoJsonLayer Cities => Content.Layers.Cities;
    public GeoJsonLayer Railways => Content.Layers.Railways;
    public GeoJsonLayer Airports => Content.Layers.Airports;
    public GeoJsonLayer Ports => Content.Layers.Ports;
    public GeoJsonLayer Impassable => Content.Layers.Impassable;
    public GroundMap? LoadGround(Stream? provinces = null) => PhysicalLandPath == null ? null :
        new GroundMap(File.ReadAllText(PhysicalLandPath), Impassable.ReadFeatures().Select(f => f.Feature.GetProperty("geometry").GetRawText()), provinces);

    internal GroundRouter LoadGroundRouter()
    {
        using var provinces = File.OpenRead(MapPath);
        var map = LoadGround(provinces) ?? throw new InvalidDataException("Ground units require physicalLand.");
        var roads = ReadRoads();
        var links = ReadTransportLinks(roads, Railways.ReadFeatures(), ReadHubs());
        var paths = roads.Select((road, i) => new GroundRoad(links[i].Points, 32m * road.Type.SpeedMultiplier, links[i].Id));
        return new GroundRouter(map, paths, RadiusKm,
            UnitTypes.ToDictionary(t => t.Key, t => new GroundSpeed(t.Value.RoadSpeed, t.Value.OffRoadSpeed)), links);
    }

    public static IReadOnlyList<TransportLink> ReadTransportLinks(IReadOnlyList<RoadSegment> roads,
        IReadOnlyList<GeoJsonFeature> rails, IReadOnlyList<TransportHub> hubs)
    {
        var links = new List<TransportLink>();
        foreach (var road in roads)
        {
            var props = road.Source.Feature.GetProperty("properties");
            var type = props.TryGetProperty("structure", out var value) ? value.GetString() : null;
            Add(road.Source, "road", type ?? "normal", road.Type.Capacity, road.Structure.Destructible || road.Structure.RequiresTransport);
        }
        foreach (var rail in rails) Add(rail, "rail", "rail", 150, true);
        foreach (var hub in hubs)
            links.Add(new($"hub:{hub.Id}", hub.Airport ? "airport" : "port", [new(hub.Longitude, hub.Latitude)], hub.Airport ? 10 : 50, true));
        return links;

        void Add(GeoJsonFeature source, string layer, string kind, int capacity, bool canDisable)
        {
            var geometry = source.Feature.GetProperty("geometry");
            var id = source.Feature.TryGetProperty("id", out var key) ? key.GetString() : null;
            if (geometry.GetProperty("type").GetString() != "LineString" || string.IsNullOrWhiteSpace(id))
                throw new InvalidDataException($"{source.File}: ground transport needs a LineString and stable id.");
            var points = geometry.GetProperty("coordinates").EnumerateArray()
                .Select(p => new GroundPoint(p[0].GetDouble(), p[1].GetDouble())).ToArray();
            if (points.Length < 2 || points.Any(p => !p.IsValid))
                throw new InvalidDataException($"{source.File}: invalid coordinates for {id}.");
            links.Add(new($"{layer}:{id}", kind, points, capacity, canDisable));
        }
    }
    public IReadOnlyList<TransportHub> ReadHubs() =>
        [.. Airports.ReadFeatures().Select(f => TransportHub.Read(f, true)), .. Ports.ReadFeatures().Select(f => TransportHub.Read(f, false))];
    public IReadOnlyList<Settlement> ReadSettlements()
    {
        var places = Cities.ReadFeatures().Select(f => Settlement.Read(f, Content.SettlementTypes)).ToArray();
        var counted = places.Where(p => p.Population != null).Select(p => p.Id).ToHashSet();
        foreach (var place in places)
            if (place.PopulationIncludedIn is { } parent && !counted.Contains(parent))
                throw new InvalidDataException($"Settlement '{place.Id}' references missing or uncounted population '{parent}'.");
        return places;
    }
    public IReadOnlyList<RoadSegment> ReadRoads() => [.. Roads.ReadFeatures().Select(Content.Infrastructure.Resolve)];
    public string? EnvironmentPath { get; }
    public string? MarinePath { get; }

    /// <summary>What the simulated weather runs on, or null if it is not offered here.</summary>
    public SimulatedWeatherFiles? SimulatedWeather => Content.SimulatedWeather;

    /// <summary>All packs as <c>id@version</c>, lowest layer first.</summary>
    public IReadOnlyList<string> PackVersions { get; }

    /// <summary>The add-ons the player chose, in order: the last one wins.</summary>
    public IReadOnlyList<string> AddOns { get; }
    public IReadOnlyList<string> LocalizationRoots { get; }
    internal IReadOnlyList<string> EventFiles { get; }
    public bool GroundUnits => Content.Universe.Bodies[Universe.Home.Id].GroundUnits;
    public IReadOnlyDictionary<string, GroundUnitType> UnitTypes => Content.UnitTypes;
    internal IReadOnlyList<string> DefaultFeatures
    {
        get
        {
            List<string> features = ["movement"];
            if (EnvironmentPath != null) features.Add("environment");
            if (GroundUnits) features.Add(GameFeatures.GroundUnits);
            return features;
        }
    }

    /// <summary>Whether a game here can use the weather simulation instead of the model in the climate file.</summary>
    public bool SupportsSimulatedWeather { get; }

    /// <summary>
    /// A planet without <c>normals.json</c> or <c>climateZones.json</c> has nothing for regional weather to follow, so all its games
    /// have simulated weather.
    /// </summary>
    public bool OnlySimulatedWeather { get; }

    /// <summary>The features of a new game. Not part of the content hash: every client has the files for both kinds of weather.</summary>
    public IReadOnlyList<string> FeaturesFor(bool simulatedWeather) =>
        !simulatedWeather && !OnlySimulatedWeather ? DefaultFeatures :
        SupportsSimulatedWeather ? [.. DefaultFeatures, GameFeatures.SimulatedWeather] :
        throw new ArgumentException($"{DisplayName} has no weather simulation.", nameof(simulatedWeather));

    /// <summary>
    /// A hash for each kind of content. Saves keep them, so that a later version can tell what changed in the packs.
    /// Labels, looks, river overlays and marine borders are visual only. Roads affect ground units.
    /// </summary>
    internal IReadOnlyDictionary<string, string> Parts => _parts ??= new SortedDictionary<string, string>(StringComparer.Ordinal)
    {
        ["bodies"] = Hash([], new
        {
            Bodies = Universe.Bodies.Select(b => new { b.Id, b.Name, Content.Universe.Bodies[b.Id].Gateway, b.RadiusKm, Content.Universe.Bodies[b.Id].YearDays }),
            Content.Universe.Universe.Lanes,
        }),
        ["climate"] = Hash([.. new[] { EnvironmentPath }.OfType<string>(), .. Content.NormalFiles, .. SimulatedWeather?.Paths ?? []],
            new
            {
                SimulatedWeather?.Settings, SimulatedWeather?.Geography,
                Zones = Content.ClimateZones.Select(z => new { z.Key, Zone = z.Value with { Color = null } }),
                Layers = Content.WeatherLayers.OrderBy(l => l.Key, StringComparer.Ordinal),
            }),
        ["events"] = Hash(EventFiles),
        ["map"] = Hash([MapPath, .. new[] { PhysicalLandPath }.OfType<string>(), .. Impassable.Files,
            .. GroundUnits ? Roads.Files.Concat(Railways.Files).Concat(Airports.Files).Concat(Ports.Files).Concat(Cities.Files) : []], GroundUnits ? new
            {
                Roads = Content.Infrastructure.Types.OrderBy(t => t.Key, StringComparer.Ordinal)
                    .Select(t => new { t.Key, t.Value.SpeedMultiplier, t.Value.Capacity }),
                Structures = Content.Infrastructure.Structures.OrderBy(s => s.Key, StringComparer.Ordinal)
                    .Select(s => new { s.Key, s.Value.Destructible, s.Value.RequiresTransport }),
                Units = UnitTypes.OrderBy(t => t.Key, StringComparer.Ordinal),
            } : null),
        ["start"] = Hash([], new { Content.Rules, Content.Countries, Content.Owners, Content.Provinces }),
    };
    private SortedDictionary<string, string>? _parts;

    private static string Hash(IReadOnlyList<string> files, object? values = null)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(values));
        foreach (var file in files)
        {
            using var stream = File.OpenRead(file);
            hash.AppendData(SHA256.HashData(stream));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>What pushes the regional weather away from its averages.</summary>
    public OrderedDictionary<string, WeatherLayer> WeatherLayers => Content.WeatherLayers;

    /// <summary>The weather grid before its climate zones are placed in their areas and without <see cref="WeatherLayers"/>, for an editor.</summary>
    public EnvironmentProfile? ReadUnplacedEnvironment() => EnvironmentPath == null ? null :
        EnvironmentProfile.Read(EnvironmentPath) is var profile && (profile with
        {
            Layers = profile.Layers.RemoveAll(l => WeatherLayers.ContainsKey(l.Id)), Bindings = profile.Bindings.RemoveAll(b => WeatherLayers.ContainsKey(b.LayerId)),
        }).WithAverages(Content.NormalFiles, Content.ClimateZones, EnvironmentPath, place: false).WithoutProvinces(Content.RemovedProvinces) is var read ? read with { WorldId = WorldId } : null;

    public EnvironmentProfile? ReadEnvironment()
    {
        if (EnvironmentPath == null) return null;
        return EnvironmentProfile.Read(EnvironmentPath).WithAverages(Content.NormalFiles, Content.ClimateZones, EnvironmentPath)
            .WithLayers(Content.WeatherLayers, RadiusKm, EnvironmentPath).WithoutProvinces(Content.RemovedProvinces) with { WorldId = WorldId };
    }

    public EnvironmentMap? LoadEnvironment()
    {
        if (ReadEnvironment() is not { } profile) return null;
        var known = profile.Cells.SelectMany(c => c.Provinces).Select(p => p.ProvinceId).Concat(profile.DisabledProvinces).ToHashSet();
        if (known.FirstOrDefault(id => !Content.Provinces.ContainsKey(id)) is > 0 and var unknown)
            throw new InvalidDataException($"{EnvironmentPath}: unknown province {unknown}.");
        // A pack can add a province without rebuilding the climate: it gets the weather of the nearest land.
        var added = known.Count == Content.Provinces.Count ? [] : WorldCatalog.LoadMap(this).Provinces
            .Where(p => !known.Contains(p.ProvinceId.Value))
            .ToDictionary(p => p.ProvinceId.Value, p => profile.NearestLand(p.CentroidLatE6, p.CentroidLonE6));
        return new(profile, EnvironmentPath!, added, Content.Universe.Bodies[Universe.Home.Id].YearDays,
            Content.SimulatedWeather);
    }
}

/// <summary>
/// The games that can be started, shared by server and clients: the server loads one to simulate it, and each
/// client loads the same files locally as static data (only the content hash crosses the wire).
/// </summary>
public static class WorldCatalog
{
    private static string Root => Path.Combine(AppContext.BaseDirectory, "Worlds");
    private static readonly Lazy<GameCatalog> Installed = new(() => new GameCatalog(Root));

    /// <summary>Every playable pack, without add-ons.</summary>
    public static IReadOnlyList<WorldAssetInfo> All => Installed.Value.Games;

    /// <inheritdoc cref="GameCatalog.Problems"/>
    public static IReadOnlyList<string> Problems => Installed.Value.Problems;

    /// <summary>Rescan installed packs without changing the running game's catalog.</summary>
    public static IReadOnlyList<WorldAssetInfo> Browse(string? installedRoot = null) => new GameCatalog(installedRoot ?? Root).Games;

    /// <summary>Finds a game by its stable id, or null if unknown.</summary>
    public static WorldAssetInfo? Find(string worldId) => Installed.Value.Find(worldId);

    /// <inheritdoc cref="GameCatalog.Find(string, IReadOnlyList{string})"/>
    public static WorldAssetInfo? Find(string worldId, IReadOnlyList<string> addOns) => Installed.Value.Find(worldId, addOns);

    /// <inheritdoc cref="GameCatalog.AddOnsFor"/>
    public static IReadOnlyList<AddOnInfo> AddOnsFor(string worldId, IReadOnlyList<string> chosen) => Installed.Value.AddOnsFor(worldId, chosen);

    /// <inheritdoc cref="GameCatalog.Usable"/>
    public static IReadOnlyList<string> UsableAddOns(string worldId, IEnumerable<string> addOns) => Installed.Value.Usable(worldId, addOns);

    /// <inheritdoc cref="GameCatalog.ChangesBy"/>
    public static IReadOnlyList<string> ChangesBy(string worldId, IReadOnlyList<string> chosen, string addOn) =>
        Installed.Value.ChangesBy(worldId, chosen, addOn);

    /// <inheritdoc cref="GameCatalog.Require"/>
    public static void RequirePacks(IEnumerable<string> packs) => Installed.Value.Require(packs);

    /// <summary>
    /// Covers the packs with their versions and order, and everything in them that affects the simulation.
    /// Must be equal on the server and each client.
    /// </summary>
    public static string ComputeContentHash(WorldAssetInfo asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            GameContentDefaults.ContentVersion, asset.WorldId, asset.PackVersions, asset.DefaultFeatures, asset.Parts,
        })));
    }

    public static WorldLoadResult LoadWorld(WorldAssetInfo asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return asset.Universe.AddSurfaces(LoadMap(asset)) with { RadiusKm = asset.RadiusKm };
    }

    /// <summary>The provinces of the home body, checked against <c>provinces.json</c>.</summary>
    internal static WorldLoadResult LoadMap(WorldAssetInfo asset)
    {
        WorldLoadResult map;
        using (var stream = File.OpenRead(asset.MapPath))
        {
            try
            {
                map = new GeoJsonWorldLoader().Load(stream);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"{asset.MapPath}: {ex.Message}", ex);
            }
        }
        var drawn = map.Provinces.Select(p => p.ProvinceId.Value).ToHashSet();
        Require(drawn.Except(asset.Content.Provinces.Keys), "has provinces that provinces.json does not list");
        Require(asset.Content.Provinces.Keys.Except(drawn), "lacks provinces that provinces.json lists");
        return map with
        {
            Provinces = [.. map.Provinces.Select(p => p with { InitialPopulation = asset.Content.Provinces[p.ProvinceId.Value].Population })],
        };

        void Require(IEnumerable<uint> wrong, string problem)
        {
            var ids = wrong.Order().ToArray();
            if (ids.Length > 0)
                throw new InvalidDataException($"{asset.MapPath}: {problem}: {string.Join(", ", ids.Take(5))}" +
                    (ids.Length > 5 ? $" and {ids.Length - 5} more." : "."));
        }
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
        var asset = new WorldAssetInfo(library.Resolve(worldId)[^1], library.Resolve(worldId));
        var world = LoadWorld(asset);
        GameWorldSeeder.Seed(WorldLoaders.LoadIntoState(world), world, asset);
        _ = asset.LoadEnvironment();
        return asset;
    }
}
