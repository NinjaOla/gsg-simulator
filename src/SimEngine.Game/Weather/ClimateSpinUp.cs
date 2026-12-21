using System.Text.Json;

namespace SimEngine.Game.Weather;

public sealed record InitialClimate(ulong Seed, DateOnly Epoch, JsonElement State);

public sealed record SpinUpResult(int Cycles, int DaysPerCycle, double HeatDifferenceMJm2,
    double StorageDifferenceMm, double WindDifferenceMs, InitialClimate? Initial)
{
    public bool Converged => Initial != null;
}

public static class ClimateSpinUp
{
    private struct Mean
    {
        internal double Heat, Water, East, North;
    }

    public static SpinUpResult Run(EnvironmentProfile profile, DateOnly epoch, ulong seed, int maxCycles,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (maxCycles is < 2 or > 100 || seed == 0)
            throw new ArgumentException("Spin-up requires 2–100 cycles and a nonzero campaign seed.");
        if (profile.Planet is not { } planet || profile.InitialClimate != null || !profile.Layers.IsEmpty || !profile.Bindings.IsEmpty)
            throw new InvalidDataException("Spin-up requires an uninitialized planetary profile without timed layers or inputs.");
        var map = new EnvironmentMap(profile);
        // Repeat the same forcing window, ending at the campaign's solar phase.
        int hours = checked(planet.YearDays * planet.DayHours);
        int cycles = 1;
        while (hours * cycles % 24 != 0) cycles++;
        var opening = planet is { DayHours: 24, YearDays: 365 } ? epoch.AddYears(-1) : epoch.AddDays(-hours * cycles / 24);
        int days = epoch.DayNumber - opening.DayNumber;
        cancellation.ThrowIfCancellationRequested();
        var model = new EnvironmentModel(map, opening, seed, detailedHeat: true);
        var cells = map.WeatherCells;
        var previous = new Mean[cells.Length];
        var totals = new Mean[cells.Length];
        var areas = cells.Select(id => (double)map.Cell(id).AreaM2).ToArray();
        double areaDays = areas.Sum() * days;
        for (int cycle = 1; ; cycle++)
        {
            Array.Clear(totals);
            model.AdvanceTo(epoch, onDay: current =>
            {
                cancellation.ThrowIfCancellationRequested();
                for (int i = 0; i < cells.Length; i++)
                {
                    var h = current.Heat(cells[i])!.Value;
                    ref var sum = ref totals[i];
                    sum.Heat += h.Budget!.Value.ClosingJm2;
                    sum.Water += h.Water.ClosingLandMm10;
                    sum.East += h.Air.EastMs10;
                    sum.North += h.Air.NorthMs10;
                }
            });
            var state = EnvironmentSnapshot.Capture(model);
            if (cycle > 1)
            {
                double heat = 0, storage = 0, wind = 0;
                for (int i = 0; i < cells.Length; i++)
                {
                    var a = previous[i];
                    var b = totals[i];
                    heat += areas[i] * Math.Abs(a.Heat - b.Heat);
                    storage += areas[i] * Math.Abs(a.Water - b.Water);
                    double u = a.East - b.East, v = a.North - b.North;
                    wind += areas[i] * Math.Sqrt(u * u + v * v);
                }
                heat /= areaDays * 1e6;
                storage /= areaDays * 10;
                wind /= areaDays * 10;
                bool settled = heat <= 25 && storage <= 5 && wind <= 0.25;
                if (settled || cycle == maxCycles)
                {
                    var initial = settled ? new InitialClimate(seed, epoch,
                        JsonSerializer.SerializeToElement(state with { Start = epoch }, EnvironmentCodec.Json)) : null;
                    return new(cycle, days, heat, storage, wind, initial);
                }
            }
            // Rewind only the calendar. Preserve stores, wind, remainders and random streams.
            (previous, totals) = (totals, previous);
            if (map.HasNormals)
            {
                var snapshots = state.Bodies[0].Cells;
                for (int i = 0; i < snapshots.Length; i++)
                {
                    var normal = map.Region(cells[i]).Months[opening.Month - 1];
                    snapshots[i] = snapshots[i] with { Observation = snapshots[i].Observation with { NormalC10 = normal.TemperatureC10 } };
                }
            }
            model = new(map, opening, seed, state with { LastSettledDate = opening }, detailedHeat: true);
        }
    }

    internal static EnvironmentSnapshot Read(InitialClimate initial, EnvironmentMap map, string sourceHash)
    {
        try
        {
            if (initial.Seed == 0 || initial.State.ValueKind != JsonValueKind.Object ||
                initial.State.Deserialize<EnvironmentSnapshot>(EnvironmentCodec.Json) is not { } state ||
                state.ProfileHash != sourceHash || state.Version != map.SolverVersion || state.WorldId != map.WorldId ||
                state.Start != initial.Epoch || state.LastSettledDate != initial.Epoch || state.Bodies.Length != 1 ||
                state.Bodies[0]?.Heat?.Reports.Length != map.WeatherCells.Length || state.Layers.Length != 0 || state.Queues.Length != 0)
                throw new InvalidDataException("Initial climate does not match the planet, solver or start date.");
            return state with { ProfileHash = map.ProfileHash };
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid initial climate at {ex.Path}.", ex);
        }
    }
}
