# Divide (Experimental) — M1

`divide` 1.0.0 is an opt-in **game scenario**, not a map preview. The country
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
   the area-weighted state mean. Select **Physics temp** or **Physics precip**
   and press F to focus successive report cells; click the center to inspect.
   The temperature overlay samples the hour; compare the **daily mean** in
   the inspector to the editor. A missing reference is not a zero reading.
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

### M1 visual record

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
to Stride. **World → New planetary** starts an ocean grid with generic land
and ocean materials. **Land** toggles between mask + state and unassigned
mask only. **Ocean** cuts both land and states. **States** clips to physical
land without changing it. **Climate** paints elevation or a selected land
material; an asterisk marks a manual value. The reset brush removes these
overrides. Open ocean keeps its water material. **Weather** sets an absolute
crest and blocking percentage. Set the brush, click an open line, inspect
the highlighted links, then **Apply**. Applying 0 m / 0% restores generated
relief. **Mark report cells** toggles stations. **Preview** uses the game
solver: seed 42 and 31 or 213 days after start for January 31 or July 31.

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

M1 reuses the daily physics-first approximation. Land fraction weights seasonal
heating and evaporation. Soil capacity, root access and evaporation are active;
albedo, thermal capacity and drag are validated inputs for later phases.
Elevation determines crossing ascent, not yet altitude cooling. No new wind
equations, heat budgets, material flux effects or ocean currents are implied.

## M1 measurements

Run the console in Release. The default probe uses the shipped Earth; set
`WeatherProbe__Profile` to an exported environment file to test another grid.
`WeatherProbe__Cells` optionally selects 1–16 IDs. `WeatherCell` reports
monthly means/totals and the final day's temperature, precipitation and soil;
`WeatherYear` reports 2024 totals, mean air temperature and elapsed seconds.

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
