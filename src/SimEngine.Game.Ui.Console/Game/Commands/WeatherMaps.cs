using System.Globalization;
using System.Text;
using SimEngine.Client;
using Spectre.Console;
using WeatherSim.Geography;
using WeatherSim.Maps;

namespace SimEngine.Game.Ui.Console.Game.Commands;

/// <summary>
/// The maps of a game with simulated weather, drawn in the terminal: the same picture as in the other viewers, with two
/// pixels in every character.
/// </summary>
internal static class WeatherMaps
{
    internal const string Usage = "weather maps | weather map [map] [x<zoom>] [province | lat lon] | weather at <province | lat lon>";
    private const int MaxZoom = 24;
    private const string Shades = " .:-=+*#%@";

    /// <summary>What to look at: a layer, how close, and around which place.</summary>
    internal sealed record View(MapLayer Layer, float Zoom, (float Lat, float Lon)? Place, string? PlaceName);

    public static bool Handles(string[] args) => args.Length > 0 && args[0].ToLowerInvariant() is "map" or "maps" or "at";

    public static void Execute(GameSession session, string[] args)
    {
        if (!session.State.SimulatedWeather)
        {
            AnsiConsole.WriteLine("Weather maps need a game with simulated weather. Choose it when you create a game.");
            return;
        }

        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "maps":
                    List();
                    break;
                case "at":
                    ShowPlace(session, args[1..]);
                    break;
                default:
                    ShowMap(session, args[1..]);
                    break;
            }
        }
        catch (Exception ex) when (ex is RemoteRequestException or IOException or TimeoutException or InvalidDataException)
        {
            AnsiConsole.MarkupLine($"[red]No weather from the server:[/] {Markup.Escape(ex.Message)}");
        }
    }

    private static void List()
    {
        foreach (var group in MapLayer.All.GroupBy(l => l.Group))
        {
            AnsiConsole.MarkupLine($"[bold]{Markup.Escape(group.Key)}[/]");
            foreach (var layer in group) AnsiConsole.MarkupLine($"  [yellow]{layer.Id,-12}[/] {Markup.Escape(layer.Title)}");
        }
        AnsiConsole.MarkupLine("[dim]Examples: weather map rain   weather map wind x4 Bergen   weather at 60 5[/]");
    }

    /// <summary>Null, with an explanation in <paramref name="problem"/>, if the words make no sense.</summary>
    internal static View? Parse(string[] args, Func<string, (string Name, float Lat, float Lon)?> findProvince, out string problem)
    {
        problem = "";
        var layer = MapLayer.All[0];
        var rest = args.ToList();
        if (rest.Count > 0 && MapLayer.Search(rest[0]) is { } found)
        {
            layer = found;
            rest.RemoveAt(0);
        }
        float? zoom = null;
        var at = rest.FindIndex(w => w.Length > 1 && w[0] is 'x' or 'X' && float.TryParse(w.AsSpan(1), NumberStyles.Float, CultureInfo.InvariantCulture, out _));
        if (at >= 0)
        {
            zoom = float.Parse(rest[at].AsSpan(1), CultureInfo.InvariantCulture);
            if (!(zoom is >= 1 and <= MaxZoom))
            {
                problem = $"Zoom goes from x1 to x{MaxZoom}.";
                return null;
            }
            rest.RemoveAt(at);
        }
        if (rest.Count == 0) return new View(layer, zoom ?? 1, null, null);
        if (FindPlace([.. rest], findProvince, out problem) is not { } place) return null;
        return new View(layer, zoom ?? 5, (place.Lat, place.Lon), place.Name);
    }

    internal static (string? Name, float Lat, float Lon)? FindPlace(string[] words, Func<string, (string Name, float Lat, float Lon)?> findProvince, out string problem)
    {
        problem = "";
        if (words.Length == 2 && float.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) &&
            float.TryParse(words[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
        {
            if (lat is >= -90 and <= 90 && lon is >= -180 and <= 180) return (null, lat, lon);
            problem = "Latitude goes from -90 to 90 and longitude from -180 to 180.";
            return null;
        }
        var query = string.Join(' ', words);
        if (query.Length > 0 && findProvince(query) is { } found) return found;
        problem = query.Length == 0 ? $"Usage: {Usage}" : $"No map or province found: {query}. Type weather maps for the maps.";
        return null;
    }

    private static (string, float, float)? Province(GameSession session, string query) =>
        ProvinceCommand.FindProvince(session, query) is { } found
            ? (found.Item2.Name, found.Item2.CentroidLatE6 / 1e6f, found.Item2.CentroidLonE6 / 1e6f)
            : null;

    private static void ShowMap(GameSession session, string[] args)
    {
        if (Parse(args, q => Province(session, q), out var problem) is not { } view)
        {
            AnsiConsole.WriteLine(problem);
            return;
        }

        // Console host is sync throughout; blocking here is safe (no sync context).
        var frame = session.Session.GetWeatherMapAsync(view.Layer.Id).GetAwaiter().GetResult();
        // The command itself, the title, the scale and one line about the place.
        var rows = Math.Max(10, AnsiConsole.Profile.Height - 4);
        AnsiConsole.MarkupLine($"[bold]{Markup.Escape(view.Layer.Title)}[/]   {frame.Head.Time:yyyy-MM-dd HH:mm} UTC   " +
            string.Create(CultureInfo.InvariantCulture, $"[dim]world average {frame.Head.MeanTemperature:F1} °C, {frame.Head.MeanRain:F1} mm/day[/]"));
        AnsiConsole.Write(Draw(frame, view, AnsiConsole.Profile.Width, rows, AnsiConsole.Profile.Capabilities.ColorSystem != ColorSystem.NoColors,
            session.World.Environment?.SimulatedWeather?.Planet));
        AnsiConsole.Write(Legend(view.Layer));
        if (view.Place is { } p)
            AnsiConsole.WriteLine($"+ {view.PlaceName ?? PlaceText.Position(p.Lat, p.Lon)}: {frame.Describe(p.Lat, p.Lon)}");
        else if (frame.Head.Storms.Length > 0 && !view.Layer.Slow)
            AnsiConsole.WriteLine("Storms: " + string.Join("; ", frame.Head.Storms.Select(s => string.Create(CultureInfo.InvariantCulture,
                $"{s.Name} {(s.Category > 0 ? "category " + s.Category : "tropical storm")} {s.Wind:F0} m/s at {PlaceText.Position(s.Lat, s.Lon)}"))));
        else if (view.Layer.Id is "quake" or "ash")
            AnsiConsole.WriteLine(Unrest(frame.Head));
    }

    private static string Unrest(MapHeader head) => string.Create(CultureInfo.InvariantCulture,
        $"Last 30 days: {head.Quakes.Length} quakes") +
        (head.Quakes.MaxBy(q => q.Size) is { } q ? string.Create(CultureInfo.InvariantCulture, $", strongest {q.Size:F1} at {PlaceText.Position(q.Lat, q.Lon)}") : "") +
        string.Concat(head.Eruptions.Where(e => e.Blowing).Select(e => $"; {e.Name} is erupting"));

    /// <summary>The map as characters: the upper half of each has its own colour, so pixels are square.</summary>
    internal static Paragraph Draw(MapFrame frame, View view, int columns, int rows, bool colors, PlanetData? planet = null)
    {
        var width = Math.Max(16, Math.Min(columns, rows * 4));
        var height = Math.Max(8, width / 4 * 2);
        width = height * 2;
        var span = 360 / view.Zoom;
        var (lat, lon) = view.Place ?? (0, 0);
        var south = Math.Clamp(lat - span / 4, -90, 90 - span / 2);
        var look = new MapLook { West = lon - span / 2, Span = span, South = south, North = Math.Min(90, south + span / 2) };
        var painter = new MapPainter(width, height, planet);
        var signs = painter.Paint(frame, look);

        var letters = new Dictionary<(int, int), (char Letter, Color? Color)>();
        void Write(float atLat, float atLon, string text, Color? color)
        {
            if (!painter.Locate(atLat, atLon, out var x, out var y)) return;
            for (var i = 0; i < text.Length; i++) letters[((int)(x * width) + i, (int)(y * height) / 2)] = (text[i], color);
        }
        if (view.Layer.Id is "wind" or "current")
        {
            for (var y = 1; y < height / 2; y += 2)
                for (var x = 2; x < width; x += 4)
                {
                    var (east, north) = frame.FlowAt(look.North - (2 * y + 1) * span / width, look.West + (x + 0.5f) * span / width);
                    if (MathF.Sqrt(east * east + north * north) >= (frame.Head.Flow == "sea" ? 0.03f : 2)) letters[(x, y)] = (Arrow(east, north), null);
                }
        }
        foreach (var sign in signs)
            Write(sign.Lat, sign.Lon, sign.Text, sign.Kind switch { MapSignKind.High => new Color(31, 95, 168), MapSignKind.Low => new Color(184, 56, 42), _ => new Color(255, 255, 255) });
        // The poles themselves are the edge of the picture, not a part of it.
        if (view.Place is { } place) Write(Math.Clamp(place.Lat, -89.99f, 89.99f), place.Lon, "+", null);

        var map = new Paragraph();
        var run = new StringBuilder();
        Style? style = null;
        for (var row = 0; row < height / 2; row++)
        {
            for (var column = 0; column < width; column++)
            {
                MapColor upper = painter.Pixels[2 * row * width + column], lower = painter.Pixels[(2 * row + 1) * width + column];
                char letter;
                Style next;
                if (letters.TryGetValue((column, row), out var sign))
                {
                    letter = sign.Letter;
                    var light = upper.R + upper.G + upper.B > 330;
                    next = !colors ? Style.Plain : new Style(sign.Color ?? (light ? new Color(0, 0, 0) : new Color(255, 255, 255)), Rgb(upper), Decoration.Bold);
                }
                else if (colors)
                {
                    letter = '▀';
                    next = new Style(Rgb(upper), Rgb(lower));
                }
                else
                {
                    var value = frame.Value(look.North - (2 * row + 1) * span / width, look.West + (column + 0.5f) * span / width);
                    letter = float.IsNaN(value) ? ' ' : Shades[(int)(view.Layer.Position(value) * (Shades.Length - 1))];
                    next = Style.Plain;
                }
                if (style is not null && !next.Equals(style))
                {
                    map.Append(run.ToString(), style);
                    run.Clear();
                }
                style = next;
                run.Append(letter);
            }
            map.Append(run.ToString(), style);
            run.Clear();
            style = null;
            map.Append("\n");
        }
        return map;
    }

    private static char Arrow(float east, float north) => "→↗↑↖←↙↓↘"[(int)MathF.Round((MathF.Atan2(north, east) / MathF.Tau * 8 + 8) % 8) % 8];

    private static Color Rgb(MapColor c) => new(c.R, c.G, c.B);

    private static Paragraph Legend(MapLayer layer)
    {
        var line = new Paragraph();
        if (layer.Keys.Length > 0)
        {
            foreach (var (color, text) in layer.Keys) line.Append("██ ", new Style(Rgb(layer.Color(color == layer.Keys[0].Color ? 2 : 1)))).Append(text + "   ");
            return line.Append("\n");
        }
        for (var i = 0; i < layer.Ticks.Length; i++)
        {
            line.Append(layer.TickText(layer.Ticks[i]) + " ");
            if (i + 1 == layer.Ticks.Length) break;
            float from = layer.Position(layer.Ticks[i]), to = layer.Position(layer.Ticks[i + 1]);
            for (var k = 0; k < 8; k++)
            {
                var c = layer.Scale(from + (to - from) * (k + 0.5f) / 8);
                line.Append("█", new Style(Rgb(c)));
            }
            line.Append(" ");
        }
        return line.Append(layer.Unit + "\n");
    }

    private static void ShowPlace(GameSession session, string[] args)
    {
        if (FindPlace(args, q => Province(session, q), out var problem) is not { } place)
        {
            AnsiConsole.WriteLine(problem);
            return;
        }
        Report(session.Session.GetWeatherPlaceAsync(place.Lat, place.Lon).GetAwaiter().GetResult(), place.Name);
    }

    internal static void Report(PlaceReport place, string? name)
    {
        AnsiConsole.MarkupLine($"[bold]{Markup.Escape(name ?? PlaceText.Position(place.Lat, place.Lon))}[/]   [dim]{Markup.Escape(place.Subtitle())}[/]");
        foreach (var pair in place.Now().Chunk(2))
            AnsiConsole.MarkupLine(string.Concat(pair.Select(p => $"[dim]{p.Name,-14}[/]{Markup.Escape(p.Value),-30}")));
        AnsiConsole.WriteLine(place.Year());
        if (!place.HasYear) return;
        AnsiConsole.MarkupLine("[dim]              " + string.Concat("Jan Feb Mar Apr May Jun Jul Aug Sep Oct Nov Dec".Split(' ').Select(m => $"{m,6}")) + "[/]");
        AnsiConsole.WriteLine("Air, °C       " + string.Concat(place.MonthlyT.Select(t => string.Create(CultureInfo.InvariantCulture, $"{t,6:F1}"))));
        AnsiConsole.WriteLine("Rain, mm/day  " + string.Concat(place.MonthlyRain.Select(r => string.Create(CultureInfo.InvariantCulture, $"{r,6:F1}"))));
        var top = Math.Max(2, place.MonthlyRain.Max());
        AnsiConsole.MarkupLine("              [blue]" + string.Concat(place.MonthlyRain.Select(r => "     " + "▁▂▃▄▅▆▇█"[(int)(Math.Clamp(r / top, 0, 1) * 7)])) + "[/]");
    }
}
