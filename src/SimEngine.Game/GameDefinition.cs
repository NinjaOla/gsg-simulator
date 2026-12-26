using SimEngine.Game.Narrative;
using SimEngine.Game.Serialization;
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
        return metadata;
    }
}

public static class GameFeatures
{
    /// <summary>Chosen when a game is created, and kept in its saves. Replaces the regional weather model of Earth by WeatherSim.</summary>
    public const string PhysicalWeather = "weathersim";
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
        IReadOnlyList<string>? enabledFeatures = null)
    {
        var asset = WorldCatalog.Find(scenarioId);
        var manifest = new GameManifest(
            GameId: "simengine.game",
            ScenarioId: scenarioId,
            ContentVersion: contentVersion,
            ContentHash: contentHash,
            EnabledFeatures: enabledFeatures ?? asset?.DefaultFeatures ?? ["movement"])
        {
            PackVersions = asset?.PackVersions ?? [],
        };

        // A save's explicit feature list must reproduce its original system RNG keys.
        var systems = new List<ISimulationSystem>
        {
            new PopulationSystem(),
            new EconomySystem(),
            new NarrativeSystem(EventCatalog.Load(asset?.EventFiles ?? [])),
        };
        if (manifest.EnabledFeatures.Contains("movement"))
        {
            var universe = asset == null ? null : Universe.Load(asset);
            systems.Add(new MovementSystem(universe?.Network, asset?.RadiusKm));
        }

        List<IStateSectionCodec> codecs = [new GameMetadataStateSectionCodec(), new NarrativeCodec()];
        if (manifest.EnabledFeatures.Contains("environment"))
        {
            var map = asset?.LoadEnvironment() ?? throw new InvalidDataException($"{scenarioId}: missing environment profile.");
            if (manifest.EnabledFeatures.Contains(GameFeatures.PhysicalWeather))
            {
                // Before the environment, both here and in the save: it starts and loads from this weather.
                systems.Add(new LiveWeatherSystem(map));
                codecs.Add(new LiveWeatherCodec(map));
            }
            systems.Add(new EnvironmentSystem(map));
            codecs.Add(new EnvironmentCodec(map));
        }
        return new GameDefinition(manifest, systems, GameCodecs.All, codecs);
    }
}
