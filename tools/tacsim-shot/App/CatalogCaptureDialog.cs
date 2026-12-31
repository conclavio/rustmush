using System.Drawing;
using TacSimShot.Capture;
using TacSimShot.Catalog;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// Interactive dark-mode Studio dialog for capturing the fixture-backed TacSim screen catalog
/// (<c>docs/interface/screens.json</c>). Lets the user pick groups or individual screens,
/// choose resolution and target session, and watch each captured screenshot (with full
/// embedded PNG iTXt metadata and OCR/CV telemetry) stream live into the Studio filmstrip.
/// </summary>
public sealed class CatalogCaptureDialog : Form
{
    private sealed record ResolutionPreset(string Label, IReadOnlyList<CatalogResolution> Sizes)
    {
        public override string ToString() => Label;
    }

    private sealed record ScreenListItem(ScreenCatalogEntry Entry)
    {
        public override string ToString() => $"{Entry.Id}  —  {Entry.Title}  [{Entry.Group}]";
    }

    private sealed record GroupListItem(string GroupName, int Count)
    {
        public override string ToString() => $"{GroupName} ({Count})";
    }

    private readonly SessionManager _sessionManager;
    private readonly SessionStore _currentStore;
    private readonly IReadOnlyList<IScreenCatalogRunner> _runners;
    private readonly Action<SessionStore, CompletedShot>? _onShotIngested;
    private readonly Action<SessionStore>? _onTargetSessionReady;

    private readonly TextBox _txtRepoRoot;
    private readonly Button _btnBrowseRepo;
    private readonly ComboBox _cmbRunner;
    private readonly Button _btnBuildPlayer;
    private readonly Button _btnBrowsePlayer;
    private readonly Button _btnImportAssets;
    private readonly Button _btnBuildTools;
    private readonly Label _lblRunnerStatus;
    private readonly Label _lblAssetsStatus;
    private string? _assetVaultPath;

    private readonly RadioButton _radNewSession;
    private readonly RadioButton _radCurrentSession;
    private readonly TextBox _txtNewSessionName;
    private readonly ComboBox _cmbResolution;
    private readonly CheckBox _chkEnableOcr;
    private readonly CheckBox _chkPreferOpenEditor;

    private readonly TextBox _txtSearch;
    private readonly Button _btnSelectAll;
    private readonly Button _btnSelectNone;
    private readonly Label _lblSelectionCount;
    private readonly CheckedListBox _lstGroups;
    private readonly CheckedListBox _lstScreens;

    private readonly ProgressBar _progressBar;
    private readonly Label _lblProgressStatus;
    private readonly TextBox _txtLog;
    private readonly Button _btnStart;
    private readonly Button _btnCancelRun;
    private readonly Button _btnClose;

    private ScreenCatalog? _catalog;
    private List<ScreenCatalogEntry> _clientScreens = new();
    private readonly HashSet<string> _selectedIds = new(StringComparer.OrdinalIgnoreCase);
    private string? _resolutionPresetsClientId;
    private string? _loadedRepoRoot;
    private CatalogRunnerAvailability? _lastAvailability;
    private bool _suppressCheckEvents;

    private CancellationTokenSource? _cts;
    private bool _running;
    private bool _closePending;

    public string? SelectedRepoRoot =>
        string.IsNullOrWhiteSpace(_txtRepoRoot.Text) ? null : _txtRepoRoot.Text.Trim();

    public string? SelectedCatalogPlayerPath =>
        _runners.OfType<UnityStandaloneCatalogRunner>().FirstOrDefault()?.CustomPlayerPath;

    public string? SelectedAssetVaultPath => _assetVaultPath;

    public SessionStore? TargetStore { get; private set; }
    public CatalogRunSummary? LastSummary { get; private set; }

