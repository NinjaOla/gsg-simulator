namespace SimEngine.Game;

public static class GameManifestMetadata
{
    public const string GameIdKey = "gameId";
    public const string ScenarioIdKey = "scenarioId";
    public const string PacksKey = "contentPacks";
    public const string AddOnsKey = "addOns";
    /// <summary>Followed by the name of a part, such as <c>map</c>. The value is its hash when the game was saved.</summary>
    public const string PartKeyPrefix = "content.";
    public const string ContentVersionKey = "contentVersion";
    public const string ContentHashKey = "contentHash";
    public const string EnabledFeaturesKey = "enabledFeatures";
    public const char FeatureSeparator = ',';
}
