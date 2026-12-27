namespace SimEngine.Contracts;

/// <summary>
/// Summary of a game session, returned after initialization. Enough for a
/// client to render a lobby/loading line without touching engine state.
/// </summary>
public sealed record SessionInfo
{
    /// <summary>Display name of the loaded world.</summary>
    public string WorldName { get; init; } = string.Empty;

    /// <summary>Stable world id; clients load this world's static data locally.</summary>
    public string WorldId { get; init; } = string.Empty;

    /// <summary>The add-ons in this game, in order. Clients load the same ones.</summary>
    public string[] AddOns { get; init; } = [];

    /// <summary>Every pack in this game as <c>id@version</c>, so that a client can name the ones it lacks.</summary>
    public string[] Packs { get; init; } = [];

    /// <summary>The session's authoritative content hash, checked on join.</summary>
    public string ContentHash { get; init; } = string.Empty;

    /// <summary>Current tick number (0 for a fresh game).</summary>
    public long TickNumber { get; init; }

    /// <summary>Current simulation date.</summary>
    public DateTimeOffset CurrentDate { get; init; }

    /// <summary>Number of provinces in the world.</summary>
    public int ProvinceCount { get; init; }

    /// <summary>Number of undirected adjacency edges in the world.</summary>
    public int AdjacencyEdgeCount { get; init; }

    /// <summary>The game runs the physical weather simulation, so weather maps can be requested.</summary>
    public bool PhysicalWeather { get; init; }
}
