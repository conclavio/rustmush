using System.Drawing;
using System.Text;
using TacSimShot.Audit;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// Information Architecture &amp; "Data vs. Screen" Efficiency Analyzer dialog with a
/// 1-click AI / Designer Redesign Brief generator for single screens or multi-shot flows.
/// </summary>
public sealed class InfoArchDialog : Form
{
    private readonly SessionStore _store;
    private SessionIaReport? _report;
    private bool _running;
    private int _briefVersion;

    private readonly Label _lblScoreBadge;
    private readonly Label _lblSummary;
    private readonly Button _btnRerun;
    private readonly Button _btnCopyBrief;
    private readonly Button _btnSaveBrief;

    private readonly ListView _lvScreens;
    private readonly Label _lblDetailHeader;
    private readonly ListView _lvDuplicates;
    private readonly ListView _lvUnrendered;
    private readonly ListView _lvRendered;

    private readonly ListView _lvGlobalDuplicates;
    private readonly ListView _lvGlobalUnrendered;

    private readonly CheckBox _chkBriefStyleDna;
    private readonly CheckBox _chkBriefQa;
    private readonly CheckBox _chkBriefParity;
    private readonly TextBox _txtBriefPreview;
    private readonly Button _btnRegenBrief;

    public event Action<int>? JumpToShotRequested;

    private int S(int px) => DarkTheme.S(this, px);

