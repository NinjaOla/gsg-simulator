using System.Collections.Immutable;
using System.IO.Compression;
using System.Runtime.InteropServices;
using SimEngine.State;
using WeatherSim;
using WeatherSim.Grid;
using WeatherSim.Maps;

namespace SimEngine.Game.Weather;

/// <summary>What the simulated weather did in one grid cell of the game during one day. Millimetres and Celsius.</summary>
internal readonly record struct SimulatedDay(float Temperature, float Normal, float Rain, float Snow, float Snowpack,
    float Soil, float Evaporation, bool Hurricane);

/// <summary>
/// The optional physical weather of Earth: a running <see cref="Simulation"/> of air, sea and land, one hour per hour of
/// game time. It hands every finished day to <see cref="SimulatedWeather"/>, which turns it into the same
/// <see cref="WeatherDay"/> readings as the regional model.
/// </summary>
public sealed class LiveWeather
{
    private const int Attempts = 5;
    private const int StateFormat = 1;

    private readonly Queue<(DateOnly Date, SimulatedDay[] Cells)> _finished = new();
    private Simulation? _simulation;
    private DateOnly _start;
    private float[][] _normals = [];
    private int[][] _tiles = [];
    private ImmutableArray<ClimateCell> _cells = [];
    private DaySums _today = new(0, 0, 0);
    private Simulation? _dawn;
    private DaySums? _dawnSums;

    private Simulation Running => _simulation ?? throw new InvalidOperationException("The physical weather simulation is not enabled.");
    internal ulong Seed { get; private set; }
    internal bool Enabled => _simulation != null;

    /// <summary>The state's physical weather, or null when the game uses another model.</summary>
    public static LiveWeather? For(SimulationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var live = state.GetOrCreateExtension<LiveWeather>();
        return live.Enabled ? live : null;
    }

    public DateTimeOffset Now => new(Running.World.Clock.Now, TimeSpan.Zero);

    /// <summary>One map layer (see <see cref="MapLayer"/>), packed for <see cref="MapFrame.Unpack"/>.</summary>
    public byte[] Map(string layer)
    {
        var found = MapLayer.Find(layer) ?? throw new ArgumentException($"Unknown weather map '{layer}'.", nameof(layer));
        return MapFrame.Pack(Frames.Build(Running.World, found.Id));
    }

    /// <summary>Everything about one place, for <see cref="PlaceReport.Decode"/>.</summary>
    public byte[] Place(float latitude, float longitude)
    {
        if (!(latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180))
            throw new ArgumentException("Latitude must be -90 to 90 and longitude -180 to 180.", nameof(latitude));
        return PlaceReport.For(Running.World, latitude, longitude).Encode();
    }

    /// <summary>Starts from the shipped world of the nearest season, and simulates the day before the game begins.</summary>
    internal void Start(EnvironmentMap map, DateOnly start, ulong seed)
    {
        Create(map, start, seed);
        var world = Running.World;
        world.SetDate(Midnight(start.AddDays(-1)));
        // Without this every game that starts on the same day would have the same weather, whatever its seed.
        world.Nudge(world.Options.Seed);
        RememberDawn();
        AdvanceTo(Midnight(start));
    }

    private void Create(EnvironmentMap map, DateOnly start, ulong seed)
    {
        if (map.WorldId != "world_admin1" || map.WeatherCells.IsEmpty || map.Bodies.Length != 1)
            throw new InvalidDataException("The physical weather simulation only knows Earth.");
        if (map.Layers.Count != 0)
            throw new InvalidDataException("The physical weather simulation cannot be combined with climate layers from mods.");
        if (SphereGrid.Finer != 1)
            throw new InvalidDataException("The game needs WeatherSim built with GridScale 1.");
        var simulation = new Simulation(new SimOptions
        {
            Seed = unchecked((int)(seed ^ (seed >> 32))), Hurricanes = true, Quakes = true, Start = Midnight(start),
        });
        var file = Path.Combine(AppContext.BaseDirectory, "Worlds", "weathersim", $"earth-{NearestSeason(start):D2}.state");
        if (!File.Exists(file)) throw new FileNotFoundException("The starting weather for this season is missing.", file);
        simulation.World.Load(file);
        _start = start;
        Seed = seed;
        _normals = [.. simulation.World.Climate.AirT.Select(month => (float[])month.Clone())];
        _cells = map.Bodies[0].Cells;
        _tiles = [.. _cells.Select(cell => TilesOf(simulation.World, cell))];
        _simulation = simulation;
        _today = NewSums(simulation.World);
        _finished.Clear();
    }

    /// <summary>January, April, July or October: the shipped world whose first day is closest.</summary>
    internal static int NearestSeason(DateOnly date) => ((date.Month - 1 + (date.Day > 15 ? 1 : 0) + 1) / 3 % 4 * 3) + 1;

