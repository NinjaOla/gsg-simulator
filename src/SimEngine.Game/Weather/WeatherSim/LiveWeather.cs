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
    float Soil, float SoilRoom, float Evaporation, bool Hurricane);

/// <summary>
/// The simulated weather of a planet: a running <see cref="Simulation"/> of air, sea and land, one hour per hour of
/// game time. It hands every finished day to <see cref="SimulatedWeatherEngine"/>, which turns it into the same
/// <see cref="WeatherDay"/> readings as the regional model.
/// </summary>
public sealed class LiveWeather : IDisposable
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
    private string? _card;
    private string? _cardProblem;

    private Simulation Running => _simulation ?? throw new InvalidOperationException("The weather simulation is not enabled.");
    internal ulong Seed { get; private set; }
    internal float DayHours => Running.World.Options.DayHours;
    internal bool Enabled => _simulation != null;

    /// <summary>The state's simulated weather, or null when the game uses another model.</summary>
    public static LiveWeather? For(SimulationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var live = state.GetOrCreateExtension<LiveWeather>();
        return live.Enabled ? live : null;
    }

    public DateTimeOffset Now => new(Running.World.Clock.Now, TimeSpan.Zero);

    /// <summary>True while the weather is calculated on a graphics card.</summary>
    public bool OnGpu => Running.OnGpu;

    /// <summary>The graphics card in use, or why there is none. Empty when nobody asked for one.</summary>
    public string GpuNote => _cardProblem ?? Running.GpuNote;

    /// <summary>
    /// Calculates on a graphics card from now on, or on the CPU as before if none works (<see cref="GpuNote"/> says why).
    /// Rounding differs between the two, so the same game gets other weather after a few weeks. Not kept in saves.
    /// </summary>
    /// <param name="name">Part of the card's name. Empty = the best one.</param>
    public void UseGpu(string name = "")
    {
        ArgumentNullException.ThrowIfNull(name);
        _card = name;
        _cardProblem = null;
        ChooseDevice();
    }

    /// <summary>Gives back the graphics card's memory.</summary>
    public void Dispose() => _simulation?.Dispose();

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

    /// <summary>The average over the simulation's cells within a cell of the game, m/s.</summary>
    internal (float East, float North) Wind(int cell)
    {
        var world = Running.World;
        float east = 0, north = 0;
        foreach (var tile in _tiles[cell])
        {
            var at = _today.CellOf[tile];
            var field = SphereGrid.F(at % SphereGrid.NX, at / SphereGrid.NX);
            east += world.WindEast(World.Levels - 1, field);
            north += world.WindNorth(World.Levels - 1, field);
        }
        return (east / _tiles[cell].Length, north / _tiles[cell].Length);
    }

    /// <summary>Starts from the world in the pack, whatever its season, and simulates the day before the game begins.</summary>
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
        if (map.WeatherCells.IsEmpty || map.Bodies.Length != 1)
            throw new InvalidDataException("The weather simulation needs a climate with one global grid.");
        if (map.Layers.Values.Any(l => !l.RegionalOnly))
            throw new InvalidDataException("The weather simulation cannot be combined with climate layers from mods.");
        if (SphereGrid.Finer != 1)
            throw new InvalidDataException("The game needs WeatherSim built with GridScale 1.");
        var files = map.SimulatedWeather ?? throw new InvalidDataException("This world has no simulated weather.");
        if (files.Start is not { } file)
            throw new InvalidDataException("This world has no climate/simulated/start.state, the weather to start from. Make it with tools/StartWeather.cs.");
        var simulation = new Simulation(files.Options(unchecked((int)(seed ^ (seed >> 32))), Midnight(start)));
        try
        {
            simulation.World.Load(file);
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
        {
            throw new InvalidDataException($"{file}: this starting weather does not fit the terrain and lakes. " +
                "Make it again with tools/StartWeather.cs.", e);
        }
        _start = start;
        Seed = seed;
        _normals = [.. simulation.World.Climate.AirT.Select(month => (float[])month.Clone())];
        _cells = map.Bodies[0].Cells;
        var columns = map.Bodies[0].Columns;
        _tiles = [.. _cells.Select(cell => TilesOf(simulation.World, cell, columns, _cells.Length / columns))];
        _simulation = simulation;
        _today = NewSums(simulation.World);
        _finished.Clear();
    }

    /// <summary>
    /// The simulation keeps 50 km subcells. A cell of Earth's grid covers sixteen of them; one with land reads the land among them,
    /// so that coastal provinces do not get the weather of the open sea.
    /// </summary>
    private static int[] TilesOf(World world, ClimateCell cell, int columns, int rows)
    {
        const int width = SphereGrid.NX * SphereGrid.Sub, height = SphereGrid.NY * SphereGrid.Sub;
        int across = Math.Max(1, (int)Math.Round(width / (double)columns)), down = Math.Max(1, (int)Math.Round(height / (double)rows));
        var column = (int)Math.Round((cell.LongitudeE6 / 1e6 + 180) / 360 * width);
        var row = (int)Math.Round((cell.LatitudeE6 / 1e6 + 90) / 180 * height);
        var all = new List<int>(across * down);
        for (var y = row - down / 2; y < row - down / 2 + down; y++)
            for (var x = column - across / 2; x < column - across / 2 + across; x++)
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
        Simulation? dawn;
        try
        {
            dawn = RunTo(target);
        }
        catch (Exception e) when (e is WeatherUnstableException or GpuFailedException)
        {
            dawn = Retry(target, e);
        }
        if (dawn == null) return;
        _finished.Enqueue((DateOnly.FromDateTime(target), Finish()));
        _today = NewSums(Running.World);
        _dawn = dawn;
        _dawnSums = _today.Copy();
    }

    /// <summary>Simulates up to this time. At midnight it returns a copy to start the new day from, if that day must be simulated again.</summary>
    private Simulation? RunTo(DateTime target)
    {
        while (Running.World.Clock.Now < target)
        {
            Running.Run(1);
            _today.Add(Running.World, _cells);
        }
        if (target.TimeOfDay != TimeSpan.Zero) return null;
        try
        {
            return Running.Copy();
        }
        catch (Exception e) when (Running.OnGpu && e is not WeatherUnstableException)
        {
            // Copying fetches the rest of the world from the card, which can fail like a run.
            throw new GpuFailedException(e);
        }
    }

    /// <summary>
    /// Simulates the day again from its start. After a failure of the graphics card that is done on the CPU, which then keeps
    /// the game. Rarely the numbers blow up; then the start is slightly disturbed, which gives other weather.
    /// </summary>
    private Simulation? Retry(DateTime target, Exception problem)
    {
        var attempt = 0;
        while (true)
        {
            if (problem is GpuFailedException) LeaveCard(problem.Message);
            else attempt++;
            Running.Dispose();
            _simulation = _dawn!.Copy();
            _today = _dawnSums!.Copy();
            if (attempt > 0)
                Running.World.Nudge(unchecked(Running.World.Options.Seed + attempt * 7919 + target.DayOfYear), 0.5f);
            ChooseDevice();
            try
            {
                return RunTo(target);
            }
            catch (Exception e) when (e is GpuFailedException || e is WeatherUnstableException && attempt < Attempts)
            {
                problem = e;
            }
        }
    }

    private void ChooseDevice()
    {
        var options = Running.World.Options;
        if (options.UseGpu != (_card != null) || options.GpuName != (_card ?? ""))
            Running.World.Options = options with { UseGpu = _card != null, GpuName = _card ?? "" };
        if (_card == null) return;
        try
        {
            Running.ChooseDevice();
        }
        catch (Exception e)
        {
            // A card that works can still refuse, for example when other games have filled its memory.
            LeaveCard($"The graphics card could not be used: {e.Message}");
            Running.World.Options = Running.World.Options with { UseGpu = false, GpuName = "" };
        }
    }

    private void LeaveCard(string problem)
    {
        _card = null;
        _cardProblem = $"{problem.TrimEnd('.')}. Calculating on the CPU.";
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
        // Means belong to the middle of their part of the year.
        var (month, day, days) = YearPart.Of(DateOnly.FromDateTime(middle), world.Options.YearDays);
        var offset = (day - 0.5f) / days - 0.5f;
        var other = (month + (offset < 0 ? 11 : 1)) % 12;
        var part = Math.Abs(offset);
        var hours = _today.Hours;
        var result = new SimulatedDay[_tiles.Length];
        Parallel.For(0, result.Length, i =>
        {
            float air = 0, rain = 0, snow = 0, pack = 0, soil = 0, room = 0, departure = 0, evaporation = 0;
            var tiles = _tiles[i];
            foreach (var tile in tiles)
            {
                var cell = _today.CellOf[tile];
                air += _today.Air[tile] / hours;
                rain += _today.Rain[tile];
                snow += _today.Snow[tile];
                pack += world.SnowPack[tile];
                soil += world.SoilWater[tile];
                room += world.Terrain.TileSoilRoom[tile];
                departure += _today.CellAir[cell] / hours -
                    (_normals[month][cell] * (1 - part) + _normals[other][cell] * part);
                evaporation += _today.Evaporation[cell];
            }
            float n = tiles.Length, temperature = air / n - Physics.Freezing;
            result[i] = new(temperature, temperature - departure / n, rain / n, snow / n, pack / n, soil / n, room / n, evaporation / n,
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
