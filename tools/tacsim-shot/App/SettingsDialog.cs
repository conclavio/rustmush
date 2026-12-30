using System.Drawing;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// Modal dialog for editing global hotkey assignments (Capture, Undo, Record Video),
/// capture/analysis/clipboard/video options, root storage directory, and target game window filters.
/// </summary>
public sealed class SettingsDialog : Form
{
    private readonly HotkeyRecorderBox _captureHotkeyBox;
    private readonly HotkeyRecorderBox _recordHotkeyBox;
    private readonly HotkeyRecorderBox _replayHotkeyBox;
    private readonly HotkeyRecorderBox _undoHotkeyBox;
    private readonly ComboBox _cmbVideoFps;
    private readonly ComboBox _cmbReplaySeconds;
    private readonly CheckBox _chkMemory;
    private readonly CheckBox _chkOcr;
    private readonly CheckBox _chkToast;
    private readonly CheckBox _chkSound;
    private readonly CheckBox _chkFollow;
    private readonly CheckBox _chkAutoCopy;
    private readonly CheckBox _chkMinToTray;
    private readonly TextBox _txtRootDir;
    private readonly TextBox _txtRepoRoot;
    private readonly TextBox _txtProcess;
    private readonly TextBox _txtTitle;
    private readonly Label _lblError;

    public AppSettings ResultSettings { get; private set; }
    public string ResultRootDirectory { get; private set; }

