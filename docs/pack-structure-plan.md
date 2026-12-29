# Pack structure plan

**Status:** steps 1 to 5 are built, and parts of [moddable weather](#moddable-weather). The rest of it and step 6 are planned. The [data guide](../src/SimEngine.Game/data/README.md) describes how it works today.

**A pack is a layer. A game is a stack of packs.** Scenarios and worlds
disappear as separate concepts. A pack can add to, change or disable anything
the packs below it define.

## Why change

| Today | Problem |
| --- | --- |
| Pack, scenario and world are three concepts | Hard to know what goes where, or what you select |
| Mods can edit events and labels, and add materials | Changing one country means copying the whole scenario |
| Code checks for `world_admin1` | Simulated weather cannot be offered by any other pack |
| `mods/enabled.json` applies to the whole installation | Two games cannot use different mods |
| Countries list provinces by generated number | Regenerating the map can silently move borders |

## What the player selects

1. **One playable pack**, such as Earth Old. Its dependencies load by themselves.
2. **Any add-ons** that fit it, in order.
3. **Options:** start date, seed and weather.

`core` is always the bottom layer and is never shown.

```text
core → dependencies → playable pack → add-ons in chosen order → host's options
```

The last layer wins. Every installed pack is found without enabling it first.
A broken pack is listed with its error and cannot be selected; it must not stop
the menu from opening.

## Layout

```text
packs/earth-old/
  pack.json               the only required file
  universe.json           which bodies exist, and the travel lanes between them
  bodies/earth/body.json
  bodies/earth/provinces.geojson
  bodies/earth/climate/cells.json                 weather grid, for both kinds of weather
  bodies/earth/climate/regional/normals.json      averages for twelve parts of the year
  bodies/earth/climate/regional/layers.json       hurricanes, monsoons, ice ages: where, when, what force
  bodies/earth/climate/regional/climateZones.json  kinds of climate: temperature, rain, colour
  bodies/earth/climate/simulated/simulation.json  values of the simulated weather
  bodies/moon/body.json
  bodies/mars/body.json
  countries/ARG.json      one file per country
  ownership.json          province → country
  rules.json              only what differs from core
  events/*.json
  localization/en/*.json
```

Built-in packs live in `packs/` and installed ones in `mods/`. The format is the same.

### pack.json

```json
{
  "id": "cold-war", "name": "Cold War", "version": "1.0.0",
  "requires": ["earth-old"], "playable": true, "clear": ["countries"]
}
```

| Field | Meaning |
| --- | --- |
| `requires` | Packs that load below this one |
| `playable` | Can be started. Default `false` |
| `targets` | Makes this an add-on, offered when **any** listed pack is in the stack. A mod for `earth-old` therefore also fits `cold-war` |
| `clear` | Drops everything inherited of a kind before this pack's own files load: `countries` (and all ownership), only `ownership`, or `universe` (and all bodies) |
| `disable` | Drops single records: `{ "countries": ["ARG"] }`. Its provinces become unowned. Bodies and lanes are removed in `universe.json` instead |
| `order` | Menu position |

### body.json

```json
{
  "name": "Mars", "radiusKm": 3390,
  "look": { "position": [-48, 0, -24], "low": "#642A20", "high": "#EC8F52", "polarCap": "#E7D5BE", "craters": 180, "seed": 4 }
}
```

- The folder name is the body ID.
- `provinces`, `physicalLand`, `populationGrid`, `ageProfiles`, `climate` and `marine` name
  files relative to the declaring `body.json`. The optional population
  overlay needs physical land. See the [current body fields](../src/SimEngine.Game/data/README.md#universe-and-bodies)
  and [modular map layers](../src/SimEngine.Game/data/README.md#road-river-and-settlement-files).
- `"simulatedWeather": true` replaces the `world_admin1` checks. Its values are in
  `climate/simulated/simulation.json`. The starting weather is `start.state` beside it.
- Province IDs belong to their body and need only be unique within it. The loader
  gives the engine one number per province: home keeps its own, and each other
  body gets its own range of a million.
- `gateway` is the home province where lanes arrive, or the lowest ID if left out. Bodies without a map leave it out.
- A body's climate covers only its own provinces.
- `look` is presentation only. Clients without 3D ignore it. Globe size follows `radiusKm`.
- A body without `provinces` gets one empty province, like the Moon today.

### universe.json

```json
{
  "home": "earth",
  "bodies": ["earth", "moon", "mars"],
  "lanes": {
    "earth-moon": { "from": "earth", "to": "moon", "distanceKm": 384400, "zones": 3 }
  }
}
```

Each name in `bodies` is a folder under `bodies/`, in this pack or one below it.
Only listed bodies exist in the game. `home` replaces the rule that a body must
be called `earth`.

A pack above can change the body list in two ways:

| To | Write | Result |
| --- | --- | --- |
| Set the whole list | `{ "bodies": ["earth"] }` | The Moon and Mars are gone |
| Add to it | `{ "addBodies": ["venus"] }` | Venus joins whatever is already there |

`addBodies` lets two mods each add a body. If both had to set the whole list, the
last one would remove the other's body.

Lanes have IDs so that a mod can change one, or remove it with `"earth-mars": null`. A lane to a body that is not in the
universe is left out, so removing Mars needs no change here. A lane to a body
that no pack defines is an error.

### Countries and ownership

```json
{ "name": "Argentina", "capital": 1271 }
```

```json
{ "1271": "ARG", "1272": "ARG" }
```

Ownership moves out of the country files. Giving a province to another country
is then one line, and two mods only clash if they move the same province. A
province set to `null` becomes unowned.

### rules.json

`core` must supply every rule except the start date. Others list only changes. The old
`defaults.json` was split up:

| Field | Goes to |
| --- | --- |
| `annualGrowthRateE6`, `monthlyProductionE2`, `initialTreasuryE2` | `core/rules.json`. A country may set its own `treasuryE2` |
| `startDate` | The playable pack's `rules.json`, required there |
| `standalone` | Test code |

## How layers combine

One loader handles all record types except events.

1. **New ID:** adds the record. All required fields must be present.
2. **Existing ID:** changes only the fields given. Nested objects merge, lists
   are replaced whole, and `null` removes an optional field.
3. **`disable`:** removes the record. An ID that no pack below ever defined is an error.
4. After the last layer, check the **result**: every capital exists and is owned
   by its country, every listed body has a `body.json`, `home` is listed, and
   every lane end and province owner is defined.

Errors name the pack, file and field. Unknown fields stay errors, so a misspelled
field is caught. A misspelled ID is caught because the "new" record is incomplete, and a
misspelled file or folder name in a pack is an error too.

Two kinds keep their own rules:

- **Events** keep `events`, `replace` and `disable`, without field merging.
- **Geometry** is replaced per body, never merged. A pack with a new map for an
  inherited body must clear countries and ownership.

## Existing content after the move

| Today | Becomes |
| --- | --- |
| `earth` + scenario `world_admin1` | `earth-old`, playable |
| `test-worlds` + `grid4` | `test-square`, tests only |
| `olympics` | Unchanged, still required by both |
| `mods/quiet-summer` | Add-on with `targets: ["olympics"]` |
| `mods/divide` | `divide`, playable |
| Fixtures `germany`, `climate`, `valleys` | One small test pack each |
| World editor project with several scenarios | One shared map pack, plus one playable pack per scenario |

Several start dates on one map means several small packs. That is the price of
dropping scenarios.

## Steps

Each step ends with a working game and passing tests.

### 1. Bodies as data

Replace `space.json` with `universe.json` and `bodies/<id>/body.json`, still inside
today's world folder. Stride creates its globes, number keys and help text from
them. Remove the hardcoded Moon and Mars, and code that expects a body called `earth`.

`addBodies`, and changing bodies from another pack, wait for the layer loader.

**Done when** a test-only Venus loads and can be selected without a code change,
and Earth, Moon and Mars look as before.

### 2. The layer loader

Build and test the combining rules alone, without using them in the game yet.

**Done when** tests cover add, change, disable, clear, load order, two mods
editing one record, and each error above.

### 3. Switch to the new layout

Convert the packs, fixtures and importers ([WorldGen](../tools/SimEngine.WorldGen/Program.cs),
[world_climate.py](../tools/world_climate.py)), then the
[editor export](../tools/SimEngine.WorldEditor/PackExporter.cs). Replace the
`world_admin1` and `grid4` checks with body settings. Delete the old reader; do
not support two formats.

Also update the Git LFS path in `.gitattributes`, the copy rules in the project
files, [THIRD-PARTY.md](../THIRD-PARTY.md) and the data guide.

**Done when** the old and new Earth produce the same provinces, borders, owners,
capitals, populations and weather for the same seed. Capture the old results
before converting.

### 4. Choose add-ons per game

- A game is its playable pack (`WorldId`) plus an ordered add-on list, in
  [CreateGameRequest](../src/SimEngine.Contracts/CreateGameRequest.cs), listings, snapshots and saves.
  `enabled.json` is gone.
- **The player sets the order.** The menus list the add-ons that fit, and remember the
  last choice per game.
- The menus count what each add-on changes, such as "3 countries changed". They do not
  list values or warn about conflicts.
- Joining and loading name each missing pack or wrong version before comparing the
  content hash. Downloading packs from the host is not included.
- Saves keep a hash per kind of content (`content.map`, `content.events` and so on) for step 6.

**Done when** one server runs two Earth games at once, one with `quiet-summer`
and one without, and both can be saved and loaded.

### 5. Province IDs that never change

- A province ID is a number that belongs to the province, not its place in a list. Text keys were
  considered; numbers were chosen. Earth uses the numbers in Natural Earth's `adm1_code`
  (`ABW-5150` is 5150), and 90001 to 90040 for the 40 without one.
- The engine uses the same numbers, so saves can match old and new maps in step 6.
- Read province IDs from the map's GeoJSON features during discovery. Build geometry
  and adjacency only at load time. Provinces start at zero unless the pack
  seeds them from an assigned grid with `ageProfiles`.
- Two packs that do not build on each other cannot add the same ID. That is a load error naming both.
  The editor refuses a project that uses an ID twice.
- Removing a province also removes its owner and climate links. A province that the
  climate does not mention gets the weather of the nearest land.

**Done when** adding a province to the map leaves every other province with its
owner, capital and climate.

### 6. Change packs in a saved game

When a save is loaded with other add-ons or versions, compare the content of then and now.
Mod authors do not have to label anything.

| What changed | When loading |
| --- | --- |
| Labels, looks, sea borders | Allowed. Players may also differ in these |
| Events | Allowed. An open decision or planned follow-up of a removed event is dropped, after asking |
| Countries, ownership, rules | Allowed, but has no effect: they were copied into the save at the start. The menu says so |
| Values in `simulation.json` | Allowed. The saved weather goes on and adjusts by itself |
| Weather grid, ground materials, terrain | Allowed. The weather starts again from the new climate on the saved date. Countries, money and people stay |
| Bodies, lanes | Allowed. A body with units on it cannot be removed |
| Map | Allowed. Provinces are matched by the IDs of step 5, which is why that comes first |

For a new map: a province that is in both keeps its owner and people. A new one starts
unowned with zero population. A removed one disappears. A country that
loses its capital gets another of its provinces, and one without provinces is removed. The menu
counts all of this before the player continues.

- Changing add-ons happens when loading, not while a game runs. All players join with the new list.
- The old save file is not touched until the player saves again.

**Done when** a weather mod and a map with one province added can each be put into a
running Earth campaign, and everything else in it is unchanged.

## Moddable weather

The layers of the simulated weather stay in C#. Everything that describes a planet
comes from the pack, in `bodies/<body>/climate/simulated/`. No mods with code.

1. **Values** (built): `simulation.json` with tilt, sunlight, CO2, currents, hurricanes and quakes.
   Merged field by field, so a weather mod is one small file.
2. **Layers:**
   - Built for regional weather: `regional/layers.json` with hurricanes, monsoons, ice ages, CO2 and deposits such as ash. No longer in C#.
   - Waiting: CO2, ash and ice ages also act on the simulated weather. Its own monsoons and storms stay as they are.
3. **The planet itself:**
   - Built: terrain, lakes, mountain ranges, ice sheets, narrow straits, custom ground types, plate edges, volcanoes, quake zones,
     hurricane seas, lines where currents leave the coast, the sea where water sinks, and starting weather are files in `climate/simulated/`.
   - Built: gravity, length of day and orbit are in `simulation.json`, the radius and length of the year in `body.json`.
     Regional weather uses the length of the year too.
   - Not planned: planets that turn the other way, and other air pressure.
4. **Starting weather for modders**, either way:
   - Set start values in the editor: temperature, ice, snow and soil water. Quick, and the weather settles in the game.
   - Built: simulate some years with [StartWeather.cs](../tools/StartWeather.cs) and save the result as `start.state`. One file, whatever the date of the game.
5. **The world editor** (built): it makes planets with simulated weather, and Divide is one of them. It paints heights and the
   ground types above, draws mountains, and makes the starting weather. Such a planet has no averages, so it cannot have regional weather.
6. **Remove the engine in `Weather/Physics`** (built). Weather grids made for it (version 2) are refused with a message.

**Done when** a pack can describe another planet with its own terrain and starting
weather, without a change to the code, and Earth's weather is the same as before.

## Saves and multiplayer

- **Old saves stop working** in steps 1, 3, 4 and 5, because the content hash
  changes. No migration is planned while the game is in development.
- A save records the pack stack with versions, and loads only with the same stack until step 6.
- The hash covers all files that affect the simulation, in stack order. Labels,
  `look`, visual population grids and marine borders stay out. Demographic
  packs hash their assigned grid and age and rate profiles. Ground-unit
  packs hash their settlement and transport data. As `look` shares a file with `radiusKm`,
  hash the combined result without `look` instead of the raw `body.json`.

## Not included

- **Several bodies with full maps.** The layout allows it, but the engine has one
  radius, one province graph and one climate. Only `home` may have provinces at
  first; the loader says so clearly.
- Mods with code, a mod browser, or automatic downloads.
- Sea provinces. The [physical map plan](ocean-geometry-plan.md) uses a separate
  pilot pack for shorelines and lakes without assigning province IDs to water.
