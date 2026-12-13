using Akka.Hosting;
using Microsoft.Extensions.Hosting;
using SimEngine.Client;
using SimEngine.Contracts;
using SimEngine.Game.Seeding;
using SimEngine.Game.Worlds;
using SimEngine.Networking;
using SimEngine.Networking.InProc;
using SimEngine.Networking.Tcp;
using SimEngine.Server;

namespace SimEngine.Game.Ui.Stride;

/// <summary>Owns one client connection and, only in single-player, the local server.</summary>
internal sealed class StrideSession : IAsyncDisposable
{
    private IHost? _host;
    private GameClient? _client;
    private SessionSubscription? _subscription;

    public GameListing[] Lobbies { get; private set; } = [];
    public bool IsConnected => _client is not null && !_client.Closed.IsCompleted;
    public SessionClient? Session { get; private set; }
    public SessionStateCache? State => _subscription?.Cache;
    public string? MapPath { get; private set; }

    public async Task ConnectAsync(string? address, string playerName, string worldId, CancellationToken ct)
    {
        if (address is not null)
        {
            if (!TcpTransport.TryCreateEndpoint(address, 8110, out var remote) || remote is null)
            {
                throw new ArgumentException("Expected --connect=host[:port].", nameof(address));
            }

            _client = await GameClient.ConnectAsync(new TransportRegistry(new TcpTransport()), remote, playerName, ct);
            await RefreshAsync(ct);
            return;
        }

        var transport = new InProcTransport();
        var endpoint = new TransportEndpoint(InProcTransport.SchemeName, "local");
        var listener = await transport.ListenAsync(endpoint, ct);
        _host = new HostBuilder()
            .ConfigureServices(services => services.AddAkka("SimEngine", (builder, _) =>
                builder.WithSimEngineActors().WithSimEngineGateway(listener)))
            .Build();
        await _host.StartAsync(ct);
        _client = await GameClient.ConnectAsync(new TransportRegistry(transport), endpoint, playerName, ct);
        await OpenAsync(worldId, null, ct);
    }

    public async Task RefreshAsync(CancellationToken ct)
    {
        var client = _client ?? throw new InvalidOperationException("Not connected.");
        Lobbies = (await client.ListGamesAsync(ct).ConfigureAwait(false)).Where(g => g.Stage == SessionStage.Lobby).ToArray();
    }

    public async Task OpenAsync(string worldId, GameListing? existing, CancellationToken ct)
    {
        var client = _client ?? throw new InvalidOperationException("Not connected.");
        var asset = WorldCatalog.Find(existing?.WorldId ?? worldId)
            ?? throw new InvalidDataException("The selected world is not installed.");
        var world = StaticWorld.Load(asset.WorldId);
        var listing = existing ?? await client.CreateGameAsync(new CreateGameRequest
        {
            Name = $"{client.PlayerId} - {asset.DisplayName}",
            WorldId = asset.WorldId,
            StartDate = new DateTimeOffset(GameSetup.Load().StartDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            Seed = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        }, ct);

        SessionClient? joined = null;
        try
        {
            joined = await client.JoinGameAsync(listing.SessionId, world.ContentHash, ct);
            _subscription = await joined.SubscribeAsync(ct);
            Session = joined;
            MapPath = WorldCatalog.ResolvePath(asset);
        }
        catch
        {
            if (!ct.IsCancellationRequested && IsConnected)
            {
                if (joined is not null)
                {
                    await joined.LeaveAsync(ct);
                }
                else if (existing is null)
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
