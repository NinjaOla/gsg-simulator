# Land, ocean and provinces

**Partly implemented.** Build the physical world first. Lay administrative
GeoJSON over it. A fjord must still be there with borders hidden, and a lake
must still block a land route with weather switched off.

The [Earth Demo pack](../src/SimEngine.Game/data/README.md#earth-demo)
tests connected ground movement in Norway, Sweden and Finland with its own
copy of Earth's global climate. [Earth Real](../src/SimEngine.Game/data/README.md#earth-real)
tests the opposite extreme: global physical land with only Oslo administered.
It is the full-world datapack. Test features in Earth Demo or Minimal Demo.

This replaces the earlier proposal to make water out of sea provinces in
`world_admin1_ocean`. We can add navigation regions later, but neither a
coastline nor a lake needs a province ID, an owner or a weather cell of its own.

## What we have today

- [Minimal Demo](../src/SimEngine.Game/data/README.md#norway-map-pilot) and Earth
  Demo cut physical water out of land. Ground units can walk a clear direct
  leg or follow mapped roads, bridges, tunnels and ferries. They can reroute
  after a closure, but cannot automatically find an off-road path around a
  lake. Rail and hubs contribute to supply, not unit transport.
- Earth Real uses Natural Earth land and lake cutouts. Stride can pick dry land
  without a province, show urban footprints and point markers, and display
  roads, railways, airports and ports. These links are not a routing graph.
- The [Stride map panel](../src/SimEngine.Game.Ui.Stride/README.md#map-modes-and-layers)
  can show a separate population grid on Earth Real and Earth Demo. It follows
  the land silhouette, not province ownership or weather cells. It neither
  supplies a land mask nor changes where units can move.
- [Earth](../src/SimEngine.Game/data/packs/earth-old/bodies/earth/body.json) has
  provinces but no independent land outline. [Divide](../src/SimEngine.Game/data/mods/divide/bodies/globe/body.json)
  already names a `physicalLand` geometry. The editor exports it, the map
  hash includes it and Stride can draw it.
- Earth's [simulated geography](../src/SimEngine.Game/data/packs/earth-old/bodies/earth/climate/simulated/geography.json)
  has 16 lake outlines with depth and surface height. They affect weather,
  not [world loading](../src/SimEngine/State/Loading/GeoJson/GeoJsonWorldLoader.cs).
  `marine.geojson` contains maritime claims, not a water mask.
- The loader makes every province land and finds neighbours by shared edges.
  [MovementNetwork](../src/SimEngine/State/Movement/MovementNetwork.cs) normally
  uses distances between province centres. A hole drawn in a province alone
  cannot make a route go around a lake inside it.

Spot checks against the current Earth polygons, in **longitude, latitude**
order. These are checks of the files, not results from a future route solver.

| Point | Province polygon today | Required physical result |
| --- | --- | --- |
| Alta (23.27, 69.97) | Finnmark, 1062 | Land in Finnmark |
| Altafjord (23.20, 70.05) | None | Ocean, connected to open sea |
| Lake Superior (-87.5, 47.5) | Michigan, 3562 | Lake, also inside the weather outline |
| Lake Baikal (108, 53.5) | Irkutsk, 2602 | Lake, also inside the weather outline |

## What owns each answer

| Question | Source of truth |
| --- | --- |
| Land, lake or ocean here? | Physical geography, independent of administration and weather |
| Which province administers this land? | Current province polygons clipped to dry land |
| Can a unit get there, and how far is it? | Engine movement graph built from physical geometry and permitted crossings |
| What does the player see and select? | The same geography, with optional political and weather overlays |
| Which weather readings describe a route? | Editor-approved links to existing cells or surface subcells |

Reuse `body.json` → `physicalLand` → `land.geojson` (a Polygon or
MultiPolygon of **dry land**). Add a proposed optional `lakes` →
`lakes.geojson` with stable water-body IDs and outlines. Generate both from
one set of shorelines: lake water is cut out of land, islands are put back,
and lake polygons exclude those islands. The remaining water within map
coverage is ocean, including fjords. A regional extract must distinguish its
outer cut from a real shore. Never infer ocean from a missing province.

Keep `provinces.geojson` as the starting administration. Preserve the source
boundaries for editing; generate the playable land portions by intersection.
A province can have several disconnected pieces under one `province_id`.
Redrawing a border changes administration, never the physical outline.
Treat water rights, fishing zones and naval regions as separate overlays.

## Delivery order

The steps below are acceptance targets for the full rollout, not a list
of features available in every pack. In particular, a separate lake layer,
automatic off-road detours and common editing and picking across all clients
remain goals.

### 1. Prove the geometry in two small maps

Start with a hand-drawn fixture: a narrow fjord, an island, a lake with an
island, and a province border through the lake. Put both banks of the fjord
in **one** province. Add an unassigned patch of dry land. This catches errors
that a full world can hide.

The separate [Norway pilot](../src/SimEngine.Game/data/README.md#norway-map-pilot)
uses Kartverket N250 for all 15 mainland counties. Inspect **Altafjord,
Porsangerfjord and Iešjávri** first. The old Altafjord probe (23.25, 70.05)
is on land in N250; the revised probe is in water on both maps.
Keep the shipped Earth geography unchanged. Use the existing [Finnmark comparison](gameplay/map-and-territory.md#where-the-map-comes-from)
as a starting point, not proof that the new shoreline is accurate.

- Compare the current outline with more detailed coastline and inland-water
  polygons. Evaluate Natural Earth for the global baseline and OpenStreetMap
  for the Norway pilot. A finer display mesh cannot recover a missing inlet.
- Before importing anything, check the source terms and follow
  [the data rules](../AGENTS.md). Keep ODbL inputs and their derivatives in
  their own files, separate from other data. Record source, date, processing
  and required credit in [THIRD-PARTY.md](../THIRD-PARTY.md) when added.
- In `SimEngine.WorldGen`, simplify shared shorelines together in metres,
  not degrees. Compare 250 m, 500 m and 1 km tolerances side by side at
  the same regional play zoom. These are trial settings, not accuracy
  requirements. Choose the simplest outline that keeps the fjords
  recognisable and the routes intact. Keep extra points locally at narrow
  mouths, ports and crossings rather than increasing detail worldwide.
- Record vertex count, file size, load time, lost islands, closed channels
  and misplaced ports. Use simpler outlines for distant views only.

**Pass:** a continuous water path runs from each fjord head to the sea,
the lake is not connected to the ocean, and test points on both banks and
islands stay dry. No protected channel closes at gameplay resolution.

### 2. Put the provinces on top

Extend the existing pack loader, editor and `WorldCatalog.LoadMap` rather
than adding a second map format. An inland border can stop short of a more
detailed coast, and a new island may have no assignment. Report gaps,
overlaps and ambiguous coastal endpoints for explicit repair. Do not silently
give an island to the nearest province or discard it. Allow deliberately
unassigned land where the scenario permits it.

Build a spatial index for surface and province lookups. Use the same fixed
coordinate precision and boundary tie-breaks in editor, client and engine.
Validate holes, islands, shared edges and the date-line seam. Preserve IDs,
capitals and ownership. Refit and validate [assigned population grids](../src/SimEngine.Game/data/README.md#rebuild-the-nordic-grid)
after changing shorelines or provincial coverage. Geometry alone does not seed residents.
A province with no dry land left needs
review, not silent deletion. Keep an on-land anchor for labels or routes
when a geometric centroid falls in water.

**Pass:** the pilot point checks agree across loaders. Moving an inland
border leaves the land and lake files byte-identical. Unassigned land is
still land. A shore shared only across water gives no land connection.

### 3. Draw, pick and edit the same surface

Draw ocean, dry land and lakes first, then clip political fills and borders
to land. Use the same result in Stride, the editor and the optional console
map. In `GlobePickScript`, check physical geography before selecting a
province. The current province **or** land test can turn a lake back into
land. Keep the nearest province as a label hint only.

Follow the [editor layer rules](world-editor-plan.md): separate coast/lake
edits from province edits, preview affected places and crossings, support
undo and round-trip the pack. Zoom may simplify drawing but not picking or
movement. Preserve visible narrow water at playable zoom.

**Pass:** select an island, lake, fjord and both banks on the globe and flat
map. Toggle borders and weather, edit a province, export and reopen. The
surface at every point stays the same.

### 4. Make water count for movement

Keep pathfinding in `SimEngine`. Province adjacency still answers political
questions. For physical maps, build a separate land graph from connected
walkable areas, with passage points around obstacles and explicit links for
bridges, tunnels and ferries. Start with a polygon navigation mesh for the
pilot. Do not make a whole province, or even a connected peninsula, a single
movement node. A province-only order needs a defined land destination;
point orders must retain their endpoints even inside one province.

Validate each ordinary route segment against dry land, not just its ends.
Measure distance along the route using the body's radius. Keep stable node
ordering and integer costs. An explicit crossing connects its two landings
only, and only for allowed movement types. Never turn the water underneath
into land. Keep lake and ocean navigation separate; full naval gameplay,
ice crossings and seasonal changes come later.

**Pass:** opposite banks in the same province require a detour around the
fjord head. A route around a lake is longer than the straight line. An
island is unreachable until a crossing opens; closing it removes that route.
Changing only an administrative border creates no physical shortcut.

#### Mountain passes

Add a separate [passability layer](gameplay/map-and-territory.md#mountain-passes-and-chokepoints)
on dry land. Start with editor-drawn barriers and explicit routes through
them. Later, use slope and local relief to suggest barriers for review.
Elevation alone would wrongly block high, flat plateaus.

For each movement type, remove forbidden off-road connections from the
engine graph rather than giving them a high cost. Keep permitted road,
trail and tunnel links through the barrier. Enter or leave them only at
valid access points. A tunnel crossing a surface road is not a junction.
Generate tracks and calculate supply routes under the same restrictions.
Keep the only usable crossing when simplifying the network.

**Pass:** add two valleys in one province to the small fixture. Trucks must
follow a winding pass road for its full length. Close it and verify that
trucks cannot cross, even by creating a track, while a separate foot trail
still works for walkers. Open a second road and verify that freight can
reroute without changing the terrain or province boundary.

### 5. Link the map to existing weather

**The lake polygon is an editor underlay, not input to WeatherSim.** Keep
the current grids, lake outlines, depths, elevations and starting weather.
Do not generate weather lakes from physical shorelines. The map says where
the water is. Weather can change whether a particular route is usable today.

#### Mark cells in the editor

1. Show the climate grid over the physical map. Select a coastline, lake,
   swamp or crossing. Start with whole cells.
2. **Show subcells** reveals existing [WeatherSim surface tiles](../tools/WeatherSim/src/WeatherSim.Core/Geography/Terrain.cs)
   where available. On the default Earth grid a refined cell has 4 × 4
   subcells, roughly 50 km each. A uniform cell has one surface reading.
   Zooming in does not create extra simulation detail.
3. **Auto-mark** suggests intersecting cells or subcells and shows their
   overlap with the underlay. Add or remove individual marks before applying.
   For example, pick the water subcells along a fjord and the land subcells
   for the road beside it. Flag a mismatch if a narrow inlet or lake has no
   matching water subcell. Never reclassify the whole cell to make it fit.
4. Save the feature ID, grid location and optional subcell selection with
   the scenario, not runtime tile indices. Preserve manual choices on reopen.
   Flag stale links after shoreline, grid or refinement changes.

Show the resolution of each reading. Snow and soil water can vary by
subcell, but [ice is shared across a WeatherSim cell](../tools/WeatherSim/src/WeatherSim.Core/Layers/SurfaceLayer.cs).
Selecting two parts of a lake in that cell does not give two independent ice
readings. Never use sea ice as evidence that a nearby lake has frozen.

#### Apply conditions in movement

Keep the base graph. After weather settles, the engine checks the latest
readings for each affected link and movement type before routing or entering
it. Show the reason for a closure and reroute or wait. Do not redraw terrain.

| Feature | Normal rule | Temporary change |
| --- | --- | --- |
| Lake | No ordinary land route | Open a designated crossing only when ice conditions along the whole crossing meet the rule for that unit. Close it on thaw |
| Swamp | Slow off-road travel where allowed | Saturated ground can stop vehicles while a raised road stays open. Reopen once the ground drains |
| Mountain pass | Use the road through the ridge | Heavy snow can close the road until conditions improve or crews clear it |

Start with soil wetness and snow already available to gameplay. WeatherSim
models ice, but the [daily gameplay summary](../src/SimEngine.Game/Weather/WeatherSim/LiveWeather.cs)
does not yet report lake ice. Expose that reading before enabling ice routes.
A cold air temperature, an unrelated frozen part of a large lake or a missing
reading must not open a crossing. Without weather, use the base rules.

**Pass:** auto-mark a mixed coast, correct one subcell and reopen the project.
The correction survives without counting both parent and subcell. Weather
inputs and `start.state` stay unchanged. Test a crossing before freeze,
while frozen and after thaw, and a swamp before rain, when saturated and
after drainage. Only eligible routes change; the polygons do not.

### 6. Roll out without breaking other worlds

Keep the legacy province-only fallback for packs without `physicalLand`
and preserve existing Divide exports without a lake layer. Include new
gameplay geometry, cell links, crossing rules and graph build version in the content
hash for opted-in packs. Load the same static inputs locally on server and
client through the world catalog; do not send shapes over the wire. Save
campaign border changes and crossing state separately from the base map.

Before replacing Earth, repeat all four spot checks on a staged Earth pack, run the
loader, movement and editor suites, and verify deterministic routes after
save/load, matching client/server results and rejection of mismatched maps.
Measure whole-world build time, memory and route cost. Expand beyond Norway
only when the pilot improves shoreline detail without losing connectivity
or changing unrelated province IDs. Publish a versioned pack, not a silent
rewrite of existing saves.
