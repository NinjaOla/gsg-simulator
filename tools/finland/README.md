# Earth Demo: Finland

Run from the repository root with a working directory `$W` outside the pack.
Use Python 3, osmium 4.4.0, NetworkX 3.7, Shapely 2.2.0, pyproj 3.8.0 and
pyshp 3.2.0. `earth` below is Earth Demo's **updated Nordic** mask, not the
previous Norway-only pack.

```sh
earth=src/SimEngine.Game/data/packs/earth-demo/bodies/earth
curl -fL https://download.geofabrik.de/europe/finland/finland-261227.osm.pbf -o "$W/fi.pbf"
python tools/finland/extract.py "$W"
python tools/finland/rivers.py "$W" "$earth/land.geojson"
```

Extract SHA-256 `72acf46bec12750cdfad87904be18068a0a80816f189618b9a376a5b83266192`.
The river databases are [© OpenStreetMap contributors](https://www.openstreetmap.org/copyright),
[ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/). Keep separate
from non-OSM data. Retain notices and provide the editable derived GeoJSON
under the same terms with releases.

These are selected reaches, not whole drainage systems. Follow directed
river nodes between the explicit waypoints, favouring the named branch,
including through lakes. Join two short dam gaps on Oulujoki. Preserve the
Muonionjoki–Torne and Ounasjoki–Kemijoki confluences. Simplify at 90 m in
ETRS-TM35FIN (EPSG:3067). Classify 100 m or shorter steps by midpoint
against the physical mask, splitting on the trace, not copying shoreline
geometry. Torne, Kemi, Ii and Kokemäki reach physical water. The mapped
Oulu, Vantaa and Porvoo mouths stop on simplified land. Vuoksi ends at
the edge of coverage. Kymijoki and Teno are deferred. These lines alone
do not create movement barriers.

## Hub access

```sh
python tools/finland/hubs.py "$earth/land.geojson"
```

Thirteen international airport and fourteen industrial port points are
hand-placed gameplay approximations, not a survey of docks, runways or
current services. Move offshore seeds to the closest land inset by 80 m
in EPSG:3067. The simplified coast pushes Kemi and Tornio several kilometres
inland. Do this before network generation to preserve hub connections.

## National transport

```sh
python tools/finland/transport.py "$W" "$earth/provinces.geojson"
python tools/finland/borders.py
```

Both networks use the dated OSM input above and are separate ODbL
databases. Generate together to check 3 km interchange opportunities.
Only shared way nodes create junctions. Retain the main connected component;
the extract extends past the frontier, so exclude the first foreign ways
at handoffs and Swedish 99 and its feeders. Keep motorway and trunk,
numbered primary below 100 and the archipelago road 180 with car ferries.
Use shortest paths over secondary/other primary roads and ramps to join
detached corridors and local junctions up to 1.5 km apart. Motorways are
highway; other links default to paved. Keep mapped bridges and tunnels.
Omit other ferries and isolated networks, including Åland roads.

Use ETRS-TM35FIN and preserve junctions, route and structure changes,
province transitions, nearest cross-mode access within 3 km and endpoints
within 3.05 km of hubs. OSM editing breaks are not gameplay junctions.
Verify connectivity and unchanged total length before simplifying normal
links at 100 m and structures at 35 m. Export six decimal places.
Four road ends match Sweden (two E4 carriageways, 98 and E45/959).
Five original alignment stubs (5–25 m) separately join the existing
Norway ends at Kilpisjärvi, Kivilompolo, Karigasniemi, Utsjoki and Näätämö.
Generalised province edges can put Finnish transport on the other side of
the Torne near Tornio and Pello. The network is undirected; parallel
carriageways are distinct, and closing one does not close both.

Rail uses the connected `railway=rail` network as a proxy for operational
lines. Exclude service tracks, tourism, test, disused and private/no-access
ways; do not infer track counts, electrification or timetabled services.
Tornio meets the Swedish side at `[24.150732,65.827853]`. Helsinki–Vuosaari
is within 1.1 km of both modes. Not all terminals interchange: Kokkola
port and the airports at Tampere, Kokkola, Oulu, Kajaani, Ivalo, Kuusamo
and Mariehamn are beyond 3 km of the selected endpoints.

Graph checks with the adjacent country layers found a single connected
Finnish network per mode and four shared road nodes and one shared rail
node with Sweden. Removing `fi-roads-30067649-0` leaves a roughly 143 km
road detour via another crossing. These are endpoint graph checks, not
engine, rendering or live supply tests.

## Urban areas

```sh
curl -fL https://naturalearth.s3.amazonaws.com/10m_cultural/ne_10m_urban_areas.zip -o "$W/ne.zip"
python tools/finland/settlements.py "$W" "$earth/land.geojson"
```

Source: [Statistics Finland](https://stat.fi/en/statistics/vaerak), Population
structure, 15k6 (31 December 2025), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
The importer downloads the total-age, total-sex slice to `$W/pop` unless
cached. Sum only `KUxxxTAyyyy` rows by urban code `yyyy` across municipalities;
discard municipality totals. Helsinki's 1,414,745 includes Tikkurila,
which has no second population. Include all 183 urban areas from 2,000
residents plus eight Arctic and border exceptions. Thresholds are 10k/50k/200k
for town/city/metropolis. Labels omit statistical suffixes; `anchors.txt`
lists hand-placed approximate centres and occasional display name overrides.
Move centres that miss simplified land to the closest 80 m inset (maximum
adjustment 1.9 km). The main Natural Earth built-up area containing Helsinki
is a gameplay footprint, not the 2025 statistical boundary: simplify at
150 m in EPSG:3067, intersect with pack land, keep the largest part.
All 192 markers including Tikkurila passed dry-land and Finnish province
checks with the Nordic mask. No population is copied to provinces.

Downloaded SHA-256:
`6d3b083699ce003287b8e457d833682a5d776d25badfe8a9379903856ded5572` (`pop`),
`2c593114e954ce1adb297ddee5465f05d9e81fa0a26deb13f8500d58a00d7051` (`ne.zip`).
