using System.Drawing;
using TacSimShot.Capture;
using TacSimShot.Compare;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// In-Studio 3-Way Redesign Tracker (<c>Before</c> → <c>Target Mockup</c> → <c>Current Build</c>)
/// with live Onion-Skin / Swipe / Diff Heatmap inspection against the attached target mockup
/// and 1-click Live Click-Through Ghost Window launch.
/// </summary>
public sealed class MockupTrackDialog : Form
{
    private readonly SessionManager _manager;
    private readonly SessionStore _currentStore;
    private readonly SessionShotEntry _currentShot;

    private readonly ComboBox _cmbBeforeSession;
    private readonly ComboBox _cmbMode;
    private readonly TrackBar _trackOpacity;
    private readonly Label _lblOpacity;
    private readonly Label _lblMetrics;
    private readonly PictureBox _picBefore;
    private readonly PictureBox _picMockup;
    private readonly PreviewCanvasPanel _currentCanvas;
    private readonly Button _btnLaunchGhost;

    private Bitmap? _beforeBmp;
    private Bitmap? _mockupBmp;
    private string? _mockupPath;

    public event Action<string>? LaunchGhostRequested;
    public event Action? MockupChanged;

    private int S(int px) => DarkTheme.S(this, px);

    public MockupTrackDialog(
        SessionManager manager,
        SessionStore currentStore,
        SessionShotEntry currentShot)
    {
        _manager = manager;
        _currentStore = currentStore;
        _currentShot = currentShot;

        Text = $"3-Way Target Tracker — #{currentShot.Sequence:D3} {currentShot.InferredTitle}";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(S(1420), S(860));
        MinimumSize = new Size(S(980), S(620));
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        KeyPreview = true;
        HandleCreated += (_, _) => DarkTheme.EnableDarkTitleBar(this);

        // ── Top Control Strip ────────────────────────────────────────
        var topBar = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Top,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(S(12), S(8), S(12), S(8))
        };
        topBar.Paint += (_, e) =>
        {
            using var p = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(p, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
        };

        var lblBefore = new Label { Text = "Before Session:", UseMnemonic = false, ForeColor = DarkTheme.Accent, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(0, S(7), S(6), 0) };
        _cmbBeforeSession = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallBold,
            Width = S(230),
            Margin = new Padding(0, S(3), S(10), 0)
        };
        foreach (var sess in _manager.ListSessions())
            _cmbBeforeSession.Items.Add(new SessionOption(sess));
        if (_cmbBeforeSession.Items.Count > 0)
        {
            int nonCur = _cmbBeforeSession.Items.Cast<SessionOption>()
                .ToList()
                .FindIndex(o => !string.Equals(o.Summary.FullPath, _currentStore.OutputDirectory, StringComparison.OrdinalIgnoreCase));
            _cmbBeforeSession.SelectedIndex = nonCur >= 0 ? nonCur : 0;
        }
        _cmbBeforeSession.SelectedIndexChanged += (_, _) => LoadBeforeMatch();

        var btnAttach = DarkTheme.MakeScaledButton(this, "📎 Attach / Replace Mockup...", primary: true);
        btnAttach.Click += (_, _) => AttachMockupFlow();

