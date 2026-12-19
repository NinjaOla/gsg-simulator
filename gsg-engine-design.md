# GSG Simulation Engine — Design Document

## Overview

A grand strategy game simulation engine in C#. The engine is a class library — no rendering, no UI. Consumers (a game, test harness, or headless benchmark) call `Step()`, the engine advances one tick, and state is consistent when it returns. Rendering is a third-party concern that reads engine state.

The engine knows it's a GSG — provinces, countries, armies, wars are first-class concepts — but the initial implementation of each is minimal and grows incrementally.

---

## Architectural Decisions

### Simulation as a Class Library

The engine exposes state and an event bus. A renderer reads state directly or subscribes to events. The engine does not define a renderer contract — that's the consumer's problem. Whether the game snapshots, locks, or double-buffers for its render thread is outside engine scope.

### Time Model: `TimeProvider` + `DateTimeOffset`

The engine uses `System.TimeProvider` (.NET 8+) as its time abstraction. A custom `SimulationTimeProvider` subclass controls simulation time. All dates are `DateTimeOffset` — no custom calendar. The framework already handles leap years, variable month lengths, and all calendar math.

Tick resolution is a configuration choice. An hourly game advances by `TimeSpan.FromHours(1)`, a daily game by `TimeSpan.FromDays(1)`. Monthly/yearly advances use `AddMonths()`/`AddYears()` which respect real calendar boundaries.

```csharp
public class SimulationTimeProvider : TimeProvider
{
    private DateTimeOffset _currentTime;

    public SimulationTimeProvider(DateTimeOffset startDate)
        => _currentTime = startDate;

    public override DateTimeOffset GetUtcNow() => _currentTime;

    public void Advance(TimeSpan delta) => _currentTime += delta;
    public void AdvanceMonths(int months) => _currentTime = _currentTime.AddMonths(months);
    public void AdvanceYears(int years) => _currentTime = _currentTime.AddYears(years);
}
```

`FakeTimeProvider` from `Microsoft.Extensions.TimeProvider.Testing` is available for unit tests out of the box.

### Tick Scheduling on Real Calendar

Systems declare a cadence (every tick, daily, weekly, monthly, quarterly, yearly). The engine compares the previous and current `DateTimeOffset` to decide whether a system runs — checking actual calendar boundaries, not modulo arithmetic.

```csharp
TickCadence.Daily     => curr.Day != prev.Day || curr.DayOfYear != prev.DayOfYear
TickCadence.Weekly    => ISOWeek changes
TickCadence.Monthly   => curr.Month != prev.Month || curr.Year != prev.Year
TickCadence.Quarterly => quarter changes
TickCadence.Yearly    => curr.Year != prev.Year
```

**Cross-rate dependencies:** When a daily system feeds into a monthly system, the state design must include explicit accumulator fields — the daily system adds to an accumulated value, the monthly system consumes and resets it. This is a data design concern, not hidden engine behavior.

### Determinism

Required for replay, multiplayer lockstep, and save/load verification.

- **No `float`/`double` in game state.** IEEE 754 results vary across CPUs, JIT versions, and build configurations. Use `decimal` for economy, `int`/`long` with fixed-point scaling for performance-critical paths.
- **No unordered iteration.** `Dictionary` does not guarantee enumeration order. If processing order has side effects, results become non-deterministic. Use ordered collections or iterate by sorted ID.
- **Seeded PRNG.** A deterministic random source passed through the simulation context. Same seed + same inputs = same outputs.

### Threading

The tick boundary is a hard synchronization barrier — all systems must complete before the clock advances. Parallelism is *within* a tick, not across ticks.

**System-level parallelism:** Systems declare what state they read and write. The engine builds a dependency graph at startup. Systems with no overlapping read/write sets run in parallel batches.

**Data-level parallelism:** Within a system, per-province calculations that only touch local state can be parallelized. The system author opts into this; the engine doesn't force it.

### Entity Model

The engine provides a unified component-based entity store. **Everything is an entity** — provinces, countries, armies, wars, trade routes. A province is just an entity with a `ProvinceComponent` attached; there is no separate "province collection." Entity relationships (e.g., `province --Owns--> country`) live in a labeled directed graph keyed by `EntityId`.

Component storage is typed-per-component: one `Dictionary<EntityId, T>` per component type, paired with a `SortedSet<EntityId>` mirror for deterministic ascending iteration. Components are value types (`struct`) so aliasing is impossible and snapshotting is trivial. No ECS framework — plain C#.

