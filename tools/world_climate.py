"""Offline builder for the climate of the earth pack. See src/SimEngine.Game/data/README.md."""

from argparse import ArgumentParser
from collections import Counter, defaultdict
from hashlib import sha256
import json
from pathlib import Path
from urllib.request import urlopen

from netCDF4 import Dataset
import numpy as np
import shapely as geo
from shapely.geometry import shape


ROOT = Path(__file__).resolve().parents[1] / "src" / "SimEngine.Game" / "data"
WORLD = ROOT / "packs/earth-old/bodies/earth"
SOURCE = "https://psl.noaa.gov/thredds/fileServer/Datasets/ncep.reanalysis.derived/surface_gauss/"
RADIUS_M = 6_371_000
MONTH_DAYS = [31, 28 + 7 / 30, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31]
STATIONS = {
    "Manaus": (-60.02, -3.12),
    "New Orleans": (-90.07, 29.95),
    "Oslo": (10.75, 59.91),
    "Delhi": (77.21, 28.61),
    "Alice Springs": (133.88, -23.70),
}


def read_grid(directory, name, units, digest):
    path = directory / f"{name}.mon.ltm.1981-2010.nc"
    if path.exists():
        data = path.read_bytes()
    else:
        with urlopen(SOURCE + path.name, timeout=60) as response:
            data = response.read()
    if sha256(data).hexdigest() != digest:
        raise ValueError(f"Unexpected NOAA file: {path}")
    if not path.exists():
        path.write_bytes(data)
    with Dataset(path) as dataset:
        variable = dataset[name.split(".")[0]]
        values = variable[:]
        if (variable.units != units or variable.dimensions != ("time", "lat", "lon")
                or values.shape != (12, 94, 192) or np.ma.is_masked(values) or not np.isfinite(values).all()):
            raise ValueError(f"Unexpected units, grid or missing values in {path}")
        return tuple(np.asarray(a, dtype=float) for a in (dataset["lat"][:], dataset["lon"][:], values))


def classify(t, p, latitude):
    """Broad gameplay zones, not a formal Koeppen-Geiger classification."""
    hot, cold = max(t), min(t)
    if hot < 10:
        return "Ice cap" if hot < 0 else "Tundra"
    summer = p[3:9] if latitude >= 0 else p[9:] + p[:3]
    winter = p[9:] + p[:3] if latitude >= 0 else p[3:9]
    rain = sum(p)
    threshold = 20 * sum(t) / 12
    threshold += 280 if sum(summer) >= 0.7 * rain else 0 if sum(winter) >= 0.7 * rain else 140
    if rain < threshold:
        # Koeppen's line between hot and cold: 18 C over the whole year.
        heat = "Hot" if sum(t) / 12 >= 18 else "Cold"
        return f"{heat} desert" if rain < threshold / 2 else f"{heat} steppe"
    if cold >= 18:
        if min(p) >= 60:
            return "Tropical rainforest"
        return "Tropical monsoon" if min(p) >= 100 - rain / 25 else "Tropical savanna"
    short_summer = sum(month >= 10 for month in t) < 4
    if cold < 0:
        return "Subarctic" if short_summer else "Continental"
    if min(summer) < 40 and min(summer) * 3 < max(winter):
        # A dry month alone can also occur on cool maritime islands.
        return "Oceanic" if short_summer else "Mediterranean"
    if min(winter) * 10 < max(summer):
        return "Dry winter"
    return "Humid subtropical" if hot >= 22 else "Oceanic"


def write_zones(path, cells, normals):
    """Sets the averages of each zone to the mean of its cells, seen from the northern half. Keeps the colours and other fields."""
    zones = json.loads(path.read_text(encoding="utf8")) if path.exists() else {}
    months = {n["id"]: n["months"] for n in normals}
    by_zone = defaultdict(list)
    for cell in cells:
        by_zone[cell["region"]].append(cell)
    for name, members in by_zone.items():
        area = sum(c["areaM2"] for c in members)
        for field, key in (("temperatureC", "temperatureC10"), ("rainMm", "precipitationMm10")):
            zones.setdefault(name, {})[field] = [round(sum(
                months[c["normal"]][(m + 6) % 12 if c["latitudeE6"] < 0 else m][key] * c["areaM2"] for c in members) / area / 10, 1) for m in range(12)]
    with path.open("w", encoding="utf8", newline="\n") as file:
        file.write("{\n" + ",\n".join(f"  {json.dumps(name)}: {{\n" + ",\n".join(
            f"    {json.dumps(field)}: {json.dumps(value)}" for field, value in zone.items()) + "\n  }" for name, zone in zones.items()) + "\n}\n")


def equal_area(points):
    lon, lat = np.deg2rad(points).T
    return RADIUS_M * np.column_stack((lon, np.sin(lat)))


