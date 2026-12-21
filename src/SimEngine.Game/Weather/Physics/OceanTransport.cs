namespace SimEngine.Game.Weather;

public sealed class OceanLimitException(string message) : InvalidOperationException(message) { }

public readonly record struct OceanDiagnostics(int Steps, double PeakSpeedMs, double PeakStressPa,
    double PolewardWatts, double MaxVolumeResidualM, double HeatResidualJm2);

// Quasi-steady Stommel balance. A streamfunction at each wet corner makes every
// face flux a difference, so even a partially converged solve has zero divergence.
internal sealed class OceanTransport
{
    private const double Depth = 50, Seconds = 86400, Drag = 1 / (5 * Seconds);
    private readonly record struct Corner(int NW, int NE, int SW, int SE, int West, int North,
        double Dx, double Dy, double BetaOverDx);
    private readonly record struct Equation(double West, double East, double Vertical, double Forcing);
    private readonly record struct Face(int A, int B, int Positive, int Negative, double Width, int Pole);
    private readonly Corner[] _corners;
    private readonly Face[] _faces;
    private readonly int[] _water;
    internal ReadOnlySpan<int> Water => _water;
    private readonly double[] _area, _east, _north, _stress, _psi, _scratch, _flux, _out, _delta;
    private readonly Equation[] _equations;
    private readonly double _totalArea;
    private readonly int _sections;

    internal OceanTransport(BodyMap body)
    {
        var cells = body.Cells;
        int n = cells.Length, cols = body.Columns;
        var planet = body.Planet!;
        double radius = planet.RadiusKm * 1000d;
        bool Wet(int i) => cells[i].Physical!.LandFractionE6 == 0;
        int East(int i) => i % cols == cols - 1 ? i + 1 - cols : i + 1;
        double Latitude(int i) => cells[i].LatitudeE6 * Math.PI / 180e6;
        _water = [.. Enumerable.Range(0, n).Where(Wet)];
        _area = [.. cells.Select(c => (double)c.AreaM2)];
        _totalArea = _water.Sum(i => _area[i]);
        _east = new double[n];
        _north = new double[n];
        _stress = new double[n];
        _equations = new Equation[n];
        _psi = new double[n + 1];
        _scratch = new double[n + 1];
        _out = new double[n];
        _delta = new double[n];
        var corners = new List<Corner>();
        var faces = new List<Face>();
        var sections = new HashSet<int>();
        // Corner i is southeast of cell i. Missing corners (including the pole sentinel n) stay zero.
        foreach (int i in _water)
        {
            int e = East(i), s = i + cols, w = i % cols == 0 ? i + cols - 1 : i - 1;
            double width = Math.Tau * radius * Math.Cos(Latitude(i)) / cols;
            if (Wet(e)) faces.Add(new(i, e, i, i < cols ? n : i - cols, _area[i] / width, 0));
            if (s >= n || !Wet(s)) continue;
            double lat = (Latitude(i) + Latitude(s)) / 2;
            double dx = Math.Tau * radius * Math.Cos(lat) / cols;
            double dy = radius * (Latitude(i) - Latitude(s));
            faces.Add(new(i, s, w, i, dx, -Math.Sign(lat)));
            if (lat != 0) sections.Add(i / cols);
            if (!Wet(e) || !Wet(e + cols)) continue;
            // r Laplacian(psi) + beta d(psi)/dx = curl(stress)/rho. Upwind the beta term.
            double beta = 2 * planet.SignedRotationRate * Math.Cos(lat) / radius;
            corners.Add(new(i, e, s, e + cols, w, i < cols ? n : i - cols, dx, dy, beta / dx));
        }
        _corners = [.. corners];
        _faces = [.. faces];
        _sections = sections.Count;
        _flux = new double[_faces.Length];
    }