`ProvinceId` remains a strongly-typed marker, but by convention its `.Value` matches the underlying `EntityId.Value` of the province entity it refers to. This keeps pathfinding and adjacency APIs type-clear while letting them share a single id space.

### World Loading

World data (provinces, adjacency) is loaded at runtime from GeoJSON to support modded worlds. The loader is abstracted behind `IWorldLoader`; the concrete implementation uses **NetTopologySuite 2.6.0** (BSD-3). Adjacency is derived from a snapped-segment hash (1e-7° grid) rather than NTS `Touches`, because Natural Earth polygons are not watertight and `Touches` systematically misses real borders. Coordinates are lat/lon projected to a 3D unit sphere for renderer consumption via `SphereProjection`.

Mods provide their own GeoJSON files — the engine doesn't care whether the world is Earth or fantasy.

### Pathfinding

The engine provides A* on the province adjacency graph. The cost function is pluggable — the game defines movement costs. Costs are integer (no floats in search state), and the open set is keyed by `(F, G, ProvinceId.Value)` so equal-cost ties resolve deterministically. The heuristic is optional; passing `null` degrades A* to Dijkstra, which is what ships today. A fixed-point great-circle heuristic using the `CentroidLatE6`/`CentroidLonE6` fields populated by the loader is planned for Phase 1c — deferred until per-edge movement costs exist so admissibility can be verified.

### Save/Load

Full simulation state serialized to JSON. All entities, components, relationships, and current date. JSON chosen for human readability, moddability, and debuggability.

### Modding

Data mods via JSON files (world overrides, starting state, events). Code mods via C# inheritance — game systems are non-sealed, mods can subclass and register replacements. The formal mod loading/discovery system comes later, but the architecture supports it from the start.

### What's Engine vs. Game Scope

| Engine scope | Game / mod scope |
|---|---|
| World loading (GeoJSON via interface) | Specific map files |
| Province graph + adjacency | What provinces "mean" in gameplay |
| Entity/component store | Component type definitions and logic |
| Entity relationships (labeled graph) | Which relationships exist |
| Tick scheduling on real calendar | System implementations |
| SimulationTimeProvider | Start date, tick resolution |
| Event bus (pub/sub) | Event types and game reactions |
| A* pathfinding on graph | Cost functions |
| Deterministic PRNG | What randomness is used for |
| Save/load (full state JSON) | Additional save metadata |
| System dependency resolution + parallel batching | Which systems exist |

| Outside engine scope | Why |
|---|---|
| Renderer contract | Consumer's problem — read state or subscribe to events |
| Modifier stacking | Game design concern — lives in game systems |
| UI / input | Third-party renderer handles this |

---

## Phase Plan

### Phase 0 — Foundation ✅

The skeleton everything else builds on.

- Solution structure: `SimEngine.slnx` containing the `SimEngine` class library + `SimEngine.Tests`
- `SimulationTimeProvider` wrapping `TimeProvider` with advance methods
- `SimulationEngine` — the tick loop, system registration, cadence scheduling
- `ISimulationSystem` interface — cadence, execution order, read/write declarations
- System dependency graph — topological sort at startup, parallel batch execution
- `IEventBus` — publish/subscribe for cross-system communication
- Deterministic seeded PRNG (`Xoshiro256**` with `decimal` output, no `float`/`double` in game state)
- Strongly-typed IDs (`ProvinceId`, `CountryId`, `EntityId` as `readonly record struct`)

### Phase 1 — World & State

The map and things on it. Split into three ships to keep the state model decoupled from the geometry library decision, and the loader decoupled from pathfinding optimisation.

#### Phase 1a — State layer ✅

The in-memory model, with zero new dependencies. Tests use a programmatic `WorldBuilder` to construct synthetic worlds, so none of 1a depends on a real GeoJSON loader.

