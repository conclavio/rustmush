using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TacSimShot.Capture;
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
/// Full dark-mode Windows Studio UI for TacSim 3D design screenshot collection:
/// live filmstrip as captures arrive, high-res preview with OCR/CV overlays,
/// tabbed embedded PNG metadata & client panel inspector, session switcher/creator,
/// and live-reconfigurable global hotkeys.
/// </summary>
public sealed class MainStudioForm : Form
{
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID_CAPTURE = 101;
    private const int HOTKEY_ID_UNDO = 102;

    private string _rootDirectory;
    private AppSettings _settings; // For this run, with the switches of the command line
    private AppSettings _saved;    // For the file
    private RootInstance _instance;
    private readonly string _rootSettingsPath;
    private SessionManager _sessionManager;
    private SessionStore _store;

    private HotkeyBinding? _activeCaptureHotkey;
    private HotkeyBinding? _activeUndoHotkey;
    private readonly HotkeyGate _hotkeys;
    private readonly ForegroundWatcher _foregroundWatcher;
    private readonly CapturePresses _presses = new();
    private string? _hotkeyWarning;
    private bool _suppressSessionComboEvent;
    private bool _forceExit;

    // UI Controls — Top Toolbar
    private readonly ComboBox _cmbSessions;
    private readonly Button _btnNewSession;
    private readonly Button _btnEditSession;
    private readonly Button _btnOpenFolder;
    private readonly Button _btnOpenGallery;
    private readonly Label _lblGameStatus;
    private readonly Button _btnCapture;
    private readonly Button _btnUndo;
    private readonly Button _btnSettings;

    // UI Controls — Left Filmstrip
    private readonly TextBox _txtFilter;
    private readonly CheckBox _chkFollowLatest;
    private readonly Label _lblShotCount;
    private readonly FilmstripListBox _filmstrip;
    private readonly List<SessionShotEntry> _filteredShots = new();
    private readonly Dictionary<string, Bitmap> _thumbCache = new(StringComparer.OrdinalIgnoreCase);

    // UI Controls — Center Preview
    private readonly PreviewCanvasPanel _preview;
    private readonly Button _btnPrev;
    private readonly Button _btnNext;
    private readonly Label _lblNavStatus;
    private readonly CheckBox _chkActualSize;
    private readonly CheckBox _chkOcrBoxes;
    private readonly CheckBox _chkCvRegions;
    private readonly Button _btnOpenExternal;