    public CatalogCaptureDialog(
        SessionManager sessionManager,
        SessionStore currentStore,
        string? initialRepoRoot,
        bool defaultEnableOcr,
        IReadOnlyList<IScreenCatalogRunner> runners,
        Action<SessionStore>? onTargetSessionReady = null,
        Action<SessionStore, CompletedShot>? onShotIngested = null,
        string? initialAssetVaultPath = null)
    {
        _sessionManager = sessionManager;
        _currentStore = currentStore;
        _runners = runners;
        _onTargetSessionReady = onTargetSessionReady;
        _onShotIngested = onShotIngested;
        _assetVaultPath = WorkspaceBuildTools.ResolveAssetVaultPath(initialAssetVaultPath) ?? initialAssetVaultPath;

        Text = "TacSim Shot — Screen Catalog Capture";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(DarkTheme.S(this, 860), DarkTheme.S(this, 620));
        ClientSize = new Size(DarkTheme.S(this, 1020), DarkTheme.S(this, 760));
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        Load += (_, _) => DarkTheme.FitAndCenterDialog(this, logicalWidth: 1020, logicalHeight: 760, minLogicalWidth: 860, minLogicalHeight: 620);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14),
            ColumnCount = 1,
            RowCount = 5
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 0: Repo & Runner
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 1: Target Session & Options
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 62)); // 2: Screen Picker
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 38)); // 3: Live Progress & Log
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 4: Action Buttons

        // ── 0. REPOSITORY & RUNNER SECTION ───────────────────────────
        var repoBox = MakeSection("REPOSITORY, RUNNER & WORKTREE TOOLS", out var repoBody);
        var repoGrid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 4 };
        repoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        repoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        repoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        repoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _txtRepoRoot = DarkTheme.MakeTextBox("Path to rustmush repository or worktree...");
        _txtRepoRoot.Dock = DockStyle.Fill;
        _txtRepoRoot.Margin = new Padding(6, 3, 6, 4);
        _txtRepoRoot.Text = ScreenCatalog.FindRepoRoot(initialRepoRoot) ?? initialRepoRoot ?? string.Empty;
        _txtRepoRoot.Leave += (_, _) => LoadCatalogFromInput();
        _txtRepoRoot.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                LoadCatalogFromInput();
            }
        };

        _btnBrowseRepo = DarkTheme.MakeScaledButton(this, "Browse...", minLogicalWidth: 94);
        _btnBrowseRepo.Click += (_, _) => BrowseRepoRoot();

        var btnReload = DarkTheme.MakeScaledButton(this, "Reload", minLogicalWidth: 80);
        btnReload.Click += (_, _) => LoadCatalogFromInput();

        _cmbRunner = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.UiFont,
            Dock = DockStyle.Fill,
            Margin = new Padding(6, 4, 6, 2)
        };
        foreach (var r in _runners) _cmbRunner.Items.Add(r.DisplayName);
        if (_cmbRunner.Items.Count > 0)
        {
            // Prefer first available runner (e.g. Standalone Player if built, else Unity Editor)
            string probeRepo = _txtRepoRoot.Text.Trim();
            int bestIdx = 0;
            for (int i = 0; i < _runners.Count; i++)
            {
                if (_runners[i].CheckAvailability(probeRepo).Available)
                {
                    bestIdx = i;
                    break;
                }
            }
            _cmbRunner.SelectedIndex = bestIdx;
        }
        _cmbRunner.SelectedIndexChanged += (_, _) => { RefreshRunnerAvailability(); PopulateCatalogLists(); };

        _btnBuildPlayer = DarkTheme.MakeScaledButton(this, "Build Player", minLogicalWidth: 108);
        _btnBuildPlayer.Click += async (_, _) => await BuildStandalonePlayerAsync();

        _btnBrowsePlayer = DarkTheme.MakeScaledButton(this, "Browse .exe", minLogicalWidth: 100);
        _btnBrowsePlayer.Click += (_, _) => BrowseCatalogPlayerExe();

        _lblRunnerStatus = new Label
        {
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(6, 4, 4, 2)
        };

        var utilBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(4, 4, 0, 0) };
        _btnImportAssets = DarkTheme.MakeScaledButton(this, "Import Unity Assets");
        _btnImportAssets.Click += async (_, _) => await QuickImportUnityAssetsAsync();

        _btnBuildTools = DarkTheme.MakeScaledButton(this, "Build Server & Client...");
        _btnBuildTools.Click += (_, _) => OpenBuildToolsModal();

        _lblAssetsStatus = new Label
        {
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(10, 7, 4, 2)
        };
        utilBar.Controls.AddRange([_btnImportAssets, _btnBuildTools, _lblAssetsStatus]);

        repoGrid.Controls.Add(MakeLabel("Repo / Worktree:"), 0, 0);
        repoGrid.Controls.Add(_txtRepoRoot, 1, 0);
        repoGrid.Controls.Add(_btnBrowseRepo, 2, 0);
        repoGrid.Controls.Add(btnReload, 3, 0);

        repoGrid.Controls.Add(MakeLabel("Runner Backend:"), 0, 1);
        repoGrid.Controls.Add(_cmbRunner, 1, 1);
        repoGrid.Controls.Add(_btnBuildPlayer, 2, 1);
        repoGrid.Controls.Add(_btnBrowsePlayer, 3, 1);

        repoGrid.Controls.Add(_lblRunnerStatus, 1, 2);
        repoGrid.SetColumnSpan(_lblRunnerStatus, 3);

        repoGrid.Controls.Add(MakeLabel("Worktree Tools:"), 0, 3);
        repoGrid.Controls.Add(utilBar, 1, 3);
        repoGrid.SetColumnSpan(utilBar, 3);
        repoBody.Controls.Add(repoGrid);

        // ── 1. TARGET SESSION & CAPTURE OPTIONS ──────────────────────
        var optBox = MakeSection("TARGET SESSION & OPTIONS", out var optBody);
        var optGrid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 2 };
        optGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        optGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        optGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        optGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));

        _radNewSession = new RadioButton
        {
            Text = "New session:",
            Checked = true,
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.UiFont,
            AutoSize = true,
            Margin = new Padding(2, 5, 6, 4)
        };
        _radCurrentSession = new RadioButton
        {
            Text = $"Append to current ({_currentStore.Manifest.SessionName})",
            Checked = false,
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.UiFont,
            AutoSize = true,
            Margin = new Padding(12, 5, 4, 4)
        };

        _txtNewSessionName = DarkTheme.MakeTextBox("catalog-YYYYMMDD-HHmm");
        _txtNewSessionName.Dock = DockStyle.Fill;
        _txtNewSessionName.Margin = new Padding(4, 3, 8, 4);
        _txtNewSessionName.Text = $"catalog-{DateTime.Now:yyyyMMdd-HHmm}";

        _radNewSession.CheckedChanged += (_, _) => _txtNewSessionName.Enabled = _radNewSession.Checked && !_running;

        _cmbResolution = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.UiFont,
            Dock = DockStyle.Fill,
            Margin = new Padding(4, 3, 8, 4)
        };
        _cmbResolution.Items.AddRange([
            new ResolutionPreset("1600×900 (Design board — fast single pass)", [CatalogResolution.Board1600x900]),
            new ResolutionPreset("2560×1080 (Wide — board height in units)", [CatalogResolution.Wide2560x1080]),
            new ResolutionPreset("2560×1440 (QHD — native wide)", [CatalogResolution.Qhd2560x1440]),
            new ResolutionPreset("1600×900 + 2560×1080 (Standard 2-size matrix)", [CatalogResolution.Board1600x900, CatalogResolution.Wide2560x1080])
        ]);
        _cmbResolution.SelectedIndex = 0;
        _cmbResolution.SelectedIndexChanged += (_, _) => UpdateStartButtonState();

        var chkRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        _chkEnableOcr = new CheckBox
        {
            Text = "Run WinRT OCR + CV boxes",
            Checked = defaultEnableOcr,
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.SmallFont,
            AutoSize = true,
            Margin = new Padding(4, 6, 16, 2)
        };
        _chkPreferOpenEditor = new CheckBox
        {
            Text = "Use open Unity Editor via IPC if running",
            Checked = true,
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.SmallFont,
            AutoSize = true,
            Margin = new Padding(4, 6, 4, 2)
        };
        chkRow.Controls.Add(_chkEnableOcr);
        chkRow.Controls.Add(_chkPreferOpenEditor);

        optGrid.Controls.Add(_radNewSession, 0, 0);
        optGrid.Controls.Add(_txtNewSessionName, 1, 0);
        optGrid.Controls.Add(_radCurrentSession, 2, 0);
        optGrid.SetColumnSpan(_radCurrentSession, 2);

        optGrid.Controls.Add(MakeLabel("Resolution:"), 0, 1);
        optGrid.Controls.Add(_cmbResolution, 1, 1);
        optGrid.Controls.Add(chkRow, 2, 1);
        optGrid.SetColumnSpan(chkRow, 2);
        optBody.Controls.Add(optGrid);

        // ── 2. SCREEN CATALOG PICKER ─────────────────────────────────
        var pickerBox = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(10),
            Margin = new Padding(0, 0, 0, 10)
        };
        pickerBox.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, pickerBox.Width - 1, pickerBox.Height - 1);
        };

        var pickerLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        pickerLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        pickerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var filterBar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, Margin = new Padding(0, 0, 0, 8) };
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _txtSearch = DarkTheme.MakeTextBox("Filter screens by id, title, or group...");
        _txtSearch.Dock = DockStyle.Fill;
        _txtSearch.Margin = new Padding(0, 2, 8, 2);
        _txtSearch.TextChanged += (_, _) => RebuildScreenList();

        _btnSelectAll = DarkTheme.MakeButton("Select All", width: 92);
        _btnSelectAll.Click += (_, _) => SetAllSelection(true);

        _btnSelectNone = DarkTheme.MakeButton("Select None", width: 98);
        _btnSelectNone.Click += (_, _) => SetAllSelection(false);

        _lblSelectionCount = new Label
        {
            Text = "0 selected",
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(10, 7, 2, 2)
        };

        filterBar.Controls.Add(_txtSearch, 0, 0);
        filterBar.Controls.Add(_btnSelectAll, 1, 0);
        filterBar.Controls.Add(_btnSelectNone, 2, 0);
        filterBar.Controls.Add(_lblSelectionCount, 3, 0);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
            BackColor = DarkTheme.Border
        };
        split.Panel1.BackColor = DarkTheme.Surface;
        split.Panel2.BackColor = DarkTheme.Surface;

        _lstGroups = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = DarkTheme.UiFont,
            IntegralHeight = false
        };
        _lstGroups.ItemCheck += OnGroupItemCheck;

        _lstScreens = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = DarkTheme.MonoFont,
            IntegralHeight = false
        };
        _lstScreens.ItemCheck += OnScreenItemCheck;

        split.Panel1.Controls.Add(_lstGroups);
        split.Panel2.Controls.Add(_lstScreens);
        Shown += (_, _) =>
        {
            if (split.Width > 400)
                split.SplitterDistance = Math.Clamp(245, 160, split.Width - 260);
        };

        pickerLayout.Controls.Add(filterBar, 0, 0);
        pickerLayout.Controls.Add(split, 0, 1);
        pickerBox.Controls.Add(pickerLayout);

        // ── 3. LIVE STREAMING PROGRESS & LOG ─────────────────────────
        var progBox = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(10),
            Margin = new Padding(0, 0, 0, 8)
        };
        progBox.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, progBox.Width - 1, progBox.Height - 1);
        };

        var progLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        progLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        progLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        progLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _lblProgressStatus = new Label
        {
            Text = "Ready. Pick screens above and click Start Catalog Capture to ingest full PNG iTXt shots into Studio.",
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6)
        };

        _progressBar = new ProgressBar
        {
            Dock = DockStyle.Fill,
            Height = 14,
            Style = ProgressBarStyle.Continuous,
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Margin = new Padding(0, 0, 0, 8)
        };

        _txtLog = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.Bg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = DarkTheme.MonoFont
        };

        progLayout.Controls.Add(_lblProgressStatus, 0, 0);
        progLayout.Controls.Add(_progressBar, 0, 1);
        progLayout.Controls.Add(_txtLog, 0, 2);
        progBox.Controls.Add(progLayout);

        // ── 4. ACTION BUTTONS ────────────────────────────────────────
        var btnBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 4, 0, 0)
        };

        _btnClose = DarkTheme.MakeButton("Close", width: 92);
        _btnClose.Click += (_, _) => Close();

        _btnCancelRun = DarkTheme.MakeButton("Cancel Capture", danger: true, width: 132);
        _btnCancelRun.Visible = false;
        _btnCancelRun.Click += (_, _) => RequestCancel();

        _btnStart = DarkTheme.MakeButton("▶ Start Catalog Capture", primary: true, width: 220);
        _btnStart.Click += async (_, _) => await StartCaptureAsync();

        btnBar.Controls.Add(_btnClose);
        btnBar.Controls.Add(_btnCancelRun);
        btnBar.Controls.Add(_btnStart);

        root.Controls.Add(repoBox, 0, 0);
        root.Controls.Add(optBox, 0, 1);
        root.Controls.Add(pickerBox, 0, 2);
        root.Controls.Add(progBox, 0, 3);
        root.Controls.Add(btnBar, 0, 4);

        Controls.Add(root);
        LoadCatalogFromInput();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTheme.EnableDarkTitleBar(this);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_running)
        {
            if (_closePending)
            {
                e.Cancel = true;
                return;
            }
            var res = MessageBox.Show(
                this,
                "A catalog capture or build is currently in progress. Cancel it and close once it stops?",
                "Cancel Catalog Operation",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            e.Cancel = true;
            if (res == DialogResult.Yes)
            {
                _closePending = true;
                _btnClose.Enabled = false;
                RequestCancel();
            }
            return;
        }
        base.OnFormClosing(e);
    }

    private IScreenCatalogRunner ActiveRunner =>
        _runners[Math.Clamp(_cmbRunner.SelectedIndex, 0, Math.Max(0, _runners.Count - 1))];

    private ResolutionPreset ActiveResolutionPreset =>
        _cmbResolution.SelectedItem as ResolutionPreset
        ?? new ResolutionPreset("1600×900", [CatalogResolution.Board1600x900]);

    private void BrowseRepoRoot()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Select rustmush repository or worktree root (contains docs/interface/screens.json)",
            SelectedPath = Directory.Exists(_txtRepoRoot.Text) ? _txtRepoRoot.Text : Directory.GetCurrentDirectory(),
            UseDescriptionForTitle = true
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _txtRepoRoot.Text = dlg.SelectedPath;
            LoadCatalogFromInput();
        }
    }

    private void LoadCatalogFromInput()
    {
        _catalog = null;
        string raw = _txtRepoRoot.Text.Trim();
        // Switching to a different worktree clears any previously pinned default player path
        if (!string.IsNullOrWhiteSpace(_loadedRepoRoot) &&
            !string.Equals(_loadedRepoRoot, raw, StringComparison.OrdinalIgnoreCase))
        {
            var standalone = _runners.OfType<UnityStandaloneCatalogRunner>().FirstOrDefault();
            if (standalone != null && !string.IsNullOrWhiteSpace(standalone.CustomPlayerPath))
            {
                string prevDefault = UnityStandaloneCatalogRunner.GetDefaultPlayerPath(_loadedRepoRoot);
                if (string.Equals(Path.GetFullPath(standalone.CustomPlayerPath), prevDefault, StringComparison.OrdinalIgnoreCase))
                    standalone.CustomPlayerPath = null;
            }
        }
        _loadedRepoRoot = raw;

        if (ScreenCatalog.IsValidRepoRoot(raw))
        {
            try
            {
                _catalog = ScreenCatalog.Load(raw);
            }
            catch (Exception ex)
            {
                AppendLog($"Failed loading catalog: {ex.Message}");
            }
        }
        RefreshRunnerAvailability();
        PopulateCatalogLists();
    }

    private void RefreshRunnerAvailability()
    {
        string repo = _txtRepoRoot.Text.Trim();
        bool isUnity = ActiveRunner.ClientId.Equals("unity", StringComparison.OrdinalIgnoreCase);
        bool isStandalone = ActiveRunner is UnityStandaloneCatalogRunner;
        _btnBuildPlayer.Visible = isStandalone;
        _btnBrowsePlayer.Visible = isStandalone;
        _chkPreferOpenEditor.Visible = ActiveRunner is UnityEditorCatalogRunner;
        _btnImportAssets.Visible = isUnity;
        _lblAssetsStatus.Visible = isUnity;

        RefreshResolutionPresets();

        var avail = ActiveRunner.CheckAvailability(repo);
        _lastAvailability = avail;
        _lblRunnerStatus.Text = (avail.Available ? "● " : "○ ") + avail.Summary;
        _lblRunnerStatus.ForeColor = avail.Available
            ? (avail.UsesOpenEditor ? DarkTheme.Accent : DarkTheme.Success)
            : DarkTheme.Warning;
        _btnBuildPlayer.Text = avail.Available ? "Rebuild Player" : "Build Player";

        if (isUnity)
        {
            bool hasAssets = WorkspaceBuildTools.AreUnityAssetsImported(repo, out var packs);
            _lblAssetsStatus.Text = hasAssets
                ? $"● Models imported ({string.Join(", ", packs)})"
                : "○ Graybox only (models/shaders not imported in worktree)";
            _lblAssetsStatus.ForeColor = hasAssets ? DarkTheme.Success : DarkTheme.Warning;
        }
        _btnImportAssets.Enabled = !_running && ScreenCatalog.IsValidRepoRoot(repo);
        _btnBuildTools.Enabled = !_running && ScreenCatalog.IsValidRepoRoot(repo);
        UpdateStartButtonState();
    }

    private void RefreshResolutionPresets()
    {
        string clientId = ActiveRunner.ClientId.ToLowerInvariant();
        if (string.Equals(_resolutionPresetsClientId, clientId, StringComparison.Ordinal))
            return;

        _resolutionPresetsClientId = clientId;
        _cmbResolution.BeginUpdate();
        try
        {
            _cmbResolution.Items.Clear();
            switch (clientId)
            {
                case "terminal":
                    _cmbResolution.Items.AddRange([
                        new ResolutionPreset("160×50 (Wide terminal grid — fast single pass)", [new CatalogResolution(160, 50)]),
                        new ResolutionPreset("120×36 (Compact terminal grid)", [new CatalogResolution(120, 36)]),
                        new ResolutionPreset("160×50 + 120×36 (Standard 2-size matrix)", [new CatalogResolution(160, 50), new CatalogResolution(120, 36)])
                    ]);
                    break;
                case "web":
                    _cmbResolution.Items.AddRange([
                        new ResolutionPreset("1600×1000 (Web desktop — wide)", [new CatalogResolution(1600, 1000)]),
                        new ResolutionPreset("1280×800 (Web compact)", [new CatalogResolution(1280, 800)]),
                        new ResolutionPreset("1600×1000 + 1280×800 (Standard 2-size matrix)", [new CatalogResolution(1600, 1000), new CatalogResolution(1280, 800)])
                    ]);
                    break;
                default:
                    _cmbResolution.Items.AddRange([
                        new ResolutionPreset("1600×900 (Design board — fast single pass)", [CatalogResolution.Board1600x900]),
                        new ResolutionPreset("2560×1080 (Wide — board height in units)", [CatalogResolution.Wide2560x1080]),
                        new ResolutionPreset("2560×1440 (QHD — native wide)", [CatalogResolution.Qhd2560x1440]),
                        new ResolutionPreset("1600×900 + 2560×1080 (Standard 2-size matrix)", [CatalogResolution.Board1600x900, CatalogResolution.Wide2560x1080])
                    ]);
                    break;
            }
            if (_cmbResolution.Items.Count > 0)
                _cmbResolution.SelectedIndex = 0;
        }
        finally
        {
            _cmbResolution.EndUpdate();
        }
    }

    private async Task QuickImportUnityAssetsAsync()
    {
        if (_running) return;
        string repo = _txtRepoRoot.Text.Trim();
        if (!ScreenCatalog.IsValidRepoRoot(repo)) return;

        string? vault = WorkspaceBuildTools.ResolveAssetVaultPath(_assetVaultPath);
        if (string.IsNullOrEmpty(vault))
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "Select your local 3D asset vault folder (e.g. %APPDATA%\\Unity\\Asset Store-5.x)",
                UseDescriptionForTitle = true
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            vault = dlg.SelectedPath;
        }
        _assetVaultPath = vault;

        SetRunningUi(true);
        _progressBar.Style = ProgressBarStyle.Marquee;
        _lblProgressStatus.ForeColor = DarkTheme.Accent;
        _lblProgressStatus.Text = "Importing Unity 3D models, textures, and URP shaders into worktree...";
        _cts = new CancellationTokenSource();

        try
        {
            var logProgress = new Progress<string>(msg => SafeUi(() => AppendLog(msg)));
            await WorkspaceBuildTools.ImportUnityAssetsAsync(repo, vault, logProgress, _cts.Token);
            if (!IsDisposed)
            {
                _lblProgressStatus.ForeColor = DarkTheme.Success;
                _lblProgressStatus.Text = "Unity 3D assets imported! Click 'Rebuild Player' to bake models into TacSimCatalogRunner.exe.";
            }
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed)
            {
                _lblProgressStatus.ForeColor = DarkTheme.Warning;
                _lblProgressStatus.Text = "Unity asset import cancelled.";
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _lblProgressStatus.ForeColor = DarkTheme.Danger;
                _lblProgressStatus.Text = $"Asset import failed: {ex.Message}";
                AppendLog($"ERROR: {ex.Message}");
            }
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            if (!IsDisposed)
            {
                _progressBar.Style = ProgressBarStyle.Continuous;
                SetRunningUi(false);
                RefreshRunnerAvailability();
                if (_closePending) Close();
            }
        }
    }

    private void OpenBuildToolsModal()
    {
        if (_running) return;
        using var dlg = new BuildToolsDialog(_txtRepoRoot.Text.Trim(), _assetVaultPath, SelectedCatalogPlayerPath);
        dlg.ShowDialog(this);
        if (!string.IsNullOrWhiteSpace(dlg.SelectedRepoRoot))
            _txtRepoRoot.Text = dlg.SelectedRepoRoot;
        if (!string.IsNullOrWhiteSpace(dlg.SelectedAssetVaultPath))
            _assetVaultPath = dlg.SelectedAssetVaultPath;
        LoadCatalogFromInput();
    }

    private void BrowseCatalogPlayerExe()
    {
        if (ActiveRunner is not UnityStandaloneCatalogRunner standalone) return;
        using var dlg = new OpenFileDialog
        {
            Title = "Select Built TacSimCatalogRunner.exe",
            Filter = "Catalog Runner (*.exe)|*.exe",
            FileName = UnityStandaloneCatalogRunner.DefaultExecutableName
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            standalone.CustomPlayerPath = dlg.FileName;
            AppendLog($"Selected standalone catalog player: {dlg.FileName}");
            RefreshRunnerAvailability();
        }
    }

    private async Task BuildStandalonePlayerAsync()
    {
        if (_running || ActiveRunner is not UnityStandaloneCatalogRunner standalone) return;
        string repo = _txtRepoRoot.Text.Trim();
        if (!ScreenCatalog.IsValidRepoRoot(repo))
        {
            MessageBox.Show(this, "Select a valid rustmush repository root first.", "Repository Needed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetRunningUi(true);
        _progressBar.Style = ProgressBarStyle.Marquee;
        _lblProgressStatus.ForeColor = DarkTheme.Accent;
        _lblProgressStatus.Text = "Building TacSimCatalogRunner.exe headlessly via Unity -batchmode -nographics...";
        _cts = new CancellationTokenSource();

        try
        {
            var logProgress = new Progress<string>(msg => SafeUi(() => AppendLog(msg)));
            string builtExe = await UnityStandaloneCatalogRunner.BuildPlayerAsync(repo, standalone.CustomPlayerPath, logProgress, _cts.Token);
            // Do not pin the worktree's default output path into CustomPlayerPath, otherwise
            // switching to another worktree later would keep running/overwriting this worktree's exe.
            string defaultExe = UnityStandaloneCatalogRunner.GetDefaultPlayerPath(repo);
            if (string.Equals(Path.GetFullPath(builtExe), defaultExe, StringComparison.OrdinalIgnoreCase))
                standalone.CustomPlayerPath = null;
            else
                standalone.CustomPlayerPath = builtExe;
            if (!IsDisposed)
            {
                _lblProgressStatus.ForeColor = DarkTheme.Success;
                _lblProgressStatus.Text = $"Standalone catalog player built: {Path.GetFileName(builtExe)}";
            }
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed)
            {
                _lblProgressStatus.ForeColor = DarkTheme.Warning;
                _lblProgressStatus.Text = "Standalone player build cancelled.";
                AppendLog("Build cancelled.");
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _lblProgressStatus.ForeColor = DarkTheme.Danger;
                _lblProgressStatus.Text = $"Build failed: {ex.Message}";
                AppendLog($"ERROR: {ex.Message}");
            }
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            if (!IsDisposed)
            {
                _progressBar.Style = ProgressBarStyle.Continuous;
                SetRunningUi(false);
                RefreshRunnerAvailability();
                if (_closePending) Close();
            }
        }
    }

    private void PopulateCatalogLists()
    {
        _suppressCheckEvents = true;
        try
        {
            _lstGroups.Items.Clear();
            _clientScreens.Clear();
            _selectedIds.Clear();

            if (_catalog != null)
            {
                _clientScreens = _catalog.ForClient(ActiveRunner.ClientId).ToList();
                foreach (var s in _clientScreens)
                    _selectedIds.Add(s.Id);

                foreach (string grp in _catalog.Groups)
                {
                    int cnt = _clientScreens.Count(s => s.Group.Equals(grp, StringComparison.OrdinalIgnoreCase));
                    if (cnt > 0)
                        _lstGroups.Items.Add(new GroupListItem(grp, cnt), isChecked: true);
                }
            }
        }
        finally
        {
            _suppressCheckEvents = false;
        }

        RebuildScreenList();
    }

    private void RebuildScreenList()
    {
        _suppressCheckEvents = true;
        try
        {
            _lstScreens.BeginUpdate();
            _lstScreens.Items.Clear();
            string q = _txtSearch.Text.Trim();
            foreach (var entry in _clientScreens)
            {
                if (q.Length > 0 &&
                    !entry.Id.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                    !entry.Title.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                    !entry.Group.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                _lstScreens.Items.Add(new ScreenListItem(entry), _selectedIds.Contains(entry.Id));
            }
            _lstScreens.EndUpdate();
        }
        finally
        {
            _suppressCheckEvents = false;
        }

        UpdateStartButtonState();
    }

    private void SetAllSelection(bool selected)
    {
        _suppressCheckEvents = true;
        try
        {
            _selectedIds.Clear();
            if (selected)
            {
                foreach (var s in _clientScreens)
                    _selectedIds.Add(s.Id);
            }
            for (int i = 0; i < _lstGroups.Items.Count; i++)
                _lstGroups.SetItemChecked(i, selected);
        }
        finally
        {
            _suppressCheckEvents = false;
        }
        RebuildScreenList();
    }

    private void OnGroupItemCheck(object? sender, ItemCheckEventArgs e)
    {
        if (_suppressCheckEvents) return;
        if (_lstGroups.Items[e.Index] is not GroupListItem grp) return;

        bool check = e.NewValue == CheckState.Checked;
        foreach (var s in _clientScreens.Where(x => x.Group.Equals(grp.GroupName, StringComparison.OrdinalIgnoreCase)))
        {
            if (check) _selectedIds.Add(s.Id);
            else _selectedIds.Remove(s.Id);
        }

        BeginInvoke(RebuildScreenList);
    }

    private void OnScreenItemCheck(object? sender, ItemCheckEventArgs e)
    {
        if (_suppressCheckEvents) return;
        if (_lstScreens.Items[e.Index] is not ScreenListItem item) return;

        if (e.NewValue == CheckState.Checked) _selectedIds.Add(item.Entry.Id);
        else _selectedIds.Remove(item.Entry.Id);

        BeginInvoke(() =>
        {
            SyncGroupCheckStates();
            UpdateStartButtonState();
        });
    }

    private void SyncGroupCheckStates()
    {
        _suppressCheckEvents = true;
        try
        {
            for (int i = 0; i < _lstGroups.Items.Count; i++)
            {
                if (_lstGroups.Items[i] is not GroupListItem grp) continue;
                var inGrp = _clientScreens.Where(s => s.Group.Equals(grp.GroupName, StringComparison.OrdinalIgnoreCase)).ToList();
                int sel = inGrp.Count(s => _selectedIds.Contains(s.Id));
                CheckState state = sel == 0 ? CheckState.Unchecked : (sel == inGrp.Count ? CheckState.Checked : CheckState.Indeterminate);
                _lstGroups.SetItemCheckState(i, state);
            }
        }
        finally
        {
            _suppressCheckEvents = false;
        }
    }

    private void UpdateStartButtonState()
    {
        int totalSelected = _selectedIds.Count;
        int sizes = ActiveResolutionPreset.Sizes.Count;
        int totalImages = totalSelected * sizes;
        _lblSelectionCount.Text = $"{totalSelected} of {_clientScreens.Count} screens ({totalImages} PNGs)";

        bool runnerAvailable = _lastAvailability?.Available == true;
        _btnStart.Enabled = !_running && _catalog != null && runnerAvailable && totalSelected > 0;
        _btnStart.Text = totalImages > 0
            ? $"▶ Start Catalog Capture ({totalImages})"
            : "▶ Start Catalog Capture";
    }

    private void SetRunningUi(bool running)
    {
        _running = running;
        _txtRepoRoot.Enabled = !running;
        _btnBrowseRepo.Enabled = !running;
        _cmbRunner.Enabled = !running;
        _btnBuildPlayer.Enabled = !running;
        _btnBrowsePlayer.Enabled = !running;
        _btnImportAssets.Enabled = !running;
        _btnBuildTools.Enabled = !running;
        _radNewSession.Enabled = !running;
        _radCurrentSession.Enabled = !running;
        _txtNewSessionName.Enabled = !running && _radNewSession.Checked;
        _cmbResolution.Enabled = !running;
        _chkEnableOcr.Enabled = !running;
        _chkPreferOpenEditor.Enabled = !running;
        _txtSearch.Enabled = !running;
        _btnSelectAll.Enabled = !running;
        _btnSelectNone.Enabled = !running;
        _lstGroups.Enabled = !running;
        _lstScreens.Enabled = !running;
        _btnCancelRun.Visible = running;
        _btnCancelRun.Enabled = running;
        UpdateStartButtonState();
    }

    private void RequestCancel()
    {
        _btnCancelRun.Enabled = false;
        _cts?.Cancel();
        AppendLog("[cancel] Cancellation requested — finishing active screen cleanly...");
    }

    private async Task StartCaptureAsync()
    {
        if (_running || _catalog == null) return;

        var chosenScreens = _clientScreens.Where(s => _selectedIds.Contains(s.Id)).ToList();
        if (chosenScreens.Count == 0) return;

        var sizes = ActiveResolutionPreset.Sizes;
        bool includeSizeInName = sizes.Count > 1;
        bool enableOcr = _chkEnableOcr.Checked;

        SessionStore targetStore;
        if (_radNewSession.Checked)
        {
            string name = _txtNewSessionName.Text.Trim();
            if (string.IsNullOrWhiteSpace(name)) name = $"catalog-{DateTime.Now:yyyyMMdd-HHmm}";
            string desc = $"Fixture catalog sweep ({ActiveRunner.DisplayName}, {chosenScreens.Count} screens, {string.Join(", ", sizes)}).";
            try
            {
                targetStore = _sessionManager.CreateSession(name, desc);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not create session '{name}': {ex.Message}", "Session Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
        }
        else
        {
            targetStore = _currentStore;
        }

        TargetStore = targetStore;
        _onTargetSessionReady?.Invoke(targetStore);

        string stagingDir = Path.Combine(Path.GetTempPath(), $"tacsim_catalog_{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDir);

        SetRunningUi(true);
        _txtLog.Clear();
        _progressBar.Maximum = Math.Max(1, chosenScreens.Count * sizes.Count);
        _progressBar.Value = 0;
        _lblProgressStatus.ForeColor = DarkTheme.Accent;
        _lblProgressStatus.Text = "Starting catalog runner...";
        AppendLog($"Session : {targetStore.Manifest.SessionName} ({targetStore.OutputDirectory})");
        AppendLog($"Runner  : {ActiveRunner.DisplayName}");
        AppendLog($"Screens : {chosenScreens.Count} × {string.Join(", ", sizes)} ({chosenScreens.Count * sizes.Count} PNGs)");

        var byId = chosenScreens.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        _cts = new CancellationTokenSource();
        int ingestedOk = 0;
        int ingestedFail = 0;

        var progress = new Progress<CatalogProgressUpdate>(u =>
        {
            if (IsDisposed) return;
            _progressBar.Maximum = Math.Max(1, u.Total);
            _progressBar.Value = Math.Clamp(u.Completed, 0, _progressBar.Maximum);
            _lblProgressStatus.Text = $"{u.Completed} / {u.Total} — {u.Message}";
            if (u.Phase is "starting" or "running" or "done")
                AppendLog(u.Message);
        });

        try
        {
            var req = new CatalogRunRequest(
                RepoRoot: _catalog.RepoRoot,
                Screens: chosenScreens,
                Sizes: sizes,
                StagingDirectory: stagingDir,
                EnableOcr: enableOcr,
                PreferOpenEditor: _chkPreferOpenEditor.Checked);

            var runner = ActiveRunner;
            var token = _cts.Token;
            var summary = await Task.Run(() => runner.RunAsync(
                req,
                progress,
                async captured =>
                {
                    if (!captured.Ok)
                    {
                        Interlocked.Increment(ref ingestedFail);
                        SafeUi(() => AppendLog($"✗ {captured.ScreenId} ({captured.Width}×{captured.Height}): {captured.Error}"));
                        return;
                    }

                    if (!byId.TryGetValue(captured.ScreenId, out var entry))
                        return;

                    try
                    {
                        var shot = await CatalogIngestor.IngestAsync(
                            targetStore, entry, captured, enableOcr, includeSizeInName).ConfigureAwait(false);
                        Interlocked.Increment(ref ingestedOk);
                        SafeUi(() =>
                        {
                            var m = shot.Meta;
                            AppendLog($"✓ #{m.Sequence:D3} {m.FileName} ({m.Window.Width}×{m.Window.Height}, {m.PanelFeedKeys.Count} panels, {m.Diagnostics.OcrLineCount} OCR lines)");
                            _onShotIngested?.Invoke(targetStore, shot);
                        });
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref ingestedFail);
                        SafeUi(() => AppendLog($"✗ Ingest failed for {captured.ScreenId}: {ex.Message}"));
                    }
                },
                token), token);

            LastSummary = summary;
            if (!IsDisposed)
            {
                _lblProgressStatus.ForeColor = summary.Failed == 0 && !summary.Cancelled ? DarkTheme.Success : DarkTheme.Warning;
                _lblProgressStatus.Text = summary.Cancelled
                    ? $"Cancelled — {ingestedOk} shots saved to '{targetStore.Manifest.SessionName}'."
                    : $"Done — {ingestedOk} shots saved ({ingestedFail} failed) in {summary.ElapsedMs / 1000.0:0.0}s.";
                if (summary.LogPath != null && ingestedFail > 0)
                    AppendLog($"Runner log kept at: {summary.LogPath}");
            }

            // Clean up staging folder if everything succeeded cleanly
            if (ingestedFail == 0)
            {
                try { Directory.Delete(stagingDir, recursive: true); } catch { }
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _lblProgressStatus.ForeColor = DarkTheme.Danger;
                _lblProgressStatus.Text = $"Catalog capture error: {ex.Message}";
                AppendLog($"ERROR: {ex.Message}");
            }
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            if (!IsDisposed)
            {
                SetRunningUi(false);
                if (_closePending) Close();
            }
        }
    }

    private void SafeUi(Action action)
    {
        if (IsDisposed || Disposing || !IsHandleCreated) return;
        try
        {
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException) { }
    }

    private void AppendLog(string line)
    {
        if (IsDisposed) return;
        if (_txtLog.TextLength > 0) _txtLog.AppendText(Environment.NewLine);
        _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}");
    }

    private static Panel MakeSection(string title, out Panel body)
    {
        var outer = new Panel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(10, 8, 10, 8),
            Margin = new Padding(0, 0, 0, 10)
        };
        outer.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, outer.Width - 1, outer.Height - 1);
        };
        var stack = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1 };
        stack.Controls.Add(new Label
        {
            Text = title,
            UseMnemonic = false,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Margin = new Padding(2, 0, 0, 5)
        }, 0, 0);
        body = new Panel { Dock = DockStyle.Fill, AutoSize = true };
        stack.Controls.Add(body, 0, 1);
        outer.Controls.Add(stack);
        return outer;
    }

    private static Label MakeLabel(string text) => new()
    {
        Text = text,
        UseMnemonic = false,
        ForeColor = DarkTheme.Text,
        Font = DarkTheme.UiFont,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(2, 6, 6, 4)
    };
}
