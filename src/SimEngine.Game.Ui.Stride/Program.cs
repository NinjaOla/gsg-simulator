using SimEngine.Client;
using SimEngine.Contracts;
using SimEngine.Game.Ui.Stride;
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

using var game = new Game();
var selection = GeoJsonSelection.Parse(args);
var address = args.FirstOrDefault(a => a.StartsWith("--connect=", StringComparison.OrdinalIgnoreCase))?["--connect=".Length..];
var playerName = args.FirstOrDefault(a => a.StartsWith("--name=", StringComparison.OrdinalIgnoreCase))?["--name=".Length..] ?? "Stride";
using var shutdown = new CancellationTokenSource();
var connection = new StrideSession();
Task? pending = null;
string? error = null;
int lobbyIndex = 0;
int countryIndex = 0;
CountryState[] countries = [];
TextBlock? status = null;

Entity? sphereEntity = null;
Action? begin = null;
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
    shutdown.Cancel();
    try
    {
        pending?.GetAwaiter().GetResult();
    }
    catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
    {
        Console.WriteLine("Session request cancelled on exit.");
    }
    finally
    {
        connection.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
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

    var menuLayout = new StackPanel
    {
        Orientation = Orientation.Vertical,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    menuLayout.Children.Add(new TextBlock
    {
        Text = "GSG Simulator",
        TextColor = new Color(242, 247, 252),
        TextSize = 48f,
        Font = menuFont,
    });

    menuLayout.Children.Add(new TextBlock
    {
        Text = selection.IsPreview ? "Map preview" : address is null ? "Single player" : $"Multiplayer: {address}",
        TextColor = new Color(198, 214, 226),
        TextSize = 24f,
        Font = menuFont,
    });

    menuLayout.Children.Add(new TextBlock
    {
        Text = "Press Enter or click Start",
        TextColor = new Color(176, 196, 214),
        TextSize = 16f,
        Font = menuFont,
    });

    menuLayout.Children.Add(new TextBlock
    {
        Text = " ",
        TextSize = 10f,
    });

    var startButton = new Button
    {
        Content = new Border
        {
            Width = 360f,
            BackgroundColor = new Color(36, 122, 196, 255),
            BorderColor = new Color(202, 225, 242, 255),
            BorderThickness = new Thickness(2f, 2f, 2f, 2f),
            Padding = new Thickness(24f, 14f, 24f, 14f),
            HorizontalAlignment = HorizontalAlignment.Center,
            Content = new TextBlock
            {
                Text = "START GAME",
                TextColor = new Color(248, 251, 255),
                TextSize = 26f,
                TextAlignment = TextAlignment.Center,
                Font = menuFont,
            },
        },
        SizeToContent = true,
        ClickMode = ClickMode.Release,
    };
    menuLayout.Children.Add(startButton);

    menuLayout.Children.Add(new TextBlock
    {
        Text = " ",
        TextSize = 6f,
    });

    var exitButton = new Button
    {
        Content = new Border
        {
            Width = 360f,
            BackgroundColor = new Color(150, 54, 54, 255),
            BorderColor = new Color(242, 206, 206, 255),
            BorderThickness = new Thickness(2f, 2f, 2f, 2f),
            Padding = new Thickness(24f, 12f, 24f, 12f),
            HorizontalAlignment = HorizontalAlignment.Center,
            Content = new TextBlock
            {
                Text = "EXIT",
                TextColor = new Color(255, 245, 245),
                TextSize = 22f,
                TextAlignment = TextAlignment.Center,
                Font = menuFont,
            },
        },
        SizeToContent = true,
        ClickMode = ClickMode.Release,
    };
    exitButton.Click += (_, _) => game.Exit();
    menuLayout.Children.Add(exitButton);

    var menuRoot = new Grid
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
    };
    menuRoot.Children.Add(menuLayout);
    var menuUiEntity = new Entity("MainMenuUI")
    {
        new UIComponent
        {
            IsFullScreen = true,
            Page = new UIPage { RootElement = menuRoot },
        },
    };
    scene.Entities.Add(menuUiEntity);

    void BeginSession()
    {
        if (!inMainMenu)
        {
            return;
        }

        inMainMenu = false;
        if (selection.IsPreview)
        {
            scene.Entities.Remove(menuUiEntity);
            StartGameScene(selection.ResolvePath());
            return;
        }

        menuLayout.Children.Clear();
        overlay = menuLayout;
        status = new TextBlock { TextSize = 22f, TextColor = Color.White, Font = menuFont, Text = "Connecting..." };
        menuLayout.Children.Add(status);
        pending = Task.Run(() => connection.ConnectAsync(address, playerName, selection.WorldId, shutdown.Token));
    }

    startButton.Click += (_, _) => BeginSession();
    begin = BeginSession;
}

void Update(Scene _, GameTime gameTime)
{
    if (game.Input.IsKeyPressed(Keys.Escape))
    {
        game.Exit();
        return;
    }

    if (inMainMenu)
    {
        if (game.Input.IsKeyPressed(Keys.Enter) || game.Input.IsKeyPressed(Keys.S))
        {
            begin?.Invoke();
        }

        return;
    }

    if (status is not null)
    {
        UpdateSession(status);
    }

    if (sphereEntity is null)
    {
        return;
    }

    spinAngle += (float)gameTime.Elapsed.TotalSeconds * 0.6f;
    sphereEntity.Transform.Rotation = Quaternion.RotationAxis(Vector3.UnitY, spinAngle);
}

void UpdateSession(TextBlock text)
{
    if (pending is { IsCompleted: false })
    {
        text.Text = "Waiting for server...   Esc: exit";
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
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or InvalidDataException
            or InvalidOperationException or ArgumentException or ContentMismatchException or CommandRejectedException or RemoteRequestException)
        {
            error = ex.Message;
        }
    }

    var notice = error is null ? "" : $"\n{error}";
    var ct = shutdown.Token;
    if (connection.State is not { } state || connection.Session is not { } session)
    {
        if (!connection.IsConnected || address is null)
        {
            text.Text = $"Could not open session. Esc: exit{notice}";
            return;
        }

        var lobbies = connection.Lobbies;
        lobbyIndex = MoveSelection(lobbyIndex, lobbies.Length + 1);
        var existing = lobbyIndex == 0 ? null : lobbies[lobbyIndex - 1];
        var label = existing is null ? $"Create game: {selection.WorldId}" : $"Join {existing.Name} ({existing.PlayerCount} players)";
        text.Text = $"Multiplayer   {lobbyIndex + 1}/{lobbies.Length + 1}\n{label}\nLeft/Right: browse   Enter: open   R: refresh   Esc: exit{notice}";
        if (game.Input.IsKeyPressed(Keys.R))
        {
            pending = connection.RefreshAsync(ct);
        }
        else if (game.Input.IsKeyPressed(Keys.Enter))
        {
            pending = Task.Run(() => connection.OpenAsync(selection.WorldId, existing, ct));
        }

        return;
    }

    if (state.EndReason is { } reason)
    {
        text.Text = $"Session ended: {reason}\nEsc: exit";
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
        text.Text = $"{state.WorldName}   {state.Players.Count} players\nPlaying as: {role}\n\n{countryIndex + 1}/{countries.Length + 1}   {label}\n" +
            "Left/Right: browse   Enter: select   Esc: exit\n" +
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
        $"Space: pause/resume   Up/Down: speed   Esc: exit{notice}";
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

    var borderEntity = GeoJsonBorderLines.CreateEntity(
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








