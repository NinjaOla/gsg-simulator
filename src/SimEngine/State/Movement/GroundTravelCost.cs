namespace SimEngine.State.Movement;

internal readonly record struct GroundTravelCost(int RadiusKm)
{
    internal static decimal WalkingSpeed(GroundSpeed speed) => 3m * speed.OffRoad;

    internal static long RoadTicks(long baseTicks, GroundSpeed speed) =>
        baseTicks == 0 ? 0 : Math.Max(1L, (long)(baseTicks / speed.Road));

    internal long Duration(GroundPoint a, GroundPoint b, decimal kph)
    {
        if (a == b) return 0;
        const double radians = Math.PI / 180;
        var x = (a.Longitude - b.Longitude) * Math.Cos((a.Latitude + b.Latitude) * radians / 2);
        var y = a.Latitude - b.Latitude;
        var metres = Math.Max(1L, (long)Math.Round(Math.Sqrt(x * x + y * y) * radians * RadiusKm * 1000));
        return Math.Max(1L, (long)(metres * (decimal)TimeSpan.TicksPerHour / (1000 * kph)));
    }
}
