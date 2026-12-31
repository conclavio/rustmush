using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using TacSimShot.Capture;
using TacSimShot.Compare;

namespace TacSimShot.App;

/// <summary>
/// Click-through, topmost layered ghost window (<c>WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE</c>)
/// excluded from screen capture (<c>WDA_EXCLUDEFROMCAPTURE</c>) that pins a target mockup PNG directly
/// over a live <c>RustMUSH_TacSim</c>, Edge, or <c>w11term</c> window's client rect at adjustable
/// opacity (10%–85%), paired with a tiny floating control pill.
/// </summary>
public sealed class LiveGhostOverlayForm : Form
{
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const int DWMWA_CLOAKED = 14;

    private readonly ManualCaptureSource _source;
    private readonly string _processName;
    private readonly string _windowTitleFilter;
    private readonly System.Windows.Forms.Timer _trackTimer;
    private readonly GhostControlBarForm _controlBar;

    private Bitmap? _mockup;
    private string _mockupPath;
    private bool _stretchToClient = true;
    private bool _ghostVisible = true;
    private bool _closing;
    private bool _closedRaised;
    private bool _discovering;
    private long _lastDiscoveryTickMs;
    private WindowCapture.FoundTacSimWindow? _cachedWindow;
    private Rectangle _lastTrackedRect = Rectangle.Empty;

    /// <summary>
    /// Raised reliably once when the ghost overlay terminates — even if closed before the overlay
    /// HWND was ever created (when WinForms <see cref="Form.FormClosed"/> does not fire).
    /// </summary>
    public event Action? OverlayClosed;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    public string MockupPath => _mockupPath;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool StretchToClient
    {
        get => _stretchToClient;
        set { _stretchToClient = value; Invalidate(); }
    }

    public LiveGhostOverlayForm(
        string mockupPngPath,
        ManualCaptureSource source = ManualCaptureSource.Unity,
        string processName = "RustMUSH_TacSim",
        string windowTitleFilter = "TacSim 3D",
        double initialOpacity = 0.35)
    {
        _mockupPath = mockupPngPath;
        _source = source;
        _processName = processName;
        _windowTitleFilter = windowTitleFilter;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.Black;
        SetGhostOpacity(initialOpacity);

        LoadMockupImage(mockupPngPath);

        _controlBar = new GhostControlBarForm(this, Path.GetFileName(mockupPngPath), (int)Math.Round(Opacity * 100));
        _controlBar.OpacityChanged += pct => SetGhostOpacity(pct / 100.0);
        _controlBar.StretchChanged += stretch => StretchToClient = stretch;
        _controlBar.VisibilityToggled += vis =>
        {
            _ghostVisible = vis;
            if (!_ghostVisible) Hide();
            else TrackTargetWindow();
        };
        _controlBar.SwapMockupRequested += SwapMockupFromDialog;
        _controlBar.CloseRequested += CloseOverlaySafely;
        _controlBar.FormClosed += (_, _) => CloseOverlaySafely();

        _trackTimer = new System.Windows.Forms.Timer { Interval = 75 };
        _trackTimer.Tick += (_, _) => TrackTargetWindow();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Ensure ScreenBitBlt / CAPTUREBLT & WGC never bake the ghost mockup into captured screenshots/videos
        try { SetWindowDisplayAffinity(Handle, WDA_EXCLUDEFROMCAPTURE); } catch { }
    }

    public void SetGhostOpacity(double opacity)
    {
        Opacity = Math.Clamp(opacity, 0.10, 0.85);
    }

    public void StartTracking()
    {
        if (IsDisposed || Disposing) return;
        _controlBar.Show();
        TriggerAsyncDiscovery();
        TrackTargetWindow();
        _trackTimer.Start();
    }

    public void LoadMockupImage(string pngPath)
    {
        if (!File.Exists(pngPath))
            throw new FileNotFoundException("Mockup image not found.", pngPath);
        var bmp = ShotComparisonEngine.LoadBitmapUnlocked(pngPath);
        if (IsDisposed || Disposing)
        {
            bmp.Dispose();
            return;
        }
        var old = _mockup;
        _mockup = bmp;
        _mockupPath = pngPath;
        old?.Dispose();
        Invalidate();
    }