    public InfoArchDialog(SessionStore store, IReadOnlyCollection<int>? preselectedSequences = null)
    {
        _store = store;
        var initialSelection = preselectedSequences != null
            ? new HashSet<int>(preselectedSequences)
            : new HashSet<int>();

        Text = $"Information Architecture & Data vs. Screen — {store.Manifest.SessionName}";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(S(1300), S(840));
        MinimumSize = new Size(S(940), S(620));
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        KeyPreview = true;
        HandleCreated += (_, _) => DarkTheme.EnableDarkTitleBar(this);

        // ── Header Bar ───────────────────────────────────────────────
        var header = new DarkTheme.AutoHeightPanel
        {
            Dock = DockStyle.Top,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(S(14), S(10), S(14), S(10)),
            Margin = new Padding(0)
        };
        header.Paint += (_, e) =>
        {
            using var p = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        var leftHdr = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        _lblScoreBadge = new Label
        {
            Text = "IA —",
            UseMnemonic = false,
            Font = DarkTheme.TitleFont,
            ForeColor = DarkTheme.Success,
            BackColor = DarkTheme.SurfaceElevated,
            AutoSize = true,
            Padding = new Padding(S(12), S(6), S(12), S(6)),
            Margin = new Padding(0, S(2), S(12), 0)
        };
        leftHdr.Controls.Add(_lblScoreBadge);

        _lblSummary = new Label
        {
            Dock = DockStyle.Fill,
            UseMnemonic = false,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.UiFontBold,
            Text = "Comparing tacsim.panels live payloads against rendered OCR HUD zones..."
        };

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        _btnRerun = DarkTheme.MakeScaledButton(this, "↻ Re-analyze");
        _btnRerun.Click += async (_, _) => await RunAnalysisAsync(GetCurrentlyCheckedSequences(initialSelection));
        _btnCopyBrief = DarkTheme.MakeScaledButton(this, "📋 Copy Redesign Brief", primary: true);
        _btnCopyBrief.Click += async (_, _) => await CopyCurrentBriefAsync();
        _btnSaveBrief = DarkTheme.MakeScaledButton(this, "Save Brief .md...");
        _btnSaveBrief.Click += async (_, _) => await SaveCurrentBriefAsync();
        actions.Controls.AddRange([_btnRerun, _btnCopyBrief, _btnSaveBrief]);

        header.Controls.Add(_lblSummary);
        header.Controls.Add(leftHdr);
        header.Controls.Add(actions);

        // ── Tabs ─────────────────────────────────────────────────────
        var tabs = new TabControl { Dock = DockStyle.Fill, Font = DarkTheme.UiFontBold };

        // TAB 1: Screen-by-Screen Efficiency
        var tabScreens = new TabPage("Screens & Data Efficiency") { BackColor = DarkTheme.Bg, ForeColor = DarkTheme.Text };
        var screenSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = S(5),
            BackColor = DarkTheme.Border
        };
        screenSplit.Panel1.BackColor = DarkTheme.Bg;
        screenSplit.Panel2.BackColor = DarkTheme.Surface;

        var lblLeftHint = new Label
        {
            Dock = DockStyle.Top,
            Height = S(28),
            BackColor = DarkTheme.SurfaceElevated,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(S(10), S(5), S(10), S(4)),
            Text = "Check 1 or more screens for Redesign Brief · Click to inspect · Double-click to jump in Studio"
        };

        _lvScreens = MakeStyledListView();
        _lvScreens.CheckBoxes = true;
        _lvScreens.Columns.Add("Shot", S(74));
        _lvScreens.Columns.Add("Screen / Title", S(240));
        _lvScreens.Columns.Add("IA", S(56));
        _lvScreens.Columns.Add("Surfaced", S(84));
        _lvScreens.Columns.Add("Dups", S(58));
        _lvScreens.Columns.Add("Overload", S(94));
        _lvScreens.Columns.Add("HUD %", S(70));
        _lvScreens.SelectedIndexChanged += (_, _) => ShowSelectedScreenDetails();
        _lvScreens.DoubleClick += (_, _) =>
        {
            if (_lvScreens.SelectedItems.Count > 0 && _lvScreens.SelectedItems[0].Tag is ScreenIaReport r)
                JumpToShotRequested?.Invoke(r.Sequence);
        };
        screenSplit.Panel1.Controls.Add(_lvScreens);
        screenSplit.Panel1.Controls.Add(lblLeftHint);

        _lblDetailHeader = new Label
        {
            Dock = DockStyle.Top,
            Height = S(42),
            BackColor = Color.FromArgb(14, 21, 33),
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(S(10), S(6), S(10), S(4)),
            Text = "Select a screen on the left to inspect duplicated HUD values and unrendered server fields."
        };

        var detailTabs = new TabControl { Dock = DockStyle.Fill, Font = DarkTheme.SmallBold };

        var tabDups = new TabPage("Cross-Zone Duplicates") { BackColor = DarkTheme.Bg };
        _lvDuplicates = MakeStyledListView();
        _lvDuplicates.Columns.Add("Repeated Value", S(170));
        _lvDuplicates.Columns.Add("HUD Zones", S(190));
        _lvDuplicates.Columns.Add("Source", S(140));
        _lvDuplicates.Columns.Add("OCR Snippets", S(300));
        tabDups.Controls.Add(_lvDuplicates);

        var tabUnrend = new TabPage("Unrendered Server Fields") { BackColor = DarkTheme.Bg };
        _lvUnrendered = MakeStyledListView();
        _lvUnrendered.Columns.Add("Feed", S(170));
        _lvUnrendered.Columns.Add("Field Path", S(200));
        _lvUnrendered.Columns.Add("Live Value (Not in OCR)", S(260));
        tabUnrend.Controls.Add(_lvUnrendered);

        var tabRend = new TabPage("Rendered Fields") { BackColor = DarkTheme.Bg };
        _lvRendered = MakeStyledListView();
        _lvRendered.Columns.Add("Feed", S(170));
        _lvRendered.Columns.Add("Field Path", S(190));
        _lvRendered.Columns.Add("Value", S(180));
        _lvRendered.Columns.Add("Zone", S(110));
        tabRend.Controls.Add(_lvRendered);

        detailTabs.TabPages.AddRange([tabDups, tabUnrend, tabRend]);
        screenSplit.Panel2.Controls.Add(detailTabs);
        screenSplit.Panel2.Controls.Add(_lblDetailHeader);
        tabScreens.Controls.Add(screenSplit);

        // TAB 2: Session Hotspots
        var tabHotspots = new TabPage("Session Hotspots") { BackColor = DarkTheme.Bg, ForeColor = DarkTheme.Text };
        var hotSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = S(5),
            BackColor = DarkTheme.Border
        };
        hotSplit.Panel1.BackColor = DarkTheme.Surface;
        hotSplit.Panel2.BackColor = DarkTheme.Surface;