    /// <summary>
    /// The simulation keeps 50 km subcells. A game cell covers sixteen of them; one with land reads the land among them,
    /// so that coastal provinces do not get the weather of the open sea.
    /// </summary>
    private static int[] TilesOf(World world, ClimateCell cell)
    {
        const int sub = SphereGrid.Sub;
        int width = SphereGrid.NX * sub, height = SphereGrid.NY * sub;
        var column = (int)Math.Round((cell.LongitudeE6 / 1e6 + 180) / 360 * width);
        var row = (int)Math.Round((cell.LatitudeE6 / 1e6 + 90) / 180 * height);
        var all = new List<int>(sub * sub);
        for (var y = row - sub / 2; y < row + sub / 2; y++)
            for (var x = column - sub / 2; x < column + sub / 2; x++)
                all.Add(world.Terrain.TileAt((x % width + width) % width, Math.Clamp(y, 0, height - 1)));
        var land = cell.Surface != ThermalSurface.Ocean;
        var same = all.Where(tile => world.Terrain.TileIsLand[tile] == land).ToArray();
        return same.Length != 0 ? same : [.. all];
    }

    /// <summary>Simulates every whole hour up to this time. Asking for a time that has passed does nothing.</summary>
    internal void AdvanceTo(DateTime utc)
    {
        while (Running.World.Clock.Now.AddHours(1) <= utc) Hour();
    }

    /// <summary>The finished day that ended at this date's first moment, simulating up to it if needed.</summary>
    internal SimulatedDay[] DayEnding(DateOnly date)
    {
        AdvanceTo(Midnight(date));
        while (_finished.TryDequeue(out var day))
            if (day.Date == date) return day.Cells;
        throw new InvalidOperationException($"The simulated weather for {date:yyyy-MM-dd} is no longer available.");
    }

    private void Hour()
    {
        var target = Running.World.Clock.Now.AddHours(1);
        try
        {
            Running.Run(1);
            _today.Add(Running.World, _cells);
        }
        catch (WeatherUnstableException)
        {
            Retry(target);
        }
        if (target.TimeOfDay != TimeSpan.Zero) return;
        _finished.Enqueue((DateOnly.FromDateTime(target), Finish()));
        _today = NewSums(Running.World);
        RememberDawn();
    }

    /// <summary>Rarely the numbers blow up. Then the day is simulated again from its start, slightly disturbed, which gives other weather.</summary>
    private void Retry(DateTime target)
    {
        for (var attempt = 1; ; attempt++)
        {
            _simulation = _dawn!.Copy();
            _today = _dawnSums!.Copy();
            Running.World.Nudge(unchecked(Running.World.Options.Seed + attempt * 7919 + target.DayOfYear), 0.5f);
            try
            {
                while (Running.World.Clock.Now < target)
                {
                    Running.Run(1);
                    _today.Add(Running.World, _cells);
                }
                return;
            }
            catch (WeatherUnstableException) when (attempt < Attempts)
            {
            }
        }
    }

    private void RememberDawn()
    {
        _dawn = Running.Copy();
        _dawnSums = _today.Copy();
    }

    private SimulatedDay[] Finish()
    {
        var world = Running.World;
        var middle = world.Clock.Now.AddHours(-12);
        // Monthly means belong to the middle of their month.
        var days = DateTime.DaysInMonth(middle.Year, middle.Month);
        var offset = (middle.Day - 0.5f) / days - 0.5f;
        var month = middle.Month - 1;
        var other = (month + (offset < 0 ? 11 : 1)) % 12;
        var part = Math.Abs(offset);
        var hours = _today.Hours;
        var result = new SimulatedDay[_tiles.Length];
        Parallel.For(0, result.Length, i =>
        {
            float air = 0, rain = 0, snow = 0, pack = 0, soil = 0, departure = 0, evaporation = 0;
            var tiles = _tiles[i];
            foreach (var tile in tiles)
            {
                var cell = _today.CellOf[tile];
                air += _today.Air[tile] / hours;
                rain += _today.Rain[tile];
                snow += _today.Snow[tile];
                pack += world.SnowPack[tile];
                soil += world.SoilWater[tile];
                departure += _today.CellAir[cell] / hours -
                    (_normals[month][cell] * (1 - part) + _normals[other][cell] * part);
                evaporation += _today.Evaporation[cell];
            }
            float n = tiles.Length, temperature = air / n - Physics.Freezing;
            result[i] = new(temperature, temperature - departure / n, rain / n, snow / n, pack / n, soil / n, evaporation / n,
                _today.Hurricane[i]);
        });
        return result;
    }

    private DaySums NewSums(World world) => new(world.Terrain.TileCount, SphereGrid.Cells, _cells.Length)
    {
        CellOf = _today.CellOf.Length == world.Terrain.TileCount ? _today.CellOf : CellsOfTiles(world),
    };

