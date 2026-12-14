using SimEngine.Client;
using SimEngine.Contracts;
using SimEngine.Game.Ui.Stride;
using SimEngine.Server;
using Stride.CommunityToolkit.Engine;
using Stride.CommunityToolkit.Games;
using Stride.CommunityToolkit.Rendering.ProceduralModels;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Games;
using Stride.Graphics;
using Stride.Input;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;
using System.Net.Sockets;

if (args is [ServerProcess.Switch, ..])
{
    StrideSession.RunChildAsync(args).GetAwaiter().GetResult();
    return;
}

using var game = new Game();
var selection = GeoJsonSelection.Parse(args);
var address = args.FirstOrDefault(a => a.StartsWith("--connect=", StringComparison.OrdinalIgnoreCase))?["--connect=".Length..];
var playerName = args.FirstOrDefault(a => a.StartsWith("--name=", StringComparison.OrdinalIgnoreCase))?["--name=".Length..] ?? "Stride";
var shutdown = new CancellationTokenSource();
var connection = new StrideSession();
SessionSetup? setup = null;
StrideMainMenu? menu = null;
var page = new UIPage();
Task? pending = null;
Task? closing = null;
string? error = null;
int lobbyIndex = 0;
int countryIndex = 0;
CountryState[] countries = [];
TextBlock? status = null;

Entity? sphereEntity = null;
Entity? borderEntity = null;
StackPanel? overlay = null;
Scene? activeScene = null;
Entity? activeCameraEntity = null;
bool inMainMenu = true;
float spinAngle = 0f;
const float SphereDiameter = 4.5f;

try
{
    game.Run(start: Start, update: Update);
}
finally
{
    (closing ?? CloseSession()).GetAwaiter().GetResult();
}

