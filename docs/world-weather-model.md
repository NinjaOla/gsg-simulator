# Weather engine solution

**Earth uses monthly climate normals and seeded daily weather.** The 1981–2010
reference supplies the seasons, not a script of historic weather. Persistent
temperature departures, wet spells, regional signals and soil and snow stores
carry yesterday's weather into today. See [Climate baseline](#climate-baseline).

Git reference: `9a8c292` introduced real-world normals; `09131d4` is the last
pre-physics revision before `c2025b5`. The Earth cells and normals survived
unchanged. The later dual profile still used the baseline for gameplay, so
only the comparison needs switching off. Retain terrain for offline experiments.

## Engine boundary

- `BodyState` chooses the primary [IWeatherEngine](../src/SimEngine.Game/Weather/IWeatherEngine.cs)
  and optional comparison once per body. [Regional](../src/SimEngine.Game/Weather/Regional/EarthWeather.cs)
  implements the normals model; [Physics](../src/SimEngine.Game/Weather/Physics/PhysicsWeatherEngine.cs)
  owns atmospheric and planetary state.
- [WeatherEngine](../src/SimEngine.Game/Weather/WeatherEngine.cs) shares the clock, seeded streams, double buffers, water
  settlement and common save state. Each implementation fills the next day
  and owns its additional replay data. Spans are borrowed, not history.
- `EnvironmentModel` applies layers, publishes hazard changes and aggregates
  province exposure from the primary engine. Consumers keep `IEnvironmentView`
  and the existing weather projection. Don't select solvers in gameplay or UI.
- A save requires the same content and model selection. Keep the original
  dual profile and matching pack for old dual runs; start a new campaign with
  the new Earth default. No automatic state conversion or mid-game switching.

### Optional: the WeatherSim engine

The feature `weathersim` in a game's definition replaces the normals model on
the `earth` pack. It is chosen in `CreateGameRequest.SimulatedWeather` and kept in saves.

- [LiveWeather](../src/SimEngine.Game/Weather/WeatherSim/LiveWeather.cs) owns the running
  simulation. `LiveWeatherSystem` advances it every hour. It starts from the shipped
  world in the pack's `climate/simulated/start.state`, disturbed by the game's seed.
- [SimulatedWeatherEngine](../src/SimEngine.Game/Weather/WeatherSim/SimulatedWeatherEngine.cs) is an
  `IWeatherEngine` that turns each finished day into the usual `WeatherDay`, so
  hazards, provinces and events work as before.
- Saves hold the simulation without loss: a loaded game continues exactly the same.
- Clients ask for one map or place at a time (`GetWeatherMapAsync`, `GetWeatherPlaceAsync`).
  `MapPainter` in WeatherSim.Core draws it for both Stride and the console.
- It can't be combined with climate layers from mods.
- Drought is about as common as in the normals model: 28% of land cells after 40 days
  from 1 July, against 25% there once it has run for a year. The normals model starts
  with half-full soil everywhere, so new games show almost no drought for the first month.
- Cold snaps are more common (7% of land-cell days against 1%). "Normal" is a single
  simulated year, and that July run was 1.4 C colder than it on average. With each
  place's own offset removed, cold snaps and heatwaves are 1.2% each (0.4% in the normals model).
- Not built yet: a [30-day weather forecast](weather-forecast-spec.md).

For regional elevation, drawable mountain ranges and simulated ocean currents
on Earth and fantasy maps, see the [regional climate plan](planetary-climate-plan.md).

## Scenario simulation settings

| Profile | `climateBaseline` | `physicsFirst` |
| --- | --- | --- |
| Earth v1 default (also when `simulation` is omitted) | true | false |
| v1 comparison | true | true |
| v1 physics only or v2 planetary (including Divide) | false | true |

To compare offline, copy the v1 environment outside shipped data, set
`"simulation": { "climateBaseline": true, "physicsFirst": true }` there and
point `WeatherProbe__Profile` at the copy. At least one model must be enabled. In dual mode
both advance daily with separate buffers and random streams. Only baseline supplies
province exposure, hazard events and station reports. Physics-first supplies these
instead when running alone. Both runs persist across saves.

