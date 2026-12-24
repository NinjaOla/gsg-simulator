using ILGPU;
using ILGPU.Algorithms;
using ILGPU.Runtime;
using ILGPU.Runtime.CPU;
using ILGPU.Runtime.Cuda;
using ILGPU.Runtime.OpenCL;

namespace WeatherSim.Compute;

/// <summary>
/// Looks for graphics cards. NVIDIA cards are used through CUDA; AMD and Intel through OpenCL. Both only need the normal graphics driver.
/// Without a card everything still works, on the CPU.
/// </summary>
public static class Gpu
{
    /// <summary>Name that picks ILGPU's stand-in card: it runs the same programs on the CPU. For testing without a card; far slower than the normal CPU code.</summary>
    public const string Test = "test";

    static readonly object Lock = new();
    static Context? _context;
    static string? _error;
    static readonly Dictionary<Device, Accelerator> Opened = [];

    static Context? Context
    {
        get
        {
            lock (Lock)
            {
                if (_context != null || _error != null) return _context;
                try { _context = Context.Create(b => b.AllAccelerators().EnableAlgorithms().Optimize(OptimizationLevel.O2)); }
                catch (Exception e) { _error = e.Message; }
                return _context;
            }
        }
    }

    /// <summary>Cards that can be used, the best one first.</summary>
    public static IReadOnlyList<string> Cards => [.. Found().Select(Describe)];
    public static bool Available => Found().Any();
    /// <summary>One line for a person: what was found, or why nothing was.</summary>
    public static string Summary => Cards is { Count: > 0 } cards ? "Graphics card: " + string.Join("; also ", cards) : _error != null ? $"No graphics card can be used ({_error})." : "No graphics card found that can be used.";

    static IEnumerable<Device> Found()
    {
        if (Context is not { } context) return [];
        bool cuda = context.Devices.Any(d => d is CudaDevice);
        return context.Devices.Where(d => d is CudaDevice || d is CLDevice c && (c.DeviceType & CLDeviceType.CL_DEVICE_TYPE_GPU) != 0 && !(cuda && c.Vendor == CLDeviceVendor.Nvidia))   // the same card seen twice
            .OrderByDescending(d => d is CudaDevice).ThenByDescending(d => (long)d.NumMultiprocessors * (d is CLDevice c ? c.ClockRate : ((CudaDevice)d).ClockRate));
    }

    static string Describe(Device d) => $"{d.Name.Trim()} ({(d is CudaDevice ? "CUDA" : "OpenCL")}, {d.MemorySize / 1e9:F0} GB)";

    /// <summary>The best card, or the first with this text in its name. Null with the reason if there is none.</summary>
    internal static Accelerator? Open(string name, out string note)
    {
        lock (Lock)
        {
            note = "";
            var found = Found().ToList();
            var device = name.Equals(Test, StringComparison.OrdinalIgnoreCase) ? Context?.Devices.FirstOrDefault(d => d is CPUDevice)
                : found.FirstOrDefault(d => name == "" || d.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (device == null) { note = found.Count > 0 ? $"No graphics card called \"{name}\". Found: {string.Join("; ", found.Select(Describe))}." : Summary; return null; }
            try
            {
                if (!Opened.TryGetValue(device, out var card)) Opened[device] = card = device.CreateAccelerator(Context!);
                note = device is CPUDevice ? "ILGPU's test device (runs on the CPU, slow)" : Describe(device);
                return card;
            }
            catch (Exception e) { note = $"{Describe(device)} did not start: {e.Message}"; return null; }
        }
    }
}
