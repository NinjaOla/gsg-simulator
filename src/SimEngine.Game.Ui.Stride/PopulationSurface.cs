using SimEngine.Game.Worlds;
using Stride.Core.Mathematics;
using Stride.Graphics;

namespace SimEngine.Game.Ui.Stride;

internal sealed class PopulationSurface
{
    private readonly PopulationGrid _grid;
    private readonly int _west, _south, _width, _height;
    private readonly record struct Slot(int Page, int X, int Y, WorldPopulationTiles.Tile Tile);
    private readonly Dictionary<(int West, int South), Slot> _slots = [];
    public int Pages { get; } = 1;

    public PopulationSurface(PopulationGrid grid)
    {
        _grid = grid;
        if (grid.Tiles is { } tiles)
        {
            // Pack only occupied degree tiles. The first texel is reserved for empty land.
            _width = _height = 4096;
            int x = 1, y = 0;
            foreach (var tile in tiles.All)
            {
                if (x + tile.Columns > _width)
                {
                    x = 0;
                    y += WorldPopulationTiles.Rows;
                    if (y + WorldPopulationTiles.Rows > _height)
                    {
                        Pages++;
                        y = 0;
                    }
                }
                _slots.Add((tile.West, tile.South), new(Pages - 1, x, y, tile));
                x += tile.Columns;
            }
            return;
        }
        // Leave an empty texel on each side for land outside the census extent.
        _west = grid.Cells.Keys.Min(c => c.East) - 1;
        _south = grid.Cells.Keys.Min(c => c.North) - 1;
        _width = grid.Cells.Keys.Max(c => c.East) - _west + 2;
        _height = grid.Cells.Keys.Max(c => c.North) - _south + 2;
        if (_width is < 1 or > 8192 || _height is < 1 or > 8192)
            throw new InvalidDataException("Population texture exceeds the regional grid limit.");
    }

    public int Page(int west, int south) => _slots.GetValueOrDefault((west, south)).Page;

    public Vector2 Uv(double longitude, double latitude, int west, int south)
    {
        if (_grid.Tiles != null)
        {
            if (!_slots.TryGetValue((west, south), out var slot)) return Vector2.Zero;
            // Use the triangle's tile even for vertices exactly on its north/east edge.
            return new((float)((slot.X + (longitude - west) * slot.Tile.Columns) / _width),
                (float)((slot.Y + (latitude - south) * WorldPopulationTiles.Rows) / _height));
        }
        var (east, north) = PopulationGrid.Project(longitude, latitude);
        return new((float)((east - _west) / _width), (float)((north - _south) / _height));
    }

    public Texture CreateTexture(GraphicsDevice device, int page)
    {
        var pixels = new Color[_width * _height];
        Array.Fill(pixels, Tint(0));
        foreach (var ((east, north), count) in _grid.Cells)
            pixels[(north - _south) * _width + east - _west] = Tint(count);
        if (_grid.Tiles != null)
        {
            var counts = new int[WorldPopulationTiles.Rows * WorldPopulationTiles.Rows];
            foreach (var slot in _slots.Values)
            {
                if (slot.Page != page) continue;
                slot.Tile.Read(counts);
                for (var y = 0; y < WorldPopulationTiles.Rows; y++)
                    for (var x = 0; x < slot.Tile.Columns; x++)
                        pixels[(slot.Y + y) * _width + slot.X + x] = Tint(counts[y * slot.Tile.Columns + x]);
            }
        }
        return Texture.New2D(device, _width, _height, PixelFormat.R8G8B8A8_UNorm_SRgb, pixels);
    }

    private static Color Tint(int count) => count switch
    {
        0 => new Color(40, 55, 70),
        < 10 => new Color(50, 148, 162),
        < 100 => new Color(101, 207, 149),
        < 1000 => new Color(250, 222, 97),
        _ => new Color(255, 105, 65),
    };
}
