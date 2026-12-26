# World editor plan

**Implemented first release:** the Stride executable starts a separate
[editor scene](../src/SimEngine.Game.Ui.Stride/Editor/WorldEditorScene.cs)
when passed `--editor`. It creates its own `Game` before any client, menu,
server or session starts. Sharing the host keeps one Windows/Linux asset
build and one set of globe controls. Project data, geometry, validation and
export live in the [headless .NET tool](../tools/SimEngine.WorldEditor/).
No Game Studio installation is needed.

## Run and make a first island

From the repository root on Windows:

```sh
dotnet run --project src/SimEngine.Game.Ui.Stride -- --editor
```

On a Linux desktop configured for Stride (SDL2, Vulkan, FreeType and the
Stride native shader compiler available to the runtime), select Linux/Vulkan:

```sh
dotnet run --project src/SimEngine.Game.Ui.Stride -p:StridePlatform=Linux -p:StrideGraphicsApi=Vulkan -- --editor
```

For headless Linux use `bash tools/stride-devbox/start.sh --editor --interactive`
and the [devbox controls](../setup-stride-devbox.md#keep-the-game-running).
The devbox uses `/output/isles.world.json` in the mounted `artifacts/stride/`.
For example, `bash tools/stride-devbox/start.sh --editor Land 'Flat map'`
captures the flat editor without keeping a container running.

1. The default project is `isles.world.json`. Pass another project path
   after `--editor` to open it. **World** creates a globe from an ID, radius
   and grid width (even, 4–360, half as many rows; 0 disables climate).
   **Resize** preserves geography. **Replace climate grid** resets that
   scenario's climate, report cells and rules; undo if needed.
2. Select **Land** and drag on the globe. The first land belongs to the
   Island state, already Alpha's capital. **Ocean** cuts lakes or coastlines.
   Right-drag to orbit or pan the flat map, wheel to zoom. **Draw polygon** accepts corners in
   either view, **Back one** removes a point, **Fill** commits, Esc cancels.
3. **States → Add state** then paint over part of the island. Shift-click
   picks a state. **Countries** assigns whole states; enter a unique tag and
   name to add a country. Its first assignment becomes its capital. Repair
   any capitals displaced by reassignment before exporting.
4. **Climate** paints monthly presets. Land colours stop at the shoreline;
   blue water in the same cell shares its preset. Shift-click samples a cell. Duplicate
   before changing a shared preset. **Weather** paints prevailing wind,
   monsoon or rain shadow independently of monthly averages. **Effects** adds a cycle, stock or field; paint
   masks to constrain effects and deposits to initialize a field.
   **Weather → Mark report cells** lets you click cells to include them in
   weather reports. Gold cells are included; click again to remove one.
   This edits the scenario's existing `stations` list without changing weather.
   **Preview** shows daily mean temperature or precipitation (rain plus snow).
   Compare runs with and without effects using the same seed. New globes use
   predefined weather without a physics simulation. On older v1 grids with
   physics enabled, **Climate → Use predefined only** keeps the presets, effects,
   report cells and weather inputs. Physics-only crossings stay stored but inactive.
5. **Save project** writes editable source. Ctrl+Z/Y undo/redo; Ctrl+S saves
   outside text fields. The editor checks for changes every minute, when
   switching projects and on exit. It writes unsaved changes to a separate
   `.autosave` recovery file beside the project. Open the **Backup:** entry
   and use **Save as** with a new name to recover it. **Validate and export** writes `exports/<pack-id>` beside the
   project, never overwriting an existing export. Set another output under
   **World → Apply scenario and folder**.
6. Copy the exported directory to `src/SimEngine.Game/data/mods/` and add its
   ID to `mods/enabled.json` there, then rebuild. For an installed game use
   `Worlds/mods/` instead. Restart both client and server with matching
   content. Select the scenario in the normal new-game menu.

Under **World → Project path**, choose **Browse** (Ctrl+O) to search the current folder
for `.world.json` projects and `.world.json.autosave` backups. Select a folder
to navigate, or a file to open it. You can also type a path and choose **Open**.
To delete a closed project or backup, highlight it with the arrow keys or search,
choose **Delete highlighted...**, and confirm. Only the selected file is renamed
with a `.deleted` suffix. Restore it by renaming it back to the original name.
Deleting a backup leaves the main project untouched. Later edits can create
a fresh backup. Installed scenarios cannot be deleted here.

For installed content choose **World → Browse installed scenarios**. Search
by name or ID, or use **Previous / Next** to select `grid4` or `earth`.
Choose an unused ID and **Create editable copy** to save and open a new project
beside the current one. Installed files are unchanged, and mods targeting only
the original scenario are not required by the copy. **Save as** and CLI `fork`
also refuse to replace a project or its backup.

For another scenario sharing the same geography, enter a new ID and choose
**Clone as ID**. Switch between them using **Project scenario**. **Delete...**
beside **Clone as ID** removes the selected scenario after confirmation. Undo
restores it. Each project must keep at least one scenario. A cyan square marks
the last map click in either view; Esc or switching tools clears it. Polygon
and vertex tools use their own handles instead. The CLI equivalent is:

```sh
dotnet run --project tools/SimEngine.WorldEditor -- fork grid4 islands islands.world.json
dotnet run --project tools/SimEngine.WorldEditor -- export islands.world.json exports
dotnet run --project tools/SimEngine.WorldEditor -- new terra 5000 72 terra.world.json
```

`export` accepts an optional final `Worlds` root to check against the target
installation. The CLI `new` project starts with an empty state: paint it
before exporting.

## Layers, borders and previews

Open a dropdown in the inspector to search by country name or tag, state
name or ID, climate preset, month, weather preset, effect or template.
Click a match or use Up/Down and Enter. Esc cancels without selecting.
In Countries, the country is the assignment target; the state selector
shows its current owner and does not transfer ownership.

Home frames the editor globe at 87% of the shorter window dimension.
Globe borders follow polygon edges as thin lines at every zoom level;
the selected state is outlined in gold. The flat map uses a 2880 x 1440 atlas.

**Layers** opens the controls without changing tools. Use **Hide / Show**,
**Lock / Unlock** and the percentage button on each row. The percentage
cycles through 100, 75, 50 and 25. Land and states are shared; ownership,
climate, weather, report cells and individual effects belong to the current
scenario. Use **World → Next scenario** to reach a lock in another scenario.
Settings are saved in the project, not the published pack. Undo and redo
respect current locks and don't change these settings.

Choose **Vertices** and zoom in. Hover to see the incident state IDs,
click an edge to insert, drag a point to move it or select it and press
Delete. Hold left Alt to bypass snapping. Esc cancels a drag. Lock **Land**
to refine an inland border without moving the coast. On a `grid4` fork,
try the edge between A and B and then the junction of all four states.
In the flat view, zoom near 1° E, 1° N. Handles and the proposed outline
come from the polygons, so they can show detail smaller than an atlas pixel.

The status line reports pending work, rebuilt cells, redrawn tiles and
elapsed time. **Preview → Rebuild all** discards interactive caches. A
requested weather preview reruns from the start date and seed after input
changes. Publishing still uses a clean rebuild and the production loaders.

## Design and remaining work

See the [three editor milestones](#next-three-editor-milestones) for
implementation notes and [measurements](#rebuild-measurements).

The sections below describe the target design. The current editor assigns
land directly to states, displays one tool-specific overlay over the base
layers, and stores resolved cell assignments rather than editable zone
stacks. Named landmass groups, resampling on grid replacement and
click-to-focus diagnostics are future work. Opening, saving, validating
geometry on release and publishing are still synchronous.
The three rule templates expose strength and scope; advanced curve parameters
and producer bindings are still project JSON edits. There are no new producers.

The first release targets **one spherical world, many scenarios**. It should
be possible to make an island, draw a border through it, give the two sides
different owners, paint a rainy coast and a dry interior, then see what
happens over a year. This does not require a solar system, navigable sea
provinces or a new weather simulator.

### Planned planetary profile: playable Divide

The [M3 editor, playable pack and locator](../examples/divide/README.md) are available
in development builds. Open an existing planetary project or create one with
`dotnet run --project tools/SimEngine.WorldEditor -- planetary my-world 6371 24 my-world.world.json`.
In a preset-based project, **World → Materials → New planetary globe** starts a
separate blank world with the same radius, without converting the current one.

In a planetary project, **World → Materials** searches the active scenario's
library by ID or label key. Select a land material as a template and choose
**New land material**. Enter a unique ID, adjust albedo, heat capacity,
evaporation, wind drag, soil capacity and root access, then choose **Create**.
The label key defaults to `material.<id>`. Copies retain thermal effects and
leave inherited materials untouched. The new definition is added to every
scenario in one undoable edit; their Climate layers must be visible and unlocked.
**Paint material** switches to the Climate brush for the current scenario only.
Open water keeps its single ocean material. Save and export include the new
material without a separate library file.

**Climate → Planet settings** controls the solar cycle. **Preview → Air / Surface**
compares the two temperatures without changing the project. **Preview → Wind +
precipitation** draws daily wind arrows over rain plus snow. Inspect either
end of a crossing for direction, blocking, transmitted fraction and uplift.
These are read-only results, not authored wind vectors.

**Preview → Run spin-up** compares successive seasonal cycles for layer-free
planetary profiles. [Export warmed](../examples/divide/README.md#optional-editor-spin-up)
is separate from ordinary project save and export. It requires convergence
and binds the initial weather to the selected seed, epoch and compiled profile.

The [planetary climate milestones](planetary-climate-plan.md#6-implementation-order-and-release-gates)
extend the editor behind a new opt-in profile. Keep the existing monthly
preset and weather brushes for v1. In the new profile, edit physical land
independently of states, paint materials and elevation, draw ridge crossings
and mark report cells without creating monthly normals or prescribing wind.
Show generated values, overrides and the effective result. A border edit
must not regenerate the coastline or erase hand-drawn ranges.

Use **Divide (Experimental)** as the first playable export. Keep the editable
project, reproducible mod export and report-cell locator together. Use one
country with one populated state as its capital. Mark coastal, mountain and
plateau cells within that state for individual inspection, not just a state average.
Render and allow picking of physical land even where no state polygon exists.
Compare editor preview and game readings at the same seed and settled date.
The [M1 acceptance check](planetary-climate-plan.md#repeatable-visual-check)
requires starting a game from the normal Stride menu, controlling a country,
advancing time and reloading a save. Repeat it as each new overlay arrives.

## What creating a world feels like

1. **New globe** or **Fork existing world**. Set the name, stable IDs, physical
   radius in km (show circumference and area), and climate grid resolution.
   Show approximate cell width at the equator and total cell count. Start
   with ocean everywhere and explicitly choose a climate preset or no climate.
2. **Shape the land.** Orbit and zoom on the globe or switch to a linked flat
   longitude/latitude map. Paint land, erase it back to water, draw polygons,
   fill enclosed areas and refine coasts by moving vertices. Size the brush
   in km. Show islands, lakes and unassigned land immediately.
3. **Draw states.** Turn a landmass into a province, cut it into smaller
   provinces, merge them or assign islands to an existing province. Name
   each one and set its starting population. In a scenario, paint country
   ownership by province, choose capitals and set the start date.
4. **Paint climate and weather.** Toggle the cell grid. Paint a climate
   preset, adjust its 12 monthly temperature and precipitation values, then
   draw weather zones across it. For example, draw a monsoon belt across
   two climate classes without changing either class or any borders.
5. **Add environmental effects.** Select a scope, choose a rule, set its
   parameters and inspect its contribution. Compare a year with and without
   the effect using the same start date and seed.
6. **Validate and publish.** Click a diagnostic to zoom to the problem.
   Preview the generated pack, review what changed, then export it as a mod.
   Enabling a mod is a separate explicit action.

Use a layer list with visibility, opacity and edit locks; a central map;
and an inspector showing the selected location's coordinates, province,
owner, cell, monthly normals, weather inputs and active effects. Show which
values are authored, inherited or calculated. One stroke is one undo step.
Save unfinished projects, autosave recovery copies and allow undo/redo
without requiring the world to be playable.

## Source data and runtime data

Keep a versioned **editor project** outside the game's content directories.
Store globe settings, editable geometry, presets, zone shapes, cell overrides,
scenario definitions and source attribution. Keep stable IDs across renames
and redraws. Generated textures, spatial indexes and intersection tables are
rebuildable caches, not the source of truth.

| Layer | Author edits | Compiler produces |
| --- | --- | --- |
| Globe | Radius, grid layout, body identity | Physical areas, cell coordinates and neighbors; engine distance scale |
| Land and ocean | Coastlines, islands, holes, named landmass groups | Land extent and water complement; ocean, mixed coast and inland cell coverage |
| States/provinces | Shared borders, names, IDs, population | GeoJSON polygons or multipolygons with `province_id` and `population`; engine derives adjacency |
| Scenario | Countries, capitals, ownership, date | Scenario manifest and countries file; unowned land is valid |
| Climate | Named classes, monthly normals, surface type, cell overrides | Normal series and per-cell `region`, `normal` and `surface` |
| Weather zones | Prevailing wind, ridge blocking, monsoon influence, wet-day settings, stations | Per-cell upwind links, weather parameters and monitored cell IDs |
| Environmental effects | Body/region scope, rule, initial values, producer bindings | Validated environment layers, deposits and bindings |

**Keep geography independent of climate.** Use shared vector boundaries for
land and provinces. A brush adds or subtracts a geographic footprint rather
than painting a display texture. In v1 all exported land must belong to a
province, though the province need not have an owner. In the planetary
profile the physical mask may extend beyond province coverage; every gameplay
province still needs coverage or explicit exclusion. Removing land clips the affected
provinces. Show a preview before deleting
a province or invalidating a capital. On split or merge, require an explicit
ID survivor, population allocation and repair of affected scenarios.
Treat a state as today's admin-1 province; a higher-level state grouping
can come later without changing the province IDs.

**Keep climate independent of politics.** Use a separate, coarser grid over
both land and water. A cell can overlap many provinces and a province many
cells. Compute spherical intersection areas in square metres; never assign
an entire cell to the province under its center. Ownership edits require no
geometry rebuild. A border edit rebuilds affected intersections, not the
climate. A radius change preserves angular geometry but recomputes areas and
distances. A grid change previews resampling and requires review of station,
deposit and cell references before replacing IDs.

**Weather is an outcome, not a paint color.** The first version compiles
strokes to cell inputs, with the last weather stroke replacing the prior
wind zone. For future editable zone stacks, use explicit
cell override, then highest-priority covering zone, then the selected preset.
Show the winning source; reject unresolved ties. Use cell-center inclusion
for zone brushes and show the resolved cells while drawing. Let users lock
individual cells. Painting a climate name alone must not silently change
temperatures: show the preset's monthly curves and affected properties.

The current [environment profile](../src/SimEngine.Game/Weather/EnvironmentProfile.cs)
has one `region` per cell, also used to scope rules. Do not overload it with
every zone. Initially expose body or existing region scopes and the supported
yearly periodic curve, monthly lagged stock and daily decaying field. A
painted initial deposit is not a permanent boundary for spreading. Optional
sorted `cellIds` masks restrict each layer independently, including field
spread. Different masks may overlap. New grids have no Gulf basin unless
explicitly marked with Louisiana coast exposure;
multiple independent storm basins need model support, not just new labels.

## Reuse the existing data

| Starting point | Use in the editor |
| --- | --- |
| [Grid 4](../src/SimEngine.Game/data/packs/grid4/) | First import/export fixture. Preserve the four province IDs, shared edges, population and scenario ownership, including unowned land. |
| [Climate and Valleys fixtures](../tests/Fixtures/packs/) | Small worked examples for normals, stations, carbon, glaciation and local spreading effects. Keep these as fixtures, not new shipped scenarios. |
| [Modern World](../src/SimEngine.Game/data/README.md#earth-climate) | Fork 4,596 provinces and the 192 by 94 Gaussian grid, including ocean cells, monthly normals, stations and existing IDs. Preserve the original grid spacing, data credits and source precision. |
| [WorldGen](../tools/SimEngine.WorldGen/Program.cs) and [world_climate.py](../tools/world_climate.py) | Keep as offline Earth importers. Use the checked-in outputs without downloads. Reuse the equal-area intersection, date-line, classification and wind rules as reference cases for the general compiler. |
| [Stride globe](../src/SimEngine.Game.Ui.Stride/) | Extract projection, orbit, picking, borders and overlay drawing into shared presentation code. Keep game menus, session connections and commands out of the editor. |

On import, derive land from the union of province polygons while retaining
the original boundaries. Preserve resolved cell values; do not pretend the
original brush strokes or zone shapes can be recovered. Offer to group
similar cells into editable presets, showing differences before applying.
Fork under new pack and scenario IDs. Never rewrite shipped assets. The
editor copies space definitions, reserves gateway IDs and keeps pack
dependencies. Earth forks omit the presentation-only marine overlay. Each
scenario gets a full environment profile. The Climate and Valleys fixtures
preserve their authored links; replace their grid before changing geography.

## Publishing and runtime changes

Export the existing [mod layout](../src/SimEngine.Game/data/README.md#making-a-mod),
not a second game format. For example, two scenarios can share the same map
but have different ownership and environmental effects:

```text
mods/archipelago/                  the shared map
  pack.json
  universe.json
  bodies/globe/body.json
  bodies/globe/provinces.geojson
mods/settlement/                   playable, requires archipelago
  pack.json
  rules.json                       start date
  ownership.json
  countries/ISL.json
  bodies/globe/body.json           names the climate
  bodies/globe/climate.json
mods/winter/                       the same files as settlement
```

A scenario with the same ID as the project goes into the map pack itself, so a project
with one scenario gives one pack. All exported packs must be installed together. Population is
currently on the shared map, not in the country files. Warn when changing
it affects multiple scenarios. Enable scenario-specific population only
after adding an explicit seeding override.

Four runtime contracts matter when extending the editor:

1. **Planet size.** `radiusKm` is set in
   [body.json](../src/SimEngine.Game/data/README.md#bodies). The same radius drives engine-owned
   [surface distances](../src/SimEngine/State/Pathfinding/FixedPointGeo.cs),
   movement and pathfinding estimates. Reloading a game uses the same
   hashed value. Camera zoom is independent of physical radius.
2. **Grid display.** `gridColumns` opts into a global grid. `EnvironmentMap`
   reads the centers in ascending cell-ID order, west to east with longitude
   wrap and rows north to south. Midpoint latitude boundaries support both
   regular grids and Earth's irregular spacing. Picking and the client
   overlay use this local layout to interpret server weather arrays.
   Legacy Earth and station-only profiles need no changes.
3. **Water.** The [loader](../src/SimEngine/State/Loading/GeoJson/GeoJsonWorldLoader.cs)
   currently creates land provinces. In the first release water is the
   complement of land plus simulated ocean cells. Do not generate fake
   countries or provinces for it. Use the separate
   [ocean geometry plan](ocean-geometry-plan.md) for navigable sea regions.
4. **Preview and validation.** Staged exports load alongside the target
   installation's packs and enabled mods, reusing discovery, seeding and
   environment validation rather than modifying the installed catalog.
   Use [EnvironmentModel](../src/SimEngine.Game/Weather/EnvironmentModel.cs)
   offline for seeded previews. A playable session still uses the normal
   server and client, never editor access to live simulation state.

Write to staging, sort by stable IDs, use consistent numeric rounding and
serialization, then reload before publishing. Compare content hashes and
show save compatibility warnings: the game hashes file bytes. Reject
unsupported fields or broken references rather than dropping data. Preserve
the last good export on failure.

## Delivery milestones

| Milestone | Exit condition |
| --- | --- |
| 1. Prove the round trip | Headless importer and exporter fork Grid 4 into a new mod, load it through production loaders, and reproduce adjacency, populations, ownership and capitals. Two identical exports produce identical bytes. |
| 2. Make a playable island | In the standalone scene create an ocean globe, paint an island and lake, split two states, assign countries, undo, reopen and publish. Start it from the normal game menu. Include physical radius support: doubling radius doubles unrounded distances and quadruples areas. |
| 3. Paint a working climate | Generate a small global grid, paint wet and dry zones across a border, add wind and stations, inspect mixed cells, then preview a seeded year. Verify custom-world picking and weather in the game, not just the editor. |
| 4. Edit environmental rules | Reproduce the Climate and Valleys examples, compare with rules disabled and explain a selected cell's changes. Add independent effect masks only with runtime validation and save/reload coverage. |
| 5. Fork Earth at scale | Open the checked-in Earth data offline, edit one coast and a weather zone, and export a separate scenario without altering the source. Rebuild only dirty areas interactively and compare the result with a clean full build. |

At each milestone test date-line wrapping, polar brushes, polygon holes,
tiny islands, shared borders and invalid references where applicable. For
global grids check total area against `4*pi*radius²`, ensure province overlap
never exceeds cell area and require every enabled province to have coverage.
Compare offline and session weather at the same seed and settled date.
Do not make Earth-scale editing a prerequisite for the first playable island.

## Next three editor milestones

**Status: implemented in the standalone editor.** The following criteria
describe the three milestones. The editor uses
[WorldEdits](../tools/SimEngine.WorldEditor/WorldEdits.cs) for permissions,
change lists and history, [VertexIndex](../tools/SimEngine.WorldEditor/VertexIndex.cs)
for local ring and junction queries, and
[GridCache](../tools/SimEngine.WorldEditor/GridCache.cs) with a
[single preview worker](../tools/SimEngine.WorldEditor/PreviewBuilder.cs).
Shared segments are indexed on demand; the authoritative adjacency graph
is still built by the production loader, not maintained as a second graph.
The cache compares snapshots if rapid edits skip intermediate revisions.

### Shared foundation: describe an edit once

Move edit decisions out of [the Stride scene](../src/SimEngine.Game.Ui.Stride/Editor/WorldEditorScene.cs)
and panels into the [headless editor](../tools/SimEngine.WorldEditor/).
Each operation proposes a new `WorldProject` and a change list: affected
layers, scenarios, stable province/cell IDs, and the old and new footprints
of changed geometry. Distinguish authored changes from derived work such as
recalculating a cell's land fraction. Use a global flag only for changes
that really affect the entire world or grid.

Route brush strokes, polygon fills, property changes, grid replacement,
vertex edits and history through this path. Check permissions before expensive
work, then verify the actual changes before committing. A rejected edit must
leave the project, history, caches and recovery file untouched. One completed
gesture creates one undo entry. Undo and redo reuse the change list in the
appropriate direction; they must not bypass locks.

### 1. Layer controls and locks

Add a layer panel independent of the tool picker. Give each row an eye,
a padlock and opacity. Keep selection separate from visibility: a locked
layer remains inspectable and available for snapping. A hidden layer cannot
be painted accidentally. Save these settings with the editor project, not
in exported game data or content hashes. Old projects open with editing
unlocked. Lock toggles are not undone by geometry history.

| Scope | Lock protects | Example |
| --- | --- | --- |
| World: land/ocean | Coastline, islands and lake boundaries | Allow a shared inland border to move, but not its coastal endpoint. |
| World: states | Province shapes, IDs and properties | Block a land brush that would clip a locked province, even with land unlocked. |
| Scenario: ownership | Countries, assignments and capitals | Allow an inland border move that keeps IDs; block deleting or merging a capital. |
| Scenario: climate, weather, stations | Grid layout, normals, zone inputs and station references | Block grid replacement if it would erase any locked layer. |
| Scenario: individual effects | Rule settings, masks, deposits and bindings | Allow another effect to overlap, but block changes to the locked effect's scope. |

Check every scenario when editing shared geography. Regenerating derived
areas is allowed; rewriting authored values or changing a locked rule's
region membership is not. Show the blocking layer, scenario and reason,
with an explicit way to unlock it. Never silently unlock or partially apply.

**Done when:** lock land, move an inland border, then try moving the coast
in both views. Lock a station and try replacing its grid. Verify rejected
operations change nothing, locks survive reopen, and toggling display
settings alone produces byte-identical exports.

### 2. Vertex editing on the globe and flat map

1. Add a **Vertices** tool. Pick an exact polygon, island or hole from the
   source geometry, not the rasterized atlas. Show handles only near the
   selection. Use a screen-pixel pick tolerance at every zoom level and
   convert the pointer to longitude/latitude through the existing view.
2. Index shared segments and junctions by province, polygon part, ring and
   vertex. Match the engine's [snapping and T-junction rules](../src/SimEngine/State/Loading/GeoJson/SharedEdgeAdjacencyBuilder.cs).
   Handle reversed rings and unequal segments. Highlight all affected
   states before a drag. Flag ambiguous imported boundaries for repair
   instead of guessing which nearby coast to attach.
3. Drag to move, click an edge to insert, Delete to remove, and Esc to
   cancel. Snap to nearby vertices or edges. Apply a shared edit to every
   incident ring in one transaction, including three-state junctions.
   Keep coastlines fixed when editing only inland borders. Start with
   individual vertices; defer smoothing until shared edges are reliable.
4. Preview the affected outlines while dragging. On release, validate ring
   closure, minimum distinct points, positive area, holes, self-intersections
   and overlaps. For an inland edit, the union of affected provinces must
   stay unchanged, with no cracks. Unwrap locally at the date line and
   restore matching seam vertices on export. Reject invalid edits visibly.

**Done when:** in Grid 4, insert and move a point on a shared border and
move the central junction. Confirm unchanged land area, correct adjacency
through the production loader and exact undo/redo. Repeat on a lake, an
island and a date-line crossing. Both views must edit the same geometry.

### 3. Incremental Earth-scale rebuilding

Today `WorldProject.RebuildGrid` makes [ClimateGrid.Resolve](../tools/SimEngine.WorldEditor/ClimateGrid.cs)
rebuild the spatial index and every cell on preview or export. [Atlas.Redraw](../src/SimEngine.Game.Ui.Stride/Editor/Atlas.cs)
also rasterizes all states when the state array changes. Address simulation
data and rendering separately; optimizing just one still leaves a slow editor.

| Edit | Recompute | Keep |
| --- | --- | --- |
| Rename, population or ownership | Inspector, labels or affected political colors | Geometry, adjacency and climate intersections |
| Inland border | Changed segments, affected adjacency and cell/province overlaps | Coastline, climate normals and weather inputs |
| Coast, island or lake | Local land coverage, surface classification, overlaps and affected map tiles | Unaffected cells and authored climate values |
| Climate, wind, station or effect | Changed inputs, dependent masks and overlay tiles | Province geometry and intersection areas |
| Radius | Physical areas and travel distances worldwide | Angular boundaries, cell IDs and ownership |
| Grid replacement | Entire affected scenario grid, links and cell references after lock checks | Other scenarios and province geometry |

1. **Measure first.** Record full-build time, drag frame time, release-to-ready
   latency, touched cells/tiles and peak memory on Grid 4 and Earth (4,596
   provinces, 18,048 cells). Use a repeatable edit near Norway, a date-line
   island and a global resize. Track work counts in tests, not wall-clock
   thresholds that depend on the machine.
2. **Localize work.** Cache projected geometry by stable province ID and
   intersections by grid and cell ID. Query both old and new footprints,
   including removed land, and split wrapped bounds at the date line.
   Recompute each dirty cell against *all* intersecting provinces using
   the same area and rounding logic as the full build. Share identical
   geometry results across scenarios, not their weather inputs.
3. **Keep input responsive.** Preview outlines during a drag. On commit,
   redraw only touched atlas tiles plus a border margin. Batch rapid edits
   on immutable snapshots, discard stale results by project revision, and
   upload textures on the Stride thread. Label pending previews. A changed
   wind or effect can propagate far away: rerun seeded weather rather than
   assuming only the edited cells' daily outcomes change.
4. **Preserve a reference path.** Keep caches disposable and outside project
   files. Use a full build on cache misses, incompatible layouts and global
   edits. Keep publishing on the clean, validated path until incremental
   results match it. Never regenerate hand-authored fixture intersections
   as if they were a global grid.

**Done when:** the Norway edit leaves Australian geometry and intersections
untouched. After a sequence of edits, undo/redo and reopen, compare against
a clean rebuild: identical cell links, areas, surfaces, adjacency, seeded
weather and exported bytes. Verify a fast second edit cannot be overwritten
by the first one's delayed result. Report before/after timings on the same
machine and retain **Rebuild all** as a diagnostic action.

### Rebuild measurements

Single Debug runs on the same Linux machine, milliseconds, including the
edit and grid resolution but excluding file loading, rendering and weather.
Grid 4 used a new 72-column grid; Earth used its 192 × 94 layout. Start with
a clean resolution, cut a 0.15° ocean brush at (5.3, 60.4) on Earth or
(0, 1.5) on Grid 4, add a 0.2° island to state 1 at (180, -25), then set
the radius to 7,000 km. Each row builds on the previous one.

| Operation | Grid 4 before → after | Earth before → after | Cells rebuilt, Grid 4 / Earth |
| --- | ---: | ---: | ---: |
| Cold full grid | 51 → 62 | 35,950 → 37,057 | 2,592 / 18,048 |
| Cut coast | 11 → 18 | 35,239 → 74 | 2 / 1 |
| Date-line island | 10 → 7 | 35,158 → 19 | 4 / 1 |
| Resize | 5 → 6 | 35,218 → 35,618 | 2,592 / 18,048 |

Peak process working set was 65 → 66 MiB for Grid 4 and 469 → 480 MiB for
Earth. The cache trades some cold-build cost for local edits. The Norway
and island edits each reprojected one state. After both, all 18,048 Earth
cells matched a clean resolve, including links, areas, surfaces and weather
after three days at seed 7.

Separate 1280 × 720 Linux/Vulkan devbox samples: a flat Grid 4 junction drag
without climate averaged 3.7 ms/frame, 14 ms release-to-ready and four of
648 atlas tiles. A short ocean stroke near Bergen with a warm grid averaged
4.3 ms/frame, 85 ms release-to-ready, one cell and one tile. These are
observations, not performance thresholds. The
[editor tests](../tests/SimEngine.Tests/Game/WorldEditorTests.cs) check work
counts, cache isolation, history and clean-build equivalence.
