"""Build strategic road and railway graphs using shared OSM nodes only."""
import json
import sys
from pathlib import Path

import networkx as nx
import shapely as s

from common import feature, inverse, project, root, write

work = Path(sys.argv[1])
roads, rail = nx.MultiGraph(), nx.MultiGraph()
# First ways on the far side of each agreed handoff (not imported here).
foreign = {9702185, 480669145, 156078696, 160406782, 781417354,
           52252951, 52252952, 18785241, 125361530, 168622123}
sweden = {(24.144573, 65.841009), (24.144464, 65.841092),
          (23.685808, 66.379204), (22.477234, 68.442856)}
norway = {(20.749601, 69.111753), (23.320718, 68.664962),
          (25.843579, 69.398329), (27.031724, 69.910764), (29.146126, 69.67658)}
rail_border = (24.150732, 65.827853)


def point(p):
    return tuple(round(v, 6) for v in p)


def read():
    for row in (work / "ways").open():
        key, t, c = json.loads(row)
        if key in foreign or t.get("access") in ("private", "no"):
            continue
        if c[0][1] > 65.8 and c[0][0] < 24.2 and t.get("ref") in ("99", "402", "403", "404"):
            continue
        if t.get("railway") == "rail":
            if t.get("usage") in ("test", "tourism") or t.get("disused") == "yes":
                continue
            graph = rail
        elif t.get("highway") or (t.get("route") == "ferry" and t.get("ref") == "180"):
            graph = roads
        else:
            continue
        yield graph, key, t, list(map(point, c))


def properties(t, graph):
    if t.get("route") == "ferry":
        structure = "ferry"
    elif t.get("bridge", "no") != "no":
        structure = "bridge"
    elif t.get("tunnel", "no") != "no":
        structure = "tunnel"
    else:
        structure = "normal"
    props = dict(structure=structure)
    if graph is roads:
        highway = t.get("highway", "ferry")
        props["type"] = "highway" if highway.startswith("motorway") else "paved"
        props["route"] = t.get("ref") or t.get("name") or highway.replace("_", " ")
    elif t.get("ref"):
        props["route"] = t["ref"]
    return props


# Split at nodes shared with another way even when interior to this way.
seen, shared = set(), set()
for graph, key, t, coords in read():
    for node in coords:
        if node in seen:
            shared.add(node)
        seen.add(node)
del seen
for graph, key, t, coords in read():
    props = properties(t, graph)
    start = 0
    for i in range(1, len(coords)):
        if i != len(coords)-1 and coords[i] not in shared:
            continue
        a, b = coords[start], coords[i]
        if a != b:
            line = s.transform(s.LineString(coords[start:i+1]), project, interleaved=False)
            road = t.get("highway")
            ref = t.get("ref", "")
            main_route = (road in ("motorway", "trunk") or ref == "180" or
                          (road == "primary" and ref.isdecimal() and int(ref) < 100))
            graph.add_edge(a, b, id=f"{key}-{start}", props=props, line=line,
                           extra=not main_route, length=line.length)
        start = i


def main(graph):
    return graph.subgraph(max(nx.connected_components(graph), key=len)).copy()


