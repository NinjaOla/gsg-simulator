using SimEngine.Contracts;

namespace SimEngine.Client;

/// <summary>
/// Client-side read model for one game session. Built from a
/// <see cref="SessionSnapshot"/> fetched on connect, then kept current by
/// folding in <see cref="SessionStreamUpdate"/> messages from the session
/// stream. This lets a client render without holding an in-process engine view.
/// </summary>
/// <remarks>
/// Thread-safe: updates are applied on the connection's read thread while a
/// render loop reads concurrently, so all access is guarded.
/// </remarks>
public sealed class SessionStateCache
{
    private const int MaxEvents = 200;

    private readonly object _gate = new();
    private readonly Dictionary<string, CountryState> _countries = new(StringComparer.Ordinal);
    private readonly List<string> _events = [];
    private WorldNews[] _news = [];
    private PendingDecision[] _pendingDecisions = [];
    private GroundUnitState[] _units = [];
    private string[] _closedLinks = [];
    private DemographicView? _demographics;
    private bool _needsSnapshot;

    public DemographicView? Demographics
    {
        get { lock (_gate) { return _demographics; } }
    }

    internal bool NeedsSnapshot
    {
        get { lock (_gate) { return _needsSnapshot; } }
    }
    private WeatherSummary? _weather;
    private bool _simulatedWeather;

    private string _worldName = string.Empty;
    private string _worldId = string.Empty;
    private string[] _addOns = [];
    private long _tickNumber;
    private DateTimeOffset _currentDate;
    private TimeSpan _tickDuration;
    private int _provinceCount;
    private int _adjacencyEdgeCount;
    private long _sequence;
    private SessionStage _stage;
    private int _speed;
    private string? _hostPlayerId;
    private GameSettings _settings = new();
    private PlayerInfo[] _players = [];
    private string? _endReason;

    /// <summary>Creates a cache seeded from an initial snapshot.</summary>
    public SessionStateCache(SessionSnapshot snapshot)
    {
        ApplySnapshot(snapshot);
    }

    public LocalizationCatalog Labels { get; private set; } = LocalizationCatalog.Current;

    /// <summary>Display name of the loaded world.</summary>
    public string WorldName
    {
        get { lock (_gate) { return _worldName; } }
    }

    /// <summary>Stable id of the loaded world.</summary>
    public string WorldId
    {
        get { lock (_gate) { return _worldId; } }
    }

    /// <summary>The add-ons in this game, in order.</summary>
    public IReadOnlyList<string> AddOns
    {
        get { lock (_gate) { return _addOns; } }
    }

    /// <summary>Most recently observed tick number.</summary>
    public long TickNumber
    {
        get { lock (_gate) { return _tickNumber; } }
    }

    /// <summary>Most recently observed simulation date.</summary>
    public DateTimeOffset CurrentDate
    {
        get { lock (_gate) { return _currentDate; } }
    }

    public TimeSpan TickDuration
    {
        get { lock (_gate) { return _tickDuration; } }
    }

    public WeatherSummary? Weather
    {
        get { lock (_gate) { return _weather; } }
    }

    /// <summary>Whether <see cref="SessionClient.GetWeatherMapAsync"/> and <see cref="SessionClient.GetWeatherPlaceAsync"/> work in this game.</summary>
    public bool SimulatedWeather
    {
        get { lock (_gate) { return _simulatedWeather; } }
    }

    /// <summary>Number of provinces in the world (static).</summary>
    public int ProvinceCount
    {
        get { lock (_gate) { return _provinceCount; } }
    }

    /// <summary>Number of undirected adjacency edges in the world (static).</summary>
    public int AdjacencyEdgeCount
    {
        get { lock (_gate) { return _adjacencyEdgeCount; } }
    }

    /// <summary>Sequence of the last applied snapshot or update.</summary>
    public long Sequence
    {
        get { lock (_gate) { return _sequence; } }
    }

