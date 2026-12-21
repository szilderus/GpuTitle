using System.Runtime.InteropServices;

namespace GpuTitle;

internal readonly record struct BatteryReading(int? Percent, double? DischargeWatts);

internal static class BatteryMonitor
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemBatteryState
    {
        public byte AcOnLine, BatteryPresent, Charging, Discharging;
        public byte Spare1, Spare2, Spare3, Tag;
        public uint MaxCapacity, RemainingCapacity;
        public int Rate;
        public uint EstimatedTime, DefaultAlert1, DefaultAlert2;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    [DllImport("powrprof.dll")]
    private static extern uint CallNtPowerInformation(int level, nint input, uint inputLength,
        out SystemBatteryState output, uint outputLength);

    public static BatteryReading Read()
    {
        int? percent = null;
        if (GetSystemPowerStatus(out var status) && status.BatteryFlag != 128 &&
            status.BatteryFlag != 255 && status.BatteryLifePercent <= 100)
            percent = status.BatteryLifePercent;

        double? watts = null;
        // SystemBatteryState is information level 5. Rate is a signed value in mW.
        if (CallNtPowerInformation(5, 0, 0, out var state, (uint)Marshal.SizeOf<SystemBatteryState>()) == 0 &&
            state.BatteryPresent != 0 && state.Discharging != 0 &&
            state.Rate < 0 && state.Rate != int.MinValue)
            watts = -(double)state.Rate / 1000;

        return new BatteryReading(percent, watts);
    }
}