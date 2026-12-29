# Instructions for all agents

Every coding agent in this repository follows this file. Claude Code reads it
through [CLAUDE.md](CLAUDE.md), GitHub Copilot through
[.github/copilot-instructions.md](.github/copilot-instructions.md), which also
holds the architecture rules.


## Which world to change

- Develop and test features in `minimal-demo` (small Norway scenario) or
  `earth-demo` (Nordic borders, weather, transport and population). Use
  the smallest demo that exercises the feature.
- Put full-world data and geographic expansion in `earth-real`. Validate
  imports and world-scale performance there, not in the demo packs.
- `earth-old` is the legacy reference, not the expansion target. Keep the
  packs independent. Pack IDs are not body IDs: Earth remains `bodies/earth/`.

## tools and helper scripts:
### .NET 10+ File-Based Apps (Project-Less C#)

Prefer single-file `.cs` apps without a `.csproj` for standalone C# scripts, tools, or prototypes unless multiple files are required.

- **CLI:** Run with `dotnet run <file>.cs` or `dotnet <file>.cs` (pass app args after `--`). Build with `dotnet build <file>.cs`. Convert to a standard project with `dotnet project convert <file>.cs`.
- **Directives:** Place at the very top of the `.cs` file (above `using` statements):
  - `#:package <Id>@<Version>` (version optional)
  - `#:sdk <SdkName>` (e.g., `Microsoft.NET.Sdk.Web`)
  - `#:property <Key>=<Value>` (e.g., `PublishAot=false`)
  - `#:project <PathToCsproj>`
- **Constraints:** Keep all code in a single `.cs` file; `ImplicitUsings` and `Nullable` are enabled by default.


## Building strategic world maps

Read [Land, ocean and provinces](docs/ocean-geometry-plan.md) for the design
and the [Norway pilot](src/SimEngine.Game/data/README.md#norway-map-pilot)
for working data. Verify current loader and engine support before relying
on planned behaviour. Use Norway's thresholds as starting points, not
universal cutoffs. Document regional exceptions.

- **Separate layers.** Physical land and water determine where units can
  stand, even with weather off. Provinces define starting administrative
  areas, not coastlines, urban limits or permanent control. Preserve existing
  world IDs. Weather cells and subcells can be linked to the physical
  underlay in the editor; don't regenerate weather from map geometry.
- **Organise by feature first.** Follow the [pack layout](src/SimEngine.Game/data/README.md#road-river-and-settlement-files):
  `bodies/earth/<layer>/<region>/<country>/*.geojson` for modular overlays.
  Keep stable, unique feature IDs across files in a layer. Coordinate shared
  borders, rivers and routes across countries; don't duplicate them.
- **Coasts and lakes.** Work in metres in a suitable local projection. Start
  with 1 km coastal simplification, islands of 5 km² or more and lakes of
  50 km² or more after joining touching lake parts. Preserve strategic islands,
  straits, fjords, ports and populated land. Cut physical water out of dry
  land and align administrative coverage with it. Check rendering, picking
  and movement against the same shoreline.
- **Rivers.** Trace major rivers as connected downstream lines with matching
  endpoints. Use physical water polygons for broad reaches (pilot: roughly
  750 m wide for 3 km). Keep the trace connected through water and use
  `waterPolygon` to avoid drawing it twice. A visible line alone doesn't
  block movement. Use mapped crossings, not inferred line intersections.
- **Movement.** Prefer major roads and operational rail, adding only necessary
  connectors and ferries. Ordinary land is slower off-road. Use explicit
  impassable areas for barriers such as glaciers, not blanket mountain or
  forest exclusions. If adding hubs, select international or military
  airports and industrial or military ports.
- **Settlements.** Use [points](src/SimEngine.Game/data/README.md#settlement-markers)
  on dry land for most places, not street networks. Use simplified built-up
  footprints with an interior anchor where the area matters for attack,
  defence or encirclement. Neither city hall nor a municipal boundary defines
  an urban area. Named centres inside a footprint must remain selectable.
  Use `populationIncludedIn` when the parent already counts their residents.
  Don't add settlement populations to existing province totals.
- **Scale.** Norway includes urban settlements from 2,000 residents plus
  smaller strategic exceptions, with town/city/metropolis thresholds of
  10,000/50,000/200,000. Check density and performance before applying these
  worldwide. Use dated urban population figures, not municipal totals.

## Creating and cleaning roads and railways

Map strategic routes, not every source-data fragment. Before importing or
editing GeoJSON, read the [road definitions](src/SimEngine.Game/data/README.md#road-types-and-structures)
and [Norway example](src/SimEngine.Game/data/README.md#norway-map-pilot).

- Use `LineString` features with stable, unique IDs. Roads use `route`,
  `type` and `structure`. Road types define speed and capacity; omit `lanes`.
  Railways may use `route`, `structure`, `tracks` and `electrified`. Omit
  unknown values. Norway's `tracks: 2` is a pilot assumption, not a global
  default. Derive distance from geometry; never store `lengthM`.
- Split at real junctions and property changes. Keep bridges, tunnels and
  ferries distinct. Connected links must share exact endpoints; a crossing
  alone is not a junction.
- Merge through an endpoint only when exactly two links meet, their
  properties match and removing the endpoint preserves access. Keep all
  bends, county access points and [supply interchanges](src/SimEngine.Game/data/README.md#ground-supply)
  (currently within 3 km of another mode's endpoint or a hub).
- Keep damage and repairs in simulation state, not GeoJSON. Don't split
  lines just to create damage targets. The design is local blockages on
  ordinary roads and rails, whole-structure closures on bridges and tunnels.
  Current closures still affect entire links.
- After cleanup, verify unchanged geometry, junctions, routing and supply
  connectivity. A smaller feature count alone is not a success criterion.

## Third-party licences

[THIRD-PARTY.md](THIRD-PARTY.md) lists everything here that somebody else made.
**Update it in the same commit** when you add, replace or remove:

- a dataset, or a file made from one, however small or simplified
- a package reference
- code, shaders or text copied or closely adapted from elsewhere
- a font, picture, sound, 3D model or generated asset with terms attached

Steps:

1. **Read the licence at the source**, not in a blog or search result. If you
   could not, write **Check** in the licence column. Never guess.
2. **Fill in the row:** what, where in the repository, source link, licence, what
   we must do. For data, add the version or the date you fetched it.
3. **Credit needed?** Add the exact line under "Must be shown to players".
4. **Stop and ask the user first** if the licence forbids commercial use, forbids
   changes, demands that our own code is shared (GPL, AGPL), costs money, or if
   there is no licence at all. No licence means no permission.
5. **Share-alike data** (such as OpenStreetMap, ODbL) stays in its own files. Do
   not mix it into files with other terms.
6. **Removing something?** Remove its row and its credit line too.

Mention the change in your final message: what was added, and its licence.
