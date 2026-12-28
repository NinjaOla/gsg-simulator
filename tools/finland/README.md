# Earth Next: Finland

Run from the repository root with a working directory `$W` outside the pack.
Use Python 3, osmium 4.4.0, NetworkX 3.7, Shapely 2.2.0, pyproj 3.8.0 and
pyshp 3.2.0. `earth` below is Earth Next's **updated Nordic** mask, not the
previous Norway-only pack.

```sh
earth=src/SimEngine.Game/data/packs/earth-next/bodies/earth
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
