using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using SimEngine.Ids;
using SimEngine.State.Serialization;

namespace SimEngine.State.Movement;

public readonly record struct GroundUnit(EntityId Owner, GroundPoint Origin, ImmutableArray<GroundLeg> Route, int Index = 0, long Elapsed = 0)
{
    [JsonIgnore] public bool Moving => Index < Route.Length;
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
        return index == Route.Length ? new(Owner, origin, []) : new(Owner, origin, Route, index, remaining);
    }
}

public sealed class GroundUnitCodec : IComponentSectionCodec
{
    private sealed record Entry(EntityId Id, GroundUnit Unit);
    public string SectionType => "SimEngine.State.Movement.GroundUnit.v1";
    public JsonElement WriteSection(SimulationState state, JsonSerializerOptions options) =>
        JsonSerializer.SerializeToElement(state.Entities.Query<GroundUnit>().Select(u => new Entry(u.Id, u.Component)), options);

    public void ReadSection(SimulationState state, JsonElement payload, JsonSerializerOptions options)
    {
        foreach (var (id, unit) in payload.Deserialize<Entry[]>(options) ?? throw new InvalidDataException("Missing ground units."))
        {
            if (!unit.Origin.IsValid || unit.Route.IsDefault || unit.Index < 0 || unit.Index > unit.Route.Length ||
                unit.Route.Any(leg => !leg.End.IsValid || leg.DurationTicks <= 0) ||
                unit.Elapsed < 0 || (unit.Moving ? unit.Elapsed >= unit.Route[unit.Index].DurationTicks : unit.Elapsed != 0))
                throw new InvalidDataException($"Invalid position or route for unit {id}.");
            state.Entities.Attach(id, unit);
        }
    }
}
