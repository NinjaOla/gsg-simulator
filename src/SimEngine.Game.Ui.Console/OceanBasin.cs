namespace SimEngine.Game.Ui.Console;

// Closed square cells, indexed west to east and then south to north. The outer ring is land.
internal sealed class OceanBasin
{
    internal const int Width = 26, Height = 18;
    internal const double Spacing = 200_000, Depth = 50, Day = 86400;
    private const double Density = 1025, HeatCapacity = Density * 3990;
    private const int Count = Width * Height;
    private readonly double[] _east = new double[Count], _north = new double[Count];
    private readonly double[] _height = new double[Count], _heat = new double[Count];
    private readonly double[] _dh = new double[Count], _dq = new double[Count];
    private readonly double[] _rotation = new double[Count], _stress = new double[Count];
    private readonly bool[] _wet = new bool[Count];
    private readonly double _gravity, _drag;
    internal int Steps { get; }
    internal double NorthJoules { get; private set; }
    internal int[] Water { get; }
    internal double HeightM(int i) => _height[i];
    internal double Temperature(int i) => _heat[i] / (Depth + _height[i]);
    internal double East(int i) => _east[i];
    internal double North(int i) => _north[i];
    internal double HeatJ => Water.Sum(i => _heat[i]) * HeatCapacity * Spacing * Spacing;
    internal bool Coastal(int i) => !_wet[i - 1] || !_wet[i + 1] || !_wet[i - Width] || !_wet[i + Width];

    internal OceanBasin(Func<int, int, bool> land, bool reverse = false, bool slow = false)
    {
        _gravity = slow ? 0.5 : 9.81;
        _drag = 1 / ((slow ? 2 : 5) * Day);
        for (int y = 1; y < Height - 1; y++)
        for (int x = 1; x < Width - 1; x++)
        {
            if (land(x, y)) continue;
            int i = y * Width + x;
            _wet[i] = true;
            _heat[i] = Depth * InitialC(i);
            double latitude = 30 * Math.PI / 180 + (y - 8.5) * Spacing / 6_371_000;
            _rotation[i] = (reverse ? -2 : 2) * 7.292115e-5 * Math.Sin(latitude);
            _stress[i] = -0.08 * Math.Cos(Math.PI * (y - 0.5) / (Height - 2));
        }
        Water = Enumerable.Range(0, Count).Where(i => _wet[i]).ToArray();
        double frequency = Math.Sqrt(2 * _gravity * Depth) / Spacing + _rotation.Max(f => Math.Abs(f));
        Steps = (int)Math.Ceiling(Day * frequency / 0.45);
    }

    internal static double InitialC(int i) => 28 - i / Width;

    internal void Advance(double windScale)
    {
        double dt = Day / Steps, damping = 1 / (1 + dt * _drag);
        for (int step = 0; step < Steps; step++)
        {
            // Staggered faces. Split Coriolis into two shears with transposed interpolation.
            foreach (int i in Water)
            {
                if (!_wet[i + 1]) continue;
                double v = (_north[i] + _north[i + 1] + _north[i - Width] + _north[i - Width + 1]) / 4;
                double pressure = _gravity * (_height[i] - _height[i + 1]) / Spacing;
                _east[i] = damping * (_east[i] + dt * (pressure + _rotation[i] * v + windScale * _stress[i] / (Density * Depth)));
            }
            foreach (int i in Water)
            {
                int j = i + Width;
                if (!_wet[j]) continue;
                double turn = (_rotation[i] * (_east[i] + _east[i - 1]) + _rotation[j] * (_east[j] + _east[j - 1])) / 4;
                _north[i] = damping * (_north[i] + dt * (_gravity * (_height[i] - _height[j]) / Spacing - turn));
            }
            foreach (int i in Water)
            {
                if (_wet[i + 1]) Transfer(i, i + 1, _east[i], dt);
                if (_wet[i + Width]) Transfer(i, i + Width, _north[i], dt);
            }
            foreach (int i in Water)
            {
                _height[i] += _dh[i];
                _heat[i] += _dq[i];
                _dh[i] = _dq[i] = 0;
                if (!double.IsFinite(_heat[i]) || Math.Abs(_height[i]) >= Depth)
                    throw new InvalidOperationException("Ocean left the linear shallow-water regime.");
            }
        }
    }

    private void Transfer(int i, int j, double speed, double dt)
    {
        double depth = speed * Depth * dt / Spacing;
        if (4 * Math.Abs(depth) > Depth + _height[depth >= 0 ? i : j])
            throw new InvalidOperationException("Ocean transport exceeded the donor budget per face.");
        double heat = depth * Temperature(depth >= 0 ? i : j);
        _dh[i] -= depth;
        _dh[j] += depth;
        _dq[i] -= heat;
        _dq[j] += heat;
        if (i / Width == Height / 2 - 1 && j / Width == Height / 2)
            NorthJoules += heat * HeatCapacity * Spacing * Spacing;
    }
}
