"""Build Swedish locality markers for Earth Next from SCB's 2025 GeoPackage."""
import json
import sqlite3
import sys
from pathlib import Path

import shapely as geo
from pyproj import Transformer
from shapely.geometry import mapping


WORLD = Path("src/SimEngine.Game/data/packs/earth-next/bodies/earth")
PROJECT = Transformer.from_crs(4326, 3006, always_xy=True)
INVERSE = Transformer.from_crs(3006, 4326, always_xy=True)
EXCEPTIONS = {"Övertorneå", "Töcksfors", "Arjeplog", "Tärnaby", "Överkalix", "Karesuando"}


def build(source, land):
    dry = geo.transform(land, PROJECT.transform, interleaved=False).buffer(-80)
    centre = geo.Point(17.928611, 59.388056)
    features = []
    with sqlite3.connect(source) as db:
        for code, name, n, blob in db.execute(
                "SELECT kod, officielltnamn, befolkning, sp_geometry FROM Tatorter_2025 ORDER BY kod"):
            if n < 2000 and name not in EXCEPTIONS:
                continue
            assert blob[:4] == b"GP\x00\x02"  # Big-endian GeoPackage header with XY bounds.
            area = geo.from_wkb(blob[40:])
            kind = next(k for limit, k in [(200000, "metropolis"), (50000, "city"), (10000, "town"),
                                          (2000, "small-town"), (0, "strategic")] if n >= limit)
            props = dict(name=name, type=kind, population=n, populationYear=2025)
            urban = area.intersection(geo.clip_by_rect(dry, *area.bounds))
            if urban.is_empty:
                print("No dry land:", name, code)
                continue
            part = max(geo.get_parts(urban), key=lambda g: g.area)
            point = part.centroid if part.contains(part.centroid) else part.representative_point()
            if name == "Stockholm" and urban.contains(area.centroid):
                point = area.centroid
            anchor = geo.set_precision(geo.transform(point, INVERSE.transform, interleaved=False), 1e-6)
            assert land.contains(anchor)
            shape = anchor
            if name == "Stockholm":
                assert area.contains(geo.transform(centre, PROJECT.transform, interleaved=False))
                footprint = area.buffer(450).buffer(-450).simplify(350)
                main = geo.MultiPolygon([g for g in geo.get_parts(footprint.intersection(dry)) if g.area >= 1e6])
                shape = geo.set_precision(geo.transform(main, INVERSE.transform, interleaved=False), 1e-6)
                assert shape.is_valid and shape.contains(anchor) and shape.contains(centre) and land.covers(shape)
                assert shape.contains(geo.Point(18.0686, 59.3293))
                props["anchor"] = anchor.coords[0]
            features.append(dict(type="Feature", id="se-scb-" + code.lower(), properties=props, geometry=mapping(shape)))
    features.append(dict(type="Feature", id="se-rinkeby", geometry=mapping(centre),
                         properties=dict(name="Rinkeby", type="local-centre", populationIncludedIn="se-scb-0180tc101")))
    assert len({f["id"] for f in features}) == len(features)
    print(len(features), "settlements")
    output = WORLD / "cities/europe/sweden/localities.geojson"
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text('{"type":"FeatureCollection","features":[\n' +
                      ",\n".join(json.dumps(f, ensure_ascii=False, separators=(",", ":")) for f in features) +
                      "\n]}\n", encoding="utf-8")


if __name__ == "__main__":
    build(sys.argv[1], geo.from_geojson(Path(sys.argv[2]).read_text()))
