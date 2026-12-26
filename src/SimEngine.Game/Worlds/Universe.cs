using System.Text.Json;
using System.Text.Json.Serialization;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Components;
using SimEngine.State.Loading;
using SimEngine.State.Movement;

namespace SimEngine.Game.Worlds;

/// <summary>How a 3D client draws a body without a map. Never affects the simulation or the content hash.</summary>
/// <param name="Position">Where the globe is shown relative to the home body. Unrelated to travel distances.</param>
public sealed record BodyLook(float[] Position, string Low, string High, string? PolarCap = null, int Craters = 0, int Seed = 1);

/// <summary>The contents of <c>bodies/&lt;id&gt;/body.json</c>.</summary>
/// <param name="Gateway">The body's own province where lanes arrive. A body without a map has only province 1.</param>
public sealed record BodySpec(string Name, int RadiusKm, uint Gateway = 1, BodyLook? Look = null)
{
    // Only packs in the new layout have these: files beside body.json.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Provinces { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PhysicalLand { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Climate { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Marine { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool PhysicalWeather { get; init; }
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

    /// <summary>Everything that affects the simulation, so without <see cref="BodyLook"/>.</summary>
    internal string Fingerprint { get; }

    private Universe(UniverseFiles files)
    {
        var (spec, bodies) = files;
        Bodies = [.. spec.Bodies.OrderBy(id => id != spec.Home).Select((id, i) =>
            new CelestialBody(id, bodies[id].Name, new ProvinceId(checked((uint)i * ProvincesPerBody + bodies[id].Gateway)), bodies[id].RadiusKm, bodies[id].Look, id == spec.Home))];
        Network = new MovementNetwork(MovementDomain.Space, spec.Lanes!.Values.Select(l =>
            new TravelLink(Gateway(l.From), Gateway(l.To), l.DistanceKm, l.Zones)));
        Fingerprint = JsonSerializer.Serialize(new { Bodies = Bodies.Select(b => new { b.Id, b.Name, b.Gateway.Value, b.RadiusKm }), spec.Lanes });
    }

    public ProvinceId Gateway(string body) => Bodies.FirstOrDefault(b => b.Id == body) is { } value
        ? value.Gateway
        : throw new InvalidDataException($"Unknown celestial body '{body}'.");

    public string BodyOf(ProvinceId province) =>
        Bodies[(int)(province.Value / ProvincesPerBody)].Id;

    public static Universe? Load(WorldAssetInfo asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.UniversePath is null)
            return null;
        try
        {
            var universe = new Universe(ReadFiles(asset.UniversePath));
            return universe.Home.RadiusKm == asset.RadiusKm ? universe
                : throw new InvalidDataException($"The radiusKm of '{universe.Home.Id}' differs from the world's {asset.RadiusKm}.");
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            throw new InvalidDataException($"{asset.UniversePath}: {ex.Message}", ex);
        }
    }

    public static UniverseFiles ReadFiles(string universePath)
    {
        var root = Path.Combine(Path.GetDirectoryName(universePath)!, "bodies");
        string BodyPath(string id) => Path.Combine(root, id, "body.json");
        var defined = ContentPacks.Directories(root).Select(folder => ContentPacks.Identifier(Path.GetFileName(folder)))
            .Where(id => File.Exists(BodyPath(id)))
            .ToDictionary(id => id, id => ContentPacks.Read(BodyPath(id), PackJson.Default.BodySpec), StringComparer.Ordinal);
        return Check(ContentPacks.Read(universePath, PackJson.Default.UniverseSpec), defined, universePath, BodyPath);
    }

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
            if (id == spec.Home ? body.Gateway is 0 or >= ProvincesPerBody : body.Gateway != 1)
                throw new InvalidDataException($"{bodyFile(id)}: gateway must be a province of this body. Without a map that is always 1.");
            if (body.Look is null ? id != spec.Home : !IsValid(body.Look))
                throw new InvalidDataException(
                    $"{bodyFile(id)}: every body except home needs a look with a position of three numbers and #RRGGBB colours.");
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

    private static bool IsColour(string value) =>
        value.Length == 7 && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit);

    internal WorldLoadResult AddSurfaces(WorldLoadResult home)
    {
        if (home.Provinces.Any(p => !IsHome(p.ProvinceId)))
            throw new InvalidDataException($"Province IDs on '{Home.Id}' must be below {ProvincesPerBody}.");
        if (!home.Provinces.Any(p => p.ProvinceId == Home.Gateway))
            throw new InvalidDataException($"The gateway of '{Home.Id}' is missing from the province map.");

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
