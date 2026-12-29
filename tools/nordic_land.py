"""Rebuild the Sweden/Finland addition from Earth and Earth Demo's unchanged Norway."""
import json
import sys
from pathlib import Path

import shapefile
import shapely as geo
from pyproj import Transformer
from shapely.geometry import mapping, shape

packs = Path("src/SimEngine.Game/data/packs")
source = packs / "earth-old/bodies/earth"
pack = packs / "earth-demo"
body = pack / "bodies/earth"


def compact(obj):
    return json.dumps(obj, ensure_ascii=False, separators=(",", ":"))


def read(path):
    return json.loads(path.read_text(encoding="utf-8"))


def lakes(archive):
    project = Transformer.from_crs(4326, 3035, always_xy=True)
    with shapefile.Reader(str(archive)) as reader:
        water = geo.union_all([shape(s) for s in reader.iterShapes(bbox=(10, 55, 32, 71))])
    metres = geo.transform(water, project.transform, interleaved=False)
    selected = [p.simplify(250) for p in geo.get_parts(metres) if p.area >= 50_000_000]
    inverse = Transformer.from_crs(3035, 4326, always_xy=True)
    water = geo.transform(geo.union_all(selected), inverse.transform, interleaved=False)
    # Mälaren's rectangular eastern end floods central Stockholm. Keep the
    # northern bank and open a narrow outlet to the Baltic at Gamla Stan.
    bank = geo.Polygon([(18.018, 59.355), (18.021, 59.333), (18.055, 59.327),
                        (18.068, 59.327), (18.098, 59.331), (18.098, 59.35)])
    outlet = geo.box(18.09, 59.327, 18.10, 59.329)
    return water.difference(bank).union(outlet)


# Natural Earth border ends paired with vertices on the N250 mainland ring,
# south to north, then east. Replace the entire arc, not just overlapping land.
seams = [
    ((11.437511, 58.991726), (11.453875, 58.985467)),
    ((11.811088, 59.248717), (11.829797, 59.241607)),
    ((12.710826, 61.057012), (12.681402, 61.059537)),
    ((12.315149, 62.271761), (12.29937, 62.267496)),
    ((14.33285, 65.115046), (14.325986, 65.118915)),
    ((15.476076, 66.354937), (15.484718, 66.282486)),
    ((20.623165, 69.036356), (20.618984, 69.084271)),
    ((28.954077, 69.027261), (28.98076, 69.03674)),
]
border = [3428, 188, 181, 189, 192, 190, 3176]


def join_norway(province, geometry, coast):
    if province not in border:
        return geometry
    i = border.index(province)
    start, a = seams[i]
    end, b = seams[i + 1]
    pieces = sorted(geo.get_parts(geometry), key=lambda p: -p.area)
    ring = list(pieces[0].exterior.coords)[:-1]
    # The original Värmland / Västra Götaland boundary ends inside N250 Norway.
    if province in (188, 3428):
        ring.remove((11.825873, 59.247159))
    j = ring.index(start)
    ring = ring[j:] + ring[:j]
    arc = coast[coast.index(a):coast.index(b) + 1]
    assert arc
    mainland = geo.Polygon(arc + ring[ring.index(end) + 1:], pieces[0].interiors)
    assert mainland.is_valid, (province, geo.is_valid_reason(mainland))
    return geo.MultiPolygon([mainland, *pieces[1:]])


def restore_links(ids):
    reference = read(source / "climate/cells.json")
    path = body / "climate/cells.json"
    climate = read(path)
    text = path.read_text(encoding="utf-8").splitlines(keepends=True)
    lines = {int(line.split(":")[1].split(",")[0]): i for i, line in enumerate(text)
             if line.strip().startswith('{"cellId":')}
    linked = set()
    for cell, original in zip(climate["cells"], reference["cells"], strict=True):
        assert cell["cellId"] == original["cellId"]
        links = [p for p in original["provinces"] if p["provinceId"] in ids]
        if not links:
            continue
        linked.update(p["provinceId"] for p in links)
        old = cell["provinces"]
        new = [p for p in old if p["provinceId"] not in ids] + links
        i = lines[cell["cellId"]]
        key = '"provinces":'
        text[i] = text[i].replace(key + compact(old), key + compact(new))
    assert linked == ids
    path.write_text("".join(text), encoding="utf-8")


def align_lake_edge(x, y):
    # At the Østfold seam rounding two lake cuts to six places leaves a
    # sliver. Terminate both banks on existing N250 vertices instead.
    return {
        (11.820547, 59.303992): (11.820423, 59.304938),
        (11.818440, 59.328080): (11.816245, 59.344745),
    }.get((round(x, 6), round(y, 6)), (x, y))


def build(archive):
    owners = read(pack / "ownership.json")
    if set(owners.values()) - {"NOR", "SWE", "FIN"}:
        raise ValueError("This importer targets the Norway-only baseline or its Nordic expansion.")
    provinces = read(body / "provinces.geojson")
    features = provinces["features"]
    features[:] = [f for f in features if owners[str(f["properties"]["province_id"])] == "NOR"]
    norway = geo.union_all([shape(f["geometry"]) for f in features])
    coast = list(max(norway.geoms, key=lambda p: p.area).exterior.coords)
    if coast.index(seams[0][1]) > coast.index(seams[-1][1]):
        coast.reverse()
    water = lakes(archive)
    ids = set()
    shapes = [norway]
    for f in read(source / "provinces.geojson")["features"]:
        props = f["properties"]
        country = props["adm0_a3"]
        if country not in ("SWE", "FIN", "ALD"):
            continue
        pid = props["province_id"]
        assert pid not in ids and owners.get(str(pid)) != "NOR"
        ids.add(pid)
        owners[str(pid)] = "SWE" if country == "SWE" else "FIN"
        area = join_norway(pid, shape(f["geometry"]), coast)
        dry = geo.difference(area, water, grid_size=0.000001)
        if pid == 188:
            dry = geo.remove_repeated_points(geo.transform(
                dry, lambda points: [align_lake_edge(*p) for p in points]))
        assert dry.is_valid and not dry.is_empty, pid
        shapes.append(dry)
        features.append({"type": "Feature", "properties": {"province_id": pid, "name": props["name"]},
                         "geometry": mapping(dry)})
    land = geo.union_all(shapes)
    assert land.is_valid and geo.coverage_is_valid(shapes)
    (body / "land.geojson").write_text(compact(mapping(land)) + "\n")
    (body / "provinces.geojson").write_text(compact(provinces) + "\n", encoding="utf-8")
    (pack / "ownership.json").write_text(json.dumps(dict(sorted(owners.items(), key=lambda p: int(p[0]))), indent=2) + "\n")
    restore_links(ids)


if __name__ == "__main__":
    build(Path(sys.argv[1]))
