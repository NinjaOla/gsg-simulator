using SimEngine.Events;
using SimEngine.Game.Components;
using SimEngine.Ids;
using SimEngine.Random;
using SimEngine.State;
using SimEngine.Systems;
using SimEngine.Time;

namespace SimEngine.Game.Narrative;

internal sealed class NarrativeSystem(EventCatalog catalog) : ISimulationSystem
{
    public string Name => "Narrative";
    public string Key => "game.narrative.v1";
    public TickCadence Cadence => TickCadence.EveryTick;
    public int Order => 30;
    public IReadOnlyCollection<StateKey> Reads => catalog.Registry.Reads;
    public IReadOnlyCollection<StateKey> Writes => catalog.Registry.Writes;

    public void Initialize(SimulationState state, IEventBus events)
    {
        var data = NarrativeState.For(state).Data;
        foreach (var item in data.Scheduled)
        {
            if (!catalog.Stories.ContainsKey(item.StoryId))
            {
                throw new InvalidDataException($"Missing saved event definition '{item.StoryId}'.");
            }
        }

        foreach (var item in data.Open)
        {
            if (!catalog.Stories.TryGetValue(item.StoryId, out var story) || story.Choices.Count == 0
                || !story.Choices.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(item.View.Options.Keys))
            {
                throw new InvalidDataException($"Invalid saved decision for '{item.StoryId}'.");
            }
        }

        foreach (var (id, story) in catalog.Stories)
        {
            story.Subscribe?.Invoke(events, country =>
                data.Scheduled.Add(new ScheduledStory(id, country.Value, DateTimeOffset.MinValue, 0)));
        }
    }

    public void Execute(in SimulationContext ctx)
    {
        var narrative = NarrativeState.For(ctx.State);
        var data = narrative.Data;
        var now = ctx.TickEnd;
        if (data.Open.Count != 0)
        {
            foreach (var pending in data.Open.ToArray())
            {
                Resolve(ctx, narrative, pending);
            }
        }

        if (data.Scheduled.Count != 0)
        {
            // Facts may originate in parallel batches. Never derive RNG order from delivery order.
            var due = data.Scheduled.Where(item => item.Due <= now)
                .OrderBy(item => item.Due).ThenBy(item => item.StoryId, StringComparer.Ordinal)
                .ThenBy(item => item.CountryId).ThenBy(item => item.ChainId).Take(1024).ToArray();
            foreach (var item in due)
            {
                data.Scheduled.Remove(item);
                var story = catalog.Stories[item.StoryId];
                var country = new EntityId(item.CountryId);
                if (Eligible(ctx.State, story, country, now))
                {
                    Start(ctx, story, country, item.ChainId);
                }
            }
        }

        if (!TickScheduler.IsMonthlyBoundary(ctx.TickStart, now))
        {
            return;
        }

        foreach (var story in catalog.Stories.Values)
        {
            var trigger = story.Spec.Trigger;
            var period = trigger.Type switch
            {
                "yearly" when ctx.TickStart.Year != now.Year => now.Year,
                "monthly" => now.Year * 12 + now.Month - 1,
                _ => -1
            };
            if (period < 0 || period % trigger.Interval != trigger.Offset)
            {
                continue;
            }

            var state = ctx.State;
            var countries = state.Entities.Query<CountryComponent>().Select(pair => pair.Id)
                .Where(id => Eligible(state, story, id, now)).Order().ToArray();
            if (story.Spec.Scope == "random_country" && countries.Length > 0)
            {
                Start(ctx, story, countries[ctx.Random.NextInt32(0, countries.Length)], 0);
            }
            else
            {
                foreach (var country in countries)
                {
                    Start(ctx, story, country, 0);
                }
            }
        }
    }

    private static bool Eligible(SimulationState state, Story story, EntityId country, DateTimeOffset now)
    {
        var data = NarrativeState.For(state).Data;
        return state.Entities.Has<CountryComponent>(country)
            && (!data.Cooldowns.TryGetValue($"{country.Value}:{story.Spec.Id}", out var until) || now >= until)
            && !data.Open.Any(item => item.View.CountryId == country.Value && item.StoryId == story.Spec.Id)
            && story.Eligible(state, country);
    }

    private void Start(in SimulationContext ctx, Story story, EntityId country, long chainId)
    {
        var spec = story.Spec;
        if (spec.Trigger.Chance < 1 && ctx.Random.NextUnitDecimal() >= spec.Trigger.Chance)
        {
            return;
        }

        var narrative = NarrativeState.For(ctx.State);
        var data = narrative.Data;
        var id = data.NextId++;
        var now = ctx.TickEnd;
        if (chainId == 0)
        {
            chainId = id;
        }

        var batch = new ActionBatch(ctx.State, country, now, id, chainId, ctx.Events);
        if (story.Choices.Count == 0)
        {
            Apply(batch, story.Effects);
        }
        else
        {
            var view = new NarrativeDecision(id, country.Value, batch.Format(story.Message), now.AddDays(spec.TimeoutDays),
                story.Choices.ToDictionary(pair => pair.Key, pair => batch.Format(pair.Value.Text), StringComparer.Ordinal));
            var pending = new OpenDecision(spec.Id, chainId, view);
            data.Open.Add(pending);
            Resolve(ctx, narrative, pending);
        }

        if (spec.CooldownDays > 0)
        {
            data.Cooldowns[$"{country.Value}:{spec.Id}"] = now.AddDays(spec.CooldownDays);
        }
    }

    private void Resolve(in SimulationContext ctx, NarrativeState narrative, OpenDecision pending)
    {
        var view = pending.View;
        var story = catalog.Stories[pending.StoryId];
        var country = new EntityId(view.CountryId);
        var selected = narrative.Selections.Remove(view.InstanceId, out var option);
        if (!ctx.State.Entities.Has<CountryComponent>(country) || !story.Eligible(ctx.State, country))
        {
            narrative.Data.Open.Remove(pending);
            if (selected)
            {
                ctx.Events.Publish(new EntityCommandRejected(country, "Event conditions no longer hold."));
            }
            return;
        }

        if (!selected && ctx.TickEnd < view.Deadline && narrative.PlayerCountries.Contains(view.CountryId))
        {
            return;
        }

        option ??= ctx.TickEnd >= view.Deadline ? story.Spec.DefaultOption! : Pick(story, ctx.Random);
        var batch = new ActionBatch(ctx.State, country, ctx.TickEnd, view.InstanceId, pending.ChainId, ctx.Events);
        Apply(batch, story.Choices[option].Effects);
        narrative.Data.Open.Remove(pending);
    }

    private static string Pick(Story story, IDeterministicRandom random)
    {
        var total = story.Choices.Values.Sum(choice => (long)choice.Weight);
        if (total == 0)
        {
            return story.Spec.DefaultOption!;
        }

        var roll = random.NextInt64(0, total);
        foreach (var (id, choice) in story.Choices)
        {
            roll -= choice.Weight;
            if (roll < 0)
            {
                return id;
            }
        }

        throw new InvalidOperationException("Invalid event option weights.");
    }

    private static void Apply(ActionBatch batch, GameplayAction[] effects)
    {
        foreach (var effect in effects)
        {
            effect(batch);
        }

        batch.Commit();
    }
}
