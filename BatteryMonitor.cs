using System.Runtime.InteropServices;

namespace GpuTitle;

internal readonly record struct BatteryReading(int? Percent, double? DischargeWatts, TimeSpan? RemainingTime, bool IsCharging, TimeSpan? TimeUntilFull);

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
        TimeSpan? remainingTime = null;
        bool isCharging = false;
        if (GetSystemPowerStatus(out var status) && status.BatteryFlag != 128 && status.BatteryFlag != 255)
        {
            isCharging = (status.BatteryFlag & 8) != 0;
            if (status.BatteryLifePercent <= 100)
                percent = status.BatteryLifePercent;
            if (status.AcLineStatus == 0 && status.BatteryLifeTime != uint.MaxValue)
                remainingTime = TimeSpan.FromSeconds(status.BatteryLifeTime);
        }

        double? watts = null;
        TimeSpan? timeUntilFull = null;
        // SystemBatteryState is information level 5. Rate is a signed value in mW.
        if (CallNtPowerInformation(5, 0, 0, out var state, (uint)Marshal.SizeOf<SystemBatteryState>()) == 0 &&
            state.BatteryPresent != 0)
        {
            if (state.Discharging != 0 && state.Rate < 0 && state.Rate != int.MinValue)
                watts = -(double)state.Rate / 1000;
            if (isCharging && state.Charging != 0 && state.Rate > 0 &&
                state.MaxCapacity != 0 && state.MaxCapacity != uint.MaxValue &&
                state.RemainingCapacity != uint.MaxValue && state.RemainingCapacity <= state.MaxCapacity)
            {
                double seconds = (double)(state.MaxCapacity - state.RemainingCapacity) * 3600 / state.Rate;
                if (seconds < TimeSpan.MaxValue.TotalSeconds)
                    timeUntilFull = TimeSpan.FromSeconds(seconds);
            }
        }

        return new BatteryReading(percent, watts, remainingTime, isCharging, timeUntilFull);
    }
}