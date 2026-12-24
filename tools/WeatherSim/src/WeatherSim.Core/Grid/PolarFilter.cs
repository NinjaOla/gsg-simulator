using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Grid;

/// <summary>
/// Longitude lines crowd together near the poles, so cells there are only a few km wide and would demand a
/// tiny time step. Two east-west filters get around that, each stored as one symmetric convolution kernel per row:
///
///   Waves  slows short pressure waves (Arakawa-Lamb). Used on the east-west pressure force and mass flux, always
///          as a pair, so the energy one adds the other removes.
///   Detail drops wave numbers the wind could carry too far in one step. Rows within ~22 degrees of a pole only.
///          It is a clean cut-off, not a fade: that keeps the Coriolis force from doing work on the wind.
/// </summary>
public sealed class PolarFilter
{
    const float RefCos = 0.84f;             // rows poleward of ~33 degrees get the Waves filter
    const float MinResolved = 80_000f / Finer;      // m

    public static readonly PolarFilter Waves = new((j, sin) => Math.Min(1, MathF.Cos(Lat[j]) / RefCos / sin));
    public static readonly PolarFilter Detail = new((j, sin) => sin * MinResolved <= Dx[j] ? 1 : 0);

    internal float[]? Kernel(int j) => _kernels[j];
    readonly float[]?[] _kernels = new float[NY][];

    PolarFilter(Func<int, double, double> response)
    {
        for (int j = 0; j < NY; j++)
        {
            var keep = new double[NX / 2 + 1];
            for (int m = 1; m <= NX / 2; m++) keep[m] = m == 1 ? 1 : response(j, Math.Sin(Math.PI * m / NX));
            if (keep.Skip(1).All(x => x == 1)) continue;
            var k = new float[NX];
            for (int d = 0; d < NX; d++)
            {
                double s = 1;
                for (int m = 1; m <= NX / 2; m++) s += (m == NX / 2 ? 1 : 2) * keep[m] * Math.Cos(2 * Math.PI * m * d / NX);
                k[d] = (float)(s / NX);
            }
            _kernels[j] = k;
        }
    }

    /// <summary>Filters NX values in place, starting at <paramref name="start"/>.</summary>
    public void Apply(float[] a, int start, int j)
    {
        var kernel = _kernels[j];
        if (kernel == null) return;
        Span<float> ring = stackalloc float[3 * NX];            // three copies, so i - d and i + d never wrap
        var row = a.AsSpan(start, NX);
        row.CopyTo(ring); row.CopyTo(ring[NX..]); row.CopyTo(ring[(2 * NX)..]);
        ref float x = ref MemoryMarshal.GetReference(ring), y = ref MemoryMarshal.GetReference(row);
        ref float k = ref MemoryMarshal.GetArrayDataReference(kernel);
        int w = Vector<float>.Count;
        for (int i = 0; i < NX; i += 4 * w)
        {
            nuint at = (nuint)(NX + i), w1 = (nuint)w, w2 = 2 * w1, w3 = 3 * w1;
            var c = new Vector<float>(k);
            Vector<float> s0 = c * Vector.LoadUnsafe(ref x, at), s1 = c * Vector.LoadUnsafe(ref x, at + w1),
                          s2 = c * Vector.LoadUnsafe(ref x, at + w2), s3 = c * Vector.LoadUnsafe(ref x, at + w3);
            for (nuint d = 1; d < NX / 2; d++)                  // the kernel is symmetric: handle +d and -d together
            {
                c = new Vector<float>(Unsafe.Add(ref k, d));
                nuint p = at + d, m = at - d;
                s0 = Vector.MultiplyAddEstimate(c, Vector.LoadUnsafe(ref x, p) + Vector.LoadUnsafe(ref x, m), s0);
                s1 = Vector.MultiplyAddEstimate(c, Vector.LoadUnsafe(ref x, p + w1) + Vector.LoadUnsafe(ref x, m + w1), s1);
                s2 = Vector.MultiplyAddEstimate(c, Vector.LoadUnsafe(ref x, p + w2) + Vector.LoadUnsafe(ref x, m + w2), s2);
                s3 = Vector.MultiplyAddEstimate(c, Vector.LoadUnsafe(ref x, p + w3) + Vector.LoadUnsafe(ref x, m + w3), s3);
            }
            c = new Vector<float>(kernel[NX / 2]); at += NX / 2;
            (s0 + c * Vector.LoadUnsafe(ref x, at)).StoreUnsafe(ref y, (nuint)i);
            (s1 + c * Vector.LoadUnsafe(ref x, at + w1)).StoreUnsafe(ref y, (nuint)i + w1);
            (s2 + c * Vector.LoadUnsafe(ref x, at + w2)).StoreUnsafe(ref y, (nuint)i + w2);
            (s3 + c * Vector.LoadUnsafe(ref x, at + w3)).StoreUnsafe(ref y, (nuint)i + w3);
        }
    }
}
