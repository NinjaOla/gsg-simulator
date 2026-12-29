"""Builds plates.csv and volcanoes.csv of the game's Earth pack, and prints how often each zone in quake-zones.csv really shakes and erupts.

quake-zones.csv is edited by hand: its percentages were set from what this script prints.

Inputs, all in one folder:
  steps.json   PB2002_steps.json from github.com/fraxen/tectonicplates: plate boundaries of Peter Bird (2003), converted by
               Hugo Ahlenius, Nordpil. Open Data Commons Attribution License.
  quakes.csv   earthquake.usgs.gov/fdsnws/event/1/query?format=csv&starttime=1976-01-01&endtime=2026-01-01&minmagnitude=6
  volc.csv     Holocene volcanoes, erup.csv Holocene eruptions: Global Volcanism Program, Smithsonian Institution, "Volcanoes of the World",
               from webservices.volcano.si.edu (layers Smithsonian_VOTW_Holocene_Volcanoes and Smithsonian_VOTW_Holocene_Eruptions).
Usage: python build_quake_data.py inputs-folder
"""
import csv, gzip, json, os, sys
from collections import Counter, defaultdict

IN, OUT = sys.argv[1], os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../../src/SimEngine.Game/data/packs/earth-old/bodies/earth/climate/simulated")
rows = lambda path: list(csv.DictReader(open(path, encoding="utf-8")))
zones = [(z["Name"], [float(z[k]) for k in ("South", "North", "West", "East")]) for z in rows(f"{OUT}/quake-zones.csv")]

def find(lat, lon):
    for name, (s, n, w, e) in zones:
        if s <= lat <= n and any(w <= lon + turn <= e for turn in (-360, 0, 360)): return name

raw = gzip.decompress(open(f"{OUT}/terrain.bin.gz", "rb").read())
land = raw[768 * 376 * 2:768 * 376 * 3]
at_sea = lambda lat, lon: land[min(375, int((lat + 90) / 180 * 376)) * 768 + int((lon + 180) / 360 * 768) % 768] < 128

with open(f"{OUT}/plates.csv", "w", newline="\n") as f:
    f.write("Lat1,Lon1,Lat2,Lon2,Kind,Speed\n")        # Kind: SUB one plate dives, OCB/CCB they collide, OTF/CTF they slide past, OSR/CRB they part. Speed: mm a year
    for p in (s["properties"] for s in json.load(open(f"{IN}/steps.json"))["features"]):
        f.write(f"{p['STARTLAT']:.2f},{p['STARTLONG']:.2f},{p['FINALLAT']:.2f},{p['FINALLONG']:.2f},{p['STEPCLASS']},{p['VELOCITYLE']:.0f}\n")

quakes, big = Counter(), Counter()
for q in rows(f"{IN}/quakes.csv"):
    lat, lon = float(q["latitude"]), float(q["longitude"])
    if q["type"] != "earthquake" or float(q["depth"] or 0) > 70 or not at_sea(lat, lon): continue
    quakes[find(lat, lon)] += 1; big[find(lat, lon)] += float(q["mag"]) >= 7

# Volcanoes: the eight busiest of each zone since 1800, and some that are famous or matter although they rarely erupt.
FAMOUS = """Vesuvius;Campi Flegrei;Etna;Stromboli;Vulcano;Santorini;Krakatau;Tambora;Agung;Merapi;Pinatubo;Taal;Mayon;St. Helens;Rainier;Hood;Katla;Hekla;Eyjafjallajokull;Askja;Grimsvotn;
Fagradalsfjall;Reykjanes;Fujisan;Hunga Tonga-Hunga Ha'apai;Kilauea;Mauna Loa;Popocatepetl;Nevado del Ruiz;Cotopaxi;El Chichon;Katmai;Nyiragongo;Erebus;Taupo;La Palma;Tenerife;
Soufriere Hills;Pelee;Changbaishan;Cameroon;Piton de la Fournaise;San Francisco Volcanic Field;Lassen Volcanic Center;Huaynaputina;Wolf;Fernandina;Fogo;Deception Island;Crater Lake""".replace("\n", "").split(";")
# Not on the Holocene list, but the reason these zones exist.
EXTRA = [("Yellowstone", 44.43, -110.67, 0.2), ("Uinkaret Field", 36.38, -113.13, 0.3), ("Toba", 2.58, 98.83, 0.2)]       # name, place, weight. Uinkaret lies in the Grand Canyon itself.
def plain(name):                                       # "Ruiz, Nevado del" -> "Nevado del Ruiz"
    parts = name.split(", ")
    return f"{parts[1]} {parts[0]}" if len(parts) == 2 else name
place = {v["Volcano_Number"]: (plain(v["Volcano_Name"]), float(v["Latitude"]), float(v["Longitude"])) for v in rows(f"{IN}/volc.csv")}
erupted, since1800 = Counter(), Counter()
for e in rows(f"{IN}/erup.csv"):
    if e["Volcano_Number"] not in place or e["Activity_Type"] != "Confirmed Eruption" or not e["StartDateYear"]: continue
    year, size = float(e["StartDateYear"]), float(e["ExplosivityIndexMax"] or 0)
    if size < 2: continue
    name, lat, lon = place[e["Volcano_Number"]]
    if year >= 1900: erupted[find(lat, lon)] += 1
    if year >= 1800: since1800[e["Volcano_Number"]] += 1
chosen, seen = [], set()
by_zone = defaultdict(list)
for number, (name, lat, lon) in place.items(): by_zone[find(lat, lon)].append((since1800[number], name, lat, lon))
for zone, vs in by_zone.items():
    vs.sort(reverse=True)
    for k, (n, name, lat, lon) in enumerate(vs):
        if zone and (k < 8 and n > 0 or name in FAMOUS): chosen.append((zone, name, lat, lon, max(n, 0.2))); seen.add(name)
chosen += [(find(lat, lon), name, lat, lon, weight) for name, lat, lon, weight in EXTRA if name not in seen]
order = [z for z, _ in zones]
with open(f"{OUT}/volcanoes.csv", "w", newline="\n", encoding="utf-8") as f:
    f.write("Zone,Name,Lat,Lon,Weight\n")
    for zone, name, lat, lon, weight in sorted(chosen, key=lambda v: (order.index(v[0]), -v[4])):
        f.write(f"{zone},{name.replace(',', '')},{lat:.2f},{lon:.2f},{weight:g}\n")

for z in order:
    print(f"{z:32s} quakes at sea, 6+: {quakes[z] / 50:5.2f} a year = {quakes[z] / 50 / 3.6525:.3f} % a day, 7+: {big[z] / 50:.2f} a year   eruptions: {erupted[z] / 126:.2f} a year = {erupted[z] / 126 / 3.6525:.3f} % a day")
print(f"{'All':32s} quakes 6+: {sum(quakes[z] for z in order) / 50:.0f}, 7+: {sum(big[z] for z in order) / 50:.1f}, eruptions: {sum(erupted[z] for z in order) / 126:.1f} a year; outside every zone: {quakes[None] / 50:.1f} and {erupted[None] / 126:.1f}")
print("missing:", [n for n in FAMOUS if n not in {c[1] for c in chosen}])
