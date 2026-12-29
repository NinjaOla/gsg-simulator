using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SimEngine.Client;
using SimEngine.Contracts;
using SimEngine.Game.Ui.Stride;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.Server;
using SimEngine.Telemetry;
using Stride.CommunityToolkit.Engine;
using Stride.CommunityToolkit.Games;
using Stride.CommunityToolkit.Rendering.Compositing;
using Stride.Rendering.Compositing;
using Stride.Rendering.ProceduralModels;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Games;
using Stride.Graphics;
using Stride.Input;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;
using System.Net.Sockets;

if (args is ["--editor", .. var editorArgs])
{
    WorldEditorScene.Run(editorArgs);
    return;
}

using var telemetry = TelemetryHost.Start();
var loggerFactory = telemetry?.Services.GetRequiredService<ILoggerFactory>();

if (args is [ServerProcess.Switch, ..])
{
    StrideSession.RunChildAsync(args, loggerFactory).GetAwaiter().GetResult();
    return;
}

using var game = new Game();
var selection = GeoJsonSelection.Parse(args);
var address = args.FirstOrDefault(a => a.StartsWith("--connect=", StringComparison.OrdinalIgnoreCase))?["--connect=".Length..];
var playerName = args.FirstOrDefault(a => a.StartsWith("--name=", StringComparison.OrdinalIgnoreCase))?["--name=".Length..] ?? "Stride";
var shutdown = new CancellationTokenSource();
var connection = new StrideSession(loggerFactory);
SessionSetup? setup = null;
StrideMainMenu? menu = null;
var page = new UIPage();
Task? pending = null;
Task? closing = null;
string? error = null;
string? savedName = null;
int lobbyIndex = 0;
int countryIndex = 0;
CountryState[] countries = [];
TextBlock? status = null;
TextBlock? date = null;
bool showUiText = true;

var globes = new List<(Entity Entity, Texture Texture)>();
GlobeOrbitCameraController? orbit = null;
WeatherOverlay? weather = null;
SimulatedWeatherOverlay? simulatedWeather = null;
ClimateOverlay? climate = null;
Entity? borderEntity = null;
GlobeLand? physicalLand = null;
GlobeLand? populationLand = null;
Func<DemographicView?, GlobeLand>? createPopulationLand = null;
PopulationSurface? populationSurface = null;
LandShading? landShading = null;
GlobeLand? barriers = null;
GlobeLines? rivers = null;
GlobeLines? roads = null;
GlobeLines? railways = null;
GlobeLines? frontier = null;
MapModePanel? mapModes = null;
SettlementOverlay? settlements = null;
var settlementMarkers = new Canvas();
var unitMarkers = new Canvas();
StackPanel? overlay = null;
var globeLabels = new Canvas();
var stationMarkers = new Canvas();
var gameHud = new UniformGrid();
Scene? activeScene = null;
Entity? activeCameraEntity = null;
bool inMainMenu = true;
Texture? starfield = null;
const float GlobeRadius = 4.5f;
const string CameraHelp = "Wheel: zoom   Right drag: orbit   Home: reset   U: toggle UI text";

try
{
    game.Run(start: Start, update: Update);
}
finally
{
    weather?.Dispose();
    simulatedWeather?.Dispose();
    climate?.Dispose();
    physicalLand?.Dispose();
    populationLand?.Dispose();
    landShading?.Dispose();
    barriers?.Dispose();
    rivers?.Dispose();
    roads?.Dispose();
    railways?.Dispose();
    frontier?.Dispose();
    settlements?.Dispose();
    foreach (var globe in globes)
        globe.Texture.Dispose();
    starfield?.Dispose();
    (closing ?? CloseSession()).GetAwaiter().GetResult();
}

void Start(Scene rootScene)
{
    game.Window.AllowUserResizing = true;
    // Keep exposure fixed and avoid bloom on fine borders and text against the dark sky.
    game.SceneSystem.GraphicsCompositor = GraphicsCompositorHelper.CreateDefault(enablePostEffects: false).AddUIStage();
    activeCameraEntity = game.Add3DCamera();
    game.AddDirectionalLight().Get<LightComponent>().Intensity = 3f;

    activeScene = rootScene;
    var scene = activeScene;

    var menuFont = game.Content.Load<SpriteFont>("StrideDefaultFont");

    overlay = new StackPanel
    {
        Orientation = Orientation.Vertical,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    status = new TextBlock { TextSize = 22f, TextColor = new Color(210, 219, 230), Font = menuFont };
    date = new TextBlock
    {
        TextSize = 22f, TextColor = new Color(210, 219, 230), Font = menuFont,
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, 20, 20, 0), Visibility = Visibility.Collapsed,
    };
    overlay.Children.Add(status);
    gameHud.Children.Add(settlementMarkers);
    gameHud.Children.Add(unitMarkers);
    gameHud.Children.Add(overlay);
    gameHud.Children.Add(date);
    gameHud.Children.Add(globeLabels);
    gameHud.Children.Add(stationMarkers);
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
#if DEBUG
    scene.Entities.Add(new Entity("UiTreeDumper") { new UiTreeDumper() });
#endif

    void Preview()
    {
        inMainMenu = false;
        page.RootElement = gameHud;
        overlay.VerticalAlignment = VerticalAlignment.Top;
        var path = selection.ResolvePath();
        var asset = WorldCatalog.All.FirstOrDefault(a => a.MapPath == Path.GetFullPath(path));
        StartGameScene(path, asset?.Universe);
    }

    void BeginSession(SessionSetup options)
    {
        inMainMenu = false;
        setup = options;
        page.RootElement = gameHud;
        status.Text = "Connecting...";
        pending = Task.Run(() => connection.ConnectAsync(options, shutdown.Token));
    }
}

static void PopulateStarfield(Texture sky, CommandList commands)
{
    var random = new Random(1836);
    var size = sky.Width;
    var pixels = new Color[size * size];
    var space = new Color(5, 10, 24);
    for (var face = 0; face < 6; face++)
    {
        Array.Fill(pixels, space);
        for (var i = 0; i < 4000; i++)
        {
            var x = random.Next(1, size - 1);
            var y = random.Next(1, size - 1);
            // Cube corners cover less sky per texel than face centers.
            var u = (2f * x + 1f) / size - 1f;
            var v = (2f * y + 1f) / size - 1f;
            if (random.NextSingle() > MathF.Pow(1f + u * u + v * v, -1.5f))
            {
                continue;
            }

            var tint = Color.Lerp(new Color(155, 196, 255), new Color(255, 231, 201), random.NextSingle());
            var brightness = random.NextSingle();
            var center = y * size + x;
            pixels[center] = Color.Lerp(space, tint, 0.3f + 0.7f * brightness * brightness);
            if (brightness > 0.94f)
            {
                var glow = Color.Lerp(space, tint, 0.36f);
                pixels[center - 1] = pixels[center + 1] = glow;
                pixels[center - size] = pixels[center + size] = glow;
            }
        }

        sky.SetData(commands, pixels, arraySlice: face);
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
        UiTelemetry.RecordAction("stride", "Leave session");
        overlay!.Visibility = Visibility.Visible;
        date!.Visibility = Visibility.Collapsed;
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
        connection = new StrideSession(loggerFactory);
        setup = null;
        error = null;
        savedName = null;
        countries = [];
        lobbyIndex = countryIndex = 0;
        if (globes.Count > 0)
        {
            climate?.Dispose();
            climate = null;
            physicalLand?.Dispose();
            physicalLand = null;
            populationLand?.Dispose();
            populationLand = null;
            createPopulationLand = null;
            populationSurface = null;
            landShading?.Dispose();
            landShading = null;
            barriers?.Dispose();
            barriers = null;
            rivers?.Dispose();
            rivers = null;
            roads?.Dispose();
            roads = null;
            railways?.Dispose();
            railways = null;
            frontier?.Dispose();
            frontier = null;
            if (mapModes != null) gameHud.Children.Remove(mapModes.Panel);
            mapModes = null;
            settlements?.Dispose();
            settlements = null;
            settlementMarkers.Children.Clear();
            unitMarkers.Children.Clear();
            if (weather is not null)
            {
                gameHud.Children.Remove(weather.Panel);
                weather.Dispose();
                weather = null;
            }
            if (simulatedWeather is not null)
            {
                gameHud.Children.Remove(simulatedWeather.Details);
                gameHud.Children.Remove(simulatedWeather.Choices);
                simulatedWeather.Dispose();
                simulatedWeather = null;
            }
            foreach (var globe in globes)
            {
                activeScene!.Entities.Remove(globe.Entity);
                globe.Texture.Dispose();
            }
            globes.Clear();
            globeLabels.Children.Clear();
            stationMarkers.Children.Clear();
            activeScene!.Entities.Remove(borderEntity!);
            borderEntity = null;
            orbit = null;
            activeCameraEntity?.Remove<GlobeOrbitCameraController>();
            activeCameraEntity?.Remove<GlobePickScript>();
        }

        showUiText = true;
        globeLabels.Visibility = Visibility.Visible;
        overlay!.Visibility = Visibility.Visible;
        date!.Visibility = Visibility.Collapsed;
        overlay.VerticalAlignment = VerticalAlignment.Center;
        overlay.BackgroundColor = Color.Transparent;
        status!.TextSize = 22f;
        menu!.ShowMain();
        page.RootElement = menu.Root;
        inMainMenu = true;
        return;
    }

    if (orbit is not null && game.Input.IsKeyPressed(Keys.U))
        showUiText = !showUiText;
    if (simulatedWeather != null && orbit != null && connection.State is { } world)
    {
        simulatedWeather.Update(game.Input, game.GraphicsContext.CommandList, orbit, world.CurrentDate, showUiText,
            (float)gameTime.Elapsed.TotalSeconds);
    }
    if (orbit != null && mapModes != null)
    {
        mapModes.Update(game.Input, !orbit.InOverview && orbit.Target.IsHome);
        ApplyLayers();
        if (mapModes.VisibleLayers.HasFlag(MapLayers.Population) && createPopulationLand != null &&
            orbit is { InOverview: false, Target.IsHome: true })
        {
            var view = connection.State?.Demographics;
            if (view != null && populationSurface?.NeedsResize(view) == true)
            {
                populationLand?.Dispose();
                populationLand = null;
            }
            populationLand ??= createPopulationLand(view);
            if (view != null)
                populationSurface!.Update(game.GraphicsContext.CommandList, view);
        }
    }
    globeLabels.Visibility = showUiText ? Visibility.Visible : Visibility.Collapsed;
    overlay!.Visibility = Visibility.Visible;

    if (setup is not null)
    {
        UpdateSession(status!, setup);
    }
    else if (orbit is not null)
    {
        overlay.Visibility = showUiText ? Visibility.Visible : Visibility.Collapsed;
        status!.Text = $"Map preview   Esc: main menu\n{CameraHelp}{orbit.TargetHelp}{MapSelection()}";
    }

    if (orbit is not null && connection.State is { } clock)
    {
        date!.Text = $"{clock.CurrentDate:yyyy-MM-dd HH:mm}";
        date.Visibility = Visibility.Visible;
    }
    else
    {
        date!.Visibility = Visibility.Collapsed;
    }

    if (weather is not null && orbit is not null)
    {
        var state = connection.State;
        weather.Update(game.Input, game.GraphicsContext.CommandList, orbit, state?.CurrentDate,
            state?.TickDuration ?? TimeSpan.FromHours(1), state?.Weather, showUiText, mapModes!.Selected);
    }
    var showPopulation = mapModes?.VisibleLayers.HasFlag(MapLayers.Population) == true && populationLand != null &&
        orbit is { InOverview: false, Target.IsHome: true };
    physicalLand?.Update(!showPopulation);
    populationLand?.Update(showPopulation);
    barriers?.Update();
    if (orbit != null)
    {
        rivers?.Update(game.GraphicsContext.CommandList, orbit);
        roads?.Update(game.GraphicsContext.CommandList, orbit);
        railways?.Update(game.GraphicsContext.CommandList, orbit);
        frontier?.Update(game.GraphicsContext.CommandList, orbit);
    }
}

void ApplyLayers()
{
    var layers = mapModes!.VisibleLayers;
    landShading?.Update(mapModes.Selected == SimEngine.Game.Ui.Stride.MapMode.ShadedTerrain);
    if (roads != null) roads.Visible = layers.HasFlag(MapLayers.Roads);
    if (railways != null) railways.Visible = layers.HasFlag(MapLayers.Railways);
    if (rivers != null) rivers.Visible = layers.HasFlag(MapLayers.Rivers);
    if (settlements != null) settlements.Layers = layers;
    if (activeCameraEntity?.Get<GlobePickScript>()?.Units is { } units) units.Layers = layers;
    if (simulatedWeather?.Active != true)
        borderEntity!.Get<ModelComponent>().Enabled = !mapModes.IsBaseMap || layers.HasFlag(MapLayers.Borders);
    if (frontier != null) frontier.Visible = layers.HasFlag(MapLayers.Borders);
}

static bool IsSessionError(Exception ex) => ex is IOException or SocketException or TimeoutException or InvalidDataException
    or UnauthorizedAccessException or InvalidOperationException or ArgumentException or ContentMismatchException
    or CommandRejectedException or RemoteRequestException;

string MapSelection()
{
    var layers = mapModes?.VisibleLayers ?? MapLayers.None;
    var mapHelp = "";
    if (mapModes?.IsBaseMap == true)
    {
        if (roads != null) mapHelp += roads.Visible ? "   J: hide roads" : "   J: show roads";
        if (connection.Settlements.Count > 0) mapHelp += (layers & MapLayers.Places) != 0 ? "   C: hide towns" : "   C: show towns";
        if (railways != null || connection.Hubs.Count > 0) mapHelp += (layers & MapLayers.RailAndHubs) != 0 ? "   K: hide rail/hubs" : "   K: show rail/hubs";
    }
    if (layers.HasFlag(MapLayers.Population) && connection.Population is { } grid &&
        orbit is { InOverview: false, Target.IsHome: true })
    {
        var source = grid.Assignments.Count > 0 ? "Map-adjusted Eurostat" :
            grid.Tiles == null ? "Eurostat" : "WorldPop estimate";
        var label = populationSurface?.Live == true ? "Campaign" : $"{source} {grid.Year} baseline";
        mapHelp += $"\n{label} residents/km²: teal 1-9, green 10-99, yellow 100-999, orange 1,000+";
        if (activeCameraEntity?.Get<GlobePickScript>() is { OnLand: true, SelectedLocation: { } location })
            mapHelp += "\n" + populationSurface?.Inspect(location.Longitude, location.Latitude);
    }
    if (physicalLand == null || orbit is not { InOverview: false, Target.IsHome: true } ||
        activeCameraEntity?.Get<GlobePickScript>() is not { SelectedLocation: { } point } pick)
        return mapHelp;

    var place = pick.SelectedProvince?.Name ?? (pick.OnLand ? "Land" : "Water");
    if (!(layers.HasFlag(MapLayers.Population) && populationSurface?.Live == true) &&
        pick.SelectedProvince is { } province && connection.StartingOwners.TryGetValue(province.Id, out var owner))
        place += $" ({owner})";
    if (connection.Ground?.IsBlocked(new(point.Longitude, point.Latitude)) == true)
        place += " (impassable)";
    if (pick.SelectedPlace is { } item && (layers & item.Layer) != 0 && orbit.Zoom >= item.Style.MinZoom && item.Name != place)
        place = $"{item.Name}, {place}";
    var scale = orbit.Target.Body is { } body
        ? $"   ~{orbit.UnitsPerPixel * body.RadiusKm * 1000 / orbit.Target.Radius:F0} m/pixel at centre" : "";
    return $"{mapHelp}\n{place}   Lat {point.Latitude:F4}   Lon {point.Longitude:F4}{scale}";
}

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

    var notice = error != null ? $"\n{error}" : savedName == null ? "" : $"\nSaved {savedName}";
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
        // The server decides the weather of games on it; this only shows it.
        var simulated = existing?.SimulatedWeather ??
            connection.Worlds.Any(w => w.WorldId == options.WorldId && w.AlwaysSimulatedWeather);
        var label = (existing is null ? $"Create game: {options.WorldId}" : $"Join {existing.Name} ({existing.PlayerCount} players)") +
            string.Concat((existing?.AddOns ?? options.AddOns).Select(a => $" + {a}")) + (simulated ? "   Weather: simulated" : "");
        text.Text = $"Multiplayer   {lobbyIndex + 1}/{lobbies.Length + 1}\n{label}\nLeft/Right: browse   Enter: open   R: refresh   Esc: main menu{notice}";
        if (game.Input.IsKeyPressed(Keys.R))
        {
            UiTelemetry.RecordAction("stride", "Refresh games");
            pending = connection.RefreshAsync(ct);
        }
        else if (game.Input.IsKeyPressed(Keys.Enter))
        {
            UiTelemetry.RecordAction("stride", existing is null ? "Create game" : "Join game");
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
    var labels = state.Labels;
    var role = controlled == null ? labels.Format("ui.lobby.spectator") : labels.Country(controlled.Tag, controlled.DisplayName);
    if (state.Stage == SessionStage.Lobby)
    {
        if (countries.Length == 0)
        {
            countries = state.Countries.Where(c => c.ControllableEntityId.HasValue).ToArray();
        }

        countryIndex = MoveSelection(countryIndex, countries.Length + 1);
        var choice = countryIndex == 0 ? null : countries[countryIndex - 1];
        var owner = choice is null ? null : state.Players.FirstOrDefault(p => p.ControlledEntityId == choice.ControllableEntityId);
        var label = choice is null ? "Spectate" : $"{choice.Tag} - {labels.Country(choice.Tag, choice.DisplayName)} ({owner?.Name ?? "available"})";
        var host = state.HostPlayerId == session.PlayerId;
        var hosting = connection.HostPort is { } port ? $"   TCP port {port}" : "";
        text.Text = $"{state.WorldName}   {state.Players.Count} players{hosting}\nPlaying as: {role}\n\n{countryIndex + 1}/{countries.Length + 1}   {label}\n" +
            "Left/Right: browse   Enter: select   Esc: main menu\n" +
            (host ? "S: start game" : "Waiting for host to start") + notice;
        if (game.Input.IsKeyPressed(Keys.Enter))
        {
            UiTelemetry.RecordAction("stride", "Select country");
            pending = session.SendCommandAsync(new SelectEntityCommand(choice?.ControllableEntityId), ct);
        }
        else if (host && game.Input.IsKeyPressed(Keys.S))
        {
            UiTelemetry.RecordAction("stride", "Start game");
            pending = session.StartGameAsync(ct: ct);
        }

        return;
    }

    if (globes.Count == 0)
    {
        StartGameScene(connection.MapPath!, connection.Universe);
        overlay!.VerticalAlignment = VerticalAlignment.Top;
        if (state.SimulatedWeather)
        {
            overlay.BackgroundColor = new Color(9, 20, 38, 205);
            text.TextSize = 17f;
        }
    }

    var news = state.News is { Count: > 0 } headlines ? $"\n{labels.FormatEvent(headlines[^1])}" : "";
    var readings = "";
    var inspectingPopulation = mapModes?.VisibleLayers.HasFlag(MapLayers.Population) == true &&
        populationSurface?.Live == true && orbit is { InOverview: false, Target.IsHome: true };
    text.TextSize = state.SimulatedWeather || inspectingPopulation ? 17f : 22f;
    if (!inspectingPopulation && simulatedWeather is null && state.Weather is { } summary && connection.ClimateMap is { } map &&
        orbit is { InOverview: false } && orbit.Target.IsHome)
    {
        if (climate != null)
            readings = climate.Readings(summary);
        var time = new EarthTemperature(state.CurrentDate, state.TickDuration) { YearDays = map.YearDays };
        foreach (var s in summary.Stations)
        {
            var station = map.Region(s.CellId);
            var temperature = time.TemperatureC10(station, s.TemperatureC10, s.SoilMm10, s.RainMm10 + s.SnowfallMm10 > 0);
            readings += $"\n{station.Name} [{s.CellId}]: {temperature / 10m:F1} C   rain {s.RainMm10 / 10m:F1} mm   snow {s.SnowfallMm10 / 10m:F1} mm   {s.Hazards}";
        }
    }
    overlay!.Visibility = showUiText || error is not null ? Visibility.Visible : Visibility.Collapsed;
    var canSave = (connection.GroundUnits || connection.ClimateMap?.HasNormals == false) && state.HostPlayerId == session.PlayerId;
    var saveHelp = canSave ? "   F5: save" : "";
    var unitHelp = "";
    if (controlled != null && orbit is { InOverview: false, Target.IsHome: true } &&
        activeCameraEntity?.Get<GlobePickScript>() is { Units: { } units } picker)
    {
        var selected = state.Units.FirstOrDefault(u => u.Id == units.Selected);
        if (game.Input.IsKeyPressed(Keys.T))
            units.DeployTypeIndex = (units.DeployTypeIndex + 1) % connection.UnitTypes.Count;
        var deployType = connection.UnitTypes[units.DeployTypeIndex];
        unitHelp = $"\nT: type   Click land, P: deploy {deployType}   Left-click unit: select   N: cycle units" +
            "\nRight-click: move/redirect   Shift+right-click: queue waypoint   X: stop";
        if (selected != null)
        {
            unitHelp += $"\nUnit {selected.Id} ({selected.TypeId}) {selected.Strength}%: {(!selected.Moving ? "idle" : selected.OnRoad ? "road" : "off-road")}";
            unitHelp += selected.Supplied ? "   supplied" : "   out of supply";
            if (selected.Defending != null) unitHelp += $"   defending {selected.Defending}";
            if (selected.FrontContacts.Length > 0) unitHelp += $"   front: {selected.FrontContacts.Length} opposing";
            if (selected.Moving) unitHelp += $"   ETA {state.CurrentDate + selected.Remaining:yyyy-MM-dd HH:mm}";
        }
        if (picker.SelectedLink is { } link && units.Shows(link))
        {
            var closed = state.ClosedLinks.Contains(link.Id);
            unitHelp += $"\n{link.Kind} {link.Id}   I: {(closed ? "reopen" : "disable")}";
            if (game.Input.IsKeyPressed(Keys.I))
                pending = session.SendCommandAsync(new SetLinkClosedIntent(link.Id, !closed), ct);
        }
        if (pending != null) return;
        if (picker.TakeMove() is { } move)
            pending = session.SendCommandAsync(move, ct);
        else if (selected != null && game.Input.IsKeyPressed(Keys.X))
            pending = session.SendCommandAsync(new StopUnitIntent(selected.Id), ct);
        else if (picker.SelectedLocation is { } target)
        {
            if (game.Input.IsKeyPressed(Keys.P))
                pending = session.SendCommandAsync(new DeployUnitIntent(target.Longitude, target.Latitude, deployType), ct);
            else if (game.Input.IsKeyPressed(Keys.M) && selected != null)
            {
                var append = game.Input.IsKeyDown(Keys.LeftShift) || game.Input.IsKeyDown(Keys.RightShift);
                pending = session.SendCommandAsync(new MoveUnitIntent(selected.Id, target.Longitude, target.Latitude, append), ct);
            }
        }
        if (pending != null) return;
    }
    text.Text = $"{role}   Tick {state.TickNumber}   {state.Stage}   Speed {state.Speed}\n" +
        $"Space: pause/resume   Up/Down: speed{saveHelp}   Esc: main menu\n{CameraHelp}{orbit?.TargetHelp}{MapSelection()}{unitHelp}{readings}{news}{notice}";
    if (canSave && game.Input.IsKeyPressed(Keys.F5))
    {
        savedName = null;
        pending = SaveAsync();
    }
    else if (game.Input.IsKeyPressed(Keys.Space))
    {
        UiTelemetry.RecordAction("stride", "Toggle pause");
        pending = session.SendCommandAsync(state.Stage == SessionStage.Paused ? new ResumePlayerCommand() : new PausePlayerCommand(), ct);
    }
    else if (game.Input.IsKeyPressed(Keys.Up) || game.Input.IsKeyPressed(Keys.Down))
    {
        UiTelemetry.RecordAction("stride", game.Input.IsKeyPressed(Keys.Up) ? "Increase speed" : "Decrease speed");
        var speed = state.Speed + (game.Input.IsKeyPressed(Keys.Up) ? 1 : -1);
        if (GameSettings.IsValidSpeed(speed))
        {
            pending = session.SendCommandAsync(new SetSpeedPlayerCommand(speed), ct);
        }
    }

    async Task SaveAsync()
    {
        var name = $"{state.WorldId}-{state.CurrentDate:yyyyMMdd}-{DateTime.UtcNow:yyyyMMddHHmmssfff}";
        savedName = Path.GetFileName(await session.SaveAsync(name, ct).ConfigureAwait(false));
    }
}

int MoveSelection(int index, int count)
{
    var delta = game.Input.IsKeyPressed(Keys.Right) ? 1 : game.Input.IsKeyPressed(Keys.Left) ? -1 : 0;
    return (index + delta + count) % count;
}

void StartGameScene(string geoJsonPath, Universe? universe)
{
    if (activeScene is null)
    {
        return;
    }

    var provinceIndex = GeoJsonProvinceIndex.Load(geoJsonPath);
    var land = connection.PhysicalLandPath is { } path ? GeoJsonProvinceIndex.LoadLand(path) : null;
    if (starfield is null)
    {
        starfield = Texture.NewCube(game.GraphicsDevice, 1024, PixelFormat.R8G8B8A8_UNorm_SRgb);
        PopulateStarfield(starfield, game.GraphicsContext.CommandList);
    }

    var targets = new List<GlobeTarget>();
    var home = AddGlobe(new GlobeTarget(Vector3.Zero, GlobeRadius, universe?.Home),
        GlobeSurface.CreateTexture(game.GraphicsDevice, land ?? provinceIndex, out var backdrop, oceanOnly: land != null));
    const float landRadius = GlobeRadius + 0.002f;
    var surfaceRadius = land != null ? landRadius : GlobeRadius;
    if (connection.Rivers.Count > 0)
        rivers = GlobeLines.Rivers(game, home, connection.Rivers, surfaceRadius);
    if (connection.Roads.Count > 0)
        roads = GlobeLines.Roads(game, home, connection.Roads, surfaceRadius);
    if (connection.Railways.Count > 0)
        railways = GlobeLines.Railways(game, home, connection.Railways, surfaceRadius);
    if (connection.GroundUnits)
        frontier = GlobeLines.Frontier(game, home, provinceIndex, connection.StartingOwners, surfaceRadius);
    if (connection.Settlements.Count > 0 || connection.Hubs.Count > 0)
        settlements = new SettlementOverlay(connection.Settlements, connection.Hubs, settlementMarkers, status!.Font, surfaceRadius, home, game.GraphicsDevice);
    if (connection.PhysicalLandPath is { } landPath)
    {
        physicalLand = new GlobeLand(game.GraphicsDevice, home, landPath, landRadius);
        if (connection.Population is { } grid)
        {
            createPopulationLand = view => new GlobeLand(game.GraphicsDevice, home, landPath, landRadius,
                populationSurface = new PopulationSurface(grid, view));
        }
    }
    landShading = new LandShading(game.GraphicsDevice,
        physicalLand?.SurfaceMaterial ?? home.Get<ModelComponent>().Model.Materials[0],
        () => land == null ? GlobeSurface.CreateTexture(game.GraphicsDevice, provinceIndex, out _, shaded: true)
            : GlobeLand.CreateShadedTexture(game.GraphicsDevice));
    if (connection.Ground?.Barriers is { IsEmpty: false } ice)
        barriers = new GlobeLand(game.GraphicsDevice, home, ice, landRadius + 0.00025f, new Color(205, 232, 245));
    home.Add(new BackgroundComponent { Texture = starfield, Is2D = false, Intensity = 1f });
    foreach (var body in universe?.Bodies.Where(b => !b.IsHome) ?? [])
    {
        // Display spacing is independent of simulation distances.
        var look = body.Look!;
        AddGlobe(new GlobeTarget(new Vector3(look.Position), GlobeRadius * body.RadiusKm / universe!.Home.RadiusKm, body),
            GlobeSurface.CreateRockyTexture(game.GraphicsDevice, look));
    }

    Entity AddGlobe(GlobeTarget target, Texture texture)
    {
        var sphere = new SphereProceduralModel { Radius = target.Radius, Tessellation = 160 };
        sphere.MaterialInstance.Material = GlobeSurface.CreateMaterial(game.GraphicsDevice, texture, lit: !target.IsHome);
        var entity = new Entity(target.Body?.Name ?? "GameSphere") { new ModelComponent(sphere.Generate(game.Services)) };
        entity.Transform.Position = target.Center;
        activeScene.Entities.Add(entity);
        globes.Add((entity, texture));
        if (target.Body is { } body)
        {
            target.Label = new TextBlock
            {
                Text = $"{targets.Count + 1}  {body.Name}",
                TextSize = 22f,
                TextColor = new Color(225, 235, 248),
                Font = status!.Font,
                Visibility = Visibility.Collapsed,
            };
            target.Label.SetCanvasPinOrigin(new Vector3(0.5f, 0, 0));
            globeLabels.Children.Add(target.Label);
        }
        targets.Add(target);
        return entity;
    }

    borderEntity = GeoJsonBorderLines.CreateEntity(
        game,
        geoJsonPath,
        land != null ? landRadius + 0.00015f : GlobeRadius + 0.01f,
        borderColor: new Color(154, 173, 183),
        maxSegments: 2_000_000,
        followSurface: land != null);
    borderEntity.Transform.Position = Vector3.Zero;
    activeScene.Entities.Add(borderEntity);

    if (activeCameraEntity?.Get<CameraComponent>() is { } cameraComponent)
    {
        cameraComponent.NearClipPlane = 0.01f;
        orbit = new GlobeOrbitCameraController { Camera = cameraComponent, Targets = targets };
        activeCameraEntity.Add(orbit);
        var picker = new GlobePickScript
        {
            Priority = orbit.Priority + 1,
            Settlements = settlements,
            Units = connection.GroundUnits ? new UnitOverlay(connection.State!, connection.Session!.PlayerId, unitMarkers,
                status!.Font, surfaceRadius, connection.Links) : null,
            Camera = cameraComponent,
            ProvinceIndex = provinceIndex,
            PhysicalLand = land,
            LandRadius = land != null ? landRadius : null,
            Orbit = orbit,
        };
        activeCameraEntity.Add(picker);
        if (connection.ClimateMap is { WeatherCells.IsEmpty: false } map)
            climate = new ClimateOverlay(game.GraphicsDevice, home.Get<ModelComponent>(), picker, map);
        if (connection is { State.SimulatedWeather: true, Session: { } simulated, ClimateMap.SimulatedWeather: { } files })
        {
            simulatedWeather = new SimulatedWeatherOverlay(game, activeScene, home.Get<ModelComponent>(), GlobeRadius, borderEntity, picker,
                status!.Font, stationMarkers, climate, simulated, files.Planet);
            gameHud.Children.Add(simulatedWeather.Details);
            gameHud.Children.Add(simulatedWeather.Choices);
        }
        else if (connection.ClimateMap != null || selection.IsPreview)
        {
            weather = new WeatherOverlay(game.GraphicsDevice, home.Get<ModelComponent>(), backdrop, status!.Font,
                stationMarkers, climate, connection.ClimateMap);
            gameHud.Children.Add(weather.Panel);
        }
        mapModes = new MapModePanel(status!.Font, connection, weather != null, climate != null, simulatedWeather);
        picker.Panels = [.. picker.Panels, mapModes.Panel];
        gameHud.Children.Add(mapModes.Panel);
        ApplyLayers();
    }

    global::System.Console.WriteLine(
        $"Game scene started. Borders drawn from {geoJsonPath} provinces={provinceIndex.FeatureCount}");
}

internal sealed class GeoJsonSelection
{
    public bool IsPreview => !string.IsNullOrWhiteSpace(customPath);
    public string WorldId { get; }

    private readonly string? customPath;

    private GeoJsonSelection(string? customPath, string worldId)
    {
        this.customPath = customPath;
        WorldId = worldId;
    }

    public static GeoJsonSelection Parse(string[] args)
    {
        string? customPath = null;
        var worldId = "earth-demo";

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            if (arg.Equals("--full-world", StringComparison.OrdinalIgnoreCase))
            {
                worldId = "earth-real";
                continue;
            }

            if (arg.Equals("--small", StringComparison.OrdinalIgnoreCase))
            {
                worldId = "minimal-demo";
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

        return new GeoJsonSelection(customPath, worldId);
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








