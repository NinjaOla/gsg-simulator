using System.Text.Json;
using SimEngine.Events;
using SimEngine.Game.Components;
using SimEngine.Game.Economy;
using SimEngine.Game.Population;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.Systems;

namespace SimEngine.Game.Narrative;

internal delegate bool GameplayCondition(SimulationState state, EntityId country);
internal delegate void GameplayAction(ActionBatch batch);

internal sealed class GameplayRegistry
{
    private readonly Dictionary<string, Func<JsonElement, GameplayAction>> _actions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<JsonElement, GameplayCondition>> _conditions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action<IEventBus, Action<EntityId>>> _triggers = new(StringComparer.Ordinal);

    public HashSet<StateKey> Reads { get; } = [ComponentStateKeys.Of<CountryComponent>(),
        .. EconomyVariables.FundsE2.Reads, .. PopulationVariables.TotalPopulation.Reads];
    public HashSet<StateKey> Writes { get; } = [new("game/narrative")];

    public void Action(string name, Func<JsonElement, GameplayAction> bind, params StateKey[] writes) =>
        _actions.Add(name, json =>
        {
            Writes.UnionWith(writes);
            return bind(json);
        });

    public void Trigger<T>(string name, Func<T, EntityId> country) where T : ISimulationEvent =>
        _triggers.Add(name, (bus, enqueue) => bus.Subscribe<T>(fact => enqueue(country(fact))));

    public Action<IEventBus, Action<EntityId>> BindTrigger(string name) =>
        _triggers.TryGetValue(name, out var subscribe) ? subscribe : throw new InvalidDataException($"Unknown trigger '{name}'.");

    public void Condition(string name, Func<JsonElement, GameplayCondition> bind) => _conditions.Add(name, bind);

    public void Comparison(string name, Variable<long> variable) => Condition(name, json =>
    {
        Reads.UnionWith(variable.Reads);
        Fields(json, "operator", "value");
        var value = json.GetProperty("value").GetInt64();
        Func<long, bool> compare = Text(json, "operator") switch
        {
            "gte" => n => n >= value,
            "lte" => n => n <= value,
            "eq" => n => n == value,
            _ => throw new InvalidDataException("Expected gte, lte or eq.")
        };
        return (state, id) => compare(variable.Read(state, id));
    });

    public GameplayAction BindAction(JsonElement json) => Bind(json, _actions);

    public GameplayCondition BindCondition(JsonElement json)
    {
        if (json.TryGetProperty("not", out var child))
        {
            Fields(json, "not");
            var test = BindCondition(child);
            return (state, id) => !test(state, id);
        }

        var all = json.TryGetProperty("all", out var children);
        if (all || json.TryGetProperty("any", out children))
        {
            Fields(json, all ? "all" : "any");
            var tests = children.EnumerateArray().Select(BindCondition).ToArray();
            return (state, id) => all ? tests.All(test => test(state, id)) : tests.Any(test => test(state, id));
        }

        return Bind(json, _conditions);
    }

    private static T Bind<T>(JsonElement json, Dictionary<string, Func<JsonElement, T>> handlers)
    {
        var type = Text(json, "type");
        return handlers.TryGetValue(type, out var bind)
            ? bind(json)
            : throw new InvalidDataException($"Unknown gameplay capability '{type}'.");
    }

    internal static string Text(JsonElement json, string field) =>
        json.GetProperty(field).GetString() is { } value && !string.IsNullOrWhiteSpace(value)
            ? value : throw new InvalidDataException($"Expected nonblank '{field}'.");

    internal static void Fields(JsonElement json, params string[] allowed)
    {
        foreach (var field in json.EnumerateObject())
        {
            if (field.Name != "type" && !allowed.Contains(field.Name, StringComparer.Ordinal))
            {
                throw new InvalidDataException($"Unexpected field '{field.Name}'.");
            }
        }
    }
}

/// <summary>Project changes first so a rejected effect cannot leave a partial payment or announcement.</summary>
internal sealed class ActionBatch(SimulationState state, EntityId country, DateTimeOffset date, long instanceId,
    long chainId, IEventBus events)
{
    private readonly List<Action> _changes = [];
    private readonly Dictionary<Type, object> _projected = [];
    public EntityId Country => country;
    public DateTimeOffset Date => date;
    public long InstanceId => instanceId;
    public long ChainId => chainId;
    public NarrativeState Narrative => NarrativeState.For(state);

    public NarrativeArguments Capture()
    {
        var host = state.Entities.GetRef<CountryComponent>(country);
        return new(host.Tag, host.DisplayName, EconomyVariables.FundsE2.Read(state, country),
            PopulationVariables.TotalPopulation.Read(state, country));
    }

    public void Stage(Action change) => _changes.Add(change);

    public void Announce(string key)
    {
        var news = new NarrativeNews(InstanceId, Date, key, Capture());
        Stage(() =>
        {
            Narrative.Publish(news);
            events.Publish(news);
        });
    }

    public void Update<T>(Func<T, T> change) where T : struct
    {
        var current = _projected.TryGetValue(typeof(T), out var previous)
            ? (T)previous : state.Entities.GetRef<T>(country);
        var next = change(current);
        _projected[typeof(T)] = next;
        Stage(() => state.Entities.GetRef<T>(country) = next);
    }

    public void Commit()
    {
        foreach (var change in _changes)
        {
            change();
        }
    }
}
