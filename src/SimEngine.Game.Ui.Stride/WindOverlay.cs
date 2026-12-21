using SimEngine.Game.Weather;

namespace SimEngine.Game.Ui.Stride;

internal static class WindOverlay
{
    // Both textures start at longitude zero. The editor maps to its flat view after rasterization.
    internal static void Draw(int width, int height, ClimateCell cell, int east, int north, Action<int> mark)
    {
        if (east == 0 && north == 0) return;
        double speed = Math.Sqrt((double)east * east + (double)north * north);
        double x = cell.LongitudeE6 / 360e6 * width;
        double y = (90e6 - cell.LatitudeE6) / 180e6 * height;
        double dx = east / speed, dy = -north / speed;
        int radius = Math.Max(4, width / 100);
        int thickness = Math.Max(0, width / 900);
        void Dot(double along, double across)
        {
            int col = (int)Math.Round(x + along * dx - across * dy);
            int row = (int)Math.Round(y + along * dy + across * dx);
            for (int j = Math.Max(0, row - thickness); j <= Math.Min(height - 1, row + thickness); j++)
            for (int i = col - thickness; i <= col + thickness; i++)
                mark(j * width + (i + width) % width);
        }
        for (int k = -radius; k <= radius; k++) Dot(k, 0);
        for (int k = 1; k <= radius; k++)
        {
            Dot(radius - k * 0.65, k * 0.5);
            Dot(radius - k * 0.65, -k * 0.5);
        }
    }

    internal static string Crossing(AirCrossing edge, int flow, int uplift)
    {
        var direction = flow == 0 ? $"{edge.A}-{edge.B} still" : flow > 0 ? $"{edge.A} -> {edge.B}" : $"{edge.B} -> {edge.A}";
        return $"\n{direction}   block {edge.BlockPercent}%   transmitted {Math.Abs(flow) / 10m:F1}%   uplift {uplift / 10m:F1} mm";
    }
}