    /// <summary>Most recently observed session stage.</summary>
    public SessionStage Stage
    {
        get { lock (_gate) { return _stage; } }
    }

    /// <summary>Most recently observed speed level.</summary>
    public int Speed
    {
        get { lock (_gate) { return _speed; } }
    }

    /// <summary>Most recently observed host player.</summary>
    public string? HostPlayerId
    {
        get { lock (_gate) { return _hostPlayerId; } }
    }

    /// <summary>Most recently observed game settings.</summary>
    public GameSettings Settings
    {
        get { lock (_gate) { return _settings; } }
    }

    /// <summary>Most recently observed session members.</summary>
    public IReadOnlyList<PlayerInfo> Players
    {
        get { lock (_gate) { return _players; } }
    }

    /// <summary>Why the session ended (host left, closed, connection lost), or <c>null</c> while it is live.</summary>
    public string? EndReason
    {
        get { lock (_gate) { return _endReason; } }
    }

    /// <summary>All countries, ordered by tag for deterministic rendering.</summary>
    public IReadOnlyList<CountryState> Countries
    {
        get
        {
            lock (_gate)
            {
                return _countries.Values
                    .OrderBy(c => c.Tag, StringComparer.Ordinal)
                    .ToArray();
            }
        }
    }

    /// <summary>Resolves a player's current assignment from the replicated session state.</summary>
    public CountryState? GetControlledCountry(string playerId)
    {
        lock (_gate)
        {
            return _players.FirstOrDefault(p => p.Id == playerId)?.ControlledEntityId is { } id
                ? _countries.Values.FirstOrDefault(c => c.ControllableEntityId == id)
                : null;
        }
    }

    /// <summary>The most recent game events, oldest first (capped).</summary>
    public IReadOnlyList<string> Events
    {
        get { lock (_gate) { return _events.ToArray(); } }
    }

    /// <summary>Recent worldwide news, retained separately from ordinary event traffic.</summary>
    public IReadOnlyList<WorldNews> News
    {
        get { lock (_gate) { return _news; } }
    }

    public IReadOnlyList<GroundUnitState> Units
    {
        get { lock (_gate) { return _units; } }
    }

    public IReadOnlyList<string> ClosedLinks
    {
        get { lock (_gate) { return _closedLinks; } }
    }

    public IReadOnlyList<PendingDecision> PendingDecisions
    {
        get { lock (_gate) { return _pendingDecisions; } }
    }