- **Unified entity store.** Provinces are entities — not a parallel collection. `EntityStore` holds typed per-component stores (`ComponentStore<T>` backed by `Dictionary<EntityId, T>` for ref access via `CollectionsMarshal`, plus a mirrored `SortedSet<EntityId>` for deterministic ascending iteration). Components are structs. `ProvinceId` is a strongly-typed marker whose `.Value` matches the underlying `EntityId.Value` for any province entity.
- **`ProvinceComponent`** — name, `Terrain` enum (Land/Sea modeled from the start), centroid as signed int microdegrees. No floats in game state. Neighbors live in `AdjacencyGraph`, not on the component — single source of truth.
- **`AdjacencyGraph`** — `FrozenDictionary<ProvinceId, ImmutableArray<ProvinceId>>`, immutable after build. Handles sparse `ProvinceId` values; neighbors within each entry are sorted ascending so iteration is deterministic.
- **`AStarPathfinder`** — integer-only Dijkstra with optional admissible heuristic. `SortedSet` open set keyed by `(F, G, ProvinceId.Value)` so equal-cost paths resolve deterministically across 100+ repeated runs.
- **`RelationshipGraph`** — labeled directed multigraph of entity relationships. `SortedDictionary<(EntityId, RelationshipLabel), SortedSet<EntityId>>` outbound + mirrored inbound index for O(log n) reverse lookups. `RelationshipLabel` is an enum (engine reserves 0–999; game code starts at 1000).
- **`SimulationState`** — root container holding `EntityStore`, `RelationshipGraph`, and `AdjacencyGraph`. Threaded into `SimulationContext` as an `init` property so systems access it via `ctx.State`. `SimulationEngineOptions.InitialState` lets callers hand a pre-built state to the engine.
- **`WorldBuilder`** — programmatic world construction used by tests, procedural games, and (in 1b) as the canonical "seeds → state" routine invoked by loaders.
- **`SphereProjection`** — lat/lon to unit-sphere helper. Uses `double` intentionally: renderer-only, never fed back into game state, never participates in determinism-sensitive math.
- **`IWorldLoader`** — interface + `ProvinceSeed` + `WorldLoadResult` shipped as a stub. Concrete implementation deferred to 1b.
- **State keys** — `CoreStateKeys` (`state/entities`, `state/relationships`, `state/adjacency`) and `ComponentStateKeys.Of<T>()` generic helper that caches per closed generic. Systems declare reads/writes via these so the Phase 0 dependency scheduler stays unchanged.

#### Phase 1b — Real world loader ✅

The geometry library decision and the GeoJSON pipeline. Gated on the state layer so we could commit to a library without churning the state model.

- **Geometry library**: **NetTopologySuite 2.6.0** + `NetTopologySuite.IO.GeoJSON 4.0.0` (BSD-3). Added to `Directory.Packages.props`; central package management keeps versions pinned.
- **`GeoJsonWorldLoader`** — `IWorldLoader` implementation under `State/Loading/GeoJson/`. Reads a GeoJSON `FeatureCollection` in file order, resolves province names via a `name → name_en → name_alt → adm1_code` fallback chain, computes centroids with NTS and quantizes to `int` microdegrees with `MidpointRounding.ToEven`.
- **Adjacency-from-shared-edges** — `SharedEdgeAdjacencyBuilder` uses a snapped-segment hash (1e-7° grid, `~1 cm`). NTS `Touches` was rejected because Natural Earth is not watertight; the hash approach correctly connects provinces whose border coordinates differ by a few units in the 7th decimal place. A T-junction pre-pass handles the case where one polygon has a mid-edge vertex that the neighbour doesn't. Three-way segment collisions (data quirks) deterministically pick the first two owners.
- **`WorldLoaders`** — composition helper (`LoadIntoState`) that drives the seed → `WorldBuilder` → `SimulationState` pipeline, replaying adjacency edges in a canonical `ProvinceId 1..N, b > a` order so the result is byte-identical across runs regardless of `FrozenDictionary` enumeration order.
- **Determinism boundary** — NTS `double` math stays inside the loader; only `int` microdegrees and `(ProvinceId, ProvinceId)` edges cross into game state.
- **Test assets** — `src/SimEngine.Game/data/packs/test-worlds/worlds/grid4/grid4.geojson` (handcrafted 2×2 grid) and `src/SimEngine.Game/data/packs/earth/worlds/germany_admin1/germany_admin1.geojson` (16 Bundesländer curated from Natural Earth, ~311 KB). Integration test asserts ≥ 10 internal borders, mean degree 2–7, and byte-identical determinism on repeated loads. Reproduction command documented in `src/SimEngine.Game/data/README.md`.
- **Terrain** — every loaded province is `Terrain.Land`. Sea provinces come from a separate dataset (future phase).

#### Phase 1c — A* heuristic ✅

Haversine / fixed-point great-circle heuristic for `AStarPathfinder`, enabling true A* on continent-scale maps rather than Dijkstra.

See `docs/phase-1c-astar-heuristic-spec.md` for the detailed spec and implementation plan.

