using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace SimEngine.Game.Population;

internal readonly record struct DemographicRegime(
    int Origin, int Province, int Controller, int Policy = 0, int? IntakeMonth = null);

internal readonly record struct ResidentCell(int Id, DemographicRegime Regime, long Residents, int East, int North)
{
    public ResidentCell(int id, DemographicRegime regime, long residents) : this(id, regime, residents, id, 0) { }
}
internal readonly record struct TerritoryChange(int Cell, int Province, int Controller, int Policy = 0);
internal sealed record DemographicGroup(long Id, ImmutableArray<long> Ages)
{
    [JsonRequired] public int IntegratedMonths { get; init; }
    private static readonly ImmutableArray<long> ZeroCarries = [.. new long[DemographicLedger.AgeCount]];
    [JsonRequired] public long BirthCarry { get; init; }
    [JsonRequired] public ImmutableArray<long> MortalityCarry { get; init; } = ZeroCarries;
    [JsonIgnore]
    public long Total => Ages.Sum();
}

/// <summary>Cell counts are distribution weights between changes of membership.</summary>
internal sealed class DemographicLedger
{
    internal const int AgeCount = 101;
    internal const int IntegrationMonths = 60;
    private long _nextId = 1;
    private readonly Dictionary<DemographicRegime, HashSet<int>> _members = [];
    private readonly Dictionary<DemographicRegime, DistributionWeights> _weights = [];

    public ImmutableDictionary<int, ResidentCell> Cells { get; private set; }
    public ImmutableDictionary<DemographicRegime, DemographicGroup> Groups { get; private set; }
    public long Revision { get; private set; }
    internal long NextId => _nextId;
    internal IEnumerable<DemographicRegime> Regimes => _members.Keys;
    internal int MemberCount(DemographicRegime regime) => _members[regime].Count;
    internal long Weight(DemographicRegime regime) => _weights.GetValueOrDefault(regime)?.Total ?? 0;

    internal void ReplaceGroups(ImmutableDictionary<DemographicRegime, DemographicGroup> groups)
    {
        Groups = groups;
    }

    internal PopulationDistribution Distribution(DemographicRegime regime) =>
        new(_weights[regime], Groups[regime].Total);

    public DemographicLedger(IEnumerable<ResidentCell> cells, IReadOnlyDictionary<int, long[]> profiles)
    {
        Cells = cells.ToImmutableDictionary(c => c.Id);
        var groups = ImmutableDictionary.CreateBuilder<DemographicRegime, DemographicGroup>();
        foreach (var province in Cells.Values.GroupBy(c => c.Regime.Province).OrderBy(p => p.Key))
        {
            var home = province.First().Regime;
            if (home.Origin != home.Province || home.IntakeMonth != null ||
                province.Any(c => c.Regime != home || c.Residents < 0))
                throw new ArgumentException("Expected one local regime and non-negative counts per province.", nameof(cells));

            _members.Add(home, province.Select(c => c.Id).ToHashSet());
            var total = province.Sum(c => c.Residents);
            if (total == 0)
                continue;
            if (!profiles.TryGetValue(province.Key, out var ages) || ages.Length != AgeCount ||
                ages.Any(a => a < 0) || ages.Sum() != total)
                throw new ArgumentException("Age counts must match province residents.", nameof(profiles));
            groups.Add(home, new(_nextId++, [.. ages]));
        }
        Groups = groups.ToImmutable();
        foreach (var regime in Groups.Keys)
            Reindex(regime);
    }

    private void Reindex(DemographicRegime regime) =>
        _weights[regime] = new DistributionWeights(_members[regime].Select(id => Cells[id]));

    // Negative IDs address campaign squares independently of positive pack source IDs.
    internal int RegisterDestination(int east, int north, DemographicRegime regime)
    {
        if (east is < 0 or > short.MaxValue || north is < 0 or > ushort.MaxValue ||
            !Groups.ContainsKey(regime) || Cells.Values.Any(c => c.East == east && c.North == north))
            throw new ArgumentException("Expected an unoccupied regional square and a known group.");
        var id = ~((east << 16) | north);
        Cells = Cells.Add(id, new(id, regime, 0, east, north));
        _members[regime].Add(id);
        Reindex(regime);
        return id;
    }

    internal DemographicLedger(ImmutableDictionary<int, ResidentCell> cells,
        ImmutableDictionary<DemographicRegime, DemographicGroup> groups, long revision, long nextId)
    {
        Cells = cells;
        Groups = groups;
        Revision = revision;
        _nextId = nextId;
        foreach (var members in cells.Values.GroupBy(c => c.Regime))
        {
            _members.Add(members.Key, members.Select(c => c.Id).ToHashSet());
            if (groups.ContainsKey(members.Key))
                Reindex(members.Key);
            else if (members.Any(c => c.Residents != 0))
                throw new InvalidDataException("Populated cells require a demographic group.");
        }
    }

