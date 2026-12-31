using System.Drawing;
using System.Drawing.Drawing2D;
using TacSimShot.Capture;
using TacSimShot.Compare;

namespace TacSimShot.App;

/// <summary>
/// Click-through, topmost layered ghost window (<c>WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE</c>)
/// that pins a target mockup PNG directly over a live <c>RustMUSH_TacSim</c>, Edge, or <c>w11term</c>
/// window's client rect at adjustable opacity (10%–85%), paired with a tiny floating control pill.
/// </summary>
public sealed class LiveGhostOverlayForm : Form
{
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    private readonly ManualCaptureSource _source;
    private readonly string _processName;
    private readonly string _windowTitleFilter;
    private readonly System.Windows.Forms.Timer _trackTimer;
    private readonly GhostControlBarForm _controlBar;

    private Bitmap? _mockup;
    private string _mockupPath;
    private bool _stretchToClient = true;
    private bool _ghostVisible = true;
    private Rectangle _lastTrackedRect = Rectangle.Empty;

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
            else if (!_lastTrackedRect.IsEmpty) Show();
        };
        _controlBar.SwapMockupRequested += SwapMockupFromDialog;
        _controlBar.CloseRequested += Close;

        _trackTimer = new System.Windows.Forms.Timer { Interval = 75 };
        _trackTimer.Tick += (_, _) => TrackTargetWindow();
    }

    public void SetGhostOpacity(double opacity)
    {
        Opacity = Math.Clamp(opacity, 0.10, 0.85);
    }

    public void StartTracking()
    {
        _controlBar.Show();
        TrackTargetWindow();
        _trackTimer.Start();
    }

    public void LoadMockupImage(string pngPath)
    {
        if (!File.Exists(pngPath))
            throw new FileNotFoundException("Mockup image not found.", pngPath);
        var bmp = ShotComparisonEngine.LoadBitmapUnlocked(pngPath);
        var old = _mockup;
        _mockup = bmp;
        _mockupPath = pngPath;
        old?.Dispose();
        Invalidate();
    }

    private void SwapMockupFromDialog()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Choose Target Mockup Image for Live Ghost Overlay",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
        };
        if (ofd.ShowDialog(_controlBar) != DialogResult.OK) return;
        try
        {
            LoadMockupImage(ofd.FileName);
            _controlBar.SetMockupLabel(Path.GetFileName(ofd.FileName));
        }
        catch { }
    }

    private void TrackTargetWindow()
    {
        if (IsDisposed) return;

        var win = WindowCapture.FindTargetWindow(_source, _processName, _windowTitleFilter);
        if (win == null)
        {
            if (Visible) Hide();
            _controlBar.SetStatus($"Waiting for {_source} window...");
            return;
        }

        WindowClientGeometry geom;
        try { geom = WindowCapture.GetClientGeometry(win); }
        catch
        {
            if (Visible) Hide();
            return;
        }

        if (geom.ClientWidth < 64 || geom.ClientHeight < 64)
        {
            if (Visible) Hide();
            _controlBar.SetStatus("Target window minimized");
            return;
        }

        var rect = new Rectangle(geom.ScreenX, geom.ScreenY, geom.ClientWidth, geom.ClientHeight);
        if (rect != _lastTrackedRect)
        {
            _lastTrackedRect = rect;
            Bounds = rect;
            if (!_controlBar.UserMoved)
                _controlBar.AnchorNearTarget(rect);
        }

        _controlBar.SetStatus($"Pinned to {win.ProcessName} ({rect.Width}×{rect.Height})");
        if (_ghostVisible && !Visible)
            Show();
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
        _trackTimer.Stop();
        if (!_controlBar.IsDisposed) _controlBar.Close();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _trackTimer.Stop();
            _trackTimer.Dispose();
            if (!_controlBar.IsDisposed) _controlBar.Dispose();
            _mockup?.Dispose();
            _mockup = null;
        }
        base.Dispose(disposing);
    }

    /// <summary>
    /// Tiny always-on-top dark pill floating outside the click-through ghost so the user can
    /// adjust opacity (10%–85%), toggle visibility/fit, or close the ghost overlay cleanly.
    /// </summary>
    private sealed class GhostControlBarForm : Form
    {
        private readonly Label _lblTitle;
        private readonly Label _lblOpacity;
        private readonly TrackBar _trackOpacity;
        private readonly CheckBox _chkVisible;
        private readonly CheckBox _chkStretch;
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
                Margin = new Padding(0, S(6), S(8), 0)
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

            flow.Controls.AddRange([_lblTitle, _trackOpacity, _lblOpacity, _chkVisible, _chkStretch, btnSwap, btnClose]);
            Controls.Add(flow);

            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
            Location = new Point(area.Left + (area.Width - S(580)) / 2, area.Top + S(12));
        }

        public void SetMockupLabel(string name) => _lblTitle.Text = $"👻 {name}";

        public void SetStatus(string status)
        {
            Text = status;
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
