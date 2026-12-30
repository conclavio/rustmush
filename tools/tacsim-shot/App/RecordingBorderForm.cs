using System.Drawing;
using System.Runtime.InteropServices;

namespace TacSimShot.App;

/// <summary>
/// Click-through, non-focus-stealing red frame drawn strictly OUTSIDE the active video recording
/// rectangle so you always see what region is being recorded without interfering with gameplay or
/// appearing inside the recorded MP4 frames.
/// </summary>
public sealed class RecordingBorderForm : Form
{
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int SW_SHOWNOACTIVATE = 4;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const int BorderThickness = 3;

    private static readonly Color KeyColor = Color.FromArgb(255, 0, 255);

    public RecordingBorderForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = KeyColor;
        TransparencyKey = KeyColor;
        DoubleBuffered = true;
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Exclude the recording indicator border from ScreenBitBlt/WGC captures (Win10 2004+).
        try { SetWindowDisplayAffinity(Handle, WDA_EXCLUDEFROMCAPTURE); }
        catch { }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT;
            return cp;
        }
    }

    public void ShowAroundScreenRect(int screenX, int screenY, int width, int height)
    {
        Bounds = new Rectangle(
            screenX - BorderThickness,
            screenY - BorderThickness,
            width + BorderThickness * 2,
            height + BorderThickness * 2);

        if (!Visible)
            ShowWindow(Handle, SW_SHOWNOACTIVATE);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(KeyColor);
        using var pen = new Pen(Color.FromArgb(232, 62, 72), BorderThickness);
        e.Graphics.DrawRectangle(
            pen,
            BorderThickness / 2f,
            BorderThickness / 2f,
            Width - BorderThickness,
            Height - BorderThickness);
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
}