The experimental physics-first model uses latitude and season for an approximate
solar heat balance, with slower ocean temperature changes. Monthly normals are
retained for inspection, not used to drive the calculation.

At initialization a breadth-first traversal measures distance from open water
around fully blocked edges. Each shared boundary is cached once. In summer the
estimated land-sea heating contrast weakens prevailing winds and can reverse
them in favour of onshore flow. This breeze splits across inland neighbours
and weakens with distance, without a hard cutoff. Pressure drift and turbulent
exchange supplement it. Water moves one link per day from yesterday's columns,
not directly from a distant ocean. This is still grid-resolution dependent.

Each transfer debits and credits the same volume using the smaller cell area.
Sub-tenth-mm remainders persist across days and saves. There is no permanent
ventilation sink: precipitation removes atmospheric water, evaporation returns
it, and columns above 200 mm shed the excess as precipitation. The probe's
signed contributions are rounded to cell depths; global conservation requires
including the saved remainders. Ocean exchange and runoff are external to the
atmospheric budget, not a closed ocean model.

Convergence and warm surface heating favour convection. Desert cells start
drier and resist convection. Forest roots access 300 mm of soil storage versus
150 mm elsewhere. Soil availability, sunlight and vegetation limit evaporation.
Mixed cells use the area outside province intersections for marine evaporation;
only the land component draws on soil. No separate cloud layer is simulated.

### Physics-first: mountain crossings

`crossings` is an optional array of undirected neighbour pairs. For example,
`{"a":115003,"b":115004,"blockPercent":45,"liftMetres":1200}` represents
one illustrative Scandinavian crossing. Each pair must be unique and linked in
both directions. Blocking (0-100%) attenuates transport only across the
specified edge. Lift (0-9000 m) lowers the estimated crest temperature by
9.8 C/km, without permanently cooling the destination. The net flow determines
the windward cell. Half of the moving fraction's excess vapour above estimated
crest capacity can precipitate there, capped by available moisture. This is a
condensation approximation, not a vertical atmospheric column. The Earth pack
combines manually specified crossings in Norway, the Western Ghats and the
Himalayas with coarse NOAA grid relief. Baseline ignores these edges.

### Physics-first: thermal pressure and wind

Pressure is a daily diagnostic, not a simulation of air mass. Compare the
seasonal target (75%) and yesterday's temperature (25%) with the annual solar
balance. Each degree of warming lowers estimated pressure by 0.7 hPa relative
to 1013.3 hPa, limited to +/-35 hPa. Neighbour gradients use approximate Earth
distances with longitude wrapping. A 1 hPa drop per 100 km produces a nominal
5 m/s response before friction and turning right in the north or left in the south.
The strongest incoming direction provides a drift signal based on six hours
of wind. The solver limits the pressure contribution to 10% of the column
across outgoing links, before ridge attenuation. Net wind carries heat and
moisture. See the [probe instructions](../.github/skills/verify-weather-cells/SKILL.md).

## Climate baseline

**Use climate normals to describe the season, then generate today's departure
from it.** Keep enough memory for a storm to persist, a river basin to dry
out and snow to survive until spring. Do not generate a calendar of disasters
or run a forecast ahead of the game clock.

