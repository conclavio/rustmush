using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TacSimShot.Audit;
using TacSimShot.Capture;
using TacSimShot.Export;
using TacSimShot.Catalog;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <param name="Saved">The settings as they are in the file, without the switches of the command line.</param>
/// <param name="Instance">Holds the root folder for this studio, which releases it at the end.</param>
/// <param name="RootSettingsPath">The file that remembers a root folder chosen in the options.</param>
public sealed record StudioStart(
    string RootDirectory,
    AppSettings Saved,
    SettingsOverrides Overrides,
    string? Session,
    RootInstance Instance,
    string RootSettingsPath,
    string? Notice,
    bool NoticeIsError);

/// <summary>
/// Full dark-mode Windows Studio UI for TacSim 3D design screenshot &amp; video collection:
/// live filmstrip as captures arrive, high-res preview with OCR/CV overlays,
/// interactive rectangle region selector, automatic &amp; right-click clipboard copy,
/// native Media Foundation H.264 MP4 recording (full window &amp; region),
/// tabbed embedded metadata &amp; client panel inspector, session switcher/creator,
/// and live-reconfigurable global hotkeys.
/// </summary>
public sealed class MainStudioForm : Form
{
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID_CAPTURE = 101;
    private const int HOTKEY_ID_UNDO = 102;
    private const int HOTKEY_ID_RECORD = 103;
    private const int HOTKEY_ID_REPLAY = 104;

    private string _rootDirectory;
    private AppSettings _settings; // For this run, with the switches of the command line
    private AppSettings _saved;    // For the file
    private RootInstance _instance;
    private readonly string _rootSettingsPath;
    private SessionManager _sessionManager;
    private SessionStore _store;

    private HotkeyBinding? _activeCaptureHotkey;
    private HotkeyBinding? _activeRecordHotkey;
    private HotkeyBinding? _activeReplayHotkey;
    private HotkeyBinding? _activeUndoHotkey;
    private StateTransitionWatcher? _autoSnapWatcher;
    private InstantReplayRecorder? _replayRecorder;
    private bool _savingReplay;
    private Task? _savingReplayTask;
    private readonly HotkeyGate _hotkeys;
    private readonly ForegroundWatcher _foregroundWatcher;
    private readonly CapturePresses _presses = new();
    private string? _hotkeyWarning;
    private bool _suppressSessionComboEvent;
    private bool _forceExit;

    // Active selected subsection region (null = Full Window) & live video recorder
    private CaptureRegion? _activeRegion;
    private VideoRecorder? _activeRecorder;
    private bool _startingVideo;
    private bool _stoppingVideo;
    private readonly RecordingBorderForm _recordingBorder;
    private readonly System.Windows.Forms.Timer _recordingTimer;

    // UI Controls — Strip 1 (Session & Status)
    private readonly ComboBox _cmbSessions;
    private readonly Button _btnNewSession;
    private readonly Button _btnEditSession;
    private readonly Button _btnOpenFolder;
    private readonly Button _btnOpenGallery;
    private readonly Button _btnCompare;
    private readonly Button _btnAudit;
    private readonly Button _btnStyleDna;
    private readonly Button _btnInfoArch;
    private readonly Button _btnGlobalSearch;
    private readonly Button _btnStoryboard;
    private readonly Button _btnExportPack;
    private readonly Label _lblGameStatus;
    private readonly Button _btnEdgeBridge;
    private readonly Button _btnBuildTools;
    private readonly Button _btnSettings;

    // UI Controls — Strip 2 (Capture Target, Region, Video & Auto-Copy)
    private readonly ComboBox _cmbCaptureTarget;
    private readonly Button _btnCapture;
    private readonly Button _btnSelectRegion;
    private readonly Label _lblRegionBadge;
    private readonly Button _btnClearRegion;
    private readonly Button _btnRecord;
    private readonly Button _btnUndo;
    private readonly Button _btnCatalog;
    private readonly Button _btnAutoSnap;
    private readonly Button _btnReplayToggle;
    private readonly Button _btnSaveReplay;
    private readonly Button _btnLiveGhost;
    private readonly CheckBox _chkAutoCopy;
    private readonly WebBridgeServer _webBridge;
    private LiveGhostOverlayForm? _liveGhostOverlay;
    private bool _suppressTargetComboEvent;

    // UI Controls — Left Filmstrip
    private readonly TextBox _txtFilter;
    private readonly ComboBox _cmbTriageFilter;
    private readonly CheckBox _chkFollowLatest;
    private readonly CheckBox _chkIssuesOnly;
    private readonly Label _lblShotCount;
    private readonly HashSet<int> _auditFlaggedSequences = new();
    private readonly FilmstripListBox _filmstrip;
    private readonly ToolStripMenuItem _menuCopyClipboard;
    private readonly ToolStripMenuItem _menuCopyPosterClipboard;
    private readonly ToolStripMenuItem _menuOpenViewer;
    private readonly ToolStripMenuItem _menuEditVideo;
    private readonly ToolStripMenuItem _menuExportMeta;
    private readonly List<SessionShotEntry> _filteredShots = new();
    private readonly Dictionary<string, Bitmap> _thumbCache = new(StringComparer.OrdinalIgnoreCase);

    // UI Controls — Center Preview
    private readonly PreviewCanvasPanel _preview;
    private readonly Dictionary<CanvasToolMode, Button> _canvasToolButtons = new();
    private readonly ComboBox _cmbMarkupSeverity;
    private readonly ComboBox _cmbOverlayGrid;
    private readonly CheckBox _chkShowMarkup;
    private readonly Button _btnUndoMarkup;
    private readonly Button _btnCopyAnnotated;
    private readonly ComboBox _cmbMockupMode;
    private readonly Label _lblMockupOpacity;
    private readonly TrackBar _trackMockupOpacity;
    private readonly Label _lblCaliperReadout;
    private readonly Button _btnPrev;
    private readonly Button _btnNext;
    private readonly Label _lblNavStatus;
    private readonly CheckBox _chkActualSize;
    private readonly CheckBox _chkOcrBoxes;
    private readonly CheckBox _chkCvRegions;
    private readonly Button _btnOpenExternal;
    private readonly Button _btnEditVideo;

    // UI Controls — Right Inspector & Bottom Status
    private readonly SplitContainer _outerSplit;
    private readonly SplitContainer _innerSplit;
    private readonly MetadataInspectorControl _inspector;
    private readonly Label _lblStatusLeft;
    private readonly Label _lblStatusRight;
    private readonly MainWindowState? _restoredWindowState;
    private Rectangle _lastNormalBounds;
    private bool _windowStateReady;
    private bool _suppressFilterEvents;

    private int S(int px) => DarkTheme.S(this, px);

    // Tray, Toast & Polling Timer
    private readonly NotifyIcon _trayIcon;
    private readonly Icon _trayIconHandle;
    private readonly ToastOverlayForm _toast;
    private readonly System.Windows.Forms.Timer _gamePollTimer;
    private int _gamePollBusy;

    public MainStudioForm(StudioStart start)
    {
        _rootDirectory = Path.GetFullPath(start.RootDirectory);
        _saved = start.Saved;
        _settings = start.Overrides.ApplyTo(_saved);
        _instance = start.Instance;
        _rootSettingsPath = start.RootSettingsPath;
        _hotkeys = HotkeyGate.ForWindow(
            () => Handle,
            () => WindowCapture.IsTargetOrThisToolInFront(ActiveManualSource, _settings.ProcessName, _settings.WindowTitleFilter));
        string? initialSessionArg = start.Session;
        _sessionManager = new SessionManager(_rootDirectory);

        string? initialFolder = !string.IsNullOrWhiteSpace(initialSessionArg)
            ? initialSessionArg
            : _settings.LastSessionFolder;
        _store = !string.IsNullOrWhiteSpace(initialSessionArg)
            ? _sessionManager.OpenSession(initialSessionArg)
            : _sessionManager.OpenInitialSession(initialFolder);

        if (string.IsNullOrWhiteSpace(_saved.WebBridgeToken))
        {
            _saved.WebBridgeToken = WebBridgeServer.GenerateToken();
            _settings.WebBridgeToken = _saved.WebBridgeToken;
            SaveSettings();
        }
        _webBridge = new WebBridgeServer(
            _settings.WebBridgePort,
            () => _store.Manifest.SessionName,
            HandleWebBridgeCaptureAsync,
            _settings.WebBridgeToken);

        Text = "TacSim Shot Studio — UI Design Screenshot & Video Collector";
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;

        Rectangle primaryArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        MinimumSize = new Size(
            Math.Min(S(1120), Math.Max(S(720), primaryArea.Width - S(40))),
            Math.Min(S(680), Math.Max(S(520), primaryArea.Height - S(40))));

        _restoredWindowState = WindowStateStore.Load();
        if (WindowStateStore.TryResolveRestoredBounds(
            _restoredWindowState,
            Screen.AllScreens.Select(s => s.WorkingArea).ToList(),
            MinimumSize,
            out var restoredBounds,
            out _))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = restoredBounds;
            _lastNormalBounds = restoredBounds;
        }
        else
        {
            StartPosition = FormStartPosition.CenterScreen;
            int defW = Math.Min(primaryArea.Width - S(40), S(1640));
            int defH = Math.Min(primaryArea.Height - S(40), S(960));
            Size = new Size(Math.Max(MinimumSize.Width, defW), Math.Max(MinimumSize.Height, defH));
            _lastNormalBounds = new Rectangle(
                primaryArea.Left + (primaryArea.Width - Width) / 2,
                primaryArea.Top + (primaryArea.Height - Height) / 2,
                Width,
                Height);
        }

        _trayIconHandle = BuildAppIcon();
        Icon = _trayIconHandle;
        _toast = new ToastOverlayForm();
        _recordingBorder = new RecordingBorderForm();

        // ── 1. TOP HEADER (2 CRISP DPI-SCALED STRIPS) ────────────────
        SuspendLayout();

        var headerHost = new DarkTheme.AutoHeightPanel
        {
            Dock = DockStyle.Top,
            BackColor = DarkTheme.Surface,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        // Strip 1: Session Management + Live Game Status + Options
        var strip1 = new DarkTheme.AutoHeightPanel
        {
            Dock = DockStyle.Top,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(S(12), S(8), S(12), S(8)),
            Margin = new Padding(0)
        };
        strip1.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(pen, 0, strip1.Height - 1, strip1.Width, strip1.Height - 1);
        };

        var leftTools = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        var lblSess = new Label
        {
            Text = "SESSION",
            UseMnemonic = false,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Margin = new Padding(0, S(8), S(8), 0)
        };