void Start(Scene rootScene)
{
    game.SetupBase3D();

    activeScene = rootScene;
    var scene = activeScene;
    var cameraEntity = scene.Entities.FirstOrDefault(static entity => entity.Get<CameraComponent>() is not null);

    if (cameraEntity is null)
    {
        cameraEntity = new Entity("Camera")
        {
            new CameraComponent
            {
                NearClipPlane = 0.01f,
                FarClipPlane = 2000f,
            },
        };

        scene.Entities.Add(cameraEntity);

        cameraEntity.Transform.Position = new Vector3(0f, 0f, -10f);
        cameraEntity.Transform.Rotation = Quaternion.Identity;
    }

    activeCameraEntity = cameraEntity;

    var menuFont = game.Content.Load<SpriteFont>("StrideDefaultFont");

    overlay = new StackPanel
    {
        Orientation = Orientation.Vertical,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    status = new TextBlock { TextSize = 22f, TextColor = Color.White, Font = menuFont };
    overlay.Children.Add(status);
    menu = new StrideMainMenu(menuFont, selection.WorldId, playerName, address,
        BeginSession, game.Exit, selection.IsPreview ? Preview : null);
    page.RootElement = menu.Root;
    var menuUiEntity = new Entity("MainMenuUI")
    {
        new UIComponent
        {
            IsFullScreen = true,
            Page = page,
            Resolution = new Vector3(1280, 720, 1000),
        },
    };
    scene.Entities.Add(menuUiEntity);

    void Preview()
    {
        inMainMenu = false;
        page.RootElement = overlay;
        overlay.VerticalAlignment = VerticalAlignment.Top;
        status.Text = "Map preview   Esc: main menu";
        StartGameScene(selection.ResolvePath());
    }

    void BeginSession(SessionSetup options)
    {
        inMainMenu = false;
        setup = options;
        page.RootElement = overlay;
        status.Text = "Connecting...";
        pending = Task.Run(() => connection.ConnectAsync(options, shutdown.Token));
    }
}

async Task CloseSession()
{
    shutdown.Cancel();
    try
    {
        if (pending is not null)
        {
            await pending.ConfigureAwait(false);
        }
    }
    catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
    {
        Console.WriteLine("Session request cancelled on exit.");
    }
    catch (Exception ex) when (IsSessionError(ex))
    {
        Console.Error.WriteLine(ex.Message);
    }
    finally
    {
        shutdown.Dispose();
        await connection.DisposeAsync().ConfigureAwait(false);
    }
}

void Update(Scene _, GameTime gameTime)
{
    if (inMainMenu)
    {
        menu!.Update(game.Input);
        return;
    }

    if (closing is null && game.Input.IsKeyPressed(Keys.Escape))
    {
        status!.Text = "Leaving session...";
        closing = CloseSession();
    }

    if (closing is not null)
    {
        if (!closing.IsCompleted)
        {
            return;
        }

        closing.GetAwaiter().GetResult();
        closing = null;
        pending = null;
        shutdown = new CancellationTokenSource();
        connection = new StrideSession();
        setup = null;
        error = null;
        countries = [];
        lobbyIndex = countryIndex = 0;
        if (sphereEntity is not null)
        {
            activeScene!.Entities.Remove(sphereEntity);
            activeScene.Entities.Remove(borderEntity!);
            sphereEntity = borderEntity = null;
            activeCameraEntity?.Remove<GlobeOrbitCameraController>();
            activeCameraEntity?.Remove<GlobePickScript>();
        }

        overlay!.VerticalAlignment = VerticalAlignment.Center;
        menu!.ShowMain();
        page.RootElement = menu.Root;
        inMainMenu = true;
        return;
    }

    if (setup is not null)
    {
        UpdateSession(status!, setup);
    }

    if (sphereEntity is null)
    {
        return;
    }

    spinAngle += (float)gameTime.Elapsed.TotalSeconds * 0.6f;
    sphereEntity.Transform.Rotation = Quaternion.RotationAxis(Vector3.UnitY, spinAngle);
}

static bool IsSessionError(Exception ex) => ex is IOException or SocketException or TimeoutException or InvalidDataException
    or UnauthorizedAccessException or InvalidOperationException or ArgumentException or ContentMismatchException
    or CommandRejectedException or RemoteRequestException;

void UpdateSession(TextBlock text, SessionSetup options)
{
    if (pending is { IsCompleted: false })
    {
        text.Text = "Waiting for server...   Esc: main menu";
        return;
    }

    if (pending is { } completed)
    {
        pending = null;
        try
        {
            completed.GetAwaiter().GetResult();
            error = null;
        }
        catch (Exception ex) when (IsSessionError(ex))
        {
            error = ex.Message;
        }
    }

    var notice = error is null ? "" : $"\n{error}";
    var ct = shutdown.Token;
    if (connection.State is not { } state || connection.Session is not { } session)
    {
        if (!connection.IsConnected || options.Address is null)
        {
            text.Text = $"Could not open session. Esc: main menu{notice}";
            return;
        }

        var lobbies = connection.Lobbies;
        lobbyIndex = MoveSelection(lobbyIndex, lobbies.Length + 1);
        var existing = lobbyIndex == lobbies.Length ? null : lobbies[lobbyIndex];
        var label = existing is null ? $"Create game: {options.WorldId}" : $"Join {existing.Name} ({existing.PlayerCount} players)";
        text.Text = $"Multiplayer   {lobbyIndex + 1}/{lobbies.Length + 1}\n{label}\nLeft/Right: browse   Enter: open   R: refresh   Esc: main menu{notice}";
        if (game.Input.IsKeyPressed(Keys.R))
        {
            pending = connection.RefreshAsync(ct);
        }
        else if (game.Input.IsKeyPressed(Keys.Enter))
        {
            pending = Task.Run(() => connection.OpenAsync(options, existing, ct));
        }

        return;
    }

    if (state.EndReason is { } reason)
    {
        text.Text = $"Session ended: {reason}\nEsc: main menu";
        return;
    }

    var controlled = state.GetControlledCountry(session.PlayerId);
    var role = controlled?.DisplayName ?? "Spectator";
    if (state.Stage == SessionStage.Lobby)
    {
        if (countries.Length == 0)
        {
            countries = state.Countries.Where(c => c.ControllableEntityId.HasValue).ToArray();
        }

        countryIndex = MoveSelection(countryIndex, countries.Length + 1);
        var choice = countryIndex == 0 ? null : countries[countryIndex - 1];
        var owner = choice is null ? null : state.Players.FirstOrDefault(p => p.ControlledEntityId == choice.ControllableEntityId);
        var label = choice is null ? "Spectate" : $"{choice.Tag} - {choice.DisplayName} ({owner?.Name ?? "available"})";
        var host = state.HostPlayerId == session.PlayerId;
        var hosting = connection.HostPort is { } port ? $"   TCP port {port}" : "";
        text.Text = $"{state.WorldName}   {state.Players.Count} players{hosting}\nPlaying as: {role}\n\n{countryIndex + 1}/{countries.Length + 1}   {label}\n" +
            "Left/Right: browse   Enter: select   Esc: main menu\n" +
            (host ? "S: start game" : "Waiting for host to start") + notice;
        if (game.Input.IsKeyPressed(Keys.Enter))
        {
            pending = session.SendCommandAsync(new SelectEntityCommand(choice?.ControllableEntityId), ct);
        }
        else if (host && game.Input.IsKeyPressed(Keys.S))
        {
            pending = session.StartGameAsync(ct: ct);
        }

        return;
    }

    if (sphereEntity is null)
    {
        StartGameScene(connection.MapPath!);
        overlay!.VerticalAlignment = VerticalAlignment.Top;
    }

    text.Text = $"{role}   {state.CurrentDate:yyyy-MM-dd}   Tick {state.TickNumber}   {state.Stage}   Speed {state.Speed}\n" +
        $"Space: pause/resume   Up/Down: speed   Esc: main menu{notice}";
    if (game.Input.IsKeyPressed(Keys.Space))
    {
        pending = session.SendCommandAsync(state.Stage == SessionStage.Paused ? new ResumePlayerCommand() : new PausePlayerCommand(), ct);
    }
    else if (game.Input.IsKeyPressed(Keys.Up) || game.Input.IsKeyPressed(Keys.Down))
    {
        var speed = state.Speed + (game.Input.IsKeyPressed(Keys.Up) ? 1 : -1);
        if (GameSettings.IsValidSpeed(speed))
        {
            pending = session.SendCommandAsync(new SetSpeedPlayerCommand(speed), ct);
        }
    }
}

int MoveSelection(int index, int count)
{
    var delta = game.Input.IsKeyPressed(Keys.Right) ? 1 : game.Input.IsKeyPressed(Keys.Left) ? -1 : 0;
    return (index + delta + count) % count;
}

void StartGameScene(string geoJsonPath)
{
    if (activeScene is null)
    {
        return;
    }

    sphereEntity = game.Create3DPrimitive(
        PrimitiveModelType.Sphere,
        new Primitive3DEntityOptions
        {
            EntityName = "GameSphere",
            Material = game.CreateFlatMaterial(new Color(255, 128, 40)),
            Size = new Vector3(SphereDiameter),
        });

    sphereEntity.Transform.Position = Vector3.Zero;
    activeScene.Entities.Add(sphereEntity);

    // The toolkit maps Primitive3DEntityOptions.Size.X to SphereProceduralModel.Radius,
    // so the sphere's actual radius equals SphereDiameter (despite the name).
    var globeRadius = SphereDiameter;

    borderEntity = GeoJsonBorderLines.CreateEntity(
        game,
        geoJsonPath,
        globeRadius,
        borderColor: new Color(235, 245, 255),
        maxSegments: 2_000_000);
    borderEntity.Transform.Position = Vector3.Zero;
    activeScene.Entities.Add(borderEntity);

    var provinceIndex = GeoJsonProvinceIndex.Load(geoJsonPath);

    if (activeCameraEntity is not null)
    {
        activeCameraEntity.Add(new GlobeOrbitCameraController
        {
            Target = Vector3.Zero,
            Radius = 12f,
            MinRadius = globeRadius + 1f,
            MaxRadius = 30f,
            OrbitSensitivity = 0.012f,
            ZoomSensitivity = 0.75f,
        });

        if (activeCameraEntity.Get<CameraComponent>() is { } cameraComponent)
        {
            activeCameraEntity.Add(new GlobePickScript
            {
                Camera = cameraComponent,
                ProvinceIndex = provinceIndex,
                GlobeRadius = globeRadius,
            });
        }
    }

    global::System.Console.WriteLine(
        $"Game scene started. Borders drawn from {geoJsonPath} provinces={provinceIndex.FeatureCount}");
}

internal sealed class GeoJsonSelection
{
    public bool IsPreview => !string.IsNullOrWhiteSpace(customPath);
    public string WorldId => useFullWorld ? "world_admin1" : "grid4";

    private readonly string? customPath;
    private readonly bool useFullWorld;

    private GeoJsonSelection(string? customPath, bool useFullWorld)
    {
        this.customPath = customPath;
        this.useFullWorld = useFullWorld;
    }

    public static GeoJsonSelection Parse(string[] args)
    {
        string? customPath = null;
        var useFullWorld = true;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if (arg.Equals("--full-world", StringComparison.OrdinalIgnoreCase))
            {
                useFullWorld = true;
                continue;
            }

            if (arg.Equals("--grid", StringComparison.OrdinalIgnoreCase)
                || arg.Equals("--small", StringComparison.OrdinalIgnoreCase))
            {
                useFullWorld = false;
                continue;
            }

            if (arg.StartsWith("--geojson=", StringComparison.OrdinalIgnoreCase))
            {
                customPath = arg["--geojson=".Length..].Trim('"');
                continue;
            }

            if (arg.Equals("--geojson", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                customPath = args[i + 1].Trim('"');
                i++;
            }
        }

        return new GeoJsonSelection(customPath, useFullWorld);
    }

    public string ResolvePath()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(customPath);
        foreach (var candidate in new[] { customPath, Path.Combine(AppContext.BaseDirectory, customPath) })
        {
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        throw new FileNotFoundException($"GeoJSON file not found: '{customPath}'.", customPath);
    }
}








