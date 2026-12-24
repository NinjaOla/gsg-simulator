namespace WeatherSim;

/// <summary>Physical constants and the handful of formulas every layer shares. SI units throughout.</summary>
public static class Physics
{
    public const float EarthRadius = 6.371e6f;
    public const float Omega = 7.2921e-5f;      // Earth's rotation, rad/s
    public const float Gravity = 9.81f;
    public const float SolarConstant = 1361f;   // W/m2
    public const float StefanBoltzmann = 5.67e-8f;
    public const float Rd = 287f;               // gas constant, dry air
    public const float Cp = 1004f;              // heat capacity of air
    public const float Kappa = Rd / Cp;
    public const float P0 = 1e5f;               // reference pressure for potential temperature
    public const float Lv = 2.5e6f;             // latent heat of evaporation
    public const float Lf = 3.34e5f;            // latent heat of fusion
    public const float Ls = Lv + Lf;            // latent heat of sublimation
    public const float RhoWater = 1025f;
    public const float CpWater = 3990f;
    public const float Freezing = 273.15f;
    public const float SeaFreezing = 271.35f;    // salt water; lakes freeze at Freezing

    /// <summary>Saturation specific humidity (kg water per kg air). This is why warm air rains more.</summary>
    public static float Qsat(float t, float p)
    {
        float e = 611.2f * MathF.Exp(17.67f * (t - 273.15f) / (t - 29.65f));
        e = MathF.Min(e, 0.4f * p);
        return 0.622f * e / (p - 0.378f * e);
    }

    /// <summary>d(qsat)/dT, given qsat.</summary>
    public static float DqsatDt(float t, float qs) => qs * 4302.6f / ((t - 29.65f) * (t - 29.65f));

    public static float Lerp(float a, float b, float t) => a + (b - a) * t;
    /// <summary>Use this in cell jobs: Math.Clamp does not run on a graphics card.</summary>
    public static float Clamp(float x, float low, float high) => x < low ? low : x > high ? high : x;
    public static float Saturate(float x) => x < 0 ? 0 : x > 1 ? 1 : x;
}
