using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using SimEngine.Ids;
using SimEngine.State.Serialization;

namespace SimEngine.State.Movement;

[method: JsonConstructor]
public readonly record struct GroundUnit(EntityId Owner, GroundPoint Origin, ImmutableArray<GroundLeg> Route,
    int Index = 0, long Elapsed = 0, string TypeId = GroundUnit.DefaultType)
{
    public const string DefaultType = "infantry";
    [JsonIgnore] public bool Moving => Index < Route.Length;
    [JsonIgnore] public TimeSpan Remaining => TimeSpan.FromTicks(Route.Skip(Index).Sum(leg => leg.DurationTicks) - Elapsed);
    [JsonIgnore] public GroundPoint Position
    {
        get
        {
            if (!Moving) return Origin;
            var leg = Route[Index];
            var fraction = (double)Elapsed / leg.DurationTicks;
            return new(Origin.Longitude + (leg.End.Longitude - Origin.Longitude) * fraction,
                Origin.Latitude + (leg.End.Latitude - Origin.Latitude) * fraction);
        }
    }

    public GroundUnit Stop(GroundMap map)
    {
        if (!Moving) return this;
        var position = Position;
        if (map.CanStand(position)) return AtRest(position);

        // Finish a mapped crossing through the first endpoint on passable land.
        var last = Index;
        while (last < Route.Length - 1 && !map.CanStand(Route[last].End)) last++;
        return this with { Route = Route[Index..(last + 1)], Index = 0 };
    }

    public GroundUnit? Move(GroundRouter router, GroundPoint destination, bool append = false, IReadOnlySet<string>? closed = null)
    {
        var plan = append ? this : Stop(router.Map);
        var start = plan.Moving ? plan.Route[^1].End : plan.Position;
        var legs = router.Route(start, destination, TypeId, closed);
        if (legs is null || (legs.Length == 0 && (append || !plan.Moving))) return null;
        if (legs.Length > 0) legs[^1] = legs[^1] with { Waypoint = true };
        return plan with { Route = [.. plan.Route.AsSpan()[plan.Index..], .. legs], Index = 0 };
    }

    public GroundUnit Reroute(GroundRouter router, IReadOnlySet<string> closed)
    {
        if (!Route.Skip(Index).Any(l => l.LinkId != null && closed.Contains(l.LinkId))) return this;
        var plan = Stop(router.Map);
        foreach (var leg in Route.Skip(Index).Where(l => l.Waypoint))
        {
            if ((plan.Moving ? plan.Route[^1].End : plan.Position) == leg.End) continue;
            if (plan.Move(router, leg.End, append: true, closed) is not { } next) break;
            plan = next;
        }
        return plan;
    }

    public GroundUnit Advance(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        var remaining = checked(Elapsed + duration.Ticks);
        var index = Index;
        var origin = Origin;
        while (index < Route.Length && remaining >= Route[index].DurationTicks)
        {
            remaining -= Route[index].DurationTicks;
            origin = Route[index++].End;
        }
        return index == Route.Length ? AtRest(origin) : this with { Origin = origin, Index = index, Elapsed = remaining };
    }

    private GroundUnit AtRest(GroundPoint point) => this with { Origin = point, Route = [], Index = 0, Elapsed = 0 };
}

public sealed class GroundUnitCodec(GroundRouter? router = null) : IComponentSectionCodec
{
    private sealed record Entry(EntityId Id, GroundUnit Unit);
    public string SectionType => "SimEngine.State.Movement.GroundUnit.v1";
    public JsonElement WriteSection(SimulationState state, JsonSerializerOptions options) =>
        JsonSerializer.SerializeToElement(state.Entities.Query<GroundUnit>().Select(u => new Entry(u.Id, u.Component)), options);

    public void ReadSection(SimulationState state, JsonElement payload, JsonSerializerOptions options)
    {
        foreach (var (id, unit) in payload.Deserialize<Entry[]>(options) ?? throw new InvalidDataException("Missing ground units."))
        {
            if (string.IsNullOrWhiteSpace(unit.TypeId) || router?.Supports(unit.TypeId) == false)
                throw new InvalidDataException($"Unknown ground unit type '{unit.TypeId}' for unit {id}.");
            if (!unit.Origin.IsValid || unit.Route.IsDefault || unit.Index < 0 || unit.Index > unit.Route.Length ||
                unit.Route.Any(leg => !leg.End.IsValid || leg.DurationTicks <= 0) ||
                unit.Elapsed < 0 || (unit.Moving ? unit.Elapsed >= unit.Route[unit.Index].DurationTicks : unit.Elapsed != 0))
                throw new InvalidDataException($"Invalid position or route for unit {id}.");
            state.Entities.Attach(id, unit);
        }
    }
}
