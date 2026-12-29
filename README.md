# gsg-simulator

A grand strategy simulator in C# that keeps the simulation separate from the
interface. The [console](src/SimEngine.Game.Ui.Console) and [Windows Stride
globe](src/SimEngine.Game.Ui.Stride/README.md) connect to the same server
protocol. Neither client runs its own copy of the simulation.

Play as a country or spectate. The console supports province inspection,
pathfinding, optional PNG maps and save/load. In Stride you can inspect
physical geography and infrastructure worldwide, or command ground units
in the Nordic packs. AI country controllers are not implemented.

## Quick start

Install the [.NET 10 SDK](global.json) (10.0.400 feature band or later in
10.0). Run from the repository root:

```sh
dotnet run --project src/SimEngine.Game.Ui.Console
```

Choose **Single player → Minimal Demo**, accept the date and seed prompts, then
choose **Quick start** and select Norway or spectate. For the full lobby,
choose **Open lobby** instead. Press **C** to select a country, **E** to
edit host settings and **S** to start as host.

In the running console, **Space** toggles pause, **+ / -** changes speed and
**Esc** opens the menu. Start typing a command or press **Enter** first.

| Try on Minimal Demo | Result |
| --- | --- |
| `help` | List commands and aliases. |
| `countries` or `country NOR` | Inspect ownership counts and treasury balances without changing control. |
| `province 3`, `adjacency 3`, `path 3 32` | Inspect the local map and find a route between provinces. |
| `pop 10.75 59.91`, `province 921` | In Earth Demo, inspect a cell near Oslo (longitude first) or the whole province's current population. |
| `step 24` or `step day` | Advance one day in a new game while paused, if debug commands are enabled. |
| `events` | Read recent simulation events, including income collection. |
| `map 1600` | Render and open a PNG (requires PNG rendering enabled). |
| `save demo`, `load demo` | Save or reopen a game through the server. Loading returns to a lobby. |

