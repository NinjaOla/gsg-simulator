namespace SimEngine.Contracts;

/// <summary>
/// A country's synced read model: stable identity plus the dynamic treasury
/// balance. Part of <see cref="SessionSnapshot"/>; per-tick changes arrive as
/// <see cref="CountryTreasuryDelta"/> over the session stream.
/// </summary>
public sealed record CountryState
{
    /// <summary>Selection key supplied by the server, null for non-playable countries.</summary>
    public uint? ControllableEntityId { get; init; }

    /// <summary>Stable short identifier (e.g. "DEU").</summary>
    public string Tag { get; init; } = string.Empty;

    /// <summary>Localisation-friendly display name.</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>Treasury balance in fixed-point (divide by 100 for display units).</summary>
    public long FundsE2 { get; init; }

    /// <summary>Number of provinces the country owns.</summary>
    public int ProvinceCount { get; init; }
}
