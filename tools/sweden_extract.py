"""Select network ways, then resolve just their nodes from the Sweden OSM PBF."""
import json
import sys
from pathlib import Path

import osmium
import shapely as geo


def extract(folder):
    pbf = str(folder / "se.pbf")
    borders = set()
    for relation in osmium.FileProcessor(pbf, osmium.osm.RELATION).with_filter(osmium.filter.IdFilter([52822])):
        borders.update(m.ref for m in relation.members if m.role == "outer")
    boundary = []
    for way in osmium.FileProcessor(pbf, osmium.osm.WAY).with_filter(osmium.filter.IdFilter(borders)):
        boundary.append([n.ref for n in way.nodes])
    roads = ["motorway", "trunk", "primary", "secondary"]
    select = osmium.filter.TagFilter(
        *(("highway", kind + suffix) for kind in roads for suffix in ("", "_link")),
        ("route", "ferry"), ("railway", "rail"), ("aeroway", "aerodrome"))
    nodes = {n for way in boundary for n in way}
    outline = dict.fromkeys(nodes)
    with (folder / "ways.jsonl").open("w") as out:
        for way in osmium.FileProcessor(pbf, osmium.osm.WAY).with_filter(select):
            refs = [n.ref for n in way.nodes]
            if len(refs) >= 2:
                nodes.update(refs)
                print(json.dumps([way.id, dict(way.tags), refs]), file=out)
    with (folder / "nodes.jsonl").open("w") as out:
        for node in osmium.FileProcessor(pbf, osmium.osm.NODE).with_filter(osmium.filter.IdFilter(nodes)):
            print(json.dumps([node.id, node.location.lon, node.location.lat]), file=out)
            if node.id in outline:
                outline[node.id] = node.location.lon, node.location.lat
    polygons = geo.polygonize([geo.LineString([outline[n] for n in way]) for way in boundary])
    (folder / "boundary.geojson").write_text(geo.to_geojson(geo.union_all(geo.get_parts(polygons))))


if __name__ == "__main__":
    extract(Path(sys.argv[1]))
