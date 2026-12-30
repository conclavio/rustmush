using System.Diagnostics;
using System.Drawing;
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

    private CancellationTokenSource? _cts;
    private bool _running;
    private bool _closePending;

    public string? SelectedRepoRoot =>
        string.IsNullOrWhiteSpace(_txtRepoRoot.Text) ? null : _txtRepoRoot.Text.Trim();

    public string? SelectedAssetVaultPath =>
        string.IsNullOrWhiteSpace(_txtAssetVault.Text) ? null : _txtAssetVault.Text.Trim();

    public BuildToolsDialog(string? initialRepoRoot, string? initialAssetVault, string? customCatalogPlayerPath = null)
    {
        _customCatalogPlayerPath = customCatalogPlayerPath;

        Text = "TacSim Shot — Worktree Assets & Build Tools";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(820, 650);
        ClientSize = new Size(900, 710);
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        ShowInTaskbar = false;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14),
            ColumnCount = 1,
            RowCount = 5
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 0: Paths
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 1: Worktree status
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 2: Actions (Import Assets + Compile Server/Clients)
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // 3: Live log
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 4: Bottom bar

        // ── 0. WORKTREE & VAULT PATHS ────────────────────────────────
        var pathsBox = MakeSection("WORKTREE & 3D ASSET VAULT", out var pathsBody);
        var pGrid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 2 };
        pGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _txtRepoRoot = DarkTheme.MakeTextBox("Path to rustmush worktree...");
        _txtRepoRoot.Dock = DockStyle.Fill;
        _txtRepoRoot.Margin = new Padding(6, 3, 6, 4);
        _txtRepoRoot.Text = ScreenCatalog.FindRepoRoot(initialRepoRoot) ?? initialRepoRoot ?? string.Empty;
        _txtRepoRoot.Leave += (_, _) => RefreshStatus();

        _btnBrowseRepo = DarkTheme.MakeButton("Browse...", width: 92);
        _btnBrowseRepo.Click += (_, _) => BrowseFolder(_txtRepoRoot, "Select rustmush repository / worktree root");

        _txtAssetVault = DarkTheme.MakeTextBox("Path to Unity Asset Store-5.x or 3D asset packs vault...");
        _txtAssetVault.Dock = DockStyle.Fill;
        _txtAssetVault.Margin = new Padding(6, 3, 6, 2);
        _txtAssetVault.Text = WorkspaceBuildTools.ResolveAssetVaultPath(initialAssetVault) ?? initialAssetVault ?? string.Empty;
        _txtAssetVault.Leave += (_, _) => RefreshStatus();

        _btnBrowseVault = DarkTheme.MakeButton("Browse...", width: 92);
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
        sGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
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

        var importRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        _btnImportAssets = DarkTheme.MakeButton("Import Unity Assets (Models, Textures & Shaders)", primary: true);
        _btnImportAssets.Padding = new Padding(12, 4, 12, 4);
        _btnImportAssets.Click += async (_, _) => await RunImportAssetsAsync();
        importRow.Controls.Add(_btnImportAssets);
        importRow.Controls.Add(new Label
        {
            Text = "Runs AssetPackImporter.ImportAllBatch headlessly into this worktree.",
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            AutoSize = true,
            Margin = new Padding(10, 9, 0, 0)
        });

        var sep = new Panel { Dock = DockStyle.Fill, Height = 1, BackColor = DarkTheme.Border, Margin = new Padding(0, 2, 0, 8) };

        var buildRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 2 };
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

        _btnBuildSelected = DarkTheme.MakeButton("Build Server & Unity Clients", primary: true);
        _btnBuildSelected.Padding = new Padding(14, 4, 14, 4);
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
            Padding = new Padding(10),
            Margin = new Padding(0, 0, 0, 8)
        };
        logBox.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, logBox.Width - 1, logBox.Height - 1);
        };

        var logLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        logLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        logLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        logLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _lblStatus = new Label
        {
            Text = "Ready. Import Unity assets once per worktree, then compile Server & Unity Clients.",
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

        logLayout.Controls.Add(_lblStatus, 0, 0);
        logLayout.Controls.Add(_progressBar, 0, 1);
        logLayout.Controls.Add(_txtLog, 0, 2);
        logBox.Controls.Add(logLayout);

        // ── 4. BOTTOM BUTTONS ────────────────────────────────────────
        var botBar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
        botBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        botBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _btnOpenLogs = DarkTheme.MakeButton("Open Unity Logs Folder");
        _btnOpenLogs.Click += (_, _) => OpenUnityLogsFolder();

        var rightBtns = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = new Padding(0) };
        _btnClose = DarkTheme.MakeButton("Close", width: 92);
        _btnClose.Click += (_, _) => Close();
        _btnCancelRun = DarkTheme.MakeButton("Cancel", danger: true, width: 98);
        _btnCancelRun.Visible = false;
        _btnCancelRun.Click += (_, _) => { _btnCancelRun.Enabled = false; _cts?.Cancel(); AppendLog("[cancel] Stopping build..."); };
        rightBtns.Controls.Add(_btnClose);
        rightBtns.Controls.Add(_btnCancelRun);

        botBar.Controls.Add(_btnOpenLogs, 0, 0);
        botBar.Controls.Add(rightBtns, 1, 0);

        root.Controls.Add(pathsBox, 0, 0);
        root.Controls.Add(statusBox, 0, 1);
        root.Controls.Add(actBox, 0, 2);
        root.Controls.Add(logBox, 0, 3);
        root.Controls.Add(botBar, 0, 4);

        Controls.Add(root);
        RefreshStatus();
    }

    private readonly string? _customCatalogPlayerPath;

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
        _txtRepoRoot.Enabled = !running;
        _btnBrowseRepo.Enabled = !running;
        _txtAssetVault.Enabled = !running;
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
        UpdateActionButtons();
    }

    private async Task RunImportAssetsAsync()
    {
        if (_running) return;
        string repo = _txtRepoRoot.Text.Trim();
        string vault = _txtAssetVault.Text.Trim();

        SetRunningUi(true);
        _txtLog.Clear();
        _lblStatus.ForeColor = DarkTheme.Accent;
        _lblStatus.Text = "Importing Unity 3D models, textures, and URP shaders into worktree...";
        _cts = new CancellationTokenSource();

        try
        {
            var log = new Progress<string>(m => SafeUi(() => AppendLog(m)));
            await WorkspaceBuildTools.ImportUnityAssetsAsync(repo, vault, log, _cts.Token);
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Success;
                _lblStatus.Text = "Unity 3D assets imported! Rebuild Unity Game Client / Catalog Player to bake them in.";
            }
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Warning;
                _lblStatus.Text = "Unity asset import cancelled.";
                AppendLog("Cancelled.");
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Danger;
                _lblStatus.Text = $"Asset import failed: {ex.Message}";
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
                RefreshStatus();
                if (_closePending) Close();
            }
        }
    }

    private async Task RunBuildSelectedAsync()
    {
        if (_running) return;
        string repo = _txtRepoRoot.Text.Trim();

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

            var log = new Progress<string>(m => SafeUi(() => AppendLog(m)));
            await WorkspaceBuildTools.RunBuildPlanAsync(plan, log, _cts.Token);
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Success;
                _lblStatus.Text = "Selected server & Unity builds succeeded!";
            }
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Warning;
                _lblStatus.Text = "Build cancelled.";
                AppendLog("Cancelled.");
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Danger;
                _lblStatus.Text = $"Build failed: {ex.Message}";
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
        ForeColor = DarkTheme.Text,
        Font = DarkTheme.UiFont,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(2, 5, 6, 4)
    };

    private static Label MakeStatusLabel() => new()
    {
        AutoSize = true,
        Font = DarkTheme.SmallBold,
        ForeColor = DarkTheme.Muted,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(2, 6, 4, 4)
    };

    private static CheckBox MakeCheck(string text, bool isChecked) => new()
    {
        Text = text,
        Checked = isChecked,
        ForeColor = DarkTheme.Text,
        Font = DarkTheme.SmallFont,
        AutoSize = true,
        Margin = new Padding(2, 5, 14, 4)
    };
}