    private ImmutableDictionary<int, ResidentCell> Freeze(IEnumerable<DemographicRegime> regimes)
    {
        var cells = Cells.ToBuilder();
        foreach (var regime in regimes.Distinct())
        {
            if (!_weights.TryGetValue(regime, out var weights) || !Groups.TryGetValue(regime, out var group))
                continue;
            var total = group.Total;
            if (total == weights.Total)
                continue;
            foreach (var (id, residents) in weights.Sources(total))
                cells[id] = Cells[id] with { Residents = residents };
        }
        return cells.ToImmutable();
    }

    public void ApplyTerritory(long revision, int month, IEnumerable<TerritoryChange> changes)
    {
        if (revision <= Revision)
            return;
        if (revision != Revision + 1)
            throw new InvalidOperationException("Missing territory revision.");

        var final = new Dictionary<int, DemographicRegime>();
        foreach (var change in changes)
        {
            var previous = Cells[change.Cell].Regime;
            final[change.Cell] = previous with
            {
                Province = change.Province,
                Controller = change.Controller,
                Policy = change.Policy,
                IntakeMonth = change.Province == previous.Province ? previous.IntakeMonth : month
            };
        }
        Regroup(final);
        Revision = revision;
    }

    // The calendar decides when an intake has completed its uncontested months.
    public void CompleteIntegration(DemographicRegime intake)
    {
        if (intake.IntakeMonth == null)
            throw new ArgumentException("Expected an annexed intake.", nameof(intake));
        var local = intake with { Origin = intake.Province, IntakeMonth = null };
        Regroup(_members[intake].ToDictionary(id => id, _ => local));
    }

    private void Regroup(Dictionary<int, DemographicRegime> final)
    {
        var affected = final.Where(p => Cells[p.Key].Regime != p.Value).ToArray();
        var opening = Freeze(affected.Select(p => Cells[p.Key].Regime).Concat(affected.Select(p => p.Value)));
        var cells = opening.ToBuilder();
        var groups = Groups.ToBuilder();
        var moves = new List<(DemographicRegime Destination, DemographicGroup Portion)>();
        var next = _nextId;
        foreach (var (id, destination) in affected)
            cells[id] = opening[id] with { Regime = destination };

        // Reserve all debits from the opening ledger before crediting any destination.
        var sources = final.Keys.Select(id => opening[id])
            .Where(c => c.Residents > 0 && c.Regime != final[c.Id])
            .GroupBy(c => c.Regime).OrderBy(g => Groups[g.Key].Id);
        foreach (var source in sources)
        {
            var group = Groups[source.Key];
            var outgoing = source.Sum(c => c.Residents);
            var reserve = Share(group.Ages.AsSpan(), outgoing);
            var whole = outgoing == group.Total;
            var remaining = group;
            var destinations = source.GroupBy(c => final[c.Id])
                .OrderBy(g => g.Key.Origin).ThenBy(g => g.Key.Province).ThenBy(g => g.Key.Controller)
                .ThenBy(g => g.Key.Policy).ThenBy(g => g.Key.IntakeMonth).ToArray();
            foreach (var destination in destinations)
            {
                var share = Share(reserve, destination.Sum(c => c.Residents));
                for (var i = 0; i < AgeCount; i++)
                    reserve[i] -= share[i];
                var months = destination.Key.Province == source.Key.Province && destination.Key.IntakeMonth != null
                    ? group.IntegratedMonths : 0;
                var portion = Portion(remaining, share);
                remaining = Combine(remaining, portion, -1);
                moves.Add((destination.Key, portion with
                {
                    IntegratedMonths = months,
                    Id = whole && destinations.Length == 1 ? group.Id : 0
                }));
            }
            if (whole)
                groups.Remove(source.Key);
            else
                groups[source.Key] = remaining;
        }

        foreach (var (destination, portion) in moves)
        {
            groups[destination] = groups.TryGetValue(destination, out var existing)
                ? Combine(existing, portion, 1)
                : portion.Id == 0 ? portion with { Id = checked(next++) } : portion;
        }
        var changed = new HashSet<DemographicRegime>();
        foreach (var (id, destination) in affected)
        {
            var source = opening[id].Regime;
            changed.Add(source);
            changed.Add(destination);
            _members[source].Remove(id);
            if (_members[source].Count == 0)
                _members.Remove(source);
            if (!_members.TryGetValue(destination, out var ids))
                _members.Add(destination, ids = []);
            ids.Add(id);
        }
        Cells = cells.ToImmutable();
        foreach (var regime in changed)
        {
            if (!_members.ContainsKey(regime))
                groups.Remove(regime);
            if (groups.ContainsKey(regime))
                Reindex(regime);
            else
                _weights.Remove(regime);
        }
        ReplaceGroups(groups.ToImmutable());
        _nextId = next;
    }

