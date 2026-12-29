using System.Buffers.Binary;
using System.Collections.Immutable;
using System.IO.Compression;
using System.Text.Json.Serialization;

namespace SimEngine.Game.Population;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(DemographicSnapshot))]
internal sealed partial class DemographicJson : JsonSerializerContext;

internal sealed record SavedRegime(DemographicRegime Key, DemographicGroup? Group, long Population,
    int Members, long Weight);

internal sealed record DemographicSnapshot(string Baseline, long Revision, long NextId,
    SavedRegime[] Regimes, DemographicTile[] Tiles)
{
    internal static DemographicSnapshot Capture(string baseline, DemographicLedger ledger,
        ImmutableDictionary<int, ResidentCell> original)
    {
        var regimes = ledger.Regimes.OrderBy(r => r.Origin).ThenBy(r => r.Province).ThenBy(r => r.Controller)
            .ThenBy(r => r.Policy).ThenBy(r => r.IntakeMonth).Select(r =>
            {
                var group = ledger.Groups.GetValueOrDefault(r);
                return new SavedRegime(r, group, group?.Total ?? 0, ledger.MemberCount(r), ledger.Weight(r));
            }).ToArray();
        if (ReferenceEquals(original, ledger.Cells))
            return new(baseline, ledger.Revision, ledger.NextId, regimes, []);

        var indices = regimes.Select((r, i) => (r.Key, i)).ToDictionary(p => p.Key, p => p.i);
        var tiles = new List<DemographicTile>();
        foreach (var tile in ledger.Cells.Values.GroupBy(DemographicTile.Key).OrderBy(t => t.Key))
        {
            var changes = tile.Where(c => !original.TryGetValue(c.Id, out var initial) || initial != c).ToArray();
            if (changes.Length != 0)
                tiles.Add(DemographicTile.Encode(tile.Key, changes, tile, indices));
        }
        return new(baseline, ledger.Revision, ledger.NextId, regimes, [.. tiles]);
    }

    internal DemographicLedger Restore(ImmutableDictionary<int, ResidentCell> baseline,
        HashSet<uint> provinces, HashSet<int> controllers)
    {
        if (Revision < 0 || NextId < 1 || Regimes == null || Tiles == null)
            throw new InvalidDataException("Missing demographic state or invalid revision.");
        var ids = new HashSet<long>();
        var keys = new HashSet<DemographicRegime>();
        var groups = ImmutableDictionary.CreateBuilder<DemographicRegime, DemographicGroup>();
        foreach (var row in Regimes)
        {
            if (row == null || !keys.Add(row.Key) || !provinces.Contains((uint)row.Key.Origin) ||
                !provinces.Contains((uint)row.Key.Province) || !controllers.Contains(row.Key.Controller) ||
                row.Key.IntakeMonth < 0 || row.Key.IntakeMonth == null && row.Key.Origin != row.Key.Province ||
                row.Members <= 0 || row.Weight < 0 || row.Group is { Ages.IsDefault: true } ||
                row.Population != (row.Group?.Total ?? 0) ||
                row.Population > 0 && row.Weight == 0)
                throw new InvalidDataException("Invalid demographic membership or totals.");
            if (row.Group is not { } group)
                continue;
            if (group.Id < 1 || group.Id >= NextId || !ids.Add(group.Id) ||
                group.Ages.IsDefault || group.Ages.Length != DemographicLedger.AgeCount || group.Ages.Any(n => n < 0) ||
                group.BirthCarry < 0 || group.MortalityCarry.IsDefault ||
                group.MortalityCarry.Length != DemographicLedger.AgeCount ||
                group.MortalityCarry.Any(c => c < 0) ||
                group.IntegratedMonths is < 0 or >= DemographicLedger.IntegrationMonths ||
                row.Key.IntakeMonth == null && group.IntegratedMonths != 0)
                throw new InvalidDataException("Invalid demographic group, cohorts or integration clock.");
            groups.Add(row.Key, group);
        }
        var cells = baseline.ToBuilder();
        var seen = new HashSet<(int, int)>();
        var counts = Tiles.Length == 0 ? [] : baseline.Values.GroupBy(DemographicTile.Key)
            .ToDictionary(t => t.Key, t => t.Count());
        foreach (var tile in Tiles)
        {
            if (tile == null || !seen.Add((tile.East, tile.North)))
                throw new InvalidDataException("Duplicate or missing demographic tile.");
            tile.Apply(cells, Regimes, counts.GetValueOrDefault((tile.East, tile.North)));
        }
        var ledger = new DemographicLedger(cells.ToImmutable(), groups.ToImmutable(), Revision, NextId);
        if (!keys.SetEquals(ledger.Regimes) ||
            Regimes.Any(r => ledger.MemberCount(r.Key) != r.Members || ledger.Weight(r.Key) != r.Weight))
            throw new InvalidDataException("Demographic cells disagree with saved membership or weights.");
        return ledger;
    }
}

