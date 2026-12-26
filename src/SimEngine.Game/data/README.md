# World data and game setup

Content lives in `src/SimEngine.Game/data/` under the game project.
[`WorldCatalog`](../Worlds/WorldCatalog.cs) lists the
playable worlds. Land geometry comes from Natural Earth or the synthetic
test grid. Country ownership, capitals and starting values are game data.
The [marine overlay](#marine-regions-eez-overlay) is a separate dataset.

## Layout

| Catalog ID | Source directory | Provinces | Countries |
| --- | --- | ---: | ---: |
| [Modern World](packs/earth/scenarios/modern/scenario.json) (`world_admin1`) | `packs/earth/worlds/world_admin1/` | 4,596 | 251 |
| [Grid 4](packs/test-worlds/scenarios/grid4/scenario.json) (`grid4`) | `packs/test-worlds/worlds/grid4/` | 4 | 2 |

Germany, Climate and Valleys live in [test fixtures](../../../tests/Fixtures/packs/)
and are not included in the game catalog.

## Making a mod

Built-in packs and enabled mods use the same JSON format. To try the included
[quiet-summer](mods/quiet-summer/pack.json) example, put `["quiet-summer"]` in
[mods/enabled.json](mods/enabled.json), rebuild and restart both client and server.
It disables just the summer Olympics on Grid 4 and the full Earth. Restore `[]`
to turn it off. For an installed game, edit `Worlds/mods/` beside the executable
instead. Clean stale output after deleting or renaming content.

For a new fantasy world, create this tree and enable `realms`:

```text
mods/realms/
  pack.json
  worlds/eldoria/world.json
  worlds/eldoria/provinces.geojson
  scenarios/kings/scenario.json
  scenarios/kings/countries.json
  scenarios/kings/events/          optional scenario-only event files
  localization/en/                 optional JSON labels
```

**pack.json** (ID must match the directory; use letters, digits, `_` and `-`):

```json
{ "id": "realms", "version": "1.0.0" }
```

**world.json** (paths relative to this map; `universe`, `environment` and `marine` are optional):

```json
{ "provinces": "provinces.geojson" }
```

<a id="bodies"></a>**universe.json** lists the bodies and the travel lanes between them. Each body is a
folder beside it, `bodies/<id>/body.json`. See [Earth's](packs/earth/worlds/world_admin1/universe.json)
and [Mars](packs/earth/worlds/world_admin1/bodies/mars/body.json).

- `home` is the body with the province map. Its `radiusKm` must match `world.json`.
- Province IDs belong to their body, so they only have to be unique within it.
- `gateway` is the home province where lanes arrive. Leave it out on other bodies:
  they have no map yet and get one empty province.
- `look` is required on all but the home body and is only for display: `position` relative to
  home, `low` and `high` colours, and optionally `polarCap`, `craters` and `seed`.
  It is not in the content hash. Globe size follows `radiusKm`.
- A lane to a body that is defined but not listed is left out.
- An environment profile covers only the home body. Other bodies have no weather.

**scenario.json** (globally unique scenario ID, also used as the network and save world ID):

```json
{
  "id": "realms-kings", "name": "Age of Kings", "world": "realms:eldoria",
  "countries": "scenarios/kings/countries.json", "startDate": "1200-01-01"
}
```

Start with the grid's [map](packs/test-worlds/worlds/grid4/grid4.geojson) and
[countries](packs/test-worlds/scenarios/grid4/grid4.countries.json). Scenario paths
are pack-relative; use `/` and no parent segments. Another scenario can reuse
the map and supply different countries, `startDate`, `environment` and events.
An environment profile's `worldId` must match the scenario ID. `order` controls
menu position (default 100, then ID). The host can change the start date.

Core loads first. A scenario and its pack may list pack IDs in `requires`;
dependencies load before the pack that needs them. Reference maps as `pack:folder`.
Then scenario events load, followed by enabled mods whose `targets` include this
scenario ID, in enabled-list order. A mod without targets can provide its own
scenarios or be an explicit dependency. Enable mod dependencies too. Missing or
cyclic dependencies and duplicate IDs are errors. See the [event guide](events/README.md).
For each language, active packs can override [shared labels](localization/README.md)
in load order. Localization files and marine geometry are presentation-only.

Saves record the ordered pack versions. Active manifests, defaults, simulation
assets and event files enter the content hash, not unrelated mods. Start a new
game after migrating from the old flat layout; old hashes will not match.

Projects copy these into their build output (`Worlds/` for `WorldCatalog`,
`TestAssets/` for unit-test path constants) via `<Content Include>` links.

## New-game setup

Edit [defaults.json](packs/core/setup/defaults.json) and rebuild to copy it to `Worlds/packs/core/setup/defaults.json`.
`SimEngine.Game` reads these settings for new games. All fields are required;
unknown fields are rejected. Use integers for fixed-point values.

| Field | Meaning |
| --- | --- |
| `startDate` | Default calendar date (`yyyy-MM-dd`). Both clients let the host override it during new-game setup. |
| `annualGrowthRateE6` | Annual population growth in millionths; `5000` means 0.5%. |
| `monthlyProductionE2` | Monthly production per province in hundredths; `100` means 1.00. |
| `initialTreasuryE2` | Starting balance per country in hundredths; `50000` means 500.00. |
| `standalone` | `provincePopulation`, `countryTag` and `countryName` for synthetic states seeded without world files. |

Catalog worlds use each GeoJSON feature's `population` and the world's
`*.countries.json` for country identity, ownership and capitals. Loading a save
does not reseed it. The content hash includes the setup file, so clients and
servers need matching files, including when joining a restored session.
`ContentHasher` hashes file bytes, not parsed JSON. Reformatting a file can
therefore change the hash. Saves made with only the province and country
files in their hash are incompatible with current clients.

## Earth climate

[World's environment profile](packs/earth/worlds/world_admin1/environment/world_admin1.json) uses 1981–2010
monthly means from the NCEP/NCAR Reanalysis 1. Data provided by the
[NOAA Physical Sciences Laboratory, Boulder, Colorado, USA](https://psl.noaa.gov/):
[2 m air temperature](https://psl.noaa.gov/thredds/fileServer/Datasets/ncep.reanalysis.derived/surface_gauss/air.2m.mon.ltm.1981-2010.nc)
and [surface precipitation rate](https://psl.noaa.gov/thredds/fileServer/Datasets/ncep.reanalysis.derived/surface_gauss/prate.sfc.mon.ltm.1981-2010.nc).
The model generates daily weather, not a replay of historical observations.
There is no additional greenhouse or glacial shift in this scenario.

- The offline builder uses the native 192 × 94 Gaussian grid. It converts
  kelvin to tenths of a degree Celsius, and kg/m²/s to tenths of a millimetre
  per month using the mean calendar month lengths for those 30 years.
- [NOAA surface height](https://psl.noaa.gov/thredds/fileServer/Datasets/ncep.reanalysis/surface_gauss/hgt.sfc.gauss.nc)
  supplies coarse relief on that grid. Adjacent heights differing by at least
  500 m generate a crossing unless both cells are ocean. Blocking increases by
  one percentage point per 40 m, capped at 70%. Existing crossings take precedence.
- Cell edges are midpoints between samples. The builder intersects the
  Natural Earth polygons with those cells in a spherical equal-area projection,
  joining both halves of the date-line cell. All 4,596 land provinces overlap
  at least one of 7,833 land or coastal cells. The other 10,215 cells are
  open water with no province links. The Moon and Mars are not part of the profile.
- Open water uses the same air temperature and precipitation data, not sea
  surface temperature. A warmest month below 10 C gives polar ocean; otherwise
  a coldest month below 18 C gives temperate ocean. Warmer water cells use
  tropical or monsoon classes according to the seasonal rainfall rules.
  Upwind links cross coastlines. Marine rain and snow do not accumulate
  as soil water, runoff or snowpack. Mixed cells retain the land water balance.
- Thirteen broad climate classes use temperature extremes, rainfall and
  hemisphere-aware seasonality. These are gameplay approximations, not a
  published Köppen map. The Mediterranean class requires at least four
  months at or above 10 C; shorter mild maritime summers with a dry month
  are labelled Oceanic. A province label is its largest class by area;
  normals and daily exposure include **all** intersecting cells.
- The predefined climate map clips land colours to the coast. Water within
  mixed cells uses the ocean temperature bands above, not a separate set of
  normals. Painting still applies to the entire weather cell.
- Coast, surface response, monsoon influence, prevailing wind and Louisiana
  hurricane exposure are approximations. The grid is coarse, especially on
  mountains and small islands. Named stations represent the nearby grid cell,
  not individual instrument records. Only five station results are broadcast.

The checked-in profile works offline. To regenerate it from the repository
root, use Python 3.12 in a virtual environment:

```sh
python -m pip install numpy==2.2.6 netCDF4==1.7.2 shapely==2.1.2
python tools/world_climate.py /path/to/noaa-cache
```

The builder downloads the three NetCDF files if absent and verifies their
SHA-256 checksums. Rebuild the game after regeneration. Both the profile
and the shared new-game setup are part of the content hash.

## `grid4.geojson`

Handcrafted 2x2 grid of unit squares, four features (`A`, `B`, `C`, `D`).
Drives most loader unit tests: it has hand-computable centroids, four
shared edges, and zero corner-only contacts. Edit by hand if you change
the grid layout.

Each feature also carries:
- `province_id` (stable authored ProvinceId)
- `population` (initial province population for game seeding)

## `germany_admin1.geojson`

The 16 Bundesländer of Germany, derived from
[`ne_10m_admin_1_states_provinces.geojson`](https://github.com/nvkelso/natural-earth-vector/blob/master/geojson/ne_10m_admin_1_states_provinces.geojson)
in the public-domain Natural Earth v5.x dataset. Used by
`GeoJsonWorldLoaderIntegrationTests` to exercise the loader on real-world
polygon data with non-watertight borders, MultiPolygon islands, and the
typical coordinate density of admin_1 features.

Each feature now includes:
- `province_id` (stable authored ProvinceId)
- `population` (initial province population)

## Countries files

`GameWorldSeeder` creates a controllable country with a treasury for each
entry. For example, [`grid4.countries.json`](packs/test-worlds/scenarios/grid4/grid4.countries.json)
assigns provinces 1 and 2 to Alpha, province 3 to Beta and leaves 4 unowned.

```json
{ "tag": "ALP", "name": "Alpha", "capital": 1, "owns": [1, 2] }
```

Put entries in the file's `countries` array. Tags must be unique ignoring
case. The capital must be in `owns`, all IDs must exist in the map, and a
province cannot be claimed twice. Player assignments belong to the session,
not this file.

## Marine regions (EEZ overlay)

`packs/earth/worlds/world_admin1/marineregions/world_eez.geojson` is a **271,896,521-byte Git LFS
object**. If the file begins with `version https://git-lfs.github.com/spec/v1`,
you have the pointer, not the geometry. Install [Git LFS](https://git-lfs.com/)
and run from the repository root:

```sh
git lfs install --local
git lfs pull --include="src/SimEngine.Game/data/packs/earth/worlds/world_admin1/marineregions/world_eez.geojson"
dotnet build src/SimEngine.Game.Ui.Console -p:EnablePngRendering=true
```

The optional console `map` command draws EEZ outlines over the selected map when
the file is present. Stride draws province borders only. The overlay is not
part of the content hash, entity store, ownership graph or pathfinding.

The file contains **285 features**: 229 classified as `200NM`, 35 as
`Overlapping claim` and 21 as `Joint regime`. `mrgid_eez` identifies the
region, `geoname` names it and `pol_type` describes its classification.
`iso_ter1` identifies a territory, which can differ from its sovereign:
American Samoa is `ASM` with `iso_sov1` of `USA`. All 285 features have
`iso_sov1`, 56 also have `iso_sov2`, and 6 have `iso_sov3`. These are source
attributes, not assignments of exclusive ownership in the game.

## Feature `terrain` property (planned)

The current loader creates land provinces. A `terrain` property for sea
provinces and land-sea adjacency is [proposed](../docs/ocean-geometry-plan.md),
not implemented by the EEZ overlay.

## Optional Western Europe subset (not shipped)

Germany plus its immediate neighbors (DEU, FRA, POL, CZE, AUT, CHE, NLD,
BEL, DNK, LUX) at admin-1, derived from
[`ne_10m_admin_1_states_provinces.geojson`](https://github.com/nvkelso/natural-earth-vector/blob/master/geojson/ne_10m_admin_1_states_provinces.geojson)
in the public-domain Natural Earth v5.x dataset (216 provinces). Exercises
the loader on cross-country borders so adjacency spans national boundaries,
not just internal ones.

Each feature carries the same `province_id` / `population` seeding
properties as the other assets.

`europe_west_admin1.countries.json` groups provinces by `adm0_a3`; each
country `owns` every one of its province ids. The `capital` is a heuristic:
absent a city-point join, it defaults to the country's lowest owned
`province_id`. Adjust by hand if a specific capital province is required.

### Reproduction (europe_west_admin1)

Regenerated by an offline C# tool (streams the ~100 MB upstream file with
`System.Text.Json`, unlike PowerShell's `ConvertFrom-Json`). From the repo
root:

```powershell
dotnet run --project tools/SimEngine.WorldGen -- europe-staging
```

The tool downloads `ne_10m_admin_1_states_provinces.geojson` into the output
directory when absent, filters to the country set, sorts features by
`adm1_code`, and assigns `province_id` sequentially. IDs are reproducible
for a fixed input, but adding or removing features can renumber provinces.
Review ownership and capitals before using the generated files. Delete the downloaded upstream file
afterwards; it is intentionally not committed. To change the country set,
edit `curatedCountryNames` in `tools/SimEngine.WorldGen/Program.cs`.

### Reproduction (world_admin1)

Generate both files in a staging directory, then review them before copying
the GeoJSON to `packs/earth/worlds/world_admin1/states/` and the country file to `packs/earth/scenarios/modern/`:

```sh
dotnet run --project tools/SimEngine.WorldGen -- --all world-staging
```

The generator assigns a placeholder population and uses the lowest owned
province ID as the capital. It does not generate the marine dataset.

### Reproduction (germany_admin1)

To regenerate this file from the upstream source (e.g. after a Natural
Earth release bumps coordinates), run from a working directory that has
the full upstream file as `admin1.geojson`:

```powershell
$keep = @('name','name_en','name_alt','adm1_code','admin','iso_3166_2')
$fc = Get-Content -Raw -LiteralPath admin1.geojson | ConvertFrom-Json -Depth 100
$out = foreach ($f in $fc.features) {
  if ($f.properties.admin -ne 'Germany') { continue }
  $props = [ordered]@{}
  foreach ($k in $keep) {
    if ($f.properties.PSObject.Properties.Name -contains $k) {
      $props[$k] = $f.properties.$k
    }
  }
  [ordered]@{ type='Feature'; properties=$props; geometry=$f.geometry }
}
$out = @($out | Sort-Object { $_.properties.adm1_code })
$i = 1
foreach ($feature in $out) {
  $feature.properties.province_id = $i
  $feature.properties.population = 1000000
  $i++
}
[ordered]@{ type='FeatureCollection'; features=$out } |
  ConvertTo-Json -Depth 100 -Compress |
  Set-Content -LiteralPath germany_admin1.geojson -NoNewline
```

To extract geometry only with GDAL (this does **not** assign the required
`province_id` and `population` properties):

```bash
ogr2ogr -f GeoJSON germany_geometry.geojson admin1.geojson -where "admin='Germany'"
```
