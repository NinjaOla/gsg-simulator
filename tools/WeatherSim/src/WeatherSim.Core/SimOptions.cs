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
    /// <summary>
    /// An assumption, not an outcome: the real Kuroshio and Gulf Stream shoot away from the coast near 35 N because of their own momentum,
    /// which cells 200 km wide cannot show. Off = they hug the coast up to 45 N and the sea off Japan and New England is 10 C too warm.
    /// </summary>
    public bool CurrentsLeaveCoast { get; init; } = true;
    /// <summary>Coriolis strength in the ocean varies with latitude. This is what pushes currents to western shores.</summary>
    public bool OceanBetaEffect { get; init; } = true;
    /// <summary>The Caspian Sea, the Great Lakes, Lake Victoria and others. Off = dry land. Changes the subcells, so a saved world only loads with the same setting.</summary>
    public bool Lakes { get; init; } = true;
    /// <summary>Water world with no continents.</summary>
    public bool AllOcean { get; init; }
    /// <summary>
    /// Runs the slow layers (vegetation, warm sea layer, sea ice, ocean currents) every hour instead of once a day. Their rates per day stay
    /// the same, but the sea is now stirred by each hour's wind and sun instead of the day's average, which makes the stirred layer a little deeper.
    /// Can be switched while running.
    /// </summary>
    public bool EverythingHourly { get; init; }
    /// <summary>
    /// Adds hurricanes, which are too small for the cells: <see cref="Layers.HurricaneLayer"/> starts them where the simulated sea and air allow it
    /// and follows them. Can be switched while running. Active storms are not kept in a saved world.
    /// </summary>
    public bool Hurricanes { get; init; }
    /// <summary>
    /// Random earthquakes at sea along the plate edges, with tsunamis, and random volcanic eruptions. Each zone has its own chances, in Data/zones.csv.
    /// Can be switched while running. Events set off by hand work either way.
    /// </summary>
    public bool Quakes { get; init; }
    /// <summary>1 = as often as in nature. 10 = ten times more often.</summary>
    public float QuakeRate { get; init; } = 1;
    public int Seed { get; init; } = 1;
    public DateTime Start { get; init; } = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
}
