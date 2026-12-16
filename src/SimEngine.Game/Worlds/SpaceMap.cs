using System.Collections.Frozen;
using System.Text.Json;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Components;
using SimEngine.State.Loading;
using SimEngine.State.Movement;

namespace SimEngine.Game.Worlds;

public sealed record CelestialBody(string Id, string Name, uint Gateway);

public sealed class SpaceMap
{
    private sealed record Lane(string From, string To, int DistanceKm, int Zones);
    private sealed record Definition(CelestialBody[] Bodies, Lane[] Lanes);

    public IReadOnlyDictionary<string, CelestialBody> Bodies { get; }
    public MovementNetwork Network { get; }

    private SpaceMap(Definition definition)
    {
        var bodies = definition.Bodies.ToDictionary(b => b.Id, StringComparer.Ordinal);
        if (!bodies.ContainsKey("earth") || bodies.Values.Any(b => b.Gateway == 0 ||
            string.IsNullOrWhiteSpace(b.Id) || string.IsNullOrWhiteSpace(b.Name)) ||
            bodies.Values.Select(b => b.Gateway).Distinct().Count() != bodies.Count)
            throw new InvalidDataException("Space map requires Earth and unique body gateways.");
        Bodies = bodies.ToFrozenDictionary(StringComparer.Ordinal);
        Network = new MovementNetwork(MovementDomain.Space, definition.Lanes.Select(l =>
            new TravelLink(Gateway(l.From), Gateway(l.To), l.DistanceKm, l.Zones)));
    }

    public ProvinceId Gateway(string body) => Bodies.TryGetValue(body, out var value)
        ? new ProvinceId(value.Gateway)
        : throw new InvalidDataException($"Unknown celestial body '{body}'.");

    public string BodyOf(ProvinceId province) =>
        Bodies.Values.FirstOrDefault(b => b.Gateway == province.Value)?.Id ?? "earth";

    public static SpaceMap? Load(WorldAssetInfo asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.SpacePath is null)
            return null;
        using var stream = File.OpenRead(asset.SpacePath);
        return new SpaceMap(JsonSerializer.Deserialize<Definition>(stream, JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("Missing space map."));
    }

    internal WorldLoadResult AddSurfaces(WorldLoadResult earth)
    {
        if (!earth.Provinces.Any(p => p.ProvinceId == Gateway("earth")))
            throw new InvalidDataException("Earth gateway is missing from the province map.");

        var provinces = earth.Provinces.ToList();
        var graph = new AdjacencyGraph.Builder();
        foreach (var province in earth.Provinces)
        {
            var id = province.ProvinceId;
            graph.AddProvince(id);
            foreach (var neighbor in earth.Adjacency.NeighborsOf(id))
                if (id < neighbor)
                    graph.AddUndirectedEdge(id, neighbor);
        }
        foreach (var body in Bodies.Values.OrderBy(b => b.Gateway))
        {
            if (body.Id == "earth")
                continue;
            var id = Gateway(body.Id);
            if (earth.Provinces.Any(p => p.ProvinceId == id))
                throw new InvalidDataException($"Gateway {id} overlaps Earth.");
            provinces.Add(new ProvinceSeed(id, body.Name, Terrain.Land, 0, 0, 0));
            graph.AddProvince(id);
        }
        return new WorldLoadResult(provinces, graph.Build());
    }
}
