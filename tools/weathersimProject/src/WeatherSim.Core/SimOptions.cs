namespace WeatherSim;

/// <summary>Switches for the cause behind each effect. Turn one off and the effect should disappear.</summary>
public sealed record SimOptions
{
    /// <summary>Coriolis effect on the air and the sea.</summary>
    public bool Rotation { get; init; } = true;
    /// <summary>Degrees. 0 removes the seasons.</summary>
    public float AxialTilt { get; init; } = 23.44f;
    public bool RemoveAllMountains { get; init; }
    public HashSet<string> RemovedRanges { get; init; } = [];
    /// <summary>Wind-driven ocean currents. Off = the sea only stores heat in place.</summary>
    public bool OceanCurrents { get; init; } = true;
    /// <summary>
    /// An assumption, not an outcome: the North Atlantic is salty enough for its cold water to sink. Salt is not simulated,
    /// so <see cref="Layers.AtlanticSinking"/> is told where this happens. What it does to the Gulf Stream and to Norway is an outcome.
    /// </summary>
    public bool AtlanticSinking { get; init; } = true;
    /// <summary>Coriolis strength in the ocean varies with latitude. This is what pushes currents to western shores.</summary>
    public bool OceanBetaEffect { get; init; } = true;
    /// <summary>Water world with no continents.</summary>
    public bool AllOcean { get; init; }
    public int Seed { get; init; } = 1;
    public DateTime Start { get; init; } = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
}
