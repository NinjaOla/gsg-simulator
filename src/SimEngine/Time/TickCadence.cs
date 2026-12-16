namespace SimEngine.Time;

/// <summary>
/// A system's schedule in simulation ticks or calendar boundaries.
/// The default value runs on every tick.
/// </summary>
public readonly record struct TickCadence
{
    internal enum Unit { EveryTick, Ticks, Hours, Days, Weeks, Months, Quarters, Years }

    internal Unit Period { get; }
    internal int Interval { get; }

    private TickCadence(Unit period, int interval = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(interval);
        Period = period;
        Interval = interval;
    }

    public static TickCadence EveryTick => default;
    public static TickCadence Hourly => EveryHours(1);
    public static TickCadence EveryFourHours => EveryHours(4);
    public static TickCadence Daily => EveryDays(1);
    public static TickCadence Weekly => new(Unit.Weeks);
    public static TickCadence Monthly => EveryMonths(1);
    public static TickCadence Quarterly => new(Unit.Quarters);
    public static TickCadence Yearly => new(Unit.Years);

    public static TickCadence EveryTicks(int interval) => interval == 1 ? EveryTick : new(Unit.Ticks, interval);
    public static TickCadence EveryHours(int interval) => new(Unit.Hours, interval);
    public static TickCadence EveryDays(int interval) => new(Unit.Days, interval);
    public static TickCadence EveryMonths(int interval) => new(Unit.Months, interval);
}
