using System.Text.Json;
using System.Text.Json.Serialization;
using SimEngine.Events;
using SimEngine.Game.Economy;
using SimEngine.Game.Population;
using SimEngine.Ids;

namespace SimEngine.Game.Narrative;

internal sealed record EventPack(int SchemaVersion, Dictionary<string, string> Strings, EventSpec[] Events);
internal sealed record TriggerSpec(string Type, int Interval = 1, int Offset = 0, decimal Chance = 1);
internal sealed record OptionSpec(string Id, string Text, JsonElement[] Effects, int AiWeight = 1);
internal sealed record EventSpec(string Id, TriggerSpec Trigger, string Scope = "country",
    JsonElement? Conditions = null, int CooldownDays = 0, JsonElement[]? Effects = null,
    string? Text = null, OptionSpec[]? Options = null, int TimeoutDays = 30, string? DefaultOption = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true, AllowDuplicateProperties = false)]
[JsonSerializable(typeof(EventPack))]
internal sealed partial class EventJson : JsonSerializerContext;

internal sealed record Choice(string Text, int Weight, GameplayAction[] Effects);
internal sealed record Story(EventSpec Spec, GameplayCondition Eligible, GameplayAction[] Effects,
    string Message, Dictionary<string, Choice> Choices, Action<IEventBus, Action<EntityId>>? Subscribe);

internal sealed class EventCatalog
{
    private readonly Dictionary<string, string> _strings = new(StringComparer.Ordinal);
    private readonly HashSet<string> _references = new(StringComparer.Ordinal);
    public GameplayRegistry Registry { get; } = new();
    public SortedDictionary<string, Story> Stories { get; } = new(StringComparer.Ordinal);

    public static string[] Files() =>
        Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Worlds", "events"), "*.json")
            .Order(StringComparer.Ordinal).ToArray();

    public static EventCatalog Load(IEnumerable<string> files)
    {
        var catalog = new EventCatalog();
        var packs = new List<(string File, EventPack Pack)>();
        foreach (var file in files)
        {
            try
            {
                var pack = JsonSerializer.Deserialize(File.ReadAllBytes(file), EventJson.Default.EventPack);
                if (pack is not { SchemaVersion: 1 })
                {
                    throw new InvalidDataException("Expected event schemaVersion 1.");
                }

                foreach (var (key, value) in pack.Strings)
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(key);
                    ArgumentException.ThrowIfNullOrWhiteSpace(value);
                    catalog._strings.Add(key, value);
                }

                packs.Add((file, pack));
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidDataException)
            {
                throw new InvalidDataException($"Invalid event pack '{file}': {ex.Message}", ex);
            }
        }

        foreach (var (file, pack) in packs)
        {
            foreach (var spec in pack.Events)
            {
                try
                {
                    ArgumentNullException.ThrowIfNull(spec);
                    catalog.Add(spec);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidDataException
                    or InvalidOperationException or KeyNotFoundException or FormatException)
                {
                    throw new InvalidDataException($"Invalid event '{spec?.Id}' in '{file}': {ex.Message}", ex);
                }
            }
        }

        foreach (var id in catalog._references)
        {
            if (!catalog.Stories.ContainsKey(id))
            {
                throw new InvalidDataException($"Unknown follow-up event '{id}'.");
            }
        }

        return catalog;
    }

    private EventCatalog()
    {
        EconomyActions.Register(Registry);
        Registry.Comparison("population.total", PopulationVariables.TotalPopulation);
        Registry.Condition("event.has_flag", json =>
        {
            GameplayRegistry.Fields(json, "flag");
            var flag = GameplayRegistry.Text(json, "flag");
            return (state, id) => NarrativeState.For(state).Data.Flags.Contains($"{id.Value}:{flag}");
        });
        Registry.Action("event.set_flag", json => Flag(json, true));
        Registry.Action("event.clear_flag", json => Flag(json, false));
        Registry.Action("event.publish_news", json =>
        {
            GameplayRegistry.Fields(json, "text");
            var text = _strings[GameplayRegistry.Text(json, "text")];
            return batch => batch.Announce(text);
        });
        Registry.Action("event.schedule", json =>
        {
            GameplayRegistry.Fields(json, "event", "delayDays");
            var id = GameplayRegistry.Text(json, "event");
            _references.Add(id);
            var delay = json.GetProperty("delayDays").GetInt32();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(delay);
            return batch =>
            {
                var next = new ScheduledStory(id, batch.Country.Value, batch.Date.AddDays(delay), batch.ChainId);
                batch.Stage(() => batch.Narrative.Data.Scheduled.Add(next));
            };
        });
    }

    private static GameplayAction Flag(JsonElement json, bool set)
    {
        GameplayRegistry.Fields(json, "flag");
        var name = GameplayRegistry.Text(json, "flag");
        return batch => batch.Stage(() =>
        {
            var key = $"{batch.Country.Value}:{name}";
            var flags = batch.Narrative.Data.Flags;
            if (set)
            {
                flags.Add(key);
            }
            else
            {
                flags.Remove(key);
            }
        });
    }

    private void Add(EventSpec spec)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Id);
        var trigger = spec.Trigger;
        ArgumentNullException.ThrowIfNull(trigger);
        if (trigger.Interval < 1 || trigger.Offset < 0 || trigger.Offset >= trigger.Interval
            || trigger.Chance is < 0 or > 1 || spec.CooldownDays < 0 || spec.TimeoutDays < 1
            || spec.Scope is not ("country" or "random_country"))
        {
            throw new InvalidDataException($"Invalid timing or scope for '{spec.Id}'.");
        }

        var calendar = trigger.Type is "yearly" or "monthly";
        if (!calendar && (spec.Scope != "country" || trigger.Interval != 1))
        {
            throw new InvalidDataException($"Only calendar events support intervals and random scopes: '{spec.Id}'.");
        }

        var subscribe = calendar || trigger.Type == "triggered_only" ? null : Registry.BindTrigger(trigger.Type);
        var choices = new Dictionary<string, Choice>(StringComparer.Ordinal);
        foreach (var option in spec.Options ?? [])
        {
            ArgumentNullException.ThrowIfNull(option);
            ArgumentException.ThrowIfNullOrWhiteSpace(option.Id);
            ArgumentOutOfRangeException.ThrowIfNegative(option.AiWeight);
            choices.Add(option.Id, new Choice(_strings[option.Text], option.AiWeight,
                option.Effects.Select(Registry.BindAction).ToArray()));
        }

        var automatic = spec.Effects is { Length: > 0 } && spec.Options == null
            && spec.DefaultOption == null && spec.Text == null;
        var decision = spec.Effects == null && spec.Text != null
            && spec.DefaultOption != null && choices.ContainsKey(spec.DefaultOption);
        if (!automatic && !decision)
        {
            throw new InvalidDataException($"'{spec.Id}' needs effects or a decision with text and a valid defaultOption.");
        }

        Stories.Add(spec.Id, new Story(spec,
            spec.Conditions is { } conditions ? Registry.BindCondition(conditions) : static (_, _) => true,
            (spec.Effects ?? []).Select(Registry.BindAction).ToArray(),
            spec.Text == null ? "" : _strings[spec.Text], choices, subscribe));
    }
}
