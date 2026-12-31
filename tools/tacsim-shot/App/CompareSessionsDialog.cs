using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;
using TacSimShot.Compare;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// Dual-mode Visual &amp; State Comparison Studio dialog:
/// - Tab 1 ("A/B Visual &amp; State Diff"): Swipe slider, Side-by-Side synced pan/zoom, Pixel Diff Heatmap,
///   and recursive tacsim.hud / tacsim.panels JSON diff across two sessions or commits.
/// - Tab 2 ("3-Client Parity Board"): Side-by-side Unity 3D | Web | Terminal triptych for every screen ID
///   plus live panel-feed and field parity matrix highlighting cross-client gaps.
/// </summary>
public sealed class CompareSessionsDialog : Form
{
    private readonly SessionManager _sessionManager;
    private readonly string _initialSessionFolder;
    private readonly string? _initialShotFileName;
    private readonly string? _repoRootPath;

    // Top tab switcher
    private readonly Button _btnTabAb;
    private readonly Button _btnTabParity;
    private readonly Panel _tabAbPage;
    private readonly Panel _tabParityPage;

    // --- Tab 1: A/B Compare ---
    private readonly ComboBox _cmbSessionA;
    private readonly ComboBox _cmbSessionB;
    private readonly Button _btnModeSwipe;
    private readonly Button _btnModeSide;
    private readonly Button _btnModeHeat;
    private readonly CheckBox _chkActualSize;
    private readonly CheckBox _chkBoxes;
    private readonly CheckBox _chkIgnoreVolatile;
    private readonly CheckBox _chkChangedOnly;
    private readonly Button _btnCopyDiff;
    private readonly Button _btnExportDiff;

    private readonly ListBox _lstPairs;
    private readonly Label _lblPairStats;
    private readonly CompareCanvasPanel _compareCanvas;
    private readonly ListView _lvStateDiff;
    private readonly Label _lblStateSummary;

    private List<SessionSummary> _sessions = new();
    private List<ShotPairMatch> _allPairs = new();
    private List<ShotPairMatch> _visiblePairs = new();
    private readonly Dictionary<string, (double ChangedPct, double Similarity)> _pairDiffCache = new(StringComparer.OrdinalIgnoreCase);
    private Bitmap? _loadedLeft;
    private Bitmap? _loadedRight;
    private VisualDiffResult? _currentVisualDiff;
    private int _expectedParityClients = 3;

    private static string PairCacheKey(ShotPairMatch pair) =>
        $"{pair.LeftPath ?? string.Empty}|{pair.RightPath ?? string.Empty}";

    // --- Tab 2: 3-Client Parity ---
    private readonly ComboBox _cmbParityUnity;
    private readonly ComboBox _cmbParityWeb;
    private readonly ComboBox _cmbParityTerm;
    private readonly CheckBox _chkGapsOnly;
    private readonly Button _btnRefreshParity;
    private readonly ListBox _lstParityScreens;
    private readonly PictureBox _picUnity;
    private readonly PictureBox _picWeb;
    private readonly PictureBox _picTerm;
    private readonly Label _lblUnityCap;
    private readonly Label _lblWebCap;
    private readonly Label _lblTermCap;
    private readonly ListView _lvParityFields;
    private readonly Label _lblParitySummary;

    private List<ScreenParityRow> _parityRows = new();
    private bool _parityLoaded;

    private sealed record SessionChoice(string FolderName, string Label)
    {
        public override string ToString() => Label;
    }

    public CompareSessionsDialog(
        SessionManager sessionManager,
        string currentSessionFolder,
        string? focusShotFileName = null,
        string? repoRootPath = null)
    {
        _sessionManager = sessionManager;
        _initialSessionFolder = currentSessionFolder;
        _initialShotFileName = focusShotFileName;
        _repoRootPath = repoRootPath;

        Text = "TacSim Shot — Visual Diff & 3-Client Parity";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(DarkTheme.S(this, 1460), DarkTheme.S(this, 920));
        MinimumSize = new Size(DarkTheme.S(this, 1020), DarkTheme.S(this, 680));
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        KeyPreview = true;
        HandleCreated += (_, _) => DarkTheme.EnableDarkTitleBar(this);
        Load += (_, _) => DarkTheme.FitAndCenterDialog(this, logicalWidth: 1460, logicalHeight: 920, minLogicalWidth: 1020, minLogicalHeight: 680);

        // ── Top Segmented Tab Strip ──────────────────────────────────
        var topStrip = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Top,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(DarkTheme.S(this, 12), DarkTheme.S(this, 7), DarkTheme.S(this, 12), DarkTheme.S(this, 7))
        };
        topStrip.Paint += (_, e) =>
        {
            using var p = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(p, 0, topStrip.Height - 1, topStrip.Width, topStrip.Height - 1);
        };

