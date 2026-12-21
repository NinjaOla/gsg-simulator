using Akka.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SimEngine.Client;
using SimEngine.Contracts;
using SimEngine.Game.Ui.Console;
using SimEngine.Game.Ui.Console.Game;
using SimEngine.Networking;
using SimEngine.Networking.InProc;
using SimEngine.Server;
using SimEngine.Server.Gateway;
using SimEngine.Telemetry;

if (args is ["--ocean-comparison"])
{
    try
    {
        OceanProbe.Compare(Environment.GetEnvironmentVariable("WeatherProbe__Profile"));
        return 0;
    }
    catch (SimEngine.Game.Weather.OceanLimitException error)
    {
        Console.Error.WriteLine($"Ocean comparison rejected: {error.Message}");
        return 1;
    }
}

if (args is ["--ocean-probe"])
{
    OceanProbe.Run();
    return 0;
}

using var telemetry = TelemetryHost.Start();
var loggerFactory = telemetry?.Services.GetRequiredService<ILoggerFactory>();

if (args is ["--weather-probe" or "--weather-calibration"])
{
    using var fallback = loggerFactory == null ? LoggerFactory.Create(builder => builder.AddSimpleConsole()) : null;
    try
    {
        var config = new ConfigurationBuilder().AddEnvironmentVariables("WeatherProbe__").Build();
        WeatherProbe.Run((loggerFactory ?? fallback!).CreateLogger("SimEngine.WeatherProbe"),
            config, args[0] == "--weather-calibration");
        return 0;
    }
    catch (InvalidDataException error)
    {
        Console.Error.WriteLine($"Weather probe rejected: {error.Message}");
        return 1;
    }
    finally
    {
        if (telemetry != null) await telemetry.StopAsync();
    }
}

if (ServerMode.IsRequested(args))
{
    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        cts.Cancel();
    };

    return await ServerMode.RunAsync(args, loggerFactory, cts.Token);
}

// Single-player: a host-owned server in this process, reached through the same
// gateway and wire protocol as multiplayer (in-process transport).
var transport = new InProcTransport();
var endpoint = new TransportEndpoint(InProcTransport.SchemeName, "local");
var listener = await transport.ListenAsync(endpoint);

var host = new HostBuilder()
    .ConfigureServices(services =>
    {
        services.AddAkka("SimEngine", (builder, _) =>
        {
            if (loggerFactory is not null)
            {
                builder.ConfigureLoggers(loggers => loggers.AddLoggerFactory(loggerFactory));
            }

            builder
                .WithSimEngineActors(AkkaExecutionMode.LocalTest)
                .WithSimEngineGateway(listener, new GatewayOptions
                {
                    SaveDirectory = SaveGamePaths.SavesDirectory,
                    AllowArbitrarySavePaths = true,
                });
        });
        // Resolved after the host has started, so the gateway is accepting.
        services.AddSingleton(_ =>
            GameClient.ConnectAsync(new TransportRegistry(transport), endpoint, PlayerProfile.GetName())
                .GetAwaiter().GetResult());
    })
    .Build();

await host.StartAsync();

try
{
    App.Run(host.Services);
}
finally
{
    await host.Services.GetRequiredService<GameClient>().DisposeAsync();
    await host.StopAsync();
}

return 0;
