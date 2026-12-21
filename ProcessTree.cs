using System.Runtime.InteropServices;

namespace GpuTitle;

internal static class ProcessTree
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public uint Size, Usage, ProcessId;
        public nuint DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32FirstW(nint snapshot, ref Entry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32NextW(nint snapshot, ref Entry entry);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    public static Dictionary<uint, uint> Read()
    {
        var parents = new Dictionary<uint, uint>();
        nint snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot == -1) return parents;
        try
        {
            var entry = new Entry { Size = (uint)Marshal.SizeOf<Entry>() };
            if (!Process32FirstW(snapshot, ref entry)) return parents;
            do { parents[entry.ProcessId] = entry.ParentProcessId; }
            while (Process32NextW(snapshot, ref entry));
        }
        finally { CloseHandle(snapshot); }
        return parents;
    }

    public static uint? FindWindowOwner(uint pid, HashSet<uint> owners, Dictionary<uint, uint> parents, uint shellPid)
    {
        var visited = new HashSet<uint>();
        while (pid != 0 && visited.Add(pid))
        {
            if (owners.Contains(pid)) return pid;
            if (pid == shellPid) break;
            if (!parents.TryGetValue(pid, out pid)) break;
        }
        return null;
    }
}
