using System.Text.Json.Serialization;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Components;
using SimEngine.State.Loading;
using SimEngine.State.Movement;
using SimEngine.Game.Weather;

namespace SimEngine.Game.Worlds;

/// <summary>How a 3D client draws a body without a map. Never affects the simulation or the content hash.</summary>
/// <param name="Position">Where the globe is shown relative to the home body. Unrelated to travel distances.</param>
public sealed record BodyLook(float[] Position, string Low, string High, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PolarCap = null, int Craters = 0, int Seed = 1);

/// <summary>The contents of <c>bodies/&lt;id&gt;/body.json</c>. Once loaded, the file names are full paths.</summary>
/// <param name="YearDays">Length of the year in days of 24 hours. The calendar of the game stays Earth's.</param>
/// <param name="Gateway">The province where lanes arrive, or null for the lowest ID. A body without a map has only one.</param>
public sealed record BodySpec(string Name, int RadiusKm, uint? Gateway = null, BodyLook? Look = null,
    int YearDays = WeatherSim.YearPart.Earth)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Provinces { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PhysicalLand { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PopulationGrid { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? AgeProfiles { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Rivers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Roads { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Cities { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Railways { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Airports { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Ports { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Impassable { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool GroundUnits { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Climate { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Marine { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SimulatedWeather { get; init; }
}
public sealed record LaneSpec(string From, string To, int DistanceKm, int Zones);

/// <summary>The contents of <c>universe.json</c>.</summary>
public sealed record UniverseSpec(string Home, string[] Bodies, SortedDictionary<string, LaneSpec>? Lanes = null);

/// <summary>A universe and its listed bodies, without lanes to bodies that are not listed.</summary>
public sealed record UniverseFiles(UniverseSpec Universe, SortedDictionary<string, BodySpec> Bodies);

public sealed record CelestialBody(string Id, string Name, ProvinceId Gateway, int RadiusKm, BodyLook? Look, bool IsHome);

public sealed class Universe
{
    /// <summary>
    /// Files number each body's provinces separately. The engine needs one number per province, so the
    /// provinces of body <c>i</c> in <see cref="Bodies"/> start after <c>i * ProvincesPerBody</c>.
    /// Home is body 0 and keeps the numbers in its files.
    /// </summary>
    public const uint ProvincesPerBody = 1_000_000;
    public static bool IsHome(ProvinceId province) => province.Value < ProvincesPerBody;

    /// <summary>The home body first, then the others in file order.</summary>
    public IReadOnlyList<CelestialBody> Bodies { get; }
    public CelestialBody Home => Bodies[0];
    public MovementNetwork Network { get; }

    internal Universe(UniverseFiles files)
    {
        var (spec, bodies) = files;
        Bodies = [.. spec.Bodies.OrderBy(id => id != spec.Home).Select((id, i) =>
            new CelestialBody(id, bodies[id].Name, new ProvinceId(checked((uint)i * ProvincesPerBody + (bodies[id].Gateway ?? 1))), bodies[id].RadiusKm, bodies[id].Look, id == spec.Home))];
        try
        {
            Network = new MovementNetwork(MovementDomain.Space, spec.Lanes!.Values.Select(l =>
                new TravelLink(Gateway(l.From), Gateway(l.To), l.DistanceKm, l.Zones)));
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException($"Invalid lane in universe.json: {ex.Message}", ex);
        }
    }

    public ProvinceId Gateway(string body) => Bodies.FirstOrDefault(b => b.Id == body) is { } value
        ? value.Gateway
        : throw new InvalidDataException($"Unknown celestial body '{body}'.");

    public string BodyOf(ProvinceId province) =>
        Bodies[(int)(province.Value / ProvincesPerBody)].Id;

    /// <summary>Checks the listed bodies, and leaves out the others and the lanes to them.</summary>
    /// <param name="defined">Every body that has a file, listed or not.</param>
    /// <param name="universeFile">Named in errors, like the result of <paramref name="bodyFile"/>.</param>
    internal static UniverseFiles Check(UniverseSpec spec, IReadOnlyDictionary<string, BodySpec> defined,
        string universeFile, Func<string, string> bodyFile)
    {
        if (!spec.Bodies.Contains(spec.Home) || spec.Bodies.Distinct(StringComparer.Ordinal).Count() != spec.Bodies.Length)
            throw new InvalidDataException($"{universeFile}: bodies must list the home body '{spec.Home}', and each body once.");

        var bodies = new SortedDictionary<string, BodySpec>(StringComparer.Ordinal);
        foreach (var id in spec.Bodies)
        {
            if (!defined.TryGetValue(id, out var body))
                throw new InvalidDataException($"{universeFile}: body '{id}' has no body.json.");
            if (string.IsNullOrWhiteSpace(body.Name) || body.RadiusKm <= 0)
                throw new InvalidDataException($"{bodyFile(id)}: name and radiusKm are required.");
            if (id != spec.Home && body.Gateway != null)
                throw new InvalidDataException($"{bodyFile(id)}: a body without a map has no gateway to choose.");
            if (body.Look is null ? id != spec.Home : !IsValid(body.Look))
                throw new InvalidDataException(
                    $"{bodyFile(id)}: every body except home needs a look with a position of three numbers and #RRGGBB colours.");
            if (id == spec.Home ? body.Provinces is null
                : body is not { Provinces: null, PhysicalLand: null, PopulationGrid: null, AgeProfiles: null, Rivers: null, Roads: null, Cities: null,
                    Railways: null, Airports: null, Ports: null, Impassable: null, GroundUnits: false, Climate: null, Marine: null, SimulatedWeather: false })
                throw new InvalidDataException($"{bodyFile(id)}: " + (id == spec.Home ? "the home body needs provinces." :
                    "only the home body can have a map, climate or weather so far."));
            if (body is { PopulationGrid: not null, PhysicalLand: null })
                throw new InvalidDataException($"{bodyFile(id)}: populationGrid requires physicalLand.");
            if (body is { AgeProfiles: not null, PopulationGrid: null })
                throw new InvalidDataException($"{bodyFile(id)}: ageProfiles requires an assigned populationGrid.");
            if (body is { SimulatedWeather: true, Climate: null })
                throw new InvalidDataException($"{bodyFile(id)}: simulatedWeather requires a climate.");
            if (body.YearDays is < 30 or > 5000)
                throw new InvalidDataException($"{bodyFile(id)}: yearDays must be 30 to 5000.");
            if (body.SimulatedWeather && body.RadiusKm is < SimulatedWeatherSettings.MinRadiusKm or > SimulatedWeatherSettings.MaxRadiusKm)
                throw new InvalidDataException($"{bodyFile(id)}: simulatedWeather needs a radiusKm of {SimulatedWeatherSettings.MinRadiusKm} to {SimulatedWeatherSettings.MaxRadiusKm}.");
            bodies.Add(id, body);
        }

        var lanes = new SortedDictionary<string, LaneSpec>(StringComparer.Ordinal);
        foreach (var (id, lane) in spec.Lanes ?? [])
        {
            // A body can be defined without being in this universe; a misspelled one is an error.
            foreach (var end in new[] { lane.From, lane.To })
                if (!defined.ContainsKey(end))
                    throw new InvalidDataException($"{universeFile}: lane '{id}' leads to undefined body '{end}'.");
            if (bodies.ContainsKey(lane.From) && bodies.ContainsKey(lane.To))
                lanes.Add(id, lane);
        }
        return new UniverseFiles(spec with { Lanes = lanes }, bodies);
    }

    private static bool IsValid(BodyLook look) =>
        look.Position.Length == 3 && look.Position.All(float.IsFinite) && look.Craters is >= 0 and <= 10_000 &&
        IsColour(look.Low) && IsColour(look.High) && (look.PolarCap is null || IsColour(look.PolarCap));

    internal static bool IsColour(string value) =>
        value.Length == 7 && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit);

    internal WorldLoadResult AddSurfaces(WorldLoadResult home)
    {
        var provinces = home.Provinces.ToList();
        var graph = new AdjacencyGraph.Builder();
        foreach (var province in home.Provinces)
        {
            var id = province.ProvinceId;
            graph.AddProvince(id);
            foreach (var neighbor in home.Adjacency.NeighborsOf(id))
                if (id < neighbor)
                    graph.AddUndirectedEdge(id, neighbor);
        }
        foreach (var body in Bodies.Where(b => !b.IsHome))
        {
            provinces.Add(new ProvinceSeed(body.Gateway, body.Name, Terrain.Land, 0, 0, 0));
            graph.AddProvince(body.Gateway);
        }
        return new WorldLoadResult(provinces, graph.Build());
    }
}
