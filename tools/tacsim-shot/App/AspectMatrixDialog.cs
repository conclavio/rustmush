using System.Drawing;
using System.Drawing.Imaging;
using TacSimShot.Audit;
using TacSimShot.Compare;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// Resolution &amp; Aspect-Ratio Matrix dialog grouping each screen side-by-side across
/// <c>1600×900</c> (16:9), <c>2560×1080</c> (21:9 ultrawide with 16:9 safe-zone guides),
/// and <c>2560×1440</c> (16:9 QHD), with responsive regression lints and Triptych PNG export.
/// </summary>
public sealed class AspectMatrixDialog : Form
{
    private readonly SessionManager _manager;
    private readonly List<SessionSummary> _allSessions;
    private AspectMatrixReport? _report;
    private Bitmap? _triptychBmp;

    private readonly CheckedListBox _chkSessions;
    private readonly CheckBox _chkSafeZone;
    private readonly Label _lblSummary;
    private readonly ListView _lvScreens;
    private readonly PictureBox _picTriptych;
    private readonly ListView _lvFindings;

    private int S(int px) => DarkTheme.S(this, px);

    public AspectMatrixDialog(SessionManager manager, string? activeSessionFolder = null)
    {
        _manager = manager;
        _allSessions = manager.ListSessions();

        Text = "Resolution & Aspect-Ratio Matrix (1600×900 · 2560×1080 · 2560×1440)";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(S(1420), S(860));
        MinimumSize = new Size(S(980), S(640));
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        KeyPreview = true;
        HandleCreated += (_, _) => DarkTheme.EnableDarkTitleBar(this);

        // ── Top Bar ──────────────────────────────────────────────────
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

        var btnRebuild = DarkTheme.MakeScaledButton(this, "↻ Build Matrix", primary: true);
        btnRebuild.Click += (_, _) => RebuildMatrix();

        _chkSafeZone = DarkTheme.MakeCheckBox("Show 16:9 Safe-Zone Overlay on 21:9", true, DarkTheme.SmallBold);
        _chkSafeZone.Margin = new Padding(S(10), S(7), S(12), 0);
        _chkSafeZone.CheckedChanged += (_, _) => RenderSelectedTriptych();

        var btnExportPng = DarkTheme.MakeScaledButton(this, "Save Triptych PNG...");
        btnExportPng.Click += (_, _) => SaveCurrentTriptych();

        _lblSummary = new Label
        {
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            Margin = new Padding(S(12), S(7), 0, 0),
            Text = "Select one or more sessions to compare breakpoints."
        };
        topBar.Controls.AddRange([btnRebuild, _chkSafeZone, btnExportPng, _lblSummary]);

        // ── Main Split: Left (Session picker + Screen list) | Right (Triptych + Lints) ─
        var mainSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = S(5),
            BackColor = DarkTheme.Border
        };
        mainSplit.Panel1.BackColor = DarkTheme.Surface;
        mainSplit.Panel2.BackColor = DarkTheme.Bg;