        var lblHotDups = new Label
        {
            Dock = DockStyle.Top,
            Height = S(28),
            BackColor = DarkTheme.SurfaceElevated,
            ForeColor = DarkTheme.Warning,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(S(10), S(5), S(10), S(4)),
            Text = "MOST REPEATED CROSS-ZONE VALUES ACROSS SESSION (Consolidate to a single canonical HUD location)"
        };
        _lvGlobalDuplicates = MakeStyledListView();
        _lvGlobalDuplicates.Columns.Add("Duplicated Value", S(260));
        _lvGlobalDuplicates.Columns.Add("Screens", S(90));
        _lvGlobalDuplicates.Columns.Add("Repeated HUD Zones", S(560));
        hotSplit.Panel1.Controls.Add(_lvGlobalDuplicates);
        hotSplit.Panel1.Controls.Add(lblHotDups);

        var lblHotUnrend = new Label
        {
            Dock = DockStyle.Top,
            Height = S(28),
            BackColor = DarkTheme.SurfaceElevated,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(S(10), S(5), S(10), S(4)),
            Text = "MOST FREQUENTLY UNRENDERED SERVER FIELDS (Available in client state — tooltip/drawer or pruning candidates)"
        };
        _lvGlobalUnrendered = MakeStyledListView();
        _lvGlobalUnrendered.Columns.Add("Feed Key", S(230));
        _lvGlobalUnrendered.Columns.Add("Field Path", S(250));
        _lvGlobalUnrendered.Columns.Add("Screens", S(90));
        _lvGlobalUnrendered.Columns.Add("Sample Value", S(360));
        hotSplit.Panel2.Controls.Add(_lvGlobalUnrendered);
        hotSplit.Panel2.Controls.Add(lblHotUnrend);
        tabHotspots.Controls.Add(hotSplit);

