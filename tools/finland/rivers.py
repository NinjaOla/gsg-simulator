"""Follow downstream OSM river nodes, including unlabelled parts through lakes."""
import json
import sys
from pathlib import Path

import networkx as nx
import shapely as s

from common import feature, inverse, land, project, write

mask = land(sys.argv[2])
s.prepare(mask)
network = nx.DiGraph()
for line in (Path(sys.argv[1]) / "ways").open():
    _, tags, coords = json.loads(line)
    if tags.get("waterway") == "river":
        nodes = list(map(tuple, coords))
        network.add_edges_from(zip(nodes, nodes[1:]), name=tags.get("name"))

# Two short interruptions at Oulujoki power stations.
network.add_edge((26.4781491, 64.7362729), (26.4780988, 64.7365749), name=None)
network.add_edge((26.0146621, 64.8208334), (26.0145509, 64.8206603), name=None)
torne = (23.5574809, 67.180198)
rovaniemi = (25.7414382, 66.5068804)
reaches = {
    "Muonionjoki": [(22.2960914, 68.4840408), torne],
    "Tornionjoki / Torne älv": [torne, (24.1543871, 65.8149677)],
    "Ounasjoki": [(23.9236712, 68.3724081), rovaniemi],
    "Kemijoki": [(29.474159, 67.655843), rovaniemi, (24.4463748, 65.7689562)],
    "Kokemäenjoki": [(22.8460849, 61.3289003), (21.6315574, 61.5706678)],
    "Oulujoki": [(26.7126849, 64.5772462), (25.4730061, 65.0227181)],
    "Iijoki": [(27.1327605, 65.9190918), (25.2461247, 65.3274217)],
    "Porvoonjoki": [(25.3199939, 60.9033291), (25.6763588, 60.3771562)],
    "Vantaanjoki": [(24.7992558, 60.6874675), (24.9850352, 60.215517)],
    "Vuoksi": [(28.7932262, 61.2238693), (28.8394331, 61.1045655)],
}
for name, route in reaches.items():
    slug = name.split()[0].lower().replace("ä", "a")
    features = []
    for a, b in zip(route, route[1:]):
        def cost(u, v, attrs):
            label = attrs["name"]
            return 1 if not label or name.split()[0] in label else 100

        nodes = nx.shortest_path(network, a, b, weight=cost)
        path = s.transform(s.LineString(nodes), project, interleaved=False).simplify(90)
        # Sample on the OSM line itself; don't import coastline vertices.
        points = list(s.transform(path.segmentize(100), inverse, interleaved=False).coords)
        dry = s.contains_xy(mask, [(x[0]+y[0])/2 for x, y in zip(points, points[1:])],
                            [(x[1]+y[1])/2 for x, y in zip(points, points[1:])])
        start = 0
        for i in range(1, len(points)):
            if i < len(dry) and dry[i] == dry[start]:
                continue
            geom = s.LineString(points[start:i+1]).simplify(1e-7)
            geom = s.LineString([(round(x, 7), round(y, 7)) for x, y in geom.coords])
            segment = len(features) + 1
            props = dict(name=name, kind="river", segment=segment, waterPolygon=not dry[start])
            if features:
                assert features[-1]["geometry"]["coordinates"][-1] == geom.coords[0]
            features.append(feature(f"{slug}-{segment}", props, geom))
            start = i
    write("rivers", slug, features, osm=True)
