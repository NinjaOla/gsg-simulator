using System.Text;
using SimEngine.Contracts;
using SimEngine.Game.Population;
using SimEngine.Game.Worlds;

namespace SimEngine.Client;

/// <summary>Local, UI-owned spatial index. Only distribution changes rebuild the fitted source weights.</summary>
public sealed class CampaignPopulation(PopulationGrid grid)
{
    private DemographicView? _view;
    private readonly Dictionary<long, PopulationDistribution> _groups = [];
    private readonly Dictionary<(int East, int North), long> _counts = [];

    public IReadOnlyDictionary<(int East, int North), long> Counts => _counts;

    public bool Update(DemographicView view)
    {
        if (ReferenceEquals(view, _view))
            return false;
        var rebuild = !ReferenceEquals(_view?.Tiles, view.Tiles) || _view.Groups.Count != view.Groups.Count ||
            view.Groups.Values.Any(g => !_view.Groups.TryGetValue(g.Id, out var previous) ||
                previous.BaselineProvince != g.BaselineProvince);
        if (rebuild)
            Rebuild(view);

        var changed = rebuild;
        foreach (var group in view.Groups.Values)
        {
            var distribution = _groups[group.Id];
            var total = group.Ages.Sum();
            if (!rebuild && distribution.Total == total)
                continue;
            if (!rebuild)
                foreach (var square in distribution.Squares())
                    _counts[(square.East, square.North)] -= square.Residents;
            distribution = distribution.WithTotal(total);
            _groups[group.Id] = distribution;
            foreach (var square in distribution.Squares())
            {
                var key = (square.East, square.North);
                _counts[key] = checked(_counts.GetValueOrDefault(key) + square.Residents);
            }
            changed = true;
        }
        _view = view;
        return changed;
    }

    private void Rebuild(DemographicView view)
    {
        var defaults = view.Groups.Values.Where(g => g.BaselineProvince.HasValue)
            .ToDictionary(g => g.BaselineProvince!.Value, g => g.Id);
        var overrides = view.Tiles.Values.SelectMany(t => t.Cells).ToDictionary(c => c.Source);
        var sources = new Dictionary<long, List<(int Id, int East, int North, long Weight)>>();
        foreach (var id in view.Groups.Keys)
            sources.Add(id, []);
        foreach (var cell in grid.Assignments)
        {
            var id = (cell.SourceEast << 16) | cell.SourceNorth;
            var source = overrides.GetValueOrDefault(id,
                new PopulationOverride(id, defaults.GetValueOrDefault((int)cell.ProvinceId), cell.Residents));
            if (source.Group != 0)
                sources[source.Group].Add((id, (int)cell.EastKm, (int)cell.NorthKm, source.Weight));
        }
        foreach (var (id, source) in overrides)
            if (id < 0 && source.Group != 0)
                sources[source.Group].Add((id, ~id >> 16, ~id & ushort.MaxValue, source.Weight));

        _counts.Clear();
        _groups.Clear();
        foreach (var (id, cells) in sources)
            _groups.Add(id, PopulationDistribution.FromWeights(cells));
    }

    public string Inspect(double longitude, double latitude)
    {
        var (x, y) = PopulationGrid.Project(longitude, latitude);
        var key = ((int)Math.Floor(x), (int)Math.Floor(y));
        var text = new StringBuilder();
        text.Append($"Cell {key.Item1},{key.Item2}   {grid.Year} baseline: {grid.Cells.GetValueOrDefault(key):N0}");
        if (_view == null)
            return text.ToString();
        text.Append($"   Campaign: {_counts.GetValueOrDefault(key):N0}");
        foreach (var group in _view.Groups.Values.OrderBy(g => g.Id))
        {
            var residents = _groups[group.Id].ResidentsAt(key.Item1, key.Item2);
            if (residents == 0)
                continue;
            var occupied = group.Controller != group.Owner;
            var status = group.IntegrationMonthsRemaining is { } months
                ? $"integration {(occupied ? "paused" : "active")}, {months} months left"
                : occupied ? "occupied" : "local";
            text.Append($"\n{residents:N0} residents   Province {group.Province} ({group.Owner})   Controller {group.Controller}   {status}");
            text.Append($"\nGroup {group.Id} age estimate ({group.Ages.Sum():N0} people, not cell ages)");
            var bands = group.Ages.Chunk(10).Select(b => b.Sum()).ToArray();
            var peak = bands.Max();
            for (var i = bands.Length - 1; i >= 0; i--)
            {
                var label = i == 10 ? "100+" : $"{10 * i}-{10 * i + 9}";
                var width = (int)Math.Round(20d * bands[i] / peak);
                text.Append($"\n{label,5}   {bands[i],9:N0}   {new string('#', width)}");
            }
        }
        return text.ToString();
    }
}
