using System.Diagnostics;
using SimEngine.Game.Population;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class DemographicLedgerTests(ITestOutputHelper output)
{
    private const int Norway = 1, Finland = 2, Sweden = 3;
    private const int Finnmark = 10, Lapland = 20;
    private static readonly DemographicRegime Home = new(Finnmark, Finnmark, Norway);
    private static readonly DemographicRegime Occupied = Home with { Controller = Finland };
    private static readonly DemographicRegime Local = new(Lapland, Lapland, Finland);
    private static readonly int[] Strip = [.. Enumerable.Range(1, 100)];

    private static DemographicLedger Fixture(bool includeLapland = false)
    {
        var ages = new long[101];
        Array.Fill(ages, 900L, 0, 15);
        Array.Fill(ages, 750L, 15, 80);
        ages[100] = 1_500;
        var local = new long[101];
        local[40] = includeLapland ? 1_000 : 0;
        return new([new(0, Home, 65_000), .. Strip.Select(i => new ResidentCell(i, Home, 100)),
            new(101, Home, 0), new(102, Local, local[40])],
            new Dictionary<int, long[]> { [Finnmark] = ages, [Lapland] = local });
    }

    private static long[] Pyramid(DemographicLedger ledger) =>
        Enumerable.Range(0, 101).Select(i => ledger.Groups.Values.Sum(g => g.Ages[i])).ToArray();

    private static void Border(DemographicLedger ledger, IEnumerable<TerritoryChange> changes)
    {
        var before = ledger.Cells;
        var ages = Pyramid(ledger);
        ledger.ApplyTerritory(ledger.Revision + 1, 5, changes);
        Assert.Equal(ages, Pyramid(ledger));
        foreach (var cell in before.Values)
            Assert.Equal(cell.Residents, ledger.Cells[cell.Id].Residents);
        foreach (var group in ledger.Groups)
            Assert.Equal(group.Value.Total, ledger.Cells.Values.Where(c => c.Regime == group.Key).Sum(c => c.Residents));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Finnmark_preserves_current_cohorts_on_liberation_or_integration(bool annex)
    {
        var ledger = Fixture(includeLapland: annex);
        var expected = Pyramid(ledger);
        Border(ledger, Strip.Select(i => new TerritoryChange(i, Finnmark, Finland)));
        Assert.Equal(65_000, ledger.Groups[Home].Total);
        Assert.Equal(10_000, ledger.Groups[Occupied].Total);
        Assert.Equal(1_800, ledger.Groups[Occupied].Ages.Take(15).Sum());

        var deaths = new long[101];
        deaths[100] = 1;
        foreach (var i in Strip)
            ledger.RecordVitals(i, 3, deaths);
        foreach (var i in Strip)
            ledger.MoveResidents(i, 0, 5);
        expected[0] += 300;
        expected[100] -= 100;
        Assert.Equal(expected, Pyramid(ledger));
        Assert.Equal(65_500, ledger.Groups[Home].Total);
        Assert.Equal(9_700, ledger.Groups[Occupied].Total);
        Assert.Equal(75_200, ledger.Groups.Where(g => g.Key.Province == Finnmark).Sum(g => g.Value.Total));

        if (!annex)
        {
            Border(ledger, Strip.Select(i => new TerritoryChange(i, Finnmark, Norway)));
            Assert.Equal(75_200, Assert.Single(ledger.Groups).Value.Total);
            return;
        }

        var strip = ledger.Groups[Occupied];
        Border(ledger, Strip.Select(i => new TerritoryChange(i, Lapland, Finland)));
        var intake = Occupied with { Province = Lapland, IntakeMonth = 5 };
        Assert.Equal(strip.Id, ledger.Groups[intake].Id);
        Assert.Equal(strip.Ages.ToArray(), ledger.Groups[intake].Ages.ToArray());
        Assert.Equal(3, ledger.Groups.Count);
        var before = ledger.Cells;
        ledger.CompleteIntegration(intake);
        Assert.Equal(2, ledger.Groups.Count);
        Assert.Equal(10_700, ledger.Groups[Local].Total);
        Assert.Equal(expected, Pyramid(ledger));
        Assert.All(before.Values, c => Assert.Equal(c.Residents, ledger.Cells[c.Id].Residents));
    }

    [Fact]
    public void Retake_samples_current_ages_and_whole_handover_keeps_identity()
    {
        var ledger = Fixture();
        Border(ledger, Strip.Select(i => new TerritoryChange(i, Finnmark, Finland)));
        var id = ledger.Groups[Occupied].Id;
        ledger.RecordVitals(1, 10_000, new long[101]);
        Border(ledger, [new(2, Finnmark, Norway)]);
        Assert.Equal(10_120 - 51, ledger.Groups[Occupied].Ages[0]);
        Border(ledger, Strip.Where(i => i != 2).Select(i => new TerritoryChange(i, Finnmark, Sweden)));
        Assert.Equal(id, ledger.Groups[Occupied with { Controller = Sweden }].Id);
        Border(ledger, [new(101, Finnmark, Finland)]);
        Assert.False(ledger.Groups.ContainsKey(Occupied));
        ledger.MoveResidents(0, 101, 1);
        Assert.Equal(1, ledger.Groups[Occupied].Total);
    }

    [Fact]
    public void Simultaneous_destinations_share_one_reserve_with_stable_age_ties()
    {
        var ages = new long[101];
        ages[0] = ages[1] = ages[2] = 1;
        DemographicLedger Create() => new([new(1, Home, 1), new(2, Home, 1), new(3, Home, 1)],
            new Dictionary<int, long[]> { [Finnmark] = ages });
        var ledger = Create();
        TerritoryChange[] changes = [new(1, Finnmark, Sweden), new(2, Finnmark, Finland)];
        Border(ledger, [new(1, Finnmark, Norway), .. changes]);
        var reversed = Create();
        Border(reversed, changes.Reverse());
        Assert.Equal(1, ledger.Groups[Occupied].Ages[0]);
        Assert.Equal(1, ledger.Groups[Occupied with { Controller = Sweden }].Ages[1]);
        Assert.Equal(1, ledger.Groups[Home].Ages[2]);
        foreach (var (key, group) in ledger.Groups)
        {
            Assert.Equal(group.Id, reversed.Groups[key].Id);
            Assert.Equal(group.Ages.ToArray(), reversed.Groups[key].Ages.ToArray());
        }
        ledger.ApplyTerritory(1, 5, [new(1, Finnmark, Norway)]);
        Assert.Throws<InvalidOperationException>(() => ledger.ApplyTerritory(3, 5, []));
        Assert.Throws<KeyNotFoundException>(() => ledger.ApplyTerritory(2, 5, [new(1, Finnmark, Norway), new(4, Finnmark, Norway)]));
        Assert.Equal(1, ledger.Revision);
        Assert.Equal(Sweden, ledger.Cells[1].Regime.Controller);
    }

    [Fact]
    public void Growth_and_transfers_preserve_fitted_squares_through_split_and_merge()
    {
        var ages = new long[101];
        ages[20] = 10;
        var ledger = new DemographicLedger(
            [new(1, Home, 2, 0, 0), new(2, Home, 3, 0, 0), new(3, Home, 5, 32, 0),
             new(4, Home, 0, 64, 0), new(5, Local, 0, 96, 0)],
            new Dictionary<int, long[]> { [Finnmark] = ages });
        var initial = ledger.Groups[Home];
        ledger.ReplaceGroups(ledger.Groups.SetItem(Home, initial with { Ages = initial.Ages.SetItem(0, 3) }));
        var opening = ledger.Distribution(Home);
        Assert.Equal(6, opening.ResidentsAt(0, 0));
        Assert.Equal(7, opening.ResidentsAt(32, 0));
        Assert.Equal(0, opening.ResidentsAt(64, 0));
        Assert.Equal(13, opening.Squares().Sum(s => s.Residents));
        Assert.Throws<ArgumentOutOfRangeException>(() => ledger.MoveResidents(3, 4, 8));
        Assert.Throws<KeyNotFoundException>(() => ledger.MoveResidents(3, 6, 1));
        var pyramid = Pyramid(ledger);
        ledger.MoveResidents(3, 4, 7);
        Assert.Equal(0, ledger.Distribution(Home).ResidentsAt(32, 0));
        Assert.Equal(7, ledger.Distribution(Home).ResidentsAt(64, 0));
        ledger.MoveResidents(4, 5, 5);
        Assert.Equal(5, ledger.Distribution(Local).Total);
        Assert.Equal(pyramid, Pyramid(ledger));
        Border(ledger, [new(4, Finnmark, Finland)]);
        Assert.Equal(2, ledger.Distribution(Occupied).ResidentsAt(64, 0));
        Border(ledger, [new(4, Finnmark, Norway)]);
        Assert.Equal(6, ledger.Distribution(Home).ResidentsAt(0, 0));
        Assert.Equal(7, opening.ResidentsAt(32, 0));
    }

    [Fact]
    public void Merged_fractions_survive_save_and_are_realized_only_at_month_end()
    {
        var ledger = Fixture();
        var baseline = ledger.Cells;
        Border(ledger, [new(1, Finnmark, Finland)]);
        var groups = ledger.Groups.ToBuilder();
        foreach (var (key, group) in ledger.Groups)
            groups[key] = group with
            {
                BirthCarry = 7_000_000,
                MortalityCarry = group.MortalityCarry.SetItem(20, 8_000_000)
            };
        ledger.ReplaceGroups(groups.ToImmutable());
        Border(ledger, [new(1, Finnmark, Norway)]);
        var snapshot = DemographicSnapshot.Capture("test", ledger, baseline);
        var resumed = snapshot.Restore(baseline, [Finnmark, Lapland], [Norway, Finland]);
        var rates = new VitalRates(0, new int[101]);
        var settled = rates.Settle(resumed.Groups[Home], false, out var births, out var deaths);
        Assert.Equal(1, births);
        Assert.Equal(1, deaths);
        Assert.Equal(2_000_000, settled.BirthCarry);
        Assert.Equal(4_000_000, settled.MortalityCarry[20]);
    }

    [Fact]
    public void Sparse_dense_and_new_tiles_restore_and_reject_inconsistent_snapshots()
    {
        var ledger = Fixture(true);
        var original = ledger.Cells;
        Assert.Empty(DemographicSnapshot.Capture("test", ledger, original).Tiles);
        var destination = ledger.RegisterDestination(320, 32, Home);
        ledger.MoveResidents(0, destination, 123);
        Border(ledger, Strip.Where(i => i >= 32 && i < 64).Select(i => new TerritoryChange(i, Finnmark, Finland)));
        var snapshot = DemographicSnapshot.Capture("test", ledger, original);
        Assert.Contains(snapshot.Tiles, t => t.Compressed);
        Assert.Contains(snapshot.Tiles, t => !t.Compressed);
        DemographicLedger Restore(DemographicSnapshot data) => data.Restore(original, [Finnmark, Lapland], [Norway, Finland]);
        var restored = Restore(snapshot);
        Assert.Equal(123, restored.Distribution(Home).ResidentsAt(320, 32));
        Assert.Equal(ledger.Cells.OrderBy(c => c.Key), restored.Cells.OrderBy(c => c.Key));
        Assert.Equal(ledger.NextId, restored.NextId);
        Assert.Throws<InvalidDataException>(() => Restore(snapshot with { Tiles = [.. snapshot.Tiles, snapshot.Tiles[0]] }));
        Assert.Throws<InvalidDataException>(() => Restore(snapshot with { Regimes = snapshot.Regimes[1..] }));
        Assert.Throws<InvalidDataException>(() => Restore(snapshot with { Tiles = [] }));
        var sparse = snapshot.Tiles.First(t => !t.Compressed);
        var negative = sparse.Data.ToArray();
        Array.Fill(negative, byte.MaxValue, 8, 8);
        Assert.Throws<InvalidDataException>(() => Restore(snapshot with { Tiles = [sparse with { Data = negative }] }));
        Assert.Throws<InvalidDataException>(() => Restore(snapshot with { Tiles = [sparse, sparse] }));
        var invalid = snapshot.Regimes.ToArray();
        invalid[0] = invalid[0] with { Population = 0 };
        Assert.Throws<InvalidDataException>(() => Restore(snapshot with { Regimes = invalid }));
    }

    [Fact]
    public void Hundred_day_advance_and_retreat_reuse_one_occupied_group()
    {
        var batches = Strip.Select(i => new TerritoryChange[] { new(i, Finnmark, Finland) }).ToArray();
        var samples = new double[100];
        var ledger = Fixture();
        foreach (var batch in batches)
            ledger.ApplyTerritory(ledger.Revision + 1, 0, batch);

        ledger = Fixture();
        var opening = Pyramid(ledger);
        long bytes = 0;
        long? occupiedId = null;
        for (var day = 0; day < batches.Length; day++)
        {
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            ledger.ApplyTerritory(day + 1, day / 30, batches[day]);
            samples[day] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            bytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
            occupiedId ??= ledger.Groups[Occupied].Id;
            Assert.Equal(occupiedId, ledger.Groups[Occupied].Id);
            Assert.Equal(2, ledger.Groups.Count);
            Assert.Equal((day + 1) * 100, ledger.Groups[Occupied].Total);
            Assert.Equal(opening, Pyramid(ledger));
        }
        Array.Sort(samples);
        output.WriteLine($"100 advances: {samples.Sum():F1} us; p50/p95/max {samples[49]:F1}/{samples[94]:F1}/{samples[99]:F1} us; {bytes} bytes");
        foreach (var i in Strip.Reverse())
            Border(ledger, [new(i, Finnmark, Norway)]);
        Assert.Equal(75_000, Assert.Single(ledger.Groups).Value.Total);
        Assert.Equal(opening, Pyramid(ledger));
    }
}