    private void CloseOverlaySafely()
    {
        if (_closing) return;
        _closing = true;
        _trackTimer.Stop();
        if (!IsDisposed)
        {
            try { Close(); } catch { }
            // WinForms Form.Close() skips FormClosed when !IsHandleCreated, so ensure cleanup & notification
            if (!IsDisposed)
                Dispose();
        }
        RaiseOverlayClosedOnce();
    }

    private void RaiseOverlayClosedOnce()
    {
        if (_closedRaised) return;
        _closedRaised = true;
        OverlayClosed?.Invoke();
    }

    private void SwapMockupFromDialog()
    {
        if (IsDisposed || Disposing || _controlBar.IsDisposed) return;
        _trackTimer.Stop();
        try
        {
            using var ofd = new OpenFileDialog
            {
                Title = "Choose Target Mockup Image for Live Ghost Overlay",
                Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
            };
            if (ofd.ShowDialog(_controlBar) != DialogResult.OK) return;
            if (IsDisposed || Disposing) return;
            try
            {
                LoadMockupImage(ofd.FileName);
                if (!_controlBar.IsDisposed)
                    _controlBar.SetMockupLabel(Path.GetFileName(ofd.FileName));
            }
            catch { }
        }
        finally
        {
            if (!IsDisposed && !Disposing && !_closing)
                _trackTimer.Start();
        }
    }

    private void TriggerAsyncDiscovery()
    {
        if (_discovering || IsDisposed || Disposing || _closing) return;
        _discovering = true;
        _lastDiscoveryTickMs = Environment.TickCount64;
        var src = _source;
        var proc = _processName;
        var title = _windowTitleFilter;
        _ = Task.Run(() =>
        {
            WindowCapture.FoundTacSimWindow? found = null;
            try { found = WindowCapture.FindTargetWindow(src, proc, title); }
            catch { }
            try
            {
                if (!IsDisposed && !Disposing && !_controlBar.IsDisposed && _controlBar.IsHandleCreated)
                {
                    _controlBar.BeginInvoke(new Action(() =>
                    {
                        _discovering = false;
                        if (IsDisposed || Disposing || _closing) return;
                        _cachedWindow = found;
                    }));
                }
                else
                {
                    _discovering = false;
                }
            }
            catch
            {
                _discovering = false;
            }
        });
    }

    private void TrackTargetWindow()
    {
        if (IsDisposed || Disposing || _closing || _controlBar.IsDisposed)
            return;

        // Validate cached HWND cheaply; only scan processes/windows off-thread every ~1s when missing
        var win = _cachedWindow;
        if (win == null || !IsWindow(win.Handle))
        {
            _cachedWindow = null;
            if (Visible) Hide();
            _controlBar.SetStatus($"Waiting for {_source}...");
            if (Environment.TickCount64 - _lastDiscoveryTickMs >= 1000)
                TriggerAsyncDiscovery();
            return;
        }

        if (!IsWindowVisible(win.Handle) || IsIconic(win.Handle) || IsWindowCloaked(win.Handle))
        {
            if (Visible) Hide();
            _controlBar.SetStatus(IsIconic(win.Handle) ? "Target minimized" : "Target hidden");
            return;
        }

        // Hide overlay while user works in unrelated apps (allow target window or the ghost pill to be foreground)
        nint fg = GetForegroundWindow();
        bool targetOrControlActive = fg == win.Handle
            || (_controlBar.IsHandleCreated && fg == _controlBar.Handle)
            || (fg != 0 && GetAncestor(fg, GA_ROOTOWNER) == win.Handle);
        if (!targetOrControlActive)
        {
            if (Visible) Hide();
            _controlBar.SetStatus($"Paused (focus {win.ProcessName} to show)");
            return;
        }

        WindowClientGeometry geom;
        try { geom = WindowCapture.GetClientGeometry(win); }
        catch
        {
            if (Visible) Hide();
            _cachedWindow = null;
            return;
        }

        if (geom.ClientWidth < 64 || geom.ClientHeight < 64)
        {
            if (Visible) Hide();
            _controlBar.SetStatus("Target minimized");
            return;
        }

        var rect = new Rectangle(geom.ScreenX, geom.ScreenY, geom.ClientWidth, geom.ClientHeight);
        if (rect != _lastTrackedRect || Bounds != rect)
        {
            _lastTrackedRect = rect;
            Bounds = rect;
            if (!_controlBar.UserMoved)
                _controlBar.AnchorNearTarget(rect);
        }

        _controlBar.SetStatus($"Pinned · {rect.Width}×{rect.Height}");
        if (_ghostVisible && !Visible)
            Show();
    }