    public SettingsDialog(AppSettings currentSettings, string currentRootDir)
    {
        ResultSettings = currentSettings.Clone();
        ResultRootDirectory = currentRootDir;

        Text = "TacSim Shot — Options & Hotkeys";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(585, 740);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18),
            ColumnCount = 1,
            RowCount = 5
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // 1. Hotkeys Section
        var hkGroup = CreateSectionPanel("GLOBAL HOTKEYS", out var hkBody);
        var hkGrid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3 };
        hkGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
        hkGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        hkGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _captureHotkeyBox = new HotkeyRecorderBox(currentSettings.CaptureHotkey, allowNone: false) { Dock = DockStyle.Fill, Margin = new Padding(4) };
        _recordHotkeyBox = new HotkeyRecorderBox(currentSettings.RecordHotkey, allowNone: true) { Dock = DockStyle.Fill, Margin = new Padding(4) };
        _replayHotkeyBox = new HotkeyRecorderBox(currentSettings.ReplayHotkey, allowNone: true) { Dock = DockStyle.Fill, Margin = new Padding(4) };
        _undoHotkeyBox = new HotkeyRecorderBox(currentSettings.UndoHotkey, allowNone: true) { Dock = DockStyle.Fill, Margin = new Padding(4) };

        var btnResetCap = DarkTheme.MakeButton("Default (F4)", width: 112);
        btnResetCap.Click += (_, _) => _captureHotkeyBox.HotkeySpec = "F4";

        var btnClearRec = DarkTheme.MakeButton("Disable", width: 112);
        btnClearRec.Click += (_, _) => _recordHotkeyBox.ClearHotkey();

        var btnClearReplay = DarkTheme.MakeButton("Disable", width: 112);
        btnClearReplay.Click += (_, _) => _replayHotkeyBox.ClearHotkey();

        var btnClearUndo = DarkTheme.MakeButton("Disable", width: 112);
        btnClearUndo.Click += (_, _) => _undoHotkeyBox.ClearHotkey();

        hkGrid.Controls.Add(MakeFieldLabel("Capture Screenshot:"), 0, 0);
        hkGrid.Controls.Add(_captureHotkeyBox, 1, 0);
        hkGrid.Controls.Add(btnResetCap, 2, 0);

        hkGrid.Controls.Add(MakeFieldLabel("Record / Stop Video:"), 0, 1);
        hkGrid.Controls.Add(_recordHotkeyBox, 1, 1);
        hkGrid.Controls.Add(btnClearRec, 2, 1);

        hkGrid.Controls.Add(MakeFieldLabel("Save Instant Replay:"), 0, 2);
        hkGrid.Controls.Add(_replayHotkeyBox, 1, 2);
        hkGrid.Controls.Add(btnClearReplay, 2, 2);

        hkGrid.Controls.Add(MakeFieldLabel("Undo Last Capture:"), 0, 3);
        hkGrid.Controls.Add(_undoHotkeyBox, 1, 3);
        hkGrid.Controls.Add(btnClearUndo, 2, 3);

        var hkHint = new Label
        {
            Text = "Click a box and press your key chord. TacSim binds F1–F3 and F5–F12; F4, Ctrl+Shift+F4 & Ctrl+Alt+F4 are free.",
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            AutoSize = true,
            Margin = new Padding(4, 6, 4, 2)
        };
        hkGrid.Controls.Add(hkHint, 0, 4);
        hkGrid.SetColumnSpan(hkHint, 3);
        hkBody.Controls.Add(hkGrid);

        // 2. Capture, Clipboard & Video Section
        var capGroup = CreateSectionPanel("CAPTURE, CLIPBOARD & VIDEO", out var capBody);
        var capFlow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
        capFlow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        capFlow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        _chkMemory = MakeCheck("Read live TacSim memory (Mono)", currentSettings.EnableMemory);
        _chkOcr = MakeCheck("Run local Windows OCR + CV", currentSettings.EnableOcr);
        _chkToast = MakeCheck("Show post-capture HUD toast", currentSettings.ShowToast);
        _chkSound = MakeCheck("Play audio chime on capture", currentSettings.PlaySound);
        _chkFollow = MakeCheck("Auto-select newly captured shots", currentSettings.FollowLatestShot);
        _chkAutoCopy = MakeCheck("Auto-copy last image to clipboard", currentSettings.AutoCopyToClipboard);
        _chkMinToTray = MakeCheck("Minimize to tray when closing", currentSettings.MinimizeToTrayOnClose);

        var fpsRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(4, 4, 4, 2) };
        fpsRow.Controls.Add(new Label
        {
            Text = "Video FPS:",
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.UiFont,
            AutoSize = true,
            Margin = new Padding(0, 5, 8, 0)
        });
        _cmbVideoFps = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.UiFont,
            Width = 86
        };
        _cmbVideoFps.Items.AddRange(["15", "24", "30", "60"]);
        string curFps = currentSettings.VideoFps.ToString();
        _cmbVideoFps.SelectedItem = _cmbVideoFps.Items.Contains(curFps) ? curFps : "24";
        fpsRow.Controls.Add(_cmbVideoFps);

        fpsRow.Controls.Add(new Label
        {
            Text = "Replay (s):",
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.UiFont,
            AutoSize = true,
            Margin = new Padding(10, 5, 6, 0)
        });
        _cmbReplaySeconds = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.UiFont,
            Width = 66
        };
        _cmbReplaySeconds.Items.AddRange(["10", "15", "20", "30"]);
        string curRep = currentSettings.ReplayBufferSeconds.ToString();
        _cmbReplaySeconds.SelectedItem = _cmbReplaySeconds.Items.Contains(curRep) ? curRep : "15";
        fpsRow.Controls.Add(_cmbReplaySeconds);

        capFlow.Controls.Add(_chkMemory, 0, 0);
        capFlow.Controls.Add(_chkOcr, 1, 0);
        capFlow.Controls.Add(_chkToast, 0, 1);
        capFlow.Controls.Add(_chkSound, 1, 1);
        capFlow.Controls.Add(_chkFollow, 0, 2);
        capFlow.Controls.Add(_chkAutoCopy, 1, 2);
        capFlow.Controls.Add(_chkMinToTray, 0, 3);
        capFlow.Controls.Add(fpsRow, 1, 3);
        capBody.Controls.Add(capFlow);

        // 3. Storage & Target Section
        var tgtGroup = CreateSectionPanel("STORAGE & TARGET WINDOW", out var tgtBody);
        var tgtGrid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3 };
        tgtGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        tgtGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        tgtGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _txtRootDir = DarkTheme.MakeTextBox();
        _txtRootDir.Text = currentRootDir;
        _txtRootDir.Dock = DockStyle.Fill;
        _txtRootDir.Margin = new Padding(4);

        var btnBrowse = DarkTheme.MakeButton("Browse...", width: 92);
        btnBrowse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "Select root directory for TacSim screenshot sessions",
                SelectedPath = Directory.Exists(_txtRootDir.Text) ? _txtRootDir.Text : currentRootDir,
                UseDescriptionForTitle = true
            };
            if (dlg.ShowDialog(this) == DialogResult.OK)
                _txtRootDir.Text = dlg.SelectedPath;
        };

        _txtRepoRoot = DarkTheme.MakeTextBox("(auto-detect rustmush checkout)");
        _txtRepoRoot.Text = currentSettings.RepoRootPath ?? string.Empty;
        _txtRepoRoot.Dock = DockStyle.Fill;
        _txtRepoRoot.Margin = new Padding(4);

        var btnBrowseRepo = DarkTheme.MakeButton("Browse...", width: 92);
        btnBrowseRepo.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "Select rustmush repository / worktree root for Screen Catalog captures",
                SelectedPath = Directory.Exists(_txtRepoRoot.Text) ? _txtRepoRoot.Text : Directory.GetCurrentDirectory(),
                UseDescriptionForTitle = true
            };
            if (dlg.ShowDialog(this) == DialogResult.OK)
                _txtRepoRoot.Text = dlg.SelectedPath;
        };

        _txtProcess = DarkTheme.MakeTextBox("RustMUSH_TacSim");
        _txtProcess.Text = currentSettings.ProcessName;
        _txtProcess.Dock = DockStyle.Fill;
        _txtProcess.Margin = new Padding(4);

        _txtTitle = DarkTheme.MakeTextBox("TacSim 3D");
        _txtTitle.Text = currentSettings.WindowTitleFilter;
        _txtTitle.Dock = DockStyle.Fill;
        _txtTitle.Margin = new Padding(4);

        tgtGrid.Controls.Add(MakeFieldLabel("Sessions Root Folder:"), 0, 0);
        tgtGrid.Controls.Add(_txtRootDir, 1, 0);
        tgtGrid.Controls.Add(btnBrowse, 2, 0);

        tgtGrid.Controls.Add(MakeFieldLabel("Repo / Catalog Path:"), 0, 1);
        tgtGrid.Controls.Add(_txtRepoRoot, 1, 1);
        tgtGrid.Controls.Add(btnBrowseRepo, 2, 1);

        tgtGrid.Controls.Add(MakeFieldLabel("Target Process Name:"), 0, 2);
        tgtGrid.Controls.Add(_txtProcess, 1, 2);
        tgtGrid.SetColumnSpan(_txtProcess, 2);

        tgtGrid.Controls.Add(MakeFieldLabel("Fallback Window Title:"), 0, 3);
        tgtGrid.Controls.Add(_txtTitle, 1, 3);
        tgtGrid.SetColumnSpan(_txtTitle, 2);
        tgtBody.Controls.Add(tgtGrid);

        // 4. Error Banner
        _lblError = new Label
        {
            ForeColor = DarkTheme.Danger,
            Font = DarkTheme.SmallBold,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.BottomLeft
        };

        // 5. Action Buttons
        var btnBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 8, 0, 0)
        };
        var btnSave = DarkTheme.MakeButton("Save & Apply", primary: true, width: 130);
        var btnCancel = DarkTheme.MakeButton("Cancel", width: 96);
        btnSave.Click += (_, _) => OnSaveClicked();
        btnCancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        btnBar.Controls.Add(btnSave);
        btnBar.Controls.Add(btnCancel);

        root.Controls.Add(hkGroup, 0, 0);
        root.Controls.Add(capGroup, 0, 1);
        root.Controls.Add(tgtGroup, 0, 2);
        root.Controls.Add(_lblError, 0, 3);
        root.Controls.Add(btnBar, 0, 4);

        Controls.Add(root);
        CancelButton = btnCancel;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTheme.EnableDarkTitleBar(this);
    }

    private void OnSaveClicked()
    {
        _lblError.Text = string.Empty;

        if (!HotkeyParser.TryParse(_captureHotkeyBox.HotkeySpec, out var cap, out string? capErr) || cap == null)
        {
            _lblError.Text = $"Invalid capture hotkey: {capErr}";
            return;
        }

        string recSpec = ValidateOptionalHotkey(_recordHotkeyBox.HotkeySpec, "record", out var rec, out string? recErr);
        if (recErr != null) { _lblError.Text = recErr; return; }

        string replaySpec = ValidateOptionalHotkey(_replayHotkeyBox.HotkeySpec, "instant replay", out var rep, out string? repErr);
        if (repErr != null) { _lblError.Text = repErr; return; }

        string undoSpec = ValidateOptionalHotkey(_undoHotkeyBox.HotkeySpec, "undo", out var undo, out string? undoErr);
        if (undoErr != null) { _lblError.Text = undoErr; return; }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { cap.CanonicalName };
        if (rec != null && !used.Add(rec.CanonicalName))
        {
            _lblError.Text = "Record Video hotkey must be different from Capture hotkey.";
            return;
        }
        if (rep != null && !used.Add(rep.CanonicalName))
        {
            _lblError.Text = "Instant Replay hotkey must be different from Capture and Record Video hotkeys.";
            return;
        }
        if (undo != null && !used.Add(undo.CanonicalName))
        {
            _lblError.Text = "Undo hotkey must be different from Capture, Record, and Replay hotkeys.";
            return;
        }

        string rootDir = _txtRootDir.Text.Trim();
        if (string.IsNullOrWhiteSpace(rootDir))
        {
            _lblError.Text = "Sessions root folder cannot be empty.";
            return;
        }

        int fps = int.TryParse(_cmbVideoFps.SelectedItem?.ToString(), out int parsedFps) ? parsedFps : 24;
        int replaySec = int.TryParse(_cmbReplaySeconds.SelectedItem?.ToString(), out int parsedRep) ? parsedRep : 15;

        ResultSettings = new AppSettings
        {
            CaptureHotkey = cap.CanonicalName,
            RecordHotkey = recSpec,
            ReplayHotkey = replaySpec,
            ReplayBufferSeconds = Math.Clamp(replaySec, 5, 60),
            AutoSnapDebounceMs = ResultSettings.AutoSnapDebounceMs,
            UndoHotkey = undoSpec,
            VideoFps = Math.Clamp(fps, 5, 60),
            EnableMemory = _chkMemory.Checked,
            EnableOcr = _chkOcr.Checked,
            ShowToast = _chkToast.Checked,
            PlaySound = _chkSound.Checked,
            FollowLatestShot = _chkFollow.Checked,
            AutoCopyToClipboard = _chkAutoCopy.Checked,
            MinimizeToTrayOnClose = _chkMinToTray.Checked,
            ProcessName = string.IsNullOrWhiteSpace(_txtProcess.Text) ? "RustMUSH_TacSim" : _txtProcess.Text.Trim(),
            WindowTitleFilter = string.IsNullOrWhiteSpace(_txtTitle.Text) ? "TacSim 3D" : _txtTitle.Text.Trim(),
            LastSessionFolder = ResultSettings.LastSessionFolder,
            RepoRootPath = string.IsNullOrWhiteSpace(_txtRepoRoot.Text) ? null : _txtRepoRoot.Text.Trim(),
            CatalogPlayerPath = ResultSettings.CatalogPlayerPath,
            AssetVaultPath = ResultSettings.AssetVaultPath,
            ManualCaptureSource = ResultSettings.ManualCaptureSource,
            WebBridgePort = ResultSettings.WebBridgePort
        };
        ResultRootDirectory = Path.GetFullPath(rootDir);

        DialogResult = DialogResult.OK;
        Close();
    }

    private static string ValidateOptionalHotkey(string spec, string label, out HotkeyBinding? binding, out string? error)
    {
        binding = null;
        error = null;
        if (string.IsNullOrWhiteSpace(spec) || spec.Equals("none", StringComparison.OrdinalIgnoreCase))
            return "none";

        if (!HotkeyParser.TryParse(spec, out binding, out string? err) || binding == null)
        {
            error = $"Invalid {label} hotkey: {err}";
            return spec;
        }
        return binding.CanonicalName;
    }

    private static Panel CreateSectionPanel(string title, out Panel bodyPanel)
    {
        var outer = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(12, 10, 12, 10),
            Margin = new Padding(0, 0, 0, 12)
        };
        outer.Paint += (s, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, outer.Width - 1, outer.Height - 1);
        };

        var stack = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1 };
        var lbl = new Label
        {
            Text = title,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Margin = new Padding(2, 0, 0, 6)
        };
        bodyPanel = new Panel { Dock = DockStyle.Fill, AutoSize = true };
        stack.Controls.Add(lbl, 0, 0);
        stack.Controls.Add(bodyPanel, 0, 1);
        outer.Controls.Add(stack);
        return outer;
    }

    private static Label MakeFieldLabel(string text) => new()
    {
        Text = text,
        ForeColor = DarkTheme.Text,
        Font = DarkTheme.UiFont,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(2, 6, 8, 6)
    };

    private static CheckBox MakeCheck(string text, bool isChecked) => new()
    {
        Text = text,
        Checked = isChecked,
        ForeColor = DarkTheme.Text,
        Font = DarkTheme.UiFont,
        AutoSize = true,
        Margin = new Padding(4, 5, 8, 5)
    };
}
