---
description: Expand earth-real's strategic geography and infrastructure at the Norway pilot's scale.
---

**Target `src/SimEngine.Game/data/packs/earth-real/` for all world expansion.**
Test features in `minimal-demo` and `earth-demo`. Use `earth-old` as a
legacy reference. Do not make `earth-real` depend on the demos or create
an override pack for each region.

Build out Earth Real at the Norway pilot's gameplay scale. The goal
is a connected world where players can move between settlements, defend
crossings and distinguish dry land from water, not a street atlas. Work one
verified region at a time. Global display layers are not evidence of
playable provinces or connected transport. Check existing coverage first.
Verify connections to existing coverage before expanding further.

Read `AGENTS.md`, `THIRD-PARTY.md`, `docs/ocean-geometry-plan.md` and the
pack guide in `src/SimEngine.Game/data/README.md` first, especially **Earth
Real**, **Earth Demo** and **Minimal Demo**. Inspect Earth Real's `bodies/earth/body.json`,
existing data, loader, renderer, routing and supply code. Treat the
pilot as a reference, not a pack to copy wholesale: its province IDs,
Finnmark scenario, garrisons and assumed track counts are local choices.

## Before importing

1. Check what already exists before adding a country. Extend the existing landmass, match shared borders and connect infrastructure across countries. Keep existing data intact and organise new files by feature, region and country.
2. Check original source licences before downloading or deriving data.
   Follow the approval, attribution and separation rules in `AGENTS.md`.
   Record source versions, selection rules, projections, tolerances and
   reproducible processing commands. Prefer reusable regional imports over
   manual edits to generated coordinates.
3. Pick representative checks before generating data: a coastal city, an
   island or strait, a large lake, a river crossing, a rail junction, a
   cross-border corridor and a named centre within a larger urban area.

## Build in order

1. **Landmass and lakes.** Establish continuous physical land independently
   of political borders. Preserve important coastlines and waterways using
   the thresholds in `AGENTS.md`. Reconcile seams and shared boundaries,
   including the antimeridian where applicable. Extend `land.geojson` without
   regenerating weather from the new geometry.
2. **Provinces and countries.** Extend `provinces.geojson` on dry land.
   Reuse original Earth IDs for matching provinces. For new or merged areas,
   check both packs for collisions and document the ID mapping. Update
   `countries/` and `ownership.json`. Never create `provinces.json` or seed
   province populations from settlements. New games start at zero.
3. **Weather links.** Check whether the pack has weather before editing
   `climate/cells.json`. When enabled, review new province links using
   `earth-old` as a reference. Sum predecessor areas per cell for mergers.
   Preserve unrelated links, grid, normals, simulated terrain and `start.state`.
4. **Rivers.** Connect major rivers from upstream to downstream across files
   and borders. Distinguish visible traces from physical water. Check lake
   transitions, mouths and crossings. Report any required barrier the
   current engine cannot represent rather than inventing a GeoJSON flag.
5. **Roads.** Import international and national corridors, essential
   connectors, bridges, tunnels and car ferries. Use existing road and
   structure definitions. Preserve real junctions and grade separation.
6. **Railways.** Import operational lines. Merge redundant splits using
   the shared segment rules, preserving supply interchanges and access on
   both sides of borders. Don't invent track counts or electrification.
   Keep damage out of static data.
7. **Cities and settlements.** Select dated urban populations and strategic
   exceptions. Use points by default and footprints only where useful.
   Check anchors, parent population references, duplicate names across
   borders, and selection of smaller centres within a footprint.

## Acceptance for each region

- Load `earth-real` in the game. Exercise weather and routing in `earth-demo`
  if those features are not enabled in `earth-real`. Check
  valid geometries, unique IDs, dry-land anchors, province coverage,
  ownership, capitals, weather links and unchanged neighbouring regions.
  Compare network connectivity before and after merging, not just file size.
- Verify a cross-border route and supply interchange, a detour around a
  closed crossing, and rejection of off-road travel across physical water.
  Check Stride rendering, hover and selection at strategic and close zoom.
  Distinguish observed results from checks that could not be run.
- Run relevant existing tests and compare feature counts, data size,
  load time and memory against the previous region build. Address regressions
  before scaling up. Keep pathfinding in SimEngine and simulation state
  server-authoritative. Don't redesign weather, combat or damage handling.
- Commit each verified stage separately with its source credits. Report
  coverage, exceptions, unresolved seams and the next regional batch.
  Stop for licence or compatibility decisions rather than silently changing
  existing worlds. Do not claim global completion from a regional sample.
