# Packs: world data and game setup

Content lives in `src/SimEngine.Game/data/` under the game project.
[`WorldCatalog`](../Worlds/WorldCatalog.cs) lists the
playable worlds. Land geometry comes from Natural Earth, Kartverket or
authored maps. Country ownership, capitals and starting values are game data.
The [marine overlay](#marine-regions-eez-overlay) is a separate dataset.

## Layout

| Pack | Provinces | Countries |
| --- | ---: | ---: |
| [Minimal Demo](packs/minimal-demo/pack.json) (`minimal-demo`) | 15 | 2 |
| [Earth Demo](packs/earth-demo/pack.json) (`earth-demo`) | 65 | 3 |
| [Earth Real](packs/earth-real/pack.json) (`earth-real`) | 1 | 1 |
| [Earth Old](packs/earth-old/pack.json) (`earth-old`) | 4,596 | 251 |
| [Divide](mods/divide/pack.json) (`divide`), made with the world editor | 1 | 1 |

Test features in **Minimal Demo** or **Earth Demo**. Expand the full-world
datapack in **Earth Real** (currently only Oslo has a province). **Earth Old**
is the legacy reference. All four use `earth` as the home body ID.

The synthetic square, Germany, Climate and Valleys live in [test fixtures](../../../tests/Fixtures/packs/)
and are not included in the game.

**A pack is a layer, and a game is a stack of packs:**

```text
core → required packs → playable pack → add-ons
```

Each pack can add to, change or remove what the packs below it define. The last one wins.
[The plan](../../../docs/pack-structure-plan.md) explains why, and what comes next.

## Making a mod

Built-in packs and mods use the same format. To try the included
[quiet-summer](mods/quiet-summer/pack.json) add-on, choose **Add-ons** in Earth Old.
It disables just the summer Olympics. For an installed game, put mods in `Worlds/mods/`
beside the executable. Clean stale output after deleting or renaming content.

You choose the add-ons of each game, and their order: if two change the same thing, the last
one wins. The menu counts what each one changes and remembers your last choice per game.
Every player needs the same packs, but does not have to choose them.

Packs are found without being enabled. A pack with a mistake is left out, and
the menu or server log says why.

Only `pack.json` is required. Its folder name is the pack ID (letters, digits, `_` and `-`):

```text
mods/realms/
  pack.json
  universe.json                bodies, and the travel lanes between them
  bodies/eldoria/body.json
  bodies/eldoria/provinces.geojson   shapes and names
  countries/KNG.json           one file per country; the name is its tag
  ownership.json               province → country
  rules.json                   only what differs from core
  events/*.json
  localization/en/*.json
```

**pack.json** of a new game, and of an add-on:

```json
{ "id": "realms", "name": "Age of Kings", "version": "1.0.0", "playable": true }
```

```json
{ "id": "rich-start", "version": "1.0.0", "targets": ["earth-demo"] }
```

| Field | Meaning |
| --- | --- |
| `requires` | Packs that load below this one |
| `playable` | Can be started. Its ID is also the network and save ID |
| `targets` | Makes this an add-on for games with any of these packs in the stack |
| `clear` | Drops what lower packs defined: `countries` (with ownership), `ownership` or `universe` (with bodies) |
| `disable` | Drops single records: `{ "countries": ["ARG"] }` |
| `order` | Menu position (default 100, then ID) |

For another start on the same map, make a playable pack that requires the map's pack
and clears `countries`.

### Changing something

Repeat only what changes. This `countries/ARG.json` moves a capital and keeps the name:

```json
{ "capital": 1309 }
```

- `null` removes an optional field. Lists are replaced whole.
- A new record needs all its required fields.
- Unknown fields, files and folders are errors, so spelling mistakes are caught.
- Events have [their own rules](events/README.md). For each language, packs can override
  [shared labels](localization/README.md).

<a id="bodies"></a>
### Universe and bodies

[universe.json](packs/earth-old/universe.json) lists the bodies and lanes. Each body is a folder
with a `body.json`, such as [Earth](packs/earth-old/bodies/earth/body.json) and
[Mars](packs/earth-old/bodies/mars/body.json).

- `{ "bodies": ["earth"] }` in an add-on removes the Moon and Mars.
  `{ "addBodies": ["venus"] }` adds one to whatever is there.
- `home` is the only body with a province map, overlays, ground units and weather.
  `provinces`, `physicalLand`, `populationGrid`, `climate` and `marine` name
  files relative to the `body.json` that declares each path.
- `populationGrid` requires `physicalLand`. Use the [regional gzip CSV](#earth-demo)
  or [tiled world database](#earth-real). A higher pack can
  replace the file or set the field to `null`; grids do not merge.
- `ageProfiles` opts the home body into [dynamic demographics](../../../docs/gameplay/dynamic-demographics.md).
  It requires an assigned regional grid and supplies age weights and vital
  rates. A grid alone is visual only.
- `groundUnits: true` enables [ground orders](#ground-units-in-the-norway-pilot).
  A pack with road files alone does not enable movement along those roads.
- `yearDays` is the length of the year in days of 24 hours, 30 to 5000. Without it the year follows Earth's calendar.
  See [Climate](#climate).
- `simulatedWeather` offers the simulated weather. See [Climate](#climate).
- `gateway` is the home province where lanes arrive, or the one with the lowest ID if left out. Leave it out on other bodies:
  they have no map yet and get one empty province.
- `look` is required on all but the home body and is only for display: `position` relative to
  home, `low` and `high` colours, and optionally `polarCap`, `craters` and `seed`.
  It is not in the content hash. Globe size follows `radiusKm`.
- A lane to a body that is defined but not listed is left out.

### Road, river and settlement files

Organise by feature first. Everything below `roads/`, `rivers/`, `cities/`,
`railways/`, `airports/`, `ports/` or `impassable/` is for
authors: the loader does not interpret regions, country names or ownership.
For example, [Norway](packs/minimal-demo/bodies/earth/body.json) declares
`"roads": "roads/", "rivers": "rivers/", "cities": "cities/"` and uses:

```text
bodies/earth/
  roads/europe/norway/european.geojson
  roads/europe/norway/national.geojson
  roads/europe/norway/connections.geojson
  rivers/europe/norway/glomma.geojson
  rivers/europe/norway/gudbrandsdalslagen.geojson
  rivers/europe/norway/numedalslagen.geojson
  cities/europe/norway/cities.geojson
  cities/europe/norway/towns.geojson
  cities/europe/norway/strategic.geojson
```

To extend the network, an enabled add-on needs only its `pack.json` and
e.g. `bodies/earth/roads/new-pass.geojson`. No extra `body.json` is needed.
Each directory contributes all nested `.geojson` FeatureCollections, in
ordinal relative-path order within each pack, lower packs first. Explicit
paths are relative to the declaring `body.json`. A single file such as
`"roads": "historical.geojson"` replaces the whole layer; `null` clears it.

Each `Feature` should carry a permanent top-level string `id`. Keep it when
moving a feature or editing its coordinates. New IDs append, and matching
IDs in a higher pack replace the entire feature. IDs are unique per layer
within a pack, across all its files. Anonymous features only append. To
remove one inherited road, supply a FeatureCollection like this:

```json
{
  "type": "FeatureCollection",
  "features": [
    {"type":"Feature","id":"no-e6-0001","properties":{"remove":true},"geometry":null}
  ]
}
```

Use matching endpoints for links across files. See the [Norway pilot](#norway-map-pilot)
for road structures and river attributes. In ground-unit packs, roads also
feed the engine's ground router. Roads, railways and hubs form the
[supply network](#ground-supply); settlements and hubs can be defended.
In Earth Real the same files are display layers only.

### Settlement markers

Each settlement needs a stable string `id` and properties `name`, `type`,
`population` (non-negative integer) and optionally `populationYear`. Use a
`Point` or a `Polygon`/`MultiPolygon` with `properties.anchor` in
`[longitude, latitude]` order. For a named centre counted in another settlement,
replace both population fields with `populationIncludedIn` referencing its ID.
[Settlement types](packs/core/settlements/types.json) set
`size` in UI units, `color` (`#RRGGBB`) and `minZoom`. Override individual
fields in an add-on's `settlements/types.json`. Type is an explicit choice:
a small strategic port can be visible before a larger inland town.

### Road types and structures

`properties.route` is an optional label, not a classification. A single
route can contain different road types and structures. For example:

```json
{ "route": "E6", "type": "highway", "structure": "bridge" }
```

- `type` defaults to `paved`. [Road types](packs/core/infrastructure/road-types.json)
  define a positive `speedMultiplier`, positive integer `capacity` and `color`
  (`#RRGGBB`). Norway uses the default rather than guessing the road standard
  from an E or R number.
- `structure` defaults to `normal`. [Structures](packs/core/infrastructure/structures.json)
  may set `crossesWater`, `crossesImpassableLand`, `destructible` and
  `requiresTransport` (all default false). A structure's optional `color`
  overrides the road type's color. `width` is a positive integer in screen
  pixels, default 2.

Definitions merge by ID and field. For example, an add-on can change just
the bridge color and add a new crossing in `infrastructure/structures.json`:

```json
{
  "bridge": { "color": "#FFFFAA" },
  "pontoon": { "crossesWater": true, "destructible": true, "color": "#CC8844" }
}
```

Stride uses the resolved styles. With ground units enabled, `speedMultiplier`
sets road travel speed, `capacity` limits supply and `destructible` or
`requiresTransport` makes a road link eligible for closure. The router
follows authored links across the ground mask; it does not infer crossings
from `crossesWater`, `crossesImpassableLand` or intersecting lines. Keep
closures in simulation state, not in the map files.

### Provinces

Every file refers to a province by its **ID**, a whole number from 1 to 999999. In the map it is
`province_id`. An ID belongs to its province for good: packs and saves depend on it.
Earth uses Natural Earth's own numbers, so `ABW-5150` there is 5150 here. 40 provinces have none there
and got 90001 to 90040.

The GeoJSON named by `body.json` is the province list. Provinces start at
zero unless seeded from a demographic grid. Settlement figures are map
information only.

- To replace a map, supply the full geometry. Omitted provinces lose their
  ownership and weather links. Move affected capitals and gateways first.
- Two packs that do not build on each other cannot add the same ID: the game does not load and
  the error names both. To change another mod's province, list that mod in `requires` or `targets`.
- A province that the climate file does not mention gets the weather of the nearest land.

### Climate

A body's climate is in the folder `climate/` beside `body.json`. `regional/` is for the regional weather, `simulated/` for the
simulated weather, and both use the grid:

| File | Contents |
| --- | --- |
| `cells.json` | Weather grid. A mod replaces it whole, by naming it in `climate` in `body.json` |
| `regional/normals.json` | Average temperature and rain for the weather grid. A mod changes single ones by ID |
| `regional/climateZones.json` | Kinds of climate, such as hot and cold desert: temperature, rain and colour. A mod changes single fields |
| `simulated/simulation.json` | Values of the [simulated weather](../../../docs/world-weather-model.md). A mod changes single fields |
| `simulated/geography.json` | Lakes, mountain ranges, ice sheets, ground types, and land too narrow for the grid. A mod changes single ones by name; `null` removes one |
| `simulated/terrain.bin.gz` | Heights and land. Replaced whole, like the tables and `start.state` |
| `simulated/plates.csv`, `volcanoes.csv`, `quake-zones.csv` | Where the earth shakes and erupts. Optional |
| `simulated/start.state` | The weather a game starts with |

An ice age needs only a `pack.json` and this `bodies/earth/climate/simulated/simulation.json`:

```json
{ "co2Ppm": 180, "sunlightWm2": 1355 }
```

| Field | Earth | Allowed |
| --- | --- | --- |
| `gravity`, m/s² | 9.81 | 6 to 14 |
| `dayHours`, from noon to noon | 24 | 12 to 240, and at most a third of the year |
| `eccentricity` of the orbit. 0 = a circle | 0.0167 | 0 to 0.1 |
| `perihelionDay`, day of the year closest to the sun, on a scale of 365 | 3 | 0 to 365 |
| `axialTilt`, degrees. 0 = no seasons | 23.44 | 0 to 45 |
| `sunlightWm2`, above the air | 1361 | 1225 to 1500 |
| `co2Ppm` | 420 | 100 to 5000 |
| `rotation`, `oceanCurrents` | `true` | |
| `atlanticSinking`, which drives the northern Gulf Stream. Switches `sinkingSea` in `geography.json` | `true` | |
| `hurricanes`, `quakes` (with volcanoes) | `true` | |
| `quakeRate`, 1 = as in nature | 1 | 0 to 100 |

The size is `radiusKm` in `body.json`, from 3000 to 9000. A small planet takes longer to calculate.

**Averages.** `normals.json` has twelve pairs for each ID: °C, and mm of rain and snow in a month. Cells of
`cells.json` name the ID in `normal`; on Earth it is the cell's own `cellId`. A mod lists only the ones it changes,
always with all twelve pairs:

```json
{ "100000": [[-20, 9], [-21, 5], [-21, 5], [-12, 6], [-2, 14], [2, 31], [4, 41], [2, 24], [-5, 18], [-12, 15], [-18, 9], [-19, 8]] }
```

An ID that no cell uses is an error. A pack that names its own `climate` starts without the averages below it.
A small grid can also keep them inside `cells.json`, as `normals`, and its zones as `climateZones`.

**Climate zones.** `regional/climateZones.json` describes each kind of climate as a combination of temperature and rain:

```json
{
  "Cold desert": {
    "color": "#BD9480",
    "surface": "desert",
    "temperatureC": [-1, 1.5, 6.3, 12.2, 17.7, 22, 24.2, 22.7, 17.8, 11.3, 5, 0.5],
    "rainMm": [9.9, 10, 12.3, 10.2, 8.9, 7.4, 7.7, 8, 6.8, 5.8, 7.7, 9.1],
    "areas": [[[58, 6], [58, 18], [63, 18], [63, 6]]]
  }
}
```

A cell gets its averages in this order:

1. In the `areas` of a zone, from the zone. This makes southern Norway and Sweden a cold desert.
2. Its own in `normals.json`. All of Earth has these.
3. The zone that its `region` in `cells.json` names. A new planet needs only a few zones and no `normals.json`.

- The twelve values are for north of the equator. South of it they are shifted by half a year.
- A zone with only `rainMm` keeps the temperature of the cells, and one with only `temperatureC` their rain. Where the areas
  of two such zones overlap, both count. Otherwise the last zone in the list wins.
- A cell whose averages a mod changes is named after the zone it is most like now. A dry Norway shows as cold desert.
- `areas` are outlines of `[latitude, longitude]`, which cannot cross the date line. They are for land only, unless `surface` is `ocean`.
- `surface` is `desert`, `grassland`, `forest` or `ocean`. Days are hottest and nights coldest in a desert. `"monsoon": true`
  gives longer wet and dry spells.

They do not change the simulated weather, where deserts come from its geography.

**Weather layers.** `regional/layers.json` lists what pushes the weather away from its averages: hurricanes, monsoons, ice ages, CO2, ash.
Each layer says where, when and with what force. Forces that overlap add up.

```json
{
  "Typhoons": {
    "areas": [[[8, 120], [8, 150], [30, 150], [30, 120]]],
    "when": { "chancePerMonth": [0, 0, 0, 0, 0.1, 0.3, 0.8, 1, 0.9, 0.6, 0.3, 0.1], "days": [2, 5], "radiusKm": 500 },
    "force": { "stormRainMm": 60 }
  },
  "Ice age": { "when": { "cycleYears": 400, "curve": [0, -1, 0] }, "force": { "temperatureC": 6 } },
  "Asian monsoon": { "force": { "rainChance": 0.4 } },
  "Gulf hurricanes": null
}
```

This adds two layers, makes Earth's Asian monsoon twice as strong and removes its hurricanes.

- **Where:** one or more `areas`, outlines like those of climate zones, for land and sea. Without them the layer is global.
  `fadeKm` lets the force fade away outside the outlines.
- **When:** always, or one of these:

| `when` | Strength |
| --- | --- |
| `months` | 0 to 1 for each of the twelve parts of the year |
| `cycleYears`, `curve`, optional `startYear` | Repeats. The curve has values from -1 to 1, evenly spread, and ends as it began |
| `swingDays` | Drifts at random between -1 and 1, and takes about this long to change. Keeps the averages |
| `chancePerMonth`, `days`, `radiusKm` | One storm at a time, somewhere in the areas: twelve chances, the shortest and longest time, and the size |
| `co2` | A gas in the air: `normalTonnes`, `startTonnes`, optional `uptakePerMonth`, `responseMonths`, `from`. The temperature is for each doubling |
| `deposit` | Something on the ground: the `full` amount for a cell, `fadePerDay`, optional `spreadPerDay`, `from` |

- **Force:** `temperatureC` in degrees, `stormRainMm` as the least rain a day in a storm, and shares of the usual weather, where 0.2 is a fifth more:
  `rainChance` (wet days; a dry season stays dry), `rainAmount` (on a wet day), `evaporation`, `variation` (from day to day) and
  `stormChance` (storms of other layers there).
- `from` names the part of the game that sends CO2 or ash. Nothing sends any yet.

The simulated weather makes its own monsoons and storms, and does not use these layers.

**Year and calendar.** Both kinds of weather describe a climate with averages of twelve parts of the year. On
Earth these are the months. With another `yearDays` they are twelfths of that year, and its first day is
1 January 2000. The dates of the game stay Earth's, so summer is then not always in July. In `normals.json`, rain
is always the amount for one month of about 30 days, so a longer year does not make a place drier.
A mod that only sets `yearDays` stretches the averages of the pack below over the new year.

**Planets without averages.** A map without `normals.json` and `climateZones.json`, but with `simulatedWeather`, always has
the simulated weather. The menu then offers no choice. [Divide](../../../examples/divide/README.md) is one, made with the world editor.

**Starting weather.** There is one `start.state`, made for 1 January. A game that starts in July begins with
January's snow, sea and temperatures. The air adapts within weeks; sea and snow take months.

Without its own starting weather, a mod starts from the weather of the pack below and changes
from there, over months and years. After a change of terrain or lakes the old starting weather
no longer fits, and the game says so. Make new files with:

```sh
dotnet run tools/StartWeather.cs -- earth-old --add ice-age --years 3 --out my-pack/bodies/earth/climate/simulated
```

It takes several minutes per simulated year. The Earth pack's file is also the one
that [WeatherSim's own viewer](../../../tools/WeatherSim/README.md) uses.

`geography.json` lists points as `[latitude, longitude]`:

```json
{ "lakes": { "Aral Sea": { "surface": 53, "depth": 16, "shore": [[46.5, 59], [46.5, 61], [44, 60.5], [44, 58.5]] } } }
```

- A lake has a `surface` height and a `depth` in metres. Its outline must be wide enough to show on 50 km squares.
- A mountain range has a `spine`, `halfWidthKm` and `minElevation`. It only names ground that is already high in the
  terrain, and can add a sharper `ridge`: `[latitude, longitude, height]`.
- An ice sheet covers land above `minElevation` inside its `shore`.
- A [ground type](#ground-types) says what the ground is made of.
- `hurricaneSeas` are boxes where hurricanes can start: `south`, `north`, `west`, `east`. Without any there are none.
- `currentFronts` are lines, running east, where a warm current leaves its coast. Take Earth's out with `null` on another map.
- `sinkingSea` is where cold, salty water sinks into the deep sea and pulls warm water after it: the `strength` in million m³/s, the `contrast`
  in degrees that gives it, and boxes for where water `sinks`, where it `returns`, the `warmSea` it is compared with, and where the sea is
  `salty` enough to stir deep in winter. `null` takes it out.
- `landBridges` and `seaWalls` keep seas apart where land is narrower than the grid, as in Panama.

#### Ground types

Without them all land is ordinary soil, and rain and temperature decide where plants grow. A mod can
put other ground anywhere:

```json
{
  "groundTypes": {
    "Black lava": {
      "reflects": 0.08, "soilWaterMm": 20, "plants": false,
      "areas": [[[15, 5], [15, 25], [30, 25], [30, 5]]]
    }
  }
}
```

| Field | Meaning | Ordinary soil | Allowed |
| --- | --- | --- | --- |
| `reflects` | Share of sunlight sent back when bare and dry | 0.35 | 0.02 to 0.9 |
| `soilWaterMm` | Water it can hold. The rest runs off | 200 | 1 to 500 |
| `heatStorage` | Less gives hotter days and colder nights | 1 | 0.2 to 5 |
| `plants` | `false` keeps it bare | `true` | |
| `areas` | Outlines of `[latitude, longitude]` | none | |

- Leave out what is as in ordinary soil. Rain, snow and plants still work on top.
- Where areas overlap, the last type wins. Types of a mod come after those of the packs below.
- The old starting weather still fits. Plants and water that the new ground cannot hold are gone from the start.
- Details are about 50 km on coasts and in mountains, and 200 km on flat land.

`terrain.bin.gz` is a gzip of three grids of 768 × 376 squares, from 180° W at the south pole, row by row
northwards: height in metres (int16), land from 0 to 255 (byte) and highest point (int16).


### Countries

[ownership.json](packs/minimal-demo/ownership.json) gives provinces to countries:

```json
{ "3": "NOR", "55": "NOR", "56": "XFM" }
```

A province that is not listed, or is `null` in a higher pack, is unowned. A country must own its
capital. It may set its own starting balance with `treasuryE2`. Player assignments belong to
the session, not these files.

### Rules

[core](packs/core/rules.json) sets every rule except the start date, which each playable pack
sets. Use integers for fixed-point values.

| Field | Meaning |
| --- | --- |
| `startDate` | Default calendar date (`yyyy-MM-dd`). The host can change it for a new game. |
| `annualGrowthRateE6` | Annual net growth in millionths; `5000` means 0.5%. Packs with `ageProfiles` use births and deaths instead. |
| `monthlyProductionE2` | Monthly production per province in hundredths; `100` means 1.00. |
| `initialTreasuryE2` | Starting balance per country in hundredths; `50000` means 500.00. |

### Saves and multiplayer

Saves record the packs with their versions, and load only with the same ones. The content hash covers the combined rules, bodies,
countries and ownership, plus the bytes of the map, land, climate, material and event files.
The map hash also includes impassable geometry and, with `groundUnits`,
roads, railways, airports, ports, settlements, unit definitions and the
gameplay fields of road types and structures. Reformatting hashed files
changes the hash. With `ageProfiles`, the start hash includes the assigned
grid, profile bytes and demographic rules version. Visual-only grids, labels,
looks, marine borders and river overlays are excluded.
A pack version change still matters even for a visual update. Loading a
save does not start countries over.

Demographic saves require the matching local baseline. The v3 section stores
groups, fractional carries, integration progress and changes to the grid.
It does not copy the census or depend on an earlier save. Older demographic
sections are not migrated.

Projects copy the packs into their build output (`Worlds/`) via `<Content Include>` links.

## Earth climate

[Earth's climate averages](packs/earth-old/bodies/earth/climate/regional/normals.json) are 1981–2010
monthly means from the NCEP/NCAR Reanalysis 1. Data provided by the
[NOAA Physical Sciences Laboratory, Boulder, Colorado, USA](https://psl.noaa.gov/):
[2 m air temperature](https://psl.noaa.gov/thredds/fileServer/Datasets/ncep.reanalysis.derived/surface_gauss/air.2m.mon.ltm.1981-2010.nc)
and [surface precipitation rate](https://psl.noaa.gov/thredds/fileServer/Datasets/ncep.reanalysis.derived/surface_gauss/prate.sfc.mon.ltm.1981-2010.nc).
The model generates daily weather, not a replay of historical observations.
There is no additional greenhouse or glacial shift in this pack.

- The offline builder uses the native 192 × 94 Gaussian grid. It converts
  kelvin to tenths of a degree Celsius, and kg/m²/s to tenths of a millimetre
  per month using the mean calendar month lengths for those 30 years.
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
- Coast, surface response, monsoon influence, prevailing wind and the areas
  of the weather layers are approximations. The grid is coarse, especially on
  mountains and small islands. Named stations represent the nearby grid cell,
  not individual instrument records. Only five station results are broadcast.

The checked-in profile works offline. To regenerate it from the repository
root, use Python 3.12 in a virtual environment:

```sh
python -m pip install numpy==2.2.6 netCDF4==1.7.2 shapely==2.1.2
python tools/world_climate.py /path/to/noaa-cache
```

The builder downloads the three NetCDF files if absent and verifies their
SHA-256 checksums. Rebuild the game after regeneration.

## Synthetic square test fixture

Handcrafted 2x2 grid of unit squares, four features (`A`, `B`, `C`, `D`).
Drives most loader unit tests: it has hand-computable centroids, four
shared edges, and zero corner-only contacts. Edit by hand if you change
the grid layout.

Its province IDs are 1 to 4.

## Germany test map

The 16 Bundesländer of Germany, derived from
[`ne_10m_admin_1_states_provinces.geojson`](https://github.com/nvkelso/natural-earth-vector/blob/master/geojson/ne_10m_admin_1_states_provinces.geojson)
in the public-domain Natural Earth v5.x dataset. Used by
`GeoJsonWorldLoaderIntegrationTests` to exercise the loader on real-world
polygon data with non-watertight borders, MultiPolygon islands, and the
typical coordinate density of admin_1 features.

## Earth Real

`earth-real` uses Natural Earth 1:10m land minus lakes at six decimal
places, without further simplification. The coast is the ocean-facing edge
of `land.geojson`, not a separate line layer. Oslo (921) is the only
province, clipped to dry land. The rest of the globe is unassigned.

Enable **Layers > Population** on Terrain, Shaded terrain or Transport.
Click dry land, even outside any province, to see the estimated residents
in that cell. Press **C** to hide settlements and footprints. This is a
static **2025** WorldPop estimate, not the scenario's 2000 population.
Dark land has no mapped whole residents. The source covers 60°S to 84°N;
missing data and areas outside the physical shoreline are not redistributed.
Settlement labels remain independent and are never added to these totals.

To rebuild, download the [WorldPop R2025A v1 global mosaic](https://hub.worldpop.org/geodata/summary?id=80031)
and run `python3 tools/earth2_population.py global_pop_2025_CN_1km_R2025A_UA_v1.tif`
with NumPy 2.6.0 and rasterio 1.5.2. Within each degree tile, assign
30 arc-second pixels by centre to 111 rows and approximately
`111.195 * cos(mid-latitude)` columns, giving roughly 1 km spacing.
Round by largest remainder with fractional carry across tiles: 8,196,931,816
residents in 32,822,095 occupied cells. Keep the [database separate](../../../THIRD-PARTY.md).

The `populationGrid` `.state` format is little-endian: `WP1K`, year (u16),
then repeated west degree (i16), south degree (i8), column count (u8),
compressed byte count (u16) and zlib-compressed 32-bit counts, west to
east starting at the southern row. Empty tiles are omitted. Stride builds
the texture pages on first use and clips them to the land mesh.

Press **C** for 7,328 Natural Earth 1:10m populated places. Settlement IDs use
`NE_ID`. The 589 positive `POP2000` values are in thousands, converted to
residents for the scenario year. Other markers use undated `POP_MAX` urban
estimates, not current census counts. The Norway pilot's size thresholds
control marker styles. These figures do not add people to provinces.

Omit ten records without a positive population and four Greenland points
without suitable land within 4 km (Kullorsuaq, Tasiusaq, Savissivik and
Uummannaq). Move 47 offshore markers to nearby dry land within their
admin-0 country, inset 30 m. Leave the physical map unchanged.

The urban preview replaces 3,349 points with Natural Earth built-up areas
from 2002-2003 imagery, not municipal boundaries. Each matched area uses
the most populous enclosed settlement and its original point as the anchor.
Other centres remain selectable points. Simplify at 350 m in local metre
coordinates unless that loses the anchor, clip to dry land inset 1 m and
keep the component containing the anchor. Unmatched areas are not drawn.

In Stride, **Terrain** starts with infrastructure hidden. Select **Transport**
in the bottom-right map panel to show roads and railways from zoom 6 and
airports (A) and ports (P) from zoom 12. Toggle layers independently;
each mode keeps its choices for the current session. **J** toggles roads,
**K** toggles railways and hubs together, and **C** toggles settlements and
urban areas together.

The 729 airports include military and mixed-use fields, major airports and those named
international. Exclude spaceports. Treat major civilian airports as
international and the 1,074 distinct ports as industrial for this preview;
these roles are assumptions, not verified operations.

Use `ne_id` for hub IDs. Remove seven duplicate ports with identical names
and coordinates. Move 27 airports and 451 ports to the nearest dry land
inset 30 m (up to 2.1 and 9.3 km respectively). Country folders use the
nearest admin-0 polygon, not ownership. These are approximate markers.

The Natural Earth 1:10m road and railway overlays use the two global files,
not the separate North America supplements. They are for visual comparison,
not routing. No junctions or
bridges are inferred. Weather and ground units are disabled.

Norway and Sweden retain their original admin-0 border splits. The remaining
lines, including the other sides of those cuts, live under each continent's
`international/` directory. IDs encode the source layer, zero-based record,
part and split index. Round coordinates to six decimals and keep the first
copy of identical lines in either direction. Major Highway maps to `highway`,
Track to `dirt`, and other roads to `paved` by default. Preserve route labels
where supplied and mark road and rail ferries with `structure: ferry`.

## Earth Demo

`earth-demo` is playable with core alone. Oslo is the gateway. Norway owns
15 counties, Sweden 21 (capital Stockholm, 194) and Finland 18 mainland regions
plus the 11 Åland provinces in Earth (capital Helsinki in Uusimaa, 3193).
Norwegian land, barriers, transport and settlements are local copies of
the [Norway pilot](#norway-map-pilot), not dependencies.

In Stride, enable **Layers > Population** on a terrain or transport map.
Click land to compare the 2021 baseline and current residents in a 1 km² cell. Teal,
green, yellow and orange start at 1, 10, 100 and 1,000 residents. Dark
land means no positive count is mapped, not proof that nobody lives there.
The heatmap is clipped to physical land; small islands missing from that
outline cannot display their cells. Turn off Urban areas to see cells
under footprints. Settlement markers, rural places and their dated labels
are unchanged. Do not add their figures to the grid or infer a rural
total by subtracting newer urban estimates. The layer follows monthly
settlement. Neither automatic migration nor military control is connected.

### Rebuild the Nordic grid

The **source extract** is a gzip CSV with header `EPSG:3035,1000,2021` (CRS, metres, year)
and unique `east,north,residents` rows, using southwest corners in km.
To regenerate, extract `ESTAT_Census_2021_V3.csv` from the
[Eurostat 2021 Census Grid V3](https://gisco-services.ec.europa.eu/census/2021/Eurostat_Census-GRID_2021_V3.zip)
([CC BY 4.0](https://ec.europa.eu/eurostat/web/gisco/geodata/population-distribution))
and run `python3 tools/nordic_population.py ESTAT_Census_2021_V3.csv`.
Keep positive `T` for Norway, Sweden and Finland, including each shared
border cell once. This yields 21,285,597 mapped residents in 244,905 cells;
91,209 unallocated residents have no location and are not redistributed.

The extract is already in `tools/nordic-source/`, not the game pack. To
refit it after a coastline or province edit, run from the repository root:

```sh
dotnet run -c Release --file tools/NordicAssignment.cs
```

Open `artifacts/nordic-assignment/review.html` offline to compare source
and destination squares. Inspect `coverage.csv`, `cells.csv` and `review.csv` there before
copying the generated `nordic.csv.gz` from that directory into
`src/SimEngine.Game/data/packs/earth-demo/bodies/earth/population/europe/`.
The [assignment rules](../../../docs/gameplay/dynamic-demographics.md#initial-assignment)
favour dry overlap, then allow a fit within 5 km to a single province only.
Earth Demo assigns the remaining 1,724 cells (48,205 residents) to
the nearest already-populated land square, without a distance or province
limit. `review.html` shows those moves. All 21,285,597 mapped residents
are included, preserving 244,905 source records in 237,286 display squares.

The corrected gzip CSV uses `EPSG:3035,1000,2021,assigned-v1` followed by
`sourceEast,sourceNorth,residents,provinceId[,anchorEast,anchorNorth]`.
Anchors are absolute kilometres, defaulting to the source cell centre.
The loader validates land and province coverage, never relocates residents,
and sums records sharing a display square only for rendering and picking.
The original three-column regional format remains supported for display only.

### Age profiles and vital rates

Earth Demo opts into demographic seeding and settlement with `ageProfiles` in
`body.json`. This requires an assigned grid. The profile file specifies
`gridYear`, `referenceDate`, `source` and `national` weights by country tag.
Optional `regional` weights by province ID take priority. Each array contains
101 non-negative counts (0–99 and 100+) with a positive total. The engine
scales them to the assigned province total using largest remainders, youngest
first on ties. Grid and profile bytes are gameplay inputs to the content hash.

Run `dotnet run --file tools/NordicAgeProfiles.cs` to download the national
profiles and rates and overwrite Earth Demo's `population/age-profiles.json`.
Age weights come from [Eurostat demo_pjan](https://ec.europa.eu/eurostat/databrowser/view/demo_pjan/default/table?lang=en)
(both sexes, 1 January 2021, accessed 29 December 2026). These are estimates
of province age composition, not local observations or a reconstruction of
the scenario's 2000 start. Eurostat is not responsible for these changes.
The grid alone determines initial counts. Packs without `ageProfiles` retain
monthly net growth.

`rates` maps each country tag to `birthsPerThousand` (annual, 0–1,000,
up to three decimals) and `mortalityE6` (101 annual rates per million,
each 0–1,000,000). Earth Demo 1.5.0 uses 2021 Eurostat
[crude birth rates](https://ec.europa.eu/eurostat/databrowser/view/demo_gind/default/table?lang=en)
and [age-specific death rates](https://ec.europa.eu/eurostat/databrowser/view/demo_mlifetable/default/table?lang=en)
for both sexes, accessed 29 December 2026. Ages 95 through 100+ use the
same published 95+ rate. The simulation divides annual rates by 12 and
carries fractions forward. Eurostat is not responsible for these changes.
The legal owner's rates apply at month close. Survivors age on January 1
before the closing month's births enter age zero.

### Nordic weather and geography

Both regional and simulated weather use a local copy of Earth's global grid,
normals, terrain and `start.state`. Only the province links in `cells.json`
changed. Unmapped regions still have weather. Keep Earth's IDs for matching
counties; for merged counties the links sum the predecessors' areas per cell:

| County | ID | Previous Earth IDs |
| --- | ---: | --- |
| Innlandet | 90041 | 919, 920 |
| Agder | 90042 | 912, 916 |
| Vestland | 90043 | 913, 915 |
| Trøndelag | 90044 | 911, 925 |

When adding countries, restore or review their links without rebuilding the grid.
The edge of the current extract is not a surveyed coast.

To reproduce the Nordic land, administration and weather links from the Norway
baseline or refresh this stage, run from the repository root with Python 3.12,
Shapely 2.2.0, pyproj 3.8.0 and pyshp 3.2.0:

```sh
curl -fLO https://naturalearth.s3.amazonaws.com/10m_physical/ne_10m_lakes.zip
python tools/nordic_land.py ne_10m_lakes.zip
```

The importer keeps Earth's Natural Earth 1:10m coastline, islands and province
IDs (including `ALD` under `FIN`), without further coastal simplification.
It replaces the entire shared border with Norway's N250 vertices and snaps
two Østfold lake cuts to them for edge-matched coverage. It dissolves
touching Natural Earth lake polygons, keeps at least 50 km² in ETRS89 / LAEA
Europe (EPSG:3035), simplifies at 250 m and subtracts them at six decimal
places. Central Stockholm has a hand-shaped bank and outlet where the coarse
Mälaren outline would flood the centre. This is a generalized first pass:
smaller skerries, lakes absent from the source and narrow channels are not
resolved at N250 scale. Weather links are copied by ID, not recalculated from
the adjusted coast.

For the transport, river and settlement imports see
[Sweden](../../../docs/sweden-overlays.md) and
[Finland](../../../tools/finland/README.md). The countries meet at four
road endpoints and one rail endpoint. Sweden connects to Norway at ten
road and four rail endpoints; Finland connects to Norway at five road
endpoints. Each capital starts with a guard. Settlement populations
are descriptive only. Mapped river lines do not stop off-road movement:
closing a bridge removes that road link, not every possible ford.

Before the population grid was added in 1.2.0, Earth Demo 1.1.0 grew
from the Norway baseline of 15.6 to 24.7 MB, 258 to
895 settlement markers and 2,045 to 37,449 transport links including hubs.
In a local .NET 10 sample loading core plus Earth Demo (catalog, world,
regional weather, settlements, ground router and transport network),
median time after one warm-up rose from 0.88 to 2.26 seconds across three
runs. Managed allocations rose from about 235 to 469 MiB per load, not
retained memory. Review load cost and interchange density before expanding
the same road selection worldwide.

## Norway map pilot

Choose **Minimal Demo (Norway)** to inspect mainland Norway and coastal islands
on an otherwise empty Earth-sized globe. Oslo is the capital. County numbers
are local to this pack, not the IDs from `earth-old`. The pilot has ground units
and a separate Finnmark faction, but no weather. Water is cut out
of both land and counties. Press **J** for roads and **C** for settlement
markers and footprints. Hover for details or click to select. Point markers
take priority over the urban area underneath.

Settlement figures are static, not additional people seeded into provinces.
[SSB Tettsteder](https://kart.ssb.no/api/ogc/v1/tettsted_ogc_api/collections/tettsted_2026)
and [table 04859](https://www.ssb.no/statbank/table/04859/) describe urban areas
on 1 January 2026, not municipal populations. The pilot uses all 247 with
at least 2,000 residents and ten smaller strategic exceptions. The cutoffs
for town, city and metropolis are 10,000, 50,000 and 200,000 respectively.
Oslo uses the main urban footprint: close gaps with a 450 m outward and
inward buffer in UTM 33N, simplify at 350 m, clip to pilot land and retain
the largest component. This is not a municipal boundary. Sandvika in Bærum
uses the [SSR ©Kartverket](https://ws.geonorge.no/stedsnavn/v1/) city point
([CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)) and is already
counted in Oslo. The `no-ssb-` IDs use `tett_nr`. For point markers and anchors, intersect the
urban footprint with pilot land inset by 80 m in UTM 33N; use the largest
remaining part's centroid or an interior point if the centroid falls outside.
Data selected, classified and simplified from [SSB](https://www.ssb.no/),
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).

Source: [©Kartverket](https://www.kartverket.no/), [N250 Kartdata](https://kartkatalog.geonorge.no/no/metadata/442cae64-b447-478d-b384-545bc1d9ab48),
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), filtered, simplified
and reprojected. The pilot used the [national FGDB](https://nedlasting.geonorge.no/geonorge/Basisdata/N250Kartdata/FGDB/Basisdata_0000_Norge_25833_N250Kartdata_FGDB.zip)
downloaded 28 December 2026. Processing in EUREF89 / UTM zone 33N:

1. Dissolve municipalities by county and subtract `Havflate` from national
   coverage. Omit coastal islands under 5 km² before simplifying the coast
   at 1 km (pilot 1.0 used 1 km² and 500 m). These are physical map choices,
   not camera settings or minimum clearances for ships. A uniform 2 km
   trial put central Bergen and Ålesund sample points offshore.
2. Combine touching `Innsjø` and `InnsjøRegulert` polygons before filtering.
   Keep lakes of at least 50 km² (19). For `Elv`, approximate 750 m width
   sustained for 3 km: inset by 375 m, keep connected cores whose bounding
   box diagonal plus 750 m reaches 3 km, expand by 375 m and clip to the
   original banks (5 reaches). Simplify lakes at 250 m and river polygons
   at 50 m, then subtract both from land.
3. Remove fragments and holes below 1 km². Simplify shared county borders
   together at 250 m, clip to dry land and export longitude/latitude to
   six decimals. Dissolve the result for the separate `land.geojson` mask.
4. Trace selected reaches of Glomma, Gudbrandsdalslågen and Numedalslågen
   through N250 river, stream and lake features on a 40 m grid, favouring
   channel centres. Simplify at 90 m and split at physical water boundaries.
5. Keep European and national routes (`E`, `R`) from `N250_Samferdsel_senterlinje`:
   operational `enkelBilveg` links (`vegfase=V`) and `bilferje` car ferries.
   Snap the two R77 ends 6 m apart. Connect eight detached components by
   shortest existing county/municipal roads (13.3 km total). Merge through
   degree-two nodes only where route and structure match. Simplify normal
   roads at 100 m, other links at 35 m, preserving endpoints.

**K** toggles railways and transport hubs. N250 operational rail (`Bane`,
`anleggstype=J`, `banestatus=I`) is simplified at 100 m, then joined at
degree-two endpoints where rail properties match and both links' endpoints
are in the same county. Keep splits near road endpoints and hubs for the
3 km supply interchange rule. Joined lines retain every original vertex.

Airports (A) use N250 land airports with international traffic
or defence ownership, plus Banak. The pilot treats Evenes, Værnes, Gardermoen,
Sola and Bodø as dual use. Ports (P) are hand-placed, approximate regional
industrial and naval hubs, not a complete list of docks. Hub `Point` features
require `id`, `properties.name` and `properties.role`: `military` for either,
`international` or `dual` for airports, `industrial` for ports. Railway
features use `LineString` with optional `route`, `structure`, `tracks` and
`electrified` metadata. Norway sets `tracks` to 2 on every segment as a
gameplay assumption, not a surveyed count. It does not affect capacity.

`impassable/` contains Polygon or MultiPolygon exclusions. Norway uses
N250 `SnøIsbre` areas of at least 1 km² simplified at 150 m, clipped to
land. These pale blue areas and the holes in `land.geojson` block placement
and every part of an off-road leg, not just its endpoints. Glacier edges
are blocked; a shoreline itself is land. The mask is part of the content hash.

Stride draws rivers in blue. For each river,
`segment` numbers run downstream. Consecutive segments share an endpoint.
Where `waterPolygon` is true, the path continues through physical water
without drawing a blue line over it.

Road and railway lengths are derived from the mapped geometry. Each road
`LineString` carries `route` (category plus number where available) and
`structure`. Shared endpoints join links;
crossing lines do not create junctions. The pilot maps Kartverket's
[medium](https://register.geonorge.no/sosi-kodelister/kartdata/mediumsamferdsel)
to `normal` (ground, gold), `bridge` (elevated, cream) or `tunnel` (underground,
dark purple). `ferry` (cyan) comes from the car ferry type. These are map
approximations, not a complete bridge inventory. A road crossing a river
does not by itself establish a bridge. The 1 km coast may differ from a
road's actual shoreline.

### Ground units in the Norway pilot

The home body's `groundUnits: true` enables point-based ground orders alongside
province movement. Choose Norway or Finnmark (`XFM`, county 56) in the lobby
with Left/Right and Enter, then start with
**S**. Press **T** to cycle deployment types (default: infantry), then
click owned dry land and press **P** to deploy. Left-click one of your units
to select it or press **N** to cycle your units. **Right-click** to move or
redirect, **Shift+right-click** to append each waypoint, or **X** to stop.
Right-drag orbits the globe without issuing orders. You can also left-click
a destination and press **M** to move or **Shift+M** to append. On a mapped
crossing over impassable terrain the unit continues to the next safe road
point before stopping or redirecting. The yellow border marks the selection;
breadcrumbs and ETA show its committed route. Spectators see units but
cannot issue orders. Orders take effect at the next simulation tick, so
resume with Space before expecting changes. **F5** saves the host's current
simulation state, including routes already in progress.

The engine compares direct travel at 3 km/h × `offRoadSpeed` with travelling
via mapped roads at 32 km/h × the road type's speed multiplier × `roadSpeed`.
Each end can
walk to up to 16 visible vertices among the nearest 128. Only shared
endpoints join roads. Authored links, including ferries, bridges and tunnels,
remain usable across the simplified ground mask. Walking never crosses water
or ice. There is no automatic off-road detour around obstacles: if no
direct or road route exists, order shorter legs around the obstacle.
Railways and hubs don't carry units yet. Deployment is free in this pilot;
there is no recruitment cost.
Click a bank to see the county, coordinates and approximate centre-screen
scale. A narrow river drawn over land may still pick as land.

Click near a bridge, tunnel, ferry, rail segment, port or airport and press
**I** to close or reopen it in your territory. A red X marks closures.
Affected units replan their remaining waypoints at the tick boundary, or stop
at the last reachable waypoint. A crossing already underway over water ends
on safe ground. Closures affect supply too; they do not transfer ownership.

The red line follows the initial country border. `guardSettlement` in each
country file starts an infantry unit at Tromsø or Alta. Units deny enemy
deployment within 10 km over clear land; orange marks show contacts between
opposing units up to 20 km apart. A stationary unit automatically defends
an urban footprint, a settlement within 3 km, or a port or airport within
2 km. No province or infrastructure changes hands.

[Core unit types](packs/core/units/types.json) define infantry, motorized
and armored units. In a mod's `units/types.json`, override individual fields
or add a complete type under a new ID. For example:

```json
{
  "motorized": { "roadSpeed": 2 },
  "scouts": { "roadSpeed": 1, "offRoadSpeed": 1.4, "attack": 2, "defense": 3, "supplyDemand": 1 }
}
```

Keep `infantry` as the default. Speed factors must be 0.01–100; `attack`,
`defense` and `supplyDemand` are non-negative integers. The unit ID in
the type table is the label shown in Stride. Only
ground-unit worlds include the merged definitions in the content hash.

### Ground supply

Stride shows the selected unit's supply status. Units in their owned capital
province or with zero demand are supplied directly. Otherwise they must be
within 20 km of a reachable open link or owned open port or airport. Roads
and railways start supply at endpoints in the owned capital province, join
at shared endpoints, and interchange between modes or with hubs at endpoints
up to 3 km apart. Closed links drop out. Each link on a route, including
its source hub, must have capacity at least equal to the unit's `supplyDemand`.

This first pass checks each unit independently, without sharing capacity,
stockpiles, border restrictions on transit, or terrain checks for local
delivery. Distances are approximate. Supply is recalculated after movement
and on load and does not affect movement.

### Pilot combat

Opposing countries are treated as hostile. Every simulation hour, each
unit attacks one front contact in stable entity order. Damage is simultaneous.
Attack is halved without supply; defense and holding a city or hub reduce
incoming damage. Units begin at 100% strength and are removed at zero.
There is no retreat, reinforcement, AI commander or automatic capture.

## Marine regions (EEZ overlay)

`packs/earth-old/bodies/earth/marine.geojson` is a **271,896,521-byte Git LFS
object**. If the file begins with `version https://git-lfs.github.com/spec/v1`,
you have the pointer, not the geometry. Install [Git LFS](https://git-lfs.com/)
and run from the repository root:

```sh
git lfs install --local
git lfs pull --include="src/SimEngine.Game/data/packs/earth-old/bodies/earth/marine.geojson"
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

## Physical shores and lakes

[Norway](#norway-map-pilot), [Earth Demo](#earth-demo), [Earth Real](#earth-real)
and [Divide](mods/divide/bodies/globe/body.json) supply `physicalLand`
independently of province geometry. Cut lake holes out of the dry-land
polygons. On ground maps, off-road travel cannot cross those holes, the sea
or `impassable` polygons. Mapped crossings can carry units across them.
Earth Old still uses province geometry. Neither EEZ borders
nor lakes in `climate/simulated/geography.json` define movement barriers.
See the [physical map plan](../../../docs/ocean-geometry-plan.md) for
remaining editor, routing and water-body work.

## Optional Western Europe subset (not shipped)

Germany plus its immediate neighbors (DEU, FRA, POL, CZE, AUT, CHE, NLD,
BEL, DNK, LUX) at admin-1, derived from
[`ne_10m_admin_1_states_provinces.geojson`](https://github.com/nvkelso/natural-earth-vector/blob/master/geojson/ne_10m_admin_1_states_provinces.geojson)
in the public-domain Natural Earth v5.x dataset (216 provinces). Exercises
the loader on cross-country borders so adjacency spans national boundaries,
not just internal ones.

`ownership.json` groups provinces by `adm0_a3`. The `capital` is a heuristic:
absent a city-point join, it defaults to the country's first
province by `adm1_code`. Adjust by hand if a specific capital province is required.

### Reproduction (Western Europe)

Regenerated by an offline C# tool (streams the ~100 MB upstream file with
`System.Text.Json`, unlike PowerShell's `ConvertFrom-Json`). From the repo
root:

```powershell
dotnet run --project tools/SimEngine.WorldGen -- europe-staging
```

The tool downloads `ne_10m_admin_1_states_provinces.geojson` into the output
directory when absent, filters to the country set, sorts features by
`adm1_code` and takes the ID from the number in it. A new province without a number stops the tool:
give it an unused one in `Program.cs`. Review ownership and capitals before using the generated files. Delete the downloaded upstream file
afterwards; it is intentionally not committed. To change the country set,
edit `curatedCountryNames` in `tools/SimEngine.WorldGen/Program.cs`.

### Reproduction (Earth)

Generate the files in a staging directory, then review them before copying
`provinces.geojson` to `packs/earth-old/bodies/earth/`, and `ownership.json` and `countries/` to `packs/earth-old/`:

```sh
dotnet run --project tools/SimEngine.WorldGen -- --all world-staging
```

The generator uses the first
province by `adm1_code` as the capital. It does not generate the marine dataset.

### Reproduction (Germany)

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
foreach ($feature in $out) { $feature.properties.province_id = $i++ }
[ordered]@{ type='FeatureCollection'; features=$out } |
  ConvertTo-Json -Depth 100 -Compress |
  Set-Content -LiteralPath provinces.geojson -NoNewline
```

To extract geometry only with GDAL (this does **not** assign the required `province_id`):

```bash
ogr2ogr -f GeoJSON germany_geometry.geojson admin1.geojson -where "admin='Germany'"
```