        var leftSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = S(4),
            BackColor = DarkTheme.Border
        };
        var lblSess = new Label { Dock = DockStyle.Top, Height = S(26), BackColor = DarkTheme.SurfaceElevated, ForeColor = DarkTheme.Accent, Font = DarkTheme.SmallBold, Padding = new Padding(S(8), S(5), S(8), 0), Text = "SESSIONS TO INCLUDE" };
        _chkSessions = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.None,
            Font = DarkTheme.SmallFont
        };
        foreach (var s in _allSessions)
        {
            bool precheck = string.IsNullOrWhiteSpace(activeSessionFolder)
                ? true
                : string.Equals(s.FolderName, activeSessionFolder, StringComparison.OrdinalIgnoreCase);
            _chkSessions.Items.Add(new SessionChoice(s), precheck);
        }
        if (_chkSessions.CheckedItems.Count == 0 && _chkSessions.Items.Count > 0)
            _chkSessions.SetItemChecked(0, true);
        leftSplit.Panel1.Controls.Add(_chkSessions);
        leftSplit.Panel1.Controls.Add(lblSess);

        var lblScreens = new Label { Dock = DockStyle.Top, Height = S(26), BackColor = DarkTheme.SurfaceElevated, ForeColor = DarkTheme.Accent, Font = DarkTheme.SmallBold, Padding = new Padding(S(8), S(5), S(8), 0), Text = "SCREENS (1600 · 21:9 · QHD)" };
        _lvScreens = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.None,
            Font = DarkTheme.SmallFont
        };
        _lvScreens.Columns.Add("Screen", S(190));
        _lvScreens.Columns.Add("BP", S(48));
        _lvScreens.Columns.Add("Issues", S(58));
        _lvScreens.SelectedIndexChanged += (_, _) => RenderSelectedTriptych();
        leftSplit.Panel2.Controls.Add(_lvScreens);
        leftSplit.Panel2.Controls.Add(lblScreens);
        mainSplit.Panel1.Controls.Add(leftSplit);

        var rightSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = S(5),
            BackColor = DarkTheme.Border
        };
        _picTriptych = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.FromArgb(7, 10, 16)
        };
        rightSplit.Panel1.Controls.Add(_picTriptych);

        var lblLints = new Label { Dock = DockStyle.Top, Height = S(26), BackColor = DarkTheme.SurfaceElevated, ForeColor = DarkTheme.Warning, Font = DarkTheme.SmallBold, Padding = new Padding(S(10), S(5), S(10), 0), Text = "RESPONSIVE REGRESSION LINTS" };
        _lvFindings = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.None,
            Font = DarkTheme.UiFont
        };
        _lvFindings.Columns.Add("Severity", S(84));
        _lvFindings.Columns.Add("Breakpoint", S(106));
        _lvFindings.Columns.Add("Rule", S(180));
        _lvFindings.Columns.Add("Finding", S(240));
        _lvFindings.Columns.Add("Detail", S(420));
        rightSplit.Panel2.Controls.Add(_lvFindings);
        rightSplit.Panel2.Controls.Add(lblLints);
        mainSplit.Panel2.Controls.Add(rightSplit);

        Controls.Add(mainSplit);
        Controls.Add(topBar);

        Load += (_, _) =>
        {
            DarkTheme.FitAndCenterDialog(this, logicalWidth: 1420, logicalHeight: 860, minLogicalWidth: 980, minLogicalHeight: 640);
            DarkTheme.SetSafeSplitterDistance(mainSplit, S(320));
            DarkTheme.SetSafeSplitterDistance(leftSplit, S(170));
            DarkTheme.SetSafeSplitterDistance(rightSplit, Math.Max(S(260), (int)(rightSplit.Height * 0.62)));
            RebuildMatrix();
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    private void RebuildMatrix()
    {
        var sources = new List<(string, string, IReadOnlyList<Models.SessionShotEntry>)>();
        foreach (var item in _chkSessions.CheckedItems.OfType<SessionChoice>())
        {
            try
            {
                var man = SessionStore.TryReadManifestReadOnly(item.Summary.FullPath);
                if (man != null)
                    sources.Add((man.SessionName, item.Summary.FullPath, man.Shots));
            }
            catch { }
        }

        _report = AspectRatioMatrixEngine.BuildMatrix(sources);
        _lblSummary.Text =
            $"{_report.TotalScreens} screen(s) · {_report.CompleteThreeTargetScreens} complete 3-target · {_report.ResponsiveIssueCount} responsive warning(s)";

        _lvScreens.BeginUpdate();
        _lvScreens.Items.Clear();
        foreach (var r in _report.Rows)
        {
            int warns = r.Findings.Count(f => f.Severity != AuditSeverity.Info);
            var it = new ListViewItem(r.ScreenKey)
            {
                Tag = r,
                ForeColor = warns > 0 ? DarkTheme.Warning : (r.HasAllThreeTargets ? DarkTheme.Success : DarkTheme.Text)
            };
            string bp = $"{(r.Slot1600x900 != null ? "1" : "-")}{(r.Slot2560x1080 != null ? "U" : "-")}{(r.Slot2560x1440 != null ? "Q" : "-")}";
            it.SubItems.Add(bp);
            it.SubItems.Add(warns.ToString());
            _lvScreens.Items.Add(it);
        }
        _lvScreens.EndUpdate();

        if (_lvScreens.Items.Count > 0)
            _lvScreens.Items[0].Selected = true;
        else
            RenderSelectedTriptych();
    }

    private void RenderSelectedTriptych()
    {
        _picTriptych.Image = null;
        _triptychBmp?.Dispose();
        _triptychBmp = null;

        _lvFindings.BeginUpdate();
        _lvFindings.Items.Clear();

        if (_lvScreens.SelectedItems.Count > 0 && _lvScreens.SelectedItems[0].Tag is AspectMatrixRow row)
        {
            try
            {
                _triptychBmp = AspectRatioMatrixEngine.RenderTriptychPng(row, _chkSafeZone.Checked);
                _picTriptych.Image = _triptychBmp;
            }
            catch (Exception ex)
            {
                _lblSummary.Text = $"Could not render triptych: {ex.Message}";
            }

            foreach (var f in row.Findings)
            {
                var it = new ListViewItem(f.Severity.ToString().ToUpperInvariant())
                {
                    ForeColor = f.Severity == AuditSeverity.Warning ? DarkTheme.Warning : DarkTheme.Accent
                };
                it.SubItems.Add(f.Breakpoint);
                it.SubItems.Add(f.RuleId);
                it.SubItems.Add(f.Title);
                it.SubItems.Add(f.Detail);
                _lvFindings.Items.Add(it);
            }
        }
        _lvFindings.EndUpdate();
    }

    private void SaveCurrentTriptych()
    {
        if (_triptychBmp == null || _lvScreens.SelectedItems.Count == 0 || _lvScreens.SelectedItems[0].Tag is not AspectMatrixRow row)
            return;

        string safeStem = AspectRatioMatrixEngine.SanitizeFileStem(row.ScreenKey);
        using var sfd = new SaveFileDialog
        {
            Title = "Save Aspect-Ratio Triptych PNG",
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"triptych_{safeStem}.png"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _triptychBmp.Save(sfd.FileName, ImageFormat.Png);
            _lblSummary.Text = $"Saved Triptych PNG -> {Path.GetFileName(sfd.FileName)}";
        }
        catch (Exception ex)
        {
            _lblSummary.Text = $"Could not save triptych PNG: {ex.Message}";
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _picTriptych.Image = null;
            _triptychBmp?.Dispose();
            _triptychBmp = null;
        }
        base.Dispose(disposing);
    }

    private sealed class SessionChoice(SessionSummary summary)
    {
        public SessionSummary Summary { get; } = summary;
        public override string ToString() => $"{Summary.DisplayName} ({Summary.ShotCount})";
    }
}
