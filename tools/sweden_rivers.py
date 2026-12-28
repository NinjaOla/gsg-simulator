"""Join selected Natural Earth 5.0.0 reaches in downstream order."""
import json
import sys
from pathlib import Path

import shapefile
import shapely as geo
from pyproj import Transformer
from shapely.geometry import shape
from shapely.ops import nearest_points, split


WORLD = Path("src/SimEngine.Game/data/packs/earth-next/bodies/earth")
# Shapefile row numbers are zero-based. Signed, one-based part numbers
# refer to the merged lines; negative means reverse to follow the flow.
REACHES = [
    ("kalix", "Kalixälven", [768, 769], [-1, -2, -3, -4], 0),
    ("lule", "Stora Luleälven / Luleälven", [894, 895, 920], [-1, 2], 0),
    ("skellefte", "Skellefteälven", [915], [-1, 2], 0),
    ("angerman", "Ångermanälven", [888, 889], [1], 0),
    ("indal", "Indalsälven", [778, 779], [-2], 0),
    ("dal", "Österdalälven / Dalälven", [928, 929], [1, -2, 3, -4, -5, 7, -8], 10),
    ("klar", "Klarälven", [828, 829], [-1], 58),
    ("gota", "Göta älv / Nordre älv", [950], [-1], 0),
    ("motala", "Motala ström", [830, 831], [-1, -2], 0),
]


def build(source, land):
    reader = shapefile.Reader(source)
    shore = land.boundary
    projection = Transformer.from_crs(4326, 3006, always_xy=True)
    inverse = Transformer.from_crs(3006, 4326, always_xy=True)
    features = []
    for key, name, rows, order, skip in REACHES:
        pieces = [line for row in rows for line in geo.get_parts(shape(reader.shape(row).__geo_interface__))]
        parts = geo.get_parts(geo.line_merge(geo.MultiLineString(pieces)))
        points = []
        for index in order:
            coords = list(parts[abs(index) - 1].coords)[::1 if index > 0 else -1]
            if points:
                assert geo.Point(points[-1]).distance(geo.Point(coords[0])) < 0.002
            points.extend(coords)
        # Adjacent source records can double back across the same lake seam.
        projected = geo.transform(geo.LineString(points[skip:]), projection.transform, interleaved=False)
        simplified = projected.simplify(150, preserve_topology=False)
        river = geo.transform(simplified, inverse.transform, interleaved=False)
        mouth = nearest_points(shore, geo.Point(points[-1]))[0]
        river = geo.LineString([*river.coords[:-1], mouth.coords[0]])
        assert river.is_simple, name
        previous = None
        number = 0
        for reach in split(river, shore).geoms:
            coords = [(round(x, 6), round(y, 6)) for x, y in reach.coords]
            if len(set(coords)) < 2:
                continue
            assert previous is None or previous == coords[0]
            previous = coords[-1]
            number += 1
            water = not land.covers(reach.interpolate(.5, normalized=True))
            props = dict(name=name, kind="river", segment=number, waterPolygon=water)
            features.append(dict(type="Feature", id=f"se-{key}-{number}", properties=props,
                                 geometry=dict(type="LineString", coordinates=coords)))
        print(name, number, previous, "water" if water else "land")
    output = WORLD / "rivers/europe/sweden/rivers.geojson"
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text('{"type":"FeatureCollection","features":[\n' +
                      ",\n".join(json.dumps(f, ensure_ascii=False, separators=(",", ":")) for f in features) +
                      "\n]}\n", encoding="utf-8")


if __name__ == "__main__":
    build(sys.argv[1], geo.from_geojson(Path(sys.argv[2]).read_text()))
