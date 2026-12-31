using System.Drawing;
using System.Text;
using System.Text.Json;
using TacSimShot.Audit;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// Interactive Automated Session QA Audit dashboard displaying health score, filterable
/// UI/feed/contrast/layout/duplicate findings, missing catalog screens, and click-to-jump.
/// </summary>
public sealed class SessionAuditDialog : Form
{
    private readonly SessionStore _store;
    private readonly string? _repoRootPath;

    private readonly Label _lblHealthBadge;
    private readonly Label _lblCounts;
    private readonly CheckBox _chkErrors;
    private readonly CheckBox _chkWarnings;
    private readonly CheckBox _chkInfos;
    private readonly ComboBox _cmbRuleFilter;
    private readonly ListView _lvFindings;
    private readonly ListBox _lstMissingCatalog;
    private readonly Label _lblMissingHeader;
    private readonly Button _btnRerun;

    private SessionAuditReport? _report;
    private bool _auditing;

    public event Action<int>? JumpToShotRequested;
    public SessionAuditReport? LastReport => _report;

    public SessionAuditDialog(SessionStore store, string? repoRootPath)
    {
        _store = store;
        _repoRootPath = repoRootPath;

        Text = $"Session QA Audit — {store.Manifest.SessionName}";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(DarkTheme.S(this, 1180), DarkTheme.S(this, 760));
        MinimumSize = new Size(DarkTheme.S(this, 880), DarkTheme.S(this, 560));
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        KeyPreview = true;
        HandleCreated += (_, _) => DarkTheme.EnableDarkTitleBar(this);
        Load += (_, _) => DarkTheme.FitAndCenterDialog(this, logicalWidth: 1180, logicalHeight: 760, minLogicalWidth: 880, minLogicalHeight: 560);

        // Top summary banner
        var header = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(DarkTheme.S(this, 14), DarkTheme.S(this, 10), DarkTheme.S(this, 14), DarkTheme.S(this, 10))
        };
        header.Paint += (_, e) =>
        {
            using var p = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        var hdrGrid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1 };
        hdrGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        hdrGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        hdrGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _lblHealthBadge = new Label
        {
            Text = "HEALTH —",
            UseMnemonic = false,
            Font = DarkTheme.TitleFont,
            ForeColor = DarkTheme.Success,
            BackColor = DarkTheme.SurfaceElevated,
            AutoSize = true,
            Padding = new Padding(DarkTheme.S(this, 12), DarkTheme.S(this, 6), DarkTheme.S(this, 12), DarkTheme.S(this, 6)),
            Margin = new Padding(0, DarkTheme.S(this, 2), DarkTheme.S(this, 12), 0)
        };

        _lblCounts = new Label
        {
            Dock = DockStyle.Fill,
            UseMnemonic = false,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.UiFontBold,
            Text = "Running automated QA audit..."
        };

