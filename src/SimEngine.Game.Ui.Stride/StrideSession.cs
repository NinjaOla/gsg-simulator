using Akka.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SimEngine.Client;
using SimEngine.Contracts;
using SimEngine.Game.Packs;
using SimEngine.Game.Seeding;
using SimEngine.Game.Worlds;
using SimEngine.Networking;
using SimEngine.Networking.InProc;
using SimEngine.Networking.Tcp;
using SimEngine.Server;
using SimEngine.Server.Gateway;
using SimEngine.State.Movement;

namespace SimEngine.Game.Ui.Stride;

internal sealed record SessionSetup(string PlayerName, string WorldId, DateOnly? StartDate = null,
    ulong Seed = 0, string? Address = null, int? HostPort = null, string? Save = null, bool SimulatedWeather = false)
{
    public IReadOnlyList<string> AddOns { get; init; } = [];
}

/// <summary>Owns the client and, when hosting, an in-process or child server.</summary>
internal sealed class StrideSession(ILoggerFactory? loggerFactory) : IAsyncDisposable
{
    private IHost? _host;
    private ServerProcess? _server;
    private GameClient? _client;
    private SessionSubscription? _subscription;

    public GameListing[] Lobbies { get; private set; } = [];
    public WorldOption[] Worlds { get; private set; } = [];
    public bool IsConnected => _client is not null && !_client.Closed.IsCompleted;
    public SessionClient? Session { get; private set; }
    public SessionStateCache? State => _subscription?.Cache;
    public string? MapPath { get; private set; }
    public string? PhysicalLandPath { get; private set; }
    public SimEngine.State.Movement.GroundMap? Ground { get; private set; }
    public bool GroundUnits { get; private set; }
    public IReadOnlyDictionary<uint, string> StartingOwners { get; private set; } = new Dictionary<uint, string>();
    public IReadOnlyDictionary<string, TransportLink> Links { get; private set; } = new Dictionary<string, TransportLink>();
    public IReadOnlyList<string> UnitTypes { get; private set; } = [];
    public IReadOnlyList<GeoJsonFeature> Rivers { get; private set; } = [];
    public IReadOnlyList<RoadSegment> Roads { get; private set; } = [];
    public IReadOnlyList<Settlement> Settlements { get; private set; } = [];
    public PopulationGrid? Population { get; private set; }
    public IReadOnlyList<TransportHub> Hubs { get; private set; } = [];
    public IReadOnlyList<GeoJsonFeature> Railways { get; private set; } = [];
    public Universe? Universe { get; private set; }
    public Weather.EnvironmentMap? ClimateMap { get; private set; }
    public int? HostPort => _server?.Port;

    private static IHost BuildHost(ITransportListener listener, bool local, ILoggerFactory? loggerFactory) =>
        new HostBuilder()
            .ConfigureServices(services => services.AddAkka("SimEngine", (builder, _) =>
            {
                if (loggerFactory is not null)
                {
                    builder.ConfigureLoggers(loggers => loggers.AddLoggerFactory(loggerFactory));
                }

                builder.WithSimEngineActors().WithSimEngineGateway(listener,
                    new GatewayOptions { AllowArbitrarySavePaths = local });
            }))
            .Build();

    public static async Task RunChildAsync(string[] args, ILoggerFactory? loggerFactory)
    {
        if (args is not [ServerProcess.Switch, ServerProcess.ListenArg, var address, ServerProcess.ParentPidArg, var parent]
            || !int.TryParse(parent, out var pid) || pid <= 0)
        {
            throw new ArgumentException("Expected a listen endpoint and parent process ID.", nameof(args));
        }

        await using var listener = await new TcpTransport().ListenAsync(TransportEndpoint.Parse(address));
        using var host = BuildHost(listener, local: false, loggerFactory);
        await host.StartAsync();
        Console.WriteLine(ServerProcess.ReadyPrefix + listener.LocalEndpoint);
        await ParentProcessWatchdog.WaitForExitAsync(pid);
        await host.StopAsync();
    }

    public async Task ConnectAsync(SessionSetup setup, CancellationToken ct)
    {
        if (setup.Address is not null)
        {
            if (!TcpTransport.TryCreateEndpoint(setup.Address, ServerProcess.DefaultPort, out var remote) || remote is null)
            {
                throw new ArgumentException("Enter a host name or IP address with an optional port.", nameof(setup));
            }

            _client = await GameClient.ConnectAsync(new TransportRegistry(new TcpTransport()), remote, setup.PlayerName, ct);
            await RefreshAsync(ct);
            return;
        }

        if (setup.HostPort is { } port)
        {
            _server = await ServerProcess.StartAsync(port, ct);
            _client = await GameClient.ConnectAsync(new TransportRegistry(new TcpTransport()), _server.ConnectEndpoint, setup.PlayerName, ct);
        }
        else
        {
            var transport = new InProcTransport();
            var endpoint = new TransportEndpoint(InProcTransport.SchemeName, "local");
            var listener = await transport.ListenAsync(endpoint, ct);
            _host = BuildHost(listener, local: true, loggerFactory);
            await _host.StartAsync(ct);
            _client = await GameClient.ConnectAsync(new TransportRegistry(transport), endpoint, setup.PlayerName, ct);
        }

        await OpenAsync(setup, null, ct);
    }