The [World campaign](../src/SimEngine.Game/data/README.md#earth-climate) uses 1981–2010 monthly
normals for Earth's land provinces. The [environmental layers specification](environmental-layers-spec.md)
describes how two Grid 4 sandboxes change those inputs over time.

The standalone [weather model](../src/SimEngine.Game/Weather/Regional/EarthWeather.cs)
demo uses five real station profiles, not a full Earth dataset.
From the repository root with .NET 10:

```sh
dotnet run -c Release --file tools/WeatherDemo.cs -- 7
```

The [demo](../tools/WeatherDemo.cs) advances through a synthetic 2024, printing
the first day of each month and hazard days. Change the seed for a different
year of weather. The year is a demonstration loop, **not** a forecast: every
call to `Step()` advances just one date and returns that day's borrowed
buffer. A caller can stop after any day. For example:

```csharp
using SimEngine.Game.Weather;

var weather = new EarthWeather(EarthExamples.Regions, new DateOnly(2024, 9, 1), seed: 7);
var date = weather.NextDate;
var today = weather.Step();
var bangkok = today[2];
Console.WriteLine($"{date}: {bangkok.RainMm10 / 10m} mm rain");
```

Starting in September with empty snowpack and half-full soil is not equivalent
to playing through the preceding eight months. History matters.

## What comes from observations?

The [example profiles](../src/SimEngine.Game/Weather/Regional/EarthExamples.cs) use the
Japan Meteorological Agency's [ClimatView 1991–2020 normals](https://www.data.jma.go.jp/tcc/tcc/products/climate/climatview/outline.html).
Each month supplies a mean air temperature and a **monthly total** of
precipitation, including snow as liquid water. Sample inputs:

| Station | January °C / mm | September °C / mm | December °C / mm |
| --- | ---: | ---: | ---: |
| [Bergen/Florida](https://www.data.jma.go.jp/tcc/tcc/products/climate/climatview/graph_mkhtml.php?n=01317) | 2.6 / 253.0 | 12.6 / 253.3 | 3.1 / 290.0 |
| [Oslo-Blindern](https://www.data.jma.go.jp/tcc/tcc/products/climate/climatview/graph_mkhtml.php?n=01492) | -2.3 / 57.5 | 12.0 / 80.8 | -1.4 / 53.7 |
| [Bangkok Metropolis](https://www.data.jma.go.jp/tcc/tcc/products/climate/climatview/graph_mkhtml.php?n=48455) | 27.6 / 24.2 | 28.7 / 343.6 | 27.4 / 13.5 |
| [Singapore/Changi](https://www.data.jma.go.jp/tcc/tcc/products/climate/climatview/graph_mkhtml.php?n=48698) | 26.8 / 221.0 | 28.0 / 133.4 | 26.8 / 333.1 |
| [New Orleans/Moisant](https://www.data.jma.go.jp/tcc/tcc/products/climate/climatview/graph_mkhtml.php?n=72231) | 12.2 / 131.6 | 26.9 / 132.4 | 13.5 / 104.0 |

Gulf hurricane probabilities below come from historical tracks. **The other
coefficients, thresholds and example random draws are game assumptions**,
not physical constants. Monthly means cannot tell us daily extremes, wet-spell
lengths or which day a monsoon will arrive. The generated sequence is not a
reconstruction of the actual year.

> **Changed since:** the monsoon spells, North Atlantic swings and hurricanes below are now
> [weather layers](../src/SimEngine.Game/data/README.md#climate) in Earth's `climate/regional/layers.json`, not C#. The derivations still explain
> their numbers. A hurricane now has a centre and a radius of 400 km instead of covering the whole Gulf, lasts one to three days with equal chance, and
> reaches Louisiana when it is near.

## A daily update

Use the calendar date, yesterday's state and seeded random draws. Update the
few shared regional signals once. Then read every cell from the old buffer,
write to the other buffer and swap. Oslo never reads Bergen's *new* weather
just because Bergen came first. No entity lookups, geometry or network calls
are needed in the inner loop.

The formulas below use physical units for readability. The prototype stores
tenths of a degree Celsius, tenths of a millimetre, hundredths of a degree for
ocean deviations and probabilities per thousand. Integer division truncates
toward zero. `U(a,b)` denotes a uniform draw including both endpoints at the
indicated precision.

### Temperature, the North Atlantic and mountains

Blend the current month's mean toward the previous or next month, depending
on which side of midmonth we are on. The adjacent month's weight on day `d`
of a `D`-day month is `abs(2d - D - 1) / (2D)`. This avoids an abrupt
temperature jump at midnight on the first.

```text
transmission = 1 - ridge blockage                 (0 if no upwind link)
anomaly      = 0.70 × yesterday's local anomaly
             + 0.15 × transmission × yesterday's upwind anomaly
             + local noise
temperature  = seasonal mean + anomaly + exposure × North Atlantic deviation
```

Noise is ±1.2°C in the two tropical monsoon profiles and ±3.5°C elsewhere.
For example, an upwind +4°C anomaly contributes +0.6°C across open terrain,
but only +0.18°C before rounding across a 70% barrier. Bergen is the illustrative
upwind region for Oslo. The ridge also weakens wet-weather propagation below.
The *average* rain shadow is already in the station normals: don't subtract
another 70% of Oslo's rain. This is a fixed prevailing-wind link, not a
simulation of rotating winds or moisture conservation in the atmosphere.

The [Gulf Stream](https://oceanservice.noaa.gov/facts/gulfstreamspeed.html)
and its northeastward continuation transport heat into the North Atlantic.
Ocean heat release, prevailing winds and terrain all matter to Scandinavia.
Bergen's January normal is **4.9°C warmer** than Oslo's; that difference is
not a measurement of the current's contribution. Preserve the observed
baseline and move only *deviations* through two slow reservoirs:

```text
north today    = north yesterday + (upstream yesterday - north yesterday) / 30
upstream today = 0.98 × upstream yesterday + U(-0.30, +0.30) °C
```

If upstream is +0.80°C and north is +0.20°C, north reaches +0.22°C today.
With illustrative coastal exposure 80% and inland exposure 20%, Bergen
receives +0.176°C and Oslo +0.044°C before rounding. The lag models memory,
not the actual ocean transit time. It does not predict changes in Atlantic
circulation. A hurricane in the Gulf does not cause an immediate cold spell
in Norway.

### One UTC clock, two temperature resolutions

The engine supplies time and tick duration. The **game** decides what to
sample. [EarthTemperature](../src/SimEngine.Game/Weather/EarthTemperature.cs)
reads the daily result without advancing `EarthWeather` or drawing randomness.
Use the session's simulated tick duration, not its real-time playback speed.

```csharp
var clock = new DateTimeOffset(2024, 9, 1, 8, 0, 0, TimeSpan.Zero);
var hourly = new EarthTemperature(clock, TimeSpan.FromHours(1));
var daily = new EarthTemperature(clock, TimeSpan.FromDays(1));
var station = EarthExamples.Regions[2];
var nowC10 = hourly.TemperatureC10(station, bangkok);
var meanC10 = daily.TemperatureC10(station, bangkok); // exactly bangkok.TemperatureC10
```

For ticks of **one day or longer**, return the current UTC day's mean directly.
There is no solar calculation, midnight bias or loop over 24 hours. This is
not a weekly average for a weekly tick. Shorter ticks sample the current whole
UTC hour. At 08:00 UTC Bangkok (100.55°E) is near 14:42 solar time, while
New Orleans (90.25°W) is near 01:59. Neither civil time zones nor daylight
saving change the sun. Rain, snow, drought and soil accounting still run once
per day, using the daily mean.

```text
declination = 23.44° × sin(360° × (dayOfYear - 81) / daysInYear)
hour angle  = 15° × (UTC hour - 12) + east longitude
A = sin(latitude) × sin(declination)
B = cos(latitude) × cos(declination)
sunlight = max(0, A + B × cos(hour angle))
```

Use only the daily oscillation of sunlight for heating: the normal already
includes the seasonal mean. Its first harmonic has amplitude
`(B × sunset + A × sin(sunset)) / π`, where `sunset = acos(-A / B)` in
radians. Use zero during polar night and `B` during continuous daylight.
Compute these terms once per latitude row.

Surface heat lags sunlight. Instead of keeping a second mutable clock per
cell, evaluate the repeating solution of `heat = (1-r) × previous heat +
r × solar oscillation` at the requested hour. The illustrative hourly response
`r` is 0.35 for desert, 0.22 for grassland, 0.15 for forest, 0.10 for coast
and 0.03 for ocean. Scale by 22°C, damp wet days as a cloud proxy, and give
dry soil a larger swing. The offset averages to zero over the day, with a
later, smaller peak over water. This approximates inertia **within** the
daily cycle; it does not carry a separate heat reservoir across days.
Skipping frames or closing the overlay requires no hourly catch-up.

Stride applies the same curve to the illustrative background using the map's
land mask and approximate latitude bands, not measured terrain or cloud cover.
The marked stations use their own coordinates, surface assumptions, daily
rain/snow and soil water. Night shading is visual only.

### Rainfall and Southeast Asian monsoons

Generate rain in two decisions: **is today wet, and if so, how much falls?**
[Meteorological Service Singapore](https://www.weather.gov.sg/climate-climate-of-singapore/)
reports 2,113.3 mm over 171 rain days per year: about 12.4 mm per wet day.
Use this as a rough starting estimate, *not* a global measured wet-day rate.
Replace it with regional wet-day counts when available.

```text
P = local monthly normal (mm); D = actual days in this month
p = clamp(P / (12.4 × D), 0.01, 0.80)            (no ordinary rain if P = 0)
memory = 0.30 (0.30 + p / 4 for monsoon stations)
q = (1 - memory) × p + memory × wetYesterday + pulse × min(p, 1 - p)
if uniform draw in [0,1) < q:
    precipitation = P / (D × p) × U(0.250, 1.750)
else:
    precipitation = 0
```

`wetYesterday` is 0 or 1. At fixed `p` without a pulse, the long-run wet
fraction tends to `p` because both terms average to `p` before weighting.
This lengthens wet spells and breaks most in locally wet months. Using `p`, not today's
`q`, to set intensity lets wet spells accumulate. The expectation is
approximately the normal, not a quota the last week must fill.

Two effects contribute to `pulse`:

- Bangkok and Singapore share a wet/dry disturbance:
  `clamp(0.8 × previous + U(-0.080, +0.080), -0.2, 0.2)`.
  The local monthly profiles carry seasonality. The pulse makes clusters of
  rainy days more or less likely without prescribing an onset date.
- With an upwind link, add `0.25 × transmission × (upwindWetYesterday -
  upwind p)`. A wet day upwind of a ridge is less influential than on a plain.

**Bangkok in September:** `343.6 / (30 × 12.4) = 0.924`, capped at `p = 0.8`.
After a wet day with a +0.10 pulse, `q = 0.40 + 0.50 + 0.02 = 0.92`.
A draw of 0.62 gives rain. At intensity 1.20 the amount is
`343.6 / (30 × 0.8) × 1.20 = 17.18 mm` (17.1 mm in fixed point).
January's `p` is only about 0.063. In Singapore, **December** is much wetter
than February (333.1 vs 104.9 mm), consistent with the wet and dry phases
of the northeast monsoon. A single Southeast Asia summer multiplier would
miss this distinction. Seasonal wind reversal is implicit in these normals;
the prototype does not solve atmospheric pressure or circulation.

### Gulf of Mexico hurricanes

Roll **once for the basin**, not once per coastal cell. Doubling map
resolution must not double the number of hurricanes.

Derivation from NOAA/NHC [Atlantic HURDAT2](https://www.nhc.noaa.gov/data/#hurdat)
([file used](https://www.nhc.noaa.gov/data/hurdat/hurdat2-1851-2025-092326.txt)):
filter 1991–2020 fixes to status `HU` in the inclusive box 22–30°N,
87–97°W. Group by storm ID, count each storm in the month of its first
qualifying fix and count distinct UTC dates with qualifying fixes. This box
approximates part of the Gulf; these are **encounters**, not genesis or
landfall counts. `HU` means [hurricane strength](https://www.nhc.noaa.gov/climo/),
at least 64 knots maximum sustained wind.

| First encounter | Jun | Jul | Aug | Sep | Oct | Nov | Other months |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Storms in 30 years | 1 | 7 | 7 | 10 | 6 | 1 | 0 |

On an idle September day, start a regional hurricane with probability
`10 / (30 years × 30 days) = 1.11%`. Of 32 storms, 14 had one qualifying
date, 12 had two and 6 had three. On day two roll `18/32` to continue;
on day three roll `6/18`; then end. The game does not draw tomorrow's
outcome today. This compresses distinct dates into consecutive days and
disallows overlapping episodes, slightly reducing simulated counts.

In the full Earth grid, open-water cells inside the encounter box receive
the storm rainfall floor throughout the episode. This is regional exposure,
not a storm track. Coastal cells use the separate Louisiana draw below.

Nine storms also had a qualifying fix in 27–30°N, 89–91°W. At episode start,
use `9/32` to flag Louisiana exposure for this episode. In that case the
New Orleans profile receives a baseline minimum 30 mm/day of rain. The floor
changes by 7% per degree of local climate shift (limited to ±5°C), a rough
moisture proxy, not a prediction of intensification. This deliberately
adds a small wet bias because the normals already include historical storms.
It is a gameplay stress case, **not** a city strike probability or wind,
storm-surge or track model. Coastal exposure could interrupt port operations
without closing every port on the Gulf.

### Snow, drought, floods and temperature extremes

Use one bucket of soil water and one snowpack per cell. All amounts are mm
of water equivalent, **not snow depth**. Initial soil is 75 mm; snow is zero.

```text
at or below 0°C: all precipitation becomes snow; otherwise it becomes rain
melt      = min(old snowpack, 2 × max(0, temperature °C))
snowpack  = old snowpack + new snow - melt
available = old soil + rain + melt
loss      = min(available, max(0, 1 + 0.1 × temperature °C))
soil      = min(150, available - loss)
runoff    = available - loss - soil
```

For example, with 145 mm soil, 16 mm old snow, +5°C and 20 mm rain,
10 mm melts. The day ends with 6 mm snow, 150 mm soil, 1.5 mm evaporation
and 23.5 mm runoff. **Water balances:** `145 + 16 + 20 = 6 + 150 + 1.5 + 23.5`.
Yesterday's snowfall can therefore cause today's flood risk even if the rain
alone would have been manageable.

| Game signal | Trigger | Possible game consequence, not applied by the demo |
| --- | --- | --- |
| Snowstorm | At least 10 mm new snow water in a day | Slower freight; heavy snowfall proxy, not a wind-based blizzard |
| Flood risk | At least 20 mm runoff in a day | Check exposed infrastructure and defenses |
| Agricultural drought | Soil below 30 mm for 14 consecutive days | Crop stress during the growing season |
| Heatwave / cold snap | Local anomaly at least +5°C / at most -5°C for three days (±2°C for tropical examples) | Cooling or heating demand, worker exposure |

Dry-soil days reset when soil recovers, not automatically on the first rain.
These thresholds are game signals, not official warnings or drought indices.
For instance, very dry soil after a normal dry season need not mean famine.
An eventual crop model should check water demand and irrigation.

## Cost and path to world coverage

At roughly 200 km per side, an equal-area mesh needs about
`510 million km² / 40,000 km² ≈ 12,750` cells including oceans. Budget
**1 ms per simulated day** for this kernel on a development desktop and no
steady-state managed allocations. Work is linear in cell count with one
upwind link per cell; storage is two daily buffers plus static profiles.
There is no 30-day future buffer.

The demo warms up for 30 steps and times 365 more with 12,750 repeated
profiles. A local Release run took about **190 ms for the year** (~0.52 ms/day)
with 0 managed bytes allocated on the calling thread in the timed loop.
This is a smoke measurement, not a cross-machine guarantee: profiles are
shared and cached, and it excludes loading, province aggregation, networking
and rendering. Repeating stations measures throughput, not global accuracy.

To use this in a campaign:

1. **Prepare data offline.** Aggregate [ERA5](https://cds.climate.copernicus.eu/datasets/reanalysis-era5-single-levels-monthly-means?tab=overview)
   temperature, precipitation and prevailing winds onto an equal-area mesh.
   Use daily records for wet-day frequencies, extremes and spell lengths.
   Derive ridge exposure and seasonal upwind links from terrain and winds.
   Separate ocean from land before using soil or crop rules. Precompute
   province overlap weights; a political border must not redirect a storm.
2. **Run once per calendar day** under `SimEngine.Game`, not in the UI.
   Seed or spin up soil and snow for the chosen starting season. Save the
   current buffer, date, regional signals, active episode and all three RNG
   states through the engine's save mechanism. Hash static profiles and their
   ordering. Today the standalone demo reproduces runs from a seed only.
3. **Expose consequences.** Aggregate rain, snow and exposed area to provinces.
   Keep severe local hazards visible even when the provincial average is low.
   Use daily state for calculations and publish completed changes for news.
4. **Separate long-term change.** If the emissions model later supplies a
   regional warming deviation, add only the change relative to the normals'
   reference period. Don't add historical warming twice or make an individual
   storm the automatic consequence of one country's emissions.
5. **Calibrate on many seeds.** Compare monthly totals, wet/dry run lengths,
   snow persistence and hurricane encounter rates with held-out observations.
   The [prototype tests](../tests/SimEngine.Tests/Game/EarthWeatherTests.cs)
   check replay, independence, water balance and broad seasonal behavior;
   they do not establish predictive skill.
