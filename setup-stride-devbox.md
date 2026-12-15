# Headless UI debugging for a code-only Stride game

Lets a coding agent run the game in an Ubuntu LXC, see the UI, click through it, and read the UI tree as JSON. No desktop environment is needed.

## Run this repository's client

On x86-64 Ubuntu with Docker access, `jq`, and the .NET SDK from `global.json`, run
from the repository root:

```bash
bash tools/stride-devbox/start.sh
bash tools/stride-devbox/start.sh "Single player"
bash tools/stride-devbox/start.sh "Single player" "Back"
bash tools/stride-devbox/start.sh --spectator
```

Each invocation builds the Linux/Vulkan Debug client, starts a private Xvfb
display and the client, clicks the named controls in order, captures
the final screen, and stops the container. No host display, sudo, or GPU is
required. The game container has no network access.

Menu actions use the small grid map. Use `--spectator` alone to start a
full-world single-player session without claiming a country. The launcher
waits for the spectator lobby, presses **S**, then waits for the in-game HUD
and captures the globe in `artifacts/stride/shot.png`.

Read `artifacts/stride/shot.png`, `artifacts/stride/ui-tree.json`, and
`artifacts/stride/game.log`. To list button names for the next run:

```bash
jq -r '.. | objects | select(.type == "Button") | .name' artifacts/stride/ui-tree.json
```

### Keep the game running

In terminal 1, start the full-world client and wait for `Ready at the main menu`.
It stays open without clicking anything.

```bash
bash tools/stride-devbox/start.sh --interactive
```

In terminal 2, run commands one at a time. This example enters a single-player
lobby, starts as a spectator, and pauses the simulation:

```bash
ui() { bash tools/stride-devbox/control.sh "$@"; }
ui click "Single player"
ui click "Open lobby"
ui capture 'S: start game'
ui xdotool key --delay 200 s
ui capture 'Spectator .*Tick'
ui xdotool key --delay 200 space
ui capture 'Paused'
```

Alternatively, from the main menu run `ui script < tools/stride-devbox/example.sh`
to start the game and leave it running. The [example](tools/stride-devbox/example.sh)
uses the same commands as `--spectator`. Scripts run inside the container with
`$WIN` set to the game window. Only run scripts you trust.

`click` refreshes the screenshot and tree automatically. After raw `xdotool`
input, use `capture` to refresh both. An optional regular expression waits
for matching UI text. Run one command at a time.

```bash
ui xdotool key --delay 200 Home
ui capture
ui stop
```

Stop the session before rebuilding. The debug client also accepts F12 outside Docker. Set `STRIDE_UI_TREE` to
choose the JSON path. The remaining sections are a generic manual setup for
other Stride games; don't add a second dumper to this project.

## How it works

| Part | Purpose |
| --- | --- |
| Xvfb | Virtual screen the game renders to |
| Mesa llvmpipe | Vulkan rendering on the CPU, no GPU needed |
| openbox | Minimal window manager, handles window focus |
| xdotool | Sends mouse and keyboard input |
| ImageMagick `import` | Takes screenshots |
| `UiTreeDumper` | Writes the UI tree to `ui-tree.json` when F12 is pressed |

## Requirements

- Ubuntu LXC with the .NET SDK your Stride version needs
- Stride 4.4 or later recommended, as Linux is no longer experimental from that version
- An agent that can run shell commands and open images

Game Studio is not needed. It is a Windows app, and running it through Wine is not officially supported.

## 1. Install packages

Run as root:

```bash
apt update
apt install -y xvfb openbox xdotool imagemagick x11-utils jq \
  mesa-vulkan-drivers vulkan-tools libgl1-mesa-dri
```

## 2. Start the virtual screen

```bash
Xvfb :99 -screen 0 1280x720x24 &
export DISPLAY=:99
sleep 1
openbox &
vulkaninfo --summary
```

`vulkaninfo` should list `llvmpipe`. Every new shell needs `export DISPLAY=:99`.

## 3. Add the UI tree dumper

Add `UiTreeDumper.cs` to the game project:

```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Input;
using Stride.Rendering;
using Stride.Rendering.UI;
using Stride.UI;
using Stride.UI.Controls;

public class UiTreeDumper : SyncScript
{
    public string OutputPath { get; set; } = "ui-tree.json";

    public override void Update()
    {
        if (Input.IsKeyPressed(Keys.F12)) Dump();
    }

    public void Dump()
    {
        var target = GraphicsDevice.Presenter.BackBuffer;
        var screen = new Vector2(target.Width, target.Height);

        var pages = SceneSystem.SceneInstance
            .SelectMany(e => e.GetAll<UIComponent>())
            .Where(c => c.Enabled && c.Page?.RootElement != null)
            .Select(c =>
            {
                var res = VirtualResolution(c, screen);
                return new
                {
                    entity = c.Entity.Name,
                    fullScreen = c.IsFullScreen,
                    root = Node(c.Page.RootElement, res, screen, c.IsFullScreen, true)
                };
            })
            .ToList();

        var json = JsonSerializer.Serialize(
            new { width = target.Width, height = target.Height, pages },
            new JsonSerializerOptions { WriteIndented = true });

        // Write then move, so the agent never reads a half-written file
        File.WriteAllText(OutputPath + ".tmp", json);
        File.Move(OutputPath + ".tmp", OutputPath, true);
    }

    // Same calculation as Stride's UIRenderFeature
    static Vector2 VirtualResolution(UIComponent c, Vector2 screen)
    {
        var res = new Vector2(c.Resolution.X, c.Resolution.Y);
        if (!c.IsFullScreen) return res;
        if (c.ResolutionStretch == ResolutionStretch.FixedWidthAdaptableHeight)
            res.Y = res.X * screen.Y / screen.X;
        else if (c.ResolutionStretch == ResolutionStretch.FixedHeightAdaptableWidth)
            res.X = res.Y * screen.X / screen.Y;
        return res;
    }

    static Dictionary<string, object> Node(
        UIElement e, Vector2 res, Vector2 screen, bool fullScreen, bool parentVisible)
    {
        var visible = parentVisible && e.IsVisible;
        var node = new Dictionary<string, object>
        {
            ["type"] = e.GetType().Name,
            ["name"] = e.Name,
            ["visibility"] = e.Visibility.ToString(),
            ["effectivelyVisible"] = visible,
            ["enabled"] = e.IsEnabled,
            ["opacity"] = e.Opacity,
            ["hitTestable"] = e.CanBeHitByUser,
            ["text"] = e switch
            {
                TextBlock t => t.Text,
                EditText t => t.Text,
                _ => null
            }
        };

        if (fullScreen)
        {
            // WorldMatrix is the element's centre, relative to the UI's centre
            var scale = screen / res;
            var m = e.WorldMatrix;
            var cx = (m.M41 + res.X / 2) * scale.X;
            var cy = (m.M42 + res.Y / 2) * scale.Y;
            var w = e.ActualWidth * Math.Abs(m.M11) * scale.X;
            var h = e.ActualHeight * Math.Abs(m.M22) * scale.Y;
            node["pixels"] = new
            {
                x = (int)(cx - w / 2), y = (int)(cy - h / 2),
                width = (int)w, height = (int)h,
                centerX = (int)cx, centerY = (int)cy
            };
        }

        node["children"] = e.VisualChildren
            .Select(ch => Node(ch, res, screen, fullScreen, visible)).ToList();
        return node;
    }
}
```

Register it where you build the scene:

```csharp
#if DEBUG
rootScene.Entities.Add(new Entity("UiTreeDumper") { new UiTreeDumper() });
#endif
```

Name every element the agent needs to find:

```csharp
new Button { Name = "PlayButton" }
```

## 4. Run the debug loop

Replace `MyGame` with your project name and window title.

```bash
export DISPLAY=:99

# Start the game
dotnet run --project MyGame.Linux > game.log 2>&1 &
sleep 10

# Find and focus the window
WIN=$(xdotool search --name "MyGame" | head -1)
xdotool windowfocus "$WIN"

# Take a screenshot
import -window "$WIN" shot.png

# Dump the UI tree
xdotool key F12
sleep 0.5

# Find an element and click its centre
read -r X Y < <(jq -r '[.. | objects | select(.name? == "PlayButton") | .pixels]
  | first | "\(.centerX) \(.centerY)"' ui-tree.json)
xdotool mousemove --window "$WIN" "$X" "$Y" click 1
```

`ui-tree.json` is written to the game's working directory. Set `OutputPath` to an absolute path if the agent can't find it.

## Instructions for the agent

Copy this into `CLAUDE.md` or your agent's equivalent:

```markdown
## Debugging the UI
- Use `DISPLAY=:99`. Start Xvfb and openbox if they are not running.
- Start the game in the background and log to `game.log`. Check the log first if it fails.
- Press F12 to refresh `ui-tree.json`. Use it to find elements, text, state and positions.
- Take a screenshot to check how the UI looks.
- Click using `pixels.centerX` and `pixels.centerY`, relative to the game window.
- After each change: rebuild, run, dump the tree, take a screenshot, compare.
- Stop the game when finished.
```

## Limitations

- CPU rendering should suit menus and simple scenes, but will be slow for heavy 3D. It won't show real GPU performance or driver bugs.
- `pixels` is left out for world-space UI.
- `pixels` ignores rotation, depth (Z) offsets and scroll clipping. An element scrolled out of view can still be listed as visible.

## Troubleshooting

| Problem | Try |
| --- | --- |
| `vulkaninfo` lists no device | Check that `mesa-vulkan-drivers` is installed |
| Game can't open a display | Run `export DISPLAY=:99` and check that Xvfb is running |
| F12 does nothing | Focus the window again with `xdotool windowfocus "$WIN"` |
| No `ui-tree.json` | Look in the game's working directory, and check that it is a debug build |
| Clicks land in the wrong place | Use `--window "$WIN"`, and compare `width` and `height` in the JSON with the screenshot size |
| Too slow or won't start | Try an empty scene, then consider passing a GPU through to the LXC |

## Optional: watch the agent

```bash
apt install -y x11vnc
x11vnc -display :99 -localhost -viewonly -forever
```

From your PC, open a tunnel and connect a VNC client to `localhost:5900`:

```bash
ssh -L 5900:localhost:5900 user@your-lxc
```

## Ideas for later

- A `--screen inventory` argument that opens a given screen directly
- A mode that saves a screenshot from the engine and exits
