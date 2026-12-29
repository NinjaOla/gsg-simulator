"""Reduce the OSM Sweden extract to strategic through routes."""
from collections import Counter, defaultdict
from heapq import heappop, heappush
import json
from pathlib import Path
import re
import sys

import numpy as np
from pyproj import Transformer
import shapely as geo


WORLD = Path("src/SimEngine.Game/data/packs/earth-demo/bodies/earth")
FERRIES = {18644208: ("Nynäshamn–Visby", 9481063401, 2045331782),
           18675535: ("Oskarshamn–Visby", 12089081039, 2045331795)}
AIRPORTS = {"ARN", "GOT", "MMX", "NYO", "KRN", "VST", "SCR", "UME", "VBY", "RNB"}
# Road access for Malmö, Sälen and Skavsta airports; Göteborg, Oxelösund and Gävle ports.
HUB_ACCESS = {246825921, 7105478442, 2846041686, 2395498117, 9908265645, 244824662}
INCLUDE = {52252951, 52252952, 168622123, 18785241, 125361530}
EXCLUDE = {1281764046, 1281764047, 46932355, 30067649, 53184762}
NORWAY = {
    "roads": [8534620033, 1725454433, 1437840970, 6838571340, 157221, 24180422, 611094126,
              2610064326, 295132902, 290039805, 282488997, 34228731],
    "railways": [3217279690, 251356718, 5595129324, 2449493290]
}
FINLAND = {
    "roads": [582705286, 582705294, 194025749, 1392645576],
    "railways": [1798580825]
}


def feature(key, props, points):
    geometry = dict(type="LineString", coordinates=points)
    return dict(type="Feature", id="se-" + key, properties=props, geometry=geometry)


def write(layer, name, features):
    path = WORLD / layer / "europe/sweden" / (name + ".geojson")
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text('{"type":"FeatureCollection","features":[\n' +
                    ",\n".join(json.dumps(f, ensure_ascii=False, separators=(",", ":")) for f in features) +
                    "\n]}\n", encoding="utf-8")
    print(layer, name, len(features), path.stat().st_size)