    internal OceanDiagnostics Advance(ReadOnlySpan<AirReading> air, HeatStores[] stores)
    {
        if (_corners.Length == 0) return default;
        double stress = 0;
        foreach (int i in _water)
        {
            double u = air[i].EastMs10 / 10d, v = air[i].NorthMs10 / 10d;
            double speed = Math.Sqrt(u * u + v * v);
            double factor = 1.2 * 0.0013 * speed;
            _stress[i] = factor * speed;
            stress = Math.Max(stress, _stress[i]);
            _east[i] = factor * u;
            _north[i] = factor * v;
        }
        foreach (ref readonly var c in _corners.AsSpan())
        {
            double dv = (_north[c.NE] - _north[c.NW] + _north[c.SE] - _north[c.SW]) / (2 * c.Dx);
            double du = (_east[c.NW] - _east[c.SW] + _east[c.NE] - _east[c.SE]) / (2 * c.Dy);
            // Linearize quadratic drag around the local stress-balance speed, rho*Cd*U^2 = tau.
            double tau = (_stress[c.NW] + _stress[c.NE] + _stress[c.SW] + _stress[c.SE]) / 4;
            double drag = Drag + Math.Sqrt(0.0025 * tau / 1025) / Depth;
            double west = drag / (c.Dx * c.Dx) + Math.Max(0, -c.BetaOverDx);
            double east = drag / (c.Dx * c.Dx) + Math.Max(0, c.BetaOverDx);
            double vertical = drag / (c.Dy * c.Dy);
            double scale = 1 / (west + east + 2 * vertical);
            _equations[c.NW] = new(west * scale, east * scale, vertical * scale, (du - dv) * scale / 1025);
        }
        Array.Clear(_psi);
        var current = _psi;
        var next = _scratch;
        for (int pass = 0; pass < 12; pass++)
        {
            foreach (ref readonly var c in _corners.AsSpan())
            {
                ref readonly var eq = ref _equations[c.NW];
                next[c.NW] = eq.West * current[c.West] + eq.East * current[c.NE] +
                    eq.Vertical * (current[c.SW] + current[c.North]) + eq.Forcing;
            }
            (current, next) = (next, current);
        }

        Array.Clear(_out);
        Array.Clear(_delta);
        double peak = 0, maxFraction = 0, volumeResidual = 0;
        for (int k = 0; k < _faces.Length; k++)
        {
            ref readonly var face = ref _faces[k];
            double flow = current[face.Positive] - current[face.Negative]; // m3/s
            peak = Math.Max(peak, Math.Abs(flow) / (Depth * face.Width));
            double volume = _flux[k] = flow * Seconds;
            _out[volume >= 0 ? face.A : face.B] += Math.Abs(volume);
            _delta[face.A] -= volume;
            _delta[face.B] += volume;
        }
        int limiting = _water[0];
        foreach (int i in _water)
        {
            double fraction = _out[i] / (Depth * _area[i]);
            if (fraction > maxFraction) limiting = i;
            maxFraction = Math.Max(maxFraction, fraction);
            volumeResidual = Math.Max(volumeResidual, Math.Abs(_delta[i]) / _area[i]);
        }
        if (!double.IsFinite(maxFraction) || maxFraction > 64)
            throw new OceanLimitException($"Ocean transport exceeds 64 steps: turnover={maxFraction:F2}, " +
                $"index={limiting}, area={_area[limiting]:F0} m2, wind={air[limiting]}, peak={peak:F2} m/s, peak stress={stress:F2} Pa.");
        int steps = Math.Max(1, (int)Math.Ceiling(maxFraction));
        double poleward = 0, residual = 0;
        for (int step = 0; step < steps; step++)
        {
            Array.Clear(_delta);
            for (int k = 0; k < _faces.Length; k++)
            {
                ref readonly var face = ref _faces[k];
                double volume = _flux[k] / steps;
                double joules = volume * stores[volume >= 0 ? face.A : face.B].Water / Depth;
                _delta[face.A] -= joules;
                _delta[face.B] += joules;
                poleward += face.Pole * joules;
            }
            foreach (int i in _water)
            {
                double opening = stores[i].Water;
                double closing = opening + _delta[i] / _area[i];
                stores[i] = stores[i] with { Water = closing };
                residual += (closing - opening) * _area[i];
            }
        }
        return new(steps, peak, stress, poleward / (Math.Max(1, _sections) * Seconds), volumeResidual, residual / _totalArea);
    }
}
