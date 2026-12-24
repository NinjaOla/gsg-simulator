using WeatherSim.Compute;
using WeatherSim.Layers;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim;

/// <summary>What a forecast knows about each cell and day.</summary>
public enum Outlook { Rain /* mm, snow included */, Snow /* mm of water */, Air /* mean, C */, Coldest /* C */, Warmest /* C */, WindEast /* m/s near the ground */, WindNorth, Pressure /* hPa at sea level */, Storm /* strongest hourly wind near the ground, m/s */ }

/// <summary>
/// Looks months ahead. A copy of the world runs ahead in the background and writes down every day. This is not a guess: the same world run on the
/// same kind of device takes exactly the same path, so what it says is what will happen, down to the random quakes, unless somebody changes something
/// (an option, a mountain, a quake set off by hand). Then start a new one.
/// </summary>
public sealed class Forecast
{
    readonly Half[][] _pages;           // [day x kinds + kind][cell]; Half is exact enough and keeps six months of the normal grid at 60 MB
    volatile int _done;
    readonly CancellationTokenSource _stop = new();

    /// <summary>Midnight that begins day 0 (UTC): the first whole day.</summary>
    public DateTime From { get; }
    public int Days { get; }
    /// <summary>Whole days ready to read. Days before this never change again.</summary>
    public int Done => _done;
    public bool OnGpu { get; private set; }
    /// <summary>Finishes when all days are ready, or with the error that stopped it.</summary>
    public Task Work { get; }

    /// <summary>What will happen. Safe to read once <see cref="Work"/> has finished.</summary>
    public IReadOnlyList<Hurricane> Hurricanes => _hurricanes;
    public IReadOnlyList<Quake> Quakes => _quakes;
    public IReadOnlyList<Eruption> Eruptions => _eruptions;
    readonly List<Hurricane> _hurricanes = []; readonly List<Quake> _quakes = []; readonly List<Eruption> _eruptions = [];

    static readonly int Kinds = Enum.GetValues<Outlook>().Length;

    /// <summary>Starts looking ahead from the world as it is now. Call it between runs, not during one; the original can go on at once.</summary>
    public static Forecast Start(Simulation sim, int days) => new(sim, days);

    Forecast(Simulation sim, int days)
    {
        Days = Math.Clamp(days, 1, 3660);
        _pages = new Half[Days * Kinds][];
        var ahead = sim.Copy().AddOnTop(new DiaryLayer());
        var now = ahead.World.Clock.Now;
        int first = (24 - now.Hour) % 24;
        From = now.AddHours(first);
        // copied so that what already happened is not listed as news
        var old = (H: ahead.World.Hurricanes.ToHashSet<object>(ReferenceEqualityComparer.Instance), Q: ahead.World.Quakes.ToHashSet<object>(ReferenceEqualityComparer.Instance), E: ahead.World.Eruptions.ToHashSet<object>(ReferenceEqualityComparer.Instance));
        Work = Task.Factory.StartNew(() =>
        {
            ahead.Run(first);
            for (int d = 0; d < Days && !_stop.IsCancellationRequested; d++)
            {
                ahead.Run(24);
                OnGpu = ahead.OnGpu;
                WriteDown(d, ahead.World);
                Collect(ahead.World.Hurricanes, _hurricanes, old.H); Collect(ahead.World.Quakes, _quakes, old.Q); Collect(ahead.World.Eruptions, _eruptions, old.E);
                _done = d + 1;
            }
            ahead.LeaveCard();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        static void Collect<T>(List<T> now, List<T> all, HashSet<object> known) where T : class { foreach (var x in now) if (known.Add(x)) all.Add(x); }
    }

    public void Stop() => _stop.Cancel();

    void WriteDown(int day, World w)
    {
        for (int kind = 0; kind < Kinds; kind++)
        {
            var page = new Half[Cells]; var from = w.Diary[kind];
            for (int c = 0; c < Cells; c++) page[c] = (Half)from[c];
            _pages[day * Kinds + kind] = page;
        }
    }

    /// <summary>One value. Day 0 is the first whole day; only days below <see cref="Done"/> can be read.</summary>
    public float this[Outlook kind, int day, int cell] => day < _done ? (float)_pages[day * Kinds + (int)kind][cell] : throw new ArgumentOutOfRangeException(nameof(day), $"Only {_done} days are ready.");

    /// <summary>Average over some days, for example a month.</summary>
    public float Mean(Outlook kind, int from, int to, int cell) { float sum = 0; for (int d = from; d < to; d++) sum += this[kind, d, cell]; return sum / (to - from); }

    /// <summary>First and last + 1 day of each calendar month that is covered, whole or in part.</summary>
    public IEnumerable<(DateTime Month, int From, int To)> Months()
    {
        int done = _done;
        for (int d = 0; d < done;)
        {
            var date = From.AddDays(d); var month = new DateTime(date.Year, date.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            int to = Math.Min(done, (int)(month.AddMonths(1) - From).TotalDays);
            yield return (month, d, to); d = to;
        }
    }
}
