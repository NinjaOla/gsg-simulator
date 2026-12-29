namespace SimEngine.Game.Population;

/// <summary>A settled province's share of the regional EPSG:3035 kilometre grid.</summary>
public readonly struct PopulationDistribution
{
    private readonly DistributionWeights? _weights;
    private readonly PopulationDistribution[]? _parts;
    public long Total { get; }

    /// <summary>Build a local read-only index from fitted pack sources and campaign overrides.</summary>
    public static PopulationDistribution FromWeights(IEnumerable<(int Id, int East, int North, long Weight)> sources)
    {
        var weights = new DistributionWeights(sources.Select(c => new ResidentCell(c.Id, default, c.Weight, c.East, c.North)));
        return new(weights, weights.Total);
    }

    public PopulationDistribution WithTotal(long total)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        return new(_weights ?? throw new InvalidOperationException("Expected one indexed group."), total);
    }

    internal PopulationDistribution(DistributionWeights weights, long total)
    {
        if (total > 0 && weights.Total == 0)
            throw new InvalidDataException("Positive population requires distribution weights.");
        _weights = weights;
        Total = total;
    }

    /// <summary>Current residents at the fitted square, not the original census location.</summary>
    public long ResidentsAt(int east, int north) => _parts?.Sum(p => p.ResidentsAt(east, north))
        ?? _weights?.ResidentsAt(east, north, Total) ?? 0;

    internal PopulationDistribution(PopulationDistribution[] parts)
    {
        _parts = parts;
        Total = parts.Sum(p => p.Total);
    }

    /// <summary>Enumerates mapped squares once, including those currently allocated zero residents.</summary>
    public IEnumerable<(int East, int North, long Residents)> Squares() =>
        _parts == null ? _weights?.Squares(Total) ?? [] :
        _parts.SelectMany(p => p.Squares()).GroupBy(s => (s.East, s.North))
            .Select(g => (g.Key.East, g.Key.North, g.Sum(s => s.Residents)));
}

/// <summary>One group's fixed tile and cell prefixes. Population changes never rewrite this index.</summary>
internal sealed class DistributionWeights
{
    internal const int TileSize = 32;
    private readonly record struct Entry(int Id, int East, int North, long Start, long End);
    private sealed record Portion(long Start, long End, Entry[] Cells);
    private readonly Dictionary<(int East, int North), Portion> _tiles = [];
    public long Total { get; }

    public DistributionWeights(IEnumerable<ResidentCell> cells)
    {
        foreach (var tile in cells.GroupBy(c => (East: c.East / TileSize, North: c.North / TileSize))
            .OrderBy(t => t.Key))
        {
            var entries = new Entry[tile.Count()];
            var i = 0;
            long prefix = 0;
            foreach (var cell in tile.OrderBy(c => c.East).ThenBy(c => c.North).ThenBy(c => c.Id))
            {
                ArgumentOutOfRangeException.ThrowIfNegative(cell.Residents);
                var end = checked(prefix + cell.Residents);
                entries[i++] = new(cell.Id, cell.East, cell.North, prefix, end);
                prefix = end;
            }
            var next = checked(Total + prefix);
            _tiles.Add(tile.Key, new(Total, next, entries));
            Total = next;
        }
    }

    public long ResidentsAt(int east, int north, long population)
    {
        if (!_tiles.TryGetValue((east / TileSize, north / TileSize), out var tile))
            return 0;
        var entries = tile.Cells;
        var low = 0;
        var high = entries.Length;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            var entry = entries[mid];
            if (entry.East < east || (entry.East == east && entry.North < north))
                low = mid + 1;
            else
                high = mid;
        }
        if (low == entries.Length || entries[low].East != east || entries[low].North != north)
            return 0;
        var last = LastAtSquare(entries, low);
        var portion = Allocate(population, Total, tile.Start, tile.End);
        return Allocate(portion, tile.End - tile.Start, entries[low].Start, entries[last].End);
    }

    public IEnumerable<(int East, int North, long Residents)> Squares(long population)
    {
        foreach (var tile in _tiles.Values)
        {
            var portion = Allocate(population, Total, tile.Start, tile.End);
            for (var i = 0; i < tile.Cells.Length; i++)
            {
                var first = tile.Cells[i];
                i = LastAtSquare(tile.Cells, i);
                yield return (first.East, first.North,
                    Allocate(portion, tile.End - tile.Start, first.Start, tile.Cells[i].End));
            }
        }
    }

    public IEnumerable<(int Id, long Residents)> Sources(long population)
    {
        foreach (var tile in _tiles.Values)
        {
            var portion = Allocate(population, Total, tile.Start, tile.End);
            foreach (var cell in tile.Cells)
                yield return (cell.Id, Allocate(portion, tile.End - tile.Start, cell.Start, cell.End));
        }
    }

    private static int LastAtSquare(Entry[] cells, int first)
    {
        var last = first;
        while (last + 1 < cells.Length && cells[last + 1].East == cells[first].East &&
            cells[last + 1].North == cells[first].North)
            last++;
        return last;
    }

    // Adjacent ranges share an integer endpoint so no fractional resident is lost or duplicated.
    private static long Allocate(long population, long weight, long start, long end) =>
        start == end ? 0 : (long)(((Int128)population * end / weight) - ((Int128)population * start / weight));
}
