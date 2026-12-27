using System.Text.Json;
using SimEngine.Game.Worlds;

namespace SimEngine.Game;

/// <summary>
/// Reads the game-defined save manifest out of a save file and reconstructs
/// the <see cref="GameDefinition"/> required to load it. Any host (console,
/// server session actor, tooling) goes through this so save compatibility rules live
/// in one place.
/// </summary>
public static class GameSaves
{
    private const string SaveMetadataPropertyName = "saveMetadata";
    private const string DefaultScenarioId = "default";
    private const string DefaultContentVersion = "dev";
    /// <summary>Content hash reported for saves written before content hashes were recorded.</summary>
    public const string LegacyContentHash = "dev";

    private const string DefaultContentHash = LegacyContentHash;

    public static GameDefinition ReadDefinition(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var document = JsonDocument.Parse(stream);

        var root = document.RootElement;
        if (!root.TryGetProperty(SaveMetadataPropertyName, out var saveMetadataElement)
            || saveMetadataElement.ValueKind != JsonValueKind.Array)
        {
            return GameDefinition.CreateDefault(DefaultScenarioId, DefaultContentVersion, DefaultContentHash);
        }

        var entries = saveMetadataElement.EnumerateArray()
            .Where(element => element.ValueKind == JsonValueKind.Object)
            .Select(element => (
                Key: element.TryGetProperty("key", out var key) ? key.GetString() : null,
                Value: element.TryGetProperty("value", out var value) ? value.GetString() : null))
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Key) && entry.Value is not null)
            .ToDictionary(entry => entry.Key!, entry => entry.Value!, StringComparer.Ordinal);

        if (!entries.TryGetValue(GameManifestMetadata.ScenarioIdKey, out var scenarioId))
        {
            scenarioId = DefaultScenarioId;
        }

        entries.TryGetValue(GameManifestMetadata.ContentVersionKey, out var contentVersion);
        entries.TryGetValue(GameManifestMetadata.ContentHashKey, out var contentHash);
        if (entries.TryGetValue(GameManifestMetadata.PacksKey, out var packs)) WorldCatalog.RequirePacks(packs.Split(','));
        string[] addOns = entries.TryGetValue(GameManifestMetadata.AddOnsKey, out var chosen) ? chosen.Split(',') : [];
        var installed = WorldCatalog.Find(scenarioId, addOns);
        if (packs != null && (installed == null || string.Join(',', installed.PackVersions) != packs))
            throw new InvalidDataException($"The installed packs combine differently than in this save, which used: {packs}.");
        if (!string.IsNullOrWhiteSpace(contentHash) && contentHash != LegacyContentHash
            && installed is { } world
            && contentHash != WorldCatalog.ComputeContentHash(world))
        {
            throw new InvalidDataException("Saved world or event packs differ from installed content.");
        }

        var enabledFeatures = entries.TryGetValue(GameManifestMetadata.EnabledFeaturesKey, out var featureCsv)
            && !string.IsNullOrWhiteSpace(featureCsv)
            ? featureCsv.Split(GameManifestMetadata.FeatureSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        if (installed is { EnvironmentPath: not null } sandbox &&
            (string.IsNullOrWhiteSpace(contentHash) || contentHash == LegacyContentHash ||
             !enabledFeatures.Order(StringComparer.Ordinal).SequenceEqual(sandbox
                 .FeaturesFor(sandbox.SupportsSimulatedWeather && enabledFeatures.Contains(GameFeatures.SimulatedWeather))
                 .Order(StringComparer.Ordinal))))
            throw new InvalidDataException("Environment save requires the installed profile and its enabled features.");

        return GameDefinition.CreateDefault(
            scenarioId: scenarioId,
            contentVersion: string.IsNullOrWhiteSpace(contentVersion) ? DefaultContentVersion : contentVersion,
            contentHash: string.IsNullOrWhiteSpace(contentHash) ? DefaultContentHash : contentHash,
            enabledFeatures: enabledFeatures,
            addOns: addOns);
    }
}
