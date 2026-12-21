# Environmental layers: climate, weather and feedback

**Status: enabled for Earth in `world_admin1` and two Grid 4 test fixtures.**
The [Earth grid](../src/SimEngine.Game/data/README.md#earth-climate) uses 1981–2010 monthly normals
without extra forcing. Moon and Mars are explicitly excluded. Numerical
tuning values are examples unless identified as data.

The **carbon and glaciation** (`climate`) and **enchanted valleys** (`valleys`)
sandboxes are test fixtures, not new-game options.
The console command `weather` lists observed stations;
`weather 10` inspects the climate, source dates, wet odds and draw at one cell.
Stride shows the same public stations instead of its illustrative preview.
Both use the locally loaded surface and longitude for sub-day samples.

The [test profiles](../tests/Fixtures/packs/test-worlds/scenarios) include the small grids, monthly normals,
province intersections, monitored stations, registered rules and producer
bindings. In v1 `bodyId` selects a weather buffer and an optional `region`
restricts a layer. `weightE6` defaults to full strength. A field may change
basin risk only with `basinAggregation: "coastalAreaMean"`. The existing Gulf
model is the one supported basin per body; exposure requires an explicit
coastal flag. `knots[].x` is years for the periodic rule and absolute tonnes
for the stock; `mc` is the signed millidegree response.

The sandboxes start with a doubled stock or an existing deposit. They do not
invent industry, spell orders or economic penalties. A producer calls
`EnvironmentMap.ReportCompleted` once per completed interval with actual
amounts and persists its returned line number. Consumers declare the reads
of `EnvironmentSystem.Exposure` and evaluate it for the province entity.
Standalone runs can pass `onDay` to `EnvironmentModel.AdvanceTo` to accumulate
selected dates without storing a world history. See the
[worked scenarios](../tests/SimEngine.Tests/Game/EnvironmentTests.cs).

## 1. Goal and first playable result

Change the conditions that produce weather without teaching the weather model
about power plants, ice ages or spells. A player should be able to answer:
**what changed here, what caused it, how long will it last, and what can I do?**

The first demonstration uses the same daily weather calculation in two worlds:

- **Earth:** fuel use adds carbon dioxide. The atmosphere retains it, the
  climate responds slowly, and a warmer baseline changes snow, runoff and
  agricultural drought. A separate glacial cycle can reinforce or oppose it.
- **Fantasy:** a spell leaves a local residue. Repeated use can overwhelm
  recovery, cool neighboring valleys, and concentrate rain into heavier events.
  Ending the spell stops new input, not the consequences already in motion.

The test of reuse is that the fantasy case needs **no new branch in the
weather calculation**. Changing a layer's name must not change its physics.
An empty layer set must reproduce the unmodified weather model.

### Starting point

The [weather model](world-weather-model.md) currently has five station profiles.
[EarthWeather](../src/SimEngine.Game/Weather/PredefinedModel/EarthWeather.cs) owns the daily
buffers, regional signals and three random streams. Its state lives in an
object, not a campaign save. [EarthTemperature](../src/SimEngine.Game/Weather/EarthTemperature.cs)
samples a local hour or returns the daily mean. The [Stride overlay](../src/SimEngine.Game.Ui.Stride/WeatherOverlay.cs)
uses a private demonstration seed and an illustrative global background.
Its 512 by 256 texture is not a climate grid.

Start with a small synthetic map with explicit links and normals. Do not wait
for a global dataset. A fluid solver, live forecasts, authoritative hourly
hydrology, complete industry simulation, arbitrary mod code, and a new engine
scheduler are out of scope.

## 2. Ownership and data flow

```text
Actions and other systems        e.g. fuel burned, trees removed, spell cast
             | completed quantities, dated and scoped
             v
Environmental state              e.g. atmospheric stock, ice cover, residue
             | named response curves, at each layer's cadence
             v
Climate for a location           normal + slow shifts + temporary influences
             | one daily weather transition, with seeded variability
             v
Local weather and water          temperature, rain, snow, runoff, hazards
             | area-weighted exposure, period totals and completed facts
             v
Gameplay                         e.g. irrigation, cooling demand, freight
             | new consequences enter a later settlement, never this one
             +---> next eligible environmental update
```

| Owner | Responsibility | Must not do |
| --- | --- | --- |
| `SimEngine` | Clock, schedules, declared dependencies, state extensions, random streams, deferred commands/events and save infrastructure | Interpret a greenhouse gas, planet, province effect or magic rule |
| `SimEngine.Game` | Profiles, inputs, layer state, climate response, daily weather, exposure and game-specific codecs | Depend on Akka, Stride, wall time or UI visibility |
| Producing feature | Decide how much fuel was burned or magic actually used, where and when | Write temperature, force a rain result or count a proposed action as completed |
| Consuming feature | Convert measured exposure into its own outcomes, such as crop yield or energy demand | Mutate the source weather or charge the same damage twice |
| Session and clients | `GameSessionActor` owns the engine; server validates orders and sends permitted views; clients render those views | Run rival authoritative weather models or trust client-supplied environmental totals |

Use one opt-in daily `EnvironmentSystem` in the first version. Its internal
phases have a fixed order and one writer for coupled state. A layer is a
named calculation, **not** an actor, a tick subscription or a system per cell.
Keep independently owned gameplay features as separate scheduled systems.

## 3. What a layer declares

Each world supplies a versioned environment profile. Resolve names and units
once when loading content. A layer definition declares:

| Field | Contract |
| --- | --- |
| `id`, `kind`, `version` | Unique stable source ID, registered rule and rule version. Display text is not identity. |
| Scope | One world, a named region/basin, or a field of cells. Sparse storage is an optimization, not another kind of geography. |
| Clock | Daily, first day of a calendar month, or first day of a calendar year, in UTC. Outputs are held until replaced. |
| Inputs | Allowed completed facts or declared state reads, units, applicable locations and aggregation rule. Distinguish an amount from a rate. |
| State | Initial value, reference value, storage unit, bounds, transition, recovery and any fractional remainder. Stateless rules say so. |
| Output | One or more named weather inputs, response curve, scope weights and limits. No direct changes to downstream features. |
| Explanation | Localized source label, effective date, input value, raw contribution and visibility policy. |

Support three reusable rule kinds first: a periodic curve, a stock with a
lagged response, and a decaying field with optional spread. A new instance
using these rules should be data-only. A new physical process requires a
registered typed rule with validation, persistence and tests. Do not evaluate
arbitrary expressions or invoke C# by name from JSON.

### Spatial contract

- A stable `CellId` identifies a physical location, not a province, texture
  pixel, country or array position in a save. A world may have multiple
  independent bodies; a global source applies to its own body only.
- Precompute cell area, normals, surface, region membership, directional
  neighbors and province intersection areas. Sort by stable IDs. Political
  transfers change who experiences a consequence, not the weather map.
- A global deviation is sampled once per cell, not divided by cell count.
  A **quantity** emitted by a province is split by normalized source weights
  so the distributed total equals the original. Assign rounding leftovers
  by largest fractional remainder, breaking ties by ascending `CellId`.
- A point source uses its containing cell. A field transferring material
  between unequal cells moves amounts, then derives concentration from local
  capacity or area. Never copy a concentration into every neighbor.
- Heat and rainfall *depth* are area-weighted means when reported for a
  province. Flood exposure is the fraction of relevant area above threshold.
  To compute water volume, multiply depth by area before summing. A tiny
  flooded port must remain inspectable even if provincial exposure is small.
- Empty new maps require explicit defaults or an explicit disabled feature.
  No implicit Earth geography, climate or magic on another planet.

## 4. Composition: the weather side of the contract

Expose a small set of quantities with different meanings, rather than one
universal "climate severity" number. Proposed v1 channels:

| Channel | Stored contribution | Applies to | Final bound |
| --- | --- | --- | --- |
| `meanTemperature` | Signed millidegrees C (`mC`) | Seasonal daily mean before local noise | -30,000 to +30,000 mC shift |
| `wetChance` | Signed probability **points** in millionths (`E6`) | Today's conditional wet probability | 0 to 1,000,000 E6 |
| `wetIntensity` | Signed fractional change E6 | Amount on a wet day, not probability | 0 to 4 times baseline |
| `variability` | Signed fractional change E6 | Today's new local temperature noise only | 0 to 3 times baseline |
| `evaporation` | Signed fractional change E6 | Potential water loss before limiting to available water | 0 to 3 times baseline |
| `stormRisk` | Signed fractional change E6 | One eligible basin's episode-start probability | 0 to 1 after scaling |

These are simulation guardrails, not claims about physical limits. Zero is
neutral for every contribution. For a relative channel, sum changes first:
`factorE6 = clamp(1,000,000 + sum(deltaE6), min, max)`. For an absolute
channel, add the sum to the specified base, then clamp once. For storm risk,
floor the factor at zero before multiplying the probability. Never clamp
each source in turn. For example, +50% and -20% intensity yield 1.30 times
the original amount, not 1.20. A +5 percentage point change to 20% wet
chance yields 25%, not 21%.

Apply scope weights to each named contribution, aggregate in ordinal source
order, use checked wide intermediates and convert to the weather unit only at
the boundary. Round new fixed-point conversions to nearest, ties to even;
keep the existing kernel's integer truncation where already defined. Preserve
remainders for rates that would otherwise disappear. Invalid input is an
error; hitting a documented physical limit is a reportable outcome.

Use existing [`Variable<T>` and `Modifier<T>`](../src/SimEngine/Systems/Variable.cs)
for entity-scoped reads and named contributions. Inherit their dependency
metadata and duplicate-source checks. A cell buffer isn't an entity store:
compile the same channel semantics into lists of active sources for the
daily loop. Do not construct a new modifier graph for every cell or invent
fake province IDs to pass to a variable.

### Where the calculation changes

1. Resolve normal, seasonal interpolation and existing regional signals.
   Apply mean shifts **once**. Keep the resulting climate separate from
   yesterday's stochastic anomaly. Otherwise a permanent +2 C shift would
   feed back into its own persistence every day.
2. Calculate the existing autoregressive weather anomaly, scaling only the
   fresh innovation. Keep the previous and upwind anomaly coefficients
   unchanged. A layer cannot make the recurrence unstable by increasing
   yesterday's multiplier.
3. Compute the wet probability from the original normals, prior wetness,
   upwind conditions and monsoon pulse. Add wet-chance points before the
   draw. Scale the original conditional amount after the draw, **not** its
   denominator. Increasing wet frequency must not silently reduce intensity.
   A month with zero normal precipitation stays dry unless the profile
   explicitly supplies a wet-day amount for newly possible rain.
4. Roll hurricane starts once per basin after applying basin risk. A cell
   effect needs an explicit basin aggregation rule to affect this roll.
   Neither extra cells nor weather layers create extra attempts. Preserve
   existing episode duration, exposure and precipitation-floor rules.
5. Partition rain and snow, melt, evaporate and calculate runoff from the
   **final daily mean**. Use adjusted evaporation before the water-availability
   cap. Check conservation against the [daily water balance](world-weather-model.md#snow-drought-floods-and-temperature-extremes).
6. Keep two distinct departures: unusual weather relative to the adjusted
   climate, and exposure relative to the reference climate. Existing
   heatwave/cold-snap counters use the stochastic anomaly. Report absolute
   temperature and threshold exposure separately so sustained warming can
   increase cooling demand even on an otherwise ordinary day.

Do not apply a global warming bonus to the daily mean *and* again to the
hourly solar offset. Do not infer a direct increase in all storms from CO2.
That requires a separate, calibrated relationship for the relevant hazard.

## 5. Inputs from other systems and ordering

**Report a measured result, not an instruction to change the weather.** A
player orders a plant to run; the production system validates resources,
settles generation and reports actual combustion. A rejected order or an
idle plant contributes nothing. Imported electricity is not counted again
at the consumer. Use separate facts for actual removal and avoided emissions.

Proposed logical input record:

```text
(worldId, producerId, settlementId, inputKind, scopeId, completedAtUtc, quantity)
```

`inputKind` fixes the unit and legal direction, e.g. `co2.emittedTonnes`,
`co2.removedTonnes`, `corruption.depositedUnits`. Quantities are integral
amounts, not a rate repeated per receiving tick. `settlementId` identifies
a monotonically increasing line number within the producer's output for that
world. Assign numbers in stable scope order, not worker completion order.
Reject duplicates in the inbox and IDs at or below the producer's last
consumed number. Completion times must not go backward in line-number order.
This bounds replay tracking to a high-water mark per producer plus pending
lines. Aggregate before publishing, at most one line per producer, input
kind, location and settlement interval. Validate at the producer boundary.
Content binds each input to its owner; unknown bindings fail at load time.

### One explicit feedback delay

Use the existing [deferred bus](../src/SimEngine/Events/DeferredEventBus.cs)
for completed facts. An engine-lifetime subscriber records them in the
environment's **persisted inbox**, not directly in layer state. Install it
once after creation or load, as with [narrative subscriptions](../src/SimEngine.Game/Narrative/NarrativeSystem.cs).
Do not republish from the handler. Never rely on parallel publication order.

At a tick crossing into UTC date `D`:

1. The engine validates and applies queued commands, then runs due systems.
2. Environment takes only previously delivered inputs completed **before**
   `D 00:00 UTC`. Sort and reduce by owner, scope, completion time and stable
   line ID. Move quantities into the owning layer's accumulator exactly once.
3. Update due layers using the previous committed fields. On January 1,
   close the previous year and month before resolving today's climate.
   Monthly layers consume the prior month's accumulated quantities, not the
   current day's new activity. Hold outputs of layers that are not due.
4. Resolve influences, advance daily weather once, and publish today's
   exposure state. Downstream scheduled systems can read those declared
   state keys in the same tick. Publish facts for completed hazard changes.
5. After all systems finish, the engine flushes events. New inputs go to
   the inbox for a later boundary. News cannot drive same-tick calculations.

**Boundary example:** a result completed January 31 at 23:00 is eligible on
February 1. A result completed exactly February 1 at 00:00 becomes eligible
for daily settlement February 2 and monthly settlement March 1. A producer
reporting a finished period at midnight must use this same convention; do
not backdate a fact to bypass the delay.

The [dependency graph](../src/SimEngine/Systems/SystemDependencyGraph.cs)
must see `Environment -> Exposure -> Consumers`. Consumers that both depend
on weather and produce emissions publish completed amounts at tick end;
the environment does **not** also read their just-written production keys.
Renaming a buffer "yesterday" without separating the scheduler keys does not
break a cycle. Climate feedback internal to Environment uses previous and next
buffers; swap after all cells finish.

### Temporal resolution

| Game clock | Environmental settlement | Temperature delivered |
| --- | --- | --- |
| Hourly or sub-day | Once on crossing UTC midnight; no new daily draws between boundaries | Current whole UTC hour, longitude and surface response |
| Daily | Once per date | Adjusted daily mean, **zero hourly substeps** |
| Multiple days in one step | Walk crossed dates in order, including month/year boundaries | Final day's mean plus explicit period aggregates if requested |

Normalize simulation dates to UTC. [TickScheduler](../src/SimEngine/Time/TickScheduler.cs)
returns a Boolean, not a count of missed days. World setup must use a UTC
origin for the daily cadence. A multi-day tick cannot reconstruct other
systems' unreported intraday activity. Compare games only for the same
time-stamped inputs available before their cutoffs. Do not promise equivalence
for different player decisions or production schedules.

Seed the opening day once from the profile's initial state, without consuming
a fictional prior month. Store `lastSettledDate`; loading, pausing, rendering
or querying the same date never rerolls it. No forecasts. An hourly visual
sample is derived; only the fixed-point daily result is authoritative in v1.

## 6. Reference layer designs

### A. Glacial cycle: predictable, independent of weather

A scenario supplies a year offset, a period and a periodic curve. For a
simple deterministic example use a piecewise linear curve through the
following points, interpolated in integer arithmetic:

| Years into cycle | 0 | 40,000 | 80,000 | 90,000 | 100,000 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Temperature deviation (mC) | 0 | -2,000 | -6,000 | -3,000 | 0 |

At each year boundary take the nonnegative remainder of
`initialPhaseYears + yearsSinceScenarioStart` divided by the period.
Subtract the curve value at the normals' **reference phase**, not necessarily
the campaign's starting phase. At phase 60,000 with reference phase zero the
shift is -4 C. The curve can cool and warm; its endpoints must meet.

Keep phase separate from calendar dates: an Earth-like scenario can start
late in a cycle without representing a date 100,000 years away. A test world
may compress the cycle into 100 years. Neither example is an orbital model
or a prediction of the next real glaciation.

Optional later feedback: sustained summer snow increases ice coverage, which
raises reflectivity and reduces absorbed heat in the **next** interval.
Track ice separately from daily snowfall. Configure this only against a
forcing curve that does not already include that ice feedback.

### B. Greenhouse gases: fast inputs, slow response

Separate **air quality** (local exposure to pollutants) from **greenhouse
forcing** (a global change in heat retention). Clean local air and a warming
world can coexist. A UI percentage can summarize one of these, never serve
as the source of truth for both.

The first Earth profile models CO2 alone. A deliberately small monthly model:

```text
stock'       = stock + emitted - verified removals - modeled net uptake
ratio        = stock' / reference stock
target_mC    = sensitivity_mC × log2(ratio)
response'    = response + (target_mC - response) / responseMonths
```

Use tonnes of atmospheric CO2, not tonnes of elemental carbon. In a fixed
atmosphere the stock ratio equals the concentration ratio. Calibrate the
reference to the normals' period; store the initial stock and initial response
separately. Positive reference and resulting stocks, and response time at
least one month, are required. Specify uptake explicitly, even when zero.
Reject infeasible removal claims before settlement. No removal may be claimed
twice by industry and the modeled sink.

Represent the response curve as versioned, content-hashed integer lookup
knots with linear interpolation; no platform-dependent logarithm in the
authoritative loop. Include exact knots at reference and doubling. Bound the
curve at its documented endpoints and report saturation, not a capped stock.
Carry the signed division remainder across months.

**Example:** a fixture has twice the reference stock, sensitivity 3,000 mC
per doubling, initial response zero and a 120-month response time. Target
warming is +3 C. Month one adds only `3,000 / 120 = 25 mC`. Month two
uses the remaining 2,975 mC gap. If net emissions fall to zero while the
stock stays doubled, warming continues toward that target; it does not
reset. These are illustrative parameters, not a calibrated Earth projection.

Future gases need their own stock, lifetime and response. Combine individual
forcing estimates before one shared heat response, or use independently
calibrated temperature contributions, **not both**.

### C. Corruption: sparse, local, recoverable

Example content shape, not an existing parser or a complete schema:

```json
{
  "id": "magic.dark_corruption",
  "kind": "decayingField",
  "version": 1,
  "scope": "cell",
  "cadence": "daily",
  "input": "corruption.depositedUnits",
  "capacityUnitsPerCell": 1000000,
  "decayE6": 10000,
  "spreadE6": 200000,
  "atCapacity": {
    "meanTemperatureMC": -8000,
    "wetChanceE6": -100000,
    "wetIntensityE6": 500000,
    "variabilityE6": 800000
  }
}
```

For an equal-area example, apply eligible deposits, decay 1% of the result,
then redistribute 20% of what remains to linked neighbors. Compute all
outgoing transfers from the same snapshot before applying any arrivals.
Retain exports in a cell with no valid neighbors. Capacity normalizes
strength, `min(1, stock / capacity)`; excess stays in the stock and prolongs
recovery, rather than disappearing. Apply strength linearly to each output.
For decay and export, keep separate integer remainders per source cell:
`amount, remainder = divrem(stockAtStage * rateE6 + oldRemainder, 1,000,000)`.
Apply the same largest-remainder rule as province emissions to distribute the
export. This lets even a single remaining unit decay eventually. Clear its
rate remainders when the cell empties; these are fractions of a proposed
transfer, not additional material. Retire empty entries after all arrivals.

**Worked day:** A starts with 400,000 units, receives 100,000, loses 5,000
and exports 99,000 equally to B and C. Closing stocks: A 396,000; B and C
49,500 each. A contributes -3.168 C, -3.96 percentage points of wet chance,
+19.8% wet-day intensity and +31.68% noise amplitude. The 495,000 units still
exist. B cannot forward its new arrivals until tomorrow. Stopping casts
leaves a visible recovery period.

This profile produces **fewer but heavier** wet events; it does not guarantee
a storm or instant crop loss. A different fantasy world could bind the same
rule to a restorative effect with opposite signs.

## 7. An inspectable outcome

Suppose a cell has a +3.0 C normal, +0.4 C maritime deviation, +0.8 C
greenhouse response, -1.5 C glacial deviation, -3.168 C local corruption
and a final +0.2 C weather anomaly. The sum is **-0.268 C**, rounded to
**-0.3 C** at the daily weather boundary. Without corruption it is +2.9 C.
For the same illustrative 12 mm precipitation, one case adds to snowpack
and the other delivers liquid water. That timing difference can matter more
to a farm than the annual mean.

An inspector should show the source rows, units, dates, final rounding or
clamp, and whether a value is an observed result or a probability. Show
the changed rain odds separately from the daily draw. Keep hidden causes
private; a player may see an unexplained anomaly instead of a hostile spell's
source. Generate detailed breakdowns on demand from the committed inputs,
not by rerunning weather or retaining every cell's entire history.

## 8. Registration, saves and multiplayer

- Gate the feature in [GameDefinition](../src/SimEngine.Game/GameDefinition.cs).
  An absent feature registers no extra system, required codec or RNG key.
  Existing non-environment saves and their content hashes must remain valid.
- Load and validate the profile before starting a session. Reject duplicate
  IDs, unknown channels or versions, inconsistent units, missing references,
  invalid periods, nonmonotonic knot positions, invalid weights, and a missing
  location-to-cell mapping. Report file, layer ID and field. Do not silently
  disable an invalid layer.
- Use `SimulationState.GetOrCreateExtension<T>()` and an engine-registered
  `IStateSectionCodec` following [NarrativeState](../src/SimEngine.Game/Narrative/NarrativeState.cs).
  Move mutable prototype state into per-world state; do not store it on a
  shared definition or assume a newly constructed weather object is restored.
- Save the model version, last settlement, current weather and water buffers,
  regional signals, episode state, stocks, responses, residuals, sparse
  fields, held outputs that cannot be reconstructed, inbox, pending totals
  and any consumed-line tracking. Persist each additional RNG stream's
  actual state; restoring only the initial seed loses its position.
- Stable system and stream IDs, canonical cell order, ordinal source order,
  sorted sparse keys and fixed draw counts make replay independent of thread
  timing. New layers must not consume existing weather draws. Rebuild derived
  caches without advancing the clock or RNG. Reject incompatible or corrupt
  sections before resuming.
- Include the profile, grid, normals, lookup tables, source bindings and
  enabled features in the shared [content hash](../src/SimEngine.Game/ContentHasher.cs).
  Clients load static data locally. Use the same gateway for single-player
  and multiplayer. Replicate permitted dynamic summaries and dated changes
  through the session cache, never server actor references or hidden inputs.
  Keep the standalone preview labeled and separate from authoritative mode.

## 9. Cost targets and scope limits

Compute world contributions once, region contributions once per region, and
sparse updates only for occupied cells and their immediate neighbors. Keep
the last contribution between scheduled updates. Use dense reusable arrays
for daily weather and compact spatial indices. Do not allocate a map of
source names per cell or publish an event per weather sample.

For `N` cells, `E` active transfer edges, and `I` new input lines, target
`O(N + E + I log I)` per day for a bounded set of channels and region
memberships. Cache sorted static topology. One extra 32-bit field costs
about 204 kB at 51,000 cells; avoid duplicating global fields at that scale.

Measure 12,750 and 51,000 cells in Release, including ordinary days, month
and year boundaries, and 0%, 1% and 100% sparse coverage. Report median and
p95 time, steady-state allocations, save size and replication bytes separately.
Compare against the same kernel without layers on the same hardware. Aim
for no steady-state managed allocations in the dense numerical loop and
under 25% added cost for global-only layers on ordinary days. These are
proposed targets, not measurements or a commitment to a grid resolution.

## 10. Delivery gates

1. **Pure model:** agree on units, limits, input timing, reference climate
   and test fixtures. Introduce the neutral composition point in the existing
   daily calculation. No UI, save or default-game changes.
2. **Connected sandbox:** exercise all three rules on synthetic cells with
   known inputs. Demonstrate snow versus rain, a closing carbon ledger and
   passive recovery after the last spell. Add an on-demand explanation.
3. **Opt-in campaign:** register authoritative state, ingestion, scheduled
   settlement, codecs and content validation together. No enabled game that
   cannot save and resume. Connect a real producer and consumer only when
   their own units and settlement rules are defined.
4. **Clients and scale:** expose summaries in console and Stride, measure
   throughput, and compare distributions against reference data before
   expanding coverage. Never promote the illustrative texture to input data.

### Acceptance scenarios

| Scenario | Required observation |
| --- | --- |
| Disabled / neutral | Disabled games retain prior saves and RNG keys. With identical profile, seed and draws, neutral inputs reproduce the baseline daily sequence. |
| Conflicting layers | Reversing registration order produces the same result. Opposing changes cancel before clamping. Duplicate source IDs fail startup. |
| External activity | Rejected order contributes zero. A completed amount is counted once, including when saved after event flush but before settlement. A duplicate line is rejected. |
| Clock boundaries | Hourly and daily runs with identical eligible input histories agree at daily boundaries. Leap day, January 1 and a multi-day step settle every crossed date once. Daily mode performs no hourly integration. |
| Glacial timing | Increasing and decreasing curve sections, nonzero start phase, wraparound and reference subtraction give the specified values. |
| Atmospheric lag | Reference stock is neutral at equilibrium. Doubling yields the worked first month. Sub-unit changes accumulate. Zero new emissions do not erase the stock. |
| Sparse transport | The three-cell example balances exactly. Isolated cells retain exports. No same-day second hop. Unequal areas and rounding preserve total amount. |
| Weather feedback | Crossing freezing changes snow versus liquid water. Dry soil limits evaporation. Climate offsets never re-enter the stochastic recurrence. Basin count is independent of cell count. |
| Persistence and replay | Save mid-episode and mid-recovery; restored state, subsequent outputs and random streams match an uninterrupted run with parallel batches on or off. |
| Multiplayer and inspection | Two authorized clients see matching public results. A hidden source stays hidden. Opening a tooltip, changing camera or switching client cannot change the next day. |

### Decisions still needed before adding real-world feedback

- Which carbon stock, uptake and response calibration belong to the
  reference period of each Earth scenario?
- Where do the coarse land intersections need higher-resolution normals?
- Which impacts are public, delayed or secret, and which gameplay feature
  will first consume exposure? Until decided, keep the sandbox opt-in and
  report measured quantities rather than inventing economic penalties.

### Release measurements on repeated station normals

Run `dotnet run -c Release --file tools/EnvironmentBench.cs`. The following
run used an AMD Ryzen 7 5800X, Linux and .NET 10. Each case runs 20 windows
after three warmups, sampling 32 ordinary days, January 1 and February 1 per
window. Times are median/p95 microseconds for daily model advancement, not
engine scheduling, event delivery, saving or rendering. Coverage is the
initial fraction occupied in a paired-neighbor field. `0%` has only the two
global rules. The baseline uses the same map and weather without layers.

| Cells | Layers | Ordinary us | Month us | Year us | Alloc B/day | Save B | Wire B |
| ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 12,750 | none | 338/688 | 323/648 | 328/675 | 0 | 10,857,366 | 1,494 |
| 12,750 | 0% | 371/481 | 345/388 | 372/557 | 0 | 10,860,744 | 3,049 |
| 12,750 | 1% | 532/1,053 | 506/1,017 | 536/1,096 | 0 | 10,893,840 | 3,900 |
| 12,750 | 100% | 2,110/2,293 | 2,238/2,274 | 2,279/2,339 | 0 | 14,156,154 | 3,900 |
| 51,000 | none | 1,258/1,304 | 1,225/1,245 | 1,237/1,257 | 0 | 43,455,609 | 1,494 |
| 51,000 | 0% | 1,459/1,547 | 1,340/1,363 | 1,462/1,486 | 0 | 43,465,865 | 3,049 |
| 51,000 | 1% | 2,102/2,167 | 2,001/2,056 | 2,103/2,146 | 0 | 43,597,507 | 3,900 |
| 51,000 | 100% | 9,097/10,006 | 9,838/10,876 | 9,485/9,968 | 0 | 56,678,971 | 3,900 |

Save size includes the engine and environment section on opening day, not a
populated campaign. Wire size is the incremental encoded update for **four**
stations, not the grid. Allocations are measured on the advancing thread
after the first two steps. These synthetic results do not establish geographic
coverage or validate any real-world forcing calibration.
