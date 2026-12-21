# Divide (Experimental) — M4: thermal ocean retained

The [coupled current experiment](../../docs/planetary-climate-plan.md#coupled-ocean-decision)
missed the Earth performance budget. Playable Divide still uses local ocean
heat storage and evaporation. Select open water (80) or the mixed coast (81)
to inspect the thermal ocean. Wind arrows show air movement, not currents.

**M4 visual check:** the [Windows game](thermal-ocean.jpg) and
[editor preview](thermal-ocean-preview.jpg) both label currents unavailable
at cell 80. For Divide 2.0.0, seed 42, January 31, 2024, both showed 13.1 C
mean air, 2.9 mm precipitation and east/north wind of −0.5/+1.4 m/s.

`divide` 2.0.0 is an opt-in **game scenario**, not a map preview. The country
DIV owns its single capital state, Crosslands (1,200,000 residents). The
independent land mask also contains an island without a state. The 24 by 12
grid wraps at the dateline. There are no monthly normals or painted winds.

## Play

1. Build the [Stride client](../../src/SimEngine.Game.Ui.Stride/README.md).
   In the build output beside the executable, add `"divide"` to the array
   in `Worlds/mods/enabled.json`. For a clean installation with no other mods,
   copy [enabled.json](enabled.json) there. The build already copies the
   [exported pack](../../src/SimEngine.Game/data/mods/divide). Do not edit
   the shipped enable list. Start the built executable without `--editor`.
2. Choose **Single player**, cycle the world to **Divide (Experimental)**,
   keep **2023-12-31**, enter seed **42** and open the lobby. Press Right,
   Enter to claim DIV, then S. Space pauses/resumes; Up/Down change speed.
   Speed 5 is uncapped. Use speed 4 to stop on a specific day.
3. W toggles the climate grid. Blue is ocean, green lowland, tan highland,
   gold a crossing. Mixed cells blend land and ocean. Click anywhere on
   the globe; the inspector separates the cell's settled daily values from
   the area-weighted state mean. Select **Air temperature**, **Surface temp** or **Wind + precip**
   and press F to focus successive report cells; click the center to inspect.
   The air overlay samples the hour; compare daily air and closing surface
   values in the inspector to the editor. Stations show the heat account;
   coasts distinguish land from water. Missing normals are not zero.
4. Pause on January 31, press F5 as host, then continue to July 31. Esc
   returns to the menu. Choose **Load game**, select the saved filename,
   load into the lobby, reclaim DIV and repeat. Saves use the ordinary
   server `saves/` directory. Changes to the compiled content require a new game.

## Locator

```text
                 west coast    range     plateau      east coast
37.5 N   ~80~       81   82   83 | 84   85   86   87   88   ~89~   ~90~
22.5 N   ~104~     105  106  107 |108  109  110  111  112  ~113~   114
                                                                island
```

| Cell | Center (longitude, latitude) | Check |
| ---: | --- | --- |
| 80 | -67.5, 37.5 | Open ocean |
| 81 | -52.5, 37.5 | Mixed coast, 65.0% land |
| 83 / 84 | -22.5 / -7.5, 37.5 | West/east of the 3,200 m crest, 60% blocked |
| 85 | 7.5, 37.5 | Plateau, 1,800 m; no crossing to 86 |
| 87 | 37.5, 37.5 | Lowland at the same latitude |
| 114 | 82.5, 22.5 | Unassigned island, 36.1% land; no state exposure |

### M3 wind and water checks

Use the same seed and dates as above. In **Preview → Wind + precipitation**
the editor draws gold arrows; **Wind + precip** in the game draws white ones.
Arrows point downwind; calm cells have no arrow. Inspect cells 83 and 84 for
the signed east/north components (m/s), surface pressure (hPa), snowpack and
soil water. The crossing shows direction, blocking and the daily fraction
transmitted across the shared area. Uplift is included in precipitation.
Land and sea P/E denote precipitation and evaporation in mm per whole cell.

The automated check saves, reopens and exports Divide 2.0.0. It compares the
editor preview with the game after a January 31 save/load and continuation to
July 31, 2024 (seed 42). All 288 cells and the crossing reports matched on
both dates.

Windows Stride, Divide 2.0.0, seed 42, start 2023-12-31. The game and editor
showed the same settled values at cell 83. After loading the January save,
all eight July weather and crossing lines matched the uninterrupted run.
The game screenshots use the same camera after reload; compare the daily
readings, not the hour at which the game was paused.

| Settled date | Game | Editor | East / north (m/s) | Pressure (hPa) | Flow after 60% blocking |
| --- | --- | --- | ---: | ---: | --- |
| 2024-01-31 | [Globe](january-wind.jpg) | [Preview](january-wind-preview.jpg) | −0.6 / −0.3 | 1024.5 | 84 → 83, 0.3% |
| 2024-07-31 | [Globe](july-wind.jpg) | [Preview](july-wind-preview.jpg) | +1.4 / −0.1 | 997.6 | 83 → 84, 0.6% |

Both days had zero uplift at this crossing. The views show reversal of
flow; the controlled moist-ridge tests check reversal of uplift.

The 2024 probe recorded zero atmospheric and land residuals in all 72
cell-months for 80, 81, 84, 85, 87 and 114. For example, July cell 81 had
99.9 mm opening land storage + 57.2 mm precipitation − 45.5 mm evaporation
− 0 mm runoff = 111.6 mm closing storage. The marine reservoir separately
received 30.9 mm and supplied 43.7 mm. Sea exchanges do not drive currents.

### M2 visual record (historical)

Divide 2.0.0, Linux/Vulkan Stride, seed 42, starting December 31, 2023.
Compare [January air](january-air.jpg) and [surface](january-surface.jpg)
with [July air](july-air.jpg) and [surface](july-surface.jpg) after loading
the January 31 save. The table uses **monthly means** from the probe, not
the end-of-month readings in the screenshots.

The [editor surface preview](heat-preview.jpg), game and probe agreed for
July 31 at all four locations. Cell 85 closed January 31 at -7.4 °C air /
-7.3 °C ground and July 31 at 27.2 °C air / 22.6 °C ground. The replay test
compares all 288 cells, not just the seven stations.

| Cell | January air / surface °C | July air / surface °C | Surface swing °C |
| --- | ---: | ---: | ---: |
| 80 open ocean | 16.1 / 14.9 | 21.0 / 17.9 | 3.0 |
| 81 mixed coast | 12.0 / 9.4 | 32.0 / 25.0 | 15.7 |
| 85 plateau | -3.1 / -3.5 | 26.5 / 22.7 | 26.2 |
| 87 lowland | 6.6 / 3.1 | 38.4 / 32.3 | 29.2 |

All four cells are at 37.5° N. The plateau's air was 9.7 °C cooler in January
and 11.9 °C cooler in July than the lowland's. Water warmed more slowly.
The run starts without spin-up and is an experiment, not a climatology.

### M1 visual record (historical)

Linux/Vulkan Stride, pack 1.0.0, seed 42. [Editor ranges](ridges.jpg)
and [July preview](editor.jpg) used the reopened project. Exporting from
the editor produced the same files as the headless build. All seven July
report cells agreed with the game and the standalone probe for daily mean
air temperature, precipitation and closing soil. [Island inspection](island.jpg)
shows a cell reading without a fabricated state.

| Cell 85 | Daily mean | Precipitation | Closing soil |
| --- | ---: | ---: | ---: |
| [2024-01-31, saved](january.jpg) | 10.0 °C | 3.9 mm | 109.8 mm |
| [2024-07-31, uninterrupted](july.jpg) | 26.8 °C | 0.0 mm | 0.0 mm |
| [2024-07-31, reloaded from January](replay.jpg) | 26.8 °C | 0.0 mm | 0.0 mm |

Screenshots compare the same settled day and camera, not the same hour.
The automated replay compares every cell, including non-reporting cells.

## Edit and reproduce

From the repository root, pass `--editor examples/divide/divide.world.json`
to Stride. For a new physics-only grid, use the `planetary` CLI command below
and open its project. **World → New globe** uses predefined weather instead.
**Land** toggles between mask + state and unassigned
mask only. **Ocean** cuts both land and states. **States** clips to physical
land without changing it. **Climate** paints elevation or a selected land
material; an asterisk marks a manual value. The reset brush removes these
overrides. Open ocean keeps its water material. **Weather** sets an absolute
crest and blocking percentage. Set the brush, click an open line, inspect
the highlighted links, then **Apply**. Applying 0 m / 0% restores generated
relief. **Mark report cells** toggles stations. **Preview** uses the game
solver: seed 42 and 31 or 213 days after start for January 31 or July 31.
Switch **Air / Surface** and hover over the same cells. **Climate → Planet
settings** edits the solar cycle. **Land heat** edits the selected material
everywhere it is used; **Ocean heat** edits the single mixed layer. In
**Effects**, choose a local field, edit **Heat at capacity**, and paint deposits.

The project stores the physical polygon independently from state polygons,
surface overrides separately from base cells, and manual crossings separately
from generated links. Relief of at least 500 m generates a crest at the higher
cell's elevation, with blocking `min(70, difference / 40)` percent. The ascent
from either side is `max(0, crest - source elevation)`. Explicit crossings win.
The export includes the physical mask for local rendering, cell land fractions
in millionths, materials, and resolved links. Profile v2 selects physics only.
Use `normals: []` with `normal: null` on every cell, or supply complete
twelve-month references on all cells. V1 still requires normals and relative lift.

```sh
editor=tools/SimEngine.WorldEditor
dotnet run --project "$editor" -- planetary my-world 6371 24 my-world.world.json
dotnet run --project "$editor" -- divide regenerated.world.json
dotnet run --project "$editor" -- export examples/divide/divide.world.json exports
diff -r src/SimEngine.Game/data/mods/divide exports/divide
```

Use a fresh export directory. To add a material, import a JSON array in
**Climate** or supply `materials.json` at the root of an active pack targeting
the scenario. IDs must be unique across the profile and active packs. Example:

```json
[
  { "id": "mod.forest", "labelKey": "material.forest", "albedo": 0.25,
    "heatCapacityJm2K": 2500000, "evaporationFactor": 0.3, "windDrag": 0.85,
    "soilCapacityMm": 200, "rootAccessFactor": 0.5 }
]
```

## Thermal model and editing units

V2 profiles opt into the new solver with `"planet": {}`. Omitting `planet`
keeps the M1 approximation and save format. Planetary heat saves use payload
version 4, the scenario epoch and profile fingerprint. Version 3 saves lack
wind momentum and are rejected. End-of-day velocity, heat stores and the
settled station budgets are restored, not reinitialized. The changed pack
hash intentionally prevents loading a 1.0.0 save against 2.0.0.

The Earth-like default is a 24-hour day, Gregorian 365/366-day year, 23.44°
tilt, 1,361 W/m², 1,013.25 hPa, prograde rotation and 0.40 bulk greenhouse
retention. Radius follows the world geometry. Example custom cycle:

```json
{ "planet": { "dayHours": 30, "yearDays": 400, "axialTilt": 32, "direction": -1 } }
```

The custom season starts at the equinox and repeats after 12,000 elapsed
hours, or 500 UTC days. Rotation reverses the pressure proxy's turning, not
the clock. Local solar time repeats after 30 hours; sampling the hour never
steps the simulation. A settlement always integrates **86,400 seconds**.
The approximation supports days of 12–48 hours and years of 30–5,000 days.

Each material can have `effects`; a `decayingField` can have
`effectsAtCapacity` with the same channels, alongside its usual `atCapacity`.
Use `atCapacity: {}` for a purely thermal field. Example:

```json
{
  "effectsAtCapacity": {
    "albedoAdd": -0.15, "heatCapacityMultiplier": 1.2,
    "solarTransmission": 0.7, "evaporationMultiplier": 0.4,
    "heatFluxWm2": 25, "airHeatFluxWm2": -3
  }
}
```

At the current strength and weight, sum additive terms and deviations from
one, then bound each channel once. Surface and air heat are signed W/m².
Capacity multipliers are 0.5–2; thermal materials require at least 2 MJ/m²/K.
Changing capacity does not rewrite stored energy. Transmission attenuates
sunlight only. On expiry the base material returns; prior fluxes remain settled.

The solver integrates daily mean sunlight by latitude, including polar day
and night. Of the incident flux, 18% is scattered, 18% heats air and the
remaining 64% reaches the surface before albedo. Snow and cold water change
reflectance, not the ground material. Outgoing longwave uses
`(1 - greenhouse) × σT⁴` in kelvin, split 55% air / 45% surface.
For land the emitting temperature is referenced to sea level at 6.5 K/km;
the air column uses land-fraction-weighted altitude. The hydrostatic pressure
drop uses an 8.4 km scale height and is excluded from pressure gradients.
Initial heat uses twelve solar phases, not historical normals.

Land, water and air hold energy relative to freezing. The default ocean
capacity is 205 MJ/m²/K (50 m × 4.1 MJ/m³/K), with no horizontal currents.
Air capacity scales with pressure. An implicit 18 W/m²/K exchange transfers
equal and opposite energy between the tiles and their common air column.
Condensation returns 2.5 MJ/mm to air; evaporation costs the surface the same.
Freezing returns 0.334 MJ/mm; melt draws from available land heat. Existing
temperature modifiers are approximated as 3.5 W/m² per kelvin of air forcing.
The budget checks `closing − opening = 86400 × (absorbed − outgoing +
external surface + external air) + transport + condensation + freezing − evaporation − melt`
in J/m². Internal exchange cancels. This is a column heat account, **not**
a closed water cycle. Wind now responds to pressure, rotation and material drag.
Wind moves vapour and exchanges sensible heat across neighbouring cells.
Station transport is positive for net incoming heat. Cold-water
reflectance is not a dynamic sea-ice model.

## Optional editor spin-up

In **Preview**, set a nonzero seed and **Max spin-up cycles** (2–100). Choose
**Run spin-up**. **Days after start** applies to the preview *after* warm-up.
Only a converged result offers **Export warmed**. **Validate and export**
still produces a normal cold start. Use a new output directory for each pack.

```powershell
dotnet run -c Release --project tools\SimEngine.WorldEditor -- spin-up examples\divide\divide.world.json divide 42 12
```

Append an output directory to export. The command exits 1 at the cycle limit
without creating a pack. Only layer-free planetary profiles without queued
inputs are supported. The editor repeats the forcing window ending at the
scenario epoch, carrying weather, water remainders and random streams forward.
Earth uses the preceding calendar year; other planets use the shortest whole
number of solar years ending on a UTC day boundary. Compare successive
per-cell cycle means, then average absolute differences by area: stored heat
≤25 MJ/m², soil plus snow ≤5 mm and wind vector change ≤0.25 m/s. These
are stability tolerances, not accuracy guarantees.

With M5 pressure adjustment and turbulent heat exchange, Divide seed 42 settled
after eight 365-day cycles: 16.6608 MJ/m², 0.2476 mm, 0.0204 m/s. Start a warmed pack with
**the exported seed and date** (here 42 and 2023-12-31). Mismatches are
rejected. A fresh campaign reads the embedded
solver snapshot once; loading a saved campaign uses its own state. The
checked-in Divide pack remains cold.

## Reproducing the measurements

Run the console in Release. The default probe uses the shipped Earth; set
`WeatherProbe__Profile` to an exported environment file to test another grid.
`WeatherProbe__Cells` optionally selects 1–16 IDs. `WeatherCell` reports
monthly means/totals and the final day's temperature, precipitation and soil;
`WeatherYear` reports 2024 totals, mean air temperature and elapsed seconds.
`PhysicsHeat` reports monthly surface temperature and fluxes, the final
surface reading, and the largest absolute daily energy residual for each cell.

```sh
console=src/SimEngine.Game.Ui.Console
dotnet run -c Release --project "$console" -- --weather-calibration
WeatherProbe__Profile=src/SimEngine.Game/data/mods/divide/scenarios/divide/environment.json \
  dotnet run -c Release --project "$console" -- --weather-probe
python tools/world_climate.py /path/to/noaa-cache --planetary /tmp/earth-v2.json
WeatherProbe__Profile=/tmp/earth-v2.json \
  dotnet run -c Release --project "$console" -- --weather-calibration
```

The [NOAA builder dependencies](../../src/SimEngine.Game/data/README.md#earth-climate)
are only needed for the third command. `--planetary` writes a separate
18,048-cell profile, dissolving clipped land before computing exposure,
retaining NOAA heights and using generic materials instead of the historical
classifier. Optional `--overrides crossings.json` supplies an independent
array of `{ "a": 115003, "b": 115004, "crestM": 2100, "liftMetres": 0,
"blockPercent": 50 }` records. Keep this file when regenerating.

For `--weather-calibration` set `WeatherProbe__Seed` to repeat with a different
seed (default 42). `ClimateWind` reports the highest daily mean wind and
the number of cell-days at or above 50 m/s. See the [M5 results](../../docs/planetary-climate-plan.md#m5-readiness-results).

### Headless daily traces

Both commands accept `WeatherProbe__Seed` and `WeatherProbe__Start` (the
simulation epoch, default `2023-12-31`). An earlier start extends warm-up;
it also advances random streams. The monthly probe still reports 2024 and
calibration still measures 2025–2034. For a warmed pack match its epoch and seed.

To replace monthly summaries with a daily trace, set **both** inclusive
dates on `--weather-probe`. The solver runs every day from the epoch but
only logs the selected window. `DailyFrom` must be later than `Start`.
Example from the repository root after exporting the physical Earth profile:

```powershell
$env:WeatherProbe__Profile = (Resolve-Path "$env:TEMP\earth-v2.json").Path
$env:WeatherProbe__Seed = '43'
$env:WeatherProbe__Cells = '193084,131045'
$env:WeatherProbe__DailyFrom = '2025-10-27'
$env:WeatherProbe__DailyThrough = '2025-10-27'
dotnet run -c Release --project src\SimEngine.Game.Ui.Console -- --weather-probe
Remove-Item Env:WeatherProbe__DailyFrom, Env:WeatherProbe__DailyThrough
```

The same variables work on the Aspire `weather-probe` resource; set them
before starting an isolated AppHost and use an absolute profile path.
`WeatherProbeRun` identifies world, seed, epoch and reporting window. Join
daily structured logs on `CellId`, `Date` and `Seed` within one run:

- `DailyWeather` per enabled `Model` (use `physics` with the budgets).
- `DailyMoisture` for physics: atmospheric depths, signed mixing, pressure
  and wind. Uplift is already in precipitation.
- `DailyHeat` and `DailyWater` for planetary physics: heat stores, radiation,
  sensible exchange, heat transport, latent energy and land/marine water.
  Divide J/m² by 86,400 for daily mean W/m². Surface–air exchange is internal;
  do not add it to net column energy. Runoff is in `DailyWeather`.

Expect four rows per cell-day for physical Earth without extra diagnostics,
three for an [opt-in v1 comparison](../../docs/world-weather-model.md#scenario-simulation-settings)
and one for shipped baseline Earth. Check counts before summing: large traces are better captured from
the standalone console than a bounded telemetry buffer. Daily options are
rejected during calibration; no tracing is enabled in normal campaigns.

For planetary profiles set `WeatherProbe__GlobalHeat=true` with a daily
window to add one `DailyGlobe` per date. It uses **all** cells, not just the
selected IDs. Compare incident sunlight to irradiance / 4, not to absorbed
sunlight. Hemisphere means use cell centres, splitting equator cells evenly.
Global storage change in W/m² equals absorbed minus outgoing plus external,
latent and transport (divide transport J/m² by 86,400). `NorthImportW` and
`SouthImportW` sum the sensible atmospheric heat imported into cells centred
at or beyond 60° in each hemisphere. Positive is poleward. These are watts,
not W/m²; internal transfers cancel. This scan is for diagnosis, not timing.

`GlobalHeat` also emits `DailyPolarHeat` per date for each nonempty cap
(`north` or `south`). These are area-weighted **W/m²** over the same cells.
`SurfaceReflected` is sunlight reflected by the surface, excluding losses
before light reaches it. `Outgoing` is thermal radiation to space.
`Storage = Absorbed - Outgoing + SensibleImport + Latent + External`;
reflection has already been deducted from absorption. Negative storage means
the column released energy. See the [winter comparison](../../docs/planetary-climate-plan.md#m5-winter-heat-budget).

### Coupled sea-ice experiment

Set `WeatherProbe__SeaIce=true` for `--weather-probe` or `--weather-calibration`
to run [coupled ice](../../docs/planetary-climate-plan.md#m5-coupled-sea-ice)
from the scenario start. Use a cold-start, layer-free planetary export with
an unmodified ocean material, not a warmed pack, v1 Earth or the current
experiment. No profile setting or game default changes. For matched comparisons
repeat with `false` (slab), `true` (full cover wherever ice exists) or
`partial` (evolving ice area), keeping all other inputs fixed. The three
solvers require their own saves. For example, in a fresh PowerShell session:

```powershell
$env:WeatherProbe__Profile = (Resolve-Path "$env:TEMP\earth-v2.json").Path
$env:WeatherProbe__Seed = '42'
$env:WeatherProbe__SeaIce = 'partial'
dotnet run -c Release --project src\SimEngine.Game.Ui.Console -- --weather-calibration
```

In a daily window `DailyIce` adds one record per marine or mixed cell.
`WaterC` is the liquid reference temperature. `IceC` is absent without ice.
`CoverPercent` is the closing percentage of the **marine** area, not the
whole cell. `FloeThicknessM` measures ice where present. `ThicknessM` is
the marine-area mean (`CoverPercent / 100 × FloeThicknessM`). Like mass,
cold content and the signed ice correction it is not diluted by the land
fraction. The correction is already in the
column heat stores; do not add it to the daily latent flux. `DailyHeat`
reports the exposed surface, including ice. Use `GlobalHeat=true` for the
polar transport comparison, then clear it and both daily dates before timing.

### Directional heat and moving pressure

Use the same cold planetary export, `WeatherProbe__SeaIce=partial`, seed
and dates for all three comparisons. Set `WeatherProbe__AirFlow` to
`control` (default), `directional` (wind-dependent sensible exchange),
or `moving` (directional plus an advected pressure anomaly). Both new modes
are headless experiments, not game settings. They have distinct save identities.
For a Release calibration in a fresh PowerShell session:

```powershell
$env:WeatherProbe__Profile = (Resolve-Path "$env:TEMP\earth-v2.json").Path
$env:WeatherProbe__SeaIce = 'partial'
$env:WeatherProbe__Seed = '42'
foreach ($mode in 'control', 'directional', 'moving') {
    $env:WeatherProbe__AirFlow = $mode
    dotnet run -c Release --project src\SimEngine.Game.Ui.Console -- --weather-calibration
}
```

For the [winter flow comparison](../../docs/planetary-climate-plan.md#m5-directional-heat-and-moving-pressure),
use the daily probe with `GlobalHeat=true`, `DailyFrom=2024-11-30`,
`DailyThrough=2034-11-30` and `Cells` set to
`114001,115001,114146,115146,114172,115172,114180,115180,179000,178000,179045,178045,179090,178090,179135,178135`.
Pairs are poleward cell first. The first day supplies opening temperatures.
`DailyHeat` transport is the net over **all** neighbours, not the individual face.

### Spherical boundary comparison

Use the same partial-ice calibration settings, but compare `WeatherProbe__AirFlow=control`
with `WeatherProbe__AirFlow=faces`. The latter uses the spherical length of
each shared boundary to calculate the area swept by the daily wind. It does
not enable directional heat, pressure memory or shorter timesteps. The test
requires adjacent, distinct latitude/longitude grid cells. Its saves are
separate from the control. See the [geometry results](../../docs/planetary-climate-plan.md#m5-spherical-boundary-comparison).

### Four-hour atmospheric transport

With `WeatherProbe__SeaIce=partial`, compare `WeatherProbe__AirFlow=faces`
against `WeatherProbe__AirFlow=four-hour` on the same cold planetary profile.
The latter runs six four-hour wind and pressure updates **inside** each UTC
day. Each interval can take multiple conservative transport passes. It does
not change the game clock, publish six campaign snapshots, or repeat daily
sunlight, evaporation, precipitation and ice settlement. Pressure is the
last interval's diagnosis; wind is total displacement divided by one day.

```powershell
$env:WeatherProbe__Profile = (Resolve-Path "$env:TEMP\earth-v2.json").Path
$env:WeatherProbe__SeaIce = 'partial'
$env:WeatherProbe__AirFlow = 'four-hour'
$env:WeatherProbe__Seed = '42'
$env:WeatherProbe__Cells = '100080,180090,193084,131045,137038'
$env:WeatherProbe__DailyFrom = '2025-01-01'
$env:WeatherProbe__DailyThrough = '2025-01-31'
$env:WeatherProbe__GlobalHeat = 'true'
dotnet run -c Release --project src\SimEngine.Game.Ui.Console -- --weather-probe
```

`DailyTransport` reports the total passes for each day. A pass count above
six means at least one interval required subdivision. Clear both dates and
`GlobalHeat` before `--weather-calibration`. The [four-hour experiment](../../docs/planetary-climate-plan.md#m5-four-hour-transport)
requires its own saves and remains opt-in.

### Transport saturation

Repeat the four-hour commands with `WeatherProbe__AirFlow=saturation` and
partial ice. This headless variant uses the transported local air temperature
for saturation and holds excess water out of the next donor field. It returns
the vapour common to donor (after ridge lift) and receiver with the existing
compensating air mass, so only the moist excess travels downwind. It does
not repeat the daily rain roll or release latent heat during transport. It
needs its own cold start and saves. Compare `faces`, `four-hour`, `saturation`
in that order, with neither moving pressure nor directional heat enabled.

With a daily window, both subdaily modes emit six `IntervalMoisture` rows
per selected cell-day. `opening_c` is yesterday's air (the old daily
saturation input); `air_c`, `capacity_mm` and `available_mm` are interval
closes **before** the next pass or daily settlement. Ridge and saturation
holds are cumulative, excluded from available vapour and included in the
daily water accounting; don't sum them over intervals. `above_h` samples
mobile donors at pass start weighted by 4 h / passes. `excess_export_mm`
is gross advective excess after ridge removal, not net mixing, diffusion
or a count of unique parcels. `convergence_permille` accumulates across
intervals. Compare the final value with `DailyRainRoll` and `DailyMoisture`.
Clear `DailyFrom`, `DailyThrough` and `GlobalHeat` before timing. Calibration
also reports each cap's MAE and `ClimateRain` January/July precipitation
and normals for the regional Earth controls outside the timed loop.

### M5 moisture and climate diagnostics

Use the [physical Earth export](../../docs/planetary-climate-plan.md#m5-signed-bias-and-moist-ascent)
in a fresh shell, without a daily window. Run the control and then replace
`saturation` with `moist-ascent`. Repeat with seed 43.

```powershell
$env:WeatherProbe__Profile = (Resolve-Path "$env:TEMP\earth-v2.json").Path
$env:WeatherProbe__SeaIce = 'partial'
$env:WeatherProbe__AirFlow = 'saturation'
$env:WeatherProbe__Seed = '42'
$env:WeatherProbe__GlobalHeat = 'true'
dotnet run -c Release --project src\SimEngine.Game.Ui.Console -- --weather-calibration
```

`GlobalHeat=true` in calibration requires four-hour transport and normals.
It collects detailed budgets instead of reporting settlement cost. Turn it
off for timing. The experimental `moist-ascent` solver uses separate saves:
climb dry until saturated, then cool at 6.5 K/km rather than 9.8 K/km and
reserve the full condensate on the windward side instead of half the
dry-ascent excess. Blocked water stays local; no lateral deflection is modelled.

- `ClimateSkill` uses area-weighted cell-month climatologies. Bias is model
  minus normal. Precipitation correlation pools the monthly fields, not annual
  totals. Polar groups use majority land (high at >=1,500 m), otherwise mean
  monthly marine ice coverage >=50% or open water. High land is not an ice mask.
- `ClimateBudget` reports area/day means. CRH is closing column depth divided
  by the capacity used at settlement, not the pre-rain roll. `ClimateZone`
  reports last-interval reduced pressure, daily wind and P-E, and implied
  northward PW at the northern edge. Integrate absorbed minus outgoing minus
  the global mean imbalance from the south pole. This is an equilibrium proxy,
  not a measured atmospheric flux or a storage-corrected circulation.
- `ClimateFlow` gives daily means by Earth control and calendar month. In
  `IntervalMoisture`, sum signed `low_mm`, `return_mm` and `mixing_mm` over
  intervals (positive imports). They split pressure mixing before volume and
  depth rounding. Don't add them to the daily budget again.

### Offline frozen-column comparison

To reproduce the [polar replay](../../docs/planetary-climate-plan.md#m5-seasonal-sunlight-and-polar-replay)
from a standalone console with the unmodified physical NOAA export, run:

```powershell
$env:WeatherProbe__Profile = (Resolve-Path "$env:TEMP\earth-v2.json").Path
$env:WeatherProbe__Seed = '42'
$env:WeatherProbe__Start = '2023-12-31'
$env:WeatherProbe__SeaIce = 'false'
$env:WeatherProbe__Cells = '100080,103051,106101,109025,112149,180090,183117,186102,189094'
$env:WeatherProbe__DailyFrom = '2024-12-31'
$env:WeatherProbe__DailyThrough = '2025-12-31'
dotnet run -c Release --project src\SimEngine.Game.Ui.Console -- --weather-probe |
    python tools\polar_replay.py $env:WeatherProbe__Profile
```

Use Python 3.9+ (standard library only for replay). The opening December 31
initializes the columns; the following calendar year is measured. Only
pure-ocean cells remaining in the partially frozen energy range are supported.
The tool rejects missing or duplicate days and checks its control against
the game before reporting alternative heat balances. Use a fresh shell for
calibration to avoid carrying over the probe window.

### M2 measurements (historical)

Linux x64, .NET 10 Release, seed 42, 2023-12-31 start, 2024 warm-up.
These are the same `AdvanceTo` measurements as M1 below. The final run
used no renderer or per-day diagnostics during timing.

| Mode | Median / p95 ms | Days/s | Allocated B/day | Peak MiB | Save B | Weather B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Earth v1 dual | 2.598 / 2.661 | 384 | 0 | 328.5 | 31,696,516 | 338,086 |
| Earth v1 physics | 2.055 / 2.179 | 483 | 0 | 349.8 | 16,304,094 | 173,090 |
| Earth M2 | 2.435 / 2.500 | 409 | 0 | 305.5 | 20,909,806 | 252,968 |
| Divide M2 | 0.035 / 0.176 | 13,115 | 0 | 72.5 | 342,186 | 9,533 |

The final Earth p95 was below the dual-mode control on this host. Separately,
the 2024 Divide probe recorded zero moisture residual in all 84 station-months.
The largest absolute daily heat residual at the seven stations was below
0.000002 J/m². Diagnostics are per station in a campaign; the editor and
standalone probe can collect them for every cell.

**Earth accuracy regressed.** Global 2025–2034 monthly mean absolute errors
were 12.41 °C and 84.73 mm/month, versus 4.89 °C and 64.45 mm/month in
v1 physics. Land errors were 15.54 °C / 81.97 mm; ocean errors were
10.37 °C / 86.54 mm. Absolute latitude bands 0–30°, 30–60°, 60–90° had
errors of 11.22 / 114.95, 10.15 / 58.51 and 23.81 / 39.42 respectively.
Cell 131045 averaged -54.0 °C in January (reference -19.4 °C);
137038 had no dry Julys. Local heat exchange does not yet redistribute
energy between latitudes, and moisture still uses the old transport proxy.
Keep this solver experimental. These results do not justify changing Earth.

### M1 measurements (historical, without `planet`)

Linux x64, .NET 10 Release, seed 42, 2023-12-31 start, 2024 warm-up.
Timed `AdvanceTo` one day at a time over 2025–2034, without logging,
moisture tracking or scoring inside the timer. Byte counts are for the
initial environment-only engine save and incremental weather wire payload
at the end of the run. Peak memory is the process high-water mark including
setup, scoring and serialization (both v1 modes share a process).

| Mode | Median / p95 ms | Days/s | Allocated B/day | Peak MiB | Save B | Weather B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Earth v1 dual | 2.673 / 2.952 | 369 | 0 | 327.8 | 31,696,516 | 338,086 |
| Earth v1 physics | 2.185 / 2.556 | 445 | 0 | 348.5 | 16,304,094 | 173,090 |
| Earth v2 physics | 2.214 / 2.327 | 449 | 0 | 284.4 | 16,305,801 | 173,989 |
| Divide v2 physics | 0.030 / 0.169 | 14,690 | 0 | 71.5 | 263,078 | 5,364 |

Area-weighted absolute errors of ten-year calendar-month means against
1981–2010, equally weighting months. Land includes mixed cells.

| Region | v1 air °C / precipitation mm | v2 air °C / precipitation mm |
| --- | ---: | ---: |
| Global | 4.89 / 64.45 | 4.77 / 68.52 |
| Land | 6.93 / 57.07 | 6.60 / 67.09 |
| Open ocean | 3.55 / 69.26 | 3.58 / 69.45 |
| 0–30° absolute latitude | 3.58 / 86.72 | 3.54 / 94.21 |
| 30–60° | 5.13 / 45.42 | 4.97 / 46.61 |
| 60–90° | 9.44 / 30.18 | 9.13 / 28.86 |

Both versions give +15.0 °C in January at 131045 and ten dry Julys out of
ten at 137038. V2 meets the timing target in this run but **misses all four
provisional climate targets**, with worse precipitation error. This is not a
calibration or a recommendation to switch Earth. The 2024 v1 control also
shows 0 mm offshore versus 195.8 mm near Mumbai in July, despite zero
monthly moisture residuals across the ten control stations.