        var hdrActions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight };
        _btnRerun = DarkTheme.MakeScaledButton(this, "↻ Re-run", primary: true);
        _btnRerun.Click += async (_, _) => await RunAuditAsync();
        var btnCopyMd = DarkTheme.MakeScaledButton(this, "Copy Markdown");
        btnCopyMd.Click += (_, _) => CopyMarkdownSummary();
        var btnExportJson = DarkTheme.MakeScaledButton(this, "Export JSON...");
        btnExportJson.Click += (_, _) => ExportJsonReport();
        hdrActions.Controls.AddRange([_btnRerun, btnCopyMd, btnExportJson]);

        hdrGrid.Controls.Add(_lblHealthBadge, 0, 0);
        hdrGrid.Controls.Add(_lblCounts, 1, 0);
        hdrGrid.Controls.Add(hdrActions, 2, 0);
        header.Controls.Add(hdrGrid);

        // Filter bar
        var filterBar = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.FromArgb(14, 21, 33),
            Padding = new Padding(DarkTheme.S(this, 14), DarkTheme.S(this, 8), DarkTheme.S(this, 14), DarkTheme.S(this, 8))
        };
        var filterFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, FlowDirection = FlowDirection.LeftToRight };

        _chkErrors = MakeCheck("Errors", DarkTheme.Danger, true);
        _chkWarnings = MakeCheck("Warnings", DarkTheme.Warning, true);
        _chkInfos = MakeCheck("Info", DarkTheme.Accent, true);
        _chkErrors.CheckedChanged += (_, _) => PopulateFindingsList();
        _chkWarnings.CheckedChanged += (_, _) => PopulateFindingsList();
        _chkInfos.CheckedChanged += (_, _) => PopulateFindingsList();

        var lblRule = new Label { Text = "Rule:", UseMnemonic = false, ForeColor = DarkTheme.Muted, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(DarkTheme.S(this, 14), DarkTheme.S(this, 6), DarkTheme.S(this, 6), 0) };
        _cmbRuleFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallBold,
            Width = DarkTheme.S(this, 240),
            Margin = new Padding(0, DarkTheme.S(this, 2), DarkTheme.S(this, 8), 0)
        };
        _cmbRuleFilter.Items.AddRange([
            "All Rules",
            "StaleOrBrokenPortFeed",
            "LowTextContrast",
            "TinyOcrText",
            "EdgeClippedOcrText",
            "ExcessiveUiCoverage",
            "DuplicateConsecutiveFrame",
            "CaptureDiagnosticsWarning",
            "CatalogCoverageGap"
        ]);
        _cmbRuleFilter.SelectedIndex = 0;
        _cmbRuleFilter.SelectedIndexChanged += (_, _) => PopulateFindingsList();

        var lblHint = new Label
        {
            Text = "Double-click any finding to jump directly to that screenshot in Studio.",
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            AutoSize = true,
            Margin = new Padding(12, 7, 0, 0)
        };

        filterFlow.Controls.AddRange([_chkErrors, _chkWarnings, _chkInfos, lblRule, _cmbRuleFilter, lblHint]);
        filterBar.Controls.Add(filterFlow);

        // Main split: Findings table (top) | Missing Catalog Screens (bottom)
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 5,
            BackColor = DarkTheme.Border,
            Panel1MinSize = 260,
            Panel2MinSize = 110
        };
        split.Panel1.BackColor = DarkTheme.Bg;
        split.Panel2.BackColor = DarkTheme.Surface;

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
        _lvFindings.Columns.Add("Severity", 86);
        _lvFindings.Columns.Add("Shot", 70);
        _lvFindings.Columns.Add("Rule", 190);
        _lvFindings.Columns.Add("Finding", 280);
        _lvFindings.Columns.Add("Details", 520);
        _lvFindings.DoubleClick += (_, _) =>
        {
            if (_lvFindings.SelectedItems.Count > 0 && _lvFindings.SelectedItems[0].Tag is AuditFinding f && f.Sequence > 0)
            {
                JumpToShotRequested?.Invoke(f.Sequence);
            }
        };
        split.Panel1.Controls.Add(_lvFindings);

        _lblMissingHeader = new Label
        {
            Dock = DockStyle.Top,
            Height = 28,
            BackColor = DarkTheme.SurfaceElevated,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(10, 5, 10, 4),
            Text = "CATALOG COVERAGE DIFF (docs/interface/screens.json)"
        };
        _lstMissingCatalog = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.None,
            Font = DarkTheme.MonoFont,
            MultiColumn = true,
            ColumnWidth = 220
        };
        split.Panel2.Controls.Add(_lstMissingCatalog);
        split.Panel2.Controls.Add(_lblMissingHeader);

        Controls.Add(split);
        Controls.Add(filterBar);
        Controls.Add(header);

        Load += async (_, _) =>
        {
            split.SplitterDistance = Math.Max(320, (int)(Height * 0.68));
            await RunAuditAsync();
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    private async Task RunAuditAsync()
    {
        if (_auditing || IsDisposed) return;
        _auditing = true;
        _btnRerun.Enabled = false;
        _lblCounts.Text = "Running automated QA audit...";
        UseWaitCursor = true;
        try
        {
            var man = _store.Manifest;
            var shotsCopy = man.Shots.ToList();
            string sessionName = man.SessionName;
            string outDir = _store.OutputDirectory;
            var report = await Task.Run(() => SessionAuditEngine.AuditSession(
                sessionName,
                outDir,
                shotsCopy,
                new AuditOptions(RepoRootPath: _repoRootPath)));

            if (IsDisposed) return;
            _report = report;

            _lblHealthBadge.Text = $"HEALTH {_report.HealthScore}/100";
            _lblHealthBadge.ForeColor = _report.HealthScore >= 85 ? DarkTheme.Success
                : (_report.HealthScore >= 60 ? DarkTheme.Warning : DarkTheme.Danger);

            _lblCounts.Text =
                $"{_report.TotalShots} shots audited  ·  {_report.ErrorCount} Errors  ·  {_report.WarningCount} Warnings  ·  {_report.InfoCount} Info  ·  {_report.ShotsWithIssues} shot(s) flagged";

            _lstMissingCatalog.Items.Clear();
            if (_report.CatalogExpectedCount > 0)
            {
                int captured = _report.CatalogExpectedCount - _report.MissingCatalogScreens.Count;
                _lblMissingHeader.Text =
                    $"CATALOG COVERAGE ({_report.CatalogClientId}): {captured}/{_report.CatalogExpectedCount} screens captured  ·  {_report.MissingCatalogScreens.Count} missing";
                foreach (string id in _report.MissingCatalogScreens)
                    _lstMissingCatalog.Items.Add(id);
                if (_report.MissingCatalogScreens.Count == 0)
                    _lstMissingCatalog.Items.Add("✓ Complete catalog coverage!");
            }
            else
            {
                _lblMissingHeader.Text = "CATALOG COVERAGE — No catalog screen IDs in this session (manual session).";
            }

            PopulateFindingsList();
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _lblHealthBadge.Text = "AUDIT ERROR";
                _lblHealthBadge.ForeColor = DarkTheme.Danger;
                _lblCounts.Text = $"QA audit failed: {ex.Message}";
            }
        }
        finally
        {
            _auditing = false;
            if (!IsDisposed)
            {
                _btnRerun.Enabled = true;
                UseWaitCursor = false;
            }
        }
    }

    private void PopulateFindingsList()
    {
        _lvFindings.BeginUpdate();
        _lvFindings.Items.Clear();
        if (_report == null) { _lvFindings.EndUpdate(); return; }

        string ruleFilter = _cmbRuleFilter.SelectedItem?.ToString() ?? "All Rules";
        foreach (var f in _report.Findings)
        {
            if (f.Severity == AuditSeverity.Error && !_chkErrors.Checked) continue;
            if (f.Severity == AuditSeverity.Warning && !_chkWarnings.Checked) continue;
            if (f.Severity == AuditSeverity.Info && !_chkInfos.Checked) continue;
            if (ruleFilter != "All Rules" && !string.Equals(f.RuleId, ruleFilter, StringComparison.OrdinalIgnoreCase)) continue;

            var lvi = new ListViewItem(f.Severity.ToString().ToUpperInvariant()) { Tag = f };
            lvi.SubItems.Add(f.Sequence > 0 ? $"#{f.Sequence:D3}" : "—");
            lvi.SubItems.Add(f.RuleId);
            lvi.SubItems.Add(f.Title);
            lvi.SubItems.Add(f.Detail);
            lvi.ForeColor = f.Severity switch
            {
                AuditSeverity.Error => DarkTheme.Danger,
                AuditSeverity.Warning => DarkTheme.Warning,
                _ => DarkTheme.Accent
            };
            _lvFindings.Items.Add(lvi);
        }
        _lvFindings.EndUpdate();
    }

    private void CopyMarkdownSummary()
    {
        if (_report == null) return;
        var sb = new StringBuilder();
        sb.AppendLine($"## QA Audit: {_report.SessionName} — Health {_report.HealthScore}/100");
        sb.AppendLine($"- **Shots Audited**: {_report.TotalShots} ({_report.ShotsWithIssues} with findings)");
        sb.AppendLine($"- **Findings**: {_report.ErrorCount} errors, {_report.WarningCount} warnings, {_report.InfoCount} info");
        if (_report.CatalogExpectedCount > 0)
            sb.AppendLine($"- **Catalog Coverage ({_report.CatalogClientId})**: {_report.CatalogExpectedCount - _report.MissingCatalogScreens.Count}/{_report.CatalogExpectedCount}");
        sb.AppendLine();
        foreach (var f in _report.Findings)
        {
            string shotRef = f.Sequence > 0 ? $"#{f.Sequence:D3} `{f.FileName}`" : "Session";
            sb.AppendLine($"- **[{f.Severity}]** {shotRef} — `{f.RuleId}`: {f.Title} ({f.Detail})");
        }
        Clipboard.SetText(sb.ToString());
        _lblCounts.Text = "Copied Markdown audit summary to clipboard.  " + _lblCounts.Text;
    }

    private void ExportJsonReport()
    {
        if (_report == null) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Export QA Audit Report JSON",
            Filter = "JSON File (*.json)|*.json",
            FileName = "session-qa-audit.json"
        };
        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            File.WriteAllText(sfd.FileName, JsonSerializer.Serialize(_report, TacSimJsonOptions.Pretty));
            _lblCounts.Text = $"Exported JSON report to {Path.GetFileName(sfd.FileName)}.";
        }
    }

    private static CheckBox MakeCheck(string text, Color color, bool isChecked) => new()
    {
        Text = text,
        Checked = isChecked,
        ForeColor = color,
        Font = DarkTheme.SmallBold,
        AutoSize = true,
        Margin = new Padding(0, 5, 10, 0),
        Cursor = Cursors.Hand
    };
}
