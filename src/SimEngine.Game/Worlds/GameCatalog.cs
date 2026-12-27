using System.Collections.Concurrent;
using SimEngine.Game.Packs;

namespace SimEngine.Game.Worlds;

/// <summary>An add-on the player can choose for a game.</summary>
public sealed record AddOnInfo(string Id, string Name, string Version);

/// <summary>The packs under one folder, and the games that can be made of them.</summary>
internal sealed class GameCatalog
{
    private readonly PackLibrary _library;
    private readonly ConcurrentDictionary<string, WorldAssetInfo> _withAddOns = new(StringComparer.Ordinal);

    /// <summary>Every playable pack by itself, in menu order.</summary>
    public IReadOnlyList<WorldAssetInfo> Games { get; }

    /// <summary>Packs that were left out, each with the reason.</summary>
    public IReadOnlyList<string> Problems { get; }

    public GameCatalog(string root)
    {
        _library = PackLibrary.Scan(root);
        var problems = _library.Broken.Select(b => b.Error).ToList();
        var games = new List<WorldAssetInfo>();
        foreach (var pack in InMenuOrder(p => p.Playable))
        {
            try
            {
                games.Add(new WorldAssetInfo(pack, _library.Resolve(pack.Id)));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                problems.Add($"{pack.Id}: {ex.Message}");
            }
        }
        Games = games.Count > 0 ? games
            : throw new InvalidDataException($"No playable pack in {root}. {string.Join(' ', problems)}");
        Problems = problems;
    }

    public WorldAssetInfo? Find(string id) => Games.FirstOrDefault(w => string.Equals(w.WorldId, id, StringComparison.Ordinal));

    /// <exception cref="InvalidDataException">An add-on is missing, broken, or does not fit.</exception>
    public WorldAssetInfo? Find(string id, IReadOnlyList<string> addOns)
    {
        if (Find(id) is not { } game || addOns.Count == 0) return Find(id);
        if (addOns.Distinct(StringComparer.Ordinal).Count() != addOns.Count)
            throw new InvalidDataException("An add-on is listed twice.");
        var key = $"{id}:{string.Join(',', addOns)}";
        if (_withAddOns.TryGetValue(key, out var known)) return known;
        var found = new WorldAssetInfo(_library.Packs[id], _library.Resolve(id, addOns), addOns);
        // Follow-ups between events can only be checked for the whole stack.
        _ = Narrative.EventCatalog.Load(found.EventFiles);
        return _withAddOns.GetOrAdd(key, found);
    }

    /// <summary>The add-ons that fit a game with <paramref name="chosen"/> already in it, including those.</summary>
    public IReadOnlyList<AddOnInfo> AddOnsFor(string id, IReadOnlyList<string> chosen)
    {
        var stack = _library.Resolve(id, chosen).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        return [.. InMenuOrder(p => p.Targets?.Any(stack.Contains) == true)
            .Select(p => new AddOnInfo(p.Id, p.Manifest.Name ?? p.Id, p.Manifest.Version))];
    }

    /// <summary>Keeps what still works of an earlier choice: packs can be removed or changed in the meantime.</summary>
    public IReadOnlyList<string> Usable(string id, IEnumerable<string> addOns)
    {
        var usable = new List<string>();
        foreach (var addOn in addOns.Where(a => !usable.Contains(a)))
        {
            try
            {
                _ = Find(id, [.. usable, addOn]);
                usable.Add(addOn);
            }
            catch (InvalidDataException)
            {
                // Left out: the menu shows what remains.
            }
        }
        return usable;
    }

    /// <summary>What one add-on changes in a game, on top of the add-ons before it.</summary>
    public IReadOnlyList<string> ChangesBy(string id, IReadOnlyList<string> chosen, string addOn)
    {
        var below = chosen.TakeWhile(a => a != addOn).ToArray();
        return PackChanges.Between(Find(id, below)!, Find(id, [.. below, addOn])!);
    }

    /// <summary>Names every pack that is missing here or has another version.</summary>
    /// <param name="packs">As in <see cref="WorldAssetInfo.PackVersions"/>.</param>
    public void Require(IEnumerable<string> packs)
    {
        var missing = new List<string>();
        foreach (var pack in packs)
        {
            var (id, version) = pack.Split('@', 2) is [var name, var number] ? (name, number) : (pack, "");
            var installed = _library.Packs.GetValueOrDefault(id)?.Manifest.Version;
            if (installed != version) missing.Add($"{id} {version} ({(installed == null ? "not installed" : $"you have {installed}")})");
        }
        if (missing.Count > 0) throw new InvalidDataException($"You need these packs: {string.Join(", ", missing)}.");
    }

    private IEnumerable<InstalledPack> InMenuOrder(Func<PackManifest, bool> filter) => _library.Packs.Values
        .Where(p => filter(p.Manifest)).OrderBy(p => p.Manifest.Order).ThenBy(p => p.Id, StringComparer.Ordinal);
}