    private static int[] CellsOfTiles(World world)
    {
        var owner = new int[world.Terrain.TileCount];
        for (var cell = 0; cell < SphereGrid.Cells; cell++)
            for (var tile = world.Terrain.TileStart[cell]; tile < world.Terrain.TileStart[cell + 1]; tile++) owner[tile] = cell;
        return owner;
    }

    private static DateTime Midnight(DateOnly date) => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    // --- saved games ---

    internal byte[] Save()
    {
        if (_finished.Count != 0) throw new InvalidOperationException("Weather can only be saved between ticks.");
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(StateFormat);
            writer.Write(_start.DayNumber);
            writer.Write(_today.Hours);
        }
        using (var packed = new BrotliStream(stream, CompressionLevel.Fastest, leaveOpen: true))
            _today.Write(packed);
        // The simulation comes last, so its length need not be written. Each part has its own stream because readers read ahead.
        var head = stream.ToArray();
        using var all = new MemoryStream();
        using (var writer = new BinaryWriter(all, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(head.Length);
            writer.Write(head);
        }
        Running.Save(all);
        return all.ToArray();
    }

    internal void Load(EnvironmentMap map, ulong seed, byte[] saved)
    {
        try
        {
            var headLength = BitConverter.ToInt32(saved);
            using var head = new MemoryStream(saved, 4, headLength);
            using var reader = new BinaryReader(head);
            if (reader.ReadInt32() != StateFormat) throw new InvalidDataException("Unknown format of the saved weather.");
            var start = DateOnly.FromDayNumber(reader.ReadInt32());
            var hours = reader.ReadInt32();
            Create(map, start, seed);
            using (var packed = new BrotliStream(head, CompressionMode.Decompress, leaveOpen: true))
                _today.Read(packed);
            using var world = new MemoryStream(saved, 4 + headLength, saved.Length - 4 - headLength);
            Running.Load(world);
            if (hours != Running.World.Clock.Now.Hour) throw new InvalidDataException("The saved weather does not match its clock.");
            _today.Hours = hours;
        }
        catch (Exception e) when (e is ArgumentException or EndOfStreamException or InvalidOperationException)
        {
            throw new InvalidDataException("The saved weather is damaged.", e);
        }
        RememberDawn();
    }

    /// <summary>Totals since midnight: per subcell, per simulation cell, and per game cell.</summary>
    private sealed class DaySums(int tiles, int cells, int gameCells)
    {
        public int Hours { get; set; }
        public int[] CellOf { get; init; } = [];
        public float[] Air { get; private init; } = new float[tiles];
        public float[] Rain { get; private init; } = new float[tiles];
        public float[] Snow { get; private init; } = new float[tiles];
        public float[] CellAir { get; private init; } = new float[cells];
        public float[] Evaporation { get; private init; } = new float[cells];
        public bool[] Hurricane { get; private init; } = new bool[gameCells];

        public void Write(Stream to)
        {
            foreach (var sums in Numbers) to.Write(MemoryMarshal.AsBytes(sums.AsSpan()));
            to.Write(MemoryMarshal.AsBytes(Hurricane.AsSpan()));
        }

        public void Read(Stream from)
        {
            foreach (var sums in Numbers) from.ReadExactly(MemoryMarshal.AsBytes(sums.AsSpan()));
            from.ReadExactly(MemoryMarshal.AsBytes(Hurricane.AsSpan()));
        }

        private float[][] Numbers => [Air, Rain, Snow, CellAir, Evaporation];

        public DaySums Copy() => new(0, 0, 0)
        {
            Hours = Hours, CellOf = CellOf, Air = [.. Air], Rain = [.. Rain], Snow = [.. Snow],
            CellAir = [.. CellAir], Evaporation = [.. Evaporation], Hurricane = [.. Hurricane],
        };

        public void Add(World world, ImmutableArray<ClimateCell> map)
        {
            Hours++;
            Sum(Air, world.TileAirT);
            Sum(Rain, world.TileRain);
            Sum(Snow, world.TileSnow);
            Sum(CellAir, world.AirT);
            Sum(Evaporation, world.Evaporation);
            foreach (var storm in world.Hurricanes)
            {
                if (storm.Category < 1) continue;
                for (var i = 0; i < map.Length; i++)
                {
                    var latitude = map[i].LatitudeE6 / 1e6f;
                    if (Math.Abs(latitude - storm.Lat) > 9) continue;
                    var (east, north) = storm.Offset(latitude, map[i].LongitudeE6 / 1e6f);
                    // Gale force, 17.5 m/s
                    if (storm.WindAt(MathF.Sqrt(east * east + north * north)) >= 17.5f) Hurricane[i] = true;
                }
            }
        }

        private static void Sum(float[] to, float[] from)
        {
            for (var i = 0; i < to.Length; i++) to[i] += from[i];
        }
    }
}