- **Admissibility constraint** — the heuristic must never overestimate *any* edge cost. Admissibility analysis is deferred until per-edge movement costs exist (Phase 4 — Military). Shipping the heuristic before costs are defined would risk silently non-optimal paths.
- **Integer formulation** — compute approximate great-circle distance from centroid microdegrees stored on `ProvinceComponent`. Use fixed-point arithmetic (no `double` in pathfinding state); scale to the same unit as edge weights.
- **`HaversineHeuristic`** — an engine-owned heuristic implementing `PathfindingDelegates.Heuristic`. `SimEngine` defines when it is valid to use; `null` continues to give Dijkstra.
- **Benchmark** — a `SimEngine.Benchmarks` project (BenchmarkDotNet) showing Dijkstra vs. A* on a full 4 500-province world graph. Gate on performance before committing to the heuristic complexity.

### Phase 2 — Console Host ✅

A playable harness. No rendering contract in the engine — this is a separate consumer project that reads state and subscribes to the event bus, exactly as a real game would. Doubles as a manual test tool and the place every future phase gets plugged in for eyes-on validation.

- **New project**: `src/SimEngine.ConsoleHost/SimEngine.ConsoleHost.csproj` — `Exe` output, references `SimEngine`, added to `SimEngine.slnx`. `Spectre.Console` pinned in `Directory.Packages.props`.
- **Determinism boundary** — the console host sits *outside* determinism-sensitive code. Spectre does its own `double` math for layout; none of it feeds back into `SimulationState`. The seed used for `NewGame` is explicit and logged so runs are reproducible.
- **Main menu** — Spectre `FigletText` title + `SelectionPrompt<string>`: **New Game** / **Load Game** / **Quit**. Load is disabled (greyed) until Phase 3 ships save/load.
- **New Game flow** — chained Spectre prompts:
  - World selector (`SelectionPrompt`): `grid4` (synthetic 2×2), `germany_admin1` (16 Bundesländer). World asset paths resolved from the `data/` content folders for now; a proper content search path lands with modding.
  - Start date (`TextPrompt<DateTimeOffset>` with default `1836-01-01`).
  - PRNG seed (`TextPrompt<ulong>` with default `0` → auto-generated; shown back to the player).
  - Build via `WorldLoaders.LoadIntoState` → construct `SimulationEngine` → transition into the game loop.
- **Game loop UI** — Spectre `Layout` split:
  - Header panel: current date, tick count, world name, province count.
  - Scrollback: recent events from the engine event bus + command output.
  - Footer: input prompt.
- **Command REPL** — parsed with a small command table, not `SelectionPrompt`, so typing is fast:
  - `help` — command list.
  - `step <n>` / `step day|week|month|year` — advance ticks. Shows a Spectre `Progress` bar for long runs.
  - `date` — current simulation date.
  - `provinces` — `Spectre.Table` of id, name, terrain, neighbor count.
  - `province <id|name>` — detail panel: component values, centroid, neighbors as a `Tree`.
  - `path <a> <b>` — A\* query, prints route as a breadcrumb and cost.
  - `adjacency [id]` — adjacency graph stats or one province's neighbors.
  - `events [n]` — tail of the last `n` published events (default 20).
  - `save <file>` / `load <file>` — stubbed with a `not yet implemented` notice until Phase 3.
  - `quit` — back to main menu.
- **HeartbeatSystem** (ships with the host, not the engine) — a monthly-cadence `ISimulationSystem` that publishes a `HeartbeatEvent` so `step 400` produces visible scrollback even before Phase 4 lands real game systems. Proves cadence scheduling, event bus, and the rendering path end-to-end.
- **Event rendering** — the host subscribes to `IEventBus` once at game start; incoming events are formatted through a small `IConsoleEventFormatter` lookup (one formatter per event type) so future phases plug in display without touching the loop.
- **Exit paths** — `Ctrl+C`, `quit`, and unhandled exceptions all route through a single shutdown that disposes the engine and returns to main menu (not process exit), so a player can start a new run without relaunching.
- **Tests** — `SimEngine.Tests` gains a small `ConsoleHost.CommandParserTests` suite covering the command table. UI layout itself is not unit-tested; manual smoke via `dotnet run --project src/SimEngine.ConsoleHost` is the acceptance gate.

### Phase 3 — Save/Load

Moved early because every subsequent phase needs it for testing and iteration.

