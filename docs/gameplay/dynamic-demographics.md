# Dynamic demographic states

**Implementation plan, not current gameplay.** Start with one age distribution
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
| How old are the residents, and which rules apply? | Demographic group and the applicable laws | Monthly settlement, jurisdiction or law change |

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
- Both grids are currently visual. Neither the grid nor settlement labels
  seed the simulation. The scenario clock can start in 2000; do not present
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
| Derived, not independently editable | Group total, annual age bands, province and country totals, eligibility, tile indexes and map colours |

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
   carries rather than copying them; combine and normalise them at merge.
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

## Calendar and laws

Use one authoritative population writer. Settle confirmed territorial
changes at a fixed daily boundary; settle age and vital rates monthly.
On a shared boundary, close the elapsed month under the previous rules,
apply the territory batch, then validated migration, then integration and
the next period's laws. Record effective dates. Never grant a month of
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
  every month: that leaves people behind after a year. If annual eligibility
  jumps matter in play, benchmark staggered birthday buckets separately.
- Laws define working and pension ages independently. Count eligible
  residents by summing the relevant ages. Eligibility is not employment
  or payment. Apply legal-owner law during occupation by default; require
  explicit occupation rules for exceptions. Annexation switches jurisdiction
  without waiting for demographic integration. Grandfathering needs separate
  entitlement data, not an inferred age threshold.
- Publish changed province totals and derived eligibility after the batch.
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

| Build in order | Demonstrate before continuing |
| --- | --- |
| 1. Pure group ledger and synthetic Finnmark fixture | Run both branches in the table, partial retakes, third-party occupation, empty and whole-group transfers. Check every age and cell before and after a border-only change. |
| 2. Nordic assignment and seeding | Produce a coverage report by province, including coastal exceptions. Assigned plus unassigned matches source. A pack without the feature retains existing growth. |
| 3. Calendar and laws | Run 10 years with fixed inputs. Verify birth/death accounting, age 100+, small groups, pension law changes and no duplicate growth. |
| 4. Distribution and migration | Move residents within and between groups, evacuate and repopulate a previously absent tile. Verify exact totals after growth and subsequent split/merge. |
| 5. Persistence | Round-trip sparse and dense changes, occupied groups and month 59 of integration. Compare the next 24 months with uninterrupted play. A growth-only save has no per-cell changes. |
| 6. Territory adapter | Replay 100 daily advances, shuffled inputs, duplicate revisions and repeated withdrawal. Group count follows distinct regimes and pending integrations, not the number of moves. Connect real control only when it supplies settled boundaries. |
| 7. Replication and UI | Compare host, remote client and late joiner through split, migration, annexation, save/load and integration. Verify no stale readouts or double counting when layers change. |

**Real-time gates:** benchmark against the same scenario with the feature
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