    /// <summary>Gets a country's current state by tag, or <c>false</c> if unknown.</summary>
    public bool TryGetCountry(string tag, out CountryState country)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        lock (_gate)
        {
            return _countries.TryGetValue(tag, out country!);
        }
    }

    /// <summary>
    /// Blocks until the cache has observed <paramref name="tickNumber"/> (updates
    /// arrive asynchronously after an advance reply). Returns <c>false</c> on timeout.
    /// </summary>
    public bool WaitForTick(long tickNumber, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        lock (_gate)
        {
            while (_tickNumber < tickNumber && _endReason is null)
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero || !Monitor.Wait(_gate, remaining))
                {
                    return _tickNumber >= tickNumber;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Blocks until <see cref="Sequence"/> differs from <paramref name="sequence"/>,
    /// the session ends, or the timeout elapses. Returns whether a change was
    /// observed; lets a render loop redraw on change instead of polling.
    /// </summary>
    public bool WaitForChange(long sequence, TimeSpan timeout)
    {
        lock (_gate)
        {
            if (_sequence == sequence && _endReason is null)
            {
                Monitor.Wait(_gate, timeout);
            }

            return _sequence != sequence || _endReason is not null;
        }
    }

    /// <summary>Marks the session as ended; no further updates will arrive.</summary>
    public void MarkEnded(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        lock (_gate)
        {
            _stage = SessionStage.Ended;
            _endReason ??= reason;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Replaces the cached baseline with a fresh snapshot.</summary>
    public void ApplySnapshot(SessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        lock (_gate)
        {
            _worldName = snapshot.WorldName;
            if (_worldId != snapshot.WorldId || !_addOns.SequenceEqual(snapshot.AddOns))
            {
                var roots = SimEngine.Game.Worlds.WorldCatalog.Find(snapshot.WorldId, snapshot.AddOns)?.LocalizationRoots;
                Labels = roots is { Count: > 0 }
                    ? LocalizationCatalog.Load(Environment.GetEnvironmentVariable("GSG_LANGUAGE") ?? System.Globalization.CultureInfo.CurrentUICulture.Name, null, roots)
                    : LocalizationCatalog.Current;
                _worldId = snapshot.WorldId;
                _addOns = snapshot.AddOns;
            }
            _tickNumber = snapshot.TickNumber;
            _currentDate = snapshot.CurrentDate;
            _tickDuration = snapshot.TickDuration;
            _weather = snapshot.Weather;
            _simulatedWeather = snapshot.SimulatedWeather;
            _provinceCount = snapshot.ProvinceCount;
            _adjacencyEdgeCount = snapshot.AdjacencyEdgeCount;
            _sequence = snapshot.Sequence;
            _stage = snapshot.Stage;
            _speed = snapshot.Speed;
            _hostPlayerId = snapshot.HostPlayerId;
            _settings = snapshot.Settings;
            _players = snapshot.Players;
            ApplyNarrative(snapshot.News, snapshot.PendingDecisions);
            _units = snapshot.Units;
            _closedLinks = snapshot.ClosedLinks;
            _demographics = snapshot.Demographics is { } data ? DemographicView.Apply(null, data) : null;
            _needsSnapshot = false;

            _countries.Clear();
            foreach (var country in snapshot.Countries)
            {
                _countries[country.Tag] = country;
            }

            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>
    /// Folds an update into the cache: advances tick/date/stage/speed, takes the
    /// latest host, settings, and players, applies
    /// absolute treasury balances for changed countries, and appends events.
    /// Updates already covered (sequence not newer) are ignored.
    /// </summary>
    public void Apply(SessionStreamUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);

        lock (_gate)
        {
            if (update.Sequence <= _sequence)
            {
                return;
            }

            var next = update.Demographics is { } data ? DemographicView.Apply(_demographics, data) : _demographics;
            if (_needsSnapshot || (next?.Revision ?? 0) != update.DemographicRevision)
            {
                _needsSnapshot = true;
                return;
            }
            _demographics = next;
            _sequence = update.Sequence;
            _stage = update.Stage;
            _speed = update.Speed;
            _hostPlayerId = update.HostPlayerId;
            _settings = update.Settings;
            _players = update.Players;
            _tickNumber = update.Tick.TickNumber;
            _currentDate = update.Tick.CurrentDate;
            _weather = update.Weather ?? _weather;

            foreach (var delta in update.CountryDeltas)
            {
                _countries[delta.Tag] = _countries.TryGetValue(delta.Tag, out var existing)
                    ? existing with { FundsE2 = delta.FundsE2 }
                    : new CountryState { Tag = delta.Tag, DisplayName = delta.Tag, FundsE2 = delta.FundsE2 };
            }

            _events.AddRange(update.Events);
            ApplyNarrative(update.News, update.PendingDecisions);
            _units = update.Units;
            _closedLinks = update.ClosedLinks;

            Monitor.PulseAll(_gate);
        }
    }

    private void ApplyNarrative(WorldNews[]? news, PendingDecision[] decisions)
    {
        _pendingDecisions = decisions;
        if (news is not null)
        {
            // A resync or a merged update may overlap the previous window.
            foreach (var item in news.Except(_news))
            {
                _events.Add(Labels.FormatEvent(item));
            }

            _news = news;
        }

        if (_events.Count > MaxEvents)
        {
            _events.RemoveRange(0, _events.Count - MaxEvents);
        }
    }
}
