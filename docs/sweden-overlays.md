# Earth Next: Swedish overlays

Run from the repository root with the Nordic land mask installed. Use
Python 3, Shapely 2.2.0 (GEOS 3.14.1), pyproj 3.8.0 and pyshp 3.2.0.
All commands use a local `inputs/` directory; do not commit it.

## Rivers

```sh
mkdir -p inputs
world=src/SimEngine.Game/data/packs/earth-next/bodies/earth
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
