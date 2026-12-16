using System.Collections.Immutable;
using System.Text.Json.Serialization;
using SimEngine.Ids;

namespace SimEngine.State.Movement;

/// <summary>Attach to a unit or fleet. Progress is km multiplied by ticks per hour, not rounded per tick.</summary>
public readonly record struct MovementComponent
{
    public MovementDomain Domain { get; }
    public ImmutableArray<TravelLink> Route { get; }
    public ProvinceId Origin { get; private init; }
    public int SpeedKph { get; private init; }
    public int LegIndex { get; private init; }
    public Int128 Progress { get; private init; }
    public int? TargetZone { get; private init; }

    [JsonIgnore] public bool Arrived => LegIndex == Route.Length;
    [JsonIgnore] public TravelLink CurrentLink => Route[LegIndex];
    [JsonIgnore] public ProvinceId Location => Arrived || Progress == 0 ? Origin : ProvinceId.None;
    [JsonIgnore] public int? Zone => Location != ProvinceId.None ? null :
        1 + (int)(CanonicalProgress * CurrentLink.Zones / Length);

    private Int128 Length => (Int128)CurrentLink.DistanceKm * TimeSpan.TicksPerHour;
    private Int128 CanonicalProgress => Origin == CurrentLink.From ? Progress : Length - Progress;

    [JsonConstructor]
    public MovementComponent(MovementDomain domain, ImmutableArray<TravelLink> route, ProvinceId origin,
        int speedKph, int legIndex = 0, Int128 progress = default, int? targetZone = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(speedKph);
        if (route.IsDefaultOrEmpty || legIndex < 0 || legIndex > route.Length || !Enum.IsDefined(domain))
            throw new ArgumentException("Invalid movement route.", nameof(route));
        Domain = domain;
        Route = route;
        Origin = origin;
        SpeedKph = speedKph;
        LegIndex = legIndex;
        Progress = progress;
        TargetZone = targetZone;
        foreach (var link in route)
            link.Validate();
        var node = origin;
        for (var i = legIndex; i < route.Length; i++)
            node = OtherEnd(route[i], node);
        for (var i = legIndex - 1; i >= 0; i--)
            origin = OtherEnd(route[i], origin);
        if (Arrived ? progress != 0 || targetZone != null : progress < 0 || progress >= Length ||
            targetZone <= 0 || targetZone > CurrentLink.Zones)
            throw new ArgumentException("Invalid movement position.", nameof(progress));
    }

    private static ProvinceId OtherEnd(TravelLink link, ProvinceId node) =>
        node == link.From ? link.To : node == link.To ? link.From :
        throw new ArgumentException("Disconnected movement route.", nameof(node));

    public MovementComponent WithSpeed(int speedKph)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(speedKph);
        return this with { SpeedKph = speedKph };
    }

    public MovementComponent WithFleetSpeeds(IEnumerable<int> memberSpeedsKph) =>
        WithSpeed(memberSpeedsKph.Min());

    /// <summary>Cancel the remaining route and return to the current leg's origin without changing position.</summary>
    public MovementComponent TurnBack()
    {
        if (Location != ProvinceId.None)
            throw new InvalidOperationException("A unit at a node can start a new route directly.");
        return new MovementComponent(Domain, [CurrentLink], OtherEnd(CurrentLink, Origin),
            SpeedKph, progress: Length - Progress);
    }

    /// <summary>Hold at the center of a one-based zone numbered from the authored From end. Null resumes transit.</summary>
    public MovementComponent OrderZone(int? zone)
    {
        if (Arrived || zone <= 0 || zone > CurrentLink.Zones)
            throw new ArgumentOutOfRangeException(nameof(zone));
        return this with { TargetZone = zone };
    }

    public MovementComponent Advance(TimeSpan elapsed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        var budget = (Int128)SpeedKph * elapsed.Ticks;
        var position = this;
        if (TargetZone is int zone)
        {
            var center = Length * (2L * zone - 1) / (2L * CurrentLink.Zones);
            var target = Origin == CurrentLink.From ? center : Length - center;
            return this with { Progress = Progress + Int128.Clamp(target - Progress, -budget, budget) };
        }

        while (!position.Arrived && budget > 0)
        {
            var remaining = position.Length - position.Progress;
            if (budget < remaining)
                return position with { Progress = position.Progress + budget };
            budget -= remaining;
            position = position with
            {
                Origin = OtherEnd(position.CurrentLink, position.Origin),
                LegIndex = position.LegIndex + 1,
                Progress = 0,
            };
        }
        return position;
    }
}