def network(folder):
    border = geo.from_geojson((folder / "boundary.geojson").read_text())
    geo.prepare(border)
    with (folder / "nodes.jsonl").open() as f:
        coords = {n: (x, y) for n, x, y in map(json.loads, f)}
    projector = Transformer.from_crs(4326, 3006, always_xy=True)
    east, north = projector.transform(*np.array(list(coords.values())).T)
    metres = dict(zip(coords, zip(east, north)))
    roads, rails, airports = [], [], []
    with (folder / "ways.jsonl").open() as f:
        for way, tags, nodes in map(json.loads, f):
            if way in FERRIES:
                name, a, b = FERRIES[way]
                roads.append(([a, *nodes, b], dict(route=name, type="paved", structure="ferry"), True))
                continue
            if way in EXCLUDE or tags.get("access") in ("private", "no"):
                continue
            x, y = coords[nodes[len(nodes) // 2]]
            if len(nodes) == 2:
                x, y = ((a + b) / 2 for a, b in zip(coords[nodes[0]], coords[nodes[1]]))
            if way not in INCLUDE and not geo.contains_xy(border, x, y):
                continue
            structure = next((s for s in ("bridge", "tunnel") if tags.get(s, "no") != "no"), "normal")
            if tags.get("aeroway") == "aerodrome" and tags.get("iata") in AIRPORTS:
                code = tags["iata"]
                role = "dual" if code == "RNB" else "international"
                point = geo.Polygon([coords[n] for n in nodes]).representative_point()
                airports.append(dict(type="Feature", id="se-air-" + code.lower(),
                                     properties=dict(name=tags["name"], role=role),
                                     geometry=dict(type="Point", coordinates=point.coords[0])))
            elif tags.get("railway") == "rail":
                if tags.get("service") not in (None, "crossover") or tags.get("usage") not in (None, "main", "branch"):
                    continue
                if tags.get("preserved") == "yes" or tags.get("disused") == "yes":
                    continue
                props = dict(structure=structure)
                if tags.get("name"):
                    props["route"] = tags["name"]
                rails.append((nodes, props, tags.get("service") is None))
            elif "highway" in tags:
                road = tags["highway"]
                ref = tags.get("ref", "").replace(" ", "")
                gotland = 18 < x < 19.5 and 56.9 < y < 58.06
                keep = gotland or ref == "AC1116" or road == "motorway" or (
                    not road.endswith("_link") and any(re.fullmatch(r"E?\d{1,2}|392|395|136|137", r)
                                                        for r in ref.split(";")))
                props = dict(type="highway" if road == "motorway" else "paved", structure=structure)
                if ref:
                    props["route"] = ref
                roads.append((nodes, props, keep))
    return coords, metres, roads, rails, airports


def split(ways):
    counts = Counter(n for nodes, _, _ in ways for n in nodes)
    for nodes, props, keep in ways:
        start = 0
        for i in range(1, len(nodes)):
            if counts[nodes[i]] > 1 or i == len(nodes) - 1:
                yield nodes[start:i+1], props, keep
                start = i


def select(layer, ways, metres):
    """Keep one shortest mapped path per neighbouring pair of corridor samples."""
    links = list(split(ways))
    adj = defaultdict(list)
    cells = {}
    seeds = set()
    for i, (nodes, props, keep) in enumerate(links):
        a, b = nodes[0], nodes[-1]
        length = geo.LineString([metres[n] for n in nodes]).length
        cost = length if keep else 2 * length
        adj[a].append((b, i, cost))
        adj[b].append((a, i, cost))
        if keep:
            for n in (a, b):
                x, y = metres[n]
                cell = props.get("route"), int(x // 12000), int(y // 12000)
                candidate = ((x % 12000 - 6000)**2 + (y % 12000 - 6000)**2, n)
                if cell not in cells or candidate < cells[cell]:
                    cells[cell] = candidate
                if props["structure"] == "ferry":
                    seeds.add(n)
    seams = NORWAY[layer] + FINLAND[layer]
    seeds.update(seams)
    if layer == "roads":
        seeds.update(HUB_ACCESS)
    seeds.update(n for _, n in cells.values())
    queue = []
    for n in seeds:
        heappush(queue, (0, n, n, ()))
    regions = {}
    alternatives = {}
    while queue:
        dist, n, source, path = heappop(queue)
        if n in regions:
            continue
        regions[n] = source, dist, path
        for other, i, cost in adj[n]:
            if other not in regions:
                heappush(queue, (dist + cost, other, source, path + (i,)))
            else:
                target, distance, tail = regions[other]
                if source != target:
                    key = min(source, target), max(source, target)
                    candidate = dist + cost + distance, path + (i,) + tail
                    if key not in alternatives or candidate < alternatives[key]:
                        alternatives[key] = candidate
    # Prefer through routes. Long regional roads may only reconnect components,
    # never add a parallel bypass to an already connected strategic network.
    selected = set()
    parents = {n: n for n in seeds}

    def root(n):
        while n != parents[n]:
            parents[n] = parents[parents[n]]
            n = parents[n]
        return n

    for (a, b), (_, path) in sorted(alternatives.items(), key=lambda item: item[1]):
        left, right = root(a), root(b)
        if left != right or all(links[i][2] for i in path) or sum(
                geo.LineString([metres[n] for n in links[i][0]]).length for i in path if not links[i][2]) <= 2000:
            selected.update(path)
            parents[left] = right
    main = set()
    queue = [seams[0]]
    seen = set(queue)
    for n in queue:
        for other, i, _ in adj[n]:
            if i in selected:
                main.add(i)
                if other not in seen:
                    seen.add(other)
                    queue.append(other)
    assert set(seams) <= seen
    if layer == "roads":
        assert HUB_ACCESS <= seen
    print(layer, "retained samples", len(seen & seeds), "of", len(seeds))
    return [(links[i][0], links[i][1]) for i in sorted(main)], seeds & seen


def merge(links, access):
    adj = defaultdict(list)
    for i, (nodes, _) in enumerate(links):
        adj[nodes[0]].append(i)
        adj[nodes[-1]].append(i)
    remaining = set(range(len(links)))
    for i, (nodes, props) in enumerate(links):
        if i not in remaining:
            continue
        remaining.remove(i)
        chain = nodes.copy()
        for _ in range(2):
            while len(adj[chain[-1]]) == 2 and chain[-1] not in access:
                j = next((j for j in adj[chain[-1]] if j in remaining), None)
                if j is None or links[j][1] != props:
                    break
                remaining.remove(j)
                other = links[j][0]
                chain.extend(other[1:] if other[0] == chain[-1] else other[-2::-1])
            chain.reverse()
        yield chain, props
    assert not remaining


def build(layer, ways, coords, metres):
    selected, access = select(layer, ways, metres)
    joined = list(merge(selected, access))
    print(layer, "selected/merged", len(selected), len(joined))
    assert sum(len(n)-1 for n, _ in selected) == sum(len(n)-1 for n, _ in joined)
    before = Counter(n for nodes, _ in selected for n in (nodes[0], nodes[-1]))
    after = Counter(n for nodes, _ in joined for n in (nodes[0], nodes[-1]))
    assert all(after[n] == count for n, count in before.items() if count != 2 or n in access)
    features = []
    for nodes, props in joined:
        line = geo.LineString([metres[n] for n in nodes])
        tolerance = 100 if props["structure"] == "normal" else 35
        short = line.simplify(tolerance)
        lookup = {metres[n]: n for n in nodes}
        points = [tuple(round(v, 6) for v in coords[lookup[p]]) for p in short.coords]
        assert len(set(points)) >= 2
        key = f"{layer}-{nodes[0]}-{nodes[-1]}-{nodes[1]}"
        features.append(feature(key, props, points))
    assert len({f["id"] for f in features}) == len(features)
    write(layer, "osm", features)
    adapters(layer, features, coords)


def adapters(layer, features, coords):
    """Keep the short map-to-map joins outside both source networks."""
    existing = set()
    for path in (WORLD / layer / "europe/norway").glob("*.geojson"):
        for item in json.loads(path.read_text())["features"]:
            points = item["geometry"]["coordinates"]
            existing.update([tuple(points[0]), tuple(points[-1])])
    endpoints = {tuple(f["geometry"]["coordinates"][i]): f["properties"] for f in features for i in (0, -1)}
    projection = Transformer.from_crs(4326, 3006, always_xy=True)
    points = geo.transform(geo.points(sorted(existing)), projection.transform, interleaved=False)
    connections = []
    for node in NORWAY[layer]:
        here = tuple(round(v, 6) for v in coords[node])
        distances = geo.distance(points, geo.Point(projection.transform(*here)))
        there = sorted(existing)[np.argmin(distances)]
        assert min(distances) < 25
        if there != here:
            connections.append(feature(f"join-{layer}-{node}", endpoints[here], [here, there]))
    write(layer, "border-joins", connections)


if __name__ == "__main__":
    coords, metres, roads, rails, airports = network(Path(sys.argv[1]))
    build("roads", roads, coords, metres)
    build("railways", rails, coords, metres)
    write("airports", "osm", airports)
