"""Separate alignment stubs for the independently generalised national maps."""
import json

from shapely import LineString

from common import feature, root, write


def endpoints(files):
    nodes = set()
    for path in files:
        for f in json.loads(path.read_text())["features"]:
            coords = f["geometry"]["coordinates"]
            nodes.update([tuple(coords[0]), tuple(coords[-1])])
    return nodes


roads = root / "roads/europe"
norway = endpoints((roads / "norway").glob("*.geojson"))
finland = endpoints([roads / "finland/network.geojson"])
crossings = [
    ("kilpisjarvi", "E8", (20.749739, 69.111719), (20.749601, 69.111753)),
    ("kivilompolo", "E45", (23.320721, 68.665043), (23.320718, 68.664962)),
    ("karigasniemi", "92", (25.843611, 69.398279), (25.843579, 69.398329)),
    ("utsjoki", "E75", (27.031671, 69.910801), (27.031724, 69.910764)),
    ("naatamo", "92", (29.146122, 69.676801), (29.146126, 69.67658)),
]
features = []
for name, route, a, b in crossings:
    assert a in norway and b in finland
    props = dict(route=route, type="paved",
                 structure="bridge" if name in ("karigasniemi", "utsjoki") else "normal")
    features.append(feature("join-" + name, props, LineString([a, b])))
write("roads", "alignment", features)
