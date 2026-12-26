# SimEngine.Game.Ui.Stride

Stride client and [world editor](../../docs/world-editor-plan.md). The globe uses local world files; session state and commands
use the same `GameClient` gateway as the [console](../../README.md).
The HUD shows the assigned country or spectator status, simulation date,
tick, session stage and speed from the server's updates.

## Run from the repository root

Pass `--editor` instead of `--grid` to launch the separate authoring scene
without starting a session. See [creating and publishing a globe](../../docs/world-editor-plan.md#run-and-make-a-first-island)
for Windows, Linux/Vulkan and headless usage.

For headless Linux UI debugging with Docker, see the
[Stride devbox guide](../../setup-stride-devbox.md).

Use the [.NET 10 SDK](../../global.json) on Windows. Single-player starts
an in-process server. The default is the full world; use `--grid` for the
small test map. New sessions use the date in
[`defaults.json`](../SimEngine.Game/data/packs/core/setup/defaults.json).

```powershell
dotnet run --project src/SimEngine.Game.Ui.Stride -- --grid
```

## Main menu

Click an option or use **Up/Down** and **Enter**. Click a field or press
**Tab** to edit it. **Esc** returns from setup to the menu.

| Choice | What it does |
| --- | --- |
| Single player | Cycle the world button, set the start date and seed (`0` for random), then open the lobby. |
| Host multiplayer | Enter a name and TCP port, then choose the new-game settings. Stride starts a child server on all network interfaces. |
| Join multiplayer | Enter a name and `host[:port]`. The default port is `8110`. |
| Load game | Choose a JSON save from `saves/` beside the executable, or enter a local path. Leave the port blank for single-player. To host a save, use a file name in `saves/` and enter a port. |
| Quit | Close Stride. |

Both console and Stride clients can join a hosted lobby. Leaving as host
ends the session and stops its child server.

## Dedicated server

Alternatively, start a dedicated server in one terminal. This example
accepts local connections only:

```powershell
dotnet run --project src/SimEngine.Game.Ui.Console -- --server --host 127.0.0.1 --port 8110
```

Connect from another terminal. `--connect` highlights **Join multiplayer**
and fills in the address. `--name` supplies the initial player name.

```powershell
dotnet run --project src/SimEngine.Game.Ui.Stride -- --connect=127.0.0.1:8110 --name=Alice
```

## Session controls

- After connecting to a server, browse open lobbies or create a game with
  **Left/Right**, **Enter** to confirm and **R** to refresh. Joining uses the lobby's map.
- In the lobby, browse countries with **Left/Right**. Press **Enter** to claim one
  or select **Spectate** to release it. The host presses **S** to start.
- **Space** requests pause/resume; **Up/Down** request a speed change. The server
  enforces permissions. **Esc** disconnects and returns to the main menu.

Only one player may claim a country. The lobby shows the current owner of
the highlighted choice. Selection locks at game start. If the host exits,
the session ends. The console and Stride must have matching
[world and setup files](../SimEngine.Game/data/README.md#new-game-setup).

## Camera controls

- Hold right mouse button and drag: orbit around globe
- Mouse wheel or Page Up/Page Down: zoom in or out
- Full world: zoom out or press **0** for a labeled solar system overview. Click a globe to focus it.
- Press a number key for a body (**1** Earth, **2** Moon, **3** Mars) or **Tab** to cycle. Switching fits the target to the window.
- Home: restore the initial orbit and fit the selected globe to the window
- **U**: hide or show in-game UI text and weather legends; the date, time and map-mode controls remain visible
- Drag the window edges or maximize to resize; the camera retains your zoom level
- Left click: pick globe lon/lat and print inside/nearest province lookup to console

Earth generates a shaded land and water texture from the selected GeoJSON.
The Moon and Mars use illustrative procedural surfaces, each with one pickable province.
Their size, position and colours come from [`body.json`](../SimEngine.Game/data/README.md#bodies).
Globe spacing is for display only and does not affect travel distances.
Colors vary by latitude, not actual terrain or political ownership.
Only the globe view shows the starfield. It follows camera rotation but stays at a fixed scale when zooming.
The map uses fixed exposure without bloom to keep borders and HUD text crisp.
Picking is for inspection, not country selection. The globe draws province
borders, not the [EEZ overlay](../SimEngine.Game/data/README.md#marine-regions-eez-overlay).
Use the console to create saves, render PNG maps and run debug steps.

## Climate and weather

In the World Editor, choose **Climate > Simulation settings** for a scenario with a grid.
Enable **Climate baseline**, **Physics-first**, or both. With both enabled, run
**Preview** once and switch between Baseline and Physics-first to inspect the same date.
In a running game the map panel offers temperature and precipitation for each enabled
model. Switching maps never changes gameplay. Baseline drives gameplay if enabled;
otherwise physics-first does. Change simulation settings before starting the session.

For physics-first mountain crossings choose **Weather > East edge** or **North edge**.
Enter blocking (0-100%) and lift (0-9000 metres), click **Set edge brush**, then
paint the cells immediately west or south of the desired boundary. Gold marks
the cell owning an edge. Both directions of travel use the same settings. Set
both values to zero and repaint that edge to erase it. This is independent of
the older **Rain shadow** wind preset, which affects the entire receiving cell.

With Earth in focus, choose one map mode in the bottom-right panel. Uncheck
it to restore the normal surface. **Temperature** shows Celsius and **Weather**
shows daily precipitation (rain plus snow in millimetres of water). In a full
World session both use the same simulated grid across land and ocean.
Other scenarios use station readings where available.
Press **F** to focus each station in turn.

In a full World game, select **Climate** or press **W** to color provinces by
their dominant [climate region](../SimEngine.Game/data/README.md#earth-climate).
Open water is colored by polar, temperate, tropical or monsoon climate.
Click land or water to track the local cell's daily mean air temperature and
precipitation alongside monthly 1981–2010 averages for the province or sea cell. The five
named stations remain shortcuts, not the limits of simulation coverage.
Moon and Mars have no Earth weather.

### Simulated weather

Choose **Weather: simulated** in the setup form to get the maps of
[WeatherSim](../../tools/WeatherSim/README.md) on the globe instead of the modes above. On a dedicated server there is no choice to make: one started with
`--gpu` uses it for every new game on Earth, and the lobby list says so.

- **W / Q**: next / previous map, or click its name. Click it again for the bare globe.
- **P** pressure lines, **N** night, **V** wind and currents, **G** cells, **B** province borders.
- Point at the globe to read a value. Click for a report on that place, with its last twelve months.

### Illustrative preview

The following controls apply only to standalone previews and games
without a simulated environment.

With Earth in focus, press **W** to cycle through temperature (cold blue to
hot red), daily precipitation (dark for dry to pink for heavy rain or snow)
and the normal surface. The legend shows Celsius or millimetres of water.
Press **F** to focus each station in turn. The gold marker matches the
highlighted reading. A pink ring in the Gulf of Mexico marks a regional
hurricane episode, not a predicted track. Only the preview adds illustrative
spiral bands over water during that episode. The preview
illustration uses a migrating tropical rain belt, seasonal drift over Asia,
slower ocean heating, and midlatitude fronts. It does not drive gameplay.
**Home** restores the default view.

During play the preview follows the session clock. With sub-day ticks,
temperatures change by UTC hour and the night side is shaded. With daily or
longer ticks, the map shows the daily mean, not midnight temperatures.
Precipitation always shows a daily total. In **Preview map** the clock starts
at 2024-01-01 00:00 UTC; press **H** on the temperature layer for the next
hour or **N** on either weather layer for the next day. The five marked locations
use the [weather prototype](../../docs/world-weather-model.md) with seed 7,
not live observations. The rest of the globe uses illustrative seasonal
colors and moving patterns blended with nearby station values. This local
preview does not affect the simulation, multiplayer state or saves.

## Hybrid editor workflow

This project now includes a Stride asset package so you can open and edit a scene in Stride Editor:

- Package: `src/SimEngine.Game.Ui.Stride/gameengine.Renderer.Stride.sdpkg`
- Scene: `src/SimEngine.Game.Ui.Stride/Assets/MainScene.sdscene`
- Game settings: `src/SimEngine.Game.Ui.Stride/Assets/GameSettings.sdgamesettings`

In Stride Editor, open the `.sdpkg` file, then open `MainScene.sdscene`.

Runtime code in `Program.cs` still creates the sphere and loads GeoJSON in code; this keeps your data/render logic code-driven while camera/light defaults are editable in the scene asset.

## Standalone map preview

In Visual Studio, select **Stride - Preview map** in the launch dropdown,
press **F5**, then choose **Preview map** to inspect the full world.

An explicit GeoJSON file adds **Preview map** to the main menu. It opens
the map without creating or joining a session.

```powershell
dotnet run --project src/SimEngine.Game.Ui.Stride -- --geojson src\SimEngine.Game\data\packs\earth\worlds\world_admin1\states\world_admin1.geojson
```
