# Regional climate simulation for Earth and fantasy worlds

**Status: [M1–M3 implemented, opt-in](../examples/divide/README.md); [M4 evaluated: retain the thermal ocean](#coupled-ocean-decision); [M5 in progress: no rollout](#m5-readiness-results).** Simulate how mountain ranges, continents and
oceans shape regional climate, not the weather in every valley. Author the
geography and materials; let the solver determine winds, currents and rain.
Earth and a fictional map run as separate scenarios using the same code.

**Development order:** measure the existing model (Phase 0), then build a
[playable fictional world](#4-playable-development-world) as the primary
fixture. Use it to isolate physical effects and inspect them in Stride from
the first milestone. Use Earth for comparison and calibration, not as the
first place to debug new equations. Wind and ocean circulation are experiments,
not prerequisites for playing the map.

## What the first release should demonstrate

1. Sketch a continent, a plateau and a mountain range in the editor. Export it,
   start a normal Stride game, play a country and inspect the globe with an
   Earth-like preset, no heightmap and no historical climate data.
2. Reverse moist flow across the range in a controlled experiment. The wet
   side changes without repainting a rain shadow. The plateau stays cooler
   than comparable lowlands even where there is no ridge.
3. Demonstrate thermal buffering with one ocean material. Test whether wind,
   rotation and coastlines generate useful circulation without current routes
   or a depth map. Currents are optional; the thermal ocean is required.
4. Inspect why a cell changed, save, reload and continue with identical results.
5. Run one daily settlement within a measured game-speed budget. No campaign
   startup should have to simulate centuries of climate.

**Outside this release:** terraforming, simultaneous planetary grids, changing
shorelines, local slopes and valleys, detailed bathymetry, river routing,
groundwater and dedicated lake or inland-sea systems. Do not require a 3D
atmosphere, deep ocean, resolved hurricane cores or an ENSO cycle.

## Starting point and compatibility

The [current model](world-weather-model.md) already has daily double buffers,
area-weighted vapour transfers, ridge crossings, soil, snow, seeded replay and
optional moisture diagnostics. Keep those invariants. The [environmental
layers](environmental-layers-spec.md) already separate completed gameplay inputs
from their delayed effects.

| Today | Proposed change |
| --- | --- |
| Earth runs climate baseline and physics-first side by side; baseline owns gameplay. | Evolve physics-first behind an opt-in profile version. Compare offline, not by adding a third live model. |
| `EnvironmentMap` supports a single displayed grid. | Keep one grid per scenario. Use the existing custom grid dimensions and neighbour links for fantasy maps. No changes to space maps or gateways. |
| Every cell requires twelve monthly normals, including in physics-first mode. | Make normals optional for the new solver. Missing reference values are unavailable, not zero. Keep normals for Earth evaluation only. |
| The Earth builder uses coarse NOAA elevations to derive crossings, then discards the heights. | Retain regional land elevation and preserve manual crossings. Natural Earth supplies land geometry, not elevation. |

Introduce a new profile version and a separate experimental scenario. Evolve
physics-first behind that version, sharing the existing daily scheduler,
topology, layer and exposure infrastructure. Run only the selected solver in
the experimental scenario; compare revisions in separate offline runs. Do not
rewrite the shipped Earth pack, change v1 defaults, reinterpret old saves or
alter their random draw order. The new solver must not read `HasGulf`,
`LouisianaCoast`, `Monsoon`, `AtlanticExposurePercent` or authored `Upwind`.
Keep legacy hurricane events in the legacy model only.

### Phase 1A: separate the physical map from gameplay and reference data

**Physical geography drives weather. Province intersections translate weather
into gameplay exposure. Historical observations measure the result.** Neither
province boundaries nor the presence of a reference dataset should change the
physical result for fixed geography, materials, forcing and seed.

| Input | Responsibility in the new profile | What must change |
| --- | --- | --- |
| Physical mask | Supplies land fraction, open-water connectivity and coastal thermal and evaporation weights. | [ClimateGrid](../tools/SimEngine.WorldEditor/ClimateGrid.cs) currently treats cells without province links as ocean. Compile the mask independently. In [physics](../src/SimEngine.Game/Weather/EarthWeather.Physics.cs), stop inferring water percentage from uncovered province area. |
| Province intersections | Weight cell observations for each province. Unmapped land still participates in heat, wind and water exchange. | Allow land cells without province links in [EnvironmentMap](../src/SimEngine.Game/Weather/EnvironmentProfile.cs). Keep the requirement that each gameplay province is covered or explicitly disabled. |
| Surface materials | Supply physical properties independently of reference temperatures and rain. | The [Earth builder](../tools/world_climate.py) currently assigns desert and forest from those same normals. Start the experimental export with generic land and open ocean. Add independent land-cover data or explicit material overrides later; record the source. |
| Historical normals | Optional reference for reports and offline evaluation, never initial conditions or solver inputs. | For the first new profile, accept either a complete reference grid or none. Reject partial or malformed series. Keep the legacy baseline's twelve-month requirement. |

For the first Earth export, derive a fixed physical mask once from the union of
land geometry, before assigning province IDs. For mixed cells, retain fractions
for local exchange; initially restrict current transport to adjacent open-ocean
cells. Inspect narrow waterways lost at this resolution before adding complexity.

**No-normal path, end to end:**

1. Let the editor create, paint, save, reopen and preview a physics-only map
   without generating placeholder monthly presets. Validate the profile in
   both `WorldProject` and the game loader. Reject selection of the baseline
   when the profile has no normals.
2. Remove unconditional month indexing from the new solver's construction,
   observations, `Inspect`, province lookups and `WeatherProbe`. Keep a
   simulated anomaly distinct from departure against an observed reference.
3. Carry explicit reference availability through `WeatherProjection` and
   `StationReading` without changing v1 interpretation. Console `weather`,
   province reports and Stride's `ClimateOverlay` must still show live weather
   without inventing a zero normal or hiding the entire overlay.
4. Run the same fixture with and without normals. In a test-only copy, split
   the province and leave one land cell unmapped. Compare physical fields per cell over a year
   and across save/load. Only reference diagnostics and exposure aggregation
   may differ. Also test a genuine 0 C / 0 mm normal to distinguish it from
   missing data.

## 1. Author regional geography

The minimum input is a land/water map. Default to sea-level land, a generic
land material, open ocean and Earth-like planetary settings. A modder can add
regional variation with a few brush strokes. Proposed **editor input**, not a
file accepted by the current loader:

```json
{
  "preset": "earthLike",
  "landMask": "continents.png",
  "planet": { "dayHours": 30, "yearDays": 400, "axialTilt": 32 },
  "ranges": [
    {
      "name": "Western Divide",
      "pathLonLatDeg": [[-30, 10], [-28, 25], [-35, 40]],
      "crestM": 2800,
      "blockPercent": 60
    }
  ]
}
```

| Layer | What the modder specifies | What the solver derives |
| --- | --- | --- |
| Land and water | Coastline or mask | Land fraction, connected water neighbours and blocked coast edges |
| Regional elevation | Broad areas painted in metres, e.g. a plateau | Altitude cooling and pressure correction |
| Mountain ranges | Lines or bands with effective crest height and blocking percentage | Directional uplift, wind attenuation and rain shadows |
| Surface materials | Presets or overrides for albedo, heat capacity, roughness, soil capacity and root access | Heat storage, drag, evaporation and runoff |
| Modifier layers | Scoped changes with a strength, duration or decay rule | Temporary changes to material properties and external heat or water flows |
| Live fields | Inspect only | Temperature, wind, currents, moisture, precipitation, snow and hazards |

Authorable layers support **generated**, **generated with overrides** and
**manual** values. Store sparse overrides separately from the generated base.
Show source, units, effective value and a reset-to-generated action. Regeneration
must not erase hand-drawn ranges. Report overrides whose edges no longer exist.

### Climate cells, ground materials and climate zones

A **cell** is the area being simulated. Its **surface material** is a physical
input: forest cover can increase drag and root access, while bare sand can
reflect more sunlight and store less water. Snowpack changes the effective
albedo without replacing the underlying ground. The first fixture needs only
generic land and open ocean; additional materials are optional presets.

A **climate zone** describes long-term conditions, not a weather instruction.
The existing [Earth classifier](../tools/world_climate.py) uses historical
monthly temperature and precipitation to label tropical rainforest, desert,
tundra, ice cap and other zones. For the new solver, an optional editor report
could classify simulated seasons after spin-up. Do not make a desert label
suppress rain, a rainforest label create it, or an Arctic location force ice.
No automatic vegetation changes are required.

### Moddable materials and modifier layers

**A material describes what the ground is. A layer describes what is acting
on it.** A crystal forest that always emits heat is a material. A spell that
makes any ground emit heat is a layer. Both use the same `heatFluxWm2` channel.
Neither requires a custom C# class or a branch on a material's name.

For the new profile, resolve stable material IDs from a JSON library supplied
by the base pack and enabled mods. The editor exposes the library as a paint
palette. Keep the v1 `ThermalSurface` interpretation unchanged. Ship generic
land and open ocean first; grassland, forest, rainforest canopy, sand, bare
rock, wetland, ice and volcanic rock can be presets in the same format.
Painting a ground material never changes the land/water mask.

Proposed mod material and an **independent** effect on an existing
`decayingField` layer (illustrative values, not current loader syntax):

```json
{
  "id": "arcane.crystal_forest",
  "labelKey": "material.crystal_forest",
  "albedo": 0.65,
  "heatCapacityJm2K": 2500000,
  "evaporationFactor": 0.3,
  "windDrag": 0.85,
  "soilCapacityMm": 200,
  "rootAccessFactor": 0.5,
  "effects": { "heatFluxWm2": 10 }
}
```

```json
{
  "id": "arcane.corruption",
  "kind": "decayingField",
  "effectsAtCapacity": {
    "albedoAdd": -0.15,
    "evaporationMultiplier": 0.4,
    "heatFluxWm2": 25
  }
}
```

The second example shows only the effect fields. Reuse the [environmental
layer rules](environmental-layers-spec.md) for scope, timing, strength, deposits,
spread and decay. Extend their supported channels rather than introducing a
second effect engine or executable mod scripts.

| Channel family | Examples | Accounting |
| --- | --- | --- |
| Surface properties | Albedo, heat capacity, wind drag, evaporation and root access | Modify coefficients, not stored energy or water. Evaporation remains limited by available water and energy. |
| Radiation | Solar transmission, e.g. ash or magical darkness | Attenuate incoming sunlight only; no cooling from blocked sunlight at night. |
| Heat sources and sinks | Surface or atmospheric heat flux in W/m² | Apply signed flux to the named heat store over elapsed seconds. Report external energy separately from exchanges between stores. |
| Water sources and sinks | Water added to or removed from soil or vapour in mm/day | Identify the receiving or donating store, limit withdrawals to available water and record actual external volume by cell area. |

Resolve the base material plus all active contributions before each affected
physics pass. Sum additive changes and relative deltas at their current
strength, then bound once per channel. A multiplier of `0.4` means a delta of
`-0.6` at full strength. Report saturation. On the example forest, full
corruption gives albedo `0.50`, evaporation factor `0.12` and external surface
heat `35 W/m²`. When it expires, the original coefficients and `10 W/m²`
return; heat and water already exchanged are not undone.

Validate IDs, references, units, finite values and supported ranges at load
time. Reject duplicates and unknown channels with pack, record and field names.
Include definitions in the content hash. Compile IDs to numeric indices and
cache effective coefficients. Recompute only for changed materials or layer
strengths, but apply persistent fluxes every step. Keep JSON, string lookups
and per-cell modifier allocations out of the daily loop.

### Compile once in the editor

1. **Earth:** reuse the [builder's NOAA grid](../tools/world_climate.py),
   192 x 94 cells, roughly 210 km across at the equator. Keep the existing
   500 m neighbour-difference rule as a first estimate of relief. Review major
   ranges that coarse averages miss. Preserve manually authored edge values.
2. **Fantasy:** paint elevation zones and draw ranges directly. A heightmap is
   an optional import shortcut: reduce it to regional means and candidate
   barriers, preview the result and discard the raster from runtime inputs.
   Do not subdivide cells to resolve peaks, slopes, valleys or individual passes.
3. **Crossings:** extend the [editor's edge brushes](../tools/SimEngine.WorldEditor/ScenarioPainting.cs)
   to rasterize range lines onto crossed neighbour links. Preview the affected
   links. Resolve one barrier per edge, with explicit edits taking precedence
   over generated relief. Do not apply a cell-wide penalty to wind along a ridge.
4. **Direction:** for a new crest-based crossing from A to B, use
   `max(0, crestM - elevationA)` for ascent. Reverse flow uses B's elevation.
   Keep v1 `LiftMetres` as relative lift, not absolute crest height. A flat
   high plateau needs no barrier between equal-height cells.
5. Export compact cell and edge arrays, geometry, material coefficients and a
   versioned content hash. Runtime needs neither image sampling nor vector
   intersection. Recompile affected links when editing the map.

## 2. Planet settings and time

Use a **24-hour day and a 365-day year** for the Earth-like preset. Keep
Earth's Gregorian leap years: seasonal calculations use the current year's
365 or 366 days, so seasons stay aligned with the campaign calendar. The
preset also supplies `axialTilt` (23.44 degrees), `solarIrradiance` (1,361 W/m²
at the top of the atmosphere), `radiusKm` (6,371), reference pressure and a
bulk greenhouse response. Modders need not specify orbital elements.

Keep `EnvironmentSystem` on its UTC daily cadence. Planet settings affect the
climate clock, not the campaign calendar or the seconds per settlement:

- Earth uses Gregorian day of year. A fictional world with a custom cycle
  uses elapsed hours from the scenario epoch. One local day is `dayHours`
  hours and one seasonal cycle is `yearDays` local days. The 30-hour, 400-day
  example above repeats after 12,000 hours, independent of Gregorian leap days.
- Use the same positive `dayHours` for the solar cycle and as an approximation
  for rotation: `signedRotationRate = direction * 2 * pi / (dayHours * 3600)`
  in radians per second. Direction defaults to prograde (+1); retrograde (-1)
  reverses the turn, not the passage of time. No separate sidereal clock.

Reuse the solar geometry in [EarthTemperature](../src/SimEngine.Game/Weather/EarthTemperature.cs)
with configurable parameters. Cache latitude terms and calculate daily mean
insolation by row. Hourly display samples a local cycle without advancing
physics. Reject rotation periods outside the daily approximation's supported
range rather than silently assuming a 24-hour cycle.

## 3. Daily physical update

Keep one owner in `SimEngine.Game/Weather`. Read a consistent opening state,
accumulate signed transfers, then commit. Each pass either reads the old buffer
or a completed earlier pass. No cell reads a neighbour halfway through a write.

| Pass | Calculation and limits |
| --- | --- |
| 1. Inputs | Settle eligible inputs, update due layers and refresh affected material coefficients. Record external heat and water contributions in the receiving passes. |
| 2. Sun and surface | Compute sunlight from orbit, latitude and tilt. Snow, ice and material albedo reflect only available light. Update stored heat using absorbed sunlight, outgoing longwave radiation, greenhouse response and surface/air exchange. |
| 3. Air | Diagnose pressure anomalies, update horizontal wind with pressure gradients, rotation, surface drag and a simplified atmospheric return flow. Use one active air layer initially. |
| 4. Transport | Move heat and vapour along signed neighbour fluxes. Apply directional ridge lift and windward condensation. Allow moist air to reach inland cells. |
| 5. Water | Compute evaporation from available water, wind, humidity deficit and energy. Condense against temperature- and pressure-dependent capacity over land **and sea**. Settle rain, snow, melt, soil and runoff. |
| 6. Ocean | Apply wind stress, pressure from water displacement, rotation and drag on connected open-water cells. Exchange heat conservatively. The resulting ocean affects the next air update. |
| 7. Commit | Close budgets, swap buffers, publish exposures and hazard changes once, and record optional diagnostics. Never publish intermediate substeps. |

### Heat and air

Use `deltaT = netFluxWm2 * elapsedSeconds / heatCapacityJm2K`. Keep land,
mixed-layer water and air heat stores distinct. Evaluate radiation in kelvin.
Limit surface exchange by the energy available in both stores. Charge evaporation
and melting for latent heat, return it on condensation and freezing, and expose
any approximated or external terms in the budget. Do not subtract a fixed snow
cooling amount in polar night.

Use the preset's greenhouse response in outgoing radiation and correct
reference pressure for regional altitude. Separate weather pressure gradients
from the static hydrostatic drop over high terrain;
mountains must not continuously suck in air. Couple altitude to air temperature
once, not again after every uphill step.

**Phase 3A decision: how much circulation can one air layer reproduce?**
Before coupling wind to rainfall, specify the pressure anomaly calculation,
force units, drag timescale by material and stable integration method. Start
with the following horizontal momentum balance, not a daily Euler step:

```text
f = 2 * signedRotationRate * sin(latitude)
du/dt = -eastPressureGradient  / airDensity + f*v - u/dragTime + returnEast
dv/dt = -northPressureGradient / airDensity - f*u - v/dragTime + returnNorth
```

Here `u` is eastward and `v` northward in m/s. Use anomaly gradients in Pa/m,
density in kg/m³, time in seconds and return accelerations in m/s². Test first
with zero return acceleration. If large-scale circulation is missing, compare
a weak return flow derived from regional heating contrasts. Document its
equation and coefficients before adopting it. Do not prescribe wind belts or
apply Coriolis twice.

**3A prototype:** planetary profiles use the opening air departure from the
altitude-adjusted annual reference (-0.7 hPa/K, bounded to ±35 hPa). Divide
the reduced pressure gradient by 1.2 kg/m³. Drag time is 12 hours divided by
`1 + 3 * windDrag`, blending land and water drag by area. Return acceleration
is zero. Integrate the constant daily forcing analytically for both velocity
and distance. Save end velocity; report daily mean wind.

**3B prototype:** project the mean travel of each pair onto their mutual link.
Replace prevailing and onshore transport on planetary profiles. Limit each
projection to one link per day, then weight by ridge transmission and the
larger endpoint degree. The incident weights allow at most 60% advective
export and 10% turbulent exchange. Heat uses the same wind magnitude and a
compensating return mass at the receiver's temperature, comparing air at
common altitude. This is sensible heat exchange, not a second momentum layer.
`TransportJm2` is signed and separate from external sources.

Column capacity is approximately 8 mm at freezing, doubling each 10 C and
scaling with local pressure relative to 1013.25 hPa (0.1–200 mm supported).
Condense excess even over water. Multiply potential evaporation by fractional
humidity deficit and `1 + speed / (5 m/s)` before material and energy limits.
The tests use equal and opposite winds on one synthetic Divide crossing,
dry and blocked controls, and check area-weighted heat and vapour transfers
including saved water remainders. This does not establish long-term rainfall
accuracy. The editor and game now draw daily wind over precipitation. Crossing
reports follow the actual signed transport after blocking; uplift is part of
precipitation, not an additional withdrawal. See [M3 checks](../examples/divide/README.md#m3-wind-and-water-checks)
for the editor/export/reload comparison and Windows visual record.

Check a resting uniform atmosphere, pressure-driven acceleration, opposite
turning in each hemisphere and decay under drag. Compare daily transport
against a shorter-step reference: stable end velocities alone do not prove
that the air moved the right distance. Select the simplest bounded method
that passes these checks within the performance budget.

Reuse the [existing flux accounting](../src/SimEngine.Game/Weather/EarthWeather.Physics.cs):
exchange the same volume at both ends of a link, retain fractional remainders
and bound total exports by the donor's inventory. Use signed energy transfers
as well. Replace Earth-specific temperature, soil and vapour limits in the new
path with validated material and atmosphere ranges. Do not create moisture
through interpolation or silently discard excess through clamps.

### One ocean material, no bathymetry

**Phase 4A: thermal ocean.** Start with **open ocean only**. Use a uniform effective mixed-layer depth
(initial tuning value: 50 m) to calculate thermal capacity, not the actual
distance to the seabed. Only add a **shallow water** material if measurements
show a need for faster coastal heating or higher drag. It would change those
coefficients, not introduce another solver or require a new map.

Derive water connectivity from the fixed land/water mask. No separate ocean
basin layer, shelf categories, depth contours or authored circulation vectors.
Large enclosed water areas use the same rules if present on the grid, with
no exchange through land. Smaller lakes and rivers need no representation.

Run local solar heating, heat exchange and evaporation with no horizontal
water movement. Keep this configuration as the control for measuring the
benefit and cost of currents. It can progress alongside Phase 2; couple its
evaporation to atmospheric moisture in Phase 3B.

**Phase 4B: circulation prototype.** Add east and north current and a signed
water-height anomaly to the surface temperature already stored per ocean
cell. The anomaly represents temporary displacement, not
sea level or flooding. With four 32-bit values on Earth's 10,215 open-water
cells this is about 160 KiB before working buffers, links and remainders.

1. Wind stress transfers momentum to surface water. Calculate fluxes across
   open faces; blocked faces have zero normal flow, not an extra source of water.
2. Net inflow changes local height. The height gradient opposes further pileup.
   Latitude-dependent rotation, basin shape and drag steer the flow. Transport
   heat with the same water flux. Preserve total water and heat in a closed,
   unforced basin.
3. Prototype on a small idealised basin before coupling to the world. A daily
   explicit shallow-water step is not a safe assumption. Compare a damped,
   slow-response approximation with bounded internal steps using actual cell
   widths and wave speeds. If neither meets the budget, try a quasi-steady
   wind-driven circulation solve with conservative face fluxes. Do not hide
   instability behind speed clamps or substitute painted current routes.
4. Measure circulation, stronger boundary flow and poleward heat transport.
   Compare two static maps with different coastlines. At Earth resolution target broad
   gyres, not narrow jets. Reversing rotation with the **same imposed test
   wind stress** isolates the rotation effect; a coupled atmosphere may also
   reorganise. A full Atlantic overturning circulation is out of scope.

Compare 4A and 4B with identical geography, initial heat, atmospheric forcing
and seed. Report heat transported across latitudes, coastal temperature and
rainfall changes, drift, internal step count and p95 cost. If no method meets
the stability and performance gates, retain 4A for release and report 4B
as unresolved. Do not substitute scripted currents or claim circulation works.

### Isolated ocean results

**Keep 4A in Divide.** The console experiment is not a game solver. Reproduce with
`dotnet run -c Release --no-launch-profile --project src\SimEngine.Game.Ui.Console -- --ocean-probe`.
The deterministic 24 by 16 basin has 200 km square cells, 50 m mixed depth,
27 to 12 C south to north, and no atmospheric heat exchange. Without currents
the initial field is therefore the exact stationary control. Zonal stress
varies from easterly to westerly as a half cosine (0.08 Pa amplitude), unchanged
when rotation reverses. A second coast adds a peninsula across the middle rows.

The [prototype](../src/SimEngine.Game.Ui.Console/OceanBasin.cs) advances face
velocities with pressure gradients, split Coriolis rotation and implicit drag.
Substeps keep `dt * (sqrt(2*g*depth)/spacing + max(abs(f))) <= 0.45`.
Each open face transfers equal and opposite water and donor heat; blocked faces
never participate. The slow variant reduces gravity from 9.81 to 0.5 m/s² and
drag time from five days to two. It is a sensitivity test, not a calibration.

One Release run, normal rotation. Flux is the 395-day mean across the middle
latitude relative to 0 C; coastal change is final mean absolute difference.
Timing covers circulation only, 365 daily samples after 30 warm-up days.

| Coast | Variant | Steps/day | p95 ms/day | North TW | Coastal change C |
| --- | --- | ---: | ---: | ---: | ---: |
| Rectangle | Full | 50 | 0.330 | 236 | 6.25 |
| Rectangle | Slow | 27 | 0.184 | 221 | 7.74 |
| Peninsula | Full | 50 | 0.290 | 231 | 6.01 |
| Peninsula | Slow | 27 | 0.153 | 102 | 5.33 |

In the full rectangle the west/east mean northward speeds changed from
+0.803/-0.048 to +0.048/-0.803 m/s on reversal. Across all eight runs absolute
mean displacement stayed below 3e-15 m at close and relative heat drift below
1e-15. These checks do not establish realistic mixing: first-order donor
transport diffuses temperature and the large coastal changes need assessment.

Separate seed-42 weather calibration controls (2025–34 after 2024 warm-up):
Divide 4A p95 0.196 ms/day, shipped dual Earth 3.631 ms/day. These grids are
not the basin. Do not infer a coupled p95 by adding timings.

### Coupled ocean decision

**Do not enable currents.** The experimental solver exceeded the Earth cost
budget. Divide keeps its thermal-only ocean, existing saves and weather defaults.
The game and editor label currents unavailable; their arrows represent air.

Run `dotnet run -c Release --no-launch-profile --project src\SimEngine.Game.Ui.Console -- --ocean-comparison`
with `WeatherProbe__Profile` unset. Alternatively set it to a planetary profile
with mixed coastal cells. The default second run uses the shipped 192 by 94
Earth grid as a **cost fixture**, not an Earth calibration: flat terrain,
50% land in coastal cells, no normals, layers or crossings. The shipped Earth
simulation is unchanged. Each pair starts on 2023-12-31 with seed 42, the same
heat and external forcing. Internal winds may diverge as heat feeds back on
the following day. Warm up through 2024, then measure 3,652 days in 2025–34.

| Release run | 4A median / p95 ms | 4B median / p95 ms | Peak face speed | Max transport steps/day | Mean poleward TW | Coastal air / rain change |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Divide | 0.057 / 0.307 | 0.072 / 0.370 | 0.042 m/s | 1 | +44.7 | 0.305 C / 0.153 mm/day |
| Earth grid | 3.800 / 5.003 | 5.065 / 6.573 | 3.832 m/s | 2 | −148.9 | 12.143 C / 9.427 mm/day |

Coastal changes are area-weighted mean absolute daily differences, not errors
against observations. Heat flow averages non-equatorial latitude sections;
negative means net equatorward. Both runs allocated zero measured bytes/day
on the settlement thread. Maximum per-cell daily volume imbalance was below
2.3e-14 m and absolute daily global heat imbalance below 7e-8 J/m². The local
shipped dual Earth p95 was 3.907 ms/day (median of three runs). Even 4A on
the cost fixture exceeded it. Repeat on the physical Earth export in M5;
neither version is ready to replace the shipped Earth solver.

The [experiment](../src/SimEngine.Game/Weather/OceanTransport.cs) uses 12
Jacobi passes from rest for a daily wind-curl streamfunction. Only corners
surrounded by open ocean participate; differences across faces close the
volume budget without a prognostic height field. Move donor heat through
the 50 m layer in at most 64 steps. Only the heat stores carry ocean memory;
experimental save payload 5 also records diagnostics and rejects 4A saves.
The first five-day linear drag trial failed in warm-up at 71.7 turnovers/day
and 158 m/s peak current. Linearizing quadratic drag (Cd 0.0025) around local
stress balance allowed the run above without a speed clamp. Peak Earth-grid
stress remained implausible (141 Pa). Investigate atmospheric forcing and
solver convergence before interpreting the large climate changes as useful.

### Hydrology stops at runoff

Keep the existing soil, snowpack, melt, evaporation and `RunoffMm10` outputs.
Report runoff to province exposure, but do not route it between cells or feed
it into a river network. Treat runoff as a land-budget export and marine
precipitation and evaporation as exchanges with an external water reservoir.
They do not alter the current displacement field. Check atmospheric and land
budgets separately; do not claim a closed global water cycle.

**M3 accounting:** split total precipitation by the physical land fraction,
round the land share to the nearest 0.1 mm and send the remainder to the
marine reservoir. Depths are over the whole cell. Land storage is soil plus
snowpack: opening + land precipitation − actual land evaporation − runoff =
closing. Melt is internal. Marine precipitation minus evaporation is a signed
external exchange. Multiply each depth by the cell area before summing across
cells. The `PhysicsWater` probe records these terms separately from the
atmospheric `PhysicsMoisture` report.

## 4. Playable development world

Build a small, longitude-wrapped map with ocean on both sides of a continent,
a north-south mountain range and an inland plateau. Use one land material and
one ocean material so differences are attributable to geography. No climate
normals, region-specific rules, initial currents or painted wind directions.

### Playable from M1

Keep an editable [world project](world-editor-plan.md) and a reproducible
export as an opt-in mod named **Divide (Experimental)**, scenario ID `divide`.
Include the pack and instructions for enabling it with the development build;
no hand-editing geometry or running a probe to see the world. Use **one country
and one populated state (province)**, its capital. The state spans many climate
cells from the coast across the range to the inland plateau. Leave one physical
land cell outside the state, visible and pickable without a dummy province.
Keep province splits in automated tests, not in the playable export.

Use the ordinary new-game menu, country selection, time controls, commands
and save/load path. The session engine owns the run, including experimental
weather. Do not create a separate demo renderer, a client-side simulation or
an editor-only substitute for play. Keep unfinished physics confined to this
explicitly enabled development scenario and offline experiments. Do not change
the shipped Earth scenario, existing saves or default campaign behaviour.

### Repeatable visual check

1. Enable the exported pack, start Stride **without** `--editor`, select
   **Divide (Experimental)** and start on 2023-12-31 with seed 42. Select the
   country, advance time, change speed and pause to inspect a settled day.
2. Publish a small locator map with stable report cell IDs for open water,
   coast, both sides of the range, plateau, same-latitude lowland and unmapped
   land. Toggle climate overlays and click each location. Show
   cell ID, settled date, units and a legend; distinguish missing data from
   zero. Province exposure is separate from the selected cell's reading.
3. Save at the end of January, advance to the end of July, then reload and
   repeat. Compare the same views at the same dates and camera position.
   Record the pack revision, seed, dates and screenshots with each milestone.
   Check values against the offline run and uninterrupted replay; screenshots
   alone cannot establish conservation or determinism.

| Milestone | What to inspect in the running game |
| --- | --- |
| M1 | Compare coastlines, land fractions, material, elevation and ridge links with the editor. Pick coastal and inland cells in the same state and verify each shows its own readings, not the state average or invented normals. |
| M2 | Toggle air and surface temperature. Compare January and July, plateau and lowland, and the seasonal swings of land and water. |
| M3 | Inspect wind arrows across the range alongside precipitation, snow and soil moisture. Show the incoming flow, blocking and uplift for a selected crossing. |
| M4 | If circulation passes its gates, compare current arrows and coastal temperatures with the same map in thermal-only mode. Otherwise label currents unavailable and keep the thermal ocean playable. |
| M5 | Repeat the route in a local game and a shared session with matching content. Compare readings at the same settled dates and verify reload continuity. |

### Controlled experiments

| Experiment | Expected result |
| --- | --- |
| Compare equal-latitude land and water through a year | Water responds more slowly to seasonal heating. |
| Compare the plateau with a lowland at the same latitude | The plateau is cooler without repeated uplift on its interior edges. |
| Run with and without the range, then reverse moist flow in a test fixture | Blocking reduces cross-range transport. Windward precipitation follows flow, not a named region. |
| Compare identical coastlines with and without wind stress | Surface circulation develops under forcing; an initially still, uniform ocean stays still without forcing. |
| Rename the continent and range, keeping IDs and seed fixed | Weather and water transfers remain identical. |

Controlled wind inputs belong to isolated tests, not the playable scenario.
Use the same editor export, solver, save path and diagnostics for Earth and
the fictional map.

## 5. Persistence, UI and cost

**From the first field, not deferred to rollout:** each phase adds its own
save/load coverage, inspection values and cost measurements. A new evolving
field is not finished until it survives a mid-run reload and its contribution
can be explained. Expose each completed feature in Divide as it lands.

- **Replay:** extend [EnvironmentCodec](../src/SimEngine.Game/Weather/EnvironmentCodec.cs)
  with a versioned solver payload. Save applied layer state, heat, wind,
  currents, displacement, water stores, fractional
  remainders, queues, time origin and independent random streams. Rebuild
  derived caches on load. Reject incompatible solver versions, hashes, cell
  IDs, dimensions and invalid volumes.
- **Authority:** the session engine owns weather. Keep static maps and presets
  local and content-hashed. Extend `WeatherProjection` and the client cache
  only for requested dynamic overlays. Preserve existing Earth
  consumers. Do not broadcast every internal field or give clients engine access.
- **Inspection:** show authored value, active modifiers, immediate fluxes and
  closing value separately. For a painted cell, show the base material, each
  contributing layer and the resulting coefficients, including any saturation.
  A ridge tooltip should show incoming wind, effective
  ascent, blocked fraction and precipitation due to lift. An ocean tooltip
  should distinguish wind stress, current velocity and transported heat.
- **Spin-up:** let the editor run the same solver offline. Compare successive
  seasonal-cycle means for heat, storage and circulation; stop at a declared
  tolerance or report non-convergence at the run limit. Export a versioned
  initial state tied to the profile, phase and seed. A campaign loads it once;
  save restoration never repeats spin-up.
- **Cost:** target linear work in cells plus links per bounded pass. Reuse
  arrays, cache geometry and coefficients, skip dry ocean passes and collect
  detailed budgets only on request. No allocation per cell per day. Start with
  deterministic serial passes; profile before adding parallelism.

Measure Release builds on the same hardware, warmed up, with matching seeds,
grids and logging settings. Record median and p95 settlement time, simulated
days/second, allocations, peak working memory, save size and snapshot bytes for
Earth and the fantasy fixture. Measure the incremental cost of ocean dynamics
by comparing the same map with and without current transport. Compare against
physics-first alone and the shipped dual mode separately. **Proposed performance
gate:** the new solver alone should fit within today's dual-mode Earth p95
settlement time on the 18,048-cell grid. Profile the ocean step before adding
more material types or increasing the update frequency.

## 6. Implementation order and release gates

Each phase ends with a runnable experiment. Each milestone ends with a
playable build of Divide and the visual check above. The tiny round-trip
fixture and isolated physics tests complement that build, never replace it.

**World editor updates are part of the same milestone.** Follow the
[world editor plan for Divide](world-editor-plan.md#planned-planetary-profile-playable-divide)
alongside this plan. When a phase adds an authorable input, update the
headless project format, validation, import/export and Stride editor controls
together. Expose simulated fields as read-only preview layers and inspector
values, not paint tools. Before closing the milestone, save and reopen Divide,
export it, then compare the same cells in the editor and the running game at
the same seed and settled date. Preserve v1 project behaviour.

| Milestone | Phases | Exit condition |
| --- | --- | --- |
| M1. Authorable worlds | 0, 1A, 1B | Capture the Earth baseline. Export, enable, play, inspect and reload Divide without normals. |
| M2. Living temperatures | 2 and 4A in parallel | Demonstrate seasons, altitude cooling and ocean thermal inertia with balanced heat accounts. |
| M3. Living atmosphere | 3A, then 3B using 4A | Establish pressure, drag and rotation independently of rain, then demonstrate conserved moisture and reversible rain shadows. |
| M4. Ocean circulation experiment | 4B after 3A and 4A | Measure currents against 4A. Adopt only if stable, useful and within budget; otherwise document the failure and proceed with 4A. |
| M5. Production readiness | 5 | Verify spin-up, hosting parity, replay, visual checks, Earth calibration and cost before proposing wider use. |

Phase 4B can be prototyped independently while 3B is underway. Do not tune
wind to reproduce specific Earth rainfall patterns before the isolated
circulation checks pass. A missing large-scale flow is a model limitation to
investigate, not a reason to add regional rules.

| Phase | Deliverable | Exit criterion |
| --- | --- | --- |
| 0. Baseline | Extend the standalone [weather probe](../src/SimEngine.Game.Ui.Console/WeatherProbe.cs) with temperature, elapsed time and annual aggregates. | Capture Earth climate and cost. Preserve v1 sequences and save round trips. |
| 1A. Physical map | Independent land mask, JSON material library, editor palette and no-normal path through editor, solver and UI. | A map with a mod-defined material and no normals round-trips. Changing province coverage or reference data leaves cell physics unchanged. |
| 1B. Regional relief | Elevation zones, range brush, compiled crossings and playable Divide export. | Complete the M1 in-game check without a heightmap. Preserve overrides and verify directional ascent on both sides. |
| 2. Land and air heat | Solar balance, altitude correction, material heat storage and shared heat and radiation channels. | Opposite seasons, polar night and cooler plateaus. External energy balances through layer activation and decay. |
| 3A. Wind | Specify and prototype pressure, rotation, drag and return flow independently of rain. | Pass resting, turning, decay and shorter-step transport checks. Record the chosen equations and coefficients. |
| 3B. Moisture | Couple wind and 4A evaporation to conservative transport, lift, condensation, snow, unrouted runoff and explicit water sources and sinks. | Reverse-flow and dry controls pass. Account for transfers and external volumes across unequal cells and saves. |
| 4A. Thermal ocean | One water material, local heat storage and surface exchange, no currents. | Water heats and cools more slowly than land. Capture a reproducible no-current control. |
| 4B. Ocean circulation | Test an isolated wind-driven ocean before coupling it to the atmosphere. | No drift at rest, no cross-land flux, bounded motion, gyre response and measured cost versus 4A. |
| 5. Rollout | Editor spin-up, review of accumulated diagnostics, Earth comparison and release decision. | Same content and seed reproduce the run in both hosting modes. Publish climate errors, performance, ocean decision and limitations before changing defaults. |

### M5 readiness results

**Keep the planetary solver opt-in.** The physical Earth run fails the
accuracy, wind and daily cost checks. Do not replace shipped v1 or enable
currents. These measurements concern thermal-only 4A, not the flat M4 fixture.

Use the [reproduction commands](../examples/divide/README.md#reproducing-the-measurements)
with `WeatherProbe__Seed` set to 42 (default) and 43. The NOAA exporter
produced 18,048 cells: 10,215 ocean, 3,149 mixed and 4,684 land. Release,
Windows, 2023-12-31 start, 2024 warm-up, then 3,652 days in 2025–34. The
calibration uses the standard start, **not** a baked editor state.

| Physical Earth | Air MAE C | Rain + snow MAE mm/month | Himalayan January C | Dry offshore Julys | p95 ms/day |
| --- | ---: | ---: | ---: | ---: | ---: |
| Seed 42 | 14.46 | 227.08 | −42.58 | 4/10 | 4.82 |
| Seed 43 | 14.42 | 225.94 | −42.24 | 3/10 | 4.71 |

Seed 42 area-weighted errors (air C / monthly precipitation mm): land
including mixed cells 13.54 / 163.90, ocean 15.06 / 268.24; absolute latitude
0–30° 17.04 / 389.47, 30–60° 8.94 / 66.81, 60–90° 20.15 / 40.01.
The Himalayan sign check passes but the value is far below the −19.4 C
reference. The measured shipped physics errors were 4.887 C / 64.447 mm.

The `ClimateWind` diagnostic, outside the timing interval, counted 10,446,777
of 65,911,296 cell-days at or above 50 m/s for seed 42. Both seeds peaked at
544.94 m/s on 2025-10-27 at cell 193084 (88.542° S). Its east-west neighbours
are about 5 km away despite roughly 210 km north-south spacing. Investigate the
pressure gradient on narrow cells and its coupling to evaporation before
tuning or accepting results. This is a diagnostic, not an established cause.

| Release settlement | Median / p95 ms | Days/s | Allocated B/day | Peak MiB | Initial save B | Weather B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Shipped Earth dual | 3.079 / 3.807 | 316 | 0 | 322.8 | 32,562,938 | 338,086 |
| Shipped Earth physics | 2.419 / 3.051 | 403 | 0 | 347.3 | 16,755,382 | 173,090 |
| Physical Earth 4A seed 42 | 4.005 / 4.818 | 243 | 0 | 392.5 | 34,267,423 | 569,126 |
| Divide 4A | 0.119 / 0.272 | 6,900 | 0 | 59.6 | 554,898 | 15,630 |

Controls are medians of three runs. Physical Earth is one run per seed;
another seed-42 run measured 5.027 ms p95. Timing excludes diagnostics.

**Replay:** the Divide gateway test compares serialized public weather against
an independent offline run at January 31 and July 31. Both in-process and TCP
loopback match for uninterrupted and reloaded campaigns, including a second
client. [Editor spin-up](../examples/divide/README.md#optional-editor-spin-up)
also passes a separate export and save/load test. The native editor spin-up
screen and shared-session visual route still need inspection. Check held-out
regions before any tuning decision.

### Calibration and regression checks

- **Earth:** replay seed 42 from 2023-12-31, warm up through 2024, then compare
  2025-2034 monthly means with the [1981-2010 reference](../src/SimEngine.Game/data/README.md#earth-climate).
  Record area-weighted absolute errors for temperature and monthly rain plus
  snow by land, ocean and latitude. Repeat with additional seeds and held-out
  regions before accepting tuning. A baseline driven by normals is not an
  independent forecast benchmark.
- **Controls:** track coastal/inland India, the Sahara (`134005`) and Norway
  ridge pairs from the [probe guide](../.github/skills/verify-weather-cells/SKILL.md).
  The ocean reference is **2 m air temperature**, not sea temperature. Separate
  changes caused by the new land materials from changes to the equations by
  holding materials fixed when comparing solver revisions.
- **Synthetic worlds:** supplement the fictional continent with a flat dry
  grid, zero tilt, reversed rotation and a dateline crossing. Verify conservation
  including remainders, external exchanges and phase-change energy. Diagnose
  residuals rather than hiding them in caps.
- **Clock:** check Earth's seasonal phase across February 29 and New Year.
  On the fictional map, check that local solar time repeats after 30 hours
  and the season after 500 UTC days, including across a save/load boundary.
- **Modded surface:** in a separate fixture, paint crystal forest, apply
  corruption and save halfway through decay. Verify the same effective
  properties and budgets after reload and with reversed layer registration
  order. Expiry must reveal the original material without resetting weather.
  Track external heat and water separately so unexplained residuals still fail.

### Provisional climate targets and required invariants

For each cell and calendar month, compare the ten-year simulated mean with
the reference, take the absolute difference, then average by cell area and
equally across months. Reproduce the original physics-first measurements in
Phase 0. The first four targets are provisional for that seed and time window,
not per-location rules. Report misses and check other seeds before rollout.

| Metric | Original physics-first | Initial target |
| --- | ---: | ---: |
| Global monthly air temperature mean absolute error | 4.89 C | < 3 C |
| Global monthly precipitation mean absolute error | 64.45 mm/month | < 45 mm/month |
| Himalayan cell `131045` mean January air temperature | +15.0 C | < 0 C (reference -19.4 C) |
| Offshore Mumbai `137038`, Julys with zero precipitation | 10 of 10 | 0 of 10 (reference 504.4 mm/month) |

**Required regardless of climate accuracy:** zero atmospheric water residual
including area-weighted remainders, identical continuation after save/load,
unchanged v1 behaviour and p95 daily cost no higher than the measured shipped
dual-mode Earth control. No special cases keyed to names or coordinates.

**First implementation slice:** capture Phase 0 measurements, then export
and reload a tiny fictional grid with no normals and one unassigned land cell.
Prove the physical map survives a province edit before adding range brushes,
new wind equations or ocean currents. This is an intermediate check; M1
ends only when Divide is playable in Stride.
