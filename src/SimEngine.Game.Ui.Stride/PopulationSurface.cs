using SimEngine.Client;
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
    private CampaignPopulation? _campaign;
    private Color[]? _pixels;
    private Texture? _texture;
    private string? _inspection;
    private (double Longitude, double Latitude) _location;
    private DemographicView? _view;
    public bool Live => _campaign != null;
    public int Pages { get; } = 1;

    public PopulationSurface(PopulationGrid grid, DemographicView? view = null)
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
        var squares = grid.Cells.Keys.Concat(NewSquares(view));
        _west = squares.Min(c => c.East) - 1;
        _south = squares.Min(c => c.North) - 1;
        _width = squares.Max(c => c.East) - _west + 2;
        _height = squares.Max(c => c.North) - _south + 2;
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
        var texture = Texture.New2D(device, _width, _height, PixelFormat.R8G8B8A8_UNorm_SRgb, pixels);
        if (_grid.Assignments.Count != 0)
        {
            _pixels = pixels;
            _texture = texture;
        }
        return texture;
    }

    private static IEnumerable<(int East, int North)> NewSquares(DemographicView? view) =>
        view?.Tiles.Values.SelectMany(t => t.Cells).Where(c => c.Source < 0)
            .Select(c => (~c.Source >> 16, ~c.Source & ushort.MaxValue)) ?? [];

    public bool NeedsResize(DemographicView view) => !ReferenceEquals(view.Tiles, _view?.Tiles) &&
        NewSquares(view).Any(c => c.East <= _west || c.North <= _south ||
            c.East >= _west + _width - 1 || c.North >= _south + _height - 1);

    public void Update(CommandList commands, DemographicView view)
    {
        if (_pixels == null || _texture == null || ReferenceEquals(_view, view)) return;
        var previous = _view;
        _view = view;
        _inspection = null;
        _campaign ??= new(_grid);
        if (!_campaign.Update(view)) return;

        // Regional maps use a single texture. Upload only blocks whose colour bands changed.
        const int size = 32;
        var dirty = new HashSet<(int X, int Y)>();
        void Paint((int East, int North) cell)
        {
            var x = cell.East - _west;
            var y = cell.North - _south;
            var index = y * _width + x;
            var colour = Tint(_campaign.Counts.GetValueOrDefault(cell));
            if (_pixels[index] == colour) return;
            _pixels[index] = colour;
            dirty.Add((x / size * size, y / size * size));
        }
        foreach (var cell in _grid.Cells.Keys) Paint(cell);
        foreach (var cell in NewSquares(view)) Paint(cell);
        if (!ReferenceEquals(previous?.Tiles, view.Tiles))
            foreach (var cell in NewSquares(previous)) Paint(cell);

        var buffer = new Color[size * size];
        foreach (var (x, y) in dirty)
        {
            var width = Math.Min(size, _width - x);
            var height = Math.Min(size, _height - y);
            var block = width == size && height == size ? buffer : new Color[width * height];
            for (var row = 0; row < height; row++)
                Array.Copy(_pixels, (y + row) * _width + x, block, row * width, width);
            _texture.SetData(commands, block, 0, 0, new ResourceRegion(x, y, 0, x + width, y + height, 1));
        }
    }

    public string Inspect(double longitude, double latitude)
    {
        if (_location != (longitude, latitude) || _inspection == null)
        {
            _location = (longitude, latitude);
            _inspection = _campaign?.Inspect(longitude, latitude) ??
                (_grid.ResidentsAt(longitude, latitude) is { } count ? $"Selected cell: {count:N0}" : "No mapped residents");
        }
        return _inspection;
    }

    private static Color Tint(long count) => count switch
    {
        0 => new Color(40, 55, 70),
        < 10 => new Color(50, 148, 162),
        < 100 => new Color(101, 207, 149),
        < 1000 => new Color(250, 222, 97),
        _ => new Color(255, 105, 65),
    };
}