        _cmbSessions = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.UiFontBold,
            Width = S(265),
            Margin = new Padding(0, S(3), S(6), 0)
        };
        _cmbSessions.SelectedIndexChanged += (_, _) => OnSessionComboChanged();

        Button MakeCompactHeaderBtn(string text, bool primary = false, bool danger = false)
        {
            var b = DarkTheme.MakeScaledButton(this, text, primary: primary, danger: danger, minLogicalHeight: 30, padX: 8, padY: 3);
            b.Margin = new Padding(S(2), 0, S(2), 0);
            return b;
        }

        _btnNewSession = MakeCompactHeaderBtn("+ New");
        _btnNewSession.Click += (_, _) => CreateNewSessionFlow();

        _btnEditSession = MakeCompactHeaderBtn("Edit");
        _btnEditSession.Click += (_, _) => EditCurrentSessionFlow();

        _btnOpenFolder = MakeCompactHeaderBtn("Folder");
        _btnOpenFolder.Click += (_, _) => OpenPath(_store.OutputDirectory);

        _btnOpenGallery = MakeCompactHeaderBtn("HTML");
        _btnOpenGallery.Click += (_, _) =>
        {
            if (!File.Exists(_store.IndexHtmlPath)) TryFiles("Writing index.html", _store.RebuildIndex);
            OpenPath(_store.IndexHtmlPath);
        };

        _btnCompare = MakeCompactHeaderBtn("⇄ Compare");
        _btnCompare.Click += (_, _) => OpenCompareDialog(null);

        _btnAudit = MakeCompactHeaderBtn("✓ Audit");
        _btnAudit.Click += (_, _) => OpenAuditDialog();

        _btnStyleDna = MakeCompactHeaderBtn("🎨 Style");
        _btnStyleDna.Click += (_, _) => OpenStyleDnaDialog();

        _btnInfoArch = MakeCompactHeaderBtn("📐 IA");
        _btnInfoArch.Click += (_, _) => OpenInfoArchDialog();

        _btnGlobalSearch = MakeCompactHeaderBtn("🔎 Search");
        _btnGlobalSearch.Click += (_, _) => OpenGlobalSearchDialog();

        _btnStoryboard = MakeCompactHeaderBtn("▤ Board");
        _btnStoryboard.Click += (_, _) => OpenStoryboardDialog();

        _btnExportPack = MakeCompactHeaderBtn("📦 Pack");
        _btnExportPack.Click += (_, _) => OpenExportPackDialog();

        leftTools.Controls.AddRange([lblSess, _cmbSessions, _btnNewSession, _btnEditSession, _btnOpenFolder, _btnOpenGallery, _btnCompare, _btnAudit, _btnStyleDna, _btnInfoArch, _btnGlobalSearch, _btnStoryboard, _btnExportPack]);

        _lblGameStatus = new Label
        {
            Text = "○ Checking for TacSim 3D...",
            UseMnemonic = false,
            AutoSize = true,
            AutoEllipsis = true,
            MaximumSize = new Size(S(240), 0),
            ForeColor = DarkTheme.Warning,
            Font = DarkTheme.SmallBold,
            Margin = new Padding(S(4), S(7), S(8), 0)
        };

        var s1Right = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        _btnEdgeBridge = MakeCompactHeaderBtn("🔗 Edge");
        _btnEdgeBridge.Click += (_, _) => OpenWebBookmarkletDialog();

        _btnBuildTools = MakeCompactHeaderBtn("⚙ Build");
        _btnBuildTools.Click += (_, _) => OpenBuildToolsDialog();

        _btnSettings = MakeCompactHeaderBtn("Options");
        _btnSettings.Click += (_, _) => OpenSettingsDialog();
        s1Right.Controls.Add(_lblGameStatus);
        s1Right.Controls.Add(_btnEdgeBridge);
        s1Right.Controls.Add(_btnBuildTools);
        s1Right.Controls.Add(_btnSettings);

        // Dock order: Fill first (leftTools wraps cleanly at narrow/150% DPI widths), then Right (s1Right)
        strip1.Controls.Add(leftTools);
        strip1.Controls.Add(s1Right);

        // Strip 2: Capture, Rectangle Region Selector, Video Recording, Undo & Auto-Copy Clipboard Toggle
        var strip2 = new DarkTheme.AutoHeightPanel
        {
            Dock = DockStyle.Top,
            BackColor = Color.FromArgb(14, 21, 33),
            Padding = new Padding(S(12), S(7), S(12), S(7)),
            Margin = new Padding(0)
        };
        strip2.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(pen, 0, strip2.Height - 1, strip2.Width, strip2.Height - 1);
        };

        var captureBar = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        _cmbCaptureTarget = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Accent,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallBold,
            Width = S(186),
            Margin = new Padding(0, S(3), S(6), 0)
        };
        _cmbCaptureTarget.Items.AddRange([
            new CaptureTargetItem(ManualCaptureSource.Unity, "Unity (TacSim 3D)"),
            new CaptureTargetItem(ManualCaptureSource.W11Term, "w11term (Terminal)"),
            new CaptureTargetItem(ManualCaptureSource.Edge, "Edge (Web)"),
            new CaptureTargetItem(ManualCaptureSource.Auto, "Auto (Active App)")
        ]);
        SelectCaptureTargetInCombo(WindowCapture.ParseManualCaptureSource(_settings.ManualCaptureSource));
        _cmbCaptureTarget.SelectedIndexChanged += (_, _) => OnCaptureTargetChanged();

        _btnCapture = MakeCompactHeaderBtn($"Capture [{_settings.CaptureHotkey}]", primary: true);
        _btnCapture.Click += (_, _) => TriggerCapture();

        _btnSelectRegion = MakeCompactHeaderBtn("▭ Region");
        _btnSelectRegion.Click += (_, _) => OpenRegionSelector();

        _lblRegionBadge = new Label
        {
            Text = "Full Window",
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Margin = new Padding(S(4), S(8), S(2), 0)
        };

        _btnClearRegion = MakeCompactHeaderBtn("✕ Full");
        _btnClearRegion.Visible = false;
        _btnClearRegion.Padding = new Padding(S(6), S(2), S(6), S(2));
        _btnClearRegion.Click += (_, _) => ClearActiveRegion();

        var sep = new Panel
        {
            Width = 1,
            Height = S(24),
            BackColor = DarkTheme.Border,
            Margin = new Padding(S(5), S(4), S(5), 0)
        };

        _btnRecord = MakeCompactHeaderBtn("● Record", danger: true);
        _btnRecord.Click += (_, _) => ToggleVideoRecording();

        _btnUndo = MakeCompactHeaderBtn("Undo");
        _btnUndo.Click += (_, _) => TriggerUndo();

        var sepCatalog = new Panel
        {
            Width = 1,
            Height = S(24),
            BackColor = DarkTheme.Border,
            Margin = new Padding(S(5), S(4), S(5), 0)
        };

        _btnCatalog = MakeCompactHeaderBtn("▤ Catalog...");
        _btnCatalog.Click += (_, _) => OpenCatalogCaptureDialog();

        _btnAutoSnap = MakeCompactHeaderBtn("⚡ Auto-Snap");
        _btnAutoSnap.Click += (_, _) => ToggleAutoSnap();

        _btnReplayToggle = MakeCompactHeaderBtn("↺ Replay");
        _btnReplayToggle.Click += (_, _) => ToggleReplayBuffer();

        _btnSaveReplay = MakeCompactHeaderBtn($"💾 Save {_settings.ReplayBufferSeconds}s", primary: true);
        _btnSaveReplay.Visible = false;
        _btnSaveReplay.Click += (_, _) => TriggerSaveInstantReplay();

        _btnLiveGhost = MakeCompactHeaderBtn("👻 Ghost");
        _btnLiveGhost.Click += (_, _) => ToggleLiveGhostOverlay();

        captureBar.Controls.AddRange([_cmbCaptureTarget, _btnCapture, _btnSelectRegion, _lblRegionBadge, _btnClearRegion, sep, _btnRecord, _btnUndo, sepCatalog, _btnCatalog, _btnAutoSnap, _btnReplayToggle, _btnSaveReplay, _btnLiveGhost]);

        var clipPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        _chkAutoCopy = DarkTheme.MakeCheckBox("Auto-copy", _settings.AutoCopyToClipboard, DarkTheme.SmallBold);
        _chkAutoCopy.Margin = new Padding(S(8), S(7), S(2), 0);
        _chkAutoCopy.CheckedChanged += (_, _) =>
        {
            _settings.AutoCopyToClipboard = _saved.AutoCopyToClipboard = _chkAutoCopy.Checked;
            SaveSettings();
        };
        clipPanel.Controls.Add(_chkAutoCopy);

        // Dock order: Fill first, Right second; strip2 first, strip1 second so strip1 sits on top
        strip2.Controls.Add(captureBar);
        strip2.Controls.Add(clipPanel);

        headerHost.Controls.Add(strip2);
        headerHost.Controls.Add(strip1);

        // ── 2. BOTTOM STATUS BAR ─────────────────────────────────────
        var bottomBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = S(32),
            BackColor = DarkTheme.Surface,
            Padding = new Padding(S(12), S(5), S(12), S(4))
        };
        bottomBar.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(pen, 0, 0, bottomBar.Width, 0);
        };
        var botGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        botGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        botGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        _lblStatusLeft = new Label { Dock = DockStyle.Fill, UseMnemonic = false, ForeColor = DarkTheme.Muted, Font = DarkTheme.SmallFont, TextAlign = ContentAlignment.MiddleLeft };
        _lblStatusRight = new Label { Dock = DockStyle.Fill, UseMnemonic = false, ForeColor = DarkTheme.Muted, Font = DarkTheme.SmallFont, TextAlign = ContentAlignment.MiddleRight };
        botGrid.Controls.Add(_lblStatusLeft, 0, 0);
        botGrid.Controls.Add(_lblStatusRight, 1, 0);
        bottomBar.Controls.Add(botGrid);

        // ── 3. MAIN 3-PANE SPLIT LAYOUT ──────────────────────────────
        _outerSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = S(5),
            BackColor = DarkTheme.Border
        };
        _outerSplit.Panel1.BackColor = DarkTheme.Surface;
        _outerSplit.Panel2.BackColor = DarkTheme.Bg;

        _innerSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = S(5),
            BackColor = DarkTheme.Border
        };
        _innerSplit.Panel1.BackColor = DarkTheme.Bg;
        _innerSplit.Panel2.BackColor = DarkTheme.Surface;

        var outerSplit = _outerSplit;
        var innerSplit = _innerSplit;

        // ── 3A. LEFT PANE: LIVE FILMSTRIP ────────────────────────────
        var leftLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(S(8)) };
        leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var filterTopRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, S(6)) };
        filterTopRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filterTopRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _txtFilter = DarkTheme.MakeTextBox("Filter shots, videos, modals, tags...");
        _txtFilter.Dock = DockStyle.Fill;
        _txtFilter.Margin = new Padding(0, S(1), S(4), 0);
        _txtFilter.TextChanged += (_, _) => { if (!_suppressFilterEvents) RebuildFilmstrip(preserveSelection: true); };

        _cmbTriageFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallFont,
            Width = S(118),
            Margin = new Padding(0)
        };
        _cmbTriageFilter.Items.AddRange(["All Status", "NeedsRedesign", "Bug", "InProgress", "Approved", "Archived"]);
        _cmbTriageFilter.SelectedIndex = 0;
        _cmbTriageFilter.SelectedIndexChanged += (_, _) => { if (!_suppressFilterEvents) RebuildFilmstrip(preserveSelection: true); };

        filterTopRow.Controls.Add(_txtFilter, 0, 0);
        filterTopRow.Controls.Add(_cmbTriageFilter, 1, 0);

        var filmSubBar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 0, 0, S(6)) };
        filmSubBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filmSubBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filmSubBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _chkFollowLatest = DarkTheme.MakeCheckBox("Follow latest", _settings.FollowLatestShot, DarkTheme.SmallFont);
        _chkFollowLatest.ForeColor = DarkTheme.Muted;
        _chkFollowLatest.CheckedChanged += (_, _) =>
        {
            _settings.FollowLatestShot = _saved.FollowLatestShot = _chkFollowLatest.Checked;
            SaveSettings();
        };

        _chkIssuesOnly = DarkTheme.MakeCheckBox("Issues only", false, DarkTheme.SmallFont);
        _chkIssuesOnly.ForeColor = DarkTheme.Warning;
        _chkIssuesOnly.Margin = new Padding(S(8), S(3), 0, 0);
        _chkIssuesOnly.CheckedChanged += (_, _) => { if (!_suppressFilterEvents) RebuildFilmstrip(preserveSelection: true); };

        _lblShotCount = new Label
        {
            Text = "0 items",
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Anchor = AnchorStyles.Right
        };
        filmSubBar.Controls.Add(_chkFollowLatest, 0, 0);
        filmSubBar.Controls.Add(_chkIssuesOnly, 1, 0);
        filmSubBar.Controls.Add(_lblShotCount, 2, 0);

        _filmstrip = new FilmstripListBox(GetOrLoadThumbnail)
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.Bg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            SelectionMode = SelectionMode.MultiExtended
        };
        _filmstrip.SelectedIndexChanged += (_, _) => OnFilmstripSelectionChanged();
        _filmstrip.MouseDown += OnFilmstripMouseDown;
        _filmstrip.DoubleClick += (_, _) => OpenSelectedMedia();
        _filmstrip.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete && _filmstrip.SelectedItems.Count > 0)
            {
                e.Handled = true;
                DeleteSelectedShots();
            }
            else if (e.Control && e.KeyCode == Keys.C && _filmstrip.SelectedItem is SessionShotEntry)
            {
                e.Handled = true;
                CopySelectedToClipboard();
            }
        };

        var shotMenu = new ContextMenuStrip { Renderer = DarkTheme.CreateMenuRenderer(), BackColor = DarkTheme.Surface, ForeColor = DarkTheme.Text };
        _menuOpenViewer = new ToolStripMenuItem("Open PNG in Default Viewer", null, (_, _) => OpenSelectedMedia());
        _menuEditVideo = new ToolStripMenuItem("✂ Scrub / Trim / Extract Frame / Export GIF...", null, (_, _) => OpenVideoEditorForSelected()) { Visible = false };
        _menuCopyClipboard = new ToolStripMenuItem("Copy to Clipboard (Ctrl+C)", null, (_, _) => CopySelectedToClipboard());
        var menuCopyAnnotated = new ToolStripMenuItem("Copy Annotated Image to Clipboard", null, (_, _) => CopyAnnotatedToClipboard());
        var menuExportAnnotated = new ToolStripMenuItem("Export Annotated PNG...", null, (_, _) => ExportAnnotatedPng());
        _menuCopyPosterClipboard = new ToolStripMenuItem("Copy Poster Image to Clipboard", null, (_, _) => CopySelectedPosterToClipboard()) { Visible = false };
        var menuReveal = new ToolStripMenuItem("Reveal in File Explorer", null, (_, _) => RevealSelectedMedia());
        _menuExportMeta = new ToolStripMenuItem("Export PNG Chunks to JSON...", null, (_, _) => ExportSelectedChunks());
        var menuCompareShot = new ToolStripMenuItem("Compare With Another Session...", null, (_, _) =>
        {
            OpenCompareDialog((_filmstrip.SelectedItem as SessionShotEntry)?.FileName);
        });
        var menuCopyGh = new ToolStripMenuItem("Copy as GitHub Issue Markdown", null, (_, _) => CopySelectedAsGitHubMarkdown());
        var menuCopyBrief = new ToolStripMenuItem("Copy AI Redesign Brief (Selected Shot(s))", null, (_, _) => CopySelectedRedesignBrief());
        var menuAttachMockup = new ToolStripMenuItem("Attach Target Mockup PNG...", null, (_, _) => AttachMockupToSelectedShot());
        var menuTrackMockup = new ToolStripMenuItem("3-Way Track (Before → Mockup → Current)...", null, (_, _) => OpenMockupTrackDialog());
        var menuGhostMockup = new ToolStripMenuItem("Launch Live Ghost Overlay on Game Window", null, (_, _) => LaunchLiveGhostForSelectedShot());
        var menuRemoveMockup = new ToolStripMenuItem("Remove Attached Mockup", null, (_, _) => RemoveMockupFromSelectedShot());
        var menuTriage = new ToolStripMenuItem("Set Triage Status");
        foreach (string st in new[] { "NeedsRedesign", "InProgress", "Bug", "Approved", "Archived", "None" })
        {
            string statusVal = st;
            menuTriage.DropDownItems.Add(new ToolStripMenuItem(statusVal, null, (_, _) => SetTriageOnSelectedShots(statusVal)));
        }
        var menuMoveUp = new ToolStripMenuItem("Move Earlier in Order ▲", null, (_, _) => MoveSelectedShotOrder(-1));
        var menuMoveDown = new ToolStripMenuItem("Move Later in Order ▼", null, (_, _) => MoveSelectedShotOrder(+1));
        var menuCopyToSession = new ToolStripMenuItem("Copy Selected to Another Session...", null, (_, _) => TransferSelectedShots(move: false));
        var menuMoveToSession = new ToolStripMenuItem("Move Selected to Another Session...", null, (_, _) => TransferSelectedShots(move: true));
        var menuDelete = new ToolStripMenuItem("Delete Selected Item(s)", null, (_, _) => DeleteSelectedShots());
        shotMenu.Items.AddRange([
            _menuOpenViewer, _menuEditVideo, _menuCopyClipboard, menuCopyAnnotated, menuExportAnnotated,
            _menuCopyPosterClipboard, menuCopyGh, menuCopyBrief, menuReveal, _menuExportMeta, menuCompareShot,
            new ToolStripSeparator(),
            menuAttachMockup, menuTrackMockup, menuGhostMockup, menuRemoveMockup,
            new ToolStripSeparator(),
            menuTriage, menuMoveUp, menuMoveDown, menuCopyToSession, menuMoveToSession,
            new ToolStripSeparator(),
            menuDelete
        ]);
        shotMenu.Opening += (_, _) => UpdateShotContextMenuLabels();
        _filmstrip.ContextMenuStrip = shotMenu;

        leftLayout.Controls.Add(filterTopRow, 0, 0);
        leftLayout.Controls.Add(filmSubBar, 0, 1);
        leftLayout.Controls.Add(_filmstrip, 0, 2);
        outerSplit.Panel1.Controls.Add(leftLayout);

        // ── 3B. CENTER PANE: MARKUP/CALIPERS BAR + PREVIEW + NAV ─────
        _preview = new PreviewCanvasPanel { Dock = DockStyle.Fill };
        _preview.PlayVideoRequested += (_, _) => OpenSelectedMedia();
        _preview.AnnotationsChanged += OnPreviewAnnotationsChanged;

        var markupBar = new DarkTheme.AutoHeightPanel
        {
            Dock = DockStyle.Top,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(S(8), S(5), S(8), S(6)),
            Margin = new Padding(0)
        };
        markupBar.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(pen, 0, markupBar.Height - 1, markupBar.Width, markupBar.Height - 1);
        };

        var markupRow1 = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Top,
            Margin = new Padding(0),
            Padding = new Padding(0, 0, 0, S(4))
        };
        var markupRow2 = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Top,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        Button AddCanvasTool(CanvasToolMode mode, string label, bool active = false)
        {
            var b = DarkTheme.MakeScaledButton(this, label, primary: active, minLogicalHeight: 28, padX: 7, padY: 3);
            b.Margin = new Padding(S(2), S(1), S(2), S(1));
            b.Font = DarkTheme.SmallBold;
            b.Click += (_, _) => SetActiveCanvasTool(mode);
            _canvasToolButtons[mode] = b;
            markupRow1.Controls.Add(b);
            return b;
        }

        AddCanvasTool(CanvasToolMode.Pan, "Pan", active: true);
        AddCanvasTool(CanvasToolMode.Pin, "① Pin");
        AddCanvasTool(CanvasToolMode.Arrow, "↗ Arrow");
        AddCanvasTool(CanvasToolMode.Box, "▭ Box");
        AddCanvasTool(CanvasToolMode.Spotlight, "◎ Spot");
        AddCanvasTool(CanvasToolMode.Redact, "▒ Redact");
        AddCanvasTool(CanvasToolMode.Ruler, "📏 Ruler");
        AddCanvasTool(CanvasToolMode.Eyedropper, "💧 WCAG");

        _cmbMarkupSeverity = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Warning,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallBold,
            Width = S(104),
            Margin = new Padding(S(2), S(2), S(4), S(1))
        };
        _cmbMarkupSeverity.Items.AddRange(["Clutter", "Hierarchy", "Bug", "Copy", "Idea"]);
        _cmbMarkupSeverity.SelectedIndex = 0;
        _cmbMarkupSeverity.SelectedIndexChanged += (_, _) =>
        {
            if (_cmbMarkupSeverity.SelectedIndex >= 0)
                _preview.ActiveSeverity = (AnnotationSeverity)_cmbMarkupSeverity.SelectedIndex;
        };

        _cmbOverlayGrid = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallFont,
            Width = S(132),
            Margin = new Padding(S(2), S(2), S(4), S(1))
        };
        _cmbOverlayGrid.Items.AddRange(["No Grid", "Safe Areas", "32px Grid", "21:9 Safe Zone"]);
        _cmbOverlayGrid.SelectedIndex = 0;
        _cmbOverlayGrid.SelectedIndexChanged += (_, _) =>
            _preview.GridMode = (OverlayGridMode)Math.Clamp(_cmbOverlayGrid.SelectedIndex, 0, 3);

        _chkShowMarkup = MakeToggleCheck("Markup");
        _chkShowMarkup.Checked = true;
        _chkShowMarkup.Margin = new Padding(S(6), S(5), S(4), 0);
        _chkShowMarkup.CheckedChanged += (_, _) => _preview.ShowAnnotations = _chkShowMarkup.Checked;

        _btnUndoMarkup = DarkTheme.MakeScaledButton(this, "↶", minLogicalWidth: 32, minLogicalHeight: 28, padX: 6, padY: 2);
        _btnUndoMarkup.Margin = new Padding(S(2), S(1), S(2), S(1));
        _btnUndoMarkup.Click += (_, _) => _preview.UndoLastAnnotation();

        _btnCopyAnnotated = DarkTheme.MakeScaledButton(this, "Copy Marked", minLogicalHeight: 28, padX: 8, padY: 2);
        _btnCopyAnnotated.Margin = new Padding(S(4), S(1), S(2), S(1));
        _btnCopyAnnotated.Font = DarkTheme.SmallBold;
        _btnCopyAnnotated.Click += (_, _) => CopyAnnotatedToClipboard();

        _cmbMockupMode = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Accent,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallBold,
            Width = S(128),
            Margin = new Padding(S(6), S(2), S(2), S(1)),
            Visible = false
        };
        _cmbMockupMode.Items.AddRange(["Mockup: Off", "Onion-Skin", "Swipe Split", "Mockup Diff"]);
        _cmbMockupMode.SelectedIndex = 1;
        _cmbMockupMode.SelectedIndexChanged += (_, _) =>
        {
            _preview.MockupMode = (MockupOverlayMode)Math.Clamp(_cmbMockupMode.SelectedIndex, 0, 3);
        };

        _trackMockupOpacity = new TrackBar
        {
            Minimum = 10,
            Maximum = 90,
            Value = 40,
            TickStyle = TickStyle.None,
            Width = S(78),
            Height = S(24),
            BackColor = DarkTheme.Surface,
            Margin = new Padding(S(2), S(2), S(2), 0),
            Visible = false
        };
        _lblMockupOpacity = new Label
        {
            AutoSize = true,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            Margin = new Padding(S(2), S(6), S(4), 0),
            Text = "40%",
            Visible = false
        };
        _trackMockupOpacity.ValueChanged += (_, _) =>
        {
            _lblMockupOpacity.Text = $"{_trackMockupOpacity.Value}%";
            _preview.MockupOpacity = _trackMockupOpacity.Value / 100f;
        };

        _lblCaliperReadout = new Label
        {
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            Margin = new Padding(S(8), S(6), S(2), 0),
            Text = string.Empty
        };

        markupRow2.Controls.AddRange([_cmbMarkupSeverity, _cmbOverlayGrid, _chkShowMarkup, _btnUndoMarkup, _btnCopyAnnotated, _cmbMockupMode, _trackMockupOpacity, _lblMockupOpacity, _lblCaliperReadout]);
        // Dock order: row2 first, row1 second so row1 sits above row2
        markupBar.Controls.Add(markupRow2);
        markupBar.Controls.Add(markupRow1);

        _preview.RulerMeasured += m => _lblCaliperReadout.Text = $"ΔX {m.DeltaX}px · ΔY {m.DeltaY}px · {m.DistancePx:0.0}px";
        _preview.EyedropperForegroundSampled += fg =>
        {
            _lblCaliperReadout.ForeColor = DarkTheme.Accent;
            _lblCaliperReadout.Text = $"FG #{fg.R:X2}{fg.G:X2}{fg.B:X2} — click BG pixel";
        };
        _preview.ContrastSampled += c =>
        {
            _lblCaliperReadout.ForeColor = c.PassesAaNormal ? DarkTheme.Success : (c.PassesAaLarge ? DarkTheme.Warning : DarkTheme.Danger);
            _lblCaliperReadout.Text = $"{c.ForegroundHex}/{c.BackgroundHex} {c.ContrastRatio:0.0}:1 ({c.GradeLabel})";
        };

        var previewBar = new DarkTheme.AutoHeightPanel
        {
            Dock = DockStyle.Bottom,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(S(12), S(7), S(12), S(9)),
            Margin = new Padding(0)
        };
        previewBar.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(pen, 0, 0, previewBar.Width, 0);
        };

        _lblNavStatus = new Label
        {
            Dock = DockStyle.Top,
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            Height = S(24),
            Padding = new Padding(S(2), 0, S(2), S(4)),
            Text = "No captures yet"
        };

        var navRow = new DarkTheme.AutoHeightPanel
        {
            Dock = DockStyle.Top,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        var navLeft = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Padding = new Padding(0, 0, S(12), 0),
            Margin = new Padding(0)
        };
        _btnPrev = DarkTheme.MakeScaledButton(this, "← Prev", minLogicalHeight: 30, padX: 9, padY: 3);
        _btnPrev.Click += (_, _) => StepSelection(-1);
        _btnNext = DarkTheme.MakeScaledButton(this, "Next →", minLogicalHeight: 30, padX: 9, padY: 3);
        _btnNext.Click += (_, _) => StepSelection(+1);
        navLeft.Controls.AddRange([_btnPrev, _btnNext]);

        var navRight = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0)
        };
        _btnOpenExternal = DarkTheme.MakeScaledButton(this, "Open PNG", minLogicalHeight: 30, padX: 10, padY: 3);
        _btnOpenExternal.Click += (_, _) => OpenSelectedMedia();
        _btnEditVideo = DarkTheme.MakeScaledButton(this, "✂ Trim / GIF", primary: true, minLogicalHeight: 30, padX: 10, padY: 3);
        _btnEditVideo.Visible = false;
        _btnEditVideo.Click += (_, _) => OpenVideoEditorForSelected();
        _chkCvRegions = MakeToggleCheck("CV Panels");
        _chkCvRegions.CheckedChanged += (_, _) => _preview.ShowCvOverlay = _chkCvRegions.Checked;
        _chkOcrBoxes = MakeToggleCheck("OCR Boxes");
        _chkOcrBoxes.CheckedChanged += (_, _) => _preview.ShowOcrOverlay = _chkOcrBoxes.Checked;
        _chkActualSize = MakeToggleCheck("1:1 Zoom");
        _chkActualSize.CheckedChanged += (_, _) => _preview.ActualSizeMode = _chkActualSize.Checked;
        navRight.Controls.AddRange([_btnOpenExternal, _btnEditVideo, _chkCvRegions, _chkOcrBoxes, _chkActualSize]);

        navRow.Controls.Add(navRight);
        navRow.Controls.Add(navLeft);

        previewBar.Controls.Add(navRow);
        previewBar.Controls.Add(_lblNavStatus);

        innerSplit.Panel1.Controls.Add(_preview);
        innerSplit.Panel1.Controls.Add(previewBar);
        innerSplit.Panel1.Controls.Add(markupBar);

        // ── 3C. RIGHT PANE: METADATA & CLIENT PANEL INSPECTOR ────────
        _inspector = new MetadataInspectorControl();
        _inspector.AnnotationSaver = SaveAnnotation;
        _inspector.AnnotationSaved += OnFilmstripSelectionChanged;
        _inspector.ExportChunksRequested += ExportChunksFromPath;
        _inspector.CanvasAnnotationsEdited += OnInspectorAnnotationsEdited;
        _inspector.CanvasAnnotationSelected += id => _preview.SelectAnnotation(id);
        _preview.AnnotationSelected += ann => _inspector.SetCanvasAnnotations(_preview.CurrentAnnotations, ann.Id, focusMarkupTab: ann.Kind == AnnotationKind.Pin);
        innerSplit.Panel2.Controls.Add(_inspector);

        outerSplit.Panel2.Controls.Add(innerSplit);

        Controls.Add(outerSplit);
        Controls.Add(headerHost);
        Controls.Add(bottomBar);
        ResumeLayout(performLayout: true);

        // Set safe DPI-scaled min sizes and restore balanced/persisted splitter distances once layout completes
        Shown += (_, _) =>
        {
            if (_restoredWindowState?.Maximized == true)
                WindowState = FormWindowState.Maximized;

            int outerMin1 = S(280);
            int outerMin2 = S(580);
            if (_outerSplit.Width > outerMin1 + outerMin2 + S(20))
            {
                _outerSplit.Panel1MinSize = outerMin1;
                _outerSplit.Panel2MinSize = outerMin2;
                int desiredOuter = _restoredWindowState?.OuterSplitterDistance ?? S(360);
                _outerSplit.SplitterDistance = Math.Clamp(desiredOuter, _outerSplit.Panel1MinSize, _outerSplit.Width - _outerSplit.Panel2MinSize);
            }
            int innerMin1 = S(380);
            int innerMin2 = S(340);
            if (_innerSplit.Width > innerMin1 + innerMin2 + S(20))
            {
                _innerSplit.Panel1MinSize = innerMin1;
                _innerSplit.Panel2MinSize = innerMin2;
                int desiredInner = _restoredWindowState?.InnerSplitterDistance ?? (int)(_innerSplit.Width * 0.58);
                _innerSplit.SplitterDistance = Math.Clamp(desiredInner, _innerSplit.Panel1MinSize, _innerSplit.Width - _innerSplit.Panel2MinSize);
            }

            if (WindowState == FormWindowState.Normal)
                _lastNormalBounds = Bounds;
            _windowStateReady = true;

            _outerSplit.SplitterMoved += (_, _) => SaveWindowState();
            _innerSplit.SplitterMoved += (_, _) => SaveWindowState();

            ActiveControl = _filmstrip;
            _instance.OnSecondStart(OnSecondStart);
            string notice = string.Join(" ", new[] { _hotkeyWarning, start.Notice, _store.Notice }.Where(n => n != null));
            if (notice.Length > 0) SetStatus(notice, start.NoticeIsError || _hotkeyWarning != null);
        };

        ResizeEnd += (_, _) =>
        {
            CaptureNormalBounds();
            SaveWindowState();
        };
        SizeChanged += (_, _) => CaptureNormalBounds();
        LocationChanged += (_, _) => CaptureNormalBounds();

        // ── 4. SYSTEM TRAY ICON ──────────────────────────────────────
        var trayMenu = new ContextMenuStrip { Renderer = DarkTheme.CreateMenuRenderer(), BackColor = DarkTheme.Surface, ForeColor = DarkTheme.Text };
        trayMenu.Items.Add("Show Studio Window", null, (_, _) => RestoreWindow());
        trayMenu.Items.Add("Capture Now", null, (_, _) => TriggerCapture());
        trayMenu.Items.Add("Select Region...", null, (_, _) => OpenRegionSelector());
        trayMenu.Items.Add("Capture Screen Catalog...", null, (_, _) => OpenCatalogCaptureDialog());
        trayMenu.Items.Add("Microsoft Edge Web Bookmarklet...", null, (_, _) => OpenWebBookmarkletDialog());
        trayMenu.Items.Add("Worktree Assets & Build Tools...", null, (_, _) => OpenBuildToolsDialog());
        trayMenu.Items.Add("Record / Stop Video", null, (_, _) => ToggleVideoRecording());
        trayMenu.Items.Add("Undo Last Capture", null, (_, _) => TriggerUndo());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Open Session Folder", null, (_, _) => OpenPath(_store.OutputDirectory));
        trayMenu.Items.Add("Exit", null, (_, _) => { _forceExit = true; Close(); });

        _trayIcon = new NotifyIcon
        {
            Icon = _trayIconHandle,
            Text = $"TacSim Shot Studio ({_settings.CaptureHotkey})",
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => RestoreWindow();

        // ── 5. TIMERS ────────────────────────────────────────────────
        _gamePollTimer = new System.Windows.Forms.Timer { Interval = 2200 };
        _gamePollTimer.Tick += async (_, _) => await PollTacSimStatusAsync();
        _gamePollTimer.Start();

        _recordingTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _recordingTimer.Tick += (_, _) => OnRecordingTimerTick();

        _foregroundWatcher = new ForegroundWatcher(_hotkeys.Update);

        RefreshSessionDropdown();
        UpdateCaptureModeButtons();
        RebuildFilmstrip(preserveSelection: false, selectLast: true);
        UpdateStatusBar();
        _ = PollTacSimStatusAsync();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTheme.EnableDarkTitleBar(this);
        RegisterConfiguredHotkeys();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        CaptureNormalBounds();
        SaveWindowState();
        _inspector.SaveUnsavedText();
        if (!_forceExit && e.CloseReason == CloseReason.UserClosing && _settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            _toast.ShowToast("TacSim Shot Running in Tray", $"Global hotkey {_settings.CaptureHotkey} stays active. Double-click tray icon to reopen.");
            return;
        }
        if (_activeRecorder != null && !_stoppingVideo)
        {
            try { Task.Run(() => _activeRecorder.StopAndSaveAsync()).GetAwaiter().GetResult(); }
            catch { _activeRecorder.CancelAndDiscard(); }
            _activeRecorder.Dispose();
            _activeRecorder = null;
            _recordingTimer.Stop();
            _recordingBorder.Hide();
        }
        if (_savingReplayTask is { IsCompleted: false } pendingReplay)
        {
            try { pendingReplay.Wait(TimeSpan.FromSeconds(10)); } catch { }
        }
        if (_inspector.HasNotSaved && e.CloseReason != CloseReason.WindowsShutDown &&
            MessageBox.Show(this, "A title or design note could not be saved and will be lost. Close anyway?",
                "Note Not Saved", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            e.Cancel = true;
            _forceExit = false;
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _webBridge.Dispose();
            _instance.Dispose();
            _foregroundWatcher.Dispose();
            UnregisterAllHotkeys();
            _recordingTimer.Stop();
            _recordingTimer.Dispose();
            _activeRecorder?.Dispose();
            _autoSnapWatcher?.Dispose();
            _replayRecorder?.Dispose();
            if (_liveGhostOverlay != null && !_liveGhostOverlay.IsDisposed) _liveGhostOverlay.Dispose();
            _liveGhostOverlay = null;
            _recordingBorder.Dispose();
            _gamePollTimer.Stop();
            _gamePollTimer.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIconHandle.Dispose();
            _toast.Dispose();
            ClearThumbnailCache();
        }
        base.Dispose(disposing);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            if (id == HOTKEY_ID_CAPTURE)
                TriggerCapture();
            else if (id == HOTKEY_ID_RECORD)
                ToggleVideoRecording();
            else if (id == HOTKEY_ID_REPLAY)
                TriggerSaveInstantReplay();
            else if (id == HOTKEY_ID_UNDO && _hotkeys.IsInFront)
                TriggerUndo();
            return;
        }
        base.WndProc(ref m);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Shift | Keys.F))
        {
            OpenGlobalSearchDialog();
            return true;
        }
        if (!IsTyping(this))
        {
            if (keyData == Keys.Left) { StepSelection(-1); return true; }
            if (keyData == Keys.Right) { StepSelection(+1); return true; }
            if (keyData == (Keys.Control | Keys.C) && _filmstrip.SelectedItem is SessionShotEntry)
            {
                CopySelectedToClipboard();
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>ActiveControl is only the nearest container, so this walks down to the control with the focus.</summary>
    public static bool IsTyping(ContainerControl top)
    {
        Control? c = top.ActiveControl;
        while (c is ContainerControl inner && inner.ActiveControl != null)
            c = inner.ActiveControl;
        return c is TextBoxBase;
    }

    private void RegisterConfiguredHotkeys()
    {
        UnregisterAllHotkeys();
        if (!IsHandleCreated) return;

        var warnings = new List<string>();

        if (HotkeyParser.TryParse(_settings.CaptureHotkey, out var cap, out string? capErr) && cap != null)
        {
            if (_hotkeys.Set(HOTKEY_ID_CAPTURE, cap))
                _activeCaptureHotkey = cap;
            else
                warnings.Add($"Capture hotkey '{cap.CanonicalName}' is already in use by another app.");
        }
        else
        {
            warnings.Add($"Invalid capture hotkey: {capErr}");
        }

        if (!string.IsNullOrWhiteSpace(_settings.RecordHotkey) &&
            !_settings.RecordHotkey.Equals("none", StringComparison.OrdinalIgnoreCase) &&
            HotkeyParser.TryParse(_settings.RecordHotkey, out var rec, out _) && rec != null)
        {
            if (_hotkeys.Set(HOTKEY_ID_RECORD, rec))
                _activeRecordHotkey = rec;
            else
                warnings.Add($"Record hotkey '{rec.CanonicalName}' is already in use.");
        }

        if (!string.IsNullOrWhiteSpace(_settings.ReplayHotkey) &&
            !_settings.ReplayHotkey.Equals("none", StringComparison.OrdinalIgnoreCase) &&
            HotkeyParser.TryParse(_settings.ReplayHotkey, out var rep, out _) && rep != null)
        {
            if (_hotkeys.Set(HOTKEY_ID_REPLAY, rep))
                _activeReplayHotkey = rep;
            else
                warnings.Add($"Replay hotkey '{rep.CanonicalName}' is already in use.");
        }

        if (!string.IsNullOrWhiteSpace(_settings.UndoHotkey) &&
            !_settings.UndoHotkey.Equals("none", StringComparison.OrdinalIgnoreCase) &&
            HotkeyParser.TryParse(_settings.UndoHotkey, out var undo, out _) && undo != null)
        {
            if (_hotkeys.Set(HOTKEY_ID_UNDO, undo))
                _activeUndoHotkey = undo;
            else
                warnings.Add($"Undo hotkey '{undo.CanonicalName}' is already in use.");
        }

        UpdateCaptureModeButtons();
        string capLabel = _activeCaptureHotkey?.CanonicalName ?? _settings.CaptureHotkey;
        _preview.EmptyPrompt = $"Press [{capLabel}] while playing TacSim 3D to capture screenshots into '{_store.Manifest.SessionName}'.";
        _trayIcon.Text = $"TacSim Shot Studio ({capLabel})";

        _hotkeyWarning = warnings.Count > 0 ? string.Join(" ", warnings) : null;
        if (_hotkeyWarning != null)
            SetStatus(_hotkeyWarning, isError: true);
        else
            UpdateHotkeyStatus();
    }

    private void UnregisterAllHotkeys()
    {
        if (IsHandleCreated) _hotkeys.Clear();
        _activeCaptureHotkey = null;
        _activeRecordHotkey = null;
        _activeReplayHotkey = null;
        _activeUndoHotkey = null;
    }

    private void UpdateCaptureModeButtons()
    {
        string capLabel = _activeCaptureHotkey?.CanonicalName ?? _settings.CaptureHotkey;
        string recLabel = _activeRecordHotkey?.CanonicalName ?? _settings.RecordHotkey;
        bool hasRecKey = !string.IsNullOrWhiteSpace(recLabel) && !recLabel.Equals("none", StringComparison.OrdinalIgnoreCase);

        if (_activeRegion != null)
        {
            _btnCapture.Text = $"Capture Region [{capLabel}]";
            _lblRegionBadge.Text = $"Region: {_activeRegion.FormatBadge()}";
            _lblRegionBadge.ForeColor = DarkTheme.Accent;
            _btnClearRegion.Visible = true;
        }
        else
        {
            _btnCapture.Text = $"Capture [{capLabel}]";
            _lblRegionBadge.Text = "Full Window";
            _lblRegionBadge.ForeColor = DarkTheme.Muted;
            _btnClearRegion.Visible = false;
        }

        if (_activeRecorder == null)
        {
            string recPrefix = _activeRegion != null ? "● Record Region" : "● Record";
            _btnRecord.Text = hasRecKey ? $"{recPrefix} [{recLabel}]" : recPrefix;
            _btnRecord.BackColor = DarkTheme.SurfaceElevated;
            _btnRecord.ForeColor = DarkTheme.Danger;
            _btnRecord.FlatAppearance.BorderColor = Color.FromArgb(120, 48, 54);
        }
    }

    private ManualCaptureSource ActiveManualSource =>
        (_cmbCaptureTarget?.SelectedItem as CaptureTargetItem)?.Source
        ?? WindowCapture.ParseManualCaptureSource(_settings.ManualCaptureSource);

    private void SelectCaptureTargetInCombo(ManualCaptureSource source)
    {
        _suppressTargetComboEvent = true;
        try
        {
            for (int i = 0; i < _cmbCaptureTarget.Items.Count; i++)
            {
                if (_cmbCaptureTarget.Items[i] is CaptureTargetItem item && item.Source == source)
                {
                    _cmbCaptureTarget.SelectedIndex = i;
                    return;
                }
            }
            if (_cmbCaptureTarget.Items.Count > 0)
                _cmbCaptureTarget.SelectedIndex = 0;
        }
        finally
        {
            _suppressTargetComboEvent = false;
        }
    }

    private void OnCaptureTargetChanged()
    {
        if (_suppressTargetComboEvent) return;
        var src = ActiveManualSource;
        _settings.ManualCaptureSource = _saved.ManualCaptureSource = src.ToString();
        SaveSettings();
        _hotkeys.Update();
        UpdateCaptureModeButtons();
        RefreshArmedWatchers(restartAutoSnap: true, restartReplay: true);
        if (_liveGhostOverlay != null && !_liveGhostOverlay.IsDisposed)
        {
            string activeMockup = _liveGhostOverlay.MockupPath;
            if (File.Exists(activeMockup))
                StartLiveGhostOverlay(activeMockup);
            else
                CloseLiveGhostOverlay();
        }
        _ = PollTacSimStatusAsync();
        SetStatus($"Manual capture target set to {src}.");
    }

    private void OpenWebBookmarkletDialog()
    {
        using var dlg = new WebBookmarkletDialog(
            _webBridge,
            () => TriggerCaptureForSource(ManualCaptureSource.Edge),
            freshToken =>
            {
                _settings.WebBridgeToken = _saved.WebBridgeToken = freshToken;
                SaveSettings();
            });
        dlg.ShowDialog(this);
    }

    private async Task<WebBridgeCaptureResult> HandleWebBridgeCaptureAsync(WebBridgeCapturePayload payload, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<WebBridgeCaptureResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        if (IsDisposed || Disposing || !IsHandleCreated)
            return new WebBridgeCaptureResult(false, 0, string.Empty, string.Empty, "Studio window is not ready.");

        using var reg = ct.Register(() => tcs.TrySetCanceled(ct));

        try
        {
            BeginInvoke(async () =>
            {
                if (IsDisposed || Disposing)
                {
                    tcs.TrySetResult(new WebBridgeCaptureResult(false, 0, string.Empty, string.Empty, "Studio window is closing."));
                    return;
                }
                var store = _store;
                try
                {
                    _toast.HideImmediately();
                    var shot = await WebBridgeServer.CaptureEdgeToStoreAsync(store, payload, _activeRegion, _settings.EnableOcr);
                    var m = shot.Meta;

                    bool copied = false;
                    string? clipWarning = null;
                    if (_settings.AutoCopyToClipboard)
                    {
                        copied = ClipboardHelper.TryCopyImageFile(shot.FilePath, out string? clipErr);
                        if (!copied) clipWarning = $"Clipboard copy failed: {clipErr}";
                    }

                    if (_settings.PlaySound) SystemSounds.Asterisk.Play();
                    string stateInfo = m.Diagnostics.MemoryAttached
                        ? $"Svelte: {m.PanelFeedKeys.Count} panels"
                        : "DOM summary";
                    string clipInfo = copied ? " · Copied" : string.Empty;

                    if (_settings.ShowToast && !IsDisposed)
                    {
                        _toast.ShowToast(
                            $"#{m.Sequence:D3} {m.InferredTitle}",
                            $"{m.FileName} · {stateInfo}{clipInfo} · {shot.TotalMs} ms");
                    }

                    if (!IsDisposed)
                    {
                        RefreshSessionDropdown();
                        if (store == _store)
                            RebuildFilmstrip(preserveSelection: !_settings.FollowLatestShot, selectSequence: _settings.FollowLatestShot ? m.Sequence : null);

                        SetStatus(
                            $"Edge Bookmarklet #{m.Sequence:D3} {m.FileName} ({m.Window.Width}×{m.Window.Height}, {stateInfo}{clipInfo}, {shot.TotalMs} ms) {clipWarning}".TrimEnd(),
                            isError: clipWarning != null);
                    }

                    tcs.TrySetResult(new WebBridgeCaptureResult(true, m.Sequence, m.FileName, m.InferredTitle));
                }
                catch (Exception ex)
                {
                    if (_settings.PlaySound) SystemSounds.Hand.Play();
                    if (!IsDisposed) SetStatus($"Edge bookmarklet capture failed: {ex.Message}", isError: true);
                    tcs.TrySetResult(new WebBridgeCaptureResult(false, 0, string.Empty, string.Empty, ex.Message));
                }
            });
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            return new WebBridgeCaptureResult(false, 0, string.Empty, string.Empty, "Studio window is closing.");
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    private void OpenCatalogCaptureDialog()
    {
        if (_activeRecorder != null || _startingVideo || _stoppingVideo)
        {
            SetStatus("Stop video recording before launching a screen catalog sweep.", isError: true);
            return;
        }

        if (!_inspector.SaveUnsavedText()) return;

        IReadOnlyList<IScreenCatalogRunner> runners =
        [
            new UnityStandaloneCatalogRunner(_settings.CatalogPlayerPath),
            new UnityEditorCatalogRunner(),
            new WebCatalogRunner(),
            new TerminalCatalogRunner()
        ];
        using var dlg = new CatalogCaptureDialog(
            sessionManager: _sessionManager,
            currentStore: _store,
            initialRepoRoot: _settings.RepoRootPath,
            defaultEnableOcr: _settings.EnableOcr,
            runners: runners,
            onTargetSessionReady: target =>
            {
                if (!string.Equals(target.OutputDirectory, _store.OutputDirectory, StringComparison.OrdinalIgnoreCase))
                    SwitchToStore(target);
            },
            onShotIngested: (target, shot) =>
            {
                if (IsDisposed) return;
                RefreshSessionDropdown();
                if (string.Equals(target.OutputDirectory, _store.OutputDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    RebuildFilmstrip(
                        preserveSelection: !_settings.FollowLatestShot,
                        selectSequence: _settings.FollowLatestShot ? shot.Meta.Sequence : null);
                }
                SetStatus($"Catalog #{shot.Meta.Sequence:D3}: {shot.Meta.FileName} ({shot.Meta.PanelFeedKeys.Count} panels, {shot.Meta.Diagnostics.OcrLineCount} OCR lines).");
            },
            initialAssetVaultPath: _settings.AssetVaultPath);

        dlg.ShowDialog(this);

        bool settingsChanged = false;
        if (!string.IsNullOrWhiteSpace(dlg.SelectedRepoRoot) &&
            !string.Equals(dlg.SelectedRepoRoot, _saved.RepoRootPath, StringComparison.OrdinalIgnoreCase))
        {
            _settings.RepoRootPath = _saved.RepoRootPath = dlg.SelectedRepoRoot;
            settingsChanged = true;
        }
        if (!string.Equals(dlg.SelectedCatalogPlayerPath, _saved.CatalogPlayerPath, StringComparison.OrdinalIgnoreCase))
        {
            _settings.CatalogPlayerPath = _saved.CatalogPlayerPath = dlg.SelectedCatalogPlayerPath;
            settingsChanged = true;
        }
        if (!string.IsNullOrWhiteSpace(dlg.SelectedAssetVaultPath) &&
            !string.Equals(dlg.SelectedAssetVaultPath, _saved.AssetVaultPath, StringComparison.OrdinalIgnoreCase))
        {
            _settings.AssetVaultPath = _saved.AssetVaultPath = dlg.SelectedAssetVaultPath;
            settingsChanged = true;
        }
        if (settingsChanged) SaveSettings();

        if (dlg.LastSummary is { } summary)
        {
            SetStatus($"Catalog sweep complete: {summary.Captured} captured, {summary.Failed} failed in {summary.ElapsedMs / 1000.0:0.0}s.");
            RefreshSessionDropdown();
            RebuildFilmstrip(preserveSelection: true);
        }
    }

    private void OpenBuildToolsDialog()
    {
        using var dlg = new BuildToolsDialog(_settings.RepoRootPath, _settings.AssetVaultPath, _settings.CatalogPlayerPath);
        dlg.ShowDialog(this);

        bool changed = false;
        if (!string.IsNullOrWhiteSpace(dlg.SelectedRepoRoot) &&
            !string.Equals(dlg.SelectedRepoRoot, _saved.RepoRootPath, StringComparison.OrdinalIgnoreCase))
        {
            _settings.RepoRootPath = _saved.RepoRootPath = dlg.SelectedRepoRoot;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(dlg.SelectedAssetVaultPath) &&
            !string.Equals(dlg.SelectedAssetVaultPath, _saved.AssetVaultPath, StringComparison.OrdinalIgnoreCase))
        {
            _settings.AssetVaultPath = _saved.AssetVaultPath = dlg.SelectedAssetVaultPath;
            changed = true;
        }
        if (changed) SaveSettings();
    }

    private void ClearActiveRegion()
    {
        if (_activeRecorder != null) return;
        _activeRegion = null;
        UpdateCaptureModeButtons();
        RefreshArmedWatchers(restartAutoSnap: false, restartReplay: true);
        SetStatus("Switched capture mode back to Full Window.");
    }

    private void OpenRegionSelector()
    {
        if (_activeRecorder != null)
        {
            SetStatus("Stop video recording before changing the capture region.", isError: true);
            return;
        }

        var source = ActiveManualSource;
        var win = WindowCapture.FindTargetWindow(source, _settings.ProcessName, _settings.WindowTitleFilter);
        if (win == null)
        {
            SetStatus($"Could not find a visible window for target '{source}'.", isError: true);
            return;
        }

        WindowClientGeometry geom;
        WindowCaptureResult snap;
        try
        {
            geom = WindowCapture.GetClientGeometry(win);
            snap = WindowCapture.CaptureClientArea(win);
        }
        catch (Exception ex)
        {
            SetStatus($"Cannot open region selector: {ex.Message}", isError: true);
            return;
        }

        RegionSelectionAction action = RegionSelectionAction.Cancel;
        CaptureRegion? selected = null;

        UnregisterAllHotkeys();
        try
        {
            using (snap)
            using (var selector = new RegionSelectorForm(snap.Bitmap, geom, _activeRegion))
            {
                if (selector.ShowDialog(this) == DialogResult.OK && selector.SelectedRegion != null)
                {
                    action = selector.ChosenAction;
                    selected = selector.SelectedRegion;
                }
            }
        }
        finally
        {
            RegisterConfiguredHotkeys();
        }

        if (selected == null || action == RegionSelectionAction.Cancel)
            return;

        _activeRegion = selected;
        UpdateCaptureModeButtons();
        RefreshArmedWatchers(restartAutoSnap: false, restartReplay: true);

        switch (action)
        {
            case RegionSelectionAction.CaptureShot:
                TriggerCapture();
                break;
            case RegionSelectionAction.RecordVideo:
                ToggleVideoRecording();
                break;
            case RegionSelectionAction.SetRegionOnly:
                SetStatus($"Active capture region set to {selected.FormatBadge()} @ ({selected.ClientPixels.X}, {selected.ClientPixels.Y}). Press Capture or Record to use it.");
                break;
        }
    }

    private async Task PollTacSimStatusAsync()
    {
        if (Interlocked.Exchange(ref _gamePollBusy, 1) != 0) return;
        try
        {
            var source = ActiveManualSource;
            var (text, color) = await Task.Run(async () =>
            {
                switch (source)
                {
                    case ManualCaptureSource.W11Term:
                    {
                        var sessions = await W11TermClient.ListAllSessionsAsync();
                        if (sessions.Count > 0)
                            return ($"● w11term Ready ({sessions.Count} {(sessions.Count == 1 ? "pane" : "panes")})", DarkTheme.Success);
                        return ("○ Waiting for w11term", DarkTheme.Warning);
                    }
                    case ManualCaptureSource.Edge:
                    {
                        var edge = WindowCapture.FindEdgeWindow();
                        string bridgeTxt = _webBridge.IsListening ? $"Bridge :{_webBridge.Port}" : "Bridge off";
                        if (edge != null)
                            return ($"● Edge Ready · {bridgeTxt}", DarkTheme.Success);
                        return ($"○ Waiting for Edge · {bridgeTxt}", DarkTheme.Warning);
                    }
                    case ManualCaptureSource.Auto:
                    {
                        var found = new List<string>();
                        if (WindowCapture.FindTacSimWindow(_settings.ProcessName, _settings.WindowTitleFilter) != null) found.Add("Unity");
                        if (W11TermClient.DiscoverInstances().Count > 0) found.Add("w11term");
                        if (WindowCapture.FindEdgeWindow() != null) found.Add("Edge");
                        if (found.Count > 0)
                            return ($"● Ready: {string.Join(" · ", found)}", DarkTheme.Success);
                        return ("○ Waiting for Unity / w11term / Edge", DarkTheme.Warning);
                    }
                    default:
                    {
                        var win = WindowCapture.FindTacSimWindow(_settings.ProcessName, _settings.WindowTitleFilter);
                        if (win != null)
                            return ($"● {win.WindowTitle} Ready", DarkTheme.Success);
                        return ($"○ Waiting for {_settings.WindowTitleFilter}", DarkTheme.Warning);
                    }
                }
            });

            if (IsDisposed) return;
            _lblGameStatus.Text = text;
            _lblGameStatus.ForeColor = color;
        }
        catch
        {
            // Ignore transient poll errors
        }
        finally
        {
            Interlocked.Exchange(ref _gamePollBusy, 0);
        }
    }

    private void TriggerCapture() => TriggerCaptureForSource(ActiveManualSource);

    private async void TriggerCaptureForSource(ManualCaptureSource requestedSource)
    {
        switch (_presses.Press())
        {
            case PressResult.Waits:
                SetStatus("Still saving the last shot. This press is taken right after it.");
                return;
            case PressResult.Dropped:
                if (_settings.PlaySound) SystemSounds.Hand.Play();
                SetStatus("Still saving the last shot, and one press waits already. Press again in a moment.", isError: true);
                return;
        }
        _btnCapture.Enabled = false;
        var store = _store; // The session can be switched while the shot is saved
        CaptureRegion? regionSnapshot = _activeRegion;

        try
        {
            _toast.HideImmediately();

            ManualCaptureSource resolved = requestedSource;
            if (resolved == ManualCaptureSource.Auto)
            {
                resolved = WindowCapture.DetectForegroundSource(_settings.ProcessName, _settings.WindowTitleFilter)
                    ?? (WindowCapture.FindTacSimWindow(_settings.ProcessName, _settings.WindowTitleFilter) != null
                        ? ManualCaptureSource.Unity
                        : (W11TermClient.DiscoverInstances().Count > 0
                            ? ManualCaptureSource.W11Term
                            : (WindowCapture.FindEdgeWindow() != null ? ManualCaptureSource.Edge : ManualCaptureSource.Unity)));
            }

            IntPtr? anchorHwnd = null;
            CompletedShot shot;

            switch (resolved)
            {
                case ManualCaptureSource.W11Term:
                    anchorHwnd = WindowCapture.FindW11TermWindow()?.Handle;
                    shot = await W11TermClient.CapturePaneAsync(
                        store,
                        region: regionSnapshot,
                        enableOcr: _settings.EnableOcr);
                    break;

                case ManualCaptureSource.Edge:
                    anchorHwnd = WindowCapture.FindEdgeWindow()?.Handle;
                    shot = await WebBridgeServer.CaptureEdgeToStoreAsync(
                        store,
                        payload: null,
                        region: regionSnapshot,
                        enableOcr: _settings.EnableOcr);
                    break;

                default:
                {
                    var win = WindowCapture.FindTacSimWindow(_settings.ProcessName, _settings.WindowTitleFilter);
                    anchorHwnd = win?.Handle;

                    var opts = new CaptureOptions(
                        ProcessName: _settings.ProcessName,
                        WindowTitleFilter: _settings.WindowTitleFilter,
                        EnableMemory: _settings.EnableMemory,
                        EnableOcr: _settings.EnableOcr,
                        Region: regionSnapshot);

                    shot = await CaptureOrchestrator.CaptureOnceAsync(store, opts);
                    break;
                }
            }

            var m = shot.Meta;

            string? clipWarning = null;
            bool copied = false;
            if (_settings.AutoCopyToClipboard)
            {
                copied = ClipboardHelper.TryCopyImageFile(shot.FilePath, out string? clipErr);
                if (!copied) clipWarning = $"Clipboard copy failed: {clipErr}";
            }

            if (_settings.PlaySound)
                SystemSounds.Asterisk.Play();

            string memInfo = resolved switch
            {
                ManualCaptureSource.W11Term => "w11term pipe",
                ManualCaptureSource.Edge => m.Diagnostics.MemoryAttached ? $"Svelte: {m.PanelFeedKeys.Count} panels" : "Edge window",
                _ => m.Diagnostics.MemoryAttached ? $"Mem: {m.PanelFeedKeys.Count} panels" : "OCR fallback"
            };
            string clipInfo = copied ? " · Copied" : string.Empty;
            string warning = string.Join(" ", new[] { shot.PictureWarning, store.LastWarning, clipWarning }.Where(w => w != null));

            if (_settings.ShowToast)
            {
                _toast.ShowToast(
                    $"#{m.Sequence:D3} {m.InferredTitle}",
                    warning.Length > 0 ? warning : $"{m.FileName} · {memInfo}{clipInfo} · {shot.TotalMs} ms",
                    isError: warning.Length > 0,
                    anchorWindowHandle: anchorHwnd);
            }

            RefreshSessionDropdown();
            if (store == _store)
                RebuildFilmstrip(preserveSelection: !_settings.FollowLatestShot, selectSequence: _settings.FollowLatestShot ? m.Sequence : null);
            SetStatus(
                $"Captured #{m.Sequence:D3} {m.FileName} ({m.Window.Width}×{m.Window.Height}, {memInfo}{clipInfo}, {shot.TotalMs} ms) {warning}".TrimEnd(),
                isError: warning.Length > 0);
        }
        catch (Exception ex)
        {
            if (_settings.PlaySound) SystemSounds.Hand.Play();
            if (_settings.ShowToast) _toast.ShowToast("TacSim Shot Failed", ex.Message, isError: true);
            SetStatus($"Capture failed: {ex.Message}", isError: true);
        }
        finally
        {
            _btnCapture.Enabled = true;
            if (_presses.Done() && !IsDisposed) TriggerCapture();
        }
    }

    private async void ToggleVideoRecording()
    {
        if (_startingVideo || _stoppingVideo) return;

        if (_activeRecorder == null)
            await StartVideoRecordingAsync();
        else
            await StopVideoRecordingAsync();
    }

    private async Task StartVideoRecordingAsync()
    {
        _startingVideo = true;
        _btnRecord.Enabled = false;
        _btnRecord.Text = "Starting...";
        _btnSelectRegion.Enabled = false;
        _btnClearRegion.Enabled = false;
        _btnUndo.Enabled = false;
        _btnCatalog.Enabled = false;
        _cmbSessions.Enabled = false;
        _btnNewSession.Enabled = false;

        try
        {
            _toast.HideImmediately();

            var opts = new VideoRecordOptions(
                ProcessName: _settings.ProcessName,
                WindowTitleFilter: _settings.WindowTitleFilter,
                EnableMemory: _settings.EnableMemory,
                EnableOcr: _settings.EnableOcr,
                Region: _activeRegion,
                TargetFps: _settings.VideoFps,
                Source: ActiveManualSource);

            var store = _store;
            var recorder = await Task.Run(() => VideoRecorder.Start(store, opts));
            if (IsDisposed)
            {
                recorder.Dispose();
                return;
            }

            _activeRecorder = recorder;
            UpdateRecordingBorderPosition();

            _btnRecord.Enabled = true;
            _btnRecord.BackColor = Color.FromArgb(185, 38, 48);
            _btnRecord.ForeColor = Color.White;
            _btnRecord.FlatAppearance.BorderColor = Color.FromArgb(242, 100, 100);
            _btnRecord.Text = "■ Stop  00:00";

            _recordingTimer.Start();

            if (_settings.PlaySound) SystemSounds.Asterisk.Play();
            string modeTxt = _activeRegion != null ? $"Region {_activeRecorder.Width}×{_activeRecorder.Height}" : $"Full Window {_activeRecorder.Width}×{_activeRecorder.Height}";
            SetStatus($"Recording MP4 ({modeTxt} @ {_settings.VideoFps} fps)...");
            if (_settings.ShowToast)
                _toast.ShowToast("● Recording Started", $"{modeTxt} · Press {_settings.RecordHotkey} or Stop to finish.", anchorWindowHandle: _activeRecorder.TargetWindow.Handle);
        }
        catch (Exception ex)
        {
            _activeRecorder?.Dispose();
            _activeRecorder = null;
            _recordingBorder.Hide();
            if (!IsDisposed)
            {
                _btnRecord.Enabled = true;
                _btnSelectRegion.Enabled = true;
                _btnClearRegion.Enabled = true;
                _btnUndo.Enabled = true;
                _btnCatalog.Enabled = true;
                _cmbSessions.Enabled = true;
                _btnNewSession.Enabled = true;
                UpdateCaptureModeButtons();
                if (_settings.PlaySound) SystemSounds.Hand.Play();
                SetStatus($"Video recording failed to start: {ex.Message}", isError: true);
                if (_settings.ShowToast) _toast.ShowToast("Video Record Failed", ex.Message, isError: true);
            }
        }
        finally
        {
            _startingVideo = false;
        }
    }

    private async Task StopVideoRecordingAsync()
    {
        if (_activeRecorder == null || _stoppingVideo) return;
        _stoppingVideo = true;
        _recordingTimer.Stop();
        _recordingBorder.Hide();
        _btnRecord.Enabled = false;
        _btnRecord.Text = "Saving MP4...";

        var recorder = _activeRecorder;
        _activeRecorder = null;
        var store = _store;

        try
        {
            var completed = await recorder.StopAndSaveAsync();
            var m = completed.Meta;
            double dur = m.Video?.DurationSeconds ?? 0;
            double fps = m.Video?.AverageFps ?? 0;

            if (_settings.PlaySound) SystemSounds.Asterisk.Play();
            if (_settings.ShowToast)
            {
                _toast.ShowToast(
                    $"#{m.Sequence:D3} Video Saved ({dur:0.0}s)",
                    $"{m.FileName} · {m.Window.Width}×{m.Window.Height} · {fps:0.0} fps",
                    anchorWindowHandle: recorder.TargetWindow.Handle);
            }

            RefreshSessionDropdown();
            if (store == _store)
                RebuildFilmstrip(preserveSelection: !_settings.FollowLatestShot, selectSequence: _settings.FollowLatestShot ? m.Sequence : null);

            SetStatus($"Saved video #{m.Sequence:D3} {m.FileName} ({dur:0.0}s, {m.Window.Width}×{m.Window.Height}, {fps:0.0} fps, {completed.Entry.FileSizeBytes / 1024} KB).");
        }
        catch (Exception ex)
        {
            if (_settings.PlaySound) SystemSounds.Hand.Play();
            if (_settings.ShowToast) _toast.ShowToast("Video Save Failed", ex.Message, isError: true);
            SetStatus($"Failed saving video: {ex.Message}", isError: true);
        }
        finally
        {
            recorder.Dispose();
            _stoppingVideo = false;
            _btnRecord.Enabled = true;
            _btnSelectRegion.Enabled = true;
            _btnClearRegion.Enabled = true;
            _btnUndo.Enabled = true;
            _btnCatalog.Enabled = true;
            _cmbSessions.Enabled = true;
            _btnNewSession.Enabled = true;
            UpdateCaptureModeButtons();
        }
    }

    private void OnRecordingTimerTick()
    {
        if (_activeRecorder == null || !_activeRecorder.IsRecording) return;
        var stats = _activeRecorder.GetLiveStats();
        _btnRecord.Text = $"■ Stop  {stats.Elapsed:mm\\:ss} ({stats.CurrentFps:0} fps)";
        UpdateRecordingBorderPosition();
    }

    private void UpdateRecordingBorderPosition()
    {
        if (_activeRecorder == null) return;
        try
        {
            var geom = WindowCapture.GetClientGeometry(_activeRecorder.TargetWindow);
            if (_activeRecorder.AppliedRegion != null)
            {
                var r = _activeRecorder.AppliedRegion.ResolveForClient(geom.ClientWidth, geom.ClientHeight, evenAlign: true);
                _recordingBorder.ShowAroundScreenRect(geom.ScreenX + r.X, geom.ScreenY + r.Y, r.Width, r.Height);
            }
            else
            {
                _recordingBorder.ShowAroundScreenRect(geom.ScreenX, geom.ScreenY, geom.ClientWidth, geom.ClientHeight);
            }
        }
        catch
        {
            _recordingBorder.Hide();
        }
    }

    private void TriggerUndo()
    {
        if (_activeRecorder != null)
        {
            SetStatus("Stop video recording before undoing.", isError: true);
            return;
        }
        if (_presses.Busy)
        {
            if (_settings.PlaySound) SystemSounds.Hand.Play();
            SetStatus("Still saving a shot. Nothing was undone; press again in a moment.", isError: true);
            return;
        }

        SessionShotEntry? removed = null;
        if (!_inspector.SaveUnsavedText() || !TryFiles("Undo", () => removed = _store.UndoLastShot())) return;
        if (removed == null)
        {
            SetStatus("No captures in current session to undo.", isError: true);
            return;
        }

        EvictThumbnail(removed);
        if (_settings.PlaySound) SystemSounds.Exclamation.Play();
        if (_settings.ShowToast)
            _toast.ShowToast($"Undid #{removed.Sequence:D3}", $"Moved to '{SessionStore.UndoneFolderName}': {removed.FileName}");

        RefreshSessionDropdown();
        RebuildFilmstrip(preserveSelection: false, selectLast: true);
        SetStatus($"Undid #{removed.Sequence:D3}: {removed.FileName} is now in '{_store.UndoneDirectory}'.");
    }

    private void DeleteSelectedShot(SessionShotEntry shot)
    {
        var confirm = MessageBox.Show(
            this,
            $"Take #{shot.Sequence:D3} ({shot.FileName}) out of the session? The file moves to the folder '{SessionStore.UndoneFolderName}'.",
            "Delete Capture",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (confirm != DialogResult.Yes) return;

        int prevIndex = _filmstrip.SelectedIndex;
        if (!_inspector.SaveUnsavedText() || !TryFiles("Delete", () => _store.DeleteShot(shot.Sequence))) return;
        EvictThumbnail(shot);
        _preview.SetScreenshot(null, null);
        RefreshSessionDropdown();
        RebuildFilmstrip(preserveSelection: false);
        if (_filmstrip.Items.Count > 0)
            SelectSingleFilmstripIndex(Math.Clamp(prevIndex, 0, _filmstrip.Items.Count - 1));
        SetStatus($"Deleted #{shot.Sequence:D3}: {shot.FileName} is now in '{_store.UndoneDirectory}'.");
    }

    private bool SaveAnnotation(string mediaPath, int sequence, string newTitle, string? designNote)
    {
        try
        {
            if (!_store.UpdateShotAnnotation(mediaPath, newTitle, designNote, out bool savedInFile))
            {
                SetStatus($"Note not saved: #{sequence:D3} is not in the open session.", isError: true);
                return false;
            }

            string fileName = Path.GetFileName(mediaPath);
            var saved = _store.Manifest.Shots.First(s => s.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase));
            foreach (var shown in _filteredShots.Where(s => s.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase)))
            {
                shown.InferredTitle = saved.InferredTitle;
                shown.DesignNote = saved.DesignNote;
                shown.FileSizeBytes = saved.FileSizeBytes;
            }
            _filmstrip.Invalidate();

            if (savedInFile)
                SetStatus($"Saved title & design note for #{sequence:D3}.");
            else
                SetStatus($"Saved title & design note for #{sequence:D3} in manifest.json only: metadata file missing.", isError: true);
            return true;
        }
        catch (Exception ex)
        {
            SetStatus($"Failed saving annotation: {ex.Message}", isError: true);
            return false;
        }
    }

    private bool TryFiles(string what, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus($"{what} failed: {ex.Message}", isError: true);
            return false;
        }
    }

    private bool SaveSettings() => TryFiles("Saving the options", () => _saved.Save(_rootDirectory));

    private void OnSecondStart()
    {
        try { BeginInvoke(RestoreWindow); }
        catch (InvalidOperationException) { }
    }

    private void OpenSettingsDialog()
    {
        if (_activeRecorder != null)
        {
            SetStatus("Stop video recording before changing options.", isError: true);
            return;
        }

        UnregisterAllHotkeys();
        try
        {
            using var dlg = new SettingsDialog(_settings, _rootDirectory);
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                bool rootChanged = !string.Equals(_rootDirectory, dlg.ResultRootDirectory, StringComparison.OrdinalIgnoreCase);
                _saved = AppSettings.WithDialogChanges(_saved, _settings, dlg.ResultSettings);
                _settings = dlg.ResultSettings;
                _chkFollowLatest.Checked = _settings.FollowLatestShot;
                _chkAutoCopy.Checked = _settings.AutoCopyToClipboard;

                bool rootIsRight = !rootChanged || ChangeRoot(dlg.ResultRootDirectory);
                _settings.LastSessionFolder = _saved.LastSessionFolder = CurrentSessionFolderName();
                RefreshArmedWatchers(restartAutoSnap: true, restartReplay: true);
                if (SaveSettings() && rootIsRight)
                    SetStatus("Options & hotkeys saved and applied.");
            }
        }
        finally
        {
            RegisterConfiguredHotkeys();
        }
    }

    private bool ChangeRoot(string newRoot)
    {
        var instance = RootInstance.TryTake(newRoot);
        if (instance == null)
        {
            SetStatus($"Another tacsim-shot is open on '{newRoot}'. The root folder stays as it was.", isError: true);
            return false;
        }

        SessionManager? manager = null;
        SessionStore? store = null;
        if (!TryFiles("Changing the root folder", () =>
            {
                manager = new SessionManager(newRoot);
                store = manager.OpenInitialSession(null);
                ShotsRoot.Remember(_rootSettingsPath, newRoot);
            }))
        {
            instance.Dispose();
            return false;
        }

        _inspector.SaveUnsavedText();
        _instance.Dispose();
        _instance = instance;
        _instance.OnSecondStart(OnSecondStart);
        _rootDirectory = newRoot;
        _sessionManager = manager!;
        SwitchToStore(store!);
        return true;
    }

    private void CreateNewSessionFlow()
    {
        using var dlg = new NewSessionDialog(isEdit: false);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        SessionStore? newStore = null;
        if (!TryFiles("Creating the session", () => newStore = _sessionManager.CreateSession(dlg.SessionName, dlg.SessionDescription))) return;
        SwitchToStore(newStore!);
        SetStatus($"Created and switched to session '{newStore!.Manifest.SessionName}'.");
    }

    private void EditCurrentSessionFlow()
    {
        using var dlg = new NewSessionDialog(
            isEdit: true,
            initialName: _store.Manifest.SessionName,
            initialDescription: _store.Manifest.Description);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (!TryFiles("Changing the session", () => _store.UpdateSessionDetails(dlg.SessionName, dlg.SessionDescription))) return;
        RefreshSessionDropdown();
        UpdateStatusBar();
        SetStatus($"Updated session '{_store.Manifest.SessionName}'.");
    }

    private void OnSessionComboChanged()
    {
        if (_suppressSessionComboEvent) return;
        if (_cmbSessions.SelectedItem is not SessionComboItem item) return;
        if (string.Equals(item.Summary.FullPath, _store.OutputDirectory, StringComparison.OrdinalIgnoreCase))
            return;

        SessionStore? store = null;
        if (!TryFiles("Opening the session", () => store = new SessionStore(item.Summary.FullPath)))
        {
            RefreshSessionDropdown();
            return;
        }
        SwitchToStore(store!);
        SetStatus($"Switched to session '{_store.Manifest.SessionName}' ({_store.Manifest.Shots.Count} items). {_store.Notice}".TrimEnd());
    }

    private void SwitchToStore(SessionStore newStore)
    {
        _inspector.SaveUnsavedText();
        string oldDir = _store.OutputDirectory;
        if (_liveGhostOverlay != null && !_liveGhostOverlay.IsDisposed)
        {
            string oldMockupsRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(oldDir, MockupStore.MockupsFolderName)))
                + Path.DirectorySeparatorChar;
            string activePath = Path.GetFullPath(_liveGhostOverlay.MockupPath);
            if (activePath.StartsWith(oldMockupsRoot, StringComparison.OrdinalIgnoreCase))
                CloseLiveGhostOverlay();
        }

        _store = newStore;
        _auditFlaggedSequences.Clear();
        ClearThumbnailCache();
        _preview.SetScreenshot(null, null);
        LoadAttachedMockupForShot(null);
        _inspector.ClearSelection();

        _settings.LastSessionFolder = _saved.LastSessionFolder = CurrentSessionFolderName();
        SaveSettings();

        RefreshSessionDropdown();
        RebuildFilmstrip(preserveSelection: false, selectLast: true);
        UpdateStatusBar();
    }

    private string CurrentSessionFolderName()
    {
        if (string.Equals(_store.OutputDirectory, _rootDirectory, StringComparison.OrdinalIgnoreCase))
            return ".";
        return Path.GetFileName(_store.OutputDirectory);
    }

    private void RefreshSessionDropdown()
    {
        _suppressSessionComboEvent = true;
        try
        {
            var sessions = _sessionManager.ListSessions();
            _cmbSessions.BeginUpdate();
            _cmbSessions.Items.Clear();

            int activeIdx = -1;
            for (int i = 0; i < sessions.Count; i++)
            {
                var item = new SessionComboItem(sessions[i]);
                _cmbSessions.Items.Add(item);
                if (string.Equals(sessions[i].FullPath, _store.OutputDirectory, StringComparison.OrdinalIgnoreCase))
                    activeIdx = i;
            }

            if (activeIdx < 0)
            {
                var fallback = new SessionSummary(
                    CurrentSessionFolderName(),
                    _store.Manifest.SessionName,
                    _store.OutputDirectory,
                    _store.Manifest.Description,
                    _store.Manifest.Shots.Count,
                    _store.Manifest.UpdatedAtUtc,
                    CurrentSessionFolderName() == ".");
                _cmbSessions.Items.Insert(0, new SessionComboItem(fallback));
                activeIdx = 0;
            }

            _cmbSessions.SelectedIndex = activeIdx;
            int maxDropW = _cmbSessions.Width;
            foreach (var obj in _cmbSessions.Items)
            {
                int itemW = TextRenderer.MeasureText(obj?.ToString() ?? string.Empty, _cmbSessions.Font).Width + S(28);
                if (itemW > maxDropW) maxDropW = itemW;
            }
            _cmbSessions.DropDownWidth = Math.Min(maxDropW, S(520));
            _cmbSessions.EndUpdate();
        }
        finally
        {
            _suppressSessionComboEvent = false;
        }
    }

    private void RebuildFilmstrip(bool preserveSelection, int? selectSequence = null, bool selectLast = false)
    {
        int? prevSeq = preserveSelection && _filmstrip.SelectedItem is SessionShotEntry cur ? cur.Sequence : null;
        int? targetSeq = selectSequence ?? prevSeq;

        string q = _txtFilter.Text.Trim();
        _filteredShots.Clear();

        string? triageFilter = _cmbTriageFilter.SelectedIndex > 0 ? _cmbTriageFilter.SelectedItem?.ToString() : null;
        foreach (var shot in _store.Manifest.Shots)
        {
            if (_chkIssuesOnly.Checked && shot.WarningCount == 0 && !_auditFlaggedSequences.Contains(shot.Sequence))
                continue;
            if (triageFilter != null && !string.Equals(shot.TriageStatus, triageFilter, StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.IsNullOrEmpty(q) || MatchesFilter(shot, q))
                _filteredShots.Add(shot);
        }

        _filmstrip.BeginUpdate();
        _filmstrip.Items.Clear();
        foreach (var s in _filteredShots)
            _filmstrip.Items.Add(s);
        _filmstrip.EndUpdate();

        int totalCount = _store.Manifest.Shots.Count;
        _lblShotCount.Text = _filteredShots.Count == totalCount
            ? $"{totalCount} {(totalCount == 1 ? "item" : "items")}"
            : $"{_filteredShots.Count} / {totalCount}";

        if (_filmstrip.Items.Count == 0)
        {
            _preview.SetScreenshot(null, null);
            LoadAttachedMockupForShot(null);
            _inspector.ClearSelection();
            UpdateNavControls();
            return;
        }

        int newIdx = -1;
        if (targetSeq.HasValue)
            newIdx = _filteredShots.FindIndex(s => s.Sequence == targetSeq.Value);
        if (newIdx < 0 && selectLast)
            newIdx = _filmstrip.Items.Count - 1;
        if (newIdx < 0)
            newIdx = 0;

        _filmstrip.SelectedIndex = newIdx;
        _filmstrip.TopIndex = Math.Max(0, Math.Min(newIdx, _filmstrip.Items.Count - 1));
        OnFilmstripSelectionChanged();
    }

    private static bool MatchesFilter(SessionShotEntry s, string query)
    {
        return s.FileName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || s.InferredTitle.Contains(query, StringComparison.OrdinalIgnoreCase)
            || s.Location.Contains(query, StringComparison.OrdinalIgnoreCase)
            || s.MediaKind.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (s.RoomId?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
            || (s.Stage?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
            || (s.DesignNote?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
            || s.OpenModals.Any(m => m.Contains(query, StringComparison.OrdinalIgnoreCase))
            || s.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private void OnFilmstripSelectionChanged()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry shot)
        {
            _preview.SetScreenshot(null, null);
            LoadAttachedMockupForShot(null);
            _inspector.ClearSelection();
            UpdateNavControls();
            return;
        }

        string mediaPath = Path.Combine(_store.OutputDirectory, shot.FileName);
        bool keepLiveMarkup = !shot.IsVideo
            && _inspector.HasUnsavedMarkupEdit
            && string.Equals(_inspector.CurrentMediaPath, mediaPath, StringComparison.OrdinalIgnoreCase);
        var prevAnnotations = keepLiveMarkup ? _preview.CurrentAnnotations : null;
        string? prevSelAnnId = keepLiveMarkup ? _preview.SelectedAnnotationId : null;
        var vision = _inspector.LoadScreenshot(mediaPath, shot);

        if (shot.IsVideo)
        {
            string? posterPath = ResolvePosterPath(shot);
            Image? poster = posterPath != null ? LoadBitmapUnlocked(posterPath) : null;
            _preview.SetVideoPreview(poster, shot.DurationSeconds, shot.FrameCount, shot.AverageFps, vision);
            LoadAttachedMockupForShot(null);
            _btnEditVideo.Visible = true;
        }
        else
        {
            Image? img = LoadBitmapUnlocked(mediaPath);
            var annotations = prevAnnotations ?? SessionStore.ReadCanvasAnnotations(mediaPath);
            _preview.SetScreenshot(img, vision, annotations);
            _btnEditVideo.Visible = false;
            if (prevSelAnnId != null) _preview.SelectAnnotation(prevSelAnnId);
            LoadAttachedMockupForShot(shot);
        }
        UpdateNavControls();
    }

    private void LoadAttachedMockupForShot(SessionShotEntry? shot)
    {
        if (shot == null || shot.IsVideo)
        {
            _preview.SetTargetMockup(null);
            _cmbMockupMode.Visible = false;
            _trackMockupOpacity.Visible = false;
            _lblMockupOpacity.Visible = false;
            return;
        }

        string? mockupPath = MockupStore.TryGetMockupPath(_store.OutputDirectory, shot);
        if (mockupPath != null && File.Exists(mockupPath))
        {
            _preview.SetTargetMockup(LoadBitmapUnlocked(mockupPath));
            _preview.MockupOpacity = _trackMockupOpacity.Value / 100f;
            _preview.MockupMode = (MockupOverlayMode)Math.Clamp(_cmbMockupMode.SelectedIndex, 0, 3);
            _cmbMockupMode.Visible = true;
            _trackMockupOpacity.Visible = true;
            _lblMockupOpacity.Visible = true;
        }
        else
        {
            _preview.SetTargetMockup(null);
            _cmbMockupMode.Visible = false;
            _trackMockupOpacity.Visible = false;
            _lblMockupOpacity.Visible = false;
        }
    }

    private void AttachMockupToSelectedShot()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry shot || shot.IsVideo) return;
        using var ofd = new OpenFileDialog
        {
            Title = $"Attach Target Mockup PNG for '{MockupStore.GetScreenKey(shot)}'",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var att = MockupStore.AttachMockup(_store, shot, ofd.FileName);
            _cmbMockupMode.SelectedIndex = 1; // Onion-Skin
            LoadAttachedMockupForShot(shot);
            SetStatus($"Attached target mockup '{att.SourceLabel}' to '{att.ScreenKey}' (Onion-Skin / Swipe / Diff enabled).");
        }
        catch (Exception ex)
        {
            SetStatus($"Failed attaching mockup: {ex.Message}", isError: true);
        }
    }

    private void RemoveMockupFromSelectedShot()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry shot || shot.IsVideo) return;
        if (MockupStore.RemoveMockup(_store, shot))
        {
            LoadAttachedMockupForShot(shot);
            SetStatus($"Removed attached mockup for '{MockupStore.GetScreenKey(shot)}'.");
        }
        else
        {
            SetStatus("No mockup is attached to the selected screen.");
        }
    }

    private void OpenMockupTrackDialog()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry shot || shot.IsVideo) return;
        using var dlg = new MockupTrackDialog(_sessionManager, _store, shot);
        string? launchPath = null;
        dlg.LaunchGhostRequested += p =>
        {
            launchPath = p;
            dlg.Close();
        };
        dlg.MockupChanged += () => LoadAttachedMockupForShot(shot);
        dlg.ShowDialog(this);
        if (!string.IsNullOrWhiteSpace(launchPath))
            StartLiveGhostOverlay(launchPath);
    }

    private void LaunchLiveGhostForSelectedShot()
    {
        if (_filmstrip.SelectedItem is SessionShotEntry shot && !shot.IsVideo)
        {
            string? attached = MockupStore.TryGetMockupPath(_store.OutputDirectory, shot);
            if (attached != null)
            {
                StartLiveGhostOverlay(attached);
                return;
            }
        }
        ToggleLiveGhostOverlay();
    }

    private void CloseLiveGhostOverlay()
    {
        var old = _liveGhostOverlay;
        _liveGhostOverlay = null;
        if (old != null && !old.IsDisposed)
        {
            try { old.Close(); } catch { }
            if (!old.IsDisposed)
                try { old.Dispose(); } catch { }
        }
        if (!IsDisposed)
            _btnLiveGhost.Text = "👻 Ghost";
    }

    private void ToggleLiveGhostOverlay()
    {
        if (_liveGhostOverlay != null && !_liveGhostOverlay.IsDisposed)
        {
            CloseLiveGhostOverlay();
            SetStatus("Closed live click-through ghost overlay.");
            return;
        }

        string? initialPath = null;
        if (_filmstrip.SelectedItem is SessionShotEntry shot && !shot.IsVideo)
            initialPath = MockupStore.TryGetMockupPath(_store.OutputDirectory, shot);

        if (initialPath == null)
        {
            using var ofd = new OpenFileDialog
            {
                Title = "Select Target Mockup Image for Live Click-Through Ghost Overlay",
                Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
            };
            if (ofd.ShowDialog(this) != DialogResult.OK) return;
            initialPath = ofd.FileName;
        }

        StartLiveGhostOverlay(initialPath);
    }

    private void StartLiveGhostOverlay(string mockupPath)
    {
        CloseLiveGhostOverlay();

        LiveGhostOverlayForm? overlay = null;
        try
        {
            overlay = new LiveGhostOverlayForm(
                mockupPath,
                ActiveManualSource,
                _settings.ProcessName,
                _settings.WindowTitleFilter,
                initialOpacity: _trackMockupOpacity.Value / 100.0);
            overlay.OverlayClosed += () =>
            {
                if (ReferenceEquals(_liveGhostOverlay, overlay))
                    _liveGhostOverlay = null;
                if (!IsDisposed && !Disposing)
                    _btnLiveGhost.Text = "👻 Ghost";
            };
            _liveGhostOverlay = overlay;
            overlay.StartTracking();
            _btnLiveGhost.Text = "👻 Ghost ON";
            SetStatus($"Live click-through ghost overlay active ({Path.GetFileName(mockupPath)}) over {ActiveManualSource}.");
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_liveGhostOverlay, overlay))
                _liveGhostOverlay = null;
            try { overlay?.Dispose(); } catch { }
            if (!IsDisposed && !Disposing)
                _btnLiveGhost.Text = "👻 Ghost";
            SetStatus($"Could not start live ghost overlay: {ex.Message}", isError: true);
        }
    }

    private void JumpToShotClearingFiltersIfHidden(int sequence)
    {
        if (!_filteredShots.Any(s => s.Sequence == sequence))
        {
            _suppressFilterEvents = true;
            try
            {
                if (!string.IsNullOrEmpty(_txtFilter.Text)) _txtFilter.Clear();
                if (_cmbTriageFilter.SelectedIndex > 0) _cmbTriageFilter.SelectedIndex = 0;
                if (_chkIssuesOnly.Checked) _chkIssuesOnly.Checked = false;
            }
            finally
            {
                _suppressFilterEvents = false;
            }
        }
        RebuildFilmstrip(preserveSelection: false, selectSequence: sequence);
    }

    private string? ResolvePosterPath(SessionShotEntry shot)
    {
        if (!string.IsNullOrEmpty(shot.PosterFileName) && SessionStore.TryNormalizeSafePosterPath(shot.PosterFileName, out string norm))
        {
            string p = Path.Combine(_store.OutputDirectory, norm.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(p)) return p;
        }
        string fallback = Path.Combine(_store.PostersDirectory, Path.GetFileNameWithoutExtension(shot.FileName) + ".png");
        return File.Exists(fallback) ? fallback : null;
    }

    private void SelectSingleFilmstripIndex(int idx)
    {
        if (idx < 0 || idx >= _filmstrip.Items.Count) return;
        _filmstrip.ClearSelected();
        _filmstrip.SelectedIndex = idx;
    }

    private void StepSelection(int delta)
    {
        if (_filmstrip.Items.Count == 0) return;
        int cur = _filmstrip.SelectedIndex;
        int idx = Math.Clamp((cur < 0 ? 0 : cur) + delta, 0, _filmstrip.Items.Count - 1);
        SelectSingleFilmstripIndex(idx);
    }

    private void UpdateNavControls()
    {
        int total = _filmstrip.Items.Count;
        int idx = _filmstrip.SelectedIndex;
        _btnPrev.Enabled = idx > 0;
        _btnNext.Enabled = idx >= 0 && idx < total - 1;
        _btnOpenExternal.Enabled = idx >= 0;

        if (idx >= 0 && _filmstrip.SelectedItem is SessionShotEntry s)
        {
            _btnOpenExternal.Text = s.IsVideo ? "▶ Play Video" : "Open PNG";
            string extra = s.IsVideo && s.DurationSeconds.HasValue
                ? $"Video {s.DurationSeconds.Value:0.0}s, {s.Width}×{s.Height}, {s.FileSizeBytes / 1024} KB"
                : $"{s.Width}×{s.Height}, {s.FileSizeBytes / 1024} KB";
            _lblNavStatus.Text = $"Item {idx + 1} of {total}  ·  #{s.Sequence:D3} {s.InferredTitle}  ({extra})";
        }
        else
        {
            _btnOpenExternal.Text = "Open PNG";
            _lblNavStatus.Text = "No captures in session";
        }
    }

    private void OnFilmstripMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            int idx = _filmstrip.IndexFromPoint(e.Location);
            if (idx >= 0 && idx < _filmstrip.Items.Count && !_filmstrip.SelectedIndices.Contains(idx))
            {
                _filmstrip.ClearSelected();
                _filmstrip.SelectedIndex = idx;
            }
        }
    }

    private void SetActiveCanvasTool(CanvasToolMode mode)
    {
        _preview.ToolMode = mode;
        foreach (var kv in _canvasToolButtons)
        {
            bool active = kv.Key == mode;
            kv.Value.BackColor = active ? DarkTheme.Accent : DarkTheme.SurfaceElevated;
            kv.Value.ForeColor = active ? Color.FromArgb(8, 14, 24) : DarkTheme.Text;
            kv.Value.FlatAppearance.BorderColor = active ? DarkTheme.Accent : DarkTheme.Border;
        }
        if (mode == CanvasToolMode.Eyedropper)
        {
            _lblCaliperReadout.ForeColor = DarkTheme.Accent;
            _lblCaliperReadout.Text = "Click FG then BG pixel for WCAG ratio";
        }
        else if (mode == CanvasToolMode.Ruler)
        {
            _lblCaliperReadout.ForeColor = DarkTheme.Warning;
            _lblCaliperReadout.Text = "Drag across image to measure px";
        }
        else if (mode == CanvasToolMode.Pan)
        {
            _lblCaliperReadout.Text = string.Empty;
        }
    }

    private void OnPreviewAnnotationsChanged(AnnotationsChunk annotations) =>
        SaveCanvasAnnotationsAndSync(annotations, _preview.SelectedAnnotationId);

    private void OnInspectorAnnotationsEdited(AnnotationsChunk annotations)
    {
        string? selId = _inspector.SelectedCanvasAnnotationId;
        _preview.UpdateAnnotations(annotations, selId);
        SaveCanvasAnnotationsAndSync(annotations, selId);
    }

    private void SaveCanvasAnnotationsAndSync(AnnotationsChunk annotations, string? selectedId)
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry shot || shot.IsVideo) return;
        string path = Path.Combine(_store.OutputDirectory, shot.FileName);
        bool saved = false;
        string? errMsg = null;
        try
        {
            saved = _store.SaveCanvasAnnotations(path, annotations);
            if (!saved) errMsg = $"Could not locate '{shot.FileName}' on disk.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            errMsg = ex.Message;
        }

        if (!saved)
        {
            var persisted = SessionStore.ReadCanvasAnnotations(path);
            _preview.UpdateAnnotations(persisted, selectedId);
            _inspector.SetCanvasAnnotations(persisted, selectedId);
            SetStatus($"Saving markup failed: {errMsg}", isError: true);
            return;
        }

        var updatedEntry = _store.Manifest.Shots.FirstOrDefault(s =>
            string.Equals(s.FileName, shot.FileName, StringComparison.OrdinalIgnoreCase));
        if (updatedEntry != null)
        {
            shot.FileSizeBytes = updatedEntry.FileSizeBytes;
            shot.AnnotationCount = updatedEntry.AnnotationCount;
            shot.ChunksPresent = new List<string>(updatedEntry.ChunksPresent);
        }

        _preview.UpdateAnnotations(annotations, selectedId);
        _inspector.SetCanvasAnnotations(annotations, selectedId);
        _inspector.RefreshRawChunksForAnnotations(annotations);
        UpdateNavControls();
        _filmstrip.Invalidate();
        SetStatus($"Saved {annotations.Items.Count} non-destructive annotation(s) into {shot.FileName} (tacsim.annotations).");
    }

    private void CopyAnnotatedToClipboard()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry shot || shot.IsVideo) return;
        using var baked = _preview.BakeAnnotatedCopy();
        if (baked == null) return;
        if (ClipboardHelper.TryCopyBitmapAndPng(baked, null, out string? err))
            SetStatus($"Copied annotated #{shot.Sequence:D3} ({_preview.CurrentAnnotations.Items.Count} markup item(s)) to clipboard.");
        else
            SetStatus($"Clipboard copy failed: {err}", isError: true);
    }

    private void ExportAnnotatedPng()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry shot || shot.IsVideo) return;
        using var baked = _preview.BakeAnnotatedCopy();
        if (baked == null) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Export Annotated PNG (raw shot stays untouched)",
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"{Path.GetFileNameWithoutExtension(shot.FileName)}_annotated.png"
        };
        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            baked.Save(sfd.FileName, System.Drawing.Imaging.ImageFormat.Png);
            SetStatus($"Exported annotated PNG to {Path.GetFileName(sfd.FileName)}.");
        }
    }

    private List<SessionShotEntry> GetSelectedShots()
    {
        var list = new List<SessionShotEntry>();
        foreach (var item in _filmstrip.SelectedItems)
        {
            if (item is SessionShotEntry s) list.Add(s);
        }
        return list;
    }

    private void SetTriageOnSelectedShots(string status)
    {
        var selected = GetSelectedShots();
        if (selected.Count == 0) return;
        int updated = 0;
        if (TryFiles("Updating triage status", () =>
            updated = _store.UpdateShotsTriageAndTags(selected.Select(s => s.Sequence), status, setTriageStatus: true)))
        {
            RebuildFilmstrip(preserveSelection: true);
            SetStatus($"Set triage status '{status}' on {updated} shot(s) (saved into PNG tacsim.meta).");
        }
    }

    private void MoveSelectedShotOrder(int delta)
    {
        if (_activeRecorder != null || _startingVideo || _stoppingVideo || _presses.Busy)
        {
            SetStatus("Stop recording or in-flight capture before reordering shots.", isError: true);
            return;
        }
        if (_filmstrip.SelectedItem is not SessionShotEntry shot) return;
        if (!_inspector.SaveUnsavedText()) return;

        var ordered = _store.Manifest.Shots.OrderBy(s => s.Sequence).Select(s => s.Sequence).ToList();
        int idx = ordered.IndexOf(shot.Sequence);
        int next = idx + delta;
        if (idx < 0 || next < 0 || next >= ordered.Count) return;

        (ordered[idx], ordered[next]) = (ordered[next], ordered[idx]);
        if (TryFiles("Reordering shots", () => _store.ReorderShots(ordered)))
        {
            _auditFlaggedSequences.Clear();
            ClearThumbnailCache();
            RebuildFilmstrip(preserveSelection: false, selectSequence: next + 1);
            SetStatus($"Moved shot to sequence #{next + 1:D3}.");
        }
    }

    private void DeleteSelectedShots()
    {
        var selected = GetSelectedShots();
        if (selected.Count == 0) return;
        if (selected.Count == 1)
        {
            DeleteSelectedShot(selected[0]);
            return;
        }
        if (MessageBox.Show(this, $"Move {selected.Count} selected items to the 'undone' folder?",
            "Delete Selected Items", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        if (!_inspector.SaveUnsavedText()) return;
        int count = 0;
        foreach (var shot in selected.OrderByDescending(s => s.Sequence))
        {
            if (TryFiles("Delete", () => _store.DeleteShot(shot.Sequence)))
            {
                EvictThumbnail(shot);
                count++;
            }
        }
        RefreshSessionDropdown();
        RebuildFilmstrip(preserveSelection: false);
        SetStatus($"Deleted {count} selected item(s) to '{_store.UndoneDirectory}'.");
    }

    private void TransferSelectedShots(bool move)
    {
        if (_activeRecorder != null || _startingVideo || _stoppingVideo || _presses.Busy)
        {
            SetStatus("Stop recording or in-flight capture before transferring shots.", isError: true);
            return;
        }
        var selected = GetSelectedShots();
        if (selected.Count == 0) return;
        if (!_inspector.SaveUnsavedText()) return;

        var others = _sessionManager.ListSessions()
            .Where(s => !string.Equals(s.FullPath, _store.OutputDirectory, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (others.Count == 0)
        {
            SetStatus("Create another session first before copying or moving shots.", isError: true);
            return;
        }

        using var picker = new Form
        {
            Text = move ? "Move Selected Shots to Session" : "Copy Selected Shots to Session",
            Size = new Size(420, 165),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            BackColor = DarkTheme.Bg,
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.UiFont
        };
        picker.HandleCreated += (_, _) => DarkTheme.EnableDarkTitleBar(picker);
        var cmb = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Left = 16,
            Top = 20,
            Width = 370
        };
        foreach (var o in others) cmb.Items.Add(new SessionComboItem(o));
        cmb.SelectedIndex = 0;
        var btnOk = DarkTheme.MakeButton(move ? "Move" : "Copy", primary: true);
        btnOk.Left = 296;
        btnOk.Top = 68;
        btnOk.DialogResult = DialogResult.OK;
        var btnCancel = DarkTheme.MakeButton("Cancel");
        btnCancel.Left = 206;
        btnCancel.Top = 68;
        btnCancel.DialogResult = DialogResult.Cancel;
        picker.Controls.AddRange([cmb, btnCancel, btnOk]);
        picker.AcceptButton = btnOk;

        if (picker.ShowDialog(this) != DialogResult.OK || cmb.SelectedItem is not SessionComboItem chosen) return;

        int moved = 0;
        bool ok = false;
        try
        {
            ok = TryFiles(move ? "Moving shots" : "Copying shots", () =>
            {
                var targetStore = _sessionManager.OpenSession(chosen.Summary.FolderName);
                moved = _store.CopyOrMoveShotsToSession(selected.Select(s => s.Sequence), targetStore, move);
            });
        }
        finally
        {
            RefreshSessionDropdown();
            if (move)
            {
                foreach (var s in selected) EvictThumbnail(s);
                RebuildFilmstrip(preserveSelection: false);
            }
        }
        if (ok)
            SetStatus($"{(move ? "Moved" : "Copied")} {moved} shot(s) to '{chosen.Summary.DisplayName}'.");
    }

    private void CopySelectedAsGitHubMarkdown()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry shot) return;
        string path = Path.Combine(_store.OutputDirectory, shot.FileName);
        string md = DesignPackExporter.FormatGitHubIssueMarkdown(shot, path);
        Clipboard.SetText(md);
        SetStatus($"Copied GitHub Issue / PR Markdown block for #{shot.Sequence:D3} to clipboard.");
    }

    private void OpenVideoEditorForSelected()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry shot || !shot.IsVideo) return;
        using var dlg = new VideoEditorDialog(_store, shot, _settings.EnableOcr);
        dlg.ShowDialog(this);
        if (dlg.SessionModified)
        {
            RefreshSessionDropdown();
            RebuildFilmstrip(preserveSelection: false, selectSequence: dlg.LastCreatedSequence);
            SetStatus($"Updated session from video editor (item #{dlg.LastCreatedSequence:D3}).");
        }
    }

    private void RefreshArmedWatchers(bool restartAutoSnap, bool restartReplay)
    {
        if (restartAutoSnap && _autoSnapWatcher != null)
        {
            _autoSnapWatcher.Dispose();
            _autoSnapWatcher = null;
            ArmAutoSnapWatcher();
        }

        if (restartReplay)
        {
            _btnSaveReplay.Text = $"💾 Save {_settings.ReplayBufferSeconds}s";
            if (_replayRecorder != null)
            {
                _replayRecorder.Dispose();
                _replayRecorder = null;
                ArmReplayRecorder();
            }
        }
    }

    private void ArmAutoSnapWatcher()
    {
        var policy = new StateTransitionPolicy(DebounceMs: Math.Clamp(_settings.AutoSnapDebounceMs, 200, 3000));
        _autoSnapWatcher = new StateTransitionWatcher(
            () => WindowCapture.ParseManualCaptureSource(_settings.ManualCaptureSource),
            _settings.ProcessName,
            _settings.WindowTitleFilter,
            policy);
        _autoSnapWatcher.TransitionDetected += reason =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(() =>
                {
                    if (IsDisposed || _autoSnapWatcher == null) return;
                    _btnAutoSnap.Text = $"⚡ Auto ({_autoSnapWatcher.AutoCapturedCount})";
                    SetStatus($"Auto-Snap triggered: {reason}");
                    TriggerCapture();
                });
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        };

        _btnAutoSnap.Text = "⚡ Auto (ON)";
        _btnAutoSnap.BackColor = Color.FromArgb(24, 72, 56);
        _btnAutoSnap.ForeColor = DarkTheme.Success;
        _btnAutoSnap.FlatAppearance.BorderColor = DarkTheme.Success;
    }

    private void ArmReplayRecorder()
    {
        var opts = new VideoRecordOptions(
            ProcessName: _settings.ProcessName,
            WindowTitleFilter: _settings.WindowTitleFilter,
            EnableMemory: _settings.EnableMemory,
            EnableOcr: _settings.EnableOcr,
            Region: _activeRegion,
            TargetFps: 15,
            Source: WindowCapture.ParseManualCaptureSource(_settings.ManualCaptureSource));

        _replayRecorder = new InstantReplayRecorder(opts, _settings.ReplayBufferSeconds, replayFps: 15);
        _btnReplayToggle.Text = $"↺ Replay ({_settings.ReplayBufferSeconds}s)";
        _btnReplayToggle.BackColor = Color.FromArgb(30, 56, 86);
        _btnReplayToggle.ForeColor = DarkTheme.Accent;
        _btnReplayToggle.FlatAppearance.BorderColor = DarkTheme.Accent;
        _btnSaveReplay.Text = $"💾 Save {_settings.ReplayBufferSeconds}s";
        _btnSaveReplay.Visible = true;
    }

    private void ToggleAutoSnap()
    {
        if (_autoSnapWatcher != null)
        {
            _autoSnapWatcher.Dispose();
            _autoSnapWatcher = null;
            _btnAutoSnap.Text = "⚡ Auto-Snap";
            _btnAutoSnap.BackColor = DarkTheme.SurfaceElevated;
            _btnAutoSnap.ForeColor = DarkTheme.Text;
            _btnAutoSnap.FlatAppearance.BorderColor = DarkTheme.Border;
            SetStatus("Hands-free Auto-Snap paused.");
            return;
        }

        ArmAutoSnapWatcher();
        SetStatus("Hands-free Auto-Snap armed — captures automatically on room, modal, or tab transitions.");
    }

    private void ToggleReplayBuffer()
    {
        if (_replayRecorder != null)
        {
            _replayRecorder.Dispose();
            _replayRecorder = null;
            _btnReplayToggle.Text = "↺ Replay";
            _btnReplayToggle.BackColor = DarkTheme.SurfaceElevated;
            _btnReplayToggle.ForeColor = DarkTheme.Text;
            _btnReplayToggle.FlatAppearance.BorderColor = DarkTheme.Border;
            _btnSaveReplay.Visible = false;
            SetStatus("Rolling Instant-Replay buffer stopped.");
            return;
        }

        ArmReplayRecorder();
        string hk = _activeReplayHotkey?.CanonicalName ?? _settings.ReplayHotkey;
        SetStatus($"Rolling {_settings.ReplayBufferSeconds}s Instant-Replay buffer armed. Press [{hk}] or click Save to dump last {_settings.ReplayBufferSeconds}s.");
    }

    private async void TriggerSaveInstantReplay()
    {
        if (_replayRecorder == null)
        {
            SetStatus("Arm '↺ Replay' first to buffer rolling video frames.", isError: true);
            return;
        }
        if (_savingReplay) return;
        _savingReplay = true;
        _btnSaveReplay.Enabled = false;
        SetStatus($"Encoding last {_settings.ReplayBufferSeconds}s Instant Replay to MP4...");

        try
        {
            var recorder = _replayRecorder;
            var store = _store;
            var task = Task.Run(() => recorder.SaveReplayToSession(store));
            _savingReplayTask = task;
            var completed = await task;
            if (IsDisposed) return;

            RefreshSessionDropdown();
            if (store == _store)
            {
                RebuildFilmstrip(
                    preserveSelection: !_settings.FollowLatestShot,
                    selectSequence: _settings.FollowLatestShot ? completed.Entry.Sequence : null);
            }
            SetStatus($"Saved Instant Replay #{completed.Entry.Sequence:D3} ({completed.Entry.DurationSeconds:0.0}s, {completed.Entry.FrameCount} frames) in {completed.FinalizeMs}ms.");
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                SetStatus($"Instant Replay save failed: {ex.Message}", isError: true);
        }
        finally
        {
            _savingReplayTask = null;
            _savingReplay = false;
            if (!IsDisposed)
                _btnSaveReplay.Enabled = true;
        }
    }

    private void OpenStoryboardDialog()
    {
        if (_activeRecorder != null || _startingVideo || _stoppingVideo || _presses.Busy)
        {
            SetStatus("Stop recording or in-flight capture before opening the storyboard curator.", isError: true);
            return;
        }
        if (!_inspector.SaveUnsavedText()) return;

        using var dlg = new StoryboardDialog(_store, _settings.RepoRootPath);
        int? jumpedSeq = null;
        dlg.JumpToShotRequested += seq =>
        {
            jumpedSeq = seq;
            JumpToShotClearingFiltersIfHidden(seq);
            if (!dlg.HasPendingReorder) dlg.Close();
        };
        dlg.ShowDialog(this);
        if (dlg.OrderChanged)
        {
            _auditFlaggedSequences.Clear();
            ClearThumbnailCache();
            RebuildFilmstrip(preserveSelection: false, selectSequence: jumpedSeq ?? 1);
            SetStatus("Applied storyboard sequence reorder and renumbered session files.");
        }
        if (jumpedSeq.HasValue) Activate();
    }

    private void OpenExportPackDialog()
    {
        using var dlg = new ExportDesignPackDialog(_store, _settings.RepoRootPath);
        dlg.ShowDialog(this);
    }

    private void CopySelectedRedesignBrief()
    {
        var selected = _filmstrip.SelectedItems.Cast<object>().OfType<SessionShotEntry>().Where(s => !s.IsVideo).ToList();
        if (selected.Count == 0 && _filmstrip.SelectedItem is SessionShotEntry single && !single.IsVideo)
            selected.Add(single);
        if (selected.Count == 0) return;

        string md = InfoArchAnalyzer.BuildRedesignBrief(_store, selected);
        try
        {
            Clipboard.SetText(md);
            SetStatus($"Copied AI Redesign Brief for {selected.Count} screen(s) ({md.Length:N0} chars) to clipboard.");
        }
        catch (Exception ex)
        {
            SetStatus($"Clipboard copy failed: {ex.Message}", isError: true);
        }
    }

    private void OpenInfoArchDialog()
    {
        var preselected = _filmstrip.SelectedItems.Cast<object>()
            .OfType<SessionShotEntry>()
            .Where(s => !s.IsVideo)
            .Select(s => s.Sequence)
            .ToList();
        using var dlg = new InfoArchDialog(_store, preselected);
        int? jumpedSeq = null;
        dlg.JumpToShotRequested += seq =>
        {
            jumpedSeq = seq;
            dlg.Close();
        };
        dlg.ShowDialog(this);
        if (jumpedSeq.HasValue)
        {
            JumpToShotClearingFiltersIfHidden(jumpedSeq.Value);
            Activate();
        }
    }

    private void OpenGlobalSearchDialog()
    {
        using var dlg = new GlobalSearchDialog(_sessionManager, _settings.RepoRootPath);
        string? jumpSessionPath = null;
        int? jumpSeq = null;
        dlg.JumpToSessionShotRequested += (sessionPath, seq) =>
        {
            jumpSessionPath = sessionPath;
            jumpSeq = seq;
            dlg.Close();
        };
        dlg.ShowDialog(this);

        if (!string.IsNullOrWhiteSpace(jumpSessionPath) && jumpSeq.HasValue)
        {
            if (!string.Equals(jumpSessionPath, _store.OutputDirectory, StringComparison.OrdinalIgnoreCase))
            {
                if (_activeRecorder != null || _startingVideo || _stoppingVideo || _presses.Busy)
                {
                    SetStatus("Stop recording or in-flight capture before switching to another session.", isError: true);
                    return;
                }
                if (!_inspector.SaveUnsavedText()) return;

                SessionStore? nextStore = null;
                if (!TryFiles("Opening search result session", () => nextStore = new SessionStore(jumpSessionPath)))
                    return;
                SwitchToStore(nextStore!);
            }
            JumpToShotClearingFiltersIfHidden(jumpSeq.Value);
            SetStatus($"Opened search match #{jumpSeq.Value:D3} in session '{_store.Manifest.SessionName}'.");
            Activate();
        }
    }

    private void OpenStyleDnaDialog()
    {
        using var dlg = new StyleDnaDialog(_store);
        int? jumpedSeq = null;
        dlg.JumpToShotRequested += seq =>
        {
            jumpedSeq = seq;
            dlg.Close();
        };
        dlg.ShowDialog(this);
        if (jumpedSeq.HasValue)
        {
            JumpToShotClearingFiltersIfHidden(jumpedSeq.Value);
            Activate();
        }
    }

    private void OpenAuditDialog()
    {
        using var dlg = new SessionAuditDialog(_store, _settings.RepoRootPath);
        int? jumpedSeq = null;
        dlg.JumpToShotRequested += seq =>
        {
            jumpedSeq = seq;
            if (_chkIssuesOnly.Checked && !_auditFlaggedSequences.Contains(seq))
                _auditFlaggedSequences.Add(seq);
            JumpToShotClearingFiltersIfHidden(seq);
            dlg.Close();
        };
        dlg.ShowDialog(this);
        if (dlg.LastReport is { } report)
        {
            _auditFlaggedSequences.Clear();
            foreach (var f in report.Findings)
            {
                if (f.Sequence > 0) _auditFlaggedSequences.Add(f.Sequence);
            }
            SetStatus($"QA Audit: Health {report.HealthScore}/100 · {report.ErrorCount} errors · {report.WarningCount} warnings · {report.ShotsWithIssues} shot(s) flagged.");
            if (jumpedSeq.HasValue)
                JumpToShotClearingFiltersIfHidden(jumpedSeq.Value);
            else if (_chkIssuesOnly.Checked)
                RebuildFilmstrip(preserveSelection: true);
        }
        if (jumpedSeq.HasValue) Activate();
    }

    private void OpenCompareDialog(string? focusShotFileName)
    {
        string folder = _store.OutputDirectory.Equals(_sessionManager.RootDirectory, StringComparison.OrdinalIgnoreCase)
            ? "."
            : Path.GetFileName(_store.OutputDirectory);
        using var dlg = new CompareSessionsDialog(_sessionManager, folder, focusShotFileName, _settings.RepoRootPath);
        dlg.ShowDialog(this);
    }

    private void UpdateShotContextMenuLabels()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry s) return;
        if (s.IsVideo)
        {
            _menuOpenViewer.Text = "Play Video in Default Player";
            _menuEditVideo.Visible = true;
            _menuCopyClipboard.Text = "Copy Video File to Clipboard (Ctrl+C)";
            _menuCopyPosterClipboard.Visible = ResolvePosterPath(s) != null;
            _menuExportMeta.Text = "Export Video Metadata JSON...";
        }
        else
        {
            _menuOpenViewer.Text = "Open PNG in Default Viewer";
            _menuEditVideo.Visible = false;
            _menuCopyClipboard.Text = "Copy Image to Clipboard (Ctrl+C)";
            _menuCopyPosterClipboard.Visible = false;
            _menuExportMeta.Text = "Export PNG Chunks to JSON...";
        }
    }

    private void CopySelectedToClipboard()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry s) return;
        string path = Path.Combine(_store.OutputDirectory, s.FileName);

        if (s.IsVideo)
        {
            if (ClipboardHelper.TryCopyFileDrop(path, out string? err))
                SetStatus($"Copied video file #{s.Sequence:D3} ({s.FileName}) to clipboard.");
            else
                SetStatus($"Clipboard copy failed: {err}", isError: true);
        }
        else
        {
            if (ClipboardHelper.TryCopyImageFile(path, out string? err))
                SetStatus($"Copied #{s.Sequence:D3} ({s.Width}×{s.Height}) to clipboard.");
            else
                SetStatus($"Clipboard copy failed: {err}", isError: true);
        }
    }

    private void CopySelectedPosterToClipboard()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry s) return;
        string? posterPath = ResolvePosterPath(s);
        if (posterPath == null) return;

        if (ClipboardHelper.TryCopyImageFile(posterPath, out string? err))
            SetStatus($"Copied poster frame of #{s.Sequence:D3} to clipboard.");
        else
            SetStatus($"Clipboard copy failed: {err}", isError: true);
    }

    private Bitmap? GetOrLoadThumbnail(SessionShotEntry shot)
    {
        string? imgPath = shot.IsVideo
            ? ResolvePosterPath(shot)
            : Path.Combine(_store.OutputDirectory, shot.FileName);
        if (imgPath == null) return null;

        string cacheKey = $"{imgPath}|{shot.FileSizeBytes}";
        if (_thumbCache.TryGetValue(cacheKey, out var cached))
            return cached;

        if (!File.Exists(imgPath)) return null;
        try
        {
            using var full = LoadBitmapUnlocked(imgPath);
            if (full == null) return null;
            var thumb = new Bitmap(116, 65);
            using (var g = Graphics.FromImage(thumb))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(full, 0, 0, thumb.Width, thumb.Height);
            }
            _thumbCache[cacheKey] = thumb;
            return thumb;
        }
        catch
        {
            return null;
        }
    }

    private void EvictThumbnail(SessionShotEntry shot)
    {
        string prefix1 = Path.Combine(_store.OutputDirectory, shot.FileName) + "|";
        string? prefix2 = !string.IsNullOrEmpty(shot.PosterFileName)
            ? Path.Combine(_store.OutputDirectory, shot.PosterFileName.Replace('/', Path.DirectorySeparatorChar)) + "|"
            : null;
        string? prefix3 = shot.IsVideo
            ? Path.Combine(_store.PostersDirectory, $"{Path.GetFileNameWithoutExtension(shot.FileName)}.png") + "|"
            : null;
        foreach (string k in _thumbCache.Keys.Where(k =>
            k.StartsWith(prefix1, StringComparison.OrdinalIgnoreCase) ||
            (prefix2 != null && k.StartsWith(prefix2, StringComparison.OrdinalIgnoreCase)) ||
            (prefix3 != null && k.StartsWith(prefix3, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            _thumbCache[k].Dispose();
            _thumbCache.Remove(k);
        }
    }

    private void ClearThumbnailCache()
    {
        foreach (var bmp in _thumbCache.Values)
            bmp.Dispose();
        _thumbCache.Clear();
    }

    private static Image? LoadBitmapUnlocked(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            using var temp = Image.FromStream(ms);
            return new Bitmap(temp);
        }
        catch
        {
            return null;
        }
    }

    private void OpenSelectedMedia()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry s) return;
        OpenPath(Path.Combine(_store.OutputDirectory, s.FileName));
    }

    private void RevealSelectedMedia()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry s) return;
        string path = Path.Combine(_store.OutputDirectory, s.FileName);
        if (File.Exists(path))
            Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    private void ExportSelectedChunks()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry s) return;
        ExportChunksFromPath(Path.Combine(_store.OutputDirectory, s.FileName));
    }

    private void ExportChunksFromPath(string mediaPath)
    {
        if (!File.Exists(mediaPath)) return;
        using var dlg = new FolderBrowserDialog
        {
            Description = "Select folder to export embedded tacsim.* metadata as .json files",
            SelectedPath = Path.GetDirectoryName(mediaPath)!,
            UseDescriptionForTitle = true
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        string stem = Path.GetFileNameWithoutExtension(mediaPath);
        int written = 0;

        if (mediaPath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            string sidecar = Path.Combine(Path.GetDirectoryName(mediaPath)!, $"{stem}.tacsim.json");
            if (File.Exists(sidecar))
            {
                string outFile = Path.Combine(dlg.SelectedPath, $"{stem}.tacsim.pretty.json");
                using var doc = JsonDocument.Parse(File.ReadAllText(sidecar));
                File.WriteAllText(outFile, JsonSerializer.Serialize(doc.RootElement, TacSimJsonOptions.Pretty), new UTF8Encoding(false));
                written = 1;
            }
        }
        else
        {
            var chunks = PngMetadataCodec.ReadTextChunksFromFile(mediaPath);
            foreach (var kv in chunks)
            {
                string outFile = Path.Combine(dlg.SelectedPath, $"{stem}.{kv.Key}.json");
                string content = kv.Value.Text;
                try
                {
                    using var doc = JsonDocument.Parse(content);
                    content = JsonSerializer.Serialize(doc.RootElement, TacSimJsonOptions.Pretty);
                }
                catch { }
                File.WriteAllText(outFile, content, new UTF8Encoding(false));
                written++;
            }
        }
        SetStatus($"Exported {written} metadata file(s) to {dlg.SelectedPath}");
    }

    private void RestoreWindow()
    {
        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
    }

    private void UpdateStatusBar()
    {
        string goal = string.IsNullOrWhiteSpace(_store.Manifest.Description)
            ? _store.OutputDirectory
            : $"{_store.Manifest.Description}  ·  {_store.OutputDirectory}";
        _lblStatusLeft.Text = goal;
        _lblStatusLeft.ForeColor = DarkTheme.Muted;
        UpdateHotkeyStatus();
    }

    private void UpdateHotkeyStatus()
    {
        string cap = _activeCaptureHotkey?.CanonicalName ?? _settings.CaptureHotkey;
        string rec = _activeRecordHotkey != null ? $" | Rec: {_activeRecordHotkey.CanonicalName}" : string.Empty;
        string undo = _activeUndoHotkey != null ? $" | Undo: {_activeUndoHotkey.CanonicalName}" : string.Empty;
        _lblStatusRight.Text = $"Shot: {cap}{rec}{undo} | Next: #{_store.Manifest.NextSequence:D3}";
    }

    private void SetStatus(string message, bool isError = false)
    {
        _lblStatusLeft.Text = message;
        _lblStatusLeft.ForeColor = isError ? DarkTheme.Danger : DarkTheme.Success;
        UpdateHotkeyStatus();
    }

    private void CaptureNormalBounds()
    {
        if (!_windowStateReady || WindowState != FormWindowState.Normal) return;
        if (Bounds.Width >= MinimumSize.Width && Bounds.Height >= MinimumSize.Height)
            _lastNormalBounds = Bounds;
    }

    private void SaveWindowState()
    {
        if (!_windowStateReady || IsDisposed) return;
        Rectangle b = WindowState == FormWindowState.Normal ? Bounds : _lastNormalBounds;
        if (b.Width < 300 || b.Height < 240) return;

        WindowStateStore.Save(new MainWindowState
        {
            X = b.X,
            Y = b.Y,
            Width = b.Width,
            Height = b.Height,
            Maximized = WindowState == FormWindowState.Maximized,
            OuterSplitterDistance = _outerSplit.SplitterDistance > 0 ? _outerSplit.SplitterDistance : null,
            InnerSplitterDistance = _innerSplit.SplitterDistance > 0 ? _innerSplit.SplitterDistance : null
        });
    }

    private CheckBox MakeToggleCheck(string text)
    {
        var cb = DarkTheme.MakeCheckBox(text, false, DarkTheme.SmallFont);
        cb.Margin = new Padding(S(6), S(6), S(6), 0);
        return cb;
    }

    private static void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch { }
    }

    private static Icon BuildAppIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Color.FromArgb(18, 32, 54));
            using var pen = new Pen(DarkTheme.Accent, 2f);
            using var lens = new SolidBrush(DarkTheme.Success);
            g.FillRectangle(bg, 2, 7, 28, 20);
            g.DrawRectangle(pen, 2, 7, 28, 20);
            g.FillRectangle(bg, 10, 3, 12, 5);
            g.DrawRectangle(pen, 10, 3, 12, 5);
            g.FillEllipse(lens, 11, 12, 10, 10);
        }
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private sealed class CaptureTargetItem(ManualCaptureSource source, string label)
    {
        public ManualCaptureSource Source { get; } = source;
        public override string ToString() => label;
    }

    private sealed class SessionComboItem(SessionSummary summary)
    {
        public SessionSummary Summary { get; } = summary;
        public override string ToString() => $"{Summary.DisplayName} ({Summary.ShotCount})";
    }

    /// <summary>
    /// Double-buffered owner-drawn dark filmstrip ListBox rendering 16:9 thumbnails,
    /// sequence badges, video duration badges, inferred titles, locations, modal/panel badges, and note indicators.
    /// </summary>
    private sealed class FilmstripListBox : ListBox
    {
        private readonly Func<SessionShotEntry, Bitmap?> _thumbProvider;

        public FilmstripListBox(Func<SessionShotEntry, Bitmap?> thumbProvider)
        {
            _thumbProvider = thumbProvider;
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = 96;
            IntegralHeight = false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            float scale = Math.Max(1f, DeviceDpi / 96f);
            ItemHeight = (int)Math.Round(76 * scale);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            bool selected = (e.State & DrawItemState.Selected) != 0;
            var cardRect = new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 4, e.Bounds.Width - 9, e.Bounds.Height - 8);

            using (var bg = new SolidBrush(DarkTheme.Bg))
                g.FillRectangle(bg, e.Bounds);

            using (var cardBg = new SolidBrush(selected ? DarkTheme.Selection : DarkTheme.Surface))
            using (var cardPen = new Pen(selected ? DarkTheme.Accent : DarkTheme.Border, selected ? 1.5f : 1f))
            {
                g.FillRectangle(cardBg, cardRect);
                g.DrawRectangle(cardPen, cardRect);
            }

            if (Items[e.Index] is not SessionShotEntry shot) return;

            int thumbH = Math.Max(48, cardRect.Height - 14);
            int thumbW = (int)Math.Round(thumbH * 16.0 / 9.0);
            var thumbRect = new Rectangle(cardRect.X + 8, cardRect.Y + 7, thumbW, thumbH);
            var thumb = _thumbProvider(shot);
            if (thumb != null)
            {
                g.DrawImage(thumb, thumbRect);
            }
            else
            {
                using var ph = new SolidBrush(Color.FromArgb(8, 12, 20));
                g.FillRectangle(ph, thumbRect);
            }
            using (var tPen = new Pen(DarkTheme.Border))
                g.DrawRectangle(tPen, thumbRect);

            // Auto-sized sequence pill on top-left of thumbnail
            string seqText = $"#{shot.Sequence:D3}";
            SizeF seqSz = g.MeasureString(seqText, DarkTheme.SmallBold);
            var seqRect = new Rectangle(thumbRect.X + 4, thumbRect.Y + 4, (int)Math.Ceiling(seqSz.Width) + 8, (int)Math.Ceiling(seqSz.Height) + 2);
            using (var seqBg = new SolidBrush(Color.FromArgb(225, 11, 16, 25)))
            using (var seqFg = new SolidBrush(DarkTheme.Accent))
            using (var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.FillRectangle(seqBg, seqRect);
                g.DrawString(seqText, DarkTheme.SmallBold, seqFg, seqRect, sfCenter);
            }

            // Video duration badge at bottom-left of thumbnail
            if (shot.IsVideo)
            {
                string vidTxt = shot.DurationSeconds.HasValue ? $"▶ {shot.DurationSeconds.Value:0.0}s" : "▶ MP4";
                SizeF vidSz = g.MeasureString(vidTxt, DarkTheme.SmallBold);
                int vw = (int)Math.Ceiling(vidSz.Width) + 8;
                int vh = (int)Math.Ceiling(vidSz.Height) + 2;
                var vidRect = new Rectangle(thumbRect.X + 4, thumbRect.Bottom - vh - 4, vw, vh);
                using var vBg = new SolidBrush(Color.FromArgb(230, 196, 42, 54));
                using var vFg = new SolidBrush(Color.White);
                using var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.FillRectangle(vBg, vidRect);
                g.DrawString(vidTxt, DarkTheme.SmallBold, vFg, vidRect, sfCenter);
            }

            // Text area to the right of thumbnail
            int tx = thumbRect.Right + 10;
            int tw = Math.Max(40, cardRect.Right - tx - 8);
            using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            int rowH = Math.Max(20, cardRect.Height / 3);

            using (var titleBrush = new SolidBrush(DarkTheme.Text))
                g.DrawString(shot.InferredTitle, DarkTheme.UiFontBold, titleBrush, new RectangleF(tx, cardRect.Y + 6, tw, rowH), fmt);

            string locLine = string.IsNullOrEmpty(shot.RoomId) ? shot.Location : $"{shot.Location} · {shot.RoomId}";
            using (var mutedBrush = new SolidBrush(DarkTheme.Muted))
                g.DrawString(locLine, DarkTheme.SmallFont, mutedBrush, new RectangleF(tx, cardRect.Y + 6 + rowH, tw, rowH), fmt);

            string badge = shot.MemoryAttached
                ? $"{shot.PanelFeedKeys.Count} panels"
                : "OCR only";
            if (shot.CaptureRegion != null)
                badge += " · Region";
            if (shot.OpenModals.Count > 0)
                badge += $" · {string.Join(",", shot.OpenModals)}";
            if (!string.IsNullOrWhiteSpace(shot.DesignNote))
                badge += " · Note";

            Color badgeColor = shot.MemoryAttached && shot.WarningCount == 0 ? DarkTheme.Success : DarkTheme.Warning;
            using (var bBrush = new SolidBrush(badgeColor))
                g.DrawString(badge, DarkTheme.SmallFont, bBrush, new RectangleF(tx, cardRect.Y + 4 + rowH * 2, tw, rowH), fmt);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
