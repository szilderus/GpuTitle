using System.Runtime.InteropServices;

namespace GpuTitle;

internal sealed class GpuBadge : Form
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out Rect value, int size);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);

    public GpuBadge()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(25, 30, 39);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9, FontStyle.Bold);
        Padding = new Padding(9, 4, 9, 5);
        Opacity = 0.96;
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80 | 0x20 | 0x80000 | 0x08000000;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84) { m.Result = -1; return; }
        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    public void Follow(nint hwnd, string label)
    {
        if (hwnd == 0 || !IsWindowVisible(hwnd) || IsIconic(hwnd))
        {
            Hide();
            return;
        }
        // Prefer the visible frame, which excludes invisible resize borders.
        if (DwmGetWindowAttribute(hwnd, 9, out Rect rect, Marshal.SizeOf<Rect>()) < 0 &&
            !GetWindowRect(hwnd, out rect))
        {
            Hide();
            return;
        }
        var screen = Screen.FromHandle(hwnd).WorkingArea;
        if (rect.Right <= rect.Left || rect.Bottom <= rect.Top ||
            !Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom).IntersectsWith(screen))
        {
            Hide();
            return;
        }
        if (Text != label)
        {
            Text = label;
            var size = TextRenderer.MeasureText(label, Font);
            Size = new Size(Math.Clamp(size.Width + Padding.Horizontal + 8, 360, 600), size.Height + Padding.Vertical);
            Invalidate();
        }
        // Place just above the frame when possible. Maximized windows use the top center.
        int x = Math.Clamp(rect.Left + (rect.Right - rect.Left - Width) / 2, screen.Left, Math.Max(screen.Left, screen.Right - Width));
        int y = rect.Top - Height >= screen.Top ? rect.Top - Height : Math.Max(screen.Top, rect.Top + 3);
        Location = new Point(x, y);
        if (!Visible) Show();
    }
}
