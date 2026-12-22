using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace GpuTitle;

internal sealed class MonitorForm : Form
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    private delegate bool EnumWindowsProc(nint hwnd, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, StringBuilder text, int length);

    private void InitializeComponent()
    {

    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetWindowTextW(nint hwnd, string text);

    private readonly GpuCounters counters = new();
    private readonly Dictionary<string, string> adapters = Adapters.Read();
    private readonly Dictionary<nint, (uint Pid, string Original, string Applied)> titles = new();
    private readonly Dictionary<nint, (uint Pid, string Luid)> lastGpu = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 2000 };
    private readonly System.Windows.Forms.Timer followTimer = new() { Interval = 250 };
    private readonly GpuBadge badge = new();
    private readonly Stopwatch badgeDisplayTime = new();
    private nint badgeWindow;
    private uint badgeWindowPid;
    private Rectangle? badgeWindowBounds;
    private BatteryReading battery;
    private readonly CheckBox showPercent = new() { Text = "Show battery percentage", Checked = true, Dock = DockStyle.Top, Height = 30 };
    private readonly CheckBox showDischarge = new() { Text = "Show battery discharge rate", Checked = true, Dock = DockStyle.Top, Height = 30 };
    private readonly CheckBox showRemainingTime = new() { Text = "Show remaining battery time in title and overlay", Checked = true, Dock = DockStyle.Top, Height = 30 };
    private readonly ListView list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
    private readonly CheckBox apply = new() { Text = "Append GPU to window titles", Checked = false, Dock = DockStyle.Top, Height = 30 };
    private readonly CheckBox gpuFallback = new() { Text = "Use GPU 0 as fallback when GPU is unknown or software", Checked = true, Dock = DockStyle.Top, Height = 30 };
    private readonly CheckBox showBadge = new() { Text = "Show GPU badge on focused window", Checked = true, Dock = DockStyle.Top, Height = 30 };
    private readonly CheckBox hideBadgeAfter10Seconds = new() { Text = "Hide overlay after 10 seconds", Dock = DockStyle.Top, Height = 30 };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 26 };
    private readonly NotifyIcon tray = new();
    private bool exiting;
    private uint foregroundPid;
    private string foregroundName = "";

    public MonitorForm()
    {
        Text = "GPU Title";
        Width = 780;
        Height = 506;
        list.Columns.Add("Process", 180);
        list.Columns.Add("GPU", 390);
        list.Columns.Add("Peak engine", 110);
        Controls.Add(list);
        Controls.Add(status);
        var batteryOptions = new GroupBox { Text = "Battery options", Dock = DockStyle.Top, Height = 116 };
        batteryOptions.Controls.Add(showRemainingTime);
        batteryOptions.Controls.Add(showDischarge);
        batteryOptions.Controls.Add(showPercent);
        Controls.Add(batteryOptions);
        var gpuOptions = new GroupBox { Text = "GPU options", Dock = DockStyle.Top, Height = 146 };
        gpuOptions.Controls.Add(apply);
        gpuOptions.Controls.Add(hideBadgeAfter10Seconds);
        gpuOptions.Controls.Add(showBadge);
        gpuOptions.Controls.Add(gpuFallback);
        Controls.Add(gpuOptions);
        hideBadgeAfter10Seconds.CheckedChanged += (_, _) => { badgeDisplayTime.Reset(); UpdateIndicator(); };
        gpuFallback.CheckedChanged += (_, _) => UpdateIndicator();
        showPercent.CheckedChanged += (_, _) => UpdateIndicator();
        showDischarge.CheckedChanged += (_, _) => UpdateIndicator();
        showRemainingTime.CheckedChanged += (_, _) => UpdateIndicator();
        apply.CheckedChanged += (_, _) => { if (!apply.Checked) RestoreAll(); };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Show monitor", null, (_, _) => ShowMonitor());
        var toggle = new ToolStripMenuItem("Append GPU to titles") { Checked = false, CheckOnClick = true };
        toggle.CheckedChanged += (_, _) => apply.Checked = toggle.Checked;
        apply.CheckedChanged += (_, _) => toggle.Checked = apply.Checked;
        menu.Items.Add(toggle);
        var badgeToggle = new ToolStripMenuItem("Show focused-window badge") { Checked = true, CheckOnClick = true };
        badgeToggle.CheckedChanged += (_, _) => showBadge.Checked = badgeToggle.Checked;
        showBadge.CheckedChanged += (_, _) => { badgeToggle.Checked = showBadge.Checked; UpdateIndicator(); };
        menu.Items.Add(badgeToggle);
        menu.Items.Add("Exit", null, (_, _) => { exiting = true; Close(); });
        tray.Icon = SystemIcons.Application;
        tray.Text = "GPU Title";
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        tray.DoubleClick += (_, _) => ShowMonitor();
        timer.Tick += (_, _) => RefreshMonitor();
        followTimer.Tick += (_, _) => UpdateIndicator();
        Shown += (_, _) => { RefreshMonitor(); timer.Start(); followTimer.Start(); };
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) Hide(); };
        FormClosing += (_, e) =>
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
        };
        FormClosed += (_, _) => { timer.Stop(); followTimer.Stop(); badge.Dispose(); RestoreAll(); tray.Dispose(); counters.Dispose(); timer.Dispose(); followTimer.Dispose(); };
    }

    private void ShowMonitor()
    {
        WindowState = FormWindowState.Normal;
        Show();
        Activate();
    }

    private void UpdateIndicator()
    {
        nint hwnd = GetForegroundWindow();
        if (hwnd != 0) hwnd = GetAncestor(hwnd, 2); // GA_ROOT
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (hwnd == 0 || hwnd == GetShellWindow() || pid == 0 || pid == Environment.ProcessId)
        {
            badgeWindow = 0;
            badgeWindowPid = 0;
            badgeWindowBounds = null;
            badgeDisplayTime.Reset();
            badge.Hide();
            return;
        }
        if (badgeWindow != hwnd || badgeWindowPid != pid)
        {
            badgeWindow = hwnd;
            badgeWindowPid = pid;
            badgeWindowBounds = null;
            badgeDisplayTime.Reset();
        }
        if (!GetWindowRect(hwnd, out var rect))
        {
            badge.Hide();
            return;
        }
        var bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        if (badgeWindowBounds != bounds)
        {
            badgeWindowBounds = bounds;
            badgeDisplayTime.Reset();
        }
        if (foregroundPid != pid)
        {
            foregroundPid = pid;
            try { using var process = Process.GetProcessById((int)pid); foregroundName = process.ProcessName; }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            { foregroundName = $"PID {pid}"; }
        }
        string? luid = null;
        if (lastGpu.TryGetValue(hwnd, out var direct) && direct.Pid == pid) luid = direct.Luid;
        else
            luid = lastGpu.Values.Where(x => x.Pid == pid).Select(x => x.Luid).FirstOrDefault();
        string gpu = Adapters.Label(luid, adapters, gpuFallback.Checked);
        string title = $"GPU Title — {foregroundName} · {gpu}";
        if (showRemainingTime.Checked)
            title += battery.IsCharging ? $" · {FormatChargingStatus(battery.TimeUntilFull)}" : battery.RemainingTime is TimeSpan remaining
                ? $" · Remaining {FormatRemainingTime(remaining)}"
                : " · Remaining n/a";
        if (Text != title) Text = title;
        var parts = new List<string> { gpu };
        if (showPercent.Checked)
            parts.Add(battery.Percent is int percent ? $"Battery {percent}%" : "Battery n/a");
        if (battery.IsCharging)
        {
            if (showRemainingTime.Checked)
                parts.Add(FormatChargingStatus(battery.TimeUntilFull));
            else if (showDischarge.Checked)
                parts.Add("Charging");
        }
        else
        {
            if (showDischarge.Checked)
                parts.Add(battery.DischargeWatts is double watts ? $"{watts:F1} W discharge" : "Discharge n/a");
            if (showRemainingTime.Checked)
                parts.Add(battery.RemainingTime is TimeSpan remaining
                    ? $"Remaining {FormatRemainingTime(remaining)}"
                    : "Remaining n/a");
        }
        if (showBadge.Checked && (!hideBadgeAfter10Seconds.Checked || badgeDisplayTime.Elapsed < TimeSpan.FromSeconds(10)))
        {
            badge.Follow(hwnd, string.Join(" · ", parts));
            if (badge.Visible && !badgeDisplayTime.IsRunning) badgeDisplayTime.Start();
        }
        else
        {
            badge.Hide();
            if (!showBadge.Checked) badgeDisplayTime.Reset();
        }
    }

    private static string FormatRemainingTime(TimeSpan remaining)
    {
        int totalHours = (int)remaining.TotalHours;
        return totalHours > 0 ? $"{totalHours}h {remaining.Minutes:D2}m" : $"{remaining.Minutes}m";
    }

    private static string FormatChargingStatus(TimeSpan? timeUntilFull) =>
        timeUntilFull is TimeSpan time ? $"Charging · Full in ~{FormatRemainingTime(time)}" : "Charging · Full time n/a";

    private static string Title(nint hwnd)
    {
        var text = new StringBuilder(2048);
        GetWindowTextW(hwnd, text, text.Capacity);
        return text.ToString();
    }

    private void Restore(nint hwnd)
    {
        if (!titles.Remove(hwnd, out var saved)) return;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (IsWindow(hwnd) && pid == saved.Pid && Title(hwnd) == saved.Applied)
            SetWindowTextW(hwnd, saved.Original);
    }

    private void RestoreAll()
    {
        foreach (var hwnd in titles.Keys.ToArray()) Restore(hwnd);
    }

    private void RefreshMonitor()
    {
        battery = BatteryMonitor.Read();
        var usage = counters.Read();
        var rows = new List<ListViewItem>();
        foreach (var (pid, engines) in usage.OrderByDescending(x => x.Value.Values.Max()))
        {
            string name;
            try { using var process = Process.GetProcessById(pid); name = process.ProcessName; }
            catch (ArgumentException) { continue; }
            foreach (var (luid, percent) in engines.OrderByDescending(x => x.Value))
                rows.Add(new ListViewItem(new[] { $"{name} ({pid})", adapters.GetValueOrDefault(luid, $"Adapter {luid}"), $"{percent:F1}%" }));
        }
        list.BeginUpdate();
        list.Items.Clear();
        list.Items.AddRange(rows.ToArray());
        list.EndUpdate();

        var windows = new Dictionary<nint, uint>();
        nint shell = GetShellWindow();
        EnumWindows((hwnd, _) =>
        {
            if (hwnd == shell || !IsWindowVisible(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != 0 && pid != Environment.ProcessId && !string.IsNullOrWhiteSpace(Title(hwnd)))
                windows[hwnd] = pid;
            return true;
        }, 0);

        var parents = ProcessTree.Read();
        var owners = windows.Values.ToHashSet();
        // Avoid attributing unrelated background processes to the desktop shell.
        nint shellWindow = GetShellWindow();
        GetWindowThreadProcessId(shellWindow, out uint shellPid);
        var gpuByOwner = new Dictionary<uint, Dictionary<string, double>>();
        foreach (var (pid, engines) in usage)
        {
            uint? owner = ProcessTree.FindWindowOwner((uint)pid, owners, parents, shellPid);
            if (owner == null) continue;
            if (!gpuByOwner.TryGetValue(owner.Value, out var combined))
                gpuByOwner[owner.Value] = combined = new(StringComparer.OrdinalIgnoreCase);
            foreach (var (luid, percent) in engines)
                combined[luid] = Math.Max(combined.GetValueOrDefault(luid), percent);
        }

        foreach (var hwnd in lastGpu.Keys.Where(h => !windows.TryGetValue(h, out uint pid) || pid != lastGpu[h].Pid).ToArray())
            lastGpu.Remove(hwnd);
        foreach (var hwnd in titles.Keys.Where(h => !windows.ContainsKey(h)).ToArray()) Restore(hwnd);

        foreach (var (hwnd, pid) in windows)
        {
            if (gpuByOwner.TryGetValue(pid, out var engines))
                lastGpu[hwnd] = (pid, engines.OrderBy(x => Adapters.IsSoftware(x.Key, adapters)).ThenByDescending(x => x.Value).First().Key);
            if (!apply.Checked || !lastGpu.TryGetValue(hwnd, out var detected)) continue;
            string current = Title(hwnd);
            if (string.IsNullOrWhiteSpace(current)) continue;
            string luid = detected.Luid;
            string gpu = Adapters.Label(luid, adapters, gpuFallback.Checked);
            string original = current;
            if (titles.TryGetValue(hwnd, out var saved) && saved.Pid == pid && current == saved.Applied)
                original = saved.Original;
            string updated = $"{original} [{gpu}]";
            if (current == updated || SetWindowTextW(hwnd, updated))
                titles[hwnd] = (pid, original, updated);
        }
        status.Text = counters.Error ?? $"{rows.Count} active process/GPU entries · Refresh every 2 seconds";
        UpdateIndicator();
    }
}