    public async Task RefreshAsync(CancellationToken ct)
    {
        var client = _client ?? throw new InvalidOperationException("Not connected.");
        Worlds = await client.ListWorldsAsync(ct).ConfigureAwait(false);
        Lobbies = (await client.ListGamesAsync(ct).ConfigureAwait(false)).Where(g => g.Stage == SessionStage.Lobby).ToArray();
    }

    public async Task OpenAsync(SessionSetup setup, GameListing? existing, CancellationToken ct)
    {
        var client = _client ?? throw new InvalidOperationException("Not connected.");
        var listing = existing;
        SessionClient? joined = null;
        try
        {
            if (setup.Save is { } save)
            {
                listing = await client.LoadGameAsync(Path.GetFileNameWithoutExtension(save), save, ct);
            }

            if (listing is not null) WorldCatalog.RequirePacks(listing.Packs);
            var asset = WorldCatalog.Find(listing?.WorldId ?? setup.WorldId, listing?.AddOns ?? setup.AddOns)
                ?? throw new InvalidDataException("The selected world is not installed.");
            var world = StaticWorld.Load(asset.WorldId, asset.AddOns);
            var rivers = asset.Rivers.ReadFeatures();
            var roads = asset.ReadRoads();
            var settlements = asset.ReadSettlements();
            var population = asset.ReadPopulationGrid();
            var hubs = asset.ReadHubs();
            var railways = asset.Railways.ReadFeatures();
            var ground = asset.LoadGround();
            if (asset.GroundUnits)
                Links = WorldAssetInfo.ReadTransportLinks(roads, railways, hubs).Where(l => l.CanDisable).ToDictionary(l => l.Id);
            listing ??= await client.CreateGameAsync(new CreateGameRequest
            {
                Name = $"{setup.PlayerName}'s game",
                WorldId = asset.WorldId,
                AddOns = [.. asset.AddOns],
                StartDate = new DateTimeOffset((setup.StartDate ?? asset.StartDate).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                Seed = setup.Seed == 0 ? (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : setup.Seed,
                SimulatedWeather = setup.SimulatedWeather && asset.SupportsSimulatedWeather,
            }, ct);
            joined = await client.JoinGameAsync(listing.SessionId, world.ContentHash, ct);
            _subscription = await joined.SubscribeAsync(ct);
            Session = joined;
            MapPath = asset.MapPath;
            PhysicalLandPath = asset.PhysicalLandPath;
            Ground = ground;
            GroundUnits = asset.GroundUnits;
            if (GroundUnits) StartingOwners = asset.Countries.SelectMany(c => c.OwnedProvinceIds.Select(p => (p.Value, c.Tag)))
                .ToDictionary(p => p.Value, p => p.Tag);
            UnitTypes = [.. asset.UnitTypes.Keys.OrderBy(id => id != "infantry")];
            Rivers = rivers;
            Roads = roads;
            Settlements = settlements;
            Population = population;
            Hubs = hubs;
            Railways = railways;
            Universe = world.Universe;
            ClimateMap = world.Environment;
        }
        catch
        {
            if (!ct.IsCancellationRequested && IsConnected)
            {
                if (joined is not null)
                {
                    await joined.LeaveAsync(ct);
                }
                else if (existing is null && listing is not null)
                {
                    await client.RemoveGameAsync(listing.SessionId, ct);
                }
            }

            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_subscription is not null)
            {
                await _subscription.DisposeAsync().ConfigureAwait(false);
            }

            if (Session is not null && IsConnected)
            {
                await Session.LeaveAsync().ConfigureAwait(false);
            }
        }
        catch (ConnectionLostException ex)
        {
            Console.Error.WriteLine($"Disconnected during shutdown: {ex.Message}");
        }
        finally
        {
            if (_client is not null)
            {
                await _client.DisposeAsync().ConfigureAwait(false);
            }

            if (_server is not null)
            {
                await _server.DisposeAsync().ConfigureAwait(false);
            }

            if (_host is not null)
            {
                using (_host)
                {
                    await _host.StopAsync().ConfigureAwait(false);
                }
            }
        }
    }
}