**Phase 3 decisions locked up front**
- **System RNG identity** — per-system PRNG state is keyed by a stable save-format identity (for example `SystemKey`), not by a mutable display name or CLR type name. Renaming a system class or changing UI labels must not invalidate existing saves.
- **Versioning policy** — Phase 3 ships with `FormatVersion = 1` and exact-version loading only. Older/newer versions are rejected with a clear compatibility error. Forward migrations and back-compat loaders are a later phase, not hidden scope in the first implementation.
- **Component extensibility boundary** — the save contract is component-section based from day one, with each section identified by a stable component key and handled by an engine-owned registry/codec. Phase 3 only ships codecs for engine-owned components that exist today; mod/plugin component persistence is explicitly deferred until Phase 7.
- **Unknown sections policy** — unknown component sections are rejected in Phase 3. This is intentional while the format is engine-owned and closed-world; the rule can be relaxed later when mod serialization exists.
- **Equality target** — Phase 3 aims for both structural equality after round-trip and byte-stable JSON for equivalent snapshots produced by the same engine version.

- **Save boundary** — save/load only happens at a tick boundary, never mid-tick. `Step()` remains atomic; no partially-applied system work, no pending event queue, and no background serializer work touching mutable state while systems execute.
- **What must be persisted for exact resume** — not just `SimulationState`, but the whole deterministic simulation snapshot: current date, tick number, default tick delta, full entity/component store, relationship graph, adjacency graph, root PRNG state, and per-system PRNG states keyed by stable system identity. Without PRNG state, save/load would break replay equivalence.
- **What is explicitly not persisted** — console UI state, event-bus subscriptions, scrollback, active prompts, and any renderer/host concerns. A loaded game constructs a fresh host session around restored engine state.

- **Phase 3a — Snapshot contract**
  - Add an engine-owned JSON save format under `src/SimEngine/State/Serialization/` (or equivalent) rather than serializing runtime containers like `FrozenDictionary`, `SortedSet`, or `ComponentStore<T>` directly.
  - Define DTOs for the on-disk contract: `SimulationSaveFile`, `EngineSnapshot`, `SimulationStateSnapshot`, `EntitySnapshot`, `RelationshipSnapshot`, `AdjacencySnapshot`, `RandomSnapshot`, plus per-component payload records.
  - Include a `FormatVersion` field from day one. Phase 3 only accepts the current exact version; migration support is deliberately out of scope for the first ship.
  - Store deterministic collections as canonical arrays sorted ascending by id / label so two equivalent saves produce byte-stable JSON regardless of runtime container enumeration quirks.
  - Start with the components that exist today (`ProvinceComponent`) but shape the contract as named component sections backed by an engine-owned registry/codec abstraction so new engine components can be added later without redesigning the file format.

- **Phase 3b — Engine serialization implementation**
  - Add engine APIs for save and load. The engine should own the feature, not the console host: e.g. a serializer/service inside `SimEngine` plus a load path that returns a fully-initialized `SimulationEngine` from a save file.
  - Save captures `SimulationEngine` internals that affect determinism: clock, tick number, engine options needed at resume, root RNG snapshot, and each forked system RNG snapshot keyed by stable system identity.
  - Load rebuilds a fresh `SimulationState`, restores time and RNG state, reconstructs the engine, and validates invariants before the first resumed tick.
  - Validation should reject malformed files early: duplicate entity ids, dangling relationship endpoints, province ids missing matching entities, asymmetric adjacency, unsorted neighbor lists, invalid enum values, unknown component sections, missing required sections, unknown system RNG identities, and all-zero xoshiro state.
  - Keep JSON human-readable, but writer settings must be deterministic: invariant culture, explicit property names, stable ordering of emitted arrays, and canonical property emission so equivalent snapshots serialize byte-identically.

- **Phase 3c — Equality and determinism test suite**
  - Add round-trip tests for a representative world: build state → save → load → assert structural equality for entities, components, relationships, adjacency, date, tick number, and RNG state.
  - Add canonical-output tests: equivalent snapshots saved twice from equivalent engine states must produce byte-identical JSON under the same engine version.
  - Add resume-determinism tests: run `N` ticks, save, continue for `M`; separately reload from the save and run the same `M`; final state and emitted events must match exactly.
  - Add a PRNG-sensitive system test so determinism checks prove random-state restoration, not just structural serialization.
  - Add negative tests for corrupt or incompatible saves (bad version, bad JSON, dangling ids, duplicate ids, invalid RNG snapshot, unknown component section, unknown system RNG identity) with precise exceptions.

