using SimEngine.Game.Narrative;
using SimEngine.Game.Population;
using SimEngine.Game.Serialization;
using SimEngine.Game.Units;
using SimEngine.Game.Systems;
using SimEngine.Game.Worlds;
using SimEngine.Game.Weather;
using SimEngine.State.Movement;
using SimEngine.State.Serialization;
using SimEngine.Systems;

namespace SimEngine.Game;

public sealed record GameManifest(
    string GameId,
    string ScenarioId,
    string ContentVersion,
    string ContentHash,
    IReadOnlyList<string> EnabledFeatures)
{
    public IReadOnlyList<string> PackVersions { get; init; } = [];
    public IReadOnlyList<string> AddOns { get; init; } = [];
    internal IReadOnlyDictionary<string, string> Parts { get; init; } = new Dictionary<string, string>();

    internal IReadOnlyDictionary<string, string> ToSaveMetadata()
    {
        if (string.IsNullOrWhiteSpace(GameId))
        {
            throw new ArgumentException("GameId cannot be blank.", nameof(GameId));
        }

        if (string.IsNullOrWhiteSpace(ScenarioId))
        {
            throw new ArgumentException("ScenarioId cannot be blank.", nameof(ScenarioId));
        }

        if (string.IsNullOrWhiteSpace(ContentVersion))
        {
            throw new ArgumentException("ContentVersion cannot be blank.", nameof(ContentVersion));
        }

        if (string.IsNullOrWhiteSpace(ContentHash))
        {
            throw new ArgumentException("ContentHash cannot be blank.", nameof(ContentHash));
        }

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [GameManifestMetadata.GameIdKey] = GameId,
            [GameManifestMetadata.ScenarioIdKey] = ScenarioId,
            [GameManifestMetadata.ContentVersionKey] = ContentVersion,
            [GameManifestMetadata.ContentHashKey] = ContentHash,
            [GameManifestMetadata.EnabledFeaturesKey] = string.Join(
                GameManifestMetadata.FeatureSeparator,
                EnabledFeatures.OrderBy(feature => feature, StringComparer.Ordinal)),
        };
        if (PackVersions.Count != 0) metadata[GameManifestMetadata.PacksKey] = string.Join(',', PackVersions);
        if (AddOns.Count != 0) metadata[GameManifestMetadata.AddOnsKey] = string.Join(',', AddOns);
        foreach (var (part, hash) in Parts) metadata[GameManifestMetadata.PartKeyPrefix + part] = hash;
        return metadata;
    }
}

public static class GameFeatures
{
    public const string GroundUnits = "ground-units";
    public const string Demographics = "demographics";
    /// <summary>Chosen when a game is created, and kept in its saves. Replaces the regional weather model of Earth by WeatherSim.</summary>
    public const string SimulatedWeather = "weathersim";
}

public sealed class GameDefinition
{
    public static TimeSpan DefaultTickDelta => TimeSpan.FromHours(1);

    public GameDefinition(
        GameManifest manifest,
        IReadOnlyList<ISimulationSystem> systems,
        IReadOnlyList<IComponentSectionCodec> componentCodecs,
        IReadOnlyList<IStateSectionCodec> stateSectionCodecs)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(systems);
        ArgumentNullException.ThrowIfNull(componentCodecs);
        ArgumentNullException.ThrowIfNull(stateSectionCodecs);

        Manifest = manifest;
        Systems = systems;
        ComponentCodecs = componentCodecs;
        StateSectionCodecs = stateSectionCodecs;
    }

    public GameManifest Manifest { get; }

    public IReadOnlyList<ISimulationSystem> Systems { get; }

    public IReadOnlyList<IComponentSectionCodec> ComponentCodecs { get; }

    public IReadOnlyList<IStateSectionCodec> StateSectionCodecs { get; }

    public IReadOnlyDictionary<string, string> SaveMetadata => Manifest.ToSaveMetadata();

    public static GameDefinition CreateDefault(
        string scenarioId,
        string contentVersion,
        string contentHash,
        IReadOnlyList<string>? enabledFeatures = null,
        IReadOnlyList<string>? addOns = null)
    {
        var asset = WorldCatalog.Find(scenarioId, addOns ?? []);
        var manifest = new GameManifest(
            GameId: "simengine.game",
            ScenarioId: scenarioId,
            ContentVersion: contentVersion,
            ContentHash: contentHash,
            EnabledFeatures: enabledFeatures ?? asset?.DefaultFeatures ?? ["movement"])
        {
            PackVersions = asset?.PackVersions ?? [],
            AddOns = asset?.AddOns ?? [],
            Parts = asset?.Parts ?? new Dictionary<string, string>(),
        };

        // A save's explicit feature list must reproduce its original system RNG keys.
        var systems = new List<ISimulationSystem>
        {
            new PopulationSystem(manifest.EnabledFeatures.Contains(GameFeatures.Demographics)),
            new EconomySystem(),
            new NarrativeSystem(EventCatalog.Load(asset?.EventFiles ?? [])),
        };
        if (manifest.EnabledFeatures.Contains("movement"))
        {
            systems.Add(new MovementSystem(asset?.Universe.Bodies.Count > 1 ? asset.Universe.Network : null, asset?.RadiusKm));
        }

        List<IStateSectionCodec> codecs = [new GameMetadataStateSectionCodec(), new NarrativeCodec()];
        if (manifest.EnabledFeatures.Contains(GameFeatures.Demographics) != (asset?.AgeProfilesPath != null))
            throw new InvalidDataException($"{scenarioId}: demographic feature does not match the installed pack.");
        if (asset?.AgeProfilesPath != null)
            codecs.Add(new DemographicCodec(asset));
        if (manifest.EnabledFeatures.Contains("environment"))
        {
            var map = asset?.LoadEnvironment() ?? throw new InvalidDataException($"{scenarioId}: missing environment profile.");
            if (manifest.EnabledFeatures.Contains(GameFeatures.SimulatedWeather))
            {
                // Before the environment, both here and in the save: it starts and loads from this weather.
                systems.Add(new LiveWeatherSystem(map));
                codecs.Add(new LiveWeatherCodec(map));
            }
            systems.Add(new EnvironmentSystem(map));
            codecs.Add(new EnvironmentCodec(map));
        }
        if (manifest.EnabledFeatures.Contains(GameFeatures.GroundUnits))
        {
            if (asset?.GroundUnits != true) throw new InvalidDataException($"{scenarioId}: ground units are not enabled.");
            var router = asset.LoadGroundRouter();
            codecs.Add(new InfrastructureCodec(router));
            systems.Add(new GroundUnitSystem(router));
            systems.Add(new GroundSupplySystem(router, asset.RadiusKm, asset.UnitTypes));
            systems.Add(new GroundControlSystem(router.Map, asset.RadiusKm, asset.ReadSettlements(), asset.ReadHubs()));
            systems.Add(new GroundCombatSystem(asset.UnitTypes));
            codecs.Add(new GroundCombatCodec());
            return new GameDefinition(manifest, systems, [.. GameCodecs.All, new GroundUnitCodec(router)], codecs);
        }
        return new GameDefinition(manifest, systems, GameCodecs.All, codecs);
    }
}
