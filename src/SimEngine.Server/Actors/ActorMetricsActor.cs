using System.Diagnostics.Metrics;
using Akka.Actor;

namespace SimEngine.Server.Actors;

internal sealed class ActorMetricsActor : ReceiveActor
{
    private static readonly Meter Meter = new("SimEngine.Server");
    private static readonly UpDownCounter<long> Live = Meter.CreateUpDownCounter<long>("simengine.actor.live", "{actor}");
    private static readonly Counter<long> Started = Meter.CreateCounter<long>("simengine.actor.started", "{actor}");
    private static readonly Counter<long> Stopped = Meter.CreateCounter<long>("simengine.actor.stopped", "{actor}");
    private static readonly Counter<long> Restarted = Meter.CreateCounter<long>("simengine.actor.restarted", "{actor}");

    private readonly Dictionary<IActorRef, string> _actors = [];

    public ActorMetricsActor()
    {
        Receive<ActorStarted>(started =>
        {
            if (started.ActorType == typeof(ActorMetricsActor))
                return;

            var type = TypeName(started);
            if (_actors.TryAdd(started.Subject, type))
            {
                Live.Add(1, TypeTag(type));
                Started.Add(1, TypeTag(type));
            }
        });
        Receive<ActorStopped>(stopped =>
        {
            if (_actors.Remove(stopped.Subject, out var type))
            {
                Live.Add(-1, TypeTag(type));
                Stopped.Add(1, TypeTag(type));
            }
        });
        Receive<ActorRestarted>(restarted =>
        {
            if (_actors.TryGetValue(restarted.Subject, out var type))
                Restarted.Add(1, TypeTag(type));
        });
    }

    protected override void PostStop()
    {
        Context.System.EventStream.Unsubscribe(Self, typeof(IActorTelemetryEvent));
        foreach (var group in _actors.Values.GroupBy(type => type, StringComparer.Ordinal))
            Live.Add(-group.LongCount(), TypeTag(group.Key));
        _actors.Clear();
        base.PostStop();
    }

    private static KeyValuePair<string, object?> TypeTag(string type) => new("actor.type", type);

    private static string TypeName(ActorStarted actor) =>
        string.IsNullOrEmpty(actor.ActorTypeOverride) ? actor.ActorType.FullName ?? actor.ActorType.Name : actor.ActorTypeOverride;
}