// Each little-endian row is a source ID, a regime table index and the exact allocation weight.
internal sealed record DemographicTile(int East, int North, bool Compressed, byte[] Data)
{
    internal static (int East, int North) Key(ResidentCell cell) =>
        (cell.East / DistributionWeights.TileSize, cell.North / DistributionWeights.TileSize);

    internal static DemographicTile Encode((int East, int North) key, ResidentCell[] changes,
        IEnumerable<ResidentCell> all, Dictionary<DemographicRegime, int> indices)
    {
        void Write(Stream stream, IEnumerable<ResidentCell> rows)
        {
            using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            foreach (var cell in rows.OrderBy(c => c.Id))
            {
                writer.Write(cell.Id);
                writer.Write(indices[cell.Regime]);
                writer.Write(cell.Residents);
            }
        }
        using var sparse = new MemoryStream();
        Write(sparse, changes);
        using var dense = new MemoryStream();
        using (var compressor = new BrotliStream(dense, CompressionLevel.Optimal, leaveOpen: true))
            Write(compressor, all);
        var compressed = dense.Length < sparse.Length;
        return new(key.East, key.North, compressed, (compressed ? dense : sparse).ToArray());
    }

    internal void Apply(ImmutableDictionary<int, ResidentCell>.Builder cells, SavedRegime[] regimes, int baselineCount)
    {
        if (Data == null || Data.Length == 0 || East < 0 || North < 0)
            throw new InvalidDataException("Invalid demographic tile.");
        using var stream = new MemoryStream(Data);
        using var decoder = Compressed ? new BrotliStream(stream, CompressionMode.Decompress) : null;
        var input = (Stream?)decoder ?? stream;
        var existing = 0;
        var previous = long.MinValue;
        Span<byte> row = stackalloc byte[16];
        int length;
        while ((length = input.ReadAtLeast(row, row.Length, throwOnEndOfStream: false)) != 0)
        {
            if (length != row.Length)
                throw new InvalidDataException("Truncated demographic tile.");
            var id = BinaryPrimitives.ReadInt32LittleEndian(row);
            var index = BinaryPrimitives.ReadInt32LittleEndian(row[4..]);
            var weight = BinaryPrimitives.ReadInt64LittleEndian(row[8..]);
            if (id <= previous || (uint)index >= regimes.Length || weight < 0)
                throw new InvalidDataException("Invalid demographic cell index or weight.");
            previous = id;
            if (cells.TryGetValue(id, out var cell))
                existing++;
            else if (id < 0)
                cell = new(id, regimes[index].Key, 0, ~id >> 16, ~id & ushort.MaxValue);
            else
                throw new InvalidDataException("Unknown population source.");
            if (Key(cell) != (East, North) || existing > baselineCount)
                throw new InvalidDataException("Population source outside its tile.");
            cells[id] = cell with { Regime = regimes[index].Key, Residents = weight };
        }
        if (previous == long.MinValue || Compressed && existing != baselineCount)
            throw new InvalidDataException("Incomplete demographic tile.");
    }
}
