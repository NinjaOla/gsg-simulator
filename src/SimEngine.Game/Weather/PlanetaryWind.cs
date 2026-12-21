using System.Numerics;

namespace SimEngine.Game.Weather;

internal readonly record struct WindVelocity(double East, double North);

// For z = east + i*north, dz/dt = acceleration - (drag + i*f)*z.
internal readonly struct PlanetaryWind
{
    private readonly Complex _decay, _response, _displacement;

    internal PlanetaryWind(double rotation, double latitude, double drag, double seconds = 86400)
    {
        var rate = new Complex((1 + 3 * drag) / 43200, 2 * rotation * Math.Sin(latitude * Math.PI / 180));
        _decay = Complex.Exp(-rate * seconds);
        _response = (1 - _decay) / rate;
        _displacement = (seconds - _response) / rate;
    }

    internal (double East, double North) Advance(ref WindVelocity velocity, double eastAcceleration, double northAcceleration)
    {
        var opening = new Complex(velocity.East, velocity.North);
        var acceleration = new Complex(eastAcceleration, northAcceleration);
        var end = opening * _decay + acceleration * _response;
        var metres = opening * _response + acceleration * _displacement;
        velocity = new(end.Real, end.Imaginary);
        return (metres.Real, metres.Imaginary);
    }
}
