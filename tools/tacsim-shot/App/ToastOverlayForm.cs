using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace TacSimShot.App;

/// <summary>
/// Non-focus-stealing, click-through, topmost HUD toast displayed briefly after a screenshot
/// is captured (never during capture) so the user gets instant visual confirmation without
/// leaving TacSim 3D.
/// </summary>
public sealed class ToastOverlayForm : Form
{
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int SW_SHOWNOACTIVATE = 4;

    private readonly System.Windows.Forms.Timer _hideTimer;
    private string _headline = string.Empty;
    private string _detail = string.Empty;
    private Color _accent = Color.FromArgb(78, 168, 255);

    public ToastOverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(14, 21, 34);
        Opacity = 0.94;
        Size = new Size(460, 74);

        _hideTimer = new System.Windows.Forms.Timer { Interval = 2600 };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT;
            return cp;
        }
    }

    public void ShowToast(string headline, string detail, bool isError = false, IntPtr? anchorWindowHandle = null)
    {
        _headline = headline;
        _detail = detail;
        _accent = isError ? Color.FromArgb(245, 92, 92) : Color.FromArgb(58, 210, 159);

        Screen targetScreen = anchorWindowHandle.HasValue && anchorWindowHandle.Value != IntPtr.Zero
            ? Screen.FromHandle(anchorWindowHandle.Value)
            : (Screen.PrimaryScreen ?? Screen.AllScreens[0]);

        var area = targetScreen.WorkingArea;
        Location = new Point(area.Right - Width - 20, area.Bottom - Height - 20);

        Invalidate();
        if (!Visible)
            ShowWindow(Handle, SW_SHOWNOACTIVATE);
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    public void HideImmediately()
    {
        _hideTimer.Stop();
        if (Visible)
        {
            Hide();
            Application.DoEvents();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var bgBrush = new SolidBrush(Color.FromArgb(14, 21, 34));
        using var borderPen = new Pen(_accent, 1.5f);
        using var accentBrush = new SolidBrush(_accent);
        using var titleFont = new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold);
        using var subFont = new Font("Segoe UI", 8.75f, FontStyle.Regular);
        using var titleBrush = new SolidBrush(Color.FromArgb(236, 243, 255));
        using var subBrush = new SolidBrush(Color.FromArgb(154, 174, 204));

        g.FillRectangle(bgBrush, rect);
        g.FillRectangle(accentBrush, new Rectangle(0, 0, 5, Height));
        g.DrawRectangle(borderPen, rect);

        var titleRect = new RectangleF(16, 11, Width - 28, 24);
        var subRect = new RectangleF(16, 38, Width - 28, 26);
        var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        g.DrawString(_headline, titleFont, titleBrush, titleRect, fmt);
        g.DrawString(_detail, subFont, subBrush, subRect, fmt);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hideTimer.Dispose();
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