        var lblMode = new Label { Text = "Compare:", UseMnemonic = false, ForeColor = DarkTheme.Muted, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(S(10), S(7), S(4), 0) };
        _cmbMode = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallBold,
            Width = S(130),
            Margin = new Padding(0, S(3), S(8), 0)
        };
        _cmbMode.Items.AddRange(["Onion-Skin", "Swipe Split", "Diff Heatmap", "Current Only"]);
        _cmbMode.SelectedIndex = 0;
        _cmbMode.SelectedIndexChanged += (_, _) => ApplyOverlayMode();

        _trackOpacity = new TrackBar
        {
            Minimum = 10,
            Maximum = 90,
            Value = 40,
            TickStyle = TickStyle.None,
            Width = S(115),
            Height = S(26),
            BackColor = DarkTheme.Surface,
            Margin = new Padding(0, S(2), S(2), 0)
        };
        _lblOpacity = new Label { Text = "40%", ForeColor = DarkTheme.Text, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(0, S(7), S(10), 0) };
        _trackOpacity.ValueChanged += (_, _) =>
        {
            _lblOpacity.Text = $"{_trackOpacity.Value}%";
            if (_currentCanvas != null)
                _currentCanvas.MockupOpacity = _trackOpacity.Value / 100f;
        };

        _btnLaunchGhost = DarkTheme.MakeScaledButton(this, "👻 Live Click-Through Ghost");
        _btnLaunchGhost.Click += (_, _) =>
        {
            if (_mockupPath != null)
                LaunchGhostRequested?.Invoke(_mockupPath);
        };

        topBar.Controls.AddRange([lblBefore, _cmbBeforeSession, btnAttach, lblMode, _cmbMode, _trackOpacity, _lblOpacity, _btnLaunchGhost]);

        // ── Metrics Banner ───────────────────────────────────────────
        _lblMetrics = new Label
        {
            Dock = DockStyle.Top,
            Height = S(30),
            BackColor = Color.FromArgb(14, 21, 33),
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(S(14), S(6), S(14), S(4)),
            Text = "Attach a target mockup PNG to compare Current Build against the redesign target."
        };

        // ── 3-Column Triptych (Before | Target Mockup | Current Build + Overlay) ─
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 2,
            BackColor = DarkTheme.Bg,
            Padding = new Padding(S(10))
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(MakeColumnHeader("1. BEFORE (BASELINE)", DarkTheme.Muted), 0, 0);
        grid.Controls.Add(MakeColumnHeader("2. TARGET MOCKUP", DarkTheme.Accent), 1, 0);
        grid.Controls.Add(MakeColumnHeader("3. CURRENT BUILD vs TARGET (Drag divider in Swipe mode)", DarkTheme.Success), 2, 0);

        _picBefore = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(7, 10, 16) };
        _picMockup = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(7, 10, 16) };
        _currentCanvas = new PreviewCanvasPanel { Dock = DockStyle.Fill };

        grid.Controls.Add(_picBefore, 0, 1);
        grid.Controls.Add(_picMockup, 1, 1);
        grid.Controls.Add(_currentCanvas, 2, 1);

        Controls.Add(grid);
        Controls.Add(_lblMetrics);
        Controls.Add(topBar);

        Load += (_, _) =>
        {
            DarkTheme.FitAndCenterDialog(this, logicalWidth: 1420, logicalHeight: 860, minLogicalWidth: 980, minLogicalHeight: 620);
            LoadCurrentAndMockup();
            LoadBeforeMatch();
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    private void LoadCurrentAndMockup()
    {
        string curPath = Path.Combine(_currentStore.OutputDirectory, _currentShot.FileName);
        Bitmap? curBmp = null;
        try
        {
            if (File.Exists(curPath))
                curBmp = ShotComparisonEngine.LoadBitmapUnlocked(curPath);
            _currentCanvas.SetScreenshot(curBmp != null ? (Bitmap)curBmp.Clone() : null, null, null);
        }
        catch (Exception ex)
        {
            curBmp?.Dispose();
            curBmp = null;
            _currentCanvas.SetScreenshot(null, null, null);
            _lblMetrics.ForeColor = DarkTheme.Danger;
            _lblMetrics.Text = $"Could not load current screenshot: {ex.Message}";
        }

        try
        {
            _mockupPath = MockupStore.TryGetMockupPath(_currentStore.OutputDirectory, _currentShot);
            _btnLaunchGhost.Enabled = _mockupPath != null;

            _picMockup.Image = null;
            _mockupBmp?.Dispose();
            _mockupBmp = null;

            if (_mockupPath != null && File.Exists(_mockupPath))
            {
                _mockupBmp = ShotComparisonEngine.LoadBitmapUnlocked(_mockupPath);
                _picMockup.Image = _mockupBmp;
                _currentCanvas.SetTargetMockup((Bitmap)_mockupBmp.Clone());
                ApplyOverlayMode();

                if (curBmp != null)
                {
                    using var diff = MockupStore.ComputeTargetDiff(curBmp, _mockupBmp);
                    _lblMetrics.ForeColor = diff.SimilarityScore >= 0.90 ? DarkTheme.Success : DarkTheme.Accent;
                    _lblMetrics.Text =
                        $"Target Mockup '{Path.GetFileName(_mockupPath)}' ({_mockupBmp.Width}×{_mockupBmp.Height})  ·  " +
                        $"Match vs Current Build: {diff.SimilarityScore * 100:0.0}% similarity (Δ {diff.ChangedPercent:0.00}%, {diff.DiffBoxCount} diff region(s))";
                }
            }
            else
            {
                _currentCanvas.SetTargetMockup(null);
                if (curBmp != null)
                {
                    _lblMetrics.ForeColor = DarkTheme.Muted;
                    _lblMetrics.Text = $"No target mockup attached for screen '{MockupStore.GetScreenKey(_currentShot)}'. Click 'Attach / Replace Mockup...' to link a Figma/HTML export PNG.";
                }
            }
        }
        catch (Exception ex)
        {
            _currentCanvas.SetTargetMockup(null);
            _lblMetrics.ForeColor = DarkTheme.Danger;
            _lblMetrics.Text = $"Could not load target mockup: {ex.Message}";
        }
        finally
        {
            curBmp?.Dispose();
        }
    }

    private void LoadBeforeMatch()
    {
        _picBefore.Image = null;
        _beforeBmp?.Dispose();
        _beforeBmp = null;

        if (_cmbBeforeSession.SelectedItem is not SessionOption opt) return;
        try
        {
            var manifest = SessionStore.TryReadManifestReadOnly(opt.Summary.FullPath);
            if (manifest == null) return;
            string key = MockupStore.GetScreenKey(_currentShot);
            var match = manifest.Shots
                .Where(s => !s.IsVideo)
                .FirstOrDefault(s => string.Equals(MockupStore.GetScreenKey(s), key, StringComparison.OrdinalIgnoreCase))
                ?? manifest.Shots
                    .Where(s => !s.IsVideo)
                    .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.InferredTitle) &&
                        s.InferredTitle.Equals(_currentShot.InferredTitle, StringComparison.OrdinalIgnoreCase));

            if (match != null && SessionStore.IsSafeBareFileName(match.FileName))
            {
                string path = Path.Combine(opt.Summary.FullPath, match.FileName);
                if (File.Exists(path))
                {
                    _beforeBmp = ShotComparisonEngine.LoadBitmapUnlocked(path);
                    _picBefore.Image = _beforeBmp;
                }
            }
        }
        catch { }
    }

    private void AttachMockupFlow()
    {
        using var ofd = new OpenFileDialog
        {
            Title = $"Attach Target Mockup for {MockupStore.GetScreenKey(_currentShot)}",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            MockupStore.AttachMockup(_currentStore, _currentShot, ofd.FileName);
            LoadCurrentAndMockup();
            MockupChanged?.Invoke();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not attach mockup:\n{ex.Message}", "Mockup Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ApplyOverlayMode()
    {
        _currentCanvas.MockupOpacity = _trackOpacity.Value / 100f;
        _currentCanvas.MockupMode = _cmbMode.SelectedIndex switch
        {
            0 => MockupOverlayMode.OnionSkin,
            1 => MockupOverlayMode.SwipeSplit,
            2 => MockupOverlayMode.DiffHeatmap,
            _ => MockupOverlayMode.Off
        };
    }

    private Label MakeColumnHeader(string text, Color color) => new()
    {
        Dock = DockStyle.Fill,
        AutoSize = true,
        UseMnemonic = false,
        ForeColor = color,
        Font = DarkTheme.SmallBold,
        Padding = new Padding(S(4), S(2), S(4), S(6)),
        Text = text
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _picBefore.Image = null;
            _picMockup.Image = null;
            _beforeBmp?.Dispose();
            _mockupBmp?.Dispose();
            _beforeBmp = null;
            _mockupBmp = null;
        }
        base.Dispose(disposing);
    }

    private sealed class SessionOption(SessionSummary summary)
    {
        public SessionSummary Summary { get; } = summary;
        public override string ToString() => $"{Summary.DisplayName} ({Summary.ShotCount})";
    }
}
