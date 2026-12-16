using SimEngine.State.Movement;
using SimEngine.State.Serialization;

namespace SimEngine.Game.Serialization;

public static class GameCodecs
{
    public static IReadOnlyList<IComponentSectionCodec> All { get; } =
    [
        new CountryComponentCodec(),
        new EconomyComponentCodec(),
        new MovementComponentCodec(),
        new PopulationComponentCodec(),
        new TreasuryComponentCodec(),
    ];
}
