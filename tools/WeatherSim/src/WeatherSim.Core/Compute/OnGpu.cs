using ILGPU;
using ILGPU.Runtime;
using WeatherSim.Grid;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Compute;

/// <summary>A job that only exists on the graphics card, because the CPU does the same in another way.</summary>
public interface IGpuCell { void At(GpuWorld w, Now n, int c); }

/// <summary>
/// Runs cell jobs on a graphics card. The world stays in the card's memory for the whole of a run and is copied to and from <see cref="World"/>
/// only at the start and end, so many hours in one <see cref="Simulation.Run"/> are much faster than the same hours one at a time.
/// </summary>
public sealed class OnGpu : IRunner, IDisposable
{
    readonly Accelerator _card;
    readonly MemoryBuffer1D<float, Stride1D.Dense> _memory;
    readonly GpuWorld _view;
    readonly Dictionary<Type, Action<Index1D, GpuWorld, Now>> _programs = [];
    readonly Dictionary<float[], int> _places = new(ReferenceEqualityComparer.Instance);
    readonly (float[] Array, int At)[] _open, _openTiles, _private, _monthly;
    readonly float[] _parcel = new float[GpuWorld.OpenPlanes * FieldSize];       // the open planes, packed so they travel in one go
    int _loads = -1, _ground = -1, _days = -1;

    public World World { get; }
    bool IRunner.OnGpu => true;
    /// <summary>Only one simulation at a time talks to a card.</summary>
    internal object Turn => _card;

    internal OnGpu(World world, Accelerator card)
    {
        World = world; _card = card;
        lock (card)     // another simulation may be using it
        {
            _memory = card.Allocate1D<float>(GpuWorld.Length);
            _memory.MemSetToZero(); card.Synchronize();
            _view = new GpuWorld(_memory.View);
            _open = [.. GpuWorld.Open(world)]; _openTiles = [.. GpuWorld.OpenTiles(world)]; _private = [.. GpuWorld.Private(world)]; _monthly = [.. GpuWorld.Monthly(world)];
            foreach (var (a, at) in _open.Concat(_openTiles).Concat(_private).Concat(_monthly).Concat(GpuWorld.Sea(world))) _places[a] = at;
            foreach (var (a, at) in GpuWorld.Constants(World)) Send(a, at);
            foreach (var (a, at) in GpuWorld.Sea(world)) Send(a, at);
        }
    }

    // --- running jobs ---

    static void Go<T>(Index1D c, GpuWorld w, Now now) where T : struct, ICell => default(T).At<GpuWorld, GpuField>(w, now, c);
    static void GoGpu<T>(Index1D c, GpuWorld w, Now now) where T : struct, IGpuCell => default(T).At(w, now, c);

    public void Cells<T>(Now n = default) where T : struct, ICell => Each<T>(SphereGrid.Cells, n);
    public void Each<T>(int count, Now n = default) where T : struct, ICell
    {
        if (!_programs.TryGetValue(typeof(T), out var program)) _programs[typeof(T)] = program = _card.LoadAutoGroupedStreamKernel<Index1D, GpuWorld, Now>(Go<T>);
        program(count, _view, n);
    }
    internal void Start<T>(int count, Now n = default) where T : struct, IGpuCell
    {
        if (!_programs.TryGetValue(typeof(T), out var program)) _programs[typeof(T)] = program = _card.LoadAutoGroupedStreamKernel<Index1D, GpuWorld, Now>(GoGpu<T>);
        program(count, _view, n);
    }

    public void Wrap(params float[][] fields) { }
    public void Clear(params float[][] fields) { foreach (var a in fields) _memory.View.SubView(_places[a], a.Length).MemSetToZero(); }
    public void Changed(params float[][] fields) { foreach (var a in fields) if (_places.TryGetValue(a, out int at)) Send(a, at); }
    public void Reading(params float[][] fields)
    {
        foreach (var a in fields) if (_places.TryGetValue(a, out int at)) { Fetch(a, at); if (a.Length == FieldSize) FillHalo(a); }
    }

    // --- copying ---

    void Send(float[] a, int at) => _memory.View.SubView(at, a.Length).CopyFromCPU(a);
    void Fetch(float[] a, int at) => _memory.View.SubView(at, a.Length).CopyToCPU(a);
    internal float[] FetchTotals() { Fetch(World.Totals, GpuWorld.TotalsAt); return World.Totals; }

    /// <summary>Copies the world to the card. Whoever uses the simulation may have changed any public array since the last run.</summary>
    internal void Enter()
    {
        Parallel.ForEach(_open, x => Array.Copy(x.Array, 0, _parcel, x.At, x.Array.Length));
        Send(_parcel, 0);
        foreach (var (a, at) in _openTiles) Send(a, at);
        if (_loads != World.Loads) { _loads = World.Loads; foreach (var (a, at) in _private.Concat(_monthly)) Send(a, at); }
        _days = World.Climate.DaysRecorded;
        SendGround();
    }

    internal void SendGround()
    {
        if (_ground == World.Terrain.Version) return;
        _ground = World.Terrain.Version;
        foreach (var (a, at) in GpuWorld.Ground(World)) Send(a, at);
    }

    /// <summary>Copies the world back. The parts only the layers use stay on the card, unless <paramref name="everything"/>.</summary>
    internal void Leave(bool everything = false)
    {
        Fetch(_parcel, 0);
        Parallel.ForEach(_open, x => { Array.Copy(_parcel, x.At, x.Array, 0, x.Array.Length); if (x.Array.Length == FieldSize) FillHalo(x.Array); });
        foreach (var (a, at) in _openTiles) Fetch(a, at);
        if (everything || _days != World.Climate.DaysRecorded) foreach (var (a, at) in _monthly) Fetch(a, at);
        if (everything) foreach (var (a, at) in _private) { Fetch(a, at); if (a.Length == FieldSize) FillHalo(a); }
        CheckAir(FetchTotals());
    }

    internal void CheckAir(float[] totals)
    {
        float air = totals[Total.Air];
        if (!float.IsFinite(air)) throw new WeatherUnstableException(World.Clock.Now);
        if (World.DryAir == 0) World.DryAir = air;
    }

    public void Dispose() { lock (_card) _memory.Dispose(); }
}
