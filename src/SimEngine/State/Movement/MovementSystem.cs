using SimEngine.Systems;
using SimEngine.Time;

namespace SimEngine.State.Movement;

public sealed class MovementSystem(MovementNetwork? space = null, int? radiusKm = null) : ISimulationSystem
{
    public void Initialize(SimulationState state, Events.IEventBus events)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (radiusKm is { } radius)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radius);
            state.RadiusKm = radius;
        }
        state.GetOrCreateExtension<MovementNetworks>().Initialize(state, space);
    }

    public string Name => "Movement";
    public string Key => "engine.movement.v1";
    public TickCadence Cadence => TickCadence.EveryTick;
    public int Order => 0;
    public IReadOnlyCollection<StateKey> Reads => [ComponentStateKeys.Of<MovementComponent>()];
    public IReadOnlyCollection<StateKey> Writes => Reads;

    public void Execute(in SimulationContext ctx)
    {
        var elapsed = ctx.TickEnd - ctx.TickStart;
        foreach (var (id, movement) in ctx.State.Entities.Query<MovementComponent>())
        {
            if (!movement.Arrived && movement.SpeedKph > 0)
                ctx.State.Entities.GetRef<MovementComponent>(id) = movement.Advance(elapsed);
        }
    }
}

public sealed class MovementNetworks
{
    private Lazy<MovementNetwork>? _land;
    private Lazy<MovementNetwork>? _sea;
    private Lazy<MovementNetwork>? _air;

    public MovementNetwork? Space { get; private set; }
    public MovementNetwork Land => _land?.Value ?? throw new InvalidOperationException("Movement is not initialized.");
    public MovementNetwork Sea => _sea?.Value ?? throw new InvalidOperationException("Movement is not initialized.");
    public MovementNetwork Air => _air?.Value ?? throw new InvalidOperationException("Movement is not initialized.");

    internal void Initialize(SimulationState state, MovementNetwork? space)
    {
        Space = space;
        _land = new(() => MovementNetwork.FromSurface(state, MovementDomain.Land));
        _sea = new(() => MovementNetwork.FromSurface(state, MovementDomain.Sea));
        _air = new(() => MovementNetwork.FromSurface(state, MovementDomain.Air));
    }
}
