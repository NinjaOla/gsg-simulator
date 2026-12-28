using System.Text.Json;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Movement;
using SimEngine.State.Serialization;

namespace SimEngine.Game.Units;

internal sealed class GroundCombatCodec : IStateSectionCodec
{
    public string SectionType => "SimEngine.Game.GroundCombat.v1";
    public bool IsRequired => true;
    public JsonElement WriteSection(SimulationState state, JsonSerializerOptions options) =>
        JsonSerializer.SerializeToElement(state.GetOrCreateExtension<GroundCombat>().Damaged, options);

    public void ReadSection(SimulationState state, JsonElement payload, JsonSerializerOptions options)
    {
        var combat = state.GetOrCreateExtension<GroundCombat>();
        foreach (var (id, strength) in payload.Deserialize<Dictionary<uint, int>>(options)
            ?? throw new InvalidDataException("Missing ground combat state."))
        {
            if (strength is < 1 or >= 100 || !state.Entities.Has<GroundUnit>(new EntityId(id)))
                throw new InvalidDataException($"Invalid strength for unit {id}.");
            combat.Damaged.Add(id, strength);
        }
    }
}
