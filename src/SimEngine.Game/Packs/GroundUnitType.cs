using SimEngine.State.Movement;

namespace SimEngine.Game.Packs;

public sealed record GroundUnitType(decimal RoadSpeed, decimal OffRoadSpeed, int Attack, int Defense, int SupplyDemand)
{
    internal static IReadOnlyDictionary<string, GroundUnitType> Build(LayeredRecord record)
    {
        var types = record.Build(LayerJson.Default.OrderedDictionaryStringGroundUnitType);
        if (!types.ContainsKey(GroundUnit.DefaultType))
            throw PackContent.Invalid(record, GroundUnit.DefaultType, "is required for ground units.");
        foreach (var (id, type) in types)
        {
            PackFiles.Identifier(id);
            if (type.RoadSpeed is < 0.01m or > 100 || type.OffRoadSpeed is < 0.01m or > 100)
                throw PackContent.Invalid(record, id, "speed factors must be between 0.01 and 100.");
            if (type.Attack < 0 || type.Defense < 0 || type.SupplyDemand < 0)
                throw PackContent.Invalid(record, id, "attack, defense and supply demand must be non-negative.");
        }
        return types.AsReadOnly<string, GroundUnitType>();
    }
}
