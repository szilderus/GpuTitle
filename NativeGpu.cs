using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace GpuTitle;

internal static class Adapters
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Luid { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Desc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public Luid AdapterLuid;
        public uint Flags;
    }

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid iid, out nint factory);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters(nint self, uint index, out nint adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc(nint self, out Desc desc);

    private static T Method<T>(nint obj, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size));

    public static bool IsSoftware(string luid, Dictionary<string, string> adapters) =>
        adapters.TryGetValue(luid, out var name) && name.StartsWith("Software renderer", StringComparison.Ordinal);

    public static string Label(string? luid, Dictionary<string, string> adapters, bool fallback)
    {
        string? actual = luid == null ? null : adapters.GetValueOrDefault(luid);
        if (actual != null && !actual.StartsWith("Software renderer", StringComparison.Ordinal)) return actual;
        bool hasGpuZero = adapters.Values.Any(name => name.StartsWith("GPU 0 ·", StringComparison.Ordinal));
        if (fallback && hasGpuZero)
            return actual == null ? "GPU 0 (estimated)" : "GPU 0 (software fallback)";
        return actual ?? (luid == null ? "GPU unknown" : $"Adapter {luid}");
    }

    public static Dictionary<string, string> Read()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        uint hardwareIndex = 0;
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        if (CreateDXGIFactory1(ref iid, out var factory) < 0) return result;
        try
        {
            var enumerate = Method<EnumAdapters>(factory, 12);
            for (uint index = 0; enumerate(factory, index, out var adapter) >= 0; index++)
            {
                try
                {
                    if (Method<GetDesc>(adapter, 10)(adapter, out var desc) >= 0)
                    {
                        var key = $"{unchecked((uint)desc.AdapterLuid.High):X8}:{desc.AdapterLuid.Low:X8}";
                        // DXGI may enumerate a software renderer alongside physical GPUs.
                        result[key] = (desc.Flags & 2) != 0
                            ? $"Software renderer · {desc.Description.Trim()}"
                            : $"GPU {hardwareIndex++} · {desc.Description.Trim()}";
                    }
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        return result;
    }
}

internal sealed class GpuCounters : IDisposable
{
    [StructLayout(LayoutKind.Explicit)]
    private struct Value
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public double Double;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Item { public nint Name; public Value Value; }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? source, nuint user, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(nint query, string path, nuint user, out nint counter);
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint size, out uint count, nint buffer);
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);

    private static readonly Regex Instance = new(@"pid_(\d+)_luid_0x([0-9a-f]+)_0x([0-9a-f]+)_phys_\d+_eng_\d+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private nint query, counter;
    public string? Error { get; private set; }

    public GpuCounters()
    {
        uint status = PdhOpenQueryW(null, 0, out query);
        if (status == 0) status = PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", 0, out counter);
        if (status != 0) Error = $"GPU counters unavailable (PDH 0x{status:X8}).";
        else PdhCollectQueryData(query);
    }

    public Dictionary<int, Dictionary<string, double>> Read()
    {
        var result = new Dictionary<int, Dictionary<string, double>>();
        if (Error != null || PdhCollectQueryData(query) != 0) return result;
        uint size = 0;
        const uint MoreData = 0x800007D2;
        uint status = PdhGetFormattedCounterArrayW(counter, 0x200, ref size, out _, 0);
        if (status != MoreData || size == 0) return result;
        nint buffer = Marshal.AllocHGlobal(checked((int)size));
        try
        {
            status = PdhGetFormattedCounterArrayW(counter, 0x200, ref size, out uint count, buffer);
            if (status != 0) return result;
            int stride = Marshal.SizeOf<Item>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<Item>(buffer + i * stride);
                if (item.Value.Status > 1 || item.Value.Double <= 0.1) continue;
                var match = Instance.Match(Marshal.PtrToStringUni(item.Name) ?? "");
                if (!match.Success || !int.TryParse(match.Groups[1].Value, out int pid)) continue;
                string luid = $"{Convert.ToUInt32(match.Groups[2].Value, 16):X8}:{Convert.ToUInt32(match.Groups[3].Value, 16):X8}";
                if (!result.TryGetValue(pid, out var engines)) result[pid] = engines = new();
                engines[luid] = Math.Max(engines.GetValueOrDefault(luid), item.Value.Double);
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return result;
    }

    public void Dispose()
    {
        if (query != 0) { PdhCloseQuery(query); query = 0; }
    }
}
