using SimEngine.Game.Worlds;
using Stride.Core.Mathematics;
using Stride.Graphics;

namespace SimEngine.Game.Ui.Stride;

internal sealed class PopulationSurface
{
    private readonly PopulationGrid _grid;
    private readonly int _west, _south, _width, _height;

    public PopulationSurface(PopulationGrid grid)
    {
        _grid = grid;
        // Leave an empty texel on each side for land outside the census extent.
        _west = grid.Cells.Keys.Min(c => c.East) - 1;
        _south = grid.Cells.Keys.Min(c => c.North) - 1;
        _width = grid.Cells.Keys.Max(c => c.East) - _west + 2;
        _height = grid.Cells.Keys.Max(c => c.North) - _south + 2;
        if (_width is < 1 or > 8192 || _height is < 1 or > 8192)
            throw new InvalidDataException("Population texture exceeds the regional grid limit.");
    }

    public Vector2 Uv(double longitude, double latitude)
    {
        var (east, north) = PopulationGrid.Project(longitude, latitude);
        return new((float)((east - _west) / _width), (float)((north - _south) / _height));
    }

    public Texture CreateTexture(GraphicsDevice device)
    {
        var pixels = new Color[_width * _height];
        Array.Fill(pixels, new Color(40, 55, 70));
        foreach (var ((east, north), count) in _grid.Cells)
            pixels[(north - _south) * _width + east - _west] = count switch
            {
                < 10 => new Color(50, 148, 162),
                < 100 => new Color(101, 207, 149),
                < 1000 => new Color(250, 222, 97),
                _ => new Color(255, 105, 65),
            };
        return Texture.New2D(device, _width, _height, PixelFormat.R8G8B8A8_UNorm_SRgb, pixels);
    }
}