        // TAB 3: Redesign Brief Generator
        var tabBrief = new TabPage("Redesign Brief Generator") { BackColor = DarkTheme.Bg, ForeColor = DarkTheme.Text };
        var briefBar = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Top,
            BackColor = Color.FromArgb(14, 21, 33),
            Padding = new Padding(S(12), S(7), S(12), S(7))
        };
        _chkBriefStyleDna = DarkTheme.MakeCheckBox("Include Style DNA palette/type", true, DarkTheme.SmallBold);
        _chkBriefStyleDna.Margin = new Padding(0, S(6), S(14), 0);
        _chkBriefQa = DarkTheme.MakeCheckBox("Include QA issues", true, DarkTheme.SmallBold);
        _chkBriefQa.Margin = new Padding(0, S(6), S(14), 0);
        _chkBriefParity = DarkTheme.MakeCheckBox("Include 3-client parity & aspect ratios", true, DarkTheme.SmallBold);
        _chkBriefParity.Margin = new Padding(0, S(6), S(14), 0);
        _btnRegenBrief = DarkTheme.MakeScaledButton(this, "Build Brief for Checked / Selected Screens", primary: true);
        _btnRegenBrief.Click += async (_, _) => await RegenerateBriefPreviewAsync();
        briefBar.Controls.AddRange([_chkBriefStyleDna, _chkBriefQa, _chkBriefParity, _btnRegenBrief]);

        _txtBriefPreview = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = true,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.MonoFont,
            BorderStyle = BorderStyle.None
        };
        tabBrief.Controls.Add(_txtBriefPreview);
        tabBrief.Controls.Add(briefBar);

        tabs.TabPages.AddRange([tabScreens, tabHotspots, tabBrief]);
        bool hotSplitInitialized = false;
        void EnsureHotSplitSized()
        {
            if (hotSplitInitialized || hotSplit.IsDisposed || hotSplit.Height <= 120) return;
            if (DarkTheme.SetSafeSplitterDistance(hotSplit, Math.Max(S(240), (int)(hotSplit.Height * 0.44))))
                hotSplitInitialized = true;
        }
        tabs.SelectedIndexChanged += async (_, _) =>
        {
            if (tabs.SelectedTab == tabHotspots)
                EnsureHotSplitSized();
            else if (tabs.SelectedTab == tabBrief && string.IsNullOrWhiteSpace(_txtBriefPreview.Text))
                await RegenerateBriefPreviewAsync();
        };
        hotSplit.SizeChanged += (_, _) =>
        {
            if (tabs.SelectedTab == tabHotspots) EnsureHotSplitSized();
        };

        Controls.Add(tabs);
        Controls.Add(header);

        Load += async (_, _) =>
        {
            DarkTheme.FitAndCenterDialog(this, logicalWidth: 1300, logicalHeight: 840, minLogicalWidth: 940, minLogicalHeight: 620);
            DarkTheme.SetSafeSplitterDistance(screenSplit, Math.Max(S(460), (int)(screenSplit.Width * 0.50)));
            await RunAnalysisAsync(initialSelection);
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    private HashSet<int> GetCurrentlyCheckedSequences(HashSet<int> fallback)
    {
        var current = new HashSet<int>();
        foreach (ListViewItem item in _lvScreens.CheckedItems)
        {
            if (item.Tag is ScreenIaReport r)
                current.Add(r.Sequence);
        }
        return current.Count > 0 ? current : fallback;
    }

    private async Task RunAnalysisAsync(HashSet<int> initialSelection)
    {
        if (_running || IsDisposed || Disposing) return;
        _running = true;
        _btnRerun.Enabled = false;
        UseWaitCursor = true;
        try
        {
            var man = _store.Manifest;
            var shotsCopy = man.Shots.ToList();
            string name = man.SessionName;
            string dir = _store.OutputDirectory;

            var report = await Task.Run(() => InfoArchAnalyzer.AnalyzeSession(name, dir, shotsCopy));
            if (IsDisposed || Disposing) return;
            _report = report;

            _lblScoreBadge.Text = $"IA {report.AverageEfficiencyScore}/100";
            _lblScoreBadge.ForeColor = report.AverageEfficiencyScore >= 80 ? DarkTheme.Success
                : (report.AverageEfficiencyScore >= 55 ? DarkTheme.Warning : DarkTheme.Danger);
            _lblSummary.Text =
                $"{report.TotalShots} screen(s)  ·  Avg data surfacing {report.AverageSurfacingRatio:P0}  ·  " +
                $"{report.OverloadedScreenCount} overloaded  ·  {report.ScreensWithDuplicatesCount} with cross-zone duplicates  ·  " +
                $"{report.TotalUnrenderedFieldInstances} unrendered server field(s)";

            PopulateScreens(report, initialSelection);
            PopulateHotspots(report);
            _ = RegenerateBriefPreviewAsync();
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
            {
                _lblScoreBadge.Text = "ERROR";
                _lblScoreBadge.ForeColor = DarkTheme.Danger;
                _lblSummary.Text = $"IA analysis failed: {ex.Message}";
            }
        }
        finally
        {
            _running = false;
            if (!IsDisposed && !Disposing)
            {
                _btnRerun.Enabled = true;
                UseWaitCursor = false;
            }
        }
    }

    private void PopulateScreens(SessionIaReport report, HashSet<int> initialSelection)
    {
        _lvScreens.BeginUpdate();
        _lvScreens.Items.Clear();
        foreach (var scr in report.Screens)
        {
            var item = new ListViewItem($"#{scr.Sequence:D3}")
            {
                Tag = scr,
                Checked = initialSelection.Contains(scr.Sequence),
                ForeColor = scr.EfficiencyScore < 60 ? DarkTheme.Danger
                    : (scr.IsOverloaded || scr.DuplicatedValues.Count > 0 ? DarkTheme.Warning : DarkTheme.Success)
            };
            item.SubItems.Add(scr.Title);
            item.SubItems.Add($"{scr.EfficiencyScore}");
            item.SubItems.Add(scr.TotalEvaluatedServerFields > 0
                ? $"{scr.DataSurfacingRatio:P0} ({scr.RenderedFieldCount}/{scr.TotalEvaluatedServerFields})"
                : "—");
            item.SubItems.Add(scr.DuplicatedValues.Count.ToString());
            item.SubItems.Add(scr.IsOverloaded ? "OVERLOAD" : "OK");
            item.SubItems.Add($"{scr.UiCoverageRatio:P0}");
            _lvScreens.Items.Add(item);
        }
        _lvScreens.EndUpdate();

        if (_lvScreens.Items.Count > 0)
        {
            var toSelect = _lvScreens.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Checked) ?? _lvScreens.Items[0];
            toSelect.Selected = true;
            ShowSelectedScreenDetails();
        }
    }

    private void ShowSelectedScreenDetails()
    {
        if (_lvScreens.SelectedItems.Count == 0 || _lvScreens.SelectedItems[0].Tag is not ScreenIaReport scr)
            return;

        _lblDetailHeader.Text =
            $"#{scr.Sequence:D3} {scr.Title}  —  IA {scr.EfficiencyScore}/100 · {scr.OcrLineCount} OCR lines ({scr.NumericReadoutCount} readouts) · {scr.OverloadReason}";
        _lblDetailHeader.ForeColor = scr.IsOverloaded ? DarkTheme.Warning : DarkTheme.Text;

        _lvDuplicates.BeginUpdate();
        _lvDuplicates.Items.Clear();
        foreach (var d in scr.DuplicatedValues)
        {
            var it = new ListViewItem(d.Value) { ForeColor = DarkTheme.Warning };
            it.SubItems.Add(string.Join(" + ", d.Zones));
            it.SubItems.Add(d.SourceHint);
            it.SubItems.Add(string.Join("  |  ", d.SampleOcrLines));
            _lvDuplicates.Items.Add(it);
        }
        if (scr.DuplicatedValues.Count == 0)
        {
            var ok = new ListViewItem("None detected") { ForeColor = DarkTheme.Success };
            ok.SubItems.Add("—");
            ok.SubItems.Add("—");
            ok.SubItems.Add("No values repeated across multiple HUD zones on this screen.");
            _lvDuplicates.Items.Add(ok);
        }
        _lvDuplicates.EndUpdate();

        _lvUnrendered.BeginUpdate();
        _lvUnrendered.Items.Clear();
        foreach (var f in scr.UnrenderedFields)
        {
            var it = new ListViewItem(f.FeedKey) { ForeColor = DarkTheme.Accent };
            it.SubItems.Add(f.FieldPath);
            it.SubItems.Add(f.DisplayValue);
            _lvUnrendered.Items.Add(it);
        }
        _lvUnrendered.EndUpdate();

        _lvRendered.BeginUpdate();
        _lvRendered.Items.Clear();
        foreach (var f in scr.RenderedFields)
        {
            var it = new ListViewItem(f.FeedKey) { ForeColor = DarkTheme.Success };
            it.SubItems.Add(f.FieldPath);
            it.SubItems.Add(f.DisplayValue);
            it.SubItems.Add(f.MatchedZone ?? "—");
            _lvRendered.Items.Add(it);
        }
        _lvRendered.EndUpdate();
    }

    private void PopulateHotspots(SessionIaReport report)
    {
        _lvGlobalDuplicates.BeginUpdate();
        _lvGlobalDuplicates.Items.Clear();
        foreach (var d in report.TopDuplicatedValues)
        {
            var it = new ListViewItem(d.Value) { ForeColor = DarkTheme.Warning };
            it.SubItems.Add(d.ScreenCount.ToString());
            it.SubItems.Add(string.Join(", ", d.CommonZones));
            _lvGlobalDuplicates.Items.Add(it);
        }
        _lvGlobalDuplicates.EndUpdate();

        _lvGlobalUnrendered.BeginUpdate();
        _lvGlobalUnrendered.Items.Clear();
        foreach (var u in report.TopUnrenderedFields)
        {
            var it = new ListViewItem(u.FeedKey) { ForeColor = DarkTheme.Accent };
            it.SubItems.Add(u.FieldPath);
            it.SubItems.Add(u.ScreenCount.ToString());
            it.SubItems.Add(u.SampleValue);
            _lvGlobalUnrendered.Items.Add(it);
        }
        _lvGlobalUnrendered.EndUpdate();
    }

    private List<SessionShotEntry> ResolveBriefShots()
    {
        var bySeq = _store.Manifest.Shots
            .Where(s => !s.IsVideo)
            .GroupBy(s => s.Sequence)
            .ToDictionary(g => g.Key, g => g.First());
        var chosen = new List<SessionShotEntry>();

        foreach (ListViewItem item in _lvScreens.CheckedItems)
        {
            if (item.Tag is ScreenIaReport r && bySeq.TryGetValue(r.Sequence, out var s))
                chosen.Add(s);
        }
        if (chosen.Count == 0 && _lvScreens.SelectedItems.Count > 0 &&
            _lvScreens.SelectedItems[0].Tag is ScreenIaReport sel && bySeq.TryGetValue(sel.Sequence, out var single))
        {
            chosen.Add(single);
        }
        if (chosen.Count == 0)
            chosen.AddRange(_store.Manifest.Shots.Where(s => !s.IsVideo).OrderBy(s => s.Sequence).Take(4));

        return chosen.OrderBy(s => s.Sequence).ToList();
    }

    private async Task<string?> RegenerateBriefPreviewAsync()
    {
        if (IsDisposed || Disposing) return null;
        int myVersion = ++_briefVersion;
        var shots = ResolveBriefShots();
        var opts = new RedesignBriefOptions(
            IncludeStyleDna: _chkBriefStyleDna.Checked,
            IncludeQaFindings: _chkBriefQa.Checked,
            IncludeThreeClientParity: _chkBriefParity.Checked);

        _btnRegenBrief.Enabled = false;
        _btnCopyBrief.Enabled = false;
        _btnSaveBrief.Enabled = false;
        try
        {
            string md = await Task.Run(() => InfoArchAnalyzer.BuildRedesignBrief(_store, shots, opts));
            if (IsDisposed || Disposing || myVersion != _briefVersion) return null;
            _txtBriefPreview.Text = md;
            return md;
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
                _lblSummary.Text = $"Could not build redesign brief: {ex.Message}";
            return null;
        }
        finally
        {
            if (!IsDisposed && !Disposing && myVersion == _briefVersion)
            {
                _btnRegenBrief.Enabled = true;
                _btnCopyBrief.Enabled = true;
                _btnSaveBrief.Enabled = true;
            }
        }
    }

    private async Task CopyCurrentBriefAsync()
    {
        string? md = await RegenerateBriefPreviewAsync();
        if (md == null || IsDisposed || Disposing) return;
        try
        {
            Clipboard.SetText(md);
            int count = ResolveBriefShots().Count;
            _lblSummary.Text = $"Copied Redesign Brief ({count} screen(s), {md.Length:N0} chars) to clipboard.";
        }
        catch (Exception ex)
        {
            _lblSummary.Text = $"Clipboard unavailable: {ex.Message}";
        }
    }

    private async Task SaveCurrentBriefAsync()
    {
        string? md = await RegenerateBriefPreviewAsync();
        if (md == null || IsDisposed || Disposing) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Save Redesign Brief Markdown",
            Filter = "Markdown (*.md)|*.md",
            FileName = $"{Path.GetFileName(_store.OutputDirectory)}_redesign_brief.md"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(sfd.FileName, md, new UTF8Encoding(false));
            _lblSummary.Text = $"Saved Redesign Brief -> {Path.GetFileName(sfd.FileName)}";
        }
        catch (Exception ex)
        {
            _lblSummary.Text = $"Could not save redesign brief: {ex.Message}";
        }
    }

    private static ListView MakeStyledListView() => new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        BackColor = DarkTheme.InputBg,
        ForeColor = DarkTheme.Text,
        BorderStyle = BorderStyle.None,
        Font = DarkTheme.UiFont
    };
}