    // UI Controls — Right Inspector & Bottom Status
    private readonly MetadataInspectorControl _inspector;
    private readonly Label _lblStatusLeft;
    private readonly Label _lblStatusRight;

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
            () => WindowCapture.IsGameOrThisToolInFront(_settings.ProcessName, _settings.WindowTitleFilter));
        string? initialSessionArg = start.Session;
        _sessionManager = new SessionManager(_rootDirectory);

        string? initialFolder = !string.IsNullOrWhiteSpace(initialSessionArg)
            ? initialSessionArg
            : _settings.LastSessionFolder;
        _store = !string.IsNullOrWhiteSpace(initialSessionArg)
            ? _sessionManager.OpenSession(initialSessionArg)
            : _sessionManager.OpenInitialSession(initialFolder);

        Text = "TacSim Shot Studio — UI Design Screenshot Collector";
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1180, 720);
        Size = new Size(1660, 960);
        KeyPreview = true;

        _trayIconHandle = BuildAppIcon();
        Icon = _trayIconHandle;
        _toast = new ToastOverlayForm();

        // ── 1. TOP TOOLBAR ───────────────────────────────────────────
        var topBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 62,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(12, 12, 12, 10)
        };
        topBar.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(pen, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
        };

        var topGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
        topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var leftTools = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        var lblSess = new Label
        {
            Text = "SESSION",
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Margin = new Padding(0, 8, 8, 0)
        };

        _cmbSessions = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.UiFontBold,
            Width = 240,
            Margin = new Padding(0, 3, 6, 0)
        };
        _cmbSessions.SelectedIndexChanged += (_, _) => OnSessionComboChanged();

        _btnNewSession = DarkTheme.MakeButton("+ New Session");
        _btnNewSession.Click += (_, _) => CreateNewSessionFlow();

        _btnEditSession = DarkTheme.MakeButton("Edit");
        _btnEditSession.Click += (_, _) => EditCurrentSessionFlow();

        _btnOpenFolder = DarkTheme.MakeButton("Folder");
        _btnOpenFolder.Click += (_, _) => OpenPath(_store.OutputDirectory);

        _btnOpenGallery = DarkTheme.MakeButton("HTML");
        _btnOpenGallery.Click += (_, _) =>
        {
            if (!File.Exists(_store.IndexHtmlPath)) TryFiles("Writing index.html", _store.RebuildIndex);
            OpenPath(_store.IndexHtmlPath);
        };

        leftTools.Controls.AddRange([lblSess, _cmbSessions, _btnNewSession, _btnEditSession, _btnOpenFolder, _btnOpenGallery]);

        _lblGameStatus = new Label
        {
            Text = "○ Checking for TacSim 3D...",
            ForeColor = DarkTheme.Warning,
            Font = DarkTheme.SmallBold,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter
        };

        var rightTools = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        _btnCapture = DarkTheme.MakeButton($"Capture [{_settings.CaptureHotkey}]", primary: true);
        _btnCapture.Click += (_, _) => TriggerCapture();

        _btnUndo = DarkTheme.MakeButton("Undo");
        _btnUndo.Click += (_, _) => TriggerUndo();

        _btnSettings = DarkTheme.MakeButton("Options & Hotkeys");
        _btnSettings.Click += (_, _) => OpenSettingsDialog();

        rightTools.Controls.AddRange([_btnCapture, _btnUndo, _btnSettings]);

        topGrid.Controls.Add(leftTools, 0, 0);
        topGrid.Controls.Add(_lblGameStatus, 1, 0);
        topGrid.Controls.Add(rightTools, 2, 0);
        topBar.Controls.Add(topGrid);

        // ── 2. BOTTOM STATUS BAR ─────────────────────────────────────
        var bottomBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 30,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(12, 5, 12, 4)
        };
        bottomBar.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(pen, 0, 0, bottomBar.Width, 0);
        };
        var botGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        botGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
        botGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        _lblStatusLeft = new Label { Dock = DockStyle.Fill, ForeColor = DarkTheme.Muted, Font = DarkTheme.SmallFont, TextAlign = ContentAlignment.MiddleLeft };
        _lblStatusRight = new Label { Dock = DockStyle.Fill, ForeColor = DarkTheme.Muted, Font = DarkTheme.SmallFont, TextAlign = ContentAlignment.MiddleRight };
        botGrid.Controls.Add(_lblStatusLeft, 0, 0);
        botGrid.Controls.Add(_lblStatusRight, 1, 0);
        bottomBar.Controls.Add(botGrid);

        // ── 3. MAIN 3-PANE SPLIT LAYOUT ──────────────────────────────
        var outerSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 5,
            BackColor = DarkTheme.Border
        };
        outerSplit.Panel1.BackColor = DarkTheme.Surface;
        outerSplit.Panel2.BackColor = DarkTheme.Bg;

        var innerSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 5,
            BackColor = DarkTheme.Border
        };
        innerSplit.Panel1.BackColor = DarkTheme.Bg;
        innerSplit.Panel2.BackColor = DarkTheme.Surface;

        // ── 3A. LEFT PANE: LIVE FILMSTRIP ────────────────────────────
        var leftLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(8) };
        leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _txtFilter = DarkTheme.MakeTextBox("Filter shots (location, modal, tag)...");
        _txtFilter.Dock = DockStyle.Fill;
        _txtFilter.Margin = new Padding(0, 0, 0, 6);
        _txtFilter.TextChanged += (_, _) => RebuildFilmstrip(preserveSelection: true);

        var filmSubBar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 6) };
        filmSubBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filmSubBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _chkFollowLatest = new CheckBox
        {
            Text = "Follow latest",
            Checked = _settings.FollowLatestShot,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            AutoSize = true
        };
        _chkFollowLatest.CheckedChanged += (_, _) =>
        {
            _settings.FollowLatestShot = _saved.FollowLatestShot = _chkFollowLatest.Checked;
            SaveSettings();
        };

        _lblShotCount = new Label
        {
            Text = "0 shots",
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Anchor = AnchorStyles.Right
        };
        filmSubBar.Controls.Add(_chkFollowLatest, 0, 0);
        filmSubBar.Controls.Add(_lblShotCount, 1, 0);

        _filmstrip = new FilmstripListBox(GetOrLoadThumbnail)
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.Bg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.FixedSingle
        };
        _filmstrip.SelectedIndexChanged += (_, _) => OnFilmstripSelectionChanged();
        _filmstrip.MouseDown += OnFilmstripMouseDown;
        _filmstrip.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete && _filmstrip.SelectedItem is SessionShotEntry s)
            {
                e.Handled = true;
                DeleteSelectedShot(s);
            }
        };

        var shotMenu = new ContextMenuStrip { Renderer = DarkTheme.CreateMenuRenderer(), BackColor = DarkTheme.Surface, ForeColor = DarkTheme.Text };
        shotMenu.Items.Add("Open PNG in Default Viewer", null, (_, _) => OpenSelectedPng());
        shotMenu.Items.Add("Reveal in File Explorer", null, (_, _) => RevealSelectedPng());
        shotMenu.Items.Add("Export PNG Chunks to JSON...", null, (_, _) => ExportSelectedChunks());
        shotMenu.Items.Add(new ToolStripSeparator());
        shotMenu.Items.Add("Delete Shot", null, (_, _) =>
        {
            if (_filmstrip.SelectedItem is SessionShotEntry s) DeleteSelectedShot(s);
        });
        _filmstrip.ContextMenuStrip = shotMenu;

        leftLayout.Controls.Add(_txtFilter, 0, 0);
        leftLayout.Controls.Add(filmSubBar, 0, 1);
        leftLayout.Controls.Add(_filmstrip, 0, 2);
        outerSplit.Panel1.Controls.Add(leftLayout);

        // ── 3B. CENTER PANE: PREVIEW + NAV CONTROLS ──────────────────
        var centerLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        centerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        centerLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _preview = new PreviewCanvasPanel { Dock = DockStyle.Fill };

        var previewBar = new Panel
        {
            Dock = DockStyle.Fill,
            Height = 76,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(12, 6, 12, 8)
        };
        previewBar.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(pen, 0, 0, previewBar.Width, 0);
        };

        var navStack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        navStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        navStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _lblNavStatus = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            Height = 20,
            Margin = new Padding(2, 0, 2, 4),
            Text = "No screenshots yet"
        };

        var navRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        navRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        navRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var navLeft = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        _btnPrev = DarkTheme.MakeButton("← Prev");
        _btnPrev.Padding = new Padding(8, 2, 8, 2);
        _btnPrev.Click += (_, _) => StepSelection(-1);
        _btnNext = DarkTheme.MakeButton("Next →");
        _btnNext.Padding = new Padding(8, 2, 8, 2);
        _btnNext.Click += (_, _) => StepSelection(+1);
        navLeft.Controls.AddRange([_btnPrev, _btnNext]);

        var navRight = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = new Padding(0)
        };
        _btnOpenExternal = DarkTheme.MakeButton("Open PNG");
        _btnOpenExternal.Padding = new Padding(8, 2, 8, 2);
        _btnOpenExternal.Click += (_, _) => OpenSelectedPng();
        _chkCvRegions = MakeToggleCheck("CV Panels");
        _chkCvRegions.CheckedChanged += (_, _) => _preview.ShowCvOverlay = _chkCvRegions.Checked;
        _chkOcrBoxes = MakeToggleCheck("OCR Boxes");
        _chkOcrBoxes.CheckedChanged += (_, _) => _preview.ShowOcrOverlay = _chkOcrBoxes.Checked;
        _chkActualSize = MakeToggleCheck("1:1 Zoom");
        _chkActualSize.CheckedChanged += (_, _) => _preview.ActualSizeMode = _chkActualSize.Checked;
        navRight.Controls.AddRange([_btnOpenExternal, _chkCvRegions, _chkOcrBoxes, _chkActualSize]);

        navRow.Controls.Add(navLeft, 0, 0);
        navRow.Controls.Add(navRight, 1, 0);

        navStack.Controls.Add(_lblNavStatus, 0, 0);
        navStack.Controls.Add(navRow, 0, 1);
        previewBar.Controls.Add(navStack);

        centerLayout.Controls.Add(_preview, 0, 0);
        centerLayout.Controls.Add(previewBar, 0, 1);
        innerSplit.Panel1.Controls.Add(centerLayout);

        // ── 3C. RIGHT PANE: METADATA & CLIENT PANEL INSPECTOR ────────
        _inspector = new MetadataInspectorControl();
        _inspector.AnnotationSaver = SaveAnnotation;
        _inspector.AnnotationSaved += OnFilmstripSelectionChanged;
        _inspector.ExportChunksRequested += ExportChunksFromPath;
        innerSplit.Panel2.Controls.Add(_inspector);

        outerSplit.Panel2.Controls.Add(innerSplit);

        Controls.Add(outerSplit);
        Controls.Add(topBar);
        Controls.Add(bottomBar);

        // Set safe min sizes and balanced splitter distances once actual DPI-scaled layout completes
        Shown += (_, _) =>
        {
            if (outerSplit.Width > 950)
            {
                outerSplit.Panel1MinSize = 300;
                outerSplit.Panel2MinSize = 620;
                outerSplit.SplitterDistance = Math.Clamp(360, outerSplit.Panel1MinSize, outerSplit.Width - outerSplit.Panel2MinSize);
            }
            if (innerSplit.Width > 760)
            {
                innerSplit.Panel1MinSize = 420;
                innerSplit.Panel2MinSize = 360;
                innerSplit.SplitterDistance = Math.Clamp((int)(innerSplit.Width * 0.59), innerSplit.Panel1MinSize, innerSplit.Width - innerSplit.Panel2MinSize);
            }
            ActiveControl = _filmstrip;
            _instance.OnSecondStart(OnSecondStart);
            string notice = string.Join(" ", new[] { _hotkeyWarning, start.Notice, _store.Notice }.Where(n => n != null));
            if (notice.Length > 0) SetStatus(notice, start.NoticeIsError || _hotkeyWarning != null);
        };

        // ── 4. SYSTEM TRAY ICON ──────────────────────────────────────
        var trayMenu = new ContextMenuStrip { Renderer = DarkTheme.CreateMenuRenderer(), BackColor = DarkTheme.Surface, ForeColor = DarkTheme.Text };
        trayMenu.Items.Add("Show Studio Window", null, (_, _) => RestoreWindow());
        trayMenu.Items.Add("Capture Now", null, (_, _) => TriggerCapture());
        trayMenu.Items.Add("Undo Last Shot", null, (_, _) => TriggerUndo());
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

        // ── 5. GAME POLLING TIMER ────────────────────────────────────
        _gamePollTimer = new System.Windows.Forms.Timer { Interval = 2200 };
        _gamePollTimer.Tick += async (_, _) => await PollTacSimStatusAsync();
        _gamePollTimer.Start();
        _foregroundWatcher = new ForegroundWatcher(_hotkeys.Update);

        RefreshSessionDropdown();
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
        _inspector.SaveUnsavedText();
        if (!_forceExit && e.CloseReason == CloseReason.UserClosing && _settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            _toast.ShowToast("TacSim Shot Running in Tray", $"Global hotkey {_settings.CaptureHotkey} stays active. Double-click tray icon to reopen.");
            return;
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
            _instance.Dispose();
            _foregroundWatcher.Dispose();
            UnregisterAllHotkeys();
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
            else if (id == HOTKEY_ID_UNDO && _hotkeys.IsInFront) // The press can be older than the last change of windows
                TriggerUndo();
            return;
        }
        base.WndProc(ref m);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Allow quick Left/Right browsing when not typing in a text box
        if (!IsTyping(this))
        {
            if (keyData == Keys.Left) { StepSelection(-1); return true; }
            if (keyData == Keys.Right) { StepSelection(+1); return true; }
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
            {
                _activeCaptureHotkey = cap;
            }
            else
            {
                warnings.Add($"Capture hotkey '{cap.CanonicalName}' is already in use by another app.");
            }
        }
        else
        {
            warnings.Add($"Invalid capture hotkey: {capErr}");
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

        string capLabel = _activeCaptureHotkey?.CanonicalName ?? _settings.CaptureHotkey;
        _btnCapture.Text = $"Capture [{capLabel}]";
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
        _activeUndoHotkey = null;
    }

    private async Task PollTacSimStatusAsync()
    {
        if (Interlocked.Exchange(ref _gamePollBusy, 1) != 0) return;
        try
        {
            var win = await Task.Run(() => WindowCapture.FindTacSimWindow(_settings.ProcessName, _settings.WindowTitleFilter));
            if (IsDisposed) return;
            if (win != null)
            {
                _lblGameStatus.Text = $"● {win.WindowTitle} Ready";
                _lblGameStatus.ForeColor = DarkTheme.Success;
            }
            else
            {
                _lblGameStatus.Text = $"○ Waiting for {_settings.WindowTitleFilter}";
                _lblGameStatus.ForeColor = DarkTheme.Warning;
            }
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

    private async void TriggerCapture()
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

        try
        {
            _toast.HideImmediately();

            var win = WindowCapture.FindTacSimWindow(_settings.ProcessName, _settings.WindowTitleFilter);
            IntPtr? anchorHwnd = win?.Handle;

            var opts = new CaptureOptions(
                ProcessName: _settings.ProcessName,
                WindowTitleFilter: _settings.WindowTitleFilter,
                EnableMemory: _settings.EnableMemory,
                EnableOcr: _settings.EnableOcr);

            var shot = await CaptureOrchestrator.CaptureOnceAsync(store, opts);
            var m = shot.Meta;

            if (_settings.PlaySound)
                SystemSounds.Asterisk.Play();

            string memInfo = m.Diagnostics.MemoryAttached
                ? $"Mem: {m.PanelFeedKeys.Count} panels"
                : "OCR fallback";
            string warning = string.Join(" ", new[] { shot.PictureWarning, store.LastWarning }.Where(w => w != null));

            if (_settings.ShowToast)
            {
                _toast.ShowToast(
                    $"#{m.Sequence:D3} {m.InferredTitle}",
                    warning.Length > 0 ? warning : $"{m.FileName} · {memInfo} · {shot.TotalMs} ms",
                    isError: warning.Length > 0,
                    anchorWindowHandle: anchorHwnd);
            }

            RefreshSessionDropdown();
            if (store == _store)
                RebuildFilmstrip(preserveSelection: !_settings.FollowLatestShot, selectSequence: _settings.FollowLatestShot ? m.Sequence : null);
            SetStatus(
                $"Captured #{m.Sequence:D3} {m.FileName} ({m.Window.Width}×{m.Window.Height}, {memInfo}, {shot.TotalMs} ms) {warning}".TrimEnd(),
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

    private void TriggerUndo()
    {
        if (_presses.Busy)
        {
            if (_settings.PlaySound) SystemSounds.Hand.Play();
            SetStatus("Still saving a shot. Nothing was undone; press again in a moment.", isError: true);
            return;
        }

        // A note that is typed for the shot goes with it
        SessionShotEntry? removed = null;
        if (!_inspector.SaveUnsavedText() || !TryFiles("Undo", () => removed = _store.UndoLastShot())) return;
        if (removed == null)
        {
            SetStatus("No screenshots in current session to undo.", isError: true);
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
            "Delete Screenshot",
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
            _filmstrip.SelectedIndex = Math.Clamp(prevIndex, 0, _filmstrip.Items.Count - 1);
        SetStatus($"Deleted #{shot.Sequence:D3}: {shot.FileName} is now in '{_store.UndoneDirectory}'.");
    }

    private bool SaveAnnotation(string pngPath, int sequence, string newTitle, string? designNote)
    {
        try
        {
            if (!_store.UpdateShotAnnotation(pngPath, newTitle, designNote, out bool savedInPng))
            {
                SetStatus($"Note not saved: #{sequence:D3} is not in the open session.", isError: true);
                return false;
            }

            // The filmstrip still holds the entry from before the save
            string fileName = Path.GetFileName(pngPath);
            var saved = _store.Manifest.Shots.First(s => s.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase));
            foreach (var shown in _filteredShots.Where(s => s.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase)))
            {
                shown.InferredTitle = saved.InferredTitle;
                shown.DesignNote = saved.DesignNote;
                shown.FileSizeBytes = saved.FileSizeBytes;
            }
            _filmstrip.Invalidate();

            if (savedInPng)
                SetStatus($"Saved title & design note into PNG tacsim.meta chunk for #{sequence:D3}.");
            else
                SetStatus($"Saved title & design note for #{sequence:D3} in manifest.json only: the PNG is missing or has no tacsim.meta chunk.", isError: true);
            return true;
        }
        catch (Exception ex)
        {
            SetStatus($"Failed saving annotation: {ex.Message}", isError: true);
            return false;
        }
    }

    /// <summary>Runs a change of files. A failure goes to the status bar, and the answer is false.</summary>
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
        catch (InvalidOperationException) { } // The window is closing
    }

    private void OpenSettingsDialog()
    {
        // Unregister global hotkeys while recording new ones so pressing F4 records into the dialog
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

                bool rootIsRight = !rootChanged || ChangeRoot(dlg.ResultRootDirectory);
                _settings.LastSessionFolder = _saved.LastSessionFolder = CurrentSessionFolderName();
                if (SaveSettings() && rootIsRight)
                    SetStatus("Options & hotkeys saved and applied.");
            }
        }
        finally
        {
            RegisterConfiguredHotkeys();
        }
    }

    /// <summary>Goes to another root folder and remembers it for the next start.</summary>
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

        _inspector.SaveUnsavedText(); // Belongs to the old session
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
        SetStatus($"Switched to session '{_store.Manifest.SessionName}' ({_store.Manifest.Shots.Count} shots). {_store.Notice}".TrimEnd());
    }

    private void SwitchToStore(SessionStore newStore)
    {
        _inspector.SaveUnsavedText(); // Before the change: the text belongs to the old session
        _store = newStore;
        ClearThumbnailCache();
        _preview.SetScreenshot(null, null);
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

        foreach (var shot in _store.Manifest.Shots)
        {
            if (string.IsNullOrEmpty(q) || MatchesFilter(shot, q))
                _filteredShots.Add(shot);
        }

        _filmstrip.BeginUpdate();
        _filmstrip.Items.Clear();
        foreach (var s in _filteredShots)
            _filmstrip.Items.Add(s);
        _filmstrip.EndUpdate();

        _lblShotCount.Text = _filteredShots.Count == _store.Manifest.Shots.Count
            ? $"{_store.Manifest.Shots.Count} {(_store.Manifest.Shots.Count == 1 ? "shot" : "shots")}"
            : $"{_filteredShots.Count} / {_store.Manifest.Shots.Count} shots";

        if (_filmstrip.Items.Count == 0)
        {
            _preview.SetScreenshot(null, null);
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
            _inspector.ClearSelection();
            UpdateNavControls();
            return;
        }

        string pngPath = Path.Combine(_store.OutputDirectory, shot.FileName);
        var vision = _inspector.LoadScreenshot(pngPath, shot);
        Image? img = LoadBitmapUnlocked(pngPath);
        _preview.SetScreenshot(img, vision);
        UpdateNavControls();
    }

    private void StepSelection(int delta)
    {
        if (_filmstrip.Items.Count == 0) return;
        int idx = Math.Clamp(_filmstrip.SelectedIndex + delta, 0, _filmstrip.Items.Count - 1);
        _filmstrip.SelectedIndex = idx;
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
            _lblNavStatus.Text = $"Shot {idx + 1} of {total}  ·  #{s.Sequence:D3} {s.InferredTitle}  ({s.Width}×{s.Height}, {s.FileSizeBytes / 1024} KB)";
        }
        else
        {
            _lblNavStatus.Text = "No screenshots in session";
        }
    }

    private void OnFilmstripMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            int idx = _filmstrip.IndexFromPoint(e.Location);
            if (idx >= 0 && idx < _filmstrip.Items.Count)
                _filmstrip.SelectedIndex = idx;
        }
    }

    private Bitmap? GetOrLoadThumbnail(SessionShotEntry shot)
    {
        string path = Path.Combine(_store.OutputDirectory, shot.FileName);
        string cacheKey = $"{path}|{shot.FileSizeBytes}";
        if (_thumbCache.TryGetValue(cacheKey, out var cached))
            return cached;

        if (!File.Exists(path)) return null;
        try
        {
            using var full = LoadBitmapUnlocked(path);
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
        string prefix = Path.Combine(_store.OutputDirectory, shot.FileName) + "|";
        foreach (string k in _thumbCache.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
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

    private void OpenSelectedPng()
    {
        if (_filmstrip.SelectedItem is not SessionShotEntry s) return;
        OpenPath(Path.Combine(_store.OutputDirectory, s.FileName));
    }

    private void RevealSelectedPng()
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

    private void ExportChunksFromPath(string pngPath)
    {
        if (!File.Exists(pngPath)) return;
        using var dlg = new FolderBrowserDialog
        {
            Description = "Select folder to export embedded tacsim.* PNG chunks as .json files",
            SelectedPath = Path.GetDirectoryName(pngPath)!,
            UseDescriptionForTitle = true
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        string stem = Path.GetFileNameWithoutExtension(pngPath);
        var chunks = PngMetadataCodec.ReadTextChunksFromFile(pngPath);
        int written = 0;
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
        SetStatus($"Exported {written} PNG metadata chunks to {dlg.SelectedPath}");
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
        string undo = _activeUndoHotkey != null ? $" | Undo: {_activeUndoHotkey.CanonicalName}" : string.Empty;
        _lblStatusRight.Text = $"Capture: {cap}{undo} | Next: #{_store.Manifest.NextSequence:D3}";
    }

    private void SetStatus(string message, bool isError = false)
    {
        _lblStatusLeft.Text = message;
        _lblStatusLeft.ForeColor = isError ? DarkTheme.Danger : DarkTheme.Success;
        UpdateHotkeyStatus();
    }

    private static CheckBox MakeToggleCheck(string text) => new()
    {
        Text = text,
        ForeColor = DarkTheme.Text,
        Font = DarkTheme.SmallFont,
        AutoSize = true,
        Margin = new Padding(6, 7, 6, 0),
        Cursor = Cursors.Hand
    };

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

    private sealed class SessionComboItem(SessionSummary summary)
    {
        public SessionSummary Summary { get; } = summary;
        public override string ToString() => $"{Summary.DisplayName} ({Summary.ShotCount})";
    }

    /// <summary>
    /// Double-buffered owner-drawn dark filmstrip ListBox rendering 16:9 thumbnails,
    /// sequence badges, inferred titles, locations, modal/panel badges, and note indicators.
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

            // Auto-sized sequence pill on top-left of thumbnail (never clips at 144+ DPI)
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

            // Text area to the right of thumbnail
            int tx = thumbRect.Right + 10;
            int tw = Math.Max(40, cardRect.Right - tx - 8);
            var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            int rowH = Math.Max(20, cardRect.Height / 3);

            using (var titleBrush = new SolidBrush(DarkTheme.Text))
                g.DrawString(shot.InferredTitle, DarkTheme.UiFontBold, titleBrush, new RectangleF(tx, cardRect.Y + 6, tw, rowH), fmt);

            string locLine = string.IsNullOrEmpty(shot.RoomId) ? shot.Location : $"{shot.Location} · {shot.RoomId}";
            using (var mutedBrush = new SolidBrush(DarkTheme.Muted))
                g.DrawString(locLine, DarkTheme.SmallFont, mutedBrush, new RectangleF(tx, cardRect.Y + 6 + rowH, tw, rowH), fmt);

            string badge = shot.MemoryAttached
                ? $"{shot.PanelFeedKeys.Count} panels"
                : "OCR only";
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
