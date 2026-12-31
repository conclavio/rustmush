using System.Drawing;
using TacSimShot.Export;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// 1-click Design Critique Pack export dialog producing a folder or .zip bundle containing
/// DESIGN_BRIEF.md, deduplicated panel-schemas.json, audit-report.json, raw PNGs, and baked
/// annotated PNGs for human designers or AI design-review sessions.
/// </summary>
public sealed class ExportDesignPackDialog : Form
{
    private readonly SessionStore _store;
    private readonly string? _repoRootPath;

    private readonly TableLayoutPanel _root;
    private readonly TextBox _txtOutPath;
    private readonly CheckBox _chkRaw;
    private readonly CheckBox _chkAnnotated;
    private readonly CheckBox _chkSchemas;
    private readonly CheckBox _chkAudit;
    private readonly CheckBox _chkStyleDna;
    private readonly CheckBox _chkZip;
    private readonly ComboBox _cmbTriageFilter;
    private readonly Label _lblStatus;

    private int S(int px) => DarkTheme.S(this, px);

    public ExportDesignPackDialog(SessionStore store, string? repoRootPath)
    {
        _store = store;
        _repoRootPath = repoRootPath;

        Text = $"Export Design Critique Pack — {store.Manifest.SessionName}";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(S(700), S(450));
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        HandleCreated += (_, _) => DarkTheme.EnableDarkTitleBar(this);

        _root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new Padding(S(16))
        };
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 6; i++)
            _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lblIntro = new Label
        {
            Text = "Bundle ordered screenshots, redline markup callouts, QA findings, and a deduplicated client data schema reference for designers or AI design-review sessions.",
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            AutoSize = true,
            MaximumSize = new Size(S(640), 0),
            Margin = new Padding(0, 0, 0, S(12))
        };

        var pathRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, S(10)) };
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        // Place default pack output under the reserved "extracted" folder so unchecking ZIP
        // never pollutes the root sessions directory with a fake session entry.
        string defaultOut = Path.Combine(
            Path.GetDirectoryName(store.OutputDirectory) ?? store.OutputDirectory,
            "extracted",
            $"{Path.GetFileName(store.OutputDirectory)}_design_pack.zip");
        _txtOutPath = DarkTheme.MakeTextBox();
        _txtOutPath.Text = defaultOut;
        _txtOutPath.Dock = DockStyle.Fill;
        _txtOutPath.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        var btnBrowse = DarkTheme.MakeScaledButton(this, "Browse...", minLogicalWidth: 96);
        btnBrowse.Click += (_, _) => BrowseDestination();
        pathRow.Controls.Add(_txtOutPath, 0, 0);
        pathRow.Controls.Add(btnBrowse, 1, 0);

        var optsPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, S(4), 0, S(8)) };
        _chkZip = MakeCheck("Export as single .zip archive (uncheck for plain folder)", true);
        _chkZip.CheckedChanged += (_, _) => ToggleZipExtension();
        _chkRaw = MakeCheck("Include raw clean PNG screenshots (images/)", true);
        _chkAnnotated = MakeCheck("Bake non-destructive redline markup onto copies (annotated/)", true);
        _chkSchemas = MakeCheck("Include deduplicated client panel schema summary (panel-schemas.json + Markdown)", true);
        _chkAudit = MakeCheck("Run & include automated QA Audit report (audit-report.json)", true);
        _chkStyleDna = MakeCheck("Run Style DNA & include swatch card + design tokens (JSON, CSS, Unity C#)", true);
        optsPanel.Controls.AddRange([_chkZip, _chkRaw, _chkAnnotated, _chkSchemas, _chkAudit, _chkStyleDna]);

        var filterRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0, S(4), 0, S(10)) };
        var lblF = new Label { Text = "Triage Filter:", UseMnemonic = false, ForeColor = DarkTheme.Accent, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(0, S(6), S(8), 0) };
        _cmbTriageFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallBold,
            Width = S(190)
        };
        _cmbTriageFilter.Items.AddRange(["All Shots", "NeedsRedesign", "Bug", "InProgress", "Approved"]);
        _cmbTriageFilter.SelectedIndex = 0;
        filterRow.Controls.AddRange([lblF, _cmbTriageFilter]);

        _lblStatus = new Label
        {
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            MaximumSize = new Size(S(640), 0),
            Margin = new Padding(0, S(4), 0, S(10))
        };

        var btnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        var btnExport = DarkTheme.MakeScaledButton(this, "Export Design Pack", primary: true);
        btnExport.Click += (_, _) => RunExport();
        var btnClose = DarkTheme.MakeScaledButton(this, "Close", minLogicalWidth: 92);
        btnClose.Click += (_, _) => Close();
        btnRow.Controls.AddRange([btnExport, btnClose]);

        _root.Controls.Add(lblIntro, 0, 0);
        _root.Controls.Add(pathRow, 0, 1);
        _root.Controls.Add(optsPanel, 0, 2);
        _root.Controls.Add(filterRow, 0, 3);
        _root.Controls.Add(_lblStatus, 0, 4);
        _root.Controls.Add(btnRow, 0, 5);
        Controls.Add(_root);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        DarkTheme.FitAndCenterDialog(
            this,
            logicalWidth: 700,
            logicalHeight: 450,
            minLogicalWidth: 620,
            minLogicalHeight: 380,
            measureRoot: _root,
            extraLogicalHeight: 24);
    }

    private void ToggleZipExtension()
    {
        string p = _txtOutPath.Text.Trim();
        if (_chkZip.Checked && !p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            _txtOutPath.Text = p.TrimEnd('\\', '/') + ".zip";
        else if (!_chkZip.Checked && p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            _txtOutPath.Text = p[..^4];
    }

    private void BrowseDestination()
    {
        if (_chkZip.Checked)
        {
            using var sfd = new SaveFileDialog
            {
                Title = "Save Design Critique Pack (.zip)",
                Filter = "ZIP Archive (*.zip)|*.zip",
                FileName = Path.GetFileName(_txtOutPath.Text)
            };
            if (sfd.ShowDialog(this) == DialogResult.OK) _txtOutPath.Text = sfd.FileName;
        }
        else
        {
            using var fbd = new FolderBrowserDialog { Description = "Choose destination folder for Design Critique Pack" };
            if (fbd.ShowDialog(this) == DialogResult.OK) _txtOutPath.Text = fbd.SelectedPath;
        }
    }

    private void RunExport()
    {
        string dest = _txtOutPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(dest)) return;

        string? triageFilter = _cmbTriageFilter.SelectedIndex > 0 ? _cmbTriageFilter.SelectedItem?.ToString() : null;
        UseWaitCursor = true;
        try
        {
            var res = DesignPackExporter.ExportDesignPack(_store, dest, new DesignPackOptions(
                IncludeRawPngs: _chkRaw.Checked,
                IncludeAnnotatedPngs: _chkAnnotated.Checked,
                IncludePanelSchemas: _chkSchemas.Checked,
                IncludeQaAudit: _chkAudit.Checked,
                ExportAsZip: _chkZip.Checked,
                FilterTriageStatus: triageFilter,
                RepoRootPath: _repoRootPath,
                IncludeStyleDna: _chkStyleDna.Checked));

            _lblStatus.ForeColor = DarkTheme.Success;
            _lblStatus.Text = $"Exported {res.ExportedShots} shot(s), {res.AnnotatedCopiesWritten} annotated PNG(s), {res.UniqueFeedSchemas} unique panel schemas -> {Path.GetFileName(res.OutputPath)}";
        }
        catch (Exception ex)
        {
            _lblStatus.ForeColor = DarkTheme.Danger;
            _lblStatus.Text = $"Export failed: {ex.Message}";
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    private CheckBox MakeCheck(string text, bool isChecked)
    {
        var cb = DarkTheme.MakeCheckBox(text, isChecked, DarkTheme.UiFont);
        cb.Margin = new Padding(0, S(3), 0, S(3));
        return cb;
    }
}
