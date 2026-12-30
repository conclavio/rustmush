using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using TacSimShot.Catalog;

namespace TacSimShot.App;

/// <summary>
/// Worktree utility dialog for:
/// 1) Importing Unity 3D asset packs (models, textures, URP shaders) into the worktree.
/// 2) Compiling the Rust game server (<c>mushd</c>), Unity standalone game client (<c>RustMUSH_TacSim.exe</c>),
///    and Option 2 standalone catalog player (<c>TacSimCatalogRunner.exe</c>).
/// </summary>
public sealed class BuildToolsDialog : Form
{
    private const int MaxLogChars = 220_000;
    private const int TrimLogToChars = 160_000;

    private readonly TableLayoutPanel _root;
    private readonly TextBox _txtRepoRoot;
    private readonly Button _btnBrowseRepo;
    private readonly TextBox _txtAssetVault;
    private readonly Button _btnBrowseVault;

    private readonly Label _lblAssetsStatus;
    private readonly Label _lblServerStatus;
    private readonly Label _lblClientStatus;
    private readonly Label _lblCatalogPlayerStatus;

    private readonly Button _btnImportAssets;
    private readonly CheckBox _chkBuildServer;
    private readonly CheckBox _chkReleaseServer;
    private readonly CheckBox _chkBuildClient;
    private readonly CheckBox _chkBuildCatalogPlayer;
    private readonly CheckBox _chkAllowGraybox;
    private readonly Button _btnBuildSelected;

    private readonly ProgressBar _progressBar;
    private readonly Label _lblStatus;
    private readonly TextBox _txtLog;
    private readonly Button _btnOpenLogs;
    private readonly Button _btnCancelRun;
    private readonly Button _btnClose;

    private readonly ConcurrentQueue<string> _pendingLogLines = new();
    private readonly System.Windows.Forms.Timer _logFlushTimer;
    private readonly string? _customCatalogPlayerPath;

    private CancellationTokenSource? _cts;
    private bool _running;
    private bool _closePending;

    public string? SelectedRepoRoot =>
        string.IsNullOrWhiteSpace(_txtRepoRoot.Text) ? null : _txtRepoRoot.Text.Trim();

    public string? SelectedAssetVaultPath =>
        string.IsNullOrWhiteSpace(_txtAssetVault.Text) ? null : _txtAssetVault.Text.Trim();

    private int S(int px) => (int)Math.Round(px * Math.Max(1.0, DeviceDpi / 96.0));

    public BuildToolsDialog(string? initialRepoRoot, string? initialAssetVault, string? customCatalogPlayerPath = null)
    {
        _customCatalogPlayerPath = customCatalogPlayerPath;

        Text = "TacSim Shot — Worktree Assets & Build Tools";
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;

        _root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(S(14)),
            ColumnCount = 1,
            RowCount = 5
        };
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 0: Paths
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 1: Worktree status
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 2: Actions (Import Assets + Compile Server/Clients)
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // 3: Live log
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 4: Bottom bar

