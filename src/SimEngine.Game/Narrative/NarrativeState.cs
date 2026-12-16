using System.Text.Json;
using SimEngine.Events;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Serialization;

namespace SimEngine.Game.Narrative;

public sealed record NarrativeArguments(string Tag, string Country, long FundsE2, long Population);
public sealed record NarrativeNews(long InstanceId, DateTimeOffset Date, string Key, NarrativeArguments Arguments) : ISimulationEvent;
public sealed record NarrativeDecision(long InstanceId, uint CountryId, string Key,
    DateTimeOffset Deadline, IReadOnlyDictionary<string, string> Options, NarrativeArguments Arguments);

internal sealed record ScheduledStory(string StoryId, uint CountryId, DateTimeOffset Due, long ChainId);
internal sealed record OpenDecision(string StoryId, long ChainId, NarrativeDecision View);

internal sealed class NarrativeData
{
    public long NextId { get; set; } = 1;
    public List<NarrativeNews> News { get; init; } = [];
    public List<ScheduledStory> Scheduled { get; init; } = [];
    public List<OpenDecision> Open { get; init; } = [];
    public HashSet<string> Flags { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, DateTimeOffset> Cooldowns { get; init; } = new(StringComparer.Ordinal);
}

public sealed class NarrativeState
{
    public static NarrativeState For(SimulationState state) => state.GetOrCreateExtension<NarrativeState>();
    internal NarrativeData Data { get; set; } = new();
    internal Dictionary<long, string> Selections { get; } = [];
    public HashSet<uint> PlayerCountries { get; } = [];
    public IReadOnlyList<NarrativeNews> News => Data.News;
    public IReadOnlyList<NarrativeDecision> Pending => Data.Open.Select(item => item.View).ToArray();

    internal void Publish(NarrativeNews news)
    {
        Data.News.Add(news);
        if (Data.News.Count > 50)
        {
            Data.News.RemoveAt(0);
        }
    }
}

internal sealed class NarrativeCodec : IStateSectionCodec
{
    public string SectionType => "SimEngine.Game.Narrative.v2";
    public bool IsRequired => true;

    public JsonElement WriteSection(SimulationState state, JsonSerializerOptions options) =>
        JsonSerializer.SerializeToElement(NarrativeState.For(state).Data, options);

    public void ReadSection(SimulationState state, JsonElement payload, JsonSerializerOptions options) =>
        NarrativeState.For(state).Data = payload.Deserialize<NarrativeData>(options)
            ?? throw new InvalidDataException("Narrative data missing.");
}

public sealed record ChooseEventOptionCommand(EntityId Issuer, long InstanceId, string OptionId) : IEntityCommand
{
    public string? Validate(SimulationState state)
    {
        var narrative = NarrativeState.For(state);
        var decision = narrative.Data.Open.Find(item => item.View.InstanceId == InstanceId)?.View;
        if (decision == null || decision.CountryId != Issuer.Value || narrative.Selections.ContainsKey(InstanceId))
        {
            return "This decision is not pending for your country.";
        }

        return !string.IsNullOrWhiteSpace(OptionId) && decision.Options.ContainsKey(OptionId)
            ? null : "Unknown event option.";
    }

    public void Apply(SimulationState state) => NarrativeState.For(state).Selections.Add(InstanceId, OptionId);
}