def intersections(latitudes, longitudes):
    features = json.loads((WORLD / "provinces.geojson").read_bytes())["features"]
    ids, parts = [], []
    for feature in features:
        province = feature["properties"]["province_id"]
        geometry = geo.transform(shape(feature["geometry"]), equal_area)
        if not geometry.is_valid:
            geometry = geo.make_valid(geometry)
        for part in geo.get_parts(geometry):
            if part.area:
                ids.append(province)
                parts.append(part)
    tree = geo.STRtree(parts)
    bounds = np.r_[90, (latitudes[:-1] + latitudes[1:]) / 2, -90]
    y = RADIUS_M * np.sin(np.deg2rad(bounds))
    half = 180 / len(longitudes)
    mapped = set()
    for row in range(len(latitudes)):
        for col, lon in enumerate(longitudes):
            # The cell centred on the dateline intersects both ends of the map.
            spans = [(-180, -180 + half), (180 - half, 180)] if lon == -180 else [(lon - half, lon + half)]
            areas = defaultdict(float)
            for west, east in spans:
                box = geo.box(RADIUS_M * np.deg2rad(west), y[row + 1], RADIUS_M * np.deg2rad(east), y[row])
                pieces = [(i, box.intersection(parts[i])) for i in tree.query(box)]
                for i, part in pieces:
                    areas[ids[i]] += part.area
            areas = {key: value for key, value in areas.items() if value >= 1}
            area = round((y[row] - y[row + 1]) * RADIUS_M * np.deg2rad(2 * half))
            # Normalize overlapping border slivers before quantizing to square metres.
            scale = area / max(area, sum(areas.values()))
            links = [{"provinceId": key, "areaM2": int(value * scale)} for key, value in sorted(areas.items())
                     if value * scale >= 1]
            mapped.update(p["provinceId"] for p in links)
            yield row, col, area, links
    if len(mapped) != len(features):
        raise ValueError(f"Missing provinces: {set(ids) - mapped}")


def cell_id(row, col):
    return 100_000 + row * 1000 + col


def build(directory):
    lat, lon, air = read_grid(directory, "air.2m", "degK",
        "d6bab996c276bd1364f1448df50b9e5088a7236facba8cc907b3fcffec748160")
    y, x, rate = read_grid(directory, "prate.sfc", "Kg/m^2/s",
        "176687e3039fec56a154d18d7d966a67b513d4b28591c8e2feced9ad6695b2f7")
    if not np.array_equal(lat, y) or not np.array_equal(lon, x):
        raise ValueError("Temperature and precipitation grids differ")
    lon = (lon + 180) % 360 - 180
    stations = {cell_id(int(np.argmin(abs(lat - y))), int(np.argmin(abs(lon - x)))): name
                for name, (x, y) in STATIONS.items()}
    normals, cells = [], {}
    for row, col, area, links in intersections(lat, lon):
        key = cell_id(row, col)
        t = (air[:, row, col] - 273.15).tolist()
        p = (rate[:, row, col] * 86400 * MONTH_DAYS).tolist()
        zone = classify(t, p, lat[row])
        coast = sum(link["areaM2"] for link in links) < area * 0.5
        surface = "coast" if coast else "desert" if zone.endswith("desert") else (
            "forest" if zone in ("Tropical rainforest", "Tropical monsoon", "Subarctic") else "grassland")
        monsoon = zone in ("Tropical monsoon", "Dry winter")
        if not links:
            surface = "ocean"
            if max(t) < 10:
                zone = "Polar ocean"
            elif min(t) < 18:
                zone = "Temperate ocean"
            elif monsoon:
                zone = "Monsoon ocean"
            else:
                zone = "Tropical ocean"
        normals.append(dict(id=str(key), months=[
            dict(temperatureC10=round(a * 10), precipitationMm10=round(b * 10)) for a, b in zip(t, p)]))
        cell = dict(cellId=key, bodyId=0, region=zone, areaM2=area, normal=str(key),
                    latitudeE6=round(lat[row] * 1e6), longitudeE6=round(lon[col] * 1e6),
                    surface=surface, provinces=links, neighbors=[])
        if key in stations:
            cell["stationName"] = stations[key]
        if monsoon:
            cell["monsoon"] = True
        cells[key] = cell
    for key, cell in cells.items():
        row, col = divmod(key - 100_000, 1000)
        west, east = (cell_id(row, (col + step) % len(lon)) for step in (-1, 1))
        for other in sorted((west, east, key - 1000, key + 1000)):
            if other in cells:
                cell["neighbors"].append(dict(cellId=other, weight=1))
        upwind = west if 30 <= abs(lat[row]) < 60 else east
        if upwind in cells:
            cell["upwind"] = upwind
    if not stations.keys() <= cells.keys():
        raise ValueError("Station outside mapped cells")
    profile = dict(version=1, gridColumns=len(lon), normalsPeriod="1981-2010", stations=sorted(stations),
                   layers=[], bindings=[], normals=normals, cells=list(cells.values()))
    output = WORLD / "climate/cells.json"
    # The game keeps the averages in a file of their own, in degrees and millimetres, so that mods can change single ones.
    tenths = lambda value: value / 10 if value % 10 else value // 10
    averages = output.parent / "regional/normals.json"
    averages.parent.mkdir(exist_ok=True)
    write_zones(averages.with_name("climateZones.json"), cells.values(), normals)
    with averages.open("w", encoding="utf8", newline="\n") as file:
        file.write("{\n" + ",\n".join(f'  "{n["id"]}": ' + json.dumps(
            [[tenths(m["temperatureC10"]), tenths(m["precipitationMm10"])] for m in n["months"]]) for n in profile.pop("normals")) + "\n}\n")
    with output.open("w", encoding="utf8", newline="\n") as file:
        # One line per spatial record keeps regenerated diffs local.
        encoder = json.JSONEncoder(separators=(",", ":"))
        file.write("{\n")
        for i, (name, value) in enumerate(profile.items()):
            if i:
                file.write(",\n")
            file.write(f'  "{name}":')
            if name == "cells":
                file.write("[\n    " + ",\n    ".join(map(encoder.encode, value)) + "\n  ]")
            else:
                file.write(encoder.encode(value))
        file.write("\n}\n")
    print(len(cells), "cells", Counter(cell["region"] for cell in cells.values()))


if __name__ == "__main__":
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("cache", type=Path, help="directory for the NOAA NetCDF source files")
    args = parser.parse_args()
    args.cache.mkdir(parents=True, exist_ok=True)
    build(args.cache)
