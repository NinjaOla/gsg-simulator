using System.Text.Json;
using SimEngine.Ids;
using SimEngine.State.Serialization;

namespace SimEngine.State.Movement;

public sealed class MovementComponentCodec : IComponentSectionCodec
{
    public string SectionType => "SimEngine.State.Movement.MovementComponent";

    public JsonElement WriteSection(SimulationState state, JsonSerializerOptions options) =>
        JsonSerializer.SerializeToElement(state.Entities.Query<MovementComponent>()
            .Select(e => new Entry(e.Id, e.Component)), options);

    public void ReadSection(SimulationState state, JsonElement payload, JsonSerializerOptions options)
    {
        var entries = payload.Deserialize<Entry[]>(options)
            ?? throw new InvalidDataException("Missing movement data.");
        foreach (var entry in entries)
            state.Entities.Attach(entry.Id, entry.Movement);
    }

    private sealed record Entry(EntityId Id, MovementComponent Movement);
}