    public void RecordVitals(int cellId, long births, ReadOnlySpan<long> deaths)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(births);
        if (deaths.Length != AgeCount || deaths.ContainsAnyExceptInRange(0L, long.MaxValue))
            throw new ArgumentException("Expected non-negative deaths by age.", nameof(deaths));
        var opening = Freeze([Cells[cellId].Regime]);
        var cell = opening[cellId];
        var group = Groups[cell.Regime];
        var survivors = Adjust(group, deaths, -1);
        var remaining = cell.Residents - (group.Total - survivors.Total);
        ArgumentOutOfRangeException.ThrowIfNegative(remaining);
        var ages = survivors.Ages.SetItem(0, checked(survivors.Ages[0] + births));
        var count = checked(remaining + births);
        Cells = opening;
        SetResidents(cell, count, group with { Ages = ages });
    }

    public void MoveResidents(int from, int to, long count)
    {
        var cells = Freeze([Cells[from].Regime, Cells[to].Regime]);
        var source = cells[from];
        var target = cells[to];
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, source.Residents);
        if (from == to || count == 0)
            return;
        var residents = checked(target.Residents + count);
        if (source.Regime == target.Regime)
        {
            Cells = cells.SetItem(from, source with { Residents = source.Residents - count })
                .SetItem(to, target with { Residents = residents });
            Reindex(source.Regime);
            return;
        }
        var opening = Groups[source.Regime];
        var share = Portion(opening, Share(opening.Ages.AsSpan(), count));
        var receiving = Groups.TryGetValue(target.Regime, out var group)
            ? Combine(group, share, 1)
            : share with { Id = checked(_nextId++), IntegratedMonths = 0 };
        Cells = cells;
        SetResidents(target, residents, receiving);
        SetResidents(source, source.Residents - count, Combine(opening, share, -1));
    }

    private static DemographicGroup Portion(DemographicGroup source, long[] ages)
    {
        var total = source.Total;
        var count = ages.Sum();
        if (count == total)
            return source;
        long Fraction(long carry) => (long)((Int128)carry * count / total);
        return new(0, [.. ages])
        {
            BirthCarry = Fraction(source.BirthCarry),
            MortalityCarry = [.. source.MortalityCarry.Select(Fraction)]
        };
    }

    // A merge can cross a whole-person threshold. Only month-end may realize it.
    private static DemographicGroup Combine(DemographicGroup group, DemographicGroup portion, int sign) =>
        Adjust(group, portion.Ages.AsSpan(), sign) with
        {
            BirthCarry = checked(group.BirthCarry + sign * portion.BirthCarry),
            MortalityCarry = [.. group.MortalityCarry.Zip(portion.MortalityCarry, (a, b) => checked(a + sign * b))]
        };

    private void SetResidents(ResidentCell cell, long count, DemographicGroup group)
    {
        Groups = Groups.SetItem(cell.Regime, group);
        Cells = Cells.SetItem(cell.Id, cell with { Residents = count });
        Reindex(cell.Regime);
    }

    private static DemographicGroup Adjust(DemographicGroup group, ReadOnlySpan<long> counts, int sign)
    {
        var ages = group.Ages.ToBuilder();
        for (var i = 0; i < AgeCount; i++)
        {
            ages[i] = checked(ages[i] + sign * counts[i]);
            if (ages[i] < 0)
                throw new InvalidOperationException("Insufficient residents in age cohort.");
        }
        var result = group with { Ages = ages.MoveToImmutable() };
        _ = result.Total; // Check aggregate overflow before committing.
        return result;
    }

    internal static long[] Share(ReadOnlySpan<long> ages, long count)
    {
        long total = 0;
        foreach (var age in ages)
            total = checked(total + age);
        if (count == total)
            return ages.ToArray();

        var result = new long[AgeCount];
        Span<(long NegativeRemainder, int Age)> order = stackalloc (long, int)[AgeCount];
        var left = count;
        for (var i = 0; i < AgeCount; i++)
        {
            var product = (Int128)ages[i] * count;
            result[i] = (long)(product / total);
            left -= result[i];
            order[i] = (-(long)(product % total), i);
        }
        if (left > 0)
        {
            order.Sort();
            for (var i = 0; i < left; i++)
                result[order[i].Age]++;
        }
        return result;
    }
}
