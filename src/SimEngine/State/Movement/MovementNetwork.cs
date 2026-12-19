using System.Collections.Immutable;
using SimEngine.Ids;
using SimEngine.State.Components;
using SimEngine.State.Pathfinding;

namespace SimEngine.State.Movement;

public enum MovementDomain { Land, Sea, Air, Space }

public readonly record struct TravelLink(ProvinceId From, ProvinceId To, int DistanceKm, int Zones = 1)
{
    internal void Validate()
    {
        if (From == ProvinceId.None || To == ProvinceId.None || From == To || DistanceKm <= 0 || Zones <= 0)
            throw new ArgumentException($"Invalid travel link {From} to {To}: {DistanceKm} km, {Zones} zones.");
    }
}

/// <summary>One undirected network per movement domain. Zone subdivisions never enter path costs.</summary>
public sealed class MovementNetwork
{
    private readonly Dictionary<(ProvinceId, ProvinceId), TravelLink> _links = [];
    private readonly AdjacencyGraph _graph;

    public MovementDomain Domain { get; }

    /// <summary>Use centroid distances for terrestrial maps unless the scenario supplies authored distances.</summary>
    public static MovementNetwork FromSurface(SimulationState state, MovementDomain domain)
    {
        ArgumentNullException.ThrowIfNull(state);
        var points = FixedPointGeo.CreateProvinceLookup(state);
        return FromSurface(state, domain, (a, b) => FixedPointGeo.SurfaceKilometers(points[a], points[b], state.RadiusKm));
    }

    public MovementNetwork(MovementDomain domain, IEnumerable<TravelLink> links)
    {
        ArgumentNullException.ThrowIfNull(links);
        Domain = domain;
        var builder = new AdjacencyGraph.Builder();
        foreach (var link in links)
        {
            link.Validate();
            _links.Add((link.From, link.To), link);
            _links.Add((link.To, link.From), link);
            builder.AddUndirectedEdge(link.From, link.To);
        }
        _graph = builder.Build();
    }

    public static MovementNetwork FromSurface(SimulationState state, MovementDomain domain, ProvinceEdgeCost distanceKm)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(distanceKm);
        if (domain is not (MovementDomain.Land or MovementDomain.Sea or MovementDomain.Air))
            throw new ArgumentOutOfRangeException(nameof(domain));

        var nodes = state.Entities.Query<ProvinceComponent>()
            .Where(p => domain == MovementDomain.Air ||
                p.Component.Terrain == (domain == MovementDomain.Land ? Terrain.Land : Terrain.Sea))
            .Select(p => ProvinceId.OfEntity(p.Id)).ToHashSet();
        return new MovementNetwork(domain,
            from a in nodes.Order()
            from b in state.Adjacency.NeighborsOf(a)
            where a < b && nodes.Contains(b)
            select new TravelLink(a, b, distanceKm(a, b)));
    }

    public MovementComponent Start(ProvinceId from, ProvinceId to, int speedKph)
    {
        if (from == to)
            throw new ArgumentException("A movement order needs distinct endpoints.", nameof(to));
        var path = AStarPathfinder.FindPath(_graph, from, to, (a, b) => _links[(a, b)].DistanceKm);
        if (!path.Found)
            throw new InvalidOperationException($"No {Domain} route from {from} to {to}.");

        var route = ImmutableArray.CreateBuilder<TravelLink>(path.Nodes.Count - 1);
        for (var i = 1; i < path.Nodes.Count; i++)
            route.Add(_links[(path.Nodes[i - 1], path.Nodes[i])]);
        return new MovementComponent(Domain, route.MoveToImmutable(), from, speedKph);
    }
}