    private static bool IsWindowCloaked(nint hwnd)
    {
        try
        {
            int cloaked = 0;
            int hr = DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, sizeof(int));
            return hr == 0 && cloaked != 0;
        }
        catch
        {
            return false;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Color.Black);
        if (_mockup == null || ClientSize.Width <= 2 || ClientSize.Height <= 2) return;

        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (_stretchToClient)
        {
            g.DrawImage(_mockup, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
        }
        else
        {
            float scale = Math.Min((float)ClientSize.Width / _mockup.Width, (float)ClientSize.Height / _mockup.Height);
            int w = Math.Max(1, (int)Math.Round(_mockup.Width * scale));
            int h = Math.Max(1, (int)Math.Round(_mockup.Height * scale));
            int x = (ClientSize.Width - w) / 2;
            int y = (ClientSize.Height - h) / 2;
            g.DrawImage(_mockup, new Rectangle(x, y, w, h));
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _closing = true;
        _trackTimer.Stop();
        if (!_controlBar.IsDisposed) _controlBar.Close();
        base.OnFormClosed(e);
        RaiseOverlayClosedOnce();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closing = true;
            _trackTimer.Stop();
            _trackTimer.Dispose();
            if (!_controlBar.IsDisposed) _controlBar.Dispose();
            _mockup?.Dispose();
            _mockup = null;
            RaiseOverlayClosedOnce();
        }
        base.Dispose(disposing);
    }

    private const uint GA_ROOTOWNER = 3;

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(nint hwnd, uint dwAffinity);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint gaFlags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    /// <summary>
    /// Tiny always-on-top dark pill floating outside the click-through ghost so the user can
    /// adjust opacity (10%–85%), toggle visibility/fit, or close the ghost overlay cleanly.
    /// </summary>
    private sealed class GhostControlBarForm : Form
    {
        private readonly Label _lblTitle;
        private readonly Label _lblStatus;
        private readonly Label _lblOpacity;
        private readonly TrackBar _trackOpacity;
        private readonly CheckBox _chkVisible;
        private readonly CheckBox _chkStretch;
        private string _lastStatus = string.Empty;
        private bool _dragging;
        private Point _dragOrigin;

        public bool UserMoved { get; private set; }
        public event Action<int>? OpacityChanged;
        public event Action<bool>? StretchChanged;
        public event Action<bool>? VisibilityToggled;
        public event Action? SwapMockupRequested;
        public event Action? CloseRequested;

        private int S(int px) => DarkTheme.S(this, px);

        public GhostControlBarForm(Form ownerGhost, string mockupName, int initialOpacityPct)
        {
            _ = ownerGhost;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = DarkTheme.Surface;
            ForeColor = DarkTheme.Text;
            Font = DarkTheme.SmallFont;

            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Padding = new Padding(S(10), S(6), S(10), S(6)),
                BackColor = DarkTheme.Surface
            };
            flow.Paint += (_, e) =>
            {
                using var p = new Pen(DarkTheme.Accent, 1.5f);
                e.Graphics.DrawRectangle(p, 0, 0, flow.Width - 1, flow.Height - 1);
            };

            _lblTitle = new Label
            {
                Text = $"👻 {mockupName}",
                UseMnemonic = false,
                ForeColor = DarkTheme.Accent,
                Font = DarkTheme.SmallBold,
                AutoSize = true,
                Cursor = Cursors.SizeAll,
                Margin = new Padding(0, S(6), S(6), 0)
            };
            _lblTitle.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { _dragging = true; _dragOrigin = e.Location; } };
            _lblTitle.MouseMove += (_, e) =>
            {
                if (_dragging)
                {
                    UserMoved = true;
                    Location = new Point(Left + e.X - _dragOrigin.X, Top + e.Y - _dragOrigin.Y);
                }
            };
            _lblTitle.MouseUp += (_, _) => _dragging = false;

            _lblStatus = new Label
            {
                Text = string.Empty,
                UseMnemonic = false,
                ForeColor = DarkTheme.Muted,
                Font = DarkTheme.SmallFont,
                AutoSize = true,
                Margin = new Padding(0, S(6), S(8), 0)
            };

            _trackOpacity = new TrackBar
            {
                Minimum = 10,
                Maximum = 85,
                Value = Math.Clamp(initialOpacityPct, 10, 85),
                TickStyle = TickStyle.None,
                Width = S(115),
                Height = S(26),
                BackColor = DarkTheme.Surface,
                Margin = new Padding(0, S(2), S(4), 0)
            };
            _lblOpacity = new Label
            {
                Text = $"{_trackOpacity.Value}%",
                ForeColor = DarkTheme.Text,
                Font = DarkTheme.SmallBold,
                AutoSize = true,
                Margin = new Padding(0, S(6), S(8), 0)
            };
            _trackOpacity.ValueChanged += (_, _) =>
            {
                _lblOpacity.Text = $"{_trackOpacity.Value}%";
                OpacityChanged?.Invoke(_trackOpacity.Value);
            };

            _chkVisible = DarkTheme.MakeCheckBox("Show", true, DarkTheme.SmallBold);
            _chkVisible.Margin = new Padding(0, S(5), S(8), 0);
            _chkVisible.CheckedChanged += (_, _) => VisibilityToggled?.Invoke(_chkVisible.Checked);

            _chkStretch = DarkTheme.MakeCheckBox("Fill", true, DarkTheme.SmallFont);
            _chkStretch.Margin = new Padding(0, S(5), S(8), 0);
            _chkStretch.CheckedChanged += (_, _) => StretchChanged?.Invoke(_chkStretch.Checked);

            var btnSwap = DarkTheme.MakeScaledButton(this, "Swap...", minLogicalHeight: 24, padX: 7, padY: 1);
            btnSwap.Font = DarkTheme.SmallFont;
            btnSwap.Click += (_, _) => SwapMockupRequested?.Invoke();

            var btnClose = DarkTheme.MakeScaledButton(this, "✕ Close", danger: true, minLogicalHeight: 24, padX: 7, padY: 1);
            btnClose.Font = DarkTheme.SmallBold;
            btnClose.Click += (_, _) => CloseRequested?.Invoke();

            flow.Controls.AddRange([_lblTitle, _lblStatus, _trackOpacity, _lblOpacity, _chkVisible, _chkStretch, btnSwap, btnClose]);
            Controls.Add(flow);

            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
            Location = new Point(area.Left + (area.Width - S(640)) / 2, area.Top + S(12));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { SetWindowDisplayAffinity(Handle, WDA_EXCLUDEFROMCAPTURE); } catch { }
        }

        public void SetMockupLabel(string name) => _lblTitle.Text = $"👻 {name}";

        public void SetStatus(string status)
        {
            if (string.Equals(_lastStatus, status, StringComparison.Ordinal)) return;
            _lastStatus = status;
            _lblStatus.Text = status;
        }

        public void AnchorNearTarget(Rectangle targetClientRect)
        {
            var area = Screen.FromRectangle(targetClientRect).WorkingArea;
            int x = Math.Clamp(targetClientRect.Right - Width - S(12), area.Left + 8, Math.Max(area.Left + 8, area.Right - Width - 8));
            int y = targetClientRect.Top - Height - S(6);
            if (y < area.Top + 4) y = targetClientRect.Top + S(8);
            Location = new Point(x, y);
        }
    }
}