def corridors(graph):
    # Include minor roads only to link detached national corridors.
    primary = graph.edge_subgraph([(a, b, k) for a, b, k, d in graph.edges(keys=True, data=True)
                                   if not d["extra"]])
    components = sorted(nx.connected_components(primary), key=len, reverse=True)
    distances, paths = nx.multi_source_dijkstra(graph, sorted(components[0]), weight="length")
    keep = list(primary.edges(keys=True))
    for component in components[1:]:
        target = min(component, key=lambda n: (distances[n], n))
        for a, b in nx.utils.pairwise(paths[target]):
            keep.append((a, b, min(graph[a][b], key=lambda k: graph[a][b][k]["length"])))
    # A single link to the main network is insufficient for a through route
    # split by a roundabout or a grade-separated interchange.
    extra = graph.edge_subgraph([(a, b, k) for a, b, k, d in graph.edges(keys=True, data=True)
                                 if d["extra"]])
    for component in nx.connected_components(extra):
        junctions = component.intersection(primary.nodes)
        if len(junctions) < 2:
            continue
        sub = extra.subgraph(component)
        for node in junctions:
            routes = {d["props"]["route"] for _, _, d in primary.edges(node, data=True)}
            distances, paths = nx.single_source_dijkstra(sub, node, cutoff=1500, weight="length")
            for target in sorted(distances.keys() & junctions):
                if node >= target or (primary.degree(node) > 1 and primary.degree(target) > 1
                                      and all(d["props"]["route"] in routes
                                              for _, _, d in primary.edges(target, data=True))):
                    continue
                for a, b in nx.utils.pairwise(paths[target]):
                    keep.append((a, b, min(sub[a][b], key=lambda k: sub[a][b][k]["length"])))
    return main(graph.edge_subgraph(keep))


roads = corridors(main(roads))
rail = main(rail)
print("road", roads.size(), "rail", rail.size())
assert (norway | sweden) <= set(roads), (norway | sweden) - set(roads)
assert rail_border in rail

provinces = json.loads(Path(sys.argv[2]).read_text())["features"]
regions = s.STRtree([s.geometry.shape(f["geometry"]) for f in provinces])


def export(layer, graph, other):
    # Preserve province access and all possible supply interchanges.
    points = s.points(list(graph))
    nodes = list(graph)
    # Treat arbitrary OSM way ends as shape vertices. Preserve access at
    # towns/interchanges via existing junctions and selected supply points.
    projected = s.transform(points, project, interleaved=False)
    near = s.STRtree(projected)
    other_points = s.transform(s.points(list(other)), project, interleaved=False)
    indices = near.query_nearest(other_points, max_distance=3000)[1]
    stop = {nodes[i] for i in indices}
    for layer_name in ("ports", "airports"):
        hubs = root / layer_name / "europe/finland/strategic.geojson"
        for hub in json.loads(hubs.read_text())["features"]:
            anchor = s.Point(project(*hub["geometry"]["coordinates"]))
            stop.update(nodes[i] for i in near.query(anchor, predicate="dwithin", distance=3050))
    areas = dict(zip(*regions.query(points, predicate="intersects")))
    zone = {n: areas.get(i) for i, n in enumerate(nodes)}
    for a, b in graph.edges():
        if zone[a] != zone[b]:
            stop.update((a, b))
    original = sum(d["length"] for _, _, d in graph.edges(data=True))
    for pivot in nodes:
        if pivot in stop or graph.degree(pivot) != 2 or len(graph[pivot]) != 2:
            continue
        (_, a, u), (_, b, v) = graph.edges(pivot, data=True)
        if u["props"] != v["props"]:
            continue
        joined = s.line_merge(s.MultiLineString([u["line"], v["line"]]))
        assert joined.geom_type == "LineString"
        graph.remove_node(pivot)
        graph.add_edge(a, b, id=min(u["id"], v["id"]), props=u["props"], line=joined)
    assert nx.is_connected(graph) and stop <= set(graph)
    assert abs(original - sum(d["line"].length for _, _, d in graph.edges(data=True))) < 0.01
    features = []
    for a, b, d in graph.edges(data=True):
        tolerance = 100 if d["props"]["structure"] == "normal" else 35
        geom = s.transform(d["line"].simplify(tolerance), inverse, interleaved=False)
        geom = s.LineString(list(map(point, geom.coords)))
        assert {geom.coords[0], geom.coords[-1]} == {a, b}
        features.append(feature(layer + "-" + d["id"], d["props"], geom))
    write(layer, "network", sorted(features, key=lambda f: f["id"]), osm=True)


road_nodes = list(roads)
export("roads", roads, rail)
export("railways", rail, road_nodes)
