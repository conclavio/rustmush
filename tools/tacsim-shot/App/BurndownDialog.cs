using System.Drawing;
using TacSimShot.Audit;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// Redesign Burndown Dashboard &amp; Baseline Lock dialog showing KPI deltas (QA Health, Contrast,
/// Style DNA, Gameplay Chrome, Approved Triage progress) against a pinned baseline session plus
/// an Approved-screen regression gate.
/// </summary>
public sealed class BurndownDialog : Form
{
    private readonly SessionManager _manager;
    private readonly SessionStore _currentStore;
    private readonly string? _repoRootPath;
    private BurndownReport? _report;
    private int _evalVersion;
    private bool _suppressComboEval;

    private readonly ComboBox _cmbBaseline;
    private readonly Label _lblPinnedStatus;
    private readonly Label _lblScoreboard;
    private readonly Label _lblGateBadge;
    private readonly ProgressBar _prgApproved;
    private readonly ListView _lvRegressions;
    private readonly TextBox _txtMarkdown;

    private int S(int px) => DarkTheme.S(this, px);

    public BurndownDialog(SessionManager manager, SessionStore currentStore, string? repoRootPath)
    {
        _manager = manager;
        _currentStore = currentStore;
        _repoRootPath = repoRootPath;

        Text = $"Redesign Burndown & Baseline Gate — {currentStore.Manifest.SessionName}";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(S(1180), S(780));
        MinimumSize = new Size(S(880), S(560));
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

        var lblBase = new Label { Text = "Baseline Session:", UseMnemonic = false, ForeColor = DarkTheme.Accent, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(0, S(7), S(6), 0) };
        _cmbBaseline = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallBold,
            Width = S(260),
            Margin = new Padding(0, S(3), S(8), 0)
        };
        var sessions = _manager.ListSessions();
        var pinned = RedesignBurndownEngine.LoadPinnedBaseline(_manager.RootDirectory);
        string curNorm = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_currentStore.OutputDirectory));
        int pinnedIdx = -1;
        int firstOtherIdx = -1;
        for (int i = 0; i < sessions.Count; i++)
        {
            _cmbBaseline.Items.Add(new SessionOption(sessions[i]));
            if (pinned != null && string.Equals(sessions[i].FolderName, pinned.SessionFolder, StringComparison.OrdinalIgnoreCase))
                pinnedIdx = i;
            if (firstOtherIdx < 0 && !string.Equals(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(sessions[i].FullPath)),
                    curNorm, StringComparison.OrdinalIgnoreCase))
                firstOtherIdx = i;
        }
        int selectedIdx = pinnedIdx >= 0 ? pinnedIdx : (firstOtherIdx >= 0 ? firstOtherIdx : 0);
        _suppressComboEval = true;
        if (_cmbBaseline.Items.Count > 0) _cmbBaseline.SelectedIndex = selectedIdx;
        _suppressComboEval = false;
        _cmbBaseline.SelectedIndexChanged += async (_, _) =>
        {
            if (!_suppressComboEval) await RunEvaluationAsync();
        };

        var btnEval = DarkTheme.MakeScaledButton(this, "↻ Evaluate Burndown", primary: true);
        btnEval.Click += async (_, _) => await RunEvaluationAsync();

        var btnPin = DarkTheme.MakeScaledButton(this, "📌 Pin Current as Baseline");
        btnPin.Click += async (_, _) => await PinCurrentSessionAsync();

        var btnCopyMd = DarkTheme.MakeScaledButton(this, "Copy PR Summary");

        string pinnedMsg = pinned == null
            ? "No baseline pinned yet."
            : (pinnedIdx >= 0
                ? $"Pinned baseline: {pinned.SessionName}"
                : $"Warning: pinned baseline '{pinned.SessionName}' was deleted or moved.");
        _lblPinnedStatus = new Label
        {
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = pinned != null && pinnedIdx < 0 ? DarkTheme.Warning : DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            Margin = new Padding(S(10), S(7), 0, 0),
            Text = pinnedMsg
        };
        btnCopyMd.Click += (_, _) =>
        {
            if (_report != null)
            {
                try
                {
                    Clipboard.SetText(RedesignBurndownEngine.FormatMarkdownSummary(_report));
                    _lblPinnedStatus.ForeColor = DarkTheme.Success;
                    _lblPinnedStatus.Text = "Copied Markdown burndown summary to clipboard.";
                }
                catch (Exception ex)
                {
                    _lblPinnedStatus.ForeColor = DarkTheme.Danger;
                    _lblPinnedStatus.Text = $"Clipboard unavailable: {ex.Message}";
                }
            }
        };

        topBar.Controls.AddRange([lblBase, _cmbBaseline, btnEval, btnPin, btnCopyMd, _lblPinnedStatus]);

        // ── KPI Scoreboard Banner ────────────────────────────────────
        var kpiPanel = new DarkTheme.AutoHeightPanel
        {
            Dock = DockStyle.Top,
            BackColor = Color.FromArgb(14, 21, 33),
            Padding = new Padding(S(14), S(10), S(14), S(10))
        };
        kpiPanel.Paint += (_, e) =>
        {
            using var p = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(p, 0, kpiPanel.Height - 1, kpiPanel.Width, kpiPanel.Height - 1);
        };

        _lblGateBadge = new Label
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            Font = DarkTheme.TitleFont,
            ForeColor = DarkTheme.Success,
            BackColor = DarkTheme.SurfaceElevated,
            Padding = new Padding(S(12), S(6), S(12), S(6)),
            Text = "GATE —"
        };

        var kpiLeft = new DarkTheme.AutoHeightPanel { Dock = DockStyle.Fill };
        _lblScoreboard = new Label
        {
            Dock = DockStyle.Top,
            Height = S(26),
            UseMnemonic = false,
            AutoEllipsis = true,
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.UiFontBold,
            Text = "Comparing current session against baseline..."
        };
        _prgApproved = new ProgressBar
        {
            Dock = DockStyle.Top,
            Height = S(14),
            Maximum = 100,
            Value = 0,
            Style = ProgressBarStyle.Continuous
        };
        kpiLeft.Controls.Add(_prgApproved);
        kpiLeft.Controls.Add(_lblScoreboard);

        kpiPanel.Controls.Add(kpiLeft);
        kpiPanel.Controls.Add(_lblGateBadge);

        // ── Split: Regressions (top) | Markdown PR Scoreboard (bottom) ─
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = S(5),
            BackColor = DarkTheme.Border
        };

        var lblRegHdr = new Label
        {
            Dock = DockStyle.Top,
            Height = S(28),
            BackColor = DarkTheme.SurfaceElevated,
            ForeColor = DarkTheme.Warning,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(S(10), S(5), S(10), 0),
            Text = "APPROVED-SCREEN REGRESSION GATE"
        };
        _lvRegressions = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.None,
            Font = DarkTheme.UiFont
        };
        _lvRegressions.Columns.Add("Rule", S(190));
        _lvRegressions.Columns.Add("Screen", S(260));
        _lvRegressions.Columns.Add("Baseline", S(86));
        _lvRegressions.Columns.Add("Current", S(86));
        _lvRegressions.Columns.Add("Regression Detail", S(480));
        split.Panel1.Controls.Add(_lvRegressions);
        split.Panel1.Controls.Add(lblRegHdr);

        var lblMdHdr = new Label
        {
            Dock = DockStyle.Top,
            Height = S(28),
            BackColor = DarkTheme.SurfaceElevated,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(S(10), S(5), S(10), 0),
            Text = "PR BURNDOWN MARKDOWN SUMMARY"
        };
        _txtMarkdown = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.MonoFont,
            BorderStyle = BorderStyle.None
        };
        split.Panel2.Controls.Add(_txtMarkdown);
        split.Panel2.Controls.Add(lblMdHdr);

        Controls.Add(split);
        Controls.Add(kpiPanel);
        Controls.Add(topBar);

        Load += async (_, _) =>
        {
            DarkTheme.FitAndCenterDialog(this, logicalWidth: 1180, logicalHeight: 780, minLogicalWidth: 880, minLogicalHeight: 560);
            DarkTheme.SetSafeSplitterDistance(split, Math.Max(S(200), (int)(split.Height * 0.48)));
            await RunEvaluationAsync();
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    private async Task PinCurrentSessionAsync()
    {
        try
        {
            var rec = RedesignBurndownEngine.PinBaseline(_manager.RootDirectory, _currentStore);
            _lblPinnedStatus.ForeColor = DarkTheme.Success;
            _lblPinnedStatus.Text = $"Pinned '{rec.SessionName}' as baseline.";
            _suppressComboEval = true;
            try
            {
                for (int i = 0; i < _cmbBaseline.Items.Count; i++)
                {
                    if (_cmbBaseline.Items[i] is SessionOption o &&
                        string.Equals(o.Summary.FolderName, rec.SessionFolder, StringComparison.OrdinalIgnoreCase))
                    {
                        _cmbBaseline.SelectedIndex = i;
                        break;
                    }
                }
            }
            finally
            {
                _suppressComboEval = false;
            }
            await RunEvaluationAsync();
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
            {
                _lblPinnedStatus.ForeColor = DarkTheme.Danger;
                _lblPinnedStatus.Text = $"Could not pin baseline: {ex.Message}";
            }
        }
    }

    private async Task RunEvaluationAsync()
    {
        if (IsDisposed || Disposing || _cmbBaseline.SelectedItem is not SessionOption opt) return;
        int myVersion = ++_evalVersion;
        UseWaitCursor = true;
        try
        {
            string basePath = opt.Summary.FullPath;
            var curStore = _currentStore;
            string? repo = _repoRootPath;
            bool isSelfCompare = string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(basePath)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(curStore.OutputDirectory)),
                StringComparison.OrdinalIgnoreCase);

            var report = await Task.Run(() =>
            {
                var baseStore = isSelfCompare ? curStore : new SessionStore(basePath);
                return RedesignBurndownEngine.EvaluateAgainstBaseline(
                    baseStore, curStore, new BurndownOptions(RepoRootPath: repo));
            });

            if (IsDisposed || Disposing || myVersion != _evalVersion) return;
            _report = report;

            if (isSelfCompare)
            {
                _lblGateBadge.Text = "SELF-COMPARE";
                _lblGateBadge.ForeColor = DarkTheme.Warning;
            }
            else
            {
                _lblGateBadge.Text = report.GatePassed ? "GATE PASS" : $"GATE FAIL ({report.Regressions.Count})";
                _lblGateBadge.ForeColor = report.GatePassed ? DarkTheme.Success : DarkTheme.Danger;
            }
            _prgApproved.Value = Math.Clamp((int)Math.Round(report.ApprovedRatio * 100), 0, 100);
            _lblScoreboard.Text =
                (isSelfCompare ? "[Same session] " : string.Empty) +
                $"QA Health {report.Baseline.QaHealthScore} → {report.Current.QaHealthScore} ({Signed(report.QaHealthDelta)})  ·  " +
                $"Style {report.Baseline.StyleScore} → {report.Current.StyleScore} ({Signed(report.StyleScoreDelta)})  ·  " +
                $"Errors {report.Baseline.QaErrorCount} → {report.Current.QaErrorCount}  ·  " +
                $"Approved {report.Current.ApprovedCount}/{report.Current.TotalShots} ({report.ApprovedRatio:P0})";

            _lvRegressions.BeginUpdate();
            _lvRegressions.Items.Clear();
            foreach (var r in report.Regressions)
            {
                var it = new ListViewItem(r.RuleId) { ForeColor = DarkTheme.Danger };
                it.SubItems.Add(r.DisplayLabel);
                it.SubItems.Add(r.BaselineSequence.HasValue ? $"#{r.BaselineSequence.Value:D3}" : "—");
                it.SubItems.Add(r.CurrentSequence.HasValue ? $"#{r.CurrentSequence.Value:D3}" : "—");
                it.SubItems.Add(r.Detail);
                _lvRegressions.Items.Add(it);
            }
            if (report.Regressions.Count == 0)
            {
                var ok = new ListViewItem(isSelfCompare ? "INFO" : "PASS")
                {
                    ForeColor = isSelfCompare ? DarkTheme.Warning : DarkTheme.Success
                };
                ok.SubItems.Add(isSelfCompare ? "Baseline == Current" : "All Approved screens");
                ok.SubItems.Add("—");
                ok.SubItems.Add("—");
                ok.SubItems.Add(isSelfCompare
                    ? "Select a different baseline session to evaluate real deltas and regressions."
                    : "Zero regressions detected on Approved screens.");
                _lvRegressions.Items.Add(ok);
            }
            _lvRegressions.EndUpdate();

            _txtMarkdown.Text = RedesignBurndownEngine.FormatMarkdownSummary(report);
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing && myVersion == _evalVersion)
            {
                _lblGateBadge.Text = "ERROR";
                _lblGateBadge.ForeColor = DarkTheme.Danger;
                _lblScoreboard.Text = $"Burndown evaluation failed: {ex.Message}";
            }
        }
        finally
        {
            if (!IsDisposed && !Disposing && myVersion == _evalVersion)
                UseWaitCursor = false;
        }
    }

    private static string Signed(int v) => v > 0 ? $"+{v}" : v.ToString();

    private sealed class SessionOption(SessionSummary summary)
    {
        public SessionSummary Summary { get; } = summary;
        public override string ToString() => $"{Summary.DisplayName} ({Summary.ShotCount})";
    }
}
