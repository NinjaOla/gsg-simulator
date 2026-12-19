using SimEngine.Ids;
using SimEngine.State;

namespace SimEngine.Systems;

/// <summary>An entity-scoped calculation with the state dependencies needed to schedule it.</summary>
public sealed class Variable<T>
{
    private readonly Func<SimulationState, EntityId, T> _read;

    internal Variable(IEnumerable<StateKey> reads, Func<SimulationState, EntityId, T> read)
    {
        Reads = Array.AsReadOnly(reads.Distinct().ToArray());
        _read = read;
    }

    public IReadOnlyCollection<StateKey> Reads { get; }

    public T Read(SimulationState state, EntityId entity) => _read(state, entity);

    public Variable<TResult> Select<TResult>(Func<T, TResult> project) =>
        new(Reads, (state, id) => project(Read(state, id)));

    /// <summary>Bind once at composition time. Source names determine evaluation order.</summary>
    public Variable<T> WithModifiers(Func<T, T, T> combine, params Modifier<T>[] modifiers)
    {
        if (modifiers.Length == 0)
        {
            return this;
        }

        var ordered = modifiers.OrderBy(m => m.Source, StringComparer.Ordinal).ToArray();
        var sources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var modifier in ordered)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(modifier.Source);
            if (!sources.Add(modifier.Source))
            {
                throw new ArgumentException($"Duplicate modifier source: {modifier.Source}", nameof(modifiers));
            }
        }

        return new(Reads.Concat(ordered.SelectMany(m => m.Amount.Reads)), (state, id) =>
        {
            var value = Read(state, id);
            foreach (var modifier in ordered)
            {
                value = combine(value, modifier.Amount.Read(state, id));
            }

            return value;
        });
    }
}

public sealed record Modifier<T>(string Source, Variable<T> Amount);

public static class Variable
{
    public static Variable<T> FromExtension<TExtension, T>(StateKey key, Func<TExtension, EntityId, T> read)
        where TExtension : class, new() =>
        new([key], (state, id) => read(state.GetOrCreateExtension<TExtension>(), id));

    public static Variable<T> FromComponent<TComponent, T>(Func<TComponent, T> project)
        where TComponent : struct =>
        new([ComponentStateKeys.Of<TComponent>()],
            (state, id) => project(state.Entities.GetRef<TComponent>(id)));

    public static Variable<T> AggregateOutbound<TComponent, T>(
        RelationshipLabel label, T seed, Func<T, TComponent, T> accumulate)
        where TComponent : struct =>
        new([CoreStateKeys.Relationships, ComponentStateKeys.Of<TComponent>()], (state, id) =>
        {
            var result = seed;
            foreach (var target in state.Relationships.GetOutbound(id, label))
            {
                if (state.Entities.TryGet<TComponent>(target, out var component))
                {
                    result = accumulate(result, component);
                }
            }

            return result;
        });
}
