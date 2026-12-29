# SimEngine.Game.Ui.Stride

Stride client and [world editor](../../docs/world-editor-plan.md). The globe uses local world files; session state and commands
use the same `GameClient` gateway as the [console](../../README.md).
The HUD shows the assigned country or spectator status, simulation date,
tick, session stage and speed from the server's updates.

## Run from the repository root

Pass `--editor` instead of `--small` to launch the separate authoring scene
without starting a session. See [creating and publishing a globe](../../docs/world-editor-plan.md#run-and-make-a-first-island)
for Windows, Linux/Vulkan and headless usage.

For headless Linux UI debugging with Docker, see the
[Stride devbox guide](../../setup-stride-devbox.md).

Use the [.NET 10 SDK](../../global.json) on Windows. Single-player starts
an in-process server. The default is Earth Demo; use `--small` for Minimal
Demo or `--full-world` for Earth Real. Select Earth Old in the menu for
the legacy scenario. New sessions use the date in the pack.

```powershell
dotnet run --project src/SimEngine.Game.Ui.Stride -- --small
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
[packs and simulation data](../SimEngine.Game/data/README.md#saves-and-multiplayer).

## Camera controls

- Hold right mouse button and drag: orbit around globe
- Mouse wheel or Page Up/Page Down: zoom in or out
- Full world: zoom out or press **0** for a labeled solar system overview. Click a globe to focus it.
- Press a number key for a body (**1** Earth, **2** Moon, **3** Mars) or **Tab** to cycle. Switching fits the target to the window.
- Home: restore the initial orbit and fit the selected globe to the window
- **U**: hide or show in-game UI text and weather legends; the date, time and map-mode controls remain visible
- Drag the window edges or maximize to resize; the camera retains your zoom level
- Left click: inspect a location. On physical maps the HUD shows coordinates,
  province or land/water, and approximate metres per pixel at the view centre.

The Moon and Mars use illustrative procedural surfaces, each with one pickable province.
Their size, position and colours come from [`body.json`](../SimEngine.Game/data/README.md#universe-and-bodies).
Globe spacing is for display only and does not affect travel distances.
Only the globe view shows the starfield. It follows camera rotation but stays at a fixed scale when zooming.
The map uses fixed exposure without bloom to keep borders and HUD text crisp.
Picking is for inspection, not country selection. The globe draws province
borders, not the [EEZ overlay](../SimEngine.Game/data/README.md#marine-regions-eez-overlay).
Use the console to render PNG maps and run debug steps. Hosts can save
with **F5** when the HUD offers it.

## Map modes and layers

Start a session and focus the home globe. **Map modes** is at bottom
right, not in the lobby or the world editor. It stays visible with **U**,
but disappears in the solar system overview. Only layers supplied by the
selected pack appear.

| Base map | Initial view |
| --- | --- |
| Terrain | Plain land with rivers, settlement points and urban footprints where available. Borders start off on physical maps and on for province-only maps. |
| Shaded terrain | The same initial layers over illustrative latitude bands, not land cover, elevation or ownership. |
| Transport | Plain land with all available layers except Population enabled. Requires roads, railways or hubs. |

Each base map remembers its own checkboxes for the session. Weather maps
temporarily replace the base map. Return to a base map to use these toggles:

| Layer | Shortcut | When to look |
| --- | --- | --- |
| Borders, Rivers | Individual checkboxes | Hiding borders does not remove the coastline. A river line alone does not block movement. |
| Settlements, Urban areas | **C** together | Zoom 3 for metropolises, 5 for cities, 8 for towns and strategic places, 15 for small towns and 30 for local centres by default. |
| Roads | **J** | Zoom 6 and closer. |
| Railways, Airports, Ports | **K** together | Railways from zoom 6; airport **A** and port **P** markers from zoom 12. |
| Population | Checkbox only | No minimum zoom. Zoom in to distinguish individual cells. |

Hover a place for its name and details. A point inside an urban footprint
takes priority over the area. Turn off **Urban areas** alone to keep the
points visible. Only on-screen markers are attached to the UI; a marker
disappearing as you zoom out does not remove the settlement.

### Inspect population

Enable **Layers → Population** on Terrain, Shaded terrain or Transport.
Click dry land to inspect a square. Press **C** to hide settlement markers
and footprints if they obscure the colours, or **U** to restore hidden text.

- **Earth Demo:** colours show current campaign residents. The HUD compares
  the map-adjusted 2021 Eurostat baseline with the current count. A populated
  square also shows the legal province, owner, controller and integration
  status. The age bars cover the **whole demographic group**, in ten-year
  bands plus 100+. They are not a census of the selected square.
- **Earth Real:** colours and counts show static WorldPop 2025 estimates,
  including outside provinces. There is no campaign age chart.

Teal means 1–9 residents, green 10–99, yellow 100–999 and orange 1,000+
per roughly square-kilometre cell. Dark land has no positive count mapped.
The grid includes countryside and cities. A settlement tooltip can report a
different year and covers a whole place, not the clicked cell. Never add
it to the grid count. For the same Earth Demo readout in the console,
use `pop 10.75 59.91` (longitude, latitude) near Oslo.

### Ground orders

Select **Earth Demo** or **Minimal Demo (Norway)** and claim a country before
starting. Spectators can inspect but not command. Use a base map for orders.

1. Press **N** to cycle your units or click one. To deploy, cycle types with
   **T**, click owned dry land, then press **P**.
2. Right-click to move or redirect. **Shift+right-click** queues a waypoint.
   Alternatively click a destination and use **M** or **Shift+M**. **X** stops
   the unit. Right-drag still orbits.
3. On **Transport**, select a visible crossing, rail link or hub in your
   territory. When the HUD offers **I**, press it to close or reopen the link.
   A red X marks a closure. Check the unit's route, ETA, supply and strength.

Orders take effect on simulation ticks; resume with **Space** if paused.
Roads carry units, while rail and hubs contribute to supply. The red border
shows starting ownership, not a moving occupation line. See [ground orders,
supply and combat](../SimEngine.Game/data/README.md#ground-units-in-the-norway-pilot).

## Climate and weather

With **Regional** weather on Earth Old or Earth Demo, select **Temperature** for
Celsius or **Weather** for daily precipitation (rain plus snow in millimetres
of water). Both use the regional grid over land and ocean. Click the active
mode again to return to the previous base map.
On **Temperature** or **Weather**, press **F** to focus each station in turn.

Select **Climate** or press **W** to color provinces by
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

- Select **Weather** to open the weather maps. **W / Q** steps forward or
  back through them and the base map. Click the active map again to return
  to the base map. **U** hides the readout but keeps the map choices visible.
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
dotnet run --project src/SimEngine.Game.Ui.Stride -- --geojson src\SimEngine.Game\data\packs\earth-old\bodies\earth\provinces.geojson
```
