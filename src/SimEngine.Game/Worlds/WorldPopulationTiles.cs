using System.IO.Compression;
using System.Runtime.InteropServices;

namespace SimEngine.Game.Worlds;

/// <summary>One-degree WorldPop tiles with fewer columns at higher latitudes.</summary>
public sealed class WorldPopulationTiles
{
    public const int Rows = 111;
    private readonly Dictionary<(int West, int South), Tile> _tiles = [];
    public IEnumerable<Tile> All => _tiles.Values;

    internal WorldPopulationTiles(BinaryReader input)
    {
        while (input.BaseStream.Position < input.BaseStream.Length)
        {
            int west = input.ReadInt16(), south = input.ReadSByte(), columns = input.ReadByte();
            var length = input.ReadUInt16();
            var data = input.ReadBytes(length);
            if (west is < -180 or >= 180 || south is < -90 or >= 90 || columns is < 1 or > Rows ||
                length == 0 || data.Length != length || !_tiles.TryAdd((west, south), new Tile(west, south, columns, data)))
                throw new InvalidDataException($"Invalid or duplicate population tile at {west},{south}.");
        }
        if (_tiles.Count == 0) throw new InvalidDataException("Empty world population grid.");
    }

    public sealed class Tile
    {
        private readonly byte[] _data;
        public int West { get; }
        public int South { get; }
        public int Columns { get; }

        internal Tile(int west, int south, int columns, byte[] data) =>
            (West, South, Columns, _data) = (west, south, columns, data);

        public void Read(Span<int> counts)
        {
            using var stream = new ZLibStream(new MemoryStream(_data), CompressionMode.Decompress);
            var cells = counts[..(Columns * Rows)];
            stream.ReadExactly(MemoryMarshal.AsBytes(cells));
            if (stream.ReadByte() != -1) throw new InvalidDataException("Oversized population tile.");
            if (!BitConverter.IsLittleEndian)
                foreach (ref var cell in cells) cell = System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(cell);
        }
    }

    private sealed record Selection(Tile Tile, int[] Counts);
    private volatile Selection? _selection;

    internal int? ResidentsAt(double longitude, double latitude)
    {
        if (longitude == 180) longitude = -180;
        var west = (int)Math.Floor(longitude);
        var south = (int)Math.Floor(latitude);
        if (!_tiles.TryGetValue((west, south), out var tile)) return null;
        var selection = _selection;
        if (selection?.Tile != tile)
        {
            var counts = new int[tile.Columns * Rows];
            tile.Read(counts);
            _selection = selection = new(tile, counts);
        }
        var x = (int)((longitude - west) * tile.Columns);
        var y = (int)((latitude - south) * Rows);
        var residents = selection.Counts[y * tile.Columns + x];
        return residents > 0 ? residents : null;
    }
}
