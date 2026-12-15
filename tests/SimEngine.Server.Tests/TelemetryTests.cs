using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Akka.Actor;
using Akka.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SimEngine.Contracts;
using SimEngine.Networking;
using SimEngine.Networking.InProc;
using SimEngine.Server;
using SimEngine.Server.Gateway;
using SimEngine.Telemetry;
using Xunit;

namespace SimEngine.Server.Tests;

public sealed class TelemetryTests
{
    [Fact]
    public void UiActions_EmitClientAndActionWithoutInputValues()
    {
        Activity? captured = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "SimEngine.UI",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => captured = activity,
        };
        ActivitySource.AddActivityListener(listener);

        UiTelemetry.RecordAction("stride", "Single player");

        Assert.NotNull(captured);
        Assert.Equal("ui.action", captured.OperationName);
        Assert.Equal("stride", captured.GetTagItem("simengine.client"));
        Assert.Equal("Single player", captured.GetTagItem("simengine.action"));
    }

    [Fact]
    public async Task InProcessServer_ForwardsAkkaLogsToProvidedLoggerFactory()
    {
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var factory = LoggerFactory.Create(logging => logging.AddProvider(new CaptureProvider(received)));
        var transport = new InProcTransport();
        var endpoint = new TransportEndpoint(InProcTransport.SchemeName, "telemetry-test");
        var listener = await transport.ListenAsync(endpoint, TestContext.Current.CancellationToken);
        using var host = new HostBuilder()
            .ConfigureServices(services => services.AddAkka("TelemetryTest", (builder, _) =>
            {
                builder.ConfigureLoggers(loggers => loggers.AddLoggerFactory(factory));
                builder.WithSimEngineActors(AkkaExecutionMode.LocalTest)
                    .WithSimEngineGateway(listener, new GatewayOptions());
            }))
            .Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Contains("Gateway listening", message, StringComparison.Ordinal);
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task ActorLifecycleMetrics_AreGroupedByTypeAndBalancedOnShutdown()
    {
        var firstType = typeof(MetricsProbeActor).FullName!;
        var secondType = typeof(OtherMetricsProbeActor).FullName!;
        var measurements = new ConcurrentQueue<(string Name, string Type, long Value)>();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var restarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "SimEngine.Server" && instrument.Name.StartsWith("simengine.actor.", StringComparison.Ordinal))
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            foreach (var tag in tags)
            {
                if (tag.Key != "actor.type" || tag.Value is not string type || (type != firstType && type != secondType))
                    continue;

                measurements.Enqueue((instrument.Name, type, value));
                if (instrument.Name == "simengine.actor.started")
                    (type == firstType ? firstStarted : secondStarted).TrySetResult();
                else if (type == firstType && instrument.Name == "simengine.actor.restarted")
                    restarted.TrySetResult();
                else if (type == firstType && instrument.Name == "simengine.actor.stopped")
                    stopped.TrySetResult();
            }
        });
        listener.Start();

        using var host = new HostBuilder()
            .ConfigureServices(services => services.AddAkka("ActorMetricsTest", builder => builder.WithSimEngineActors()))
            .Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            var system = host.Services.GetRequiredService<ActorSystem>();
            var first = system.ActorOf(Props.Create(() => new MetricsProbeActor()));
            _ = system.ActorOf(Props.Create(() => new OtherMetricsProbeActor()));
            await Task.WhenAll(firstStarted.Task, secondStarted.Task).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            first.Tell("fail");
            await restarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            first.Tell(PoisonPill.Instance);
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Equal(0, measurements.Where(m => m.Type == firstType && m.Name == "simengine.actor.live").Sum(m => m.Value));
            Assert.Equal(1, measurements.Where(m => m.Type == firstType && m.Name == "simengine.actor.started").Sum(m => m.Value));
            Assert.Equal(1, measurements.Where(m => m.Type == firstType && m.Name == "simengine.actor.restarted").Sum(m => m.Value));
            Assert.Equal(1, measurements.Where(m => m.Type == secondType && m.Name == "simengine.actor.live").Sum(m => m.Value));
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, measurements.Where(m => m.Type == secondType && m.Name == "simengine.actor.live").Sum(m => m.Value));
    }

    public sealed class MetricsProbeActor : ReceiveActor
    {
        public MetricsProbeActor() => Receive<string>(_ => throw new InvalidOperationException("restart test"));
    }

    public sealed class OtherMetricsProbeActor : ReceiveActor;

    private sealed class CaptureProvider(TaskCompletionSource<string> received) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CaptureLogger(received);
        public void Dispose() { }
    }

    private sealed class CaptureLogger(TaskCompletionSource<string> received) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            if (message.Contains("Gateway listening", StringComparison.Ordinal))
            {
                received.TrySetResult(message);
            }
        }
    }
}