PNG rendering is off by default. To enable `map` (`m`), configure the
[Six Labors license](src/SimEngine.Rendering/SimEngine.Rendering.csproj) and run
`dotnet run --project src/SimEngine.Game.Ui.Console -p:EnablePngRendering=true`.
For Earth maps, fetch the [marine overlay](src/SimEngine.Game/data/README.md#marine-regions-eez-overlay)
before building. The renderer and its tests (`dotnet test tests/SimEngine.Rendering.Tests`)
still require the license, including when building the full solution.

For the graphical client on Windows, run
`dotnet run --project src/SimEngine.Game.Ui.Stride -- --small`.
To explore a different map, choose **Single player**, click **World** to
cycle the packs, then **Open lobby**. Stay a spectator to inspect the map,
or claim a country with **Left/Right** and **Enter**. Press **S** to start.
See the [Stride guide](src/SimEngine.Game.Ui.Stride/README.md#map-modes-and-layers)
for layer switches, zoom levels and orders.

### Which Earth should I open?

Use **Minimal Demo** and **Earth Demo** for feature testing. Build the
full-world datapack in **Earth Real**. **Earth Old** is the legacy reference.

| Choose | What to try |
| --- | --- |
| [Earth Real](src/SimEngine.Game/data/README.md#earth-real) | Explore global coastlines, lakes, cities and transport. Enable **Layers → Population** and follow the Nile. Only Oslo has a province; roads are for display, with no ground units or weather. |
| [Earth Demo](src/SimEngine.Game/data/README.md#earth-demo) | Play Norway, Sweden or Finland across 65 provinces. Compare cross-border routes, rail supply and capital guards against the Nordic population grid. Choose regional or simulated weather. |
| [Minimal Demo (Norway)](src/SimEngine.Game/data/README.md#norway-map-pilot) | Try deployment, bridge closures and combat as Norway or Finnmark, without weather or a population grid. |
| [Earth Old (Earth, Moon, Mars)](src/SimEngine.Game/data/README.md#earth-climate) | Use the global administrative map, climate, weather and interplanetary travel. This is a different pack from Earth Real. |

### Population

In **Earth Demo**, enable **Layers → Population** in Stride and click land.
Compare the 2021 census baseline with the current campaign count for that
square. Births and deaths change totals monthly; survivors age on January 1.
The age chart estimates the group, not the people in that particular square.
See [how to read the map](src/SimEngine.Game.Ui.Stride/README.md#inspect-population).

**Earth Real** shows a static 2025 estimate. Choosing another campaign start
date does not change either dataset. Settlement labels are for display only.
Military movement does not yet change civilian control or move residents.

### Weather

New games start on **January 1, 2000** unless the host chooses another date.
On **Earth Old (Earth, Moon, Mars)**, Earth uses [1981–2010 climate normals](src/SimEngine.Game/data/README.md#earth-climate)
with seeded daily variation. See [how the weather works](docs/world-weather-model.md).
Use `weather` for simulated station readings or `weather province Oslo` for
the province's climate zone and monthly averages. In Stride, press **W** to
show climate regions and click a province to inspect it.

**Simulated weather (optional):** when you create a game on that world, choose
*Simulated* instead of *Regional*. [WeatherSim](tools/WeatherSim/README.md) then
calculates air, sea and land every game hour, with hurricanes, quakes and
volcanoes. It costs about 30 ms per game hour on 8 cores and makes saves about
34 MB. Stride shows its 14 maps on the globe. In the console:

| Command | Shows |
|---|---|
| `weather maps` | The names of the maps |
| `weather map rain` | A map of the world, drawn in the terminal and kept up to date |
| `weather map wind x4 Oslo` | The same around a province, or around `60 10` (latitude, longitude) |
| `weather at Oslo` | One place: its weather now and its last twelve months |

## Aspire dashboard and telemetry

Install the [Aspire CLI](https://aspire.dev/get-started/install-cli/), version
13.6.5 or later, in addition to the .NET SDK. From the repository root run:

```powershell
aspire run --apphost src\SimEngine.AppHost
```

Open the dashboard URL printed by Aspire. The resources start only when you
select **Start** in the dashboard:

- **console** opens an interactive terminal in the dashboard's Console logs
  view. Terminal support uses Aspire's experimental `WithTerminal` API.
- **stride** opens the graphical client in a desktop window on the machine
  running the AppHost.
- **weather-probe** runs a separate seeded Earth year and exits. In Structured
  logs filter `WeatherCell` for monthly readings by model and cell. Override
  `WeatherProbe__Cells` before launching the AppHost (1-16 comma-separated IDs).
  See the [weather verification skill](.github/skills/verify-weather-cells/SKILL.md).
- **server** starts a dedicated TCP server on `127.0.0.1:8110`; choose Join
  multiplayer in a client to connect to it. Single-player and player-hosted
  games continue to use their existing local-server paths.

Stop resources from the dashboard or stop the AppHost when finished. In Visual
Studio, select `SimEngine.AppHost` as the startup project to launch the same
workflow. Console and Stride can also still be run directly as described above.

The hosts export OpenTelemetry logs, runtime and HTTP metrics, client request
and UI-action spans, server command and session-initialization spans, and tick
counts and durations. Actor lifecycle metrics (`simengine.actor.live`,
`simengine.actor.started`, `simengine.actor.stopped`, and
`simengine.actor.restarted`) are grouped by `actor.type` and include actors
observed after the server's metrics subscriber starts. They do not include
Akka infrastructure actors started earlier. Mailbox depth and message rates
are not collected. Future actor types are included when they are created;
country and AI actors are not implemented yet.

Commands in a batch appear individually in the request span and on the server;
rejected server commands are marked as errors. UI telemetry records action
names, not typed command arguments or form values.

Single-player's in-process server uses the client's telemetry pipeline: find its
Akka logs under the **stride** or **console** resource in Aspire's structured
logs, not under a separate server resource. Player-hosted child servers inherit
OTLP settings and use a `-server` service-name suffix when one is configured.
Set `OTEL_EXPORTER_OTLP_ENDPOINT` (and standard OTLP authentication settings,
if required) to enable export outside Aspire; without an OTLP endpoint the
hosts do not enable telemetry. The wire protocol does not propagate trace
context, so client and server spans are not linked across requests. The offline
tools can also export telemetry when run directly with OTLP configured, but
are not started by the AppHost. Telemetry can affect the MP spike's timings.

## Multiplayer

**Player-hosted game:** Choose **Host multiplayer** in the console or Stride
to start a child TCP server and create a lobby. Other players choose
**Join multiplayer** and enter the host's address and port.
Join before the host starts the game.

**Dedicated server:** For a local test, start the server in one terminal:

```sh
dotnet run --project src/SimEngine.Game.Ui.Console -- --server --host 127.0.0.1 --port 8110
```

In another terminal on Windows, open Stride, confirm **Join multiplayer**
and **Connect**, then choose **Create game**:

```sh
dotnet run --project src/SimEngine.Game.Ui.Stride -- --connect=127.0.0.1:8110 --name=Alice --small
```

Other clients can now join that lobby. The console join screen lists existing
games; it does not create a game on a dedicated server. The example binds
only to loopback. Without `--host` or `--listen`, the server listens on
`0.0.0.0:8110`.

Add `--gpu` to calculate the weather of games with simulated weather on a graphics
card (NVIDIA through CUDA, AMD and Intel through OpenCL). Nothing else uses the card.
Every new game on a world that supports it then gets simulated weather. Clients cannot
switch it off: the server tells them, and they show it in the list of games.
At startup the server says which card it found. Without one that works, or if it
fails during a game, the server uses the CPU. Saves work with or without a card,
but rounding differs, so the weather of the same game drifts apart after a few
weeks. The game runs one hour at a time, which gains less than the long runs
measured in the [WeatherSim README](tools/WeatherSim/README.md#on-the-graphics-card).

- The first player to join becomes host. Host privileges and clock permissions
  are independent of country selection. A spectator can host.
- Each country can have one player. Selections lock when the game starts.
  Leaving or disconnecting releases control and drops that player's pending
  orders. There is no automatic AI takeover or mid-game rejoin.
- The host leaving ends the session. A dedicated server remains available
  for other games; a player-hosted child server stops with its host.

## Worlds and saves

The [data guide](src/SimEngine.Game/data/README.md) lists the shipped packs, starting
values, country definitions and marine data. Edit
[`rules.json`](src/SimEngine.Game/data/packs/core/rules.json) and rebuild to change
new-game defaults. Both clients let the host override the starting date.

Clients load static content locally. The server checks the selected pack
versions and content hash on join. Ground-unit packs include their transport
and settlement data in the hash. Packs with [dynamic demographics](docs/gameplay/dynamic-demographics.md)
also hash the assigned grid and age and rate profiles. Visual-only grids and
marine overlays are excluded. See [saves and multiplayer](src/SimEngine.Game/data/README.md#saves-and-multiplayer).

Saves use `SimulationEngine.Save()` and `Load()`. They preserve simulation
state, session settings and country eligibility, not player assignments.
Choose a country again in the restored lobby. **Saves made before the setup
file joined the hash will not match current clients.** Editing a hashed file
also changes compatibility, even if only whitespace changes.

## Runtime architecture

```text
Console or Stride
  GameClient / SessionClient
    → in-process transport (single-player) or TCP (multiplayer)
    → GatewayActor / ConnectionActor
    → LobbyActor (list/create) or GameSessionActor (control, orders, clock)
    → SimulationEngine
  SessionStateCache ← subscribed snapshots and updates
```

Single-player starts a local server in the UI process. Both modes use the
same wire messages and server-assigned player identity. Akka.NET runs the
server; the clients do not use Akka remoting or hold server actor references.

| Project under `src/` | Responsibility |
| --- | --- |
| `SimEngine` | Entity/component storage, relationships, pathfinding, deterministic ticks, random streams, deferred events and persistence. |
| `SimEngine.Game` | World catalog, setup, country seeding, population and economy systems, game save codecs. |
| `SimEngine.Contracts` | Wire requests, replies, snapshots, commands and server actor protocols. |
| `SimEngine.Networking` | In-process and TCP transports. |
| `SimEngine.Server` | Akka.NET gateway, lobby, player and session actors. Each `GameSessionActor` owns one engine. |
| `SimEngine.Client` | Connection, session API, subscriptions and replicated state cache. |
| `SimEngine.Rendering` | GeoJSON-to-PNG rendering for the console. |
| `SimEngine.Game.Ui.Console`, `SimEngine.Game.Ui.Stride` | User input, presentation and local server hosting. |

### Who decides, and who changes the world?

Players and future AI controllers choose **what to try**. `GameSessionActor`
owns one engine per game and decides **who can act and when**. Commands and
simulation systems define **what changes** in the authoritative world.

```text
Player -> ConnectionActor ---+
                             +--> GameSessionActor (validate and queue orders)
AI country actor (planned) --+          |
                                        v
                               SimulationEngine.Step
                                 1. Recheck and apply orders --+--> World state
                                 2. Run scheduled systems -----+    (components and
                                 3. Deliver deferred events          ownership links)
```

The session sends snapshots and updates back to the player's `SessionStateCache`.
A future AI actor would also observe a read-only view and submit orders through
the same checks. Neither controller writes world state directly. Pause and speed
are session controls, so they take effect between ticks.

### Worked example: divert grain to a hungry capital

**Design example, not a playable feature.** Inspired by the market pressures
of *Victoria 3* and the provincial politics of *Europa Universalis IV*, this
example uses the existing command pipeline with proposed rules and UI.

The capital needs 100 grain this week but has only 70. The river port has
40 in reserve. Sending 30 would feed the capital, but barges can carry only
20 this week, and taking too much risks unrest at the port. What happens
when the player clicks **Send 30 grain**?

```text
Stride relief panel or console: relief port capital 30
  -> SessionClient.SendCommandAsync(DivertGrainIntent(port, capital, 30))
  -> SendCommands over in-process transport or TCP
  -> ConnectionActor -> GameSessionActor -> queued DivertGrainCommand
  -> SimulationEngine.Step -> relief, food supply and unrest systems
  -> GameSessionActor -> ConnectionActor -> SessionStateCache -> UI
```

1. **Preview.** The UI reads province names from `StaticWorld` and stocks and
   route capacity from `SessionStateCache`. It shows **20 expected this week**.
   Clicking marks the order pending; it doesn't subtract grain locally.
2. **Authorize.** `ConnectionActor` uses the connection's player ID.
   `GameSessionActor` looks up the controlled country and uses
   `SessionRuntimeOptions.CreateEntityCommand` to build the command. The
   country must own both provinces and have enough unreserved grain at the
   port. A spectator can't issue the order. **Accepted means queued, not shipped.**
3. **Reserve at the next tick.** The engine rechecks orders in submission
   order. `Apply` reserves 30 of the port's 40 grain and creates a relief
   order with 30 outstanding. If an earlier order already reserved 15, only
   25 are free: the engine emits `EntityCommandRejected` instead. No partial
   reservation is made.

**At the next weekly settlement**, the following systems run in order. They
communicate through components in simulation state, not actor messages.

| Proposed system | Reads | Writes in the successful case |
| --- | --- | --- |
| `RiverFreightSystem` | Outstanding order, reserved grain and available capacity | Ships `min(30, 30, 20) = 20`. Port stock falls to 20, of which 10 remain reserved. Capital stock rises to 90. The order has 10 left. |
| `FoodSupplySystem` | Each province's unreserved stock and weekly demand | The capital consumes 90 of 100 needed. The port needs 15 but can use only 10. Records shortages of 10 and 5 respectively. |
| `UnrestSystem` | Shortage as a share of local demand | Adds 2 unrest where more than 25% of demand went unmet. The port gains 2; the capital gains none. |

**Back to the decision.** After the tick, the session would include stocks,
outstanding orders, shortages and unrest in snapshots and updates. The UI
can now explain why the port is restless: **10 grain left, all reserved**.
The player could cancel the remaining shipment. A planned `AICountryActor`
might choose the same action if local shortages exceed 25%. Both would submit
a cancellation order; only the engine could release those 10 units.

### Worked example: delegate tactic selection to a general

**Design example, not a playable feature.** In the army panel, the player
chooses **Let the general decide**. A country AI could delegate the same
decision. The army and general are separate entities in simulation state:
when the general transfers, their skills go with them, not with the army.

1. **Choose.** At the start of round 3, a proposed `GeneralActor` reads a
   snapshot of the assignment, skills and available tactics. The general's
   Breakthrough skill tips the choice toward **Breakthrough** over **Blitz**.
   The actor proposes `ChooseTactic(armyId, battleId, round: 3, Breakthrough)`.
2. **Check.** `GameSessionActor` checks that the general has authority to
   decide for this army. At the tick boundary, the engine rechecks the
   assignment and round. If the general transferred or round 3 ended while
   the order was queued, the engine rejects it.
3. **Resolve.** An accepted command records the tactic for round 3. The
   proposed `BattleSystem` resolves the round and updates army morale.
   The session sends the result back to the UI and the controller.

**Does this need an actor?** If the choice always comes down to the highest
skill score, a deterministic function is enough. A `GeneralActor` becomes
useful when the character interprets orders or pursues a plan across rounds.
The same army can change commanders without needing an `ArmyActor`.

### Simulation clock and scheduling

New games advance **one simulation hour per tick**. Speed controls change
how often ticks run, not how much time they represent. Saves retain their
original tick duration. In the console, `step N` counts ticks; `step hour`,
`day`, `week`, `month` and `year` use fixed durations (months are 30 days,
years are 365 days) and must span a whole number of ticks.

Give each scheduled behavior its own `ISimulationSystem` and register it in
`GameDefinition.CreateDefault`. Systems in the same feature can run at
different rates without subscribing to clock events. For example:

```csharp
public TickCadence Cadence => TickCadence.EveryTicks(10);
```

- `EveryTick` runs on each step. `EveryTicks(10)` runs on ticks 10, 20, 30,
  and so on, using the saved tick counter.
- `Hourly`, `EveryFourHours` and `EveryHours(n)` use clock boundaries.
  Four-hour updates run at 00:00, 04:00, 08:00 and so on.
- `Daily`, `Weekly` (ISO Monday), `Monthly`, `Quarterly` and `Yearly`
  follow the calendar. Income and population growth still run monthly.
- `EveryDays(3)` and `EveryMonths(6)` count midnights and month boundaries
  respectively from the game's start date. All intervals must be positive.

A system runs at most once per step even if a custom time delta crosses
multiple boundaries. Use `StepMany` to process intermediate ticks.

### Gameplay slices and feature contracts

For a step-by-step example and test checklist, see the
[connected simulation systems skill](.github/skills/connected-simulation-systems/SKILL.md).

Organize game code by domain, then by behavior. For example,
[Economy/CollectIncome](src/SimEngine.Game/Economy/CollectIncome) owns monthly
collection and [Population/Growth](src/SimEngine.Game/Population/Growth) owns
growth. Keep components and codecs beside the behavior that owns them, or at
the domain level when shared. Use a scheduled system for recurring work and
a command for an explicit player or AI decision.

Features own their state. Other features can read it, influence a calculation,
or observe a completed change:

| Contract | Example | Rule |
| --- | --- | --- |
| Variable | `PopulationVariables.TotalPopulation` | Read the current value for an entity. Include the variable's `Reads` in the consuming system's dependencies. |
| Modifier | `EconomyModifiers.MonthlyIncomeE2` | Supply a named contribution. The receiving feature defines the units and how contributions combine. |
| Event | `IncomeCollectedEvent`, `PopulationChangedEvent` | Publish a fact, not an instruction. Subscribers choose how to respond at the tick boundary. |

For example, to add one cent of monthly income per thousand residents, use
this system **instead of** the default `new EconomySystem()` when composing
the game in `GameDefinition.CreateDefault`:

```csharp
var bonus = new Modifier<long>("population.resident-bonus",
    PopulationVariables.TotalPopulation.Select(count => count / 1_000));
var economy = new EconomySystem(bonus);
```

The default game applies no bonuses. The example reads the country's owned
provinces each month, so ownership changes need no event handlers to undo
old bonuses. `economy.MonthlyIncomeE2` includes the bonus; the base variable
does not. Growth modifiers instead add to a province's annual rate in E6.

[Variable and modifier composition](src/SimEngine/Systems/Variable.cs) carries
component and relationship reads into both systems' scheduling declarations.
Keep projections pure. Contributions run in ordinal source-name order, and
duplicate names within a calculation are rejected. For one-time reactions,
subscribe with `engine.Events.Subscribe<TEvent>` and dispose the subscription
when done. Do not rely on delivery order between parallel systems.

### Narrative events

In scenarios using the [Olympics pack](src/SimEngine.Game/data/packs/olympics/events/olympics.json), every two years a random country hosts the Olympics
and pays 500 treasury units. All countries see the announcement. From the
default 2000 start, the first Winter Games are in 2002, then Summer in 2004.
Use `news` to see recent headlines, `decisions` to list pending choices and
`choose <instanceId> <optionId>` to respond. See the
[event pack guide](src/SimEngine.Game/data/events/README.md) for modding and examples.

### Adding features

Keep reusable simulation behavior in `SimEngine` and game rules in
`SimEngine.Game`. Neither project depends on Akka.NET. For example, the
engine defines `ControllableComponent`; this game attaches it to countries.
A different game could attach it to characters.

1. **State:** Add game components and their save codecs. Register codecs in
   `GameCodecs` and initialize new state in `GameWorldSeeder`.
2. **Simulation:** Implement `ISimulationSystem`, declare reads, writes and
   cadence, and register it in `GameDefinition.CreateDefault`. Use a stable
   system key and the system's deterministic random stream.
3. **Orders:** Add a concrete `EntityIntent` to the `PlayerCommand` wire
   allowlist. Map it to an `IEntityCommand` using
   `SessionRuntimeOptions.CreateEntityCommand`. Only the server supplies the
   issuer, based on the connected player's assignment.
4. **Execution:** The session validates and queues orders. At the next tick,
   the engine revalidates each order in submission order before systems run.
   Ordinary events are delivered at the end of the tick. Session controls
   such as pause and resume apply between ticks without waiting for a step.
5. **Presentation:** Expose dynamic state through snapshots and updates.
   Render from `SessionStateCache` and local `StaticWorld`, never a client-side
   `SimulationEngine`.

## Build and test

Open `SimEngine.slnx` in an IDE. The console and test projects can be built
without the Windows Stride asset toolchain:

```sh
dotnet build src/SimEngine.Game.Ui.Console
dotnet test tests/SimEngine.Tests
dotnet test tests/SimEngine.Server.Tests
```

The [gameplay plans](docs/gameplay/README.md) describe where the game is going.
[Third-party data and licences](THIRD-PARTY.md) lists what others made and what we owe them.
For design background, see the [Akka.NET decision](docs/adr-001-mp-runtime-akka.md),
[multiplayer plan](docs/multiplayer-implementation-plan.md) and
[physical map rollout](docs/ocean-geometry-plan.md). These documents also
describe planned work, not just shipped features.
