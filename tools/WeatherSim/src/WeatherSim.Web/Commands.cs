using System.Globalization;
using WeatherSim.Geography;
using WeatherSim.Layers;

namespace WeatherSim.Web;

/// <summary>Typed commands, from the terminal the viewer runs in or from POST /api/command. Call with the simulation locked.</summary>
public static class Commands
{
    public const string Help = """
        quake LAT LON STRENGTH [DEPTH]   earthquake, magnitude 1 to 9.5, depth in km (20)    quake 3.3 96 9.1
        volcano NAME SIZE                eruption, size 2 to 8 (Pinatubo 1991 was a 6)       volcano krakatau 6
        volcano LAT LON SIZE             the same, anywhere                                  volcano 36.4 -113.1 5
        tsunami                          coasts with a tsunami on the way
        zones                            all zones with their chances
        volcanoes [ZONE OR NAME]         volcanoes that can erupt
        forecast MONTHS                  look ahead, 1 to 24 months; without a number: how far it is
        gpu [on|off]                     graphics card found, and whether it is used
        help                             this list
        South and west are negative.
        """;

    public static string Run(World w, string line)
    {
        var words = line.Replace(',', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return "";
        string rest = string.Join(' ', words[1..]);
        var numbers = words[1..].Select(Number).ToArray(); bool all = numbers.All(n => n != null);
        switch (words[0].ToLowerInvariant())
        {
            case "quake" or "earthquake":
                if (!all || numbers.Length is < 3 or > 4 || Outside(numbers) || numbers[2] is < 1 or > 9.5f) return "Use: quake LAT LON STRENGTH, for example: quake 3.3 96 9.1. Strength is 1 to 9.5.";
                var q = QuakeLayer.Strike(w, numbers[0]!.Value, numbers[1]!.Value, numbers[2]!.Value, numbers.Length == 4 ? Math.Clamp(numbers[3]!.Value, 0, 700) : 20);
                return $"Magnitude {T(q.Size)} at {Place(q.Lat, q.Lon)}{In(q.Zone)}. " + (q.Tsunami is { } t ? Describe(w, t)
                    : !w.Terrain.IsSea(q.Lat, q.Lon) ? "No tsunami: it struck on land, too far from the sea or too weak." : "No tsunami worth a warning: too weak, too deep or too far from any coast.");
            case "volcano" or "erupt" or "eruption":
                if (numbers.Length == 0 || numbers[^1] is not { } size || size is < 2 or > 8) return "Use: volcano NAME SIZE, for example: volcano krakatau 6. Size is 2 to 8.";
                Eruption e;
                if (all && numbers.Length == 3) { if (Outside(numbers)) return "Latitude is -90 to 90, longitude -180 to 180."; e = QuakeLayer.Erupt(w, numbers[0]!.Value, numbers[1]!.Value, (int)size); }
                else
                {
                    string name = string.Join(' ', words[1..^1]);
                    if (PlanetData.Earth.FindVolcano(name) is not { } v) return $"No volcano called \"{name}\". Type volcanoes for a list, or give latitude and longitude.";
                    e = QuakeLayer.Erupt(w, v, (int)size);
                }
                return $"{e.Volcano} erupts, size {e.Size}, at {Place(e.Lat, e.Lon)}{In(e.Zone)}. " + (e.Lasts == 0 ? "Too small to put ash in the wind." : $"It blows ash for {e.Lasts} hours. See the map \"Volcanic ash\".");
            case "tsunami" or "tsunamis":
                return w.Tsunamis.Count == 0 ? "No tsunami under way." : string.Join('\n', w.Tsunamis.Select(x => $"Magnitude {T(x.Quake.Size)} at {Place(x.Quake.Lat, x.Quake.Lon)}, {w.Clock.Hour - x.Quake.Hour} hours ago. " + Describe(w, x)));
            case "zones":
                return $"{"Zone",-32}{"Quake 6+",12}{"Largest",9}{"Eruption",13}{"Largest",9}\n" + string.Join('\n', PlanetData.Earth.Zones.Select(z =>
                    $"{z.Name,-32}{z.QuakePercent,10} %{T(z.LargestQuake),9}{(decimal)z.EruptionPercent,11} %{z.LargestEruption,9}{(z.RingOfFire ? "  ring of fire" : "")}")) + $"\nChances are per day, before the rate of {T(w.Options.QuakeRate)}. Random events are {(w.Options.Quakes ? "on" : "off")}.";
            case "volcanoes":
                var found = PlanetData.Earth.Volcanoes.Where(v => rest == "" || v.Zone.Name.Contains(rest, StringComparison.OrdinalIgnoreCase) || v.Name.Contains(rest, StringComparison.OrdinalIgnoreCase)).GroupBy(v => v.Zone.Name).ToList();
                return found.Count == 0 ? $"Nothing found for \"{rest}\"." : string.Join('\n', found.Select(g => $"{g.Key}: {string.Join(", ", g.Select(v => v.Name))}"));
            case "help" or "?": return Help;
            default: return $"Unknown command \"{words[0]}\". Type help for a list.";
        }
    }

    static string Describe(World w, Tsunami t)
    {
        long gone = w.Clock.Hour - t.Quake.Hour;
        var coming = t.Coasts.Where(c => c.Hours >= gone).ToList();
        if (coming.Count == 0) return "The tsunami has reached every coast.";
        var high = coming.MaxBy(c => c.Height); var last = coming.MaxBy(c => c.Hours);
        var bands = new[] { (10f, "10 m or more"), (3f, "3 to 10 m"), (1f, "1 to 3 m"), (0f, "less than 1 m") }; float above = float.MaxValue; var parts = new List<string>();
        foreach (var (from, text) in bands) { int n = coming.Count(c => c.Height >= from && c.Height < above); above = from; if (n > 0) parts.Add($"{n * 50:N0} km of coast {text}"); }
        return $"Tsunami: highest {T(high.Height)} m at {Place(high.Lat, high.Lon)} {(high.Hours - gone < 1 ? "within the hour" : $"in {T(high.Hours - gone)} hours")}. Still to come: roughly {string.Join(", ", parts)}. The last coast is reached in {T(last.Hours - gone)} hours.";
    }

    static bool Outside(float?[] n) => n[0] is < -90 or > 90 || n[1] is < -180 or > 360;
    static float? Number(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v) ? v : null;
    static string T(float v) => v.ToString("0.#", CultureInfo.InvariantCulture);
    static string In(string zone) => zone == "" ? "" : $" ({zone})";
    static string Place(float lat, float lon) => $"{T(MathF.Abs(lat))} {(lat < 0 ? "S" : "N")}, {T(MathF.Abs(lon))} {(lon < 0 ? "W" : "E")}";
}
