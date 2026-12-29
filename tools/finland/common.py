import json
from pathlib import Path

from pyproj import Transformer
from shapely import from_geojson
from shapely.geometry import mapping, shape

root = Path("src/SimEngine.Game/data/packs/earth-demo/bodies/earth")
project = Transformer.from_crs(4326, 3067, always_xy=True).transform
inverse = Transformer.from_crs(3067, 4326, always_xy=True).transform


def land(path):
    return from_geojson(Path(path).read_bytes())


def feature(key, props, geometry):
    return dict(type="Feature", id="fi-" + key, properties=props, geometry=mapping(geometry))


def write(layer, name, features, osm=False):
    assert features and len({f["id"] for f in features}) == len(features)
    assert all(shape(f["geometry"]).is_valid for f in features)
    folder = root / layer / "europe/finland"
    folder.mkdir(exist_ok=True, parents=True)
    with (folder / (name + ".geojson")).open("w", encoding="utf-8") as out:
        out.write('{"type":"FeatureCollection",')
        if osm:
            out.write('"copyright":"© OpenStreetMap contributors",'
                      '"license":"https://opendatacommons.org/licenses/odbl/1-0/",')
        out.write('"features":[\n')
        out.write(",\n".join(json.dumps(f, separators=(",", ":"), ensure_ascii=False)
                              for f in features))
        out.write("\n]}\n")
    print(layer, name, len(features))