        _btnTabAb = DarkTheme.MakeScaledButton(this, "⇄  A/B Visual & State Diff", primary: true);
        _btnTabAb.Click += (_, _) => SwitchMainTab(parity: false);
        _btnTabParity = DarkTheme.MakeScaledButton(this, "▦  3-Client Parity (Unity · Web · Terminal)");
        _btnTabParity.Click += (_, _) => SwitchMainTab(parity: true);
        var btnAspectMatrix = DarkTheme.MakeScaledButton(this, "⊞  Aspect-Ratio Matrix (16:9 · 21:9 · QHD)");
        btnAspectMatrix.Click += (_, _) =>
        {
            using var dlg = new AspectMatrixDialog(_sessionManager, _initialSessionFolder);
            dlg.ShowDialog(this);
        };
        var btnBurndown = DarkTheme.MakeScaledButton(this, "📊  Burndown & Baseline Gate");
        btnBurndown.Click += (_, _) =>
        {
            try
            {
                string? curDir = _sessionManager.FindSession(_initialSessionFolder);
                if (curDir == null)
                {
                    MessageBox.Show(this, $"Session '{_initialSessionFolder}' no longer exists on disk.", "Session Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                var curStore = new SessionStore(curDir);
                using var dlg = new BurndownDialog(_sessionManager, curStore, _repoRootPath);
                dlg.ShowDialog(this);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not open Burndown dashboard:\n{ex.Message}", "Burndown Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        topStrip.Controls.AddRange([_btnTabAb, _btnTabParity, btnAspectMatrix, btnBurndown]);

        var contentHost = new Panel { Dock = DockStyle.Fill, BackColor = DarkTheme.Bg };

        // ═════════════════════════════════════════════════════════════
        // TAB 1: A/B VISUAL & STATE DIFF
        // ═════════════════════════════════════════════════════════════
        _tabAbPage = new Panel { Dock = DockStyle.Fill, BackColor = DarkTheme.Bg };

        var abControls = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Top,
            BackColor = Color.FromArgb(14, 21, 33),
            Padding = new Padding(DarkTheme.S(this, 12), DarkTheme.S(this, 8), DarkTheme.S(this, 12), DarkTheme.S(this, 8))
        };
        abControls.Paint += (_, e) =>
        {
            using var p = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(p, 0, abControls.Height - 1, abControls.Width, abControls.Height - 1);
        };

        var lblA = new Label { Text = "A:", UseMnemonic = false, ForeColor = DarkTheme.Accent, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(0, DarkTheme.S(this, 8), DarkTheme.S(this, 4), 0) };
        _cmbSessionA = MakeCombo(DarkTheme.S(this, 220));
        _cmbSessionA.SelectedIndexChanged += (_, _) => ReloadAbPairs();

        var lblB = new Label { Text = "B:", UseMnemonic = false, ForeColor = DarkTheme.Success, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(DarkTheme.S(this, 8), DarkTheme.S(this, 8), DarkTheme.S(this, 4), 0) };
        _cmbSessionB = MakeCombo(DarkTheme.S(this, 220));
        _cmbSessionB.SelectedIndexChanged += (_, _) => ReloadAbPairs();

        _btnModeSwipe = DarkTheme.MakeScaledButton(this, "Swipe", primary: true);
        _btnModeSwipe.Click += (_, _) => SetCompareMode(CompareViewMode.SwipeSlider);
        _btnModeSide = DarkTheme.MakeScaledButton(this, "Side-by-Side");
        _btnModeSide.Click += (_, _) => SetCompareMode(CompareViewMode.SideBySide);
        _btnModeHeat = DarkTheme.MakeScaledButton(this, "Heatmap");
        _btnModeHeat.Click += (_, _) => SetCompareMode(CompareViewMode.DiffHeatmap);

        _chkActualSize = MakeCheck("1:1 Zoom", false);
        _chkBoxes = MakeCheck("Diff Boxes", true);
        _chkIgnoreVolatile = MakeCheck("Ignore Timestamps", true);

        _btnCopyDiff = DarkTheme.MakeScaledButton(this, "Copy Heatmap");
        _btnCopyDiff.Click += (_, _) => CopyCurrentHeatmap();
        _btnExportDiff = DarkTheme.MakeScaledButton(this, "Export Diff...");
        _btnExportDiff.Click += (_, _) => ExportCurrentHeatmap();

        var btnPrPng = DarkTheme.MakeScaledButton(this, "🖼 PR Before/After PNG");
        btnPrPng.Click += (_, _) => ExportPrShowcasePng();

        var btnPrGif = DarkTheme.MakeScaledButton(this, "🎞 PR Wipe GIF...");
        btnPrGif.Click += async (_, _) => await ExportPrShowcaseGifAsync(btnPrGif);

        abControls.Controls.AddRange([
            lblA, _cmbSessionA, lblB, _cmbSessionB,
            _btnModeSwipe, _btnModeSide, _btnModeHeat,
            _chkActualSize, _chkBoxes, _chkIgnoreVolatile,
            _btnCopyDiff, _btnExportDiff, btnPrPng, btnPrGif
        ]);

        // Main split: left pairs rail | right (canvas top + state diff bottom)
        var abSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 5,
            BackColor = DarkTheme.Border,
            Panel1MinSize = 240,
            Panel2MinSize = 600
        };
        abSplit.Panel1.BackColor = DarkTheme.Surface;
        abSplit.Panel2.BackColor = DarkTheme.Bg;

        var leftHeader = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = DarkTheme.Surface, Padding = new Padding(8, 6, 8, 4) };
        _chkChangedOnly = MakeCheck("Changed only", false);
        _chkChangedOnly.Dock = DockStyle.Right;
        _chkChangedOnly.CheckedChanged += (_, _) => ApplyPairFilter();
        var lblPairsTitle = new Label { Text = "MATCHED SHOTS", ForeColor = DarkTheme.Accent, Font = DarkTheme.SmallBold, Dock = DockStyle.Left, AutoSize = true };
        leftHeader.Controls.Add(lblPairsTitle);
        leftHeader.Controls.Add(_chkChangedOnly);

        _lstPairs = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.Surface,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.None,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 42,
            IntegralHeight = false
        };
        _lstPairs.DrawItem += OnDrawPairItem;
        _lstPairs.SelectedIndexChanged += (_, _) => LoadSelectedPair();

        abSplit.Panel1.Controls.Add(_lstPairs);
        abSplit.Panel1.Controls.Add(leftHeader);

