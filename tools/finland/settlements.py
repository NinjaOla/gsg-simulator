"""Aggregate Statistics Finland's urban parts by national locality code."""
import json
import re
import sys
from collections import Counter
from pathlib import Path
from urllib.request import Request, urlopen

import shapefile
import shapely as s
from shapely.ops import nearest_points

from common import feature, inverse, land, project, write

work = Path(sys.argv[1])
mask = land(sys.argv[2])
url = "https://pxdata.stat.fi/PxWeb/api/v1/en/StatFin/vaerak/15k6.px"
if not (work / "pop").exists():
    variables = json.load(urlopen(url))["variables"]
    query = [{"code": v["code"], "selection": {"filter": "item",
              "values": v["values"] if i == 1 else v["values"][:1]}}
             for i, v in enumerate(variables)]
    request = Request(url, json.dumps({"query": query, "response": {"format": "json-stat2"}}).encode(),
                      {"Content-Type": "application/json"})
    (work / "pop").write_bytes(urlopen(request).read())
data = json.loads((work / "pop").read_text())
areas = data["dimension"]["taajama_5_20190801"]["category"]
totals, names = Counter(), {}
for code, index in areas["index"].items():
    if re.fullmatch("KU[0-9]{3}TA[0-9]{4}", code):
        totals[code[7:]] += data["value"][index]
        names[code[7:]] = re.sub(" (cl|pv|rsa)$", "", areas["label"][code][7:])

s.prepare(mask)


def dry(x, y):
    point = s.Point(float(x), float(y))
    if mask.contains(point):
        return point
    local = mask.intersection(point.buffer(.12))
    inside = s.transform(local, project, interleaved=False).buffer(-80)
    origin = s.transform(point, project, interleaved=False)
    match = nearest_points(origin, inside)[1]
    print(point, "moved", round(origin.distance(match)), "m")
    result = s.set_precision(s.transform(match, inverse, interleaved=False), 1e-6)
    assert mask.contains(result)
    return result


features = []
for row in Path(__file__).with_name("anchors.txt").read_text().splitlines():
    key, x, y, *label = row.split()
    n = totals[key]
    kind = ("metropolis" if n >= 200000 else "city" if n >= 50000 else "town" if n >= 10000
            else "small-town" if n >= 2000 else "strategic")
    props = dict(name=" ".join(label) or names[key], type=kind, population=n, populationYear=2025)
    geom = dry(x, y)
    if key == "0001":
        props["anchor"] = geom.coords[0]
        urban = shapefile.Reader(str(work / "ne.zip"))
        area = next(p for r in urban.iterShapes(bbox=(24.8, 60.15, 25.1, 60.3))
                    if (p := s.geometry.shape(r.__geo_interface__)).contains(geom))
        area = s.transform(area, project, interleaved=False).simplify(150)
        area = s.transform(area, inverse, interleaved=False).intersection(mask)
        geom = max(s.get_parts(area), key=lambda part: part.area)
        assert geom.contains(s.Point(props["anchor"]))
        centre = s.Point(25.044, 60.292)
        assert geom.contains(centre)
        features.append(feature("tikkurila", dict(name="Tikkurila", type="local-centre",
                                                  populationIncludedIn="fi-stat-0001"), centre))
    features.append(feature("stat-" + key, props, geom))

assert all("fi-stat-" + k in {f["id"] for f in features} for k, n in totals.items() if n >= 2000)
assert len(set(f["properties"]["name"] for f in features)) == len(features)
write("cities", "urban", features)
