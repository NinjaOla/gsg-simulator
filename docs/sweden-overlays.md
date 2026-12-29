# Earth Demo: Swedish overlays

Run from the repository root with the Nordic land mask installed. Use
Python 3, Shapely 2.2.0 (GEOS 3.14.1), pyproj 3.8.0 and pyshp 3.2.0.
All commands use a local `inputs/` directory; do not commit it.

## Rivers

```sh
mkdir -p inputs
world=src/SimEngine.Game/data/packs/earth-demo/bodies/earth
curl -fSL https://naturalearth.s3.amazonaws.com/10m_physical/ne_10m_rivers_lake_centerlines.zip -o inputs/rivers.zip
python tools/sweden_rivers.py inputs/rivers.zip "$world/land.geojson"
```

Natural Earth 1:10m Rivers + Lake Centerlines 5.0.0, public domain.
The script lists the nine selected downstream sequences including the
Nordre outlet of the Göta system. Join source and lake records at small
seams (under 0.002°), remove doubled-back joins by simplifying at 150 m in
SWEREF 99 TM (EPSG:3006), snap mouths to the nearest mapped bank, then
split on dry land and mark hidden water sections. Six-decimal WGS84 output.
These are generalised visual reaches, not a barrier or a bridge inventory.
Starts are not necessarily headwaters; the two Vänern tributary/outlet
traces stop at the lake, and the Finnish layer handles the Torne border.

## Transport

Use osmium 4.4.0 and NumPy 2.6.0 in addition to the packages above.
The dated OpenStreetMap (ODbL 1.0) extract is from Geofabrik, not
the moving `latest` alias. Preserve the input locally for repeat builds.

```sh
curl -fSL https://download.geofabrik.de/europe/sweden/sweden-261227.osm.pbf -o inputs/se.pbf
echo '97c50949b91b1595f340d6184af1de44  inputs/se.pbf' | md5sum -c -
python tools/sweden_extract.py inputs
python tools/sweden_transport.py inputs
```

Keep OSM derivatives in their own files. Trim by OSM relation 52822
using representative way nodes, with explicit way choices on the Finland
seam. The small `border-joins.geojson` files are map adapters, not surveyed
links: match the listed OSM termini to existing Norwegian endpoints under
25 m away, without editing either source. R73 needs no adapter. Four
Swedish road endpoints connect directly to Finland (both E4 carriageways,
98 and E45). Ten distinct Norwegian road termini connect including the
AC 1116 connector to E12.

Select motorways, E and national numbers through 99, key regional routes
136, 137, 392, 395 and AC 1116, and Gotland's main roads. Use other
primary/secondary roads and ramps only for connections. Join the
Nynäshamn and Oskarshamn car ferries to Visby using mapped road nodes
for landings. These include approximate terminal access (up to 1.7 km at
Nynäshamn to reach dry land). No international ferries.

Split at shared OSM nodes, not polyline crossings. In EPSG:3006 sample
each through route by the nearest link endpoint to each occupied 12 km
cell centre, also keeping border and ferry nodes. Multi-source shortest
paths select one mapped path per neighbouring sample pair, penalising
connectors by 2×. Paths using over 2 km of connectors are retained only
to join components. Use the connected mainland network. This drops
redundant carriageways and ramps; traffic is undirected. These samples,
junctions and property changes, not arbitrary OSM editing splits, set
the initial gameplay access points. Join matching links only at other
degree-two nodes, checking vertex and endpoint degrees, then simplify
normal links at 100 m and structures at 35 m. IDs use source node IDs.
Highways are mapped motorways; other surfaces default to paved.

The resulting 9,768 road links form one endpoint component across all
21 counties. In an undirected endpoint check, removing the E4 bridge
`se-roads-5352830353-241832-241832` left a detour between its ends.
Mapped structures are not inferred from the coarser water or river
geometry; shore discrepancies are possible. These are data checks,
not an engine routing or render test.

### Railways

The same run selects `railway=rail` with main, branch or unspecified
usage and no service tag, allowing crossovers as connectors. Skip
private, prohibited, preserved and disused ways. This is a proxy for
operational lines on the extract date, not a service timetable. Do not
assume track counts or electrification. Sampling uses line names where
available. Of 1,245 candidate samples, 1,182 are in the connected
mainland component; isolated networks, industrial spurs and yards are
outside this pass.

The 6,142 links have endpoints in all 20 mainland counties. They meet
four existing Norway lines and Finland's rail endpoint at Gränsbron.
The road and rail networks have 47,757 endpoint pairs within 3 km
(SWEREF 99 TM), not necessarily distinct stations. Finland's four
road endpoints and the rail endpoint were compared for exact equality.

### Hubs

The transport script takes interior points of ten selected OSM
`aeroway=aerodrome` ways by IATA code, treating Ronneby as dual use
and the others as international gateways (including seasonal traffic).
The eleven separate port markers are hand-placed gameplay locations,
not a dock inventory. They approximate industrial ports and Karlskrona
naval base; where necessary move inland to the nearest dry surface inset
150 m in EPSG:3006, rounding to four decimals. Keep both regional and
military game roles separate from the underlying source geometry.

Six explicit road access samples cover Malmö, Sälen and Skavsta airports
and Göteborg, Oxelösund and Gävle ports. All 21 hubs are on dry land
within 3 km of at least one retained transport endpoint (maximum 2.944 km).

## Settlements

```sh
curl -fSL 'https://geodata.scb.se/geoserver/stat/wfs?service=WFS&REQUEST=GetFeature&version=1.1.0&TYPENAMES=stat:Tatorter_2025&outputFormat=geopackage' -o inputs/se.gpkg
python tools/sweden_cities.py inputs/se.gpkg "$world/land.geojson"
```

Statistics Sweden's 2025 statistical localities (CC0) supply urban
populations, not municipality totals. Use `kod` as the stable key. Of
445 localities at or above 2,000, 439 intersect dry land inset 80 m.
Stenhamra, Resarö, Abborrberget, Hönö och Öckerö, Styrsö och Donsö
and Vi lack a suitable anchor and are omitted rather than relocated.
The same applies to Arjeplog among smaller strategic candidates. Keep
Övertorneå, Töcksfors, Tärnaby, Överkalix and Karesuando for border
and inland route coverage. Halmstad in Halland and the Norwegian
Halmstad are different localities and retain separate identities.

Use Norway's settlement thresholds. Place points at the largest dry
urban component's centroid or an interior point. Stockholm spans the
Mälaren outlet: use the whole locality's centroid if dry. Buffer the
built-up area out and in by 450 m, simplify at 350 m, clip to inset
land and keep components at least 1 km². Rinkeby (Wikidata Q2575195,
CC0, rounded to six decimals) is checked inside both the source area
and the playable footprint; it references Stockholm's population.