        // Right vertical split: Canvas top | State JSON Diff bottom
        var rightSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 5,
            BackColor = DarkTheme.Border,
            Panel1MinSize = 260,
            Panel2MinSize = 160
        };
        rightSplit.Panel1.BackColor = Color.FromArgb(7, 10, 16);
        rightSplit.Panel2.BackColor = DarkTheme.Surface;

        _lblPairStats = new Label
        {
            Dock = DockStyle.Top,
            Height = 30,
            BackColor = DarkTheme.Surface,
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(10, 6, 10, 4),
            Text = "Select two sessions to compare."
        };
        _compareCanvas = new CompareCanvasPanel { Dock = DockStyle.Fill };
        _chkActualSize.CheckedChanged += (_, _) => _compareCanvas.ActualSizeMode = _chkActualSize.Checked;
        _chkBoxes.CheckedChanged += (_, _) => _compareCanvas.ShowDiffBoxes = _chkBoxes.Checked;
        _chkIgnoreVolatile.CheckedChanged += (_, _) => LoadSelectedPair();
        rightSplit.Panel1.Controls.Add(_compareCanvas);
        rightSplit.Panel1.Controls.Add(_lblPairStats);

        _lblStateSummary = new Label
        {
            Dock = DockStyle.Top,
            Height = 28,
            BackColor = DarkTheme.SurfaceElevated,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(10, 5, 10, 4),
            Text = "STATE & PANEL JSON DIFF (tacsim.hud / tacsim.panels)"
        };

        _lvStateDiff = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = false,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.None,
            Font = DarkTheme.MonoFont
        };
        _lvStateDiff.Columns.Add("Kind", 85);
        _lvStateDiff.Columns.Add("Chunk", 115);
        _lvStateDiff.Columns.Add("Path", 310);
        _lvStateDiff.Columns.Add("Left (A)", 270);
        _lvStateDiff.Columns.Add("Right (B)", 270);

        rightSplit.Panel2.Controls.Add(_lvStateDiff);
        rightSplit.Panel2.Controls.Add(_lblStateSummary);

        abSplit.Panel2.Controls.Add(rightSplit);
        _tabAbPage.Controls.Add(abSplit);
        _tabAbPage.Controls.Add(abControls);

        // ═════════════════════════════════════════════════════════════
        // TAB 2: 3-CLIENT PARITY BOARD (Unity | Web | Terminal)
        // ═════════════════════════════════════════════════════════════
        _tabParityPage = new Panel { Dock = DockStyle.Fill, BackColor = DarkTheme.Bg, Visible = false };

        var parityBar = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Top,
            BackColor = Color.FromArgb(14, 21, 33),
            Padding = new Padding(DarkTheme.S(this, 12), DarkTheme.S(this, 8), DarkTheme.S(this, 12), DarkTheme.S(this, 8))
        };
        parityBar.Paint += (_, e) =>
        {
            using var p = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(p, 0, parityBar.Height - 1, parityBar.Width, parityBar.Height - 1);
        };

        var lblU = new Label { Text = "Unity:", UseMnemonic = false, ForeColor = DarkTheme.Accent, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(0, DarkTheme.S(this, 8), DarkTheme.S(this, 4), 0) };
        _cmbParityUnity = MakeCombo(DarkTheme.S(this, 210));
        var lblW = new Label { Text = "Web:", UseMnemonic = false, ForeColor = DarkTheme.Success, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(DarkTheme.S(this, 8), DarkTheme.S(this, 8), DarkTheme.S(this, 4), 0) };
        _cmbParityWeb = MakeCombo(DarkTheme.S(this, 210));
        var lblT = new Label { Text = "Terminal:", UseMnemonic = false, ForeColor = DarkTheme.Warning, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(DarkTheme.S(this, 8), DarkTheme.S(this, 8), DarkTheme.S(this, 4), 0) };
        _cmbParityTerm = MakeCombo(DarkTheme.S(this, 210));

        _btnRefreshParity = DarkTheme.MakeScaledButton(this, "Rebuild Parity Matrix", primary: true);
        _btnRefreshParity.Click += (_, _) => LoadParityMatrix();

        _chkGapsOnly = MakeCheck("Parity Gaps Only", false);
        _chkGapsOnly.CheckedChanged += (_, _) => DisplaySelectedParityScreen();

        parityBar.Controls.AddRange([lblU, _cmbParityUnity, lblW, _cmbParityWeb, lblT, _cmbParityTerm, _btnRefreshParity, _chkGapsOnly]);

        var paritySplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 5,
            BackColor = DarkTheme.Border,
            Panel1MinSize = 230,
            Panel2MinSize = 650
        };
        paritySplit.Panel1.BackColor = DarkTheme.Surface;
        paritySplit.Panel2.BackColor = DarkTheme.Bg;

        var lblParityListHdr = new Label
        {
            Text = "CATALOG SCREENS (U · W · T)",
            Dock = DockStyle.Top,
            Height = 32,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(8, 7, 8, 4)
        };
        _lstParityScreens = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.Surface,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.None,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 38,
            IntegralHeight = false
        };
        _lstParityScreens.DrawItem += OnDrawParityScreenItem;
        _lstParityScreens.SelectedIndexChanged += (_, _) => DisplaySelectedParityScreen();
        paritySplit.Panel1.Controls.Add(_lstParityScreens);
        paritySplit.Panel1.Controls.Add(lblParityListHdr);

        var parityRightSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 5,
            BackColor = DarkTheme.Border,
            Panel1MinSize = 240,
            Panel2MinSize = 180
        };
        parityRightSplit.Panel1.BackColor = Color.FromArgb(7, 10, 16);
        parityRightSplit.Panel2.BackColor = DarkTheme.Surface;

        // 3-column triptych: Unity | Web | Terminal
        var triptych = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Padding = new Padding(6)
        };
        triptych.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        triptych.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        triptych.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));

        (_picUnity, _lblUnityCap) = AddTriptychCell(triptych, 0, "UNITY (TACSIM 3D)", DarkTheme.Accent);
        (_picWeb, _lblWebCap) = AddTriptychCell(triptych, 1, "WEB (SVELTE)", DarkTheme.Success);
        (_picTerm, _lblTermCap) = AddTriptychCell(triptych, 2, "TERMINAL (TUI / W11TERM)", DarkTheme.Warning);
        parityRightSplit.Panel1.Controls.Add(triptych);

        _lblParitySummary = new Label
        {
            Dock = DockStyle.Top,
            Height = 28,
            BackColor = DarkTheme.SurfaceElevated,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(10, 5, 10, 4),
            Text = "PANEL & DATA FIELD PARITY MATRIX"
        };
        _lvParityFields = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.None,
            Font = DarkTheme.MonoFont
        };
        _lvParityFields.Columns.Add("Category", 105);
        _lvParityFields.Columns.Add("Panel Feed / Field", 380);
        _lvParityFields.Columns.Add("Unity 3D", 90);
        _lvParityFields.Columns.Add("Web", 90);
        _lvParityFields.Columns.Add("Terminal", 90);
        _lvParityFields.Columns.Add("Parity Status", 140);

        parityRightSplit.Panel2.Controls.Add(_lvParityFields);
        parityRightSplit.Panel2.Controls.Add(_lblParitySummary);
        paritySplit.Panel2.Controls.Add(parityRightSplit);

        _tabParityPage.Controls.Add(paritySplit);
        _tabParityPage.Controls.Add(parityBar);

        contentHost.Controls.Add(_tabParityPage);
        contentHost.Controls.Add(_tabAbPage);
        Controls.Add(contentHost);
        Controls.Add(topStrip);

        Load += (_, _) =>
        {
            abSplit.SplitterDistance = 290;
            rightSplit.SplitterDistance = Math.Max(320, (int)(Height * 0.56));
            paritySplit.SplitterDistance = 270;
            parityRightSplit.SplitterDistance = Math.Max(280, (int)(Height * 0.48));
            PopulateSessionLists();
        };

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.KeyCode == Keys.OemOpenBrackets) _compareCanvas.SliderFraction -= 0.05f;
            else if (e.KeyCode == Keys.OemCloseBrackets) _compareCanvas.SliderFraction += 0.05f;
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposeLoadedComparison();
            ClearPictureBox(_picUnity);
            ClearPictureBox(_picWeb);
            ClearPictureBox(_picTerm);
        }
        base.Dispose(disposing);
    }

    private void SwitchMainTab(bool parity)
    {
        _tabAbPage.Visible = !parity;
        _tabParityPage.Visible = parity;
        StyleModeButton(_btnTabAb, !parity);
        StyleModeButton(_btnTabParity, parity);
        if (parity && !_parityLoaded)
            LoadParityMatrix();
    }

    private void SetCompareMode(CompareViewMode mode)
    {
        _compareCanvas.ViewMode = mode;
        StyleModeButton(_btnModeSwipe, mode == CompareViewMode.SwipeSlider);
        StyleModeButton(_btnModeSide, mode == CompareViewMode.SideBySide);
        StyleModeButton(_btnModeHeat, mode == CompareViewMode.DiffHeatmap);
    }

    private static void StyleModeButton(Button btn, bool active)
    {
        btn.BackColor = active ? DarkTheme.Accent : DarkTheme.SurfaceElevated;
        btn.ForeColor = active ? Color.FromArgb(8, 14, 24) : DarkTheme.Text;
        btn.Font = active ? DarkTheme.UiFontBold : DarkTheme.UiFont;
        btn.FlatAppearance.BorderColor = active ? DarkTheme.Accent : DarkTheme.Border;
    }

    private void PopulateSessionLists()
    {
        _sessions = _sessionManager.ListSessions();
        var choices = _sessions.Select(s => new SessionChoice(s.FolderName, $"{s.DisplayName} ({s.ShotCount})")).ToList();

        _cmbSessionA.Items.Clear();
        _cmbSessionB.Items.Clear();
        foreach (var c in choices)
        {
            _cmbSessionA.Items.Add(c);
            _cmbSessionB.Items.Add(c);
        }

        // Parity combos include "(None)" plus every session
        foreach (var cmb in new[] { _cmbParityUnity, _cmbParityWeb, _cmbParityTerm })
        {
            cmb.Items.Clear();
            cmb.Items.Add(new SessionChoice(string.Empty, "(Auto / None)"));
            foreach (var c in choices) cmb.Items.Add(c);
        }

        int curIdx = Math.Max(0, _sessions.FindIndex(s =>
            string.Equals(s.FolderName, _initialSessionFolder, StringComparison.OrdinalIgnoreCase)));
        int otherIdx = _sessions.Count > 1 ? (curIdx == 0 ? 1 : 0) : curIdx;

        if (_cmbSessionA.Items.Count > 0)
        {
            _cmbSessionA.SelectedIndex = curIdx;
            _cmbSessionB.SelectedIndex = otherIdx;
        }

        // Smart default selection for 3-client parity combos
        SelectBestParityCombo(_cmbParityUnity, choices, "unity", curIdx);
        SelectBestParityCombo(_cmbParityWeb, choices, "web", curIdx);
        SelectBestParityCombo(_cmbParityTerm, choices, "term", curIdx);
    }

    private static void SelectBestParityCombo(ComboBox cmb, List<SessionChoice> choices, string keyword, int fallbackIdx)
    {
        int found = choices.FindIndex(c => c.FolderName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                                           c.Label.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        if (found >= 0) cmb.SelectedIndex = found + 1;
        else if (choices.Count > 0) cmb.SelectedIndex = fallbackIdx + 1;
        else cmb.SelectedIndex = 0;
    }

    private void ReloadAbPairs()
    {
        if (_cmbSessionA.SelectedItem is not SessionChoice choiceA ||
            _cmbSessionB.SelectedItem is not SessionChoice choiceB)
            return;

        _pairDiffCache.Clear();
        var storeA = _sessionManager.OpenSession(choiceA.FolderName);
        var storeB = _sessionManager.OpenSession(choiceB.FolderName);
        var manA = storeA.Manifest;
        var manB = storeB.Manifest;

        _allPairs = ShotComparisonEngine.MatchSessions(storeA.OutputDirectory, manA.Shots, storeB.OutputDirectory, manB.Shots);
        ApplyPairFilter();

        if (!string.IsNullOrWhiteSpace(_initialShotFileName))
        {
            int idx = _visiblePairs.FindIndex(p =>
                string.Equals(p.Left?.FileName, _initialShotFileName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.Right?.FileName, _initialShotFileName, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _lstPairs.SelectedIndex = idx;
        }
        if (_lstPairs.SelectedIndex < 0 && _lstPairs.Items.Count > 0)
            _lstPairs.SelectedIndex = 0;
    }

    private void ApplyPairFilter()
    {
        var previousSelection = _lstPairs.SelectedItem as ShotPairMatch;
        bool changedOnly = _chkChangedOnly.Checked;

        if (changedOnly)
        {
            // Populate visual diff cache for any unvisited matched pair so "Changed only"
            // accurately filters identical pairs without building full heatmaps.
            foreach (var p in _allPairs)
            {
                if (p.Kind is ShotMatchKind.OnlyInA or ShotMatchKind.OnlyInB) continue;
                string key = PairCacheKey(p);
                if (_pairDiffCache.ContainsKey(key)) continue;
                if (string.IsNullOrEmpty(p.LeftPath) || string.IsNullOrEmpty(p.RightPath) ||
                    !File.Exists(p.LeftPath) || !File.Exists(p.RightPath))
                    continue;
                try
                {
                    using var lb = ShotComparisonEngine.LoadBitmapUnlocked(p.LeftPath);
                    using var rb = ShotComparisonEngine.LoadBitmapUnlocked(p.RightPath);
                    using var diff = ShotComparisonEngine.ComputeVisualDiff(lb, rb, channelThreshold: 10, buildHeatmap: false);
                    _pairDiffCache[key] = (diff.ChangedPercent, diff.SimilarityScore);
                }
                catch { }
            }
        }

        _visiblePairs = _allPairs.Where(p =>
        {
            if (!changedOnly) return true;
            if (p.Kind is ShotMatchKind.OnlyInA or ShotMatchKind.OnlyInB) return true;
            return !_pairDiffCache.TryGetValue(PairCacheKey(p), out var cached) || cached.ChangedPct > 0.001;
        }).ToList();

        _lstPairs.BeginUpdate();
        _lstPairs.Items.Clear();
        foreach (var p in _visiblePairs) _lstPairs.Items.Add(p);
        _lstPairs.EndUpdate();

        if (_visiblePairs.Count == 0)
        {
            LoadSelectedPair();
            return;
        }

        int keepIdx = previousSelection != null
            ? _visiblePairs.FindIndex(p => string.Equals(PairCacheKey(p), PairCacheKey(previousSelection), StringComparison.OrdinalIgnoreCase))
            : -1;
        _lstPairs.SelectedIndex = keepIdx >= 0 ? keepIdx : 0;
    }

    private void LoadSelectedPair()
    {
        DisposeLoadedComparison();
        _lvStateDiff.Items.Clear();

        if (_lstPairs.SelectedItem is not ShotPairMatch pair)
        {
            _compareCanvas.SetComparison(null, "A", null, "B", null, null);
            _lblPairStats.Text = "Select a shot pair to compare.";
            return;
        }

        string labelA = pair.Left != null ? $"A · {pair.Left.FileName}" : "A · (Missing)";
        string labelB = pair.Right != null ? $"B · {pair.Right.FileName}" : "B · (Missing)";

        try
        {
            if (pair.LeftPath != null && File.Exists(pair.LeftPath))
                _loadedLeft = ShotComparisonEngine.LoadBitmapUnlocked(pair.LeftPath);
            if (pair.RightPath != null && File.Exists(pair.RightPath))
                _loadedRight = ShotComparisonEngine.LoadBitmapUnlocked(pair.RightPath);

            if (_loadedLeft != null && _loadedRight != null)
            {
                _currentVisualDiff = ShotComparisonEngine.ComputeVisualDiff(_loadedLeft, _loadedRight, channelThreshold: 10, buildHeatmap: true);
                _pairDiffCache[PairCacheKey(pair)] = (_currentVisualDiff.ChangedPercent, _currentVisualDiff.SimilarityScore);
                _lstPairs.Invalidate();
            }
        }
        catch (Exception ex)
        {
            DisposeLoadedComparison();
            _lblPairStats.Text = $"Could not load pair images: {ex.Message}";
            return;
        }

        _compareCanvas.SetComparison(
            _loadedLeft,
            labelA,
            _loadedRight,
            labelB,
            _currentVisualDiff?.HeatmapBitmap,
            _currentVisualDiff?.ChangedRegions);

        var stateDiff = ShotComparisonEngine.ComputeStateDiffFromFiles(
            pair.LeftPath, pair.RightPath, ignoreVolatileTimestamps: _chkIgnoreVolatile.Checked);

        PopulateStateDiffList(stateDiff);

        var sb = new StringBuilder();
        if (_currentVisualDiff != null)
        {
            sb.Append($"Changed: {_currentVisualDiff.ChangedPercent:0.00}% ({_currentVisualDiff.ChangedPixels:N0} px)  ·  ");
            sb.Append($"Similarity: {_currentVisualDiff.SimilarityScore * 100.0:0.0}%  ·  ");
            sb.Append($"{_currentVisualDiff.LeftWidth}×{_currentVisualDiff.LeftHeight} vs {_currentVisualDiff.RightWidth}×{_currentVisualDiff.RightHeight}");
            if (_currentVisualDiff.SizeMismatch) sb.Append(" [RESIZED]");
            sb.Append($"  ·  {_currentVisualDiff.ChangedRegions.Count} changed region(s)");
        }
        else
        {
            sb.Append(pair.Kind == ShotMatchKind.OnlyInA ? "Only present in Session A" : "Only present in Session B");
        }
        sb.Append($"  ·  {stateDiff.Entries.Count} state/panel diff(s)");
        _lblPairStats.Text = sb.ToString();
    }

    private void PopulateStateDiffList(StateDiffSummary summary)
    {
        _lvStateDiff.BeginUpdate();
        _lvStateDiff.Items.Clear();
        foreach (var entry in summary.Entries)
        {
            var lvi = new ListViewItem(entry.Kind.ToString().ToUpperInvariant());
            lvi.SubItems.Add(entry.Chunk);
            lvi.SubItems.Add(entry.Path);
            lvi.SubItems.Add(entry.LeftValue ?? "—");
            lvi.SubItems.Add(entry.RightValue ?? "—");
            lvi.ForeColor = entry.Kind switch
            {
                StateDiffKind.Added => DarkTheme.Success,
                StateDiffKind.Removed => DarkTheme.Danger,
                _ => DarkTheme.Warning
            };
            _lvStateDiff.Items.Add(lvi);
        }
        _lvStateDiff.EndUpdate();

        var parts = new List<string> { $"STATE & PANEL DIFF ({summary.Entries.Count})" };
        if (summary.ModalsAdded.Count > 0) parts.Add($"+Modals: {string.Join(", ", summary.ModalsAdded)}");
        if (summary.ModalsRemoved.Count > 0) parts.Add($"-Modals: {string.Join(", ", summary.ModalsRemoved)}");
        if (summary.FeedsAdded.Count > 0) parts.Add($"+Feeds: {summary.FeedsAdded.Count}");
        if (summary.FeedsRemoved.Count > 0) parts.Add($"-Feeds: {summary.FeedsRemoved.Count}");
        if (summary.FeedsChanged.Count > 0) parts.Add($"ΔFeeds: {summary.FeedsChanged.Count}");
        _lblStateSummary.Text = string.Join("  ·  ", parts);
    }

    private void LoadParityMatrix()
    {
        _parityLoaded = true;
        var slotChoices = new (ComboBox Combo, string Role)[]
        {
            (_cmbParityUnity, "unity"),
            (_cmbParityWeb, "web"),
            (_cmbParityTerm, "terminal")
        };

        var folderRoles = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        int selectedSlots = 0;
        foreach (var (cmb, role) in slotChoices)
        {
            if (cmb.SelectedItem is SessionChoice sc && !string.IsNullOrEmpty(sc.FolderName))
            {
                selectedSlots++;
                if (!folderRoles.TryGetValue(sc.FolderName, out var roles))
                {
                    roles = new List<string>();
                    folderRoles[sc.FolderName] = roles;
                }
                roles.Add(role);
            }
        }
        _expectedParityClients = Math.Max(1, selectedSlots);

        var sources = new List<(string SessionName, string SessionDir, IReadOnlyList<SessionShotEntry> Shots, string? RoleHint)>();
        foreach (var (folder, roles) in folderRoles)
        {
            var store = _sessionManager.OpenSession(folder);
            var man = store.Manifest;
            // If a session is assigned to a single dropdown slot, pass that slot's role hint;
            // if the same mixed session is shared across multiple dropdowns, auto-classify by shot tags/metadata.
            string? roleHint = roles.Count == 1 ? roles[0] : null;
            sources.Add((man.SessionName, store.OutputDirectory, man.Shots, roleHint));
        }

        _parityRows = ShotComparisonEngine.BuildParityMatrix(sources, _expectedParityClients);
        _lstParityScreens.BeginUpdate();
        _lstParityScreens.Items.Clear();
        foreach (var row in _parityRows) _lstParityScreens.Items.Add(row);
        _lstParityScreens.EndUpdate();

        if (_lstParityScreens.Items.Count > 0)
            _lstParityScreens.SelectedIndex = 0;
        else
            DisplaySelectedParityScreen();
    }

    private void DisplaySelectedParityScreen()
    {
        ClearPictureBox(_picUnity);
        ClearPictureBox(_picWeb);
        ClearPictureBox(_picTerm);
        _lvParityFields.Items.Clear();

        if (_lstParityScreens.SelectedItem is not ScreenParityRow row)
        {
            _lblUnityCap.Text = "UNITY (TACSIM 3D) — None";
            _lblWebCap.Text = "WEB (SVELTE) — None";
            _lblTermCap.Text = "TERMINAL (TUI) — None";
            _lblParitySummary.Text = "PANEL & DATA FIELD PARITY MATRIX — No screens found in selected sessions.";
            return;
        }

        BindTriptychSlot(_picUnity, _lblUnityCap, "UNITY", row.Unity);
        BindTriptychSlot(_picWeb, _lblWebCap, "WEB", row.Web);
        BindTriptychSlot(_picTerm, _lblTermCap, "TERMINAL", row.Terminal);

        var filtered = _chkGapsOnly.Checked
            ? row.Fields.Where(f => f.Status != ClientParityStatus.FullParity).ToList()
            : row.Fields;

        _lvParityFields.BeginUpdate();
        foreach (var f in filtered)
        {
            var lvi = new ListViewItem(f.Category);
            lvi.SubItems.Add(f.Key);
            lvi.SubItems.Add(f.InUnity ? "✓" : "—");
            lvi.SubItems.Add(f.InWeb ? "✓" : "—");
            lvi.SubItems.Add(f.InTerminal ? "✓" : "—");
            lvi.SubItems.Add(f.Status switch
            {
                ClientParityStatus.FullParity => "Full Parity",
                ClientParityStatus.Partial => "Partial Gap",
                _ => "Single Client"
            });
            lvi.ForeColor = f.Status switch
            {
                ClientParityStatus.FullParity => DarkTheme.Success,
                ClientParityStatus.Partial => DarkTheme.Warning,
                _ => DarkTheme.Muted
            };
            _lvParityFields.Items.Add(lvi);
        }
        _lvParityFields.EndUpdate();

        _lblParitySummary.Text =
            $"PARITY FOR '{row.ScreenId}'  ·  {row.ClientCount}/3 clients captured  ·  " +
            $"{row.Fields.Count} feeds/fields tracked  ·  {row.GapCount} parity gap(s)";
    }

    private static void BindTriptychSlot(PictureBox pic, Label caption, string prefix, ClientShotSlot? slot)
    {
        if (slot == null || !File.Exists(slot.FilePath))
        {
            caption.Text = $"{prefix} — Not captured";
            return;
        }

        try
        {
            pic.Image = ShotComparisonEngine.LoadBitmapUnlocked(slot.FilePath);
            caption.Text = $"{prefix} — {slot.Entry.Width}×{slot.Entry.Height} ({slot.FeedFields.Count} feeds · {slot.SessionName})";
        }
        catch
        {
            caption.Text = $"{prefix} — Load failed";
        }
    }

    private void CopyCurrentHeatmap()
    {
        var bmp = _currentVisualDiff?.HeatmapBitmap;
        if (bmp == null) return;
        if (ClipboardHelper.TryCopyBitmapAndPng(bmp, null, out string? err))
            _lblPairStats.Text = "Copied diff heatmap image to clipboard.  " + _lblPairStats.Text;
        else
            _lblPairStats.Text = $"Clipboard copy failed: {err}";
    }

    private void ExportCurrentHeatmap()
    {
        var bmp = _currentVisualDiff?.HeatmapBitmap;
        if (bmp == null) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Export Pixel Diff Heatmap PNG",
            Filter = "PNG Image (*.png)|*.png",
            FileName = "visual-diff-heatmap.png"
        };
        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            bmp.Save(sfd.FileName, ImageFormat.Png);
            _lblPairStats.Text = $"Saved diff heatmap to {Path.GetFileName(sfd.FileName)}";
        }
    }

    private void ExportPrShowcasePng()
    {
        if (_lstPairs.SelectedItem is not ShotPairMatch pair ||
            string.IsNullOrEmpty(pair.LeftPath) || string.IsNullOrEmpty(pair.RightPath) ||
            !File.Exists(pair.LeftPath) || !File.Exists(pair.RightPath))
        {
            _lblPairStats.Text = "Select a matched Before/After pair first.";
            return;
        }

        string safeStem = AspectRatioMatrixEngine.SanitizeFileStem(pair.MatchKey);
        using var sfd = new SaveFileDialog
        {
            Title = "Save PR Before/After Composite PNG",
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"showcase_{safeStem}.png"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var composite = TacSimShot.Export.ShowcaseGenerator.RenderBeforeAfterCompositePng(
                pair.LeftPath, pair.RightPath, pair.DisplayLabel);
            composite.Save(sfd.FileName, ImageFormat.Png);
            _lblPairStats.Text = $"Saved PR Before/After showcase PNG -> {Path.GetFileName(sfd.FileName)}";
        }
        catch (Exception ex)
        {
            _lblPairStats.Text = $"Could not export showcase PNG: {ex.Message}";
        }
    }

    private async Task ExportPrShowcaseGifAsync(Button triggerButton)
    {
        if (_lstPairs.SelectedItem is not ShotPairMatch pair ||
            string.IsNullOrEmpty(pair.LeftPath) || string.IsNullOrEmpty(pair.RightPath) ||
            !File.Exists(pair.LeftPath) || !File.Exists(pair.RightPath))
        {
            _lblPairStats.Text = "Select a matched Before/After pair first.";
            return;
        }

        string safeStem = AspectRatioMatrixEngine.SanitizeFileStem(pair.MatchKey);
        using var sfd = new SaveFileDialog
        {
            Title = "Export PR Before/After Wipe-Reveal GIF",
            Filter = "Animated GIF (*.gif)|*.gif",
            FileName = $"wipe_{safeStem}.gif"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        string leftPath = pair.LeftPath;
        string rightPath = pair.RightPath;
        string label = pair.DisplayLabel;
        string outPath = sfd.FileName;

        triggerButton.Enabled = false;
        UseWaitCursor = true;
        _lblPairStats.Text = "Encoding PR Wipe-Reveal GIF...";
        try
        {
            int frames = await Task.Run(() => TacSimShot.Export.ShowcaseGenerator.ExportBeforeAfterWipeGif(
                leftPath, rightPath, outPath, label));
            if (!IsDisposed && !Disposing)
                _lblPairStats.Text = $"Exported PR Wipe-Reveal GIF ({frames} frames) -> {Path.GetFileName(outPath)}";
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
                _lblPairStats.Text = $"Could not export showcase GIF: {ex.Message}";
        }
        finally
        {
            if (!IsDisposed && !Disposing)
            {
                triggerButton.Enabled = true;
                UseWaitCursor = false;
            }
        }
    }

    private void OnDrawPairItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _lstPairs.Items.Count) return;
        var pair = (ShotPairMatch)_lstPairs.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;

        using var bg = new SolidBrush(selected ? DarkTheme.Selection : DarkTheme.Surface);
        e.Graphics.FillRectangle(bg, e.Bounds);

        using var titleBr = new SolidBrush(DarkTheme.Text);
        e.Graphics.DrawString(pair.DisplayLabel, DarkTheme.SmallBold, titleBr, e.Bounds.X + 8, e.Bounds.Y + 4);

        string badge;
        Color badgeColor;
        if (pair.Kind == ShotMatchKind.OnlyInA)
        {
            badge = "ONLY IN A";
            badgeColor = DarkTheme.Accent;
        }
        else if (pair.Kind == ShotMatchKind.OnlyInB)
        {
            badge = "ONLY IN B";
            badgeColor = DarkTheme.Success;
        }
        else if (_pairDiffCache.TryGetValue(PairCacheKey(pair), out var cached))
        {
            badge = cached.ChangedPct <= 0.001 ? "IDENTICAL (0%)" : $"Δ {cached.ChangedPct:0.00}%  ·  Sim {cached.Similarity * 100:0.0}%";
            badgeColor = cached.ChangedPct <= 0.001 ? DarkTheme.Success : (cached.ChangedPct < 15.0 ? DarkTheme.Warning : DarkTheme.Danger);
        }
        else
        {
            badge = pair.Kind.ToString();
            badgeColor = DarkTheme.Muted;
        }

        using var subBr = new SolidBrush(badgeColor);
        e.Graphics.DrawString(badge, DarkTheme.SmallFont, subBr, e.Bounds.X + 8, e.Bounds.Y + 22);

        using var sep = new Pen(DarkTheme.Border);
        e.Graphics.DrawLine(sep, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
    }

    private void OnDrawParityScreenItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _lstParityScreens.Items.Count) return;
        var row = (ScreenParityRow)_lstParityScreens.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;

        using var bg = new SolidBrush(selected ? DarkTheme.Selection : DarkTheme.Surface);
        e.Graphics.FillRectangle(bg, e.Bounds);

        using var titleBr = new SolidBrush(DarkTheme.Text);
        e.Graphics.DrawString(row.ScreenId, DarkTheme.SmallBold, titleBr, e.Bounds.X + 8, e.Bounds.Y + 3);

        int px = e.Bounds.X + 8;
        int py = e.Bounds.Y + 20;
        DrawMiniBadge(e.Graphics, "U", row.Unity != null, DarkTheme.Accent, ref px, py);
        DrawMiniBadge(e.Graphics, "W", row.Web != null, DarkTheme.Success, ref px, py);
        DrawMiniBadge(e.Graphics, "T", row.Terminal != null, DarkTheme.Warning, ref px, py);

        string gapText;
        Color gapColor;
        if (row.Fields.Count == 0)
        {
            gapText = row.ClientCount <= 1 ? "1 client · no panels" : $"{row.ClientCount}/{_expectedParityClients} · no panels";
            gapColor = DarkTheme.Muted;
        }
        else if (row.GapCount == 0 && row.ClientCount >= Math.Max(2, _expectedParityClients))
        {
            gapText = "full parity";
            gapColor = DarkTheme.Success;
        }
        else if (row.GapCount == 0)
        {
            gapText = $"{row.ClientCount}/{_expectedParityClients} clients";
            gapColor = DarkTheme.Warning;
        }
        else
        {
            gapText = $"{row.GapCount} gap(s)";
            gapColor = DarkTheme.Warning;
        }
        using var gapBr = new SolidBrush(gapColor);
        e.Graphics.DrawString(gapText, DarkTheme.SmallFont, gapBr, px + 6, py);

        using var sep = new Pen(DarkTheme.Border);
        e.Graphics.DrawLine(sep, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
    }

    private static void DrawMiniBadge(Graphics g, string letter, bool present, Color color, ref int x, int y)
    {
        var rect = new Rectangle(x, y, 20, 15);
        using var bg = new SolidBrush(present ? Color.FromArgb(45, color) : Color.FromArgb(24, 30, 42));
        using var pen = new Pen(present ? color : DarkTheme.Border);
        using var fg = new SolidBrush(present ? color : DarkTheme.Muted);
        g.FillRectangle(bg, rect);
        g.DrawRectangle(pen, rect);
        g.DrawString(letter, DarkTheme.SmallBold, fg, x + 4, y - 1);
        x += 24;
    }

    private static (PictureBox Pic, Label Caption) AddTriptychCell(TableLayoutPanel table, int col, string title, Color accent)
    {
        var container = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(4),
            Margin = new Padding(4)
        };
        var lbl = new Label
        {
            Text = title,
            Dock = DockStyle.Top,
            Height = 24,
            ForeColor = accent,
            Font = DarkTheme.SmallBold,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var pic = new PictureBox
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(7, 10, 16),
            SizeMode = PictureBoxSizeMode.Zoom
        };
        container.Controls.Add(pic);
        container.Controls.Add(lbl);
        table.Controls.Add(container, col, 0);
        return (pic, lbl);
    }

    private static ComboBox MakeCombo(int width) => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        BackColor = DarkTheme.InputBg,
        ForeColor = DarkTheme.Text,
        FlatStyle = FlatStyle.Flat,
        Font = DarkTheme.SmallBold,
        Width = width,
        Margin = new Padding(0, 4, 4, 0)
    };

    private static CheckBox MakeCheck(string text, bool isChecked) => new()
    {
        Text = text,
        Checked = isChecked,
        ForeColor = DarkTheme.Text,
        Font = DarkTheme.SmallBold,
        AutoSize = true,
        Margin = new Padding(8, 8, 2, 0),
        Cursor = Cursors.Hand
    };

    private void DisposeLoadedComparison()
    {
        if (!_compareCanvas.IsDisposed)
            _compareCanvas.SetComparison(null, "A", null, "B", null, null);
        _currentVisualDiff?.Dispose();
        _currentVisualDiff = null;
        _loadedLeft?.Dispose();
        _loadedLeft = null;
        _loadedRight?.Dispose();
        _loadedRight = null;
    }

    private static void ClearPictureBox(PictureBox pic)
    {
        var old = pic.Image;
        pic.Image = null;
        old?.Dispose();
    }
}
