# gsg-simulator

A grand strategy simulator in C# that keeps the simulation separate from the
interface. The [console](src/SimEngine.Game.Ui.Console) and [Windows Stride
globe](src/SimEngine.Game.Ui.Stride/README.md) connect to the same server
protocol. Neither client runs its own copy of the simulation.

You can play as a country or spectate, run the clock, and watch population
and national treasuries change monthly. The console also supports province
inspection, pathfinding, PNG maps and save/load. Country selection establishes
who may issue future orders. **Country-specific actions and AI controllers
are not implemented yet.**

## Quick start

Install the [.NET 10 SDK](global.json) (10.0.400 feature band or later in
10.0) and [Git LFS](https://git-lfs.com/). Run these commands from the
repository root. Fetch the marine overlay before building so the console
map renderer gets GeoJSON rather than an LFS pointer.

```sh
git lfs install --local
git lfs pull --include="data/full-world/marineregions/world_eez.geojson"
dotnet run --project src/SimEngine.Game.Ui.Console
```

Choose **Single player → Grid 4**, accept the date and seed prompts, then
choose **Quick start** and select Alpha or spectate. For the full lobby,
choose **Open lobby** instead. Press **C** to select a country, **E** to
edit host settings and **S** to start as host.

In the running console, **Space** toggles pause, **+ / -** changes speed and
**Esc** opens the menu. Start typing a command or press **Enter** first.

| Try on Grid 4 | Result |
| --- | --- |
| `help` | List commands and aliases. |
| `countries` or `country ALP` | Inspect ownership counts and treasury balances without changing control. |
| `province 1`, `adjacency 1`, `path 1 4` | Inspect the local map and find a route between provinces. |
| `step 31` | Advance 31 ticks while paused, if debug commands are enabled. |
| `events` | Read recent simulation events, including income collection. |
| `map 1600` | Render a PNG and open it in the system image viewer. |
| `save demo`, `load demo` | Save or reopen a game through the server. Loading returns to a lobby. |

For the graphical client on Windows, run
`dotnet run --project src/SimEngine.Game.Ui.Stride -- --grid`.
See the [Stride guide](src/SimEngine.Game.Ui.Stride/README.md) for lobby,
camera and multiplayer controls.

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
dotnet run --project src/SimEngine.Game.Ui.Stride -- --connect=127.0.0.1:8110 --name=Alice --grid
```

Other clients can now join that lobby. The console join screen lists existing
games; it does not create a game on a dedicated server. The example binds
only to loopback. Without `--host` or `--listen`, the server listens on
`0.0.0.0:8110`.

- The first player to join becomes host. Host privileges and clock permissions
  are independent of country selection. A spectator can host.
- Each country can have one player. Selections lock when the game starts.
  Leaving or disconnecting releases control and drops that player's pending
  orders. There is no automatic AI takeover or mid-game rejoin.
- The host leaving ends the session. A dedicated server remains available
  for other games; a player-hosted child server stops with its host.

## Worlds and saves

The [data guide](data/README.md) lists the four shipped worlds, starting
values, country definitions and marine data. Edit
[`data/setup/defaults.json`](data/setup/defaults.json) and rebuild to change
new-game defaults. Both clients let the host override the starting date.

Clients load static content locally. The server checks a hash of the chosen
province file, country file, setup defaults and content version when a player
joins. The marine overlay is visual only and does not affect the hash.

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

For design background, see the [Akka.NET decision](docs/adr-001-mp-runtime-akka.md),
[multiplayer plan](docs/multiplayer-implementation-plan.md) and
[ocean geometry proposal](docs/ocean-geometry-plan.md). These documents also
describe planned work, not just shipped features.