        // ── 0. WORKTREE & VAULT PATHS ────────────────────────────────
        var pathsBox = MakeSection("WORKTREE & 3D ASSET VAULT", out var pathsBody);
        var pGrid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 2 };
        pGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _txtRepoRoot = DarkTheme.MakeTextBox("Path to rustmush worktree...");
        _txtRepoRoot.Dock = DockStyle.Fill;
        _txtRepoRoot.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _txtRepoRoot.Margin = new Padding(S(6), S(3), S(6), S(4));
        _txtRepoRoot.Text = ScreenCatalog.FindRepoRoot(initialRepoRoot) ?? initialRepoRoot ?? string.Empty;
        _txtRepoRoot.Leave += (_, _) => RefreshStatus();

        _btnBrowseRepo = MakeScaledButton("Browse...", minWidth: 96);
        _btnBrowseRepo.Margin = new Padding(S(4), S(2), 0, S(4));
        _btnBrowseRepo.Click += (_, _) => BrowseFolder(_txtRepoRoot, "Select rustmush repository / worktree root");

        _txtAssetVault = DarkTheme.MakeTextBox("Path to local 3D asset packs vault (e.g. C:\\Users\\faeni\\3d_assets)...");
        _txtAssetVault.Dock = DockStyle.Fill;
        _txtAssetVault.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _txtAssetVault.Margin = new Padding(S(6), S(3), S(6), S(2));
        _txtAssetVault.Text = WorkspaceBuildTools.ResolveAssetVaultPath(initialAssetVault)
            ?? initialAssetVault
            ?? WorkspaceBuildTools.DefaultAssetVaultPath;
        _txtAssetVault.Leave += (_, _) => RefreshStatus();

        _btnBrowseVault = MakeScaledButton("Browse...", minWidth: 96);
        _btnBrowseVault.Margin = new Padding(S(4), S(2), 0, S(2));
        _btnBrowseVault.Click += (_, _) => BrowseFolder(_txtAssetVault, "Select local 3D asset vault folder (.unitypackage root)");

        pGrid.Controls.Add(MakeLabel("Repo / Worktree:"), 0, 0);
        pGrid.Controls.Add(_txtRepoRoot, 1, 0);
        pGrid.Controls.Add(_btnBrowseRepo, 2, 0);

        pGrid.Controls.Add(MakeLabel("3D Asset Vault:"), 0, 1);
        pGrid.Controls.Add(_txtAssetVault, 1, 1);
        pGrid.Controls.Add(_btnBrowseVault, 2, 1);
        pathsBody.Controls.Add(pGrid);

        // ── 1. WORKTREE BUILD STATUS ─────────────────────────────────
        var statusBox = MakeSection("WORKTREE STATUS", out var statusBody);
        var sGrid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 4 };
        sGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        sGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _lblAssetsStatus = MakeStatusLabel();
        _lblServerStatus = MakeStatusLabel();
        _lblClientStatus = MakeStatusLabel();
        _lblCatalogPlayerStatus = MakeStatusLabel();

        sGrid.Controls.Add(MakeLabel("Unity 3D Assets:"), 0, 0);
        sGrid.Controls.Add(_lblAssetsStatus, 1, 0);
        sGrid.Controls.Add(MakeLabel("Rust Server (mushd):"), 0, 1);
        sGrid.Controls.Add(_lblServerStatus, 1, 1);
        sGrid.Controls.Add(MakeLabel("Unity Game Client:"), 0, 2);
        sGrid.Controls.Add(_lblClientStatus, 1, 2);
        sGrid.Controls.Add(MakeLabel("Catalog Player (Opt 2):"), 0, 3);
        sGrid.Controls.Add(_lblCatalogPlayerStatus, 1, 3);
        statusBody.Controls.Add(sGrid);

        // ── 2. ACTIONS: IMPORT ASSETS + COMPILE SERVER & CLIENTS ─────
        var actBox = MakeSection("UTILITY ACTIONS", out var actBody);
        var actLayout = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, RowCount = 3 };
        actLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var importRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 0, 0, S(8))
        };
        _btnImportAssets = MakeScaledButton("Import Unity Assets (Models, Textures & Shaders)", primary: true);
        _btnImportAssets.Padding = new Padding(S(12), S(5), S(12), S(5));
        _btnImportAssets.Margin = new Padding(0, 0, S(10), S(4));
        _btnImportAssets.Click += async (_, _) => await RunImportAssetsAsync();
        importRow.Controls.Add(_btnImportAssets);
        importRow.Controls.Add(new Label
        {
            Text = "Runs AssetPackImporter.ImportAllBatch headlessly into this worktree.",
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            AutoSize = true,
            Margin = new Padding(0, S(9), 0, S(4))
        });

        var sep = new Panel { Dock = DockStyle.Fill, Height = 1, BackColor = DarkTheme.Border, Margin = new Padding(0, S(2), 0, S(8)) };

        var buildRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1 };
        buildRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buildRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var checksFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0) };
        _chkBuildServer = MakeCheck("Rust Server (mushd)", true);
        _chkReleaseServer = MakeCheck("Release (-r)", true);
        _chkBuildClient = MakeCheck("Unity Game Client (RustMUSH_TacSim.exe)", true);
        _chkBuildCatalogPlayer = MakeCheck("Catalog Player (TacSimCatalogRunner.exe)", true);
        _chkAllowGraybox = MakeCheck("Allow graybox if assets missing", false);

        _chkBuildServer.CheckedChanged += (_, _) => { _chkReleaseServer.Enabled = _chkBuildServer.Checked && !_running; UpdateActionButtons(); };
        _chkBuildClient.CheckedChanged += (_, _) => UpdateActionButtons();
        _chkBuildCatalogPlayer.CheckedChanged += (_, _) => UpdateActionButtons();
        checksFlow.Controls.AddRange([_chkBuildServer, _chkReleaseServer, _chkBuildClient, _chkBuildCatalogPlayer, _chkAllowGraybox]);

        _btnBuildSelected = MakeScaledButton("Build Server & Unity Clients", primary: true);
        _btnBuildSelected.Padding = new Padding(S(14), S(5), S(14), S(5));
        _btnBuildSelected.Margin = new Padding(S(10), S(2), 0, 0);
        _btnBuildSelected.Anchor = AnchorStyles.Right | AnchorStyles.Top;
        _btnBuildSelected.Click += async (_, _) => await RunBuildSelectedAsync();

        buildRow.Controls.Add(checksFlow, 0, 0);
        buildRow.Controls.Add(_btnBuildSelected, 1, 0);

        actLayout.Controls.Add(importRow, 0, 0);
        actLayout.Controls.Add(sep, 0, 1);
        actLayout.Controls.Add(buildRow, 0, 2);
        actBody.Controls.Add(actLayout);

        // ── 3. LIVE CONSOLE LOG ──────────────────────────────────────
        var logBox = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(S(10)),
            Margin = new Padding(0, 0, 0, S(8)),
            MinimumSize = new Size(0, S(120))
        };
        logBox.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, logBox.Width - 1, logBox.Height - 1);
        };

        var logLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        logLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        logLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        logLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        logLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _lblStatus = new Label
        {
            Text = "Ready. Import Unity assets once per worktree, then compile Server & Unity Clients.",
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, S(6))
        };

        _progressBar = new ProgressBar
        {
            Dock = DockStyle.Fill,
            Height = S(14),
            Style = ProgressBarStyle.Continuous,
            Value = 0,
            Margin = new Padding(0, 0, 0, S(8))
        };

        _txtLog = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            WordWrap = false,
            ScrollBars = ScrollBars.Both,
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.Bg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = DarkTheme.MonoFont
        };

        logLayout.Controls.Add(_lblStatus, 0, 0);
        logLayout.Controls.Add(_progressBar, 0, 1);
        logLayout.Controls.Add(_txtLog, 0, 2);
        logBox.Controls.Add(logLayout);

        // ── 4. BOTTOM BUTTONS ────────────────────────────────────────
        var botBar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0) };
        botBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        botBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _btnOpenLogs = MakeScaledButton("Open Unity Logs Folder");
        _btnOpenLogs.Margin = new Padding(0);
        _btnOpenLogs.Click += (_, _) => OpenUnityLogsFolder();

        var rightBtns = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = new Padding(0)
        };
        _btnClose = MakeScaledButton("Close", minWidth: 92);
        _btnClose.Margin = new Padding(S(6), 0, 0, 0);
        _btnClose.Click += (_, _) => Close();
        _btnCancelRun = MakeScaledButton("Cancel", danger: true, minWidth: 96);
        _btnCancelRun.Margin = new Padding(S(6), 0, 0, 0);
        _btnCancelRun.Visible = false;
        _btnCancelRun.Click += (_, _) =>
        {
            _btnCancelRun.Enabled = false;
            _cts?.Cancel();
            EnqueueLog("[cancel] Stopping build...");
            FlushLogQueue();
        };
        rightBtns.Controls.Add(_btnClose);
        rightBtns.Controls.Add(_btnCancelRun);

        botBar.Controls.Add(_btnOpenLogs, 0, 0);
        botBar.Controls.Add(rightBtns, 1, 0);

        _root.Controls.Add(pathsBox, 0, 0);
        _root.Controls.Add(statusBox, 0, 1);
        _root.Controls.Add(actBox, 0, 2);
        _root.Controls.Add(logBox, 0, 3);
        _root.Controls.Add(botBar, 0, 4);

        Controls.Add(_root);

        _logFlushTimer = new System.Windows.Forms.Timer { Interval = 100 };
        _logFlushTimer.Tick += (_, _) => FlushLogQueue();

        // Set DPI-aware initial size; refined in OnLoad once monitor working area is known
        MinimumSize = new Size(S(820), S(560));
        ClientSize = new Size(S(960), S(740));

        RefreshStatus();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTheme.EnableDarkTitleBar(this);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ApplyDpiFitSize();
    }

    private void ApplyDpiFitSize()
    {
        Rectangle area = (Owner != null ? Screen.FromControl(Owner) : Screen.FromControl(this)).WorkingArea;
        int maxW = Math.Max(S(640), area.Width - S(40));
        int maxH = Math.Max(S(500), area.Height - S(40));

        _root.PerformLayout();
        int desiredW = Math.Min(maxW, Math.Max(S(960), _root.GetPreferredSize(new Size(maxW, 0)).Width + S(24)));
        int prefH = _root.GetPreferredSize(new Size(desiredW, 0)).Height;
        int desiredH = Math.Min(maxH, Math.Max(S(740), prefH + S(120)));

        MinimumSize = new Size(Math.Min(S(820), maxW), Math.Min(S(560), maxH));
        ClientSize = new Size(desiredW, desiredH);

        // Center within Owner or working area and clamp so bottom/right edges are never off-screen
        int left = Owner != null
            ? Owner.Left + (Owner.Width - Width) / 2
            : area.Left + (area.Width - Width) / 2;
        int top = Owner != null
            ? Owner.Top + (Owner.Height - Height) / 2
            : area.Top + (area.Height - Height) / 2;

        Location = new Point(
            Math.Clamp(left, area.Left, Math.Max(area.Left, area.Right - Width)),
            Math.Clamp(top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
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
            var res = MessageBox.Show(this, "A build or asset import is running. Cancel it and close once it stops?", "Cancel Operation", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            e.Cancel = true;
            if (res == DialogResult.Yes)
            {
                _closePending = true;
                _btnClose.Enabled = false;
                _btnCancelRun.Enabled = false;
                _cts?.Cancel();
            }
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _logFlushTimer.Stop();
            _logFlushTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private void BrowseFolder(TextBox target, string description)
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = description,
            SelectedPath = Directory.Exists(target.Text) ? target.Text : Directory.GetCurrentDirectory(),
            UseDescriptionForTitle = true
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            target.Text = dlg.SelectedPath;
            RefreshStatus();
        }
    }

    private void RefreshStatus()
    {
        string repo = _txtRepoRoot.Text.Trim();
        var st = WorkspaceBuildTools.InspectStatus(repo, _customCatalogPlayerPath);

        _lblAssetsStatus.Text = (st.AssetsImported ? "● " : "○ ") + st.AssetsSummary;
        _lblAssetsStatus.ForeColor = st.AssetsImported ? DarkTheme.Success : DarkTheme.Warning;

        _lblServerStatus.Text = st.ServerExePath != null
            ? $"● Built ({Path.GetRelativePath(repo, st.ServerExePath)}, {st.ServerBuiltUtc?.ToLocalTime():yyyy-MM-dd HH:mm})"
            : "○ Not built yet";
        _lblServerStatus.ForeColor = st.ServerExePath != null ? DarkTheme.Success : DarkTheme.Muted;

        _lblClientStatus.Text = st.UnityClientExePath != null
            ? $"● Built ({Path.GetFileName(st.UnityClientExePath)}, {st.UnityClientBuiltUtc?.ToLocalTime():yyyy-MM-dd HH:mm})"
            : "○ Not built yet";
        _lblClientStatus.ForeColor = st.UnityClientExePath != null ? DarkTheme.Success : DarkTheme.Muted;

        if (st.CatalogPlayerExePath != null)
        {
            string info = st.CatalogPlayerInfo != null
                ? $"{(st.CatalogPlayerInfo.ModelsImported ? "bought 3D models" : "graybox")}, commit {st.CatalogPlayerInfo.Commit ?? "?"}"
                : "ready";
            _lblCatalogPlayerStatus.Text = $"● Built ({Path.GetFileName(st.CatalogPlayerExePath)} — {info})";
            _lblCatalogPlayerStatus.ForeColor = st.CatalogPlayerInfo?.ModelsImported == true ? DarkTheme.Success : DarkTheme.Accent;
        }
        else
        {
            _lblCatalogPlayerStatus.Text = "○ Not built yet";
            _lblCatalogPlayerStatus.ForeColor = DarkTheme.Muted;
        }

        UpdateActionButtons();
    }

    private void UpdateActionButtons()
    {
        bool validRepo = ScreenCatalog.IsValidRepoRoot(_txtRepoRoot.Text.Trim());
        bool validVault = !string.IsNullOrWhiteSpace(_txtAssetVault.Text) && Directory.Exists(_txtAssetVault.Text.Trim());
        bool anyBuildSelected = _chkBuildServer.Checked || _chkBuildClient.Checked || _chkBuildCatalogPlayer.Checked;

        _btnImportAssets.Enabled = !_running && validRepo && validVault;
        _btnBuildSelected.Enabled = !_running && validRepo && anyBuildSelected;
    }

    private void SetRunningUi(bool running)
    {
        _running = running;
        _txtRepoRoot.ReadOnly = running;
        _txtRepoRoot.ForeColor = running ? DarkTheme.Muted : DarkTheme.Text;
        _btnBrowseRepo.Enabled = !running;
        _txtAssetVault.ReadOnly = running;
        _txtAssetVault.ForeColor = running ? DarkTheme.Muted : DarkTheme.Text;
        _btnBrowseVault.Enabled = !running;
        _chkBuildServer.Enabled = !running;
        _chkReleaseServer.Enabled = !running && _chkBuildServer.Checked;
        _chkBuildClient.Enabled = !running;
        _chkBuildCatalogPlayer.Enabled = !running;
        _chkAllowGraybox.Enabled = !running;
        _btnCancelRun.Visible = running;
        _btnCancelRun.Enabled = running;
        _progressBar.Style = running ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
        _progressBar.Value = running ? 30 : 0;
        if (running) _logFlushTimer.Start();
        else _logFlushTimer.Stop();
        UpdateActionButtons();
    }

    private async Task RunImportAssetsAsync()
    {
        if (_running) return;
        string repo = _txtRepoRoot.Text.Trim();
        string vault = _txtAssetVault.Text.Trim();

        while (_pendingLogLines.TryDequeue(out _)) { }
        SetRunningUi(true);
        _txtLog.Clear();
        _lblStatus.ForeColor = DarkTheme.Accent;
        _lblStatus.Text = "Importing Unity 3D models, textures, and URP shaders into worktree...";
        _cts = new CancellationTokenSource();

        try
        {
            var log = new DirectProgress(EnqueueLog);
            await WorkspaceBuildTools.ImportUnityAssetsAsync(repo, vault, log, _cts.Token);
            FlushLogQueue();
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Success;
                _lblStatus.Text = "Unity 3D assets imported! Rebuild Unity Game Client / Catalog Player to bake them in.";
            }
        }
        catch (OperationCanceledException)
        {
            FlushLogQueue();
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Warning;
                _lblStatus.Text = "Unity asset import cancelled.";
                EnqueueLog("Cancelled.");
                FlushLogQueue();
            }
        }
        catch (Exception ex)
        {
            FlushLogQueue();
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Danger;
                _lblStatus.Text = $"Asset import failed: {ex.Message}";
                EnqueueLog($"ERROR: {ex.Message}");
                FlushLogQueue();
            }
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            if (!IsDisposed)
            {
                FlushLogQueue();
                SetRunningUi(false);
                RefreshStatus();
                if (_closePending) Close();
            }
        }
    }

    private async Task RunBuildSelectedAsync()
    {
        if (_running) return;
        string repo = _txtRepoRoot.Text.Trim();

        while (_pendingLogLines.TryDequeue(out _)) { }
        SetRunningUi(true);
        _txtLog.Clear();
        _lblStatus.ForeColor = DarkTheme.Accent;
        _lblStatus.Text = "Compiling selected server and Unity client targets...";
        _cts = new CancellationTokenSource();

        try
        {
            var plan = new WorkspaceBuildPlan(
                RepoRoot: repo,
                ImportUnityAssets: false,
                AssetVaultPath: _txtAssetVault.Text.Trim(),
                BuildRustServer: _chkBuildServer.Checked,
                ReleaseServer: _chkReleaseServer.Checked,
                BuildUnityClient: _chkBuildClient.Checked,
                BuildCatalogPlayer: _chkBuildCatalogPlayer.Checked,
                CustomCatalogPlayerPath: _customCatalogPlayerPath,
                AllowGraybox: _chkAllowGraybox.Checked);

            var log = new DirectProgress(EnqueueLog);
            await WorkspaceBuildTools.RunBuildPlanAsync(plan, log, _cts.Token);
            FlushLogQueue();
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Success;
                _lblStatus.Text = "Selected server & Unity builds succeeded!";
            }
        }
        catch (OperationCanceledException)
        {
            FlushLogQueue();
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Warning;
                _lblStatus.Text = "Build cancelled.";
                EnqueueLog("Cancelled.");
                FlushLogQueue();
            }
        }
        catch (Exception ex)
        {
            FlushLogQueue();
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Danger;
                _lblStatus.Text = $"Build failed: {ex.Message}";
                EnqueueLog($"ERROR: {ex.Message}");
                FlushLogQueue();
            }
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            if (!IsDisposed)
            {
                FlushLogQueue();
                SetRunningUi(false);
                RefreshStatus();
                if (_closePending) Close();
            }
        }
    }

    private void OpenUnityLogsFolder()
    {
        string repo = _txtRepoRoot.Text.Trim();
        string logsDir = Path.Combine(repo, "unity", "Logs");
        Directory.CreateDirectory(logsDir);
        try { Process.Start(new ProcessStartInfo(logsDir) { UseShellExecute = true }); }
        catch { }
    }

    private sealed class DirectProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    private void EnqueueLog(string line)
    {
        if (string.IsNullOrEmpty(line)) return;
        _pendingLogLines.Enqueue($"[{DateTime.Now:HH:mm:ss}] {line}");
    }

    private void FlushLogQueue()
    {
        if (IsDisposed || Disposing || !IsHandleCreated) return;
        if (_pendingLogLines.IsEmpty) return;

        var sb = new StringBuilder();
        while (_pendingLogLines.TryDequeue(out string? line))
        {
            if (sb.Length > 0 || _txtLog.TextLength > 0)
                sb.AppendLine();
            sb.Append(line);
        }
        if (sb.Length == 0) return;

        if (_txtLog.TextLength + sb.Length > MaxLogChars)
        {
            string combined = _txtLog.Text + sb;
            int cut = Math.Max(0, combined.Length - TrimLogToChars);
            int nl = combined.IndexOf('\n', cut);
            string kept = nl >= 0 ? combined[(nl + 1)..] : combined[cut..];
            _txtLog.Text = kept;
            _txtLog.SelectionStart = _txtLog.TextLength;
            _txtLog.ScrollToCaret();
        }
        else
        {
            _txtLog.AppendText(sb.ToString());
        }
    }

    private Button MakeScaledButton(string text, bool primary = false, bool danger = false, int minWidth = 0)
    {
        var btn = DarkTheme.MakeButton(text, primary: primary, danger: danger, width: 0);
        btn.MinimumSize = new Size(minWidth > 0 ? S(minWidth) : 0, S(34));
        btn.Padding = new Padding(S(10), S(4), S(10), S(4));
        return btn;
    }

    private Panel MakeSection(string title, out Panel body)
    {
        var outer = new Panel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(S(10), S(8), S(10), S(8)),
            Margin = new Padding(0, 0, 0, S(10))
        };
        outer.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, outer.Width - 1, outer.Height - 1);
        };
        var stack = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1 };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stack.Controls.Add(new Label
        {
            Text = title,
            UseMnemonic = false,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Margin = new Padding(S(2), 0, 0, S(5))
        }, 0, 0);
        body = new Panel { Dock = DockStyle.Fill, AutoSize = true };
        stack.Controls.Add(body, 0, 1);
        outer.Controls.Add(stack);
        return outer;
    }

    private Label MakeLabel(string text) => new()
    {
        Text = text,
        UseMnemonic = false,
        ForeColor = DarkTheme.Text,
        Font = DarkTheme.UiFont,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(S(2), S(5), S(8), S(4))
    };

    private Label MakeStatusLabel() => new()
    {
        UseMnemonic = false,
        AutoSize = true,
        Font = DarkTheme.SmallBold,
        ForeColor = DarkTheme.Muted,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(S(2), S(6), S(4), S(4))
    };

    private CheckBox MakeCheck(string text, bool isChecked)
    {
        var cb = DarkTheme.MakeCheckBox(text, isChecked, DarkTheme.SmallFont);
        cb.Margin = new Padding(S(2), S(5), S(14), S(4));
        return cb;
    }
}
