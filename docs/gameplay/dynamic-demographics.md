# Dynamic demographic states

**Playable in Earth Demo:** phases 1–5 and 7. The campaign starts with
21,285,597 residents in 65 provinces. Births and deaths settle monthly;
survivors age on January 1. [Inspect a square in Stride](../../src/SimEngine.Game.Ui.Stride/README.md#inspect-population)
or use `pop 10.75 59.91` in the console (longitude first).

**Deferred:** phase 6 has an [interface only](#splitting-regrouping-and-integration).
The ledger can process explicit transfers, but battles do not change civilian
control and migration has no automatic rules. The Finnmark example below
uses synthetic inputs, not a live war.

Start with one age distribution
per populated province. Split it only when people in part of that province
come under different administration, control or population rules. Keep the
new group while that difference matters, then combine it with a compatible
group. Never simulate a population pyramid per square kilometre.

Use **demographic group** in code and the UI to distinguish this accounting
unit from a political state, `SimulationState` and a `.state` data file.

## The Finnmark acceptance scenario

These are fixture numbers, not census figures. Finnmark starts with 75,000
residents, 13,500 of them under 15. Finland occupies a strip extending 10 km
inland. The depth is descriptive: the changed territory, not a radius around
a unit, selects the cells. Their **current** population sums to 10,000.

| Moment | Norway controls here | Finland controls here | Legal administration |
| --- | ---: | ---: | --- |
| Before occupation | 75,000 | 0 | All 75,000 in Finnmark |
| Occupation | 65,000 | 10,000 | Still all 75,000 in Finnmark |
| Occupied strip has 300 births, 100 deaths, 500 residents flee to the remainder | 65,500 | 9,700 | All 75,200 in Finnmark |
| Norway liberates the strip | 75,200 | 0 | All 75,200 in Finnmark |
| **Alternatively**, Finland annexes it into Lapland | 65,500 | 9,700 | 65,500 in Finnmark; 9,700 added to Lapland |
| Integration into Lapland completes | 65,500 | 9,700 | No further change |

The table excludes Lapland's prior residents and other changes. At the first
split, the strip gets about 1,800 children using Finnmark's age shares.
We cannot reconstruct a local baby boom **before** that split. Births **after**
the split belong to the occupied group. Liberation adds its surviving cohorts
back, not the original 10,000. Annexation preserves those same cohorts while
changing which province reports them. Neither event moves a resident.

## Separate the four questions

| Question | Authority | When it changes |
| --- | --- | --- |
| Where do people live? | Immutable population grid plus campaign distribution changes | Growth, deaths, migration and resettlement |
| Who legally administers this location? | Province boundaries and country ownership | Treaty, annexation or administrative reform |
| Who controls it now? | Settled territorial control, independent of ownership | Confirmed occupation or liberation |
| How old are the residents, and which birth and death rates apply? | Demographic group and its rate profile | Monthly settlement, jurisdiction or rate change |

Keep the [territory layers](map-and-territory.md#borders-in-layers) independent.
Neither a grid cell nor a group grants sovereignty. A group can cover
disconnected patches. Country population means legal residents through
province ownership; show *controlled*, *occupied abroad* and *under foreign
control* separately. Never add controlled and legal totals together.

## Starting point and pilot

- [Earth Demo](../../src/SimEngine.Game/data/README.md#earth-demo) has 65
  Nordic provinces, the Eurostat 2021 grid, guards and connected transport.
  Use it for the first playable experiment. Original Finnmark belongs to
  Norway here; the separate Norway pilot has a Finnmark faction and no grid.
- [Earth Real](../../src/SimEngine.Game/data/README.md#earth-real)
  has a global WorldPop 2025 grid but **only Oslo** as a province. Use it
  for load, lookup and rendering benchmarks. Keep unassigned cells visible
  and outside sovereign totals; never assign them to Oslo or the nearest
  country. Keep Earth Real in preview mode until it has an explicit coverage
  policy and suitable administrative data.
- Earth Demo uses its assigned grid and national Eurostat age profiles.
  Earth Real remains visual only. Settlement labels never seed residents.
  The scenario clock can start in 2000; do not present
  either dataset as observations from that year. Record the chosen baseline
  year and age source in the pack. Changing start date alone is not a
  historical demographic reconstruction.
- [GroundControlSystem](../../src/SimEngine.Game/Military/GroundControl/GroundControlSystem.cs)
  tracks contacts and defended positions, not occupied polygons. A unit
  crossing the border, a supply interruption or a battle result is **not**
  an annexation. Test with explicit territory fixtures before connecting a
  real control producer. Do not infer ownership from unit proximity.

## Data model

Keep the feature opt-in in `SimEngine.Game`. Packs without it retain
the existing [monthly net growth](../../src/SimEngine.Game/Population/Growth/PopulationSystem.cs).

| Record | Minimum persistent information |
| --- | --- |
| Group | Stable campaign ID, origin province, current administrative province, controller, status, creation date, integration credit, age counts and fractional carries |
| Population distribution | Stable cell keys, initial weights from the pack, sparse changes to weights and group membership, subdivision totals needed to reproduce rounding |
| Campaign | Next group ID, last applied territory revision, outstanding changes if any, rule versions and baseline identity |
| Derived, not independently editable | Group total, annual age bands, province and country totals, tile indexes and map colours |

Use 101 non-negative whole-person counts, ages 0–99 and 100+, **no sex
split**. Use checked 64-bit totals and wider intermediates for proportional
products. At 4,596 groups, 101 64-bit counts each cost about 3.54 MiB
before indexes, carries or object overhead. Do not allocate one entity per
cell. Do not keep a growing chain of parent groups: retain the original
province through splits and retire that distinction on final integration.

Use the existing `PopulationComponent` as the published province total for
[PopulationVariables](../../src/SimEngine.Game/Population/PopulationVariables.cs)
and economy consumers. In cohort mode it is a projection, not a second
growth source. Rebuild it from groups after load. A change of controller
alone must not trigger income or population changes through `Owns`.

### Initial assignment

Run `dotnet run -c Release --file tools/NordicAssignment.cs` from the repository
root. The tool writes `artifacts/nordic-assignment/coverage.csv` (all provinces)
and `cells.csv` (one row per mapped census cell,
sorted by EPSG:3035 east and north). Pass `-- <directory>` to change the output.
`centre_candidates` lists covering provinces;
`dry_overlap_m2` lists `province_id:area` pairs separated by `|` for coastal
assignments. The tool stages the fitted `nordic.csv.gz` alongside the reports.
See [Earth Demo](../../src/SimEngine.Game/data/README.md#earth-demo) for installation.
Settlement markers and movement barriers are not inputs.

Open `review.html` in the same directory to explore `review.csv` offline against
Earth Demo's dry land and province borders. Filter by reason, drag to pan,
scroll to zoom or select a row to see the source and destination squares.
The map embeds the data at generation time; it does not edit the pack.

For Earth Demo only, if the centre falls over mapped water, intersect each
province with physical land, densify edges to at most 0.01 degrees, project
to equal-area EPSG:3035 and measure overlap with the original 1 km square.
Assign the entire cell to the largest positive dry area, breaking exact ties
by lowest province ID. Mark one candidate `coastal` and several
`coastal-multiple`. This estimates jurisdiction, not a new residence or
walkable location. Point or edge contact alone does not count. Store an anchor
inside the winning overlap.

For no-overlap cells, consider dry land within 5 km of the original centre.
Only fit when exactly one province qualifies. Pick an interior point within
50 m of the minimum radial distance, still within 5 km. Validate the anchor
against both original geographic layers.

Freeze the resulting populated squares. For every remaining source, reuse
an existing anchor and province in the nearest populated square, with no
distance or jurisdiction limit. Rank by squared centre-to-centre distance
in EPSG:3035, then east, north, province ID and source key. `review.csv`
records these moves and square distances; `cells.csv` records distances
to actual anchors. A moved source cannot attract further moves.
Preserve the source key even when several records share a display square.
These are offline Earth Demo rules, not runtime repair heuristics.

1. In an offline pack step, index grid cells by starting province and tile.
   Use native Eurostat kilometre coordinates or WorldPop degree tile and
   local cell index. Never use camera coordinates, colour pixels or the
   order in which files happened to load.
2. Use cell centres for the first pass. Resolve a centre exactly on a shared
   edge by lowest stable province ID. Report conflicting interiors, coastal
   centres over water and uncovered cells with their resident totals.
   Correct them explicitly or keep them unassigned; never silently discard
   them. A blocked walking route is not evidence that nobody lives there.
3. Sum assigned residents once. Ignore settlement labels, including named
   centres already counted inside a larger urban footprint. Reconcile
   assigned plus unassigned totals to the grid. The Nordic extract contains
   21,285,597 mapped residents; the census's non-geolocated records are
   already excluded.
4. Allocate each province total to age counts from a dated profile. Prefer
   official single-year regional counts, then an explicitly identified
   national profile. Eurostat's three broad bands alone do not tell us how
   many people turn 67 next year. If only bands exist, use a documented
   within-band reference distribution, not invented local precision.
   Use synthetic profiles only in fixtures. Review sources and licences
   before importing. Require explicit profiles for gameplay-enabled packs.

## Splitting, regrouping and integration

**Phase 6 deferred.** [IDemographicTerritoryObserver](../../src/SimEngine.Game/Population/IDemographicTerritoryObserver.cs)
is a draft contract only. No producer, subscriber or scheduled system is
registered. A future adapter will map confirmed boundaries to demographic
cell IDs, including all source records sharing a fitted square. Unit
positions and contested fronts alone must not trigger demographic changes.

Process a batch of **final changed locations** with a monotonically
increasing territory revision. Coalesce repeated changes to the same
location before allocating people. Ignore duplicates, reject gaps until
resynchronised, and apply the batch atomically. A partial cell follows its
centre for the pilot. This approximates the residents affected, not the
military border itself.

| Transition | Action |
| --- | --- |
| First partial occupation | Detach the selected residents and their location references. Keep administration and origin. Set the new controller and occupied status. |
| Continued advance | Add newly controlled residents to an existing compatible occupied group. Do not restart its history. |
| Partial withdrawal | Split only the returning share using the **current occupied** age distribution. Rejoin the original province's compatible group. |
| Whole group changes hands | Change its status and controller in place if possible. A third controller inherits the current population, not a fresh sample from the original province. |
| Annexation or treaty | Change administration for the affected area once. Preserve origin, age counts and geography. Start integration in the receiving province. |
| Liberation before annexation | Merge with the compatible home group, or restore it if the whole province was occupied. A reversal after annexation requires a legal boundary change too. |
| Empty area | Change territory only. Retire an empty group after all transfers settle. Keep the territory mapping so later settlement uses the correct jurisdiction. |

Group occupied patches by origin, current province, controller, status
and applicable policy regime, not unit, day or contiguous polygon. Keep
policy **identities**, not current numerical rates, in this key. A national
rate change should not split a province. For simultaneous changes, sort by
source group, destination key and cell ID before allocating new IDs. Reuse
the same occupied group for an advance of 1 km per day over 100 days.

**Proposed integration default:** 60 completed months under the receiving
administration with uncontested control. This is a tunable pilot rule,
not a historical claim. Occupation alone never starts the timer. Pause
during renewed occupation, resume on restoration and reset on a new legal
destination. Keep separate intake batches by annexation month so new arrivals
do not inherit an almost-completed timer. Merge a completed batch only into
a compatible local group. If none exists, it becomes the local group.
If a treaty creates a permanent province, it gets its own local group.
Integration combines accounting; it does not change citizenship, erase
ages, relocate residents or imply cultural assimilation.

### Exact transfers

Read all source counts from a pre-change snapshot. For `M` of `N` residents
leaving a group with age counts `A[i]`:

1. Assign `floor(M * A[i] / N)` to each age. Give leftover people to the
   largest integer remainders, breaking ties by ascending age. Handle zero
   and whole-group moves without division.
2. For multiple destinations, first reserve the combined outgoing cohorts
   once. Allocate each destination in stable order from the remaining
   reserve using the same rule. Give the final destination the balance.
   Never sample multiple transfers independently from the original counts.
3. Subtract and add identical vectors. Partition fractional accounting
   carries rather than copying them; combine them at merge and settle
   whole units at the next month boundary, never during a border change.
   Keep the integration clock separate from demographic remainders.
4. Check every age count and total before commit. Neither input ordering
   nor save/load may generate extra people. Partial retakes cannot recover
   finer age detail than the source group holds.

## Geography, growth and migration

The grid supplies **distribution weights**, not another running population
total. Keep a group-to-tile index with sparse local overrides. Unchanged
areas reference the pack. A group may span several tiles and a tile may
contain several groups. Make a location eligible for new settlement even
when its original count was zero or its tile was omitted.

For an exact integer distribution use stable ordered weights. If a block of
cells runs from cumulative weight `a` to `b`, with total weight `W` and
population `P`, its allocation is:

```text
floor(P * b / W) - floor(P * a / W)
```

Use this first across tile portions and then within a portion. Adjacent
allocations sum exactly, unlike rounding every cell independently. Cache
prefix sums for lookups. Reject positive populations with no allocation
weight; a first arrival supplies an explicit destination. A zero-weight
cell receives nothing from proportional growth.

- **Ordinary growth:** change the group total only. Resolve cell counts
  lazily for inspection, rendering or a territorial change. No monthly
  world scan and no save delta for each growing cell.
- **Split or merge:** freeze current integer allocations before changing
  membership. Preserve unaffected tile portions as blocks with their
  existing allocations. Rebase affected portions on their actual counts,
  not their original census weights. A merger must not redistribute people
  from a fast-growing occupied strip to the rest of Lapland. Compact blocks
  only if the current cell counts stay identical.
- **Migration:** validate the available count and destination before
  debiting anything. Materialise the two affected portions, subtract at
  origin and add at destination, then use those counts as future weights.
  Within one group, no cohort changes. Between groups, move the same
  age vector at both ends. For an evacuation, leave zero weight at the
  abandoned location until resettlement. Movement of civilians is not a
  military unit order.

Start with a simple reference implementation that materialises an affected
group at boundary changes. Compare its results against the indexed version
before optimising. No boundary operation should depend on all 32.8 million
occupied WorldPop cells.

## Calendar, births and deaths

`PopulationSystem` settles each crossed month boundary, including in long
steps. The legal owner's [rates](../../src/SimEngine.Game/data/README.md#earth-demo)
apply to opening counts. The birth remainder belongs to the group; each
death remainder stays with its age bucket, even at year end. Both use
units of 1/12,000,000 person. `PopulationVariables.ProvinceAges` exposes
immutable settled counts. `VitalStatisticsEvent` reports births and deaths
even when the net change is zero. The local census grid remains immutable.

Use one authoritative population writer. Settle confirmed territorial
changes at a fixed daily boundary; settle age and vital rates monthly.
On a shared boundary, close the elapsed month under the previous rules,
apply the territory batch, then validated migration, then integration and
the next period's rates. Record effective dates. Never grant a month of
integration on the day of annexation. For the pilot use the closing
jurisdiction for the elapsed month's rates; do not charge two full months
when a front moves mid-month.

- Apply age-specific deaths to opening counts, age survivors and put
  births into age zero last. Use annual births per 1,000 residents, not
  fertility per woman. Carry fixed-point remainders across months. Do not
  also run net growth for these provinces.
- For the first implementation, age survivors once on a fixed annual
  boundary, oldest first, folding age 99 into 100+. This deliberately
  approximates birthdays. Do not move one twelfth of a shrinking cohort
  every month: that leaves people behind after a year.
- Expose settled age counts for other systems to read. Those systems own
  working-age and pension eligibility rules and calculations. Demographics
  neither stores age thresholds nor publishes eligibility totals.
- Publish changed province totals after the batch.
  Use scheduler read/write dependencies for same-tick consumers. A completed
  change event is for observers, not a way to feed another system earlier
  in the same tick.

## Engine, saves and multiplayer

1. Extend [WorldCatalog](../../src/SimEngine.Game/Worlds/WorldCatalog.cs)
   and pack validation with an opt-in demographic feature. Include the
   grid bytes, assignment index, age profiles, rules and algorithm version
   in the gameplay content hash for opted-in packs. Verify the baseline
   on join and load. A grid filename or year alone is not an identity.
2. Seed groups in [GameWorldSeeder](../../src/SimEngine.Game/Seeding/GameWorldSeeder.cs)
   before the ground-unit early return. Register the writer and state
   section codec in [GameDefinition](../../src/SimEngine.Game/GameDefinition.cs)
   before either return path. Keep the simulation free of Akka. Commands
   enter through the existing deferred command bus at tick boundaries.
3. Use `SimulationEngine.Save()` and `Load()`. Save a self-contained
   campaign delta against the immutable installed pack, never a chain of
   previous saves. Store groups, carries, IDs, integration dates, revision,
   changed memberships and distribution overrides. Keep legal/control
   boundary changes with their owning system. Do not embed the original
   59 MiB WorldPop file or regenerate groups from initial data on restore.
4. Per changed tile, compare encoded sizes of sorted sparse overrides
   and a compressed replacement tile. Write the smaller with a format tag.
   Omit baseline-identical tiles; support newly inhabited tiles. Preserve
   zero overrides and rounding anchors. Reject invalid indices, duplicate
   membership, missing group IDs, negative counts or inconsistent totals.
   Rebuild derived indexes and totals before the first resumed tick.
   Old-save migration is out of scope; current-version round trips and
   mismatched-baseline rejection are required.
5. `GameSessionActor` remains the sole authority. Extend `SessionSnapshot`
   and `SessionStreamUpdate` with versioned dynamic summaries, group
   changes, removals and changed tile portions. Send a consistent snapshot
   to late joiners; resync on revision gaps. Keep static data local. Both
   single-player and multiplayer read `SessionStateCache`, never the engine.
6. In Stride, distinguish baseline from campaign population. Show current
   cell count, legal province, controller, group age pyramid and integration
   status. Label the pyramid as a **group estimate**, not measured ages for
   the clicked cell. Invalidate affected visible texture pages only; when
   hidden, defer painting until requested. A console inspection should
   report the same values.

## Delivery and acceptance gates

Earth Demo 1.5.0 starts with 65 groups, 244,905 source records and
21,285,597 residents: Norway 5,380,985, Sweden 10,439,811 and Finland
5,464,801. These are game geography totals, not official national totals.
The v3 section saves regime membership, group IDs, the next ID, ages,
fractional carries, integration clocks and the territory revision against
the installed baseline. Growth alone writes no cell overrides. Changed
32 km tiles use the smaller of sorted overrides and a Brotli-compressed
replacement. Campaign squares use negative IDs encoding their grid location;
the loader checks their centres against dry land. Earlier save versions
are not migrated.

The Earth Demo continuation fixture saves an occupation and a separate
annexed intake after 59 qualifying months. It compares the next 24 monthly
settlements with uninterrupted play, including integration at month 60.
Territorial inputs in this fixture are synthetic, not military control.

`PopulationVariables.ProvinceDistribution` returns a settled snapshot.
`ResidentsAt(east, north)` and `Squares()` combine sources sharing a fitted
kilometre square within that province. The engine indexes 32 km tiles and
resolves counts on demand.

The [server projection](../../src/SimEngine.Server/Actors/DemographicProjection.cs)
sends a demographic revision with each update, but sends age
cohorts only for changed groups and source overrides only for changed tiles.
An empty tile replacement restores its pack weights. Group removals retire
old IDs. A fresh subscription or revision gap receives a full campaign
snapshot, not the census grid. [Both clients](../../src/SimEngine.Client/CampaignPopulation.cs)
combine the cached revision with local assignments, summing all contributions
to a fitted square. Stride defers painting while the layer is hidden.
Joining a game still requires being in the lobby.

In Stride, enable **Population** and select land. The campaign layer shows
current counts; the readout compares the selected square with the local
baseline and shows each contributing group's legal province, controller,
integration and estimated age profile. In the console, use
`population <longitude> <latitude>` (alias `pop`) for the same readout,
or `province <id|name>` for the campaign total. Static-only packs retain
their baseline map. The adapter for military control remains deferred.

Migration is a ledger placeholder, not a scheduled system. Explicit moves
can refill known empty cells. Moves and border changes currently rebase
whole affected groups; tile-local updates and selecting new destinations
during gameplay remain future work.

In the [ten-year run](../../tests/SimEngine.Tests/Game/DemographicSeedingTests.cs)
from January 2000 to January 2010, fixed 2021 rates yielded 2,214,549 births
and 2,029,324 deaths, ending at 21,470,822 residents without migration.
One long step and 120 monthly steps produced identical age counts.
This is a simulation check, not a historical estimate.

| Phase | Acceptance criteria |
| --- | --- |
| 1. Pure group ledger and synthetic Finnmark fixture | Run both branches in the table, partial retakes, third-party occupation, empty and whole-group transfers. Check every age and cell before and after a border-only change. |
| 2. Nordic assignment and seeding | Produce a coverage report by province, including coastal exceptions. Assigned plus unassigned matches source. A pack without the feature retains existing growth. |
| 3. Calendar, births and deaths | Run 10 years with fixed inputs. Verify monthly birth/death accounting, fractional carries in small groups, annual ageing into 100+ and no duplicate growth. |
| 4. Distribution and migration | Move residents within and between groups, evacuate and repopulate a previously absent tile. Verify exact totals after growth and subsequent split/merge. |
| 5. Persistence | Round-trip sparse and dense changes, occupied groups and month 59 of integration. Compare the next 24 months with uninterrupted play. A growth-only save has no per-cell changes. |
| 6. Territory adapter (deferred) | Replay 100 daily advances, shuffled inputs, duplicate revisions and repeated withdrawal. Group count follows distinct regimes and pending integrations, not the number of moves. Connect real control only when it supplies settled boundaries. |
| 7. Replication and UI | Compare [host, observer, late subscription and reload](../../tests/SimEngine.Server.Tests/DemographicReplicationTests.cs) over in-process and TCP transports. Check [synthetic splits, moves, annexation and integration](../../tests/SimEngine.Tests/Game/DemographicMapTests.cs) against the ledger. |

**Remaining performance work:** benchmark against the same scenario with the feature
off. Measure normal tick, daily frontier batch and month-end p50/p95/max,
allocations, peak memory, save bytes, load time and update bytes. Use the
65-province pilot, a synthetic 4,596-province world and a stress run with
10,000 active groups. Track touched cells, tiles and groups per operation.
Idle ticks must do no demographic scans. Growth should scale with groups
times 101 ages, not map resolution. Benchmark a long oscillating front and
a large one-off treaty separately. If either stalls the clock, index or
stage the work before enabling it by default; do not drop people, merge
different jurisdictions or let frame rate decide simulation results.

**First review point:** stop after the synthetic fixture. Show the before
and after pyramids, exact population ledger, group count and measured cost
of the 100-day advance. This tests whether temporary groups earn their cost
before importing age data or building a territorial-control UI.

### First review: synthetic Finnmark

The [reference ledger](../../src/SimEngine.Game/Population/DemographicLedger.cs)
uses exact cell counts, explicit vital changes and an explicit integration
completion, not simulated rates or a running integration clock. The
[fixture](../../tests/SimEngine.Tests/Game/DemographicLedgerTests.cs) uses
100 strip cells of 100 residents each. Each receives three births, loses
one resident aged 100+ and sends five survivors to the remainder.

| Age | Opening residents per age | After liberation per age |
| --- | ---: | ---: |
| 0 | 900 | 1,200 |
| 1–14 | 900 | 900 |
| 15–94 | 750 | 750 |
| 95–99 | 0 | 0 |
| 100+ | 1,500 | 1,400 |

The ledger matches both branches above. Liberation returns two groups to
one. With 1,000 existing Lapland residents, annexation keeps three groups
until integration leaves two: Finnmark 65,500 and Lapland 10,700.

One warmed Release run measured 4.19 ms total for 100 single-cell advances
(41.3/47.6/95.4 microseconds p50/p95/max; 714,888 bytes allocated on the
calling thread). The same occupied group survived all 100 advances. Reversing
them restored one group and every opening age count. These are ledger calls
only, excluding assertions, not a full simulation or world-scale benchmark.
