# Land, ocean and provinces

**Plan, not shipped.** Build the physical world first. Lay administrative
GeoJSON over it. A fjord must still be there with borders hidden, and a lake
must still block a land route with weather switched off.

This replaces the earlier proposal to make water out of sea provinces in
`world_admin1_ocean`. We can add navigation regions later, but neither a
coastline nor a lake needs a province ID, an owner or a weather cell of its own.

## What we have today

- [Earth](../src/SimEngine.Game/data/packs/earth/bodies/earth/body.json) has
  provinces but no independent land outline. [Divide](../src/SimEngine.Game/data/mods/divide/bodies/globe/body.json)
  already names a `physicalLand` geometry. The editor exports it, the map
  hash includes it and Stride can draw it.
- Earth's [simulated geography](../src/SimEngine.Game/data/packs/earth/bodies/earth/climate/simulated/geography.json)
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
| Altafjord (23.25, 70.05) | None | Ocean, connected to open sea |
| Lake Superior (-87.5, 47.5) | Michigan, 3562 | Lake, also inside the weather outline |
| Lake Baikal (108, 53.5) | Irkutsk, 2602 | Lake, also inside the weather outline |

## What owns each answer

| Question | Source of truth |
| --- | --- |
| Land, lake or ocean here? | Physical geography, independent of administration and weather |
| Which province administers this land? | Current province polygons clipped to dry land |
| Can a unit get there, and how far is it? | Engine movement graph built from physical geometry and permitted crossings |
| What does the player see and select? | The same geography, with optional political and weather overlays |
| How much water influences a weather cell? | An area summary at the weather model's resolution |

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

### 1. Prove the geometry in two small maps

Start with a hand-drawn fixture: a narrow fjord, an island, a lake with an
island, and a province border through the lake. Put both banks of the fjord
in **one** province. Add an unassigned patch of dry land. This catches errors
that a full world can hide.

Then make a separate Norway pilot around **Altafjord and Porsangerfjord**,
including an inland lake such as **Iešjávri**. Keep the shipped Earth pack
unchanged. Use the existing [Finnmark comparison](gameplay/map-and-territory.md#where-the-map-comes-from)
as a starting point, not proof that the new shoreline is accurate.

- Compare the current outline with more detailed coastline and inland-water
  polygons. Evaluate Natural Earth for the global baseline and OpenStreetMap
  for the Norway pilot. A finer display mesh cannot recover a missing inlet.
- Before importing anything, check the source terms and follow
  [the data rules](../AGENTS.md). Keep ODbL inputs and their derivatives in
  their own files, separate from other data. Record source, date, processing
  and required credit in [THIRD-PARTY.md](../THIRD-PARTY.md) when added.
- In `SimEngine.WorldGen`, simplify shared shorelines together in metres,
  not degrees. Compare several tolerances against the unsimplified pilot.
  Record shoreline error, file size, load time, lost islands, closed channels
  and misplaced ports. Protect narrow mouths and crossings explicitly.
  Generate cheaper outlines for distant views only.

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
population, capitals and ownership. A province with no dry land left needs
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

### 5. Feed weather without making weather the map

Keep the existing regional and simulated grids. Sample land, lake and ocean
coverage from the physical polygons at each grid's resolution. Small lakes
can affect movement even if too small for a separate weather sample. Relate
existing named lakes to physical IDs, retaining depth and surface height.
Convert weather shore coordinates (`lat, lon`) explicitly to GeoJSON
(`lon, lat`). Do not cut the same lake out twice.

Update `PlanetFiles`, `PlanetImport` and `ClimateGrid` so an administrative
edit only updates province intersections. Preserve authored normals and
stations. When physical coverage changes, rebuild affected weather inputs
and invalidate incompatible starting weather. In WeatherSim, keep lake
identity even for cells already marked water: today its lake test starts
with land cells only.

**Pass:** a border edit leaves weather inputs unchanged apart from province
overlaps. A lake edit updates coverage, not the grid layout. The movement
result is identical with regional, simulated or no weather.

### 6. Roll out without breaking other worlds

Keep the legacy province-only fallback for packs without `physicalLand`
and preserve existing Divide exports without a lake layer. Include new
gameplay geometry, crossing data and graph build version in the content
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
