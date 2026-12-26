using SimEngine.Ids;

namespace SimEngine.Game.Seeding;

public sealed record CountryDefinition(
    string Tag,
    string DisplayName,
    ProvinceId CapitalProvinceId,
    IReadOnlyList<ProvinceId> OwnedProvinceIds)
{
    /// <summary>Starting balance, if it differs from the rule for all countries.</summary>
    public long? TreasuryE2 { get; init; }
}
