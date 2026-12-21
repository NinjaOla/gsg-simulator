namespace SimEngine.Game.Weather;

// Damped gravity-wave adjustment of the thermal pressure proxy. Solve
// p - div(L^2 grad p) = thermal anomaly, split into latitude and longitude passes.
internal sealed class PlanetaryPressure
{
    private readonly record struct Row(double North, double South, double Zonal, double Period);
    private readonly Row[] _rows;
    private readonly int _columns;
    internal double[] AnomalyPa { get; }

    internal PlanetaryPressure(BodyMap body)
    {
        var planet = body.Planet!;
        double radius = planet.RadiusKm * 1000d;
        _columns = body.Columns;
        _rows = new Row[body.Cells.Length / _columns];
        AnomalyPa = new double[body.Cells.Length];
        double Latitude(int row) => body.Cells[row * _columns].LatitudeE6 * (Math.PI / 180e6);
        double LengthSquared(double latitude)
        {
            const double waveSpeed = 50, damping = 1d / 43200;
            double f = 2 * planet.SignedRotationRate * Math.Sin(latitude);
            return waveSpeed * waveSpeed / (f * f + damping * damping);
        }

        // Eliminate the northern neighbour in the spherical tridiagonal system.
        // Store convex interpolation weights to avoid subtracting large diagonal terms.
        double northFlux = 0, northEdge = Math.PI / 2;
        for (int row = 0; row < _rows.Length; row++)
        {
            double lat = Latitude(row);
            bool last = row == _rows.Length - 1;
            double southEdge = last ? -Math.PI / 2 : (lat + Latitude(row + 1)) / 2;
            double area = radius * radius * 2 * Math.Cos((northEdge + southEdge) / 2) * Math.Sin((northEdge - southEdge) / 2);
            double southFlux = last ? 0 : LengthSquared(southEdge) * Math.Cos(southEdge) / (lat - Latitude(row + 1));
            double diagonal = area + northFlux;
            double dx = Math.Tau * radius * Math.Cos(lat) / _columns;
            bool pole = Math.Abs(body.Cells[row * _columns].LatitudeE6) == 90_000_000;
            double gain = pole ? 0 : 2 / (1 + Math.Sqrt(1 + 4 * LengthSquared(lat) / (dx * dx)));
            _rows[row] = new(northFlux / diagonal, southFlux / (diagonal + southFlux), gain,
                1 - Math.Pow(1 - gain, _columns));
            northFlux = southFlux * diagonal / (diagonal + southFlux);
            northEdge = southEdge;
        }
    }

    internal void Adjust()
    {
        var p = AnomalyPa;
        for (int i = _columns; i < p.Length; i++)
            p[i] += _rows[i / _columns].North * (p[i - _columns] - p[i]);
        for (int i = p.Length - _columns - 1; i >= 0; i--)
            p[i] += _rows[i / _columns].South * (p[i + _columns] - p[i]);
        for (int row = 0; row < _rows.Length; row++)
        {
            var line = p.AsSpan(row * _columns, _columns);
            var weights = _rows[row];
            if (weights.Period == 0)
            {
                // Coincident longitudes at a pole.
                double sum = 0;
                foreach (double value in line) sum += value;
                line.Fill(sum / _columns);
                continue;
            }
            // Factor the cyclic second difference into two first-order recurrences.
            // Closing each recurrence over a full turn removes any seam boundary.
            Sweep(line, weights, 0, 1);
            Sweep(line, weights, _columns - 1, -1);
        }
    }

    private static void Sweep(Span<double> line, Row weights, int first, int step)
    {
        double start = line[first], offset = 0;
        for (int i = first; (uint)i < (uint)line.Length; i += step)
            offset += weights.Zonal * (line[i] - start - offset);
        double prior = start + offset / weights.Period;
        for (int i = first; (uint)i < (uint)line.Length; i += step)
        {
            prior += weights.Zonal * (line[i] - prior);
            line[i] = prior;
        }
    }
}
