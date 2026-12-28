"""Stage candidate way geometry from Finland's dated Geofabrik extract."""
import json
import sys
from pathlib import Path

import osmium

work = Path(sys.argv[1])
roads = "motorway motorway_link trunk trunk_link primary primary_link secondary secondary_link".split()
filters = [("highway", h) for h in roads] + [
    ("railway", "rail"), ("waterway", "river"), ("route", "ferry")]
ways = (osmium.FileProcessor(str(work / "fi.pbf"))
        .with_locations("sparse_mem_array")
        .with_filter(osmium.filter.EntityFilter(osmium.osm.WAY))
        .with_filter(osmium.filter.TagFilter(*filters)))
with (work / "ways").open("w") as out:
    for way in ways:
        tags = dict(way.tags)
        if tags.get("railway") == "rail" and tags.get("service"):
            continue
        if tags.get("route") == "ferry" and not (
                tags.get("motor_vehicle") == "yes" or tags.get("motorcar") == "yes"):
            continue
        coords = [(n.lon, n.lat) for n in way.nodes]
        if len(coords) > 1:
            print(json.dumps([way.id, tags, coords], ensure_ascii=False), file=out)