- **Phase 3d — Console Host integration**
  - Replace the current stubbed `save <file>` / `load <file>` commands with real wiring to the engine save APIs.
  - Relative paths resolve against a host-owned `saves/` directory; absolute paths still work for tests and power users.
  - `save` reports where the file was written plus a short summary (date, tick, province count, seed/save metadata).
  - `load` disposes the current `GameSession`, constructs a new one from the restored engine, re-subscribes event formatters, and clears/reseeds host-side scrollback.
  - Enable the main-menu **Load Game** entry. Preferred UX: list discovered save files first, with a manual path fallback.

- **Phase 3e — Acceptance gate**
  - Engine unit/integration tests cover serialization mechanics and determinism.
  - Console host command tests cover argument parsing and path handling for `save` / `load`.
  - Manual smoke: start a game, advance several ticks, save, return to menu, load, advance again, confirm date/tick/event flow continue correctly.
  - Phase 4 work does not start until save/load is stable enough to support rapid iteration and deterministic bug reproduction.

**Recommended implementation order**
1. Lock the on-disk DTO contract and `FormatVersion = 1` before adding any public save/load API.
2. Implement component-section codecs/registry for current engine-owned components only.
3. Implement pure state snapshot write/read for `SimulationState` with invariant validation.
4. Add engine snapshot persistence for clock, tick counter, default tick delta, root RNG, and per-system RNGs.
5. Add load-time engine reconstruction that rebinds systems, restores RNG streams by stable system identity, and rejects mismatches before first tick.
6. Finish the engine-side round-trip, negative, and resume-determinism tests before touching the console host.
7. Wire the console host `save` / `load` commands only after the engine API and tests are stable.
8. Run manual smoke last; do not start Phase 4 work on top of a partially-validated save format.

**Phase 3 exit criteria**
- Saving the same logical engine state twice under the same engine version produces byte-identical JSON.
- Loading a saved game reconstructs a valid engine that can advance the next tick without special-case host repair work.
- Resume after save/load is deterministic for both state and emitted events in PRNG-sensitive scenarios.
- Corrupt, incompatible, or semantically-invalid save files fail fast with precise exceptions.
- Console host save/load works against both discovered save files and explicit paths without leaking prior session state.
- The team can use save files as reliable reproduction artifacts for Phase 4+ bugs.

### Phase 4 — Core GSG Domain (minimal)

First game-specific layer. Deliberately small — just enough for a vertical slice.

- Country entity — tag, name, owns provinces via relationships
- Province economy — single "production" value, one number
- Population — one number per province, flat growth rate
- `EconomySystem` (monthly) — provinces produce based on population, countries collect
- `PopulationSystem` (monthly) — growth tick

This is enough to load a real-world map, assign countries, and watch economies tick forward.

### Phase 5 — Military (minimal)

- Army entity — owner, province location, unit count (one unit type)
- Movement — A* on adjacency graph, daily tick to advance along path
- Combat — two armies in same province, strength comparison with PRNG
- `MilitarySystem` (daily)

### Phase 6 — Diplomacy & Wars (minimal)

- War entity — attacker, defender, participants
- War declaration / peace — event-driven state changes
- Province occupation as separate from ownership
- `DiplomacySystem` (daily)

### Phase 7 — Modding & Scripting

- Mod manifest (`mod.json`) + load order + dependency resolution
- Data overrides via JSON (world, starting state, events)
- Code mods via inheritance — subclass systems, register replacements
- Scripted events — JSON-defined conditions and effects
- Relationship traversal for scripted conditions (scope navigation)

---

## Geodata Sources

For real-world maps, the primary dataset is **Natural Earth** (public domain):

- `ne_10m_admin_1_states_provinces` — ~4,500 first-order administrative subdivisions worldwide. Includes ISO codes, country references, names. Lands in the target range for GSG provinces.
- `ne_10m_admin_0_countries` — 258 country polygons with attributes (ISO/FIPS codes, population estimates, region classifications)
- `ne_10m_land` / `ne_10m_coastline` — landmass and coastlines for globe rendering
- `ne_10m_rivers_lake_centerlines` — rivers for terrain/supply considerations
- `ne_10m_populated_places` — ~7,000+ cities with population data

All Natural Earth data is public domain — no licensing concerns for distribution.

Pre-converted GeoJSON is available at `github.com/nvkelso/natural-earth-vector` in the `/geojson/` folder.

**GADM** (Global Administrative Areas) offers higher resolution with 400,000+ administrative areas across multiple subdivision levels, but its license restricts commercial use.
