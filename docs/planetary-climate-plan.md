# Regional climate simulation for Earth and fantasy worlds

**Decision: pause M5; no Earth rollout.** Use the [weather engine solution](world-weather-model.md)
with predefined climate and seeded variability for Earth. Keep [Divide](../examples/divide/README.md)
and the physics probes opt-in. The experiments below describe the previous
dual Earth configuration, not the current default.

[M5 measurements](#m5-signed-bias-and-moist-ascent) show that a conserving,
replayable solver need not produce a believable climate. Winter caps were about
32 C too cold and the monsoon was too weak. Heat transport cut global air RMSE
from 12.44 to 6.73 C but raised precipitation RMSE from 83.73 to 89.76 mm/month.
Moist ascent barely changed global errors. The four-hour solver also missed
the daily cost budget. Revisit physics offline when temperature, rainfall and
cost can improve together without regional tuning or loss of replay fidelity.

**Original research goal:** Simulate how mountain ranges, continents and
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

| Original starting point | Proposed change |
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
| Physical mask | Supplies land fraction, open-water connectivity and coastal thermal and evaporation weights. | [ClimateGrid](../tools/SimEngine.WorldEditor/ClimateGrid.cs) currently treats cells without province links as ocean. Compile the mask independently. In [physics](../src/SimEngine.Game/Weather/Physics/PhysicsWeatherEngine.cs), stop inferring water percentage from uncovered province area. |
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
and distance. Save end velocity; report daily mean wind. M5 now adjusts the
thermal anomaly spatially **before** differentiating it (see below).

**3B prototype:** project the mean travel of each pair onto their mutual link.
Replace prevailing and onshore transport on planetary profiles. Limit each
projection to one link per day, then weight by ridge transmission and the
larger endpoint degree. The incident weights allow at most 60% advective
export and 10% turbulent exchange. Heat uses the same wind magnitude plus
the turbulent exchange fraction (M5), with a compensating return mass at
the receiver's temperature, comparing air at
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
precipitation, not an additional withdrawal. See [M3 checks](../examples/divide/older-physics.md#m3-wind-and-water-checks)
for the editor/export/reload comparison and Windows visual record.

Check a resting uniform atmosphere, pressure-driven acceleration, opposite
turning in each hemisphere and decay under drag. Compare daily transport
against a shorter-step reference: stable end velocities alone do not prove
that the air moved the right distance. Select the simplest bounded method
that passes these checks within the performance budget.

Reuse the [existing flux accounting](../src/SimEngine.Game/Weather/Physics/PhysicsWeatherEngine.cs):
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

The [experiment](../src/SimEngine.Game/Weather/Physics/OceanTransport.cs) uses 12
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

**M5 remains open. Keep the planetary solver opt-in.** Pressure adjustment
removed the extreme daily winds in both runs, but accuracy, regional and
cost gates still fail. Do not replace shipped v1 or enable currents. These
measurements concern thermal-only 4A, not the flat M4 fixture.

Use the [reproduction commands](../examples/divide/older-physics.md#reproducing-the-measurements)
with `WeatherProbe__Seed` set to 42 (default) and 43. The NOAA exporter
produced 18,048 cells: 10,215 ocean, 3,149 mixed and 4,684 land. Release,
Windows, 2023-12-31 start, 2024 warm-up, then 3,652 days in 2025–34. The
calibration uses the standard start, **not** a baked editor state.

#### Original baseline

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
are about 5 km away despite roughly 210 km north-south spacing.

| Release settlement | Median / p95 ms | Days/s | Allocated B/day | Peak MiB | Initial save B | Weather B |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Shipped Earth dual | 3.079 / 3.807 | 316 | 0 | 322.8 | 32,562,938 | 338,086 |
| Shipped Earth physics | 2.419 / 3.051 | 403 | 0 | 347.3 | 16,755,382 | 173,090 |
| Physical Earth 4A seed 42 | 4.005 / 4.818 | 243 | 0 | 392.5 | 34,267,423 | 569,126 |
| Divide 4A | 0.119 / 0.272 | 6,900 | 0 | 59.6 | 554,898 | 15,630 |

Controls are medians of three runs. Physical Earth is one run per seed;
another seed-42 run measured 5.027 ms p95. Timing excludes diagnostics.

#### M5 pressure adjustment

Regenerated the physical NOAA profile outside shipped data and reproduced
the peak on **both** seeds. At the peak, seed 42 had west/centre/east reduced
pressure anomalies of +3460/+3030/+2640 Pa. The integer cosine and whole-km
distance gave 4 km instead of 5.30 km per link. The resulting east acceleration
was 820 / (2 × 4000 × 1.2) = 0.0854 m/s². Even exact geometry gives 0.0645
m/s²: the thermal proxy was sustaining a local contrast as a column pressure
force for an entire day. The Pa conversion, signed rotation and analytic drag
response were consistent with that force. The peak column was frozen with
zero evaporation. In contrast, from 2025-10-28 through 11-27, 83,215 of 86,268
extreme cell-days were within 30° of the equator, averaging 25.97 mm/day
evaporation there. Wind boosts evaporation, and condensation heats the next
pressure source. Polar geometry alone cannot explain these events.

Use a diagnostic damped gravity-wave balance, not a wind limit. The pressure
source is still −70 Pa/K (±3500 Pa), excluding static terrain pressure.
Approximate `p − div(L² grad p) = source` by successive meridional and zonal
solves. `L = c / sqrt(f² + r²)` uses a first baroclinic wave speed assumption
of 50 m/s and a 12-hour free-column relaxation time `1/r` (the undisturbed
drag timescale). This represents pressure relief by horizontal divergence
before daily momentum integration. It is not a second rotation of the wind.
The latitude solve uses spherical band areas and no flux through the poles;
longitude is periodic. A four-cell wave is attenuated by `1/(1 + 2 L²/dx²)`
while a uniform field is unchanged. This closure and its length scale still
need independent validation. Use unrounded Pa and metric links for forces,
the same links for transport, and rounded adjusted pressure for humidity and
reports. No new saved state. The dry synthetic ring at 89° S previously gave
481.59 m/s; the regression now checks the analytical response there and at
30° N, including the seam. The original peak cell/date now gives 7.63 m/s
for seed 42 (−1.4 east, +7.5 north).

Same exported grid, dates and Release console as above, first run per seed
before → after. Both new maxima were at 189086 on 2034-01-19. Each seed
measured 65,911,296 cell-days. A second adjusted run matched all eight
climate records per seed; p95 varied to 4.484 / 4.375 ms for 42 / 43.

| Seed | Peak m/s | Cell-days ≥50 m/s | Air MAE C | Precipitation MAE mm/month | Himalayan Jan C | Dry offshore Julys | p95 ms/day |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 42 | 544.94 → 25.70 | 10,446,777 → 0 | 14.46 → 10.61 | 227.08 → 81.18 | −42.58 → −46.08 | 4 → 2 | 3.929 → 3.869 |
| 43 | 544.94 → 25.70 | 10,417,877 → 0 | 14.42 → 10.61 | 225.94 → 81.16 | −42.24 → −46.07 | 3 → 6 | 3.797 → 4.065 |

Seed 42 adjusted MAE (C / mm per month): land including mixed 11.32 / 78.91,
ocean 10.15 / 82.66; 0–30° 10.00 / 111.74, 30–60° 8.07 / 53.01,
60–90° 20.50 / 40.15. The polar band and Himalayan cold bias worsened.
Both seeds miss the global **<3 C** and **<45 mm/month** targets. Dry Julys
are seed-sensitive. Check high-latitude heat storage and the tropical moisture
cycle against held-out regions before tuning.

Separate seed-42 warm-up controls (2024 rain + snow, mm; not ten-year means):

| Cell(s), in order | January before → after | July before → after | July normal |
| --- | --- | --- | --- |
| Mumbai offshore / coast 137038–39 | 192.2 / 380.4 → 50.6 / 0 | 301.3 / 0 → 72.1 / 191.2 | 504.4 / 483.1 |
| Inland 137040 / 137041 / 136041 | 59.3 / 0 / 0 → 17.2 / 25.1 / 16.2 | 0 / 0 / 0 → 130.7 / 123.6 / 63.7 | 383.9 / 235.3 / 235.7 |
| Sahara 134005 | 104.8 → 15.2 | 155.5 → 113.9 | 0.3 |
| Norway 115003 / 115004 | 0.5 / 5.3 → 5.3 / 7.8 | 0 / 18.4 → 0 / 4.2 | 62.9 / 63.1 |
| Himalaya 132045 / 131045 | 1.9 / 2.1 → 1.9 / 2.4 | 0 / 17.3 → 197.5 / 41.8 | 420.7 / 386.1 |

Offshore July evaporation fell from 605.2 to 112.7 mm. Rain now extends
inland, but India is still dry and the Sahara far too wet. July uplift at
132045 rose from 0 to 9.3 mm. Both ridge pairs reverse mean winds between
January and July after adjustment. All 156 station-months per run (these ten
plus 193083–85) had continuous moisture storage and zero residual,
ventilation and overflow.

Fresh shipped dual p95 was 2.809 ms/day (physics 2.181). Both adjusted runs
exceed that and the earlier 3.807 ms/day dual control; both allocated zero
bytes per measured day. A separate seed-42 `dotnet-trace` sampled-thread-time
run ranked surface settlement and moisture transport ahead of wind integration
and pressure adjustment in exclusive simulation samples. Not a CPU percentage
or a timing run; no performance optimization in this change.

#### M5 daily budgets and turbulent heat exchange

Use the [headless daily trace](../examples/divide/older-physics.md#headless-daily-traces)
with the same physical profile. For seed 42 compare `Start` 2023-12-31 and
2013-12-31, `DailyFrom` 2025-01-01 and `DailyThrough` 2025-12-31. Cells:
`193084,100080,131045,132045,137038,137039,137040,137041,136041,134005,115003,115004,146135,180090,120088,151030`.
Across both starts before and after the change (23,360 cell-days), atmospheric
and land residuals were zero, storage was continuous and absolute heat
residual stayed below 0.000003 J/m². Verified structured export separately
on an isolated Aspire probe for seed 43, cells 193084 and 131045, 2025-10-27.

At rest, turbulent air exchange transported vapour but **no sensible heat**.
The new regression starts with zero pressure departure and different column
temperatures. An open face now transfers heat down the temperature gradient;
blocking the links removes that transfer. Use the existing turbulent fraction
alongside absolute drift in the equal-and-opposite heat exchange, with no new
coefficient or saved state. This corrects an inconsistency, not the entire bias.

Release 2025–34 calibration, pressure adjustment → plus turbulent heat:

| Seed / warm-up | Air MAE C | Precipitation MAE mm/month | Himalayan Jan C | Dry offshore Julys | Peak m/s | New p95 ms/day |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 42 / 1 year | 10.61 → 10.38 | 81.18 → 79.87 | −46.08 → −45.58 | 2 → 2 | 25.70 → 25.30 | 5.81; repeat 4.59 |
| 43 / 1 year | 10.61 → 10.38 | 81.16 → 79.86 | −46.07 → −45.58 | 6 → 4 | 25.70 → 25.20 | 4.90; repeat 4.45 |
| 42 / 11 years | 11.46 → 11.20 | 85.06 → 84.03 | −48.14 → −47.56 | 0 → 0 | 26.00 → 25.60 | 4.51 |

Zero cell-days ≥50 m/s and zero measured allocations/day in all three new
runs. Standard repeats reproduced all eight climate records per seed. The
fresh shipped dual p95 was 3.51 ms/day; timing varies but still fails. No
optimization or default change. Seed 42 standard land/ocean MAE: 10.91 / 77.18
and 10.04 / 81.63. By absolute latitude: 9.80 / 109.17, 7.90 / 53.01,
19.93 / 40.15. Eleven warm-up years increased polar air MAE to 21.90 C.
The earlier epoch changes random stream positions too; this is a sensitivity
check, not proof of equilibrium.

**Remaining diagnosis:** in January 2025 at 100080 the adjusted one-year
run received only 1.5 W/m² in transport against 123.0 outgoing and no sun.
July air was −24.2 C (normal +0.9), falling to −35.7 after the longer warm-up.
At 131045 January absorption dropped from 155.3 to 120.6 W/m² with the
longer warm-up, despite increased transport (4.3 → 24.4 W/m²). Check snow
and sea-ice albedo, ocean storage below freezing and poleward heat transport
separately. For moisture, July 2025 offshore 137038 exported 16.6 mm net
by mixing and received only 32.0 mm rain versus 504.4 normal. Inland 137040
received 60.2 mm; Sahara 134005 received none. Check multi-year seasonal
convergence and humidity before changing evaporation or precipitation rules.
**M5 remains open.**

**Replay:** the Divide gateway test compares serialized public weather against
an independent offline run at January 31 and July 31. Both in-process and TCP
loopback match for uninterrupted and reloaded campaigns, including a second
client. [Editor spin-up](../examples/divide/older-physics.md#optional-editor-spin-up)
also passes a separate export and save/load test. The adjusted headless Divide
seed 42 warmed export settled in eight cycles (16.6608 MJ/m², 0.2476 mm,
0.0204 m/s). The native editor spin-up screen and shared-session visual route
still need inspection in an isolated client.

#### M5 seasonal sunlight and polar replay

**The seasonal redistribution works.** On physical NOAA Earth, seed 42,
2023-12-31 start, `GlobalHeat=true` over all 366 days of 2024 gave a global
incident mean of 340.242 W/m² (daily range 340.235–340.248; circular-orbit
expectation 1361 / 4 = 340.25). March 21 and September 20 were the model's
equinoxes: both hemispheres 340.235. June 21 north/south was 475.609 / 204.886;
December 21 reversed those values. Absorbed global sunlight differed (246.98
versus 249.35) as surface reflectivity changed. Peak absolute daily heat
residual was below 0.000004 J/m²; net area-weighted atmospheric transport
was below 0.000000001 J/m² in magnitude. These checks do not test eccentricity.

**Freezing matters, but converting the cold store directly to ice fails.**
The [offline replay](../examples/divide/older-physics.md#headless-daily-traces)
uses nine pure-ocean cells, 2025, and the preceding December 31 closing state.
Hold recorded absorbed sunlight, precipitation and latent fluxes fixed;
recompute radiation and sensible exchange. The control matched each day's
closing energy within 0.001 J/m² and displayed air to rounding. Each experiment
closed within 0.0001 J/m². These are equally weighted cell/month air MAEs
against NOAA, **not** global calibration or coupled predictions.

| Column experiment | Seed 42 | Seed 43 | Seed 42, 2013 start |
| --- | ---: | ---: | ---: |
| Existing slab | 12.56 | 12.56 | 20.15 |
| Slab without recorded sensible transport | 12.69 | 12.70 | 20.70 |
| Phase change alone | 10.55 | 10.55 | 10.54 |
| Phase change + insulating skin | 28.61 | 28.61 | 29.76 |
| Insulating skin without sensible transport | 27.06 | 27.07 | 29.67 |
| Resistance of 1 m of ice, same energy | 11.70 | 11.70 | 11.69 |

Phase change holds the interface at −1.8 C while the latent reservoir
changes. At 334 kJ/kg and 917 kg/m³, the opening deficit implies roughly
8–16 m of ice (15–25 m after the longer warm-up). A massless skin conducting
2.2 W/(m K) through that thickness isolates the winter atmosphere too much.
Seed 42 Arctic 100080 July improved from −24.19 to −2.31 C, but southern
180090 July fell from −21.18 to −68.47 C. Using only 1 m of thermal resistance
still gave −42.17 C there. Removing recorded transport does not simulate a
stronger circulation or recompute wind and moisture feedback.

**Decision:** keep the fixed-forcing experiments offline. Test evolving ice
from the start instead of converting an already supercooled store.

#### M5 coupled sea ice

**Do not adopt yet.** The [opt-in probe](../examples/divide/older-physics.md#coupled-sea-ice-experiment)
corrects supercooled liquid but overcools winter air. Shipped Earth, the
standard planetary slab and the separate current experiment remain unchanged.

Start with liquid no colder than the −1.8 C interface and no ice. This is a
different initial energy, not a conversion of an old save. Per marine m² the
liquid-equivalent store is `Cw × Tw`; ice subtracts `334000 × mass + cold`
joules. The finite reservoir has `Cw / 4100` kg/m². Covered tiles exchange
heat with air through an ice layer (2100 J/kg/K, 917 kg/m³, basal conductance
2.2 W/m/K divided by thickness). Solve implicitly with the shared air column;
use available heat to warm ice, melt it, then warm liquid. Fusion is internal
to stored energy, not a second precipitation flux. The surface reading uses
ice where present. Ice mass and cold content reload only with the matching
experimental solver, not a slab, currents or a warmed editor snapshot.

Regenerated physical NOAA Earth, Windows Release, 2025–34, same starts and
seeds as the turbulent exchange comparison. All runs had zero cell-days at
or above 50 m/s and zero measured allocations per day.

| Solver / seed / warm-up | Air MAE C | Precipitation MAE mm/month | 60–90° air MAE C | Peak m/s | p95 ms/day |
| --- | ---: | ---: | ---: | ---: | ---: |
| Slab 42 / 1 year | 10.38 | 79.87 | 19.93 | 25.30 | 4.76 |
| Ice 42 / 1 year | 10.68 | 79.61 | 22.37 | 17.20 | 5.79; repeat 5.18 |
| Ice 43 / 1 year | 10.69 | 79.60 | 22.37 | 17.20 | 4.94 |
| Ice 42 / 11 years | 11.17 | 83.58 | 22.61 | 20.41 | 4.83 |

Seed 42 repeated all eight climate records exactly. Initial save size rose
from 34,268,046 to 36,470,854 bytes. Standard ice seeds gave Himalayan
January −45.59 C and 2 / 3 dry offshore Julys. Across 2024–25 the maximum
absolute daily ice-run heat residual on the grid was below 0.000005 J/m²;
all 8,041 sampled cell-days (nine replay cells plus 131045 and 137038) had
continuous heat and zero land and atmospheric water residuals.

For the same nine ocean cells in 2025, monthly air MAE rose from 12.56 to
17.12 C. At 100080, ice ranged from 2.22 to 3.71 m. July air improved from
−24.19 to −2.50 C but January fell from −29.48 to −51.59 C. Southern 180090
July fell from −21.18 to −40.13 C. Mean 2025 atmospheric sensible heat import
into cells centred beyond 60° increased from 0.123 to 0.141 PW north and
0.076 to 0.183 PW south. These exclude latent and ocean transport. Greater
import did not prevent winter cooling. This control assumes uniform cover
even for thin ice, fixed ocean mass and no currents.

#### M5 partial ice cover

`WeatherProbe__SeaIce=partial` adds one saved fraction of **marine area**
to the coupled experiment. Growth in open water spreads ice at a representative
0.5 m formation thickness, limited by both net new mass and energy lost by
open water. This thickness is a modelling assumption, not a regional fit.
Basal growth thickens existing floes. During melt, area scales by the square
root of the remaining mass ratio so thickness and area both decline. Bare
water has zero cover; area cannot exceed the marine tile or require more
than the local mixed-layer inventory. No calendar or hemisphere rules.

Opening coverage weights shortwave absorption, emitted longwave and sensible
exchange with one air column. Conduction uses floe thickness, not volume per
tile area. `DailyIce` gives closing coverage and both thicknesses. The model
still has no ice drift, ocean currents or explicit evaporation below 0 C.
Partial saves use their own solver identity; full-cover and slab saves keep
their prior meanings.

Windows Release physical Earth, 2025–34. Same starts, seeds and grid as above:

| Mode / seed / warm-up | Air MAE C | Precipitation MAE mm/month | 60–90° air MAE C | Peak m/s | p95 ms/day |
| --- | ---: | ---: | ---: | ---: | ---: |
| Full cover 42 / 1 year | 10.68 | 79.61 | 22.37 | 17.20 | 4.38 |
| Partial 42 / 1 year | 10.34 | 79.43 | 21.04 | 16.70 | 4.38; repeat 5.22 |
| Partial 43 / 1 year | 10.34 | 79.40 | 21.04 | 16.70 | 4.46 |
| Partial 42 / 11 years | 10.84 | 83.28 | 21.52 | 20.11 | 4.83 |

All measured zero cell-days ≥50 m/s and zero allocated bytes/day. Seed 42
reproduced all eight climate records. Standard partial runs still had 2 / 4
dry offshore Julys and Himalayan January air near −45.6 C. The original slab
still has lower polar error (19.93 C) despite its supercooled water.

For seed 42 in 2025, the nine ocean cells improved from 17.12 to 15.48 C
monthly MAE. At 100080 cover varied from 75.47% to 100%, reaching at least
99% on 270 days. January air warmed from −51.59 to −48.08 C; July changed
from −2.50 to −2.45 C. At 180090 cover ranged from zero to full; July air
warmed from −40.13 to −36.46 C. Net annual mean sensible import was 0.139 PW
north and 0.159 PW south. Of 7,310 marine station-days in 2024–25, 4,109 had
partial cover. Area × floe thickness matched equivalent thickness throughout.
All 8,041 sampled cell-days had continuous heat and zero atmospheric and land
water residuals. Maximum absolute daily heat residual across the entire grid
was below 0.000006 J/m².

**Keep partial cover experimental and M5 open.** The remaining winter bias
persists even with seasonal open water.

#### M5 winter heat budget

Run the [daily probe](../examples/divide/older-physics.md#headless-daily-traces)
with `WeatherProbe__GlobalHeat=true`, the physical NOAA export, cells
`100080,180090`, start 2023-12-31, and `DailyFrom` 2024-12-01 through
`DailyThrough` 2034-11-30. This shifted window covers ten complete winters:
902 December–February days north and 920 June–August days south. Average
the `DailyPolarHeat` records over those days; each already weights all cells
centred at or beyond 60° by area. Values below are W/m², seed 42. Positive
import heats the cap, negative storage means the column released heat.

| Winter / mode | Surface reflected | Solar absorbed | Infrared loss | Sensible import | Latent | Storage change |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| North / slab | 2.96 | 9.17 | 101.02 | 7.04 | 0.06 | −84.75 |
| North / full ice | 2.91 | 9.22 | 79.10 | 8.47 | 0.08 | −61.33 |
| North / partial | 2.91 | 9.22 | 81.19 | 9.05 | 0.11 | −62.81 |
| South / slab | 3.87 | 8.87 | 99.74 | 3.88 | 0.00 | −86.98 |
| South / full ice | 3.84 | 8.90 | 75.90 | 10.69 | 0.01 | −56.30 |
| South / partial | 3.84 | 8.90 | 79.91 | 12.29 | 0.01 | −58.72 |

Reflection is already excluded from absorbed sunlight. The ice runs repeated
with seed 43 differed by less than 0.01 W/m² per winter term. All 36,520
cap-day budgets closed within 0.000000001 W/m², including external sources
(zero here). The cap includes some daylight even in winter. At 100080 on
1,752 days with no incident sunlight, partial ice absorbed none and averaged
94.14 W/m² outgoing versus 0.64 W/m² sensible import (seed 42).

**Reflection matters mainly before winter.** Full → partial cover changed
winter absorption by less than 0.01 W/m². In summer it reduced reflection by
5.87 W/m² north and 9.90 south; storage gain increased by 4.76 and 8.66 W/m²
respectively. These are coupled differences, not isolated albedo effects.
The colder full-ice caps already radiate less than the warmer slab. The
balance alone cannot establish excessive infrared loss or insufficient
transport. Next compare atmospheric heat convergence and outgoing radiation
with independent reference fluxes before changing either equation. Do not
add a winter reflection multiplier. No change to solver defaults or saves.

#### M5 directional heat and moving pressure

**Keep both [air experiments](../examples/divide/older-physics.md#directional-heat-and-moving-pressure)
opt-in.** Use the same partial ice solver, materials, moisture transport and
wind integration throughout. The control exchanged heat symmetrically: a 5 K
warm pulse on an equatorial ring sent 17.5 MJ/m² to each neighbour even when
wind reversed. The experimental return air uses the average of the endpoints'
neighbourhood temperatures, each weighted by open-link mixing strength at
common altitude. Bound this return temperature between the two endpoints.
The signed face transfer per shared area is now
`min(Ca,Cb) × [wind × (Tdonor − Treturn) + mixing × (Ta − Tb)] / 1000`,
with signed per-mille wind positive from a to b. Both ends apply the same
joules with opposite signs. This biases mixing downwind without introducing
air mass or new extrema. It is **not** full parcel advection: it still only
transfers sensible heat down the temperature gradient. Reversing the ring
wind reverses the preferred direction for both warm and cold pulses.

`moving` also carries the reduced pressure anomaly to the next day using
the incoming air fractions scaled by shared / receiving area (sum ≤0.6).
Relax toward the thermal target with two-day e-folding time, then apply the
existing spatial pressure adjustment before differentiating. This is a
pressure tracer, not a mass solver or a prescribed H/L trajectory. It can
move highs and lows but repeated smoothing also damps them. The moving run
saves the transported anomaly; control, directional and moving saves cannot
be interchanged. Both new modes passed unequal-area heat and vapour checks
and independent January save through July replay.

Physical NOAA Earth, Windows Release, 2023-12-31 start, 2024 warm-up,
2025–34 calibration. No measured allocations/day or cell-days ≥50 m/s.

| Mode / seed | Air MAE C | Precipitation MAE mm/month | 60–90° air MAE C | Dry offshore Julys | Peak m/s | p95 ms/day |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Control 42 | 10.34 | 79.43 | 21.04 | 2 | 16.70 | 6.29 |
| Directional 42 | 10.75 | 80.31 | 22.23 | 8 | 17.41 | 5.36 |
| Directional 43 | 10.75 | 80.42 | 22.23 | 8 | 17.41 | 6.43 |
| Moving 42 | 10.28 | 67.08 | 22.34 | 0 | 12.33 | 6.37; repeat 6.24 |
| Moving 43 | 10.28 | 67.08 | 22.34 | 0 | 12.33 | 6.23 |

The moving seed-42 repeat reproduced all eight climate records. Himalayan
January fell from −45.59 C to −47.91 C. Variable timings are not evidence
of a speedup. Global errors and cost still miss the gates.

On the same eight ocean boundaries near 60°, count a warm poleward event
when the equator-side opening air is ≥2 C warmer and mean poleward velocity
across the pair is ≥1 m/s. Over ten winters (7,288 pair-days per run),
control → directional → moving gave 697 → 721 → 776 events for seed 42 and
697 → 722 → 775 for 43. All were in the northern sample. Mean cap sensible
import **fell** from 9.05 → 6.18 → 6.07 W/m² north and 12.29 → 8.26 → 7.83
south for seed 42. Net transport includes all neighbours, not just the warm
face. Maximum absolute daily cell heat residual across the four new traces
was below 0.000014 J/m². More warm events did not deliver more winter heat.
Next isolate pressure memory from advection and compare against independent
flux estimates before proposing adoption or a visual pressure overlay.
**M5 remains open.**

#### M5 grid geometry check

The original hourly weather feature (`7dcdd09`) samples a local temperature
offset around the daily mean. Stride still does this for air on sub-day ticks;
surface temperature is the daily close. Neither reading advances heat transport.
The environment settles daily. This geometry audit did not change that cadence.

Checked the shared NOAA Earth grid (18,048 cells, 35,904 reciprocal undirected
links). Total area matches `4πR²` within 1 part in a trillion. For a displacement
shorter than the centre spacing `d`, the drift formula uses an effective face
length `min(areaA, areaB) / d` before rounding and the degree and terrain weights.
Compare with the spherical boundary: `R × Δlongitude × cos(edge latitude)`
between rows, `R × Δlatitude` between columns (angles in radians; use midpoints
between samples and close the outer bands at the poles).

| Direction of travel | Effective / actual boundary km | Shortfall |
| --- | ---: | ---: |
| Across the equator | 208.45 / 208.49 | 0.02% |
| Across the 60° cap boundary | 98.18 / 101.23 | 3.0% |
| Between 86.65° and 88.54° | 5.56 / 8.74 | 36.4% |
| East–west at 88.54° | 220.08 / 267.14 | 17.6% |

These are geometry differences, **not measured climate errors**. Separately,
the daily projection saturates at one centre spacing: about 0.061 m/s east–west
and 2.43 m/s north–south on the last row. A face-length comparison must keep
that limit and the incident transport budget fixed before testing shorter steps.

#### M5 spherical boundary comparison

**Geometry alone did not resolve the cold bias.** The [headless comparison](../examples/divide/older-physics.md#spherical-boundary-comparison)
uses the same partial ice, symmetric sensible exchange, pressure, wind, terrain
and daily timestep. `faces` replaces the implied boundary length with the
spherical arc. Bound projected travel to one centre spacing, multiply by the
arc length, then divide by the smaller cell area. Limit that signed fraction
to ±1 before applying the same degree and ridge weights. This keeps the
60% advective and 10% turbulent budgets and transfers the same joules and
water volume at both ends. No change to pressure-gradient distances or
hourly temperature sampling. The experiment has its own save identity.

Regenerated physical NOAA Earth, Windows Release, 2023-12-31 start, warm
through 2024, measure 2025–34. Values are control → spherical faces.

| Seed | Global air MAE C | 60–90° air MAE C | Precipitation MAE mm/month | p95 ms/day |
| --- | ---: | ---: | ---: | ---: |
| 42 | 10.339 → 10.335 | 21.043 → 21.001 | 79.43 → 79.48 | 5.45 → 5.20 |
| 43 | 10.340 → 10.336 | 21.044 → 21.001 | 79.40 → 79.45 | 5.07 → 6.29 |

All runs peaked at 16.70 m/s, with no cell-days ≥50 m/s and no measured
allocations per day. Offshore dry Julys stayed at 2 / 4; Himalayan January
remained near −45.6 C. Seed 42 repeated all eight climate records exactly
(5.86 ms/day p95); no timing improvement established.

For the ten-winter trace (`GlobalHeat=true`, 2024-12-01 through 2034-11-30),
both seeds gave mean sensible imports of 9.05 → 9.11 W/m² north and
12.29 → 12.46 south. Seed 42 January at 100080 changed from −53.61 to
−53.59 C; July at 193084 from −101.82 to −101.59 C. Across all four runs
maximum absolute daily cell heat residual was below 0.000008 J/m². Heat
and atmospheric storage were continuous with zero atmospheric and land water
residuals at 100080, 101080, 114001, 115001, 178090, 179090, 180090,
192084 and 193084.

In the seed-42 control the mean normal wind across 192084–193084 implied
travel beyond one centre spacing on at least 1,795 of 3,652 days, allowing
for wind rounding. Across 100080–101080 it never did. A large geometric
correction need not change a transfer already at its daily limit. Test
transport substeps separately with fixed daily forcing and the same total
turbulent mixing; do not infer the effect of substeps from this run.
**Keep the experiment opt-in and M5 open.**

#### M5 four-hour transport

The [four-hour probe](../examples/divide/older-physics.md#four-hour-atmospheric-transport)
uses partial ice and spherical faces. It removes both the one-link travel
limit and the one-transfer-per-day restriction. Six times per UTC day,
diagnose pressure including heat already transported, integrate momentum
over 14,400 seconds and compute the signed area swept through each face.
If any cell's summed absolute advective fraction exceeds 0.6, split that
interval into enough simultaneous passes for stability. Reject more than
512 passes per interval rather than silently dropping travel. Each pass
uses the previous pass's heat and available vapour. Divide the original
turbulent weights across the day. Reserve uplift by source and direction;
crossing reports accumulate signed transfers and can exceed one turnover
or have zero net flow with nonzero uplift after reversal.

The comparison retains symmetric sensible exchange. Removing the daily
limit does not implement parcel advection. Solar forcing, surface exchange,
rain rolls, evaporation, ice and gameplay still settle once daily. Pressure
is the last diagnosis, wind is the daily mean vector. A synthetic pulse
now reaches a second neighbour in one day in both heat and moisture, with
unchanged absorbed sunlight and random stream position. Unequal-area budgets
including remainders and January save through July replay passed. This mode
has a separate solver identity; ordinary games and saves are unchanged.

Windows Release physical NOAA Earth, 2023-12-31 start, warm through 2024,
measure 2025–34. Daily spherical faces → four-hour transport:

| Seed | Global air MAE C | 60–90° air MAE C | Precipitation MAE mm/month | Peak m/s | p95 ms/day |
| --- | ---: | ---: | ---: | ---: | ---: |
| 42 | 10.335 → 10.188 | 21.001 → 20.754 | 79.48 → 92.68 | 16.70 → 17.31 | 5.20 → 81.63 |
| 43 | 10.336 → 10.185 | 21.001 → 20.754 | 79.45 → 92.71 | 16.70 → 17.40 | 6.29 → 76.99 |

No cell-days ≥50 m/s or measured allocations per day. Himalayan January
was −40.90 / −40.91 C; dry offshore Julys 1 / 0. Seed 42 tropical
precipitation MAE reached 132.76 mm/month. On a separate 2024-12-01 through
2025-11-30 trace (five cells from the probe example), adaptive passes ranged
from 12 to 102 per day, mean 46.93. Northern/southern winter sensible imports
rose from 8.58 / 11.11 to 10.32 / 11.33 W/m², but January at 100080 remained
near −48 C. All 1,825 sampled cell-days had continuous storage and zero
atmospheric and land residuals. Peak absolute heat residual across the grid
was below 0.000006 J/m²; absolute global net transfer below 1e-9 J/m².

**Keep four-hour transport experimental and M5 open.** The small air
improvement does not justify the precipitation regression or cost. Check
humidity and convergence with subdaily transport but daily condensation.
Profile the global subdivision work before considering local subcycling.

#### M5 transport saturation

**Terrain baseline.** Rebuilt the physical NOAA export outside shipped data,
not the flat cost fixture. The 94 × 192 grid covers the sphere (summed area
within 1e-12 relative to 4πR²), with 10,215 ocean, 3,149 mixed and 4,684 land
cells. These are not hand-drawn mountain lines. With no overrides, 1,334
crossings come from ≥500 m steps in grid-mean heights, excluding ocean pairs.
The Himalayan 132045 → 131045 step is 1,884 → 4,811 m (70% blocking).
Norway 115003 → 115004 is 400 → 569 m: no direct barrier on that edge.
Unresolved ridges and generic land/ocean materials limit regional realism.

**Diagnosis.** In `four-hour`, ridge ascent already uses transported air
at local elevation, less cooling. It holds exact source volume before the
next pass and credits whole tenths separately by slope. Ordinary saturation
instead used yesterday's air after all travel. Signed swept fractions add
once per interval, not per pass. Round their daily sum in per mille, bound
its lift contribution to [−100, 200], add convection and other lift to
relative humidity, subtract the threshold, multiply by 3,000 and bound to
[0, 1,000,000] for one daily roll. This is not six independent chances.

Seed 42, 2025 daily window, cells `137038,137039,137040,137041,136041,134005,115003,115004,132045,131045,100080,193084,147090,147120,147150,147010`:
35,040 interval records. Transport changed the final saturation input in
4,166 of 5,840 cell-days (up to 1.0 C); 316 had ridge reservations and
287 / 129 hit the lower / upper convergence lift bounds. Pass-start samples
weighted by duration found 5,733.3 cell-hours above capacity. Across 272
cell-days, 24.25 mm of gross excess was advected onward after ridge removal
(sum of local depths, **not** a global volume or unique water). On Jan 28
at 193084, transported air fell from 2.2 to 1.4 C; the last three intervals
exported 0.004, 0.125 and 0.319 mm of excess. Convergence ended at −645
per mille but wet chance still reached 100%. This confirms delayed local
removal, not its importance to global error.

**One change at a time.** On a 192-cell ocean ring, send a 50 mm pulse
40 K warmer than its surroundings east into subzero air. The first cold
neighbour exported 20.78 mm of excess. Replacing **only** daily capacity's
temperature with transported local air left the test red at exactly the
same value. Global precipitation MAE also worsened to 93.60 / 93.66 mm/month
(42 / 43); tropical to 134.58 / 134.72. This intermediate build is not a
separate selectable mode.

The second build also reserved above-capacity volume before each donor pass,
separate from ridge uplift. Mobile water still reaches the second neighbour; excess export
at the first is zero. Holds stay in local volume until daily settlement,
which excludes whole reserved tenths from the stochastic rain pool, pays
them once and leaves fractions in the column. The last arrival is subject
to the usual daily saturation floor. Heat release, ice, solar input, RNG
and gameplay still settle daily; no subdaily latent feedback is modelled.
This is a separate save identity, not a change to `faces` or `four-hour`.

Reservations with transported saturation did not fix the global regression
(93.84 / 93.90 mm/month, tropical 135.07 / 135.20), despite zero mobile
supersaturation at pass start. The last arrival can still exceed capacity.

**Compensating return flow.** With fixed column masses the heat exchange
already returns air at the receiver's temperature, but the water equation
implicitly returned dry air. In a uniform unsaturated 10 mm ocean ring with
nonuniform wind, convergence raised one column to 15.26 mm after four hours
and 18.23 mm after eight, before evaporation. Returning the receiver's full
humidity instead kept 10 mm and cut global precipitation MAE to 61.21 / 61.22.
But that makes transport symmetric away from ridges, losing plume direction.

The final [saturation experiment](../examples/divide/older-physics.md#transport-saturation)
returns only the humidity common to the post-ridge donor and receiver.
The moist anomaly moves downwind; turbulence still mixes both ways. No new
coefficient. The uniform test stays at 10 mm for all six intervals and the
pulse reaches the second downwind cell more strongly than its upwind peer.
This simple approximation is not a resolved return circulation. The return
assumption, not the timing of saturation alone, drove the large improvement
in this sequence. Convergence lift was unchanged; its independent impact
and whether this closure represents real upper-air humidity remain untested.

**Windows Release** (partial ice, 2023-12-31 start, warm through 2024,
measure 2025–34, traces off). Air MAEs in C; precipitation MAEs in mm/month.

| Seed / mode | Global air | North / south cap air | Global precipitation | Tropical precipitation | Peak m/s | p95 ms/day |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 42 faces | 10.335 | 20.978 / 21.023 | 79.48 | 109.20 | 16.70 | 6.29 |
| 42 four-hour | 10.188 | 20.656 / 20.852 | 92.68 | 132.76 | 17.31 | 79.31 |
| 42 saturation | 9.204 | 20.549 / 20.583 | 60.92 | 75.68 | 14.70 | 134.63 |
| 43 faces | 10.336 | 20.979 / 21.024 | 79.45 | 109.15 | 16.70 | 6.25 |
| 43 four-hour | 10.185 | 20.656 / 20.852 | 92.71 | 132.83 | 17.40 | 81.88 |
| 43 saturation | 9.205 | 20.549 / 20.583 | 60.92 | 75.66 | 14.70 | 133.36 |

No cell-days ≥50 m/s or measured allocations/day. Combined polar air MAE
20.566 C on both seeds. July precipitation, seed 42, faces → four-hour →
saturation (normal): offshore 137038 9.0 → 22.9 → 31.4 (504.4), Mumbai
137039 8.8 → 101.8 → 112.0 (483.1), inland 136041 0.5 → 98.2 → 69.2
(235.7), Sahara 134005 0 → 0 → 87.5 (0.3), Himalayan south / north
103.9 / 19.3 → 177.0 / 32.6 → 55.8 / 12.3 (420.7 / 386.1). Seed 43 also
has excessive Sahara July (88.4) and dry Himalayan slopes (53.2 / 12.1).
Neither seed had a completely dry offshore July, but offshore January
(86.5 / 80.5 vs 0.7) is wetter than July. Himalayan January −39.80 / −39.79 C
still misses −19.4 C badly. Check seasonal moisture supply and return flow
against independent observations before changing rain coefficients.

Final 2025 trace: 45.84 passes/day vs 46.95, 272 cell-days with ≥0.1 mm
saturation holds, zero mobile excess export. All 5,840 rolls matched;
atmospheric and land residuals, overflow and ventilation were zero with
continuous atmospheric stores. Peak absolute heat residual <0.000006 J/m²
and absolute global mean net transport <1e-9 J/m² in both runs. Each 2024
monthly run had 192 matching cell-months with closed budgets. July uplift
at 132045 / 131045 (all edges) was 9.3 / 0 → 27.9 / 6.8 → 10.3 / 0.7 mm;
Norway had none in January or July despite reversing winds. Unequal-area
water including saved remainders closed exactly. Release: 116 climate,
editor, ocean and save tests plus two Divide in-process/TCP hosting replays
passed. Experimental January → July replay was tested separately from
hosted Divide. Fresh hosting output avoided stale Debug scenario folders.

**Separate cost investigation.** Sampled a fresh Release `four-hour` 2024
probe (seed 42, 137038, no daily logs) with `dotnet-trace` sampled thread
time. `TransportFourHours` accounted for 43.11% inclusive vs 46.67% for
`StepPhysics` (34.52% exclusive in transport; `Monitor.Wait` alone was
49.89% of all samples). Not elapsed-time fractions. No performance changes
or speed limits in this comparison.

**M5 stays open.** More than 80% of the four-hour precipitation regression
was recovered on both seeds (beat faces by >18 mm/month). This is not an
overall readiness score. Global errors still exceed 3 C and 45 mm/month,
and p95 exceeds shipped dual Earth (2.83 ms/day). Keep shipped Earth as is,
currents experimental and these modes headless only. Native editor and
shared-session visual checks remain pending on an isolated client.

#### M5 signed bias and moist ascent

[Reproduction and field definitions](../examples/divide/older-physics.md#m5-moisture-and-climate-diagnostics).
Physical NOAA Earth, 18,048 cells, partial ice, start 2023-12-31, warm through
2024, measure 2025–34. The earlier 20.566 C polar error is **MAE**, not RMSE.
Seed 42 saturation global MAE reproduced at 9.204 C / 60.918 mm per month.
All 120 selected 2024 control cell-months matched before and after adding
diagnostics, with continuous atmospheric water, zero atmospheric and land
residuals, ventilation and overflow.

**The winter poles are cold.** Mean signed air errors in C:

| Cap and season | Overall | Sea ice | Low land | High land |
| --- | ---: | ---: | ---: | ---: |
| North DJF | -31.98 | -30.22 | -32.68 | -46.20 |
| North JJA | -4.30 | -8.34 | -0.59 | -1.02 |
| South JJA | -31.88 | -26.43 | -37.94 | -41.95 |
| South DJF | +4.78 | -3.01 | +7.99 | +21.30 |

Tropical bias +6.34 C. An inversion making model air too warm cannot explain
the widespread winter deficit. Sea ice already conducts at 2.2 W/(m K).
The profile lacks independent observation elevations and ice-sheet labels;
no lapse correction or independent ERA5, CERES or GPCP validation here.
Absorbed/outgoing 250.26/248.76 W/m², net +1.51, storage +1.47, latent -0.034,
surface-to-air sensible exchange +29.02. Not equilibrium. Implied poleward
peaks only 0.44 PW at 43.8 N and 0.40 PW at 55.2 S. The pressure reference
is a fixed initial radiative estimate, not the actual annual mean. Pressure
does vary systematically (1008.98 hPa at 0.95 N, 1014.28 at 44.76 N), but
both midlatitude winds near 45 degrees are easterly, not westerly.

**The Sahara control is not getting a net return import.** At 134005 the
June/July/August return terms were -0.34/-0.51/-0.51 mm/day. July low-level
import +0.72, mixing +0.06, evaporation 2.60, precipitation 2.82, mean CRH
0.53 and positive convergence. Offshore India 137038 in July had +0.35 low,
-1.24 return, -0.36 mixing, 2.42 evaporation and 1.01 precipitation. Ocean
evaporation already depends on wind. Global column water 31.80 mm, CRH 0.707,
P/E 1.586/1.588 mm/day. Rain is too low globally despite a wet Sahara.

**Separate builds against saturation, seed 42.** RMSE columns are distinct
from the historical MAE targets. Only moist ascent remains selectable.

| Trial | Air RMSE C | Precipitation RMSE mm/month | July Sahara mm | July Mumbai mm |
| --- | ---: | ---: | ---: | ---: |
| Saturation | 12.436 | 83.73 | 87.49 | 112.04 |
| Return 10% of receiver humidity, suppress divergent rain roll | 15.013 | 159.46 | 0.74 | 104.74 |
| Global reduced air, -1.2 hPa/K, one-row adjustment length | 11.810 | 107.56 | 107.70 | 198.70 |
| Convergent 75% CRH relaxation per pass, one day, no extra roll rain | 12.069 | 95.72 | 40.53 | 16.51 |
| Meridional sensible and vapour diffusion, 1.06 million m²/s | 6.729 | 89.76 | 80.14 | 127.10 |
| Same, 0.30 million m²/s | 8.269 | 88.18 | 76.75 | 132.44 |
| Linear outgoing, max(0, 200 + 2 T in C) | 20.819 | 106.85 | 118.23 | 184.02 |
| Diagnostic cloud (31% shortwave reduction, up to 45 W/m² less air loss) | 9.386 | 89.84 | 46.43 | 37.02 |
| Moist ascent | 12.435 | 83.68 | 87.47 | 112.21 |

The dry trial left all ten offshore Julys dry. Stronger diffusion raised
implied peaks to 2.53/2.16 PW north/south but reversed polar bias to +6.92 C.
The cloud trial reduced absorbed solar to 200.46 W/m²; near balance alone is
not success. None of these tests establishes a universal coefficient.

**Keep moist ascent headless, M5 open.** July southern Himalayan precipitation
rose 55.84 → 60.65 mm (normal 420.7), but northern fell from about 12.3 to
9.76 (386.1). Seed 43 reproduced the trade-off: 53.15 → 57.59 south, 12.12 →
9.53 north, global RMSE 12.437 → 12.435 C and 83.72 → 83.67 mm/month. This
is a small redistribution, not a monsoon fix. No shipped solver change.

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
