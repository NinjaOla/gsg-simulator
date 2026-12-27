namespace SimEngine.Contracts;

/// <summary>
/// Parameters for creating a new game through the lobby. The lobby generates
/// the session id; the caller only chooses the world, start date, and seed.
/// </summary>
public sealed record CreateGameRequest
{
    /// <summary>Display name for the game shown in the lobby.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Stable catalog id of the world to load (see <c>ListWorldsAsync</c>).</summary>
    public string WorldId { get; init; } = string.Empty;

    /// <summary>Ids of the add-ons to load on top of the world, in order: the last one wins.</summary>
    public string[] AddOns { get; init; } = [];

    /// <summary>Simulation start date.</summary>
    public DateTimeOffset StartDate { get; init; }

    /// <summary>Deterministic PRNG seed.</summary>
    public ulong Seed { get; init; }

    /// <summary>
    /// Uses the physical weather simulation (WeatherSim) instead of the world's own weather model. Only for
    /// worlds with <see cref="WorldOption.SupportsPhysicalWeather"/>. Cannot be changed later.
    /// Ignored if the server decides: see <see cref="WorldOption.AlwaysPhysicalWeather"/>.
    /// </summary>
    public bool PhysicalWeather { get; init; }
}
