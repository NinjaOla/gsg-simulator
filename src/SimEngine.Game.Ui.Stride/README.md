# SimEngine.Game.Ui.Stride

Windows Stride client. The globe uses local world files; session state and commands
use the same `GameClient` gateway as the [console](../../README.md).
The HUD shows the assigned country or spectator status, simulation date,
tick, session stage and speed from the server's updates.

## Run from the repository root

Use the [.NET 10 SDK](../../global.json) on Windows. Single-player starts
an in-process server. The default is the full world; use `--grid` for the
small test map. New sessions use the date in
[`data/setup/defaults.json`](../../data/setup/defaults.json).

```powershell
dotnet run --project src/SimEngine.Game.Ui.Stride -- --grid
```

For multiplayer, use an existing console-hosted lobby or start a dedicated
server in one terminal. This example accepts local connections only:

```powershell
dotnet run --project src/SimEngine.Game.Ui.Console -- --server --host 127.0.0.1 --port 8110
```

Connect from another terminal. Replace the address to join a remote host.
Stride can create a session on a running TCP server, but does not launch
a shared multiplayer server itself.

```powershell
dotnet run --project src/SimEngine.Game.Ui.Stride -- --connect=127.0.0.1:8110 --name=Alice
```

## Session controls

- Press **Enter** to connect. On TCP, browse open lobbies or create a game with
  **Left/Right**, **Enter** to confirm and **R** to refresh. Joining uses the lobby's map.
- In the lobby, browse countries with **Left/Right**. Press **Enter** to claim one
  or select **Spectate** to release it. The host presses **S** to start.
- **Space** requests pause/resume; **Up/Down** request a speed change. The server
  enforces permissions. **Esc** exits and disconnects.

Only one player may claim a country. The lobby shows the current owner of
the highlighted choice. Selection locks at game start. If the host exits,
the session ends. The console and Stride must have matching
[world and setup files](../../data/README.md#new-game-setup).

## Camera controls

- Hold right mouse button and drag: orbit around globe
- Mouse wheel: zoom in or out
- Left click: pick globe lon/lat and print inside/nearest province lookup to console

Picking is for inspection, not country selection. The globe draws province
borders, not the [EEZ overlay](../../data/README.md#marine-regions-eez-overlay).
Use the console for PNG maps, save/load and debug stepping.

## Hybrid editor workflow

This project now includes a Stride asset package so you can open and edit a scene in Stride Editor:

- Package: `src/SimEngine.Game.Ui.Stride/gameengine.Renderer.Stride.sdpkg`
- Scene: `src/SimEngine.Game.Ui.Stride/Assets/MainScene.sdscene`
- Game settings: `src/SimEngine.Game.Ui.Stride/Assets/GameSettings.sdgamesettings`

In Stride Editor, open the `.sdpkg` file, then open `MainScene.sdscene`.

Runtime code in `Program.cs` still creates the sphere and loads GeoJSON in code; this keeps your data/render logic code-driven while camera/light defaults are editable in the scene asset.

## Standalone map preview

An explicit GeoJSON file opens as a preview without creating or joining a session.

```powershell
dotnet run --project src/SimEngine.Game.Ui.Stride -- --geojson data\europe-west\europe_west_admin1.geojson
```
