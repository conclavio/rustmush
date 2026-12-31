using System.Diagnostics;
using System.Drawing;
using System.Text;
using TacSimShot.Audit;
using TacSimShot.Export;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// Auto-Inferred Navigation Flow Graph dialog showing screen/modal nodes, transition edges,
/// deep modal-chain &amp; dead-end diagnostics, 1-click Mermaid export, and Offline Review App launch.
/// </summary>
public sealed class FlowGraphDialog : Form
{
    private readonly SessionStore _store;
    private readonly string? _repoRootPath;
    private readonly IReadOnlyList<Models.SessionShotEntry>? _overrideOrder;
    private NavigationFlowGraph? _graph;

    private readonly Label _lblSummary;
    private readonly ListView _lvNodes;
    private readonly ListView _lvEdges;
    private readonly ListView _lvDiags;
    private readonly TextBox _txtMermaid;

    public event Action<int>? JumpToShotRequested;

    private int S(int px) => DarkTheme.S(this, px);

    public FlowGraphDialog(
        SessionStore store,
        string? repoRootPath,
        IReadOnlyList<Models.SessionShotEntry>? overrideOrder = null)
    {
        _store = store;
        _repoRootPath = repoRootPath;
        _overrideOrder = overrideOrder;

        Text = $"Navigation Flow Graph & Offline Review App — {store.Manifest.SessionName}";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(S(1240), S(800));
        MinimumSize = new Size(S(880), S(580));
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        KeyPreview = true;
        HandleCreated += (_, _) => DarkTheme.EnableDarkTitleBar(this);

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

        _lblSummary = new Label
        {
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            Margin = new Padding(S(12), S(7), 0, 0),
            Text = "Inferring screen flow graph..."
        };

        var btnCopyMermaid = DarkTheme.MakeScaledButton(this, "📋 Copy Mermaid Flowchart", primary: true);
        btnCopyMermaid.Click += (_, _) =>
        {
            if (_graph != null)
            {
                try
                {
                    Clipboard.SetText(NavigationFlowAnalyzer.ToMermaidFlowchart(_graph));
                    _lblSummary.Text = "Copied Mermaid flowchart to clipboard.";
                }
                catch (Exception ex)
                {
                    _lblSummary.Text = $"Clipboard unavailable: {ex.Message}";
                }
            }
        };

        var btnOpenFlowHtml = DarkTheme.MakeScaledButton(this, "🌐 Open Interactive flow.html");
        btnOpenFlowHtml.Click += (_, _) => WriteAndOpenFlowHtml();

        var btnRebuildIndex = DarkTheme.MakeScaledButton(this, "Open Offline Review App (index.html)");
        btnRebuildIndex.Click += (_, _) =>
        {
            try
            {
                _store.RebuildIndex();
                Process.Start(new ProcessStartInfo(_store.IndexHtmlPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _lblSummary.Text = $"Could not open index.html: {ex.Message}";
            }
        };

        topBar.Controls.AddRange([btnCopyMermaid, btnOpenFlowHtml, btnRebuildIndex, _lblSummary]);

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = DarkTheme.UiFontBold };

        // TAB 1: Nodes, Transitions & Diagnostics
        var tabGraph = new TabPage("Flow Nodes & Transitions") { BackColor = DarkTheme.Bg };
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = S(5), BackColor = DarkTheme.Border };
        var topSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterWidth = S(5), BackColor = DarkTheme.Border };

        _lvNodes = MakeListView();
        _lvNodes.Columns.Add("Node", S(240));
        _lvNodes.Columns.Add("Kind", S(84));
        _lvNodes.Columns.Add("First Shot", S(82));
        _lvNodes.Columns.Add("Visits", S(62));
        _lvNodes.Columns.Add("Depth", S(64));
        _lvNodes.Columns.Add("Status", S(94));
        _lvNodes.DoubleClick += (_, _) =>
        {
            if (_lvNodes.SelectedItems.Count > 0 && _lvNodes.SelectedItems[0].Tag is FlowNode n)
                JumpToShotRequested?.Invoke(n.FirstSequence);
        };
        topSplit.Panel1.Controls.Add(_lvNodes);

        _lvEdges = MakeListView();
        _lvEdges.Columns.Add("From", S(190));
        _lvEdges.Columns.Add("Trigger", S(170));
        _lvEdges.Columns.Add("To", S(190));
        _lvEdges.Columns.Add("Count", S(60));
        topSplit.Panel2.Controls.Add(_lvEdges);
        split.Panel1.Controls.Add(topSplit);

        var lblDiag = new Label { Dock = DockStyle.Top, Height = S(26), BackColor = DarkTheme.SurfaceElevated, ForeColor = DarkTheme.Warning, Font = DarkTheme.SmallBold, Padding = new Padding(S(10), S(4), S(10), 0), Text = "FLOW DIAGNOSTICS (Deep modal chains, dead-ends, uncaptured catalog screens)" };
        _lvDiags = MakeListView();
        _lvDiags.Columns.Add("Severity", S(86));
        _lvDiags.Columns.Add("Rule", S(180));
        _lvDiags.Columns.Add("Finding", S(280));
        _lvDiags.Columns.Add("Detail", S(560));
        split.Panel2.Controls.Add(_lvDiags);
        split.Panel2.Controls.Add(lblDiag);
        tabGraph.Controls.Add(split);

        // TAB 2: Mermaid Source
        var tabMermaid = new TabPage("Mermaid Source") { BackColor = DarkTheme.Bg };
        _txtMermaid = new TextBox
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
        tabMermaid.Controls.Add(_txtMermaid);

        tabs.TabPages.AddRange([tabGraph, tabMermaid]);
        Controls.Add(tabs);
        Controls.Add(topBar);

        Load += (_, _) =>
        {
            DarkTheme.FitAndCenterDialog(this, logicalWidth: 1240, logicalHeight: 800, minLogicalWidth: 880, minLogicalHeight: 580);
            DarkTheme.SetSafeSplitterDistance(split, Math.Max(S(240), (int)(split.Height * 0.62)));
            DarkTheme.SetSafeSplitterDistance(topSplit, Math.Max(S(320), (int)(topSplit.Width * 0.50)));
            Populate();
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    private void Populate()
    {
        var shots = _overrideOrder ?? _store.Manifest.Shots;
        var g = NavigationFlowAnalyzer.Analyze(
            _store.Manifest.SessionName,
            _store.OutputDirectory,
            shots,
            _repoRootPath,
            preserveInputOrder: _overrideOrder != null);
        _graph = g;
        _lblSummary.Text =
            $"{g.NodeCount} nodes · {g.EdgeCount} edges · Max modal chain: {g.MaxModalChainDepth} · Dead-ends: {g.DeadEndCount} · Uncaptured catalog: {g.UncapturedCatalogScreens.Count}";

        var labelById = g.Nodes.ToDictionary(n => n.NodeId, n => n.Label, StringComparer.OrdinalIgnoreCase);

        _lvNodes.BeginUpdate();
        _lvNodes.Items.Clear();
        foreach (var n in g.Nodes)
        {
            var it = new ListViewItem(n.Label)
            {
                Tag = n,
                ForeColor = n.IsDeadEnd ? DarkTheme.Danger : (n.Kind == "modal" ? DarkTheme.Accent : DarkTheme.Text)
            };
            it.SubItems.Add(n.Kind);
            it.SubItems.Add($"#{n.FirstSequence:D3}");
            it.SubItems.Add(n.VisitCount.ToString());
            it.SubItems.Add(n.ModalDepth.ToString());
            it.SubItems.Add(n.IsDeadEnd ? "DEAD-END" : (n.IsEntry ? "ENTRY" : (n.TriageStatus ?? "OK")));
            _lvNodes.Items.Add(it);
        }
        _lvNodes.EndUpdate();

        _lvEdges.BeginUpdate();
        _lvEdges.Items.Clear();
        foreach (var e in g.Edges)
        {
            var it = new ListViewItem(labelById.GetValueOrDefault(e.FromNodeId, e.FromNodeId));
            it.SubItems.Add(e.TriggerLabel);
            it.SubItems.Add(labelById.GetValueOrDefault(e.ToNodeId, e.ToNodeId));
            it.SubItems.Add(e.Count.ToString());
            _lvEdges.Items.Add(it);
        }
        _lvEdges.EndUpdate();

        _lvDiags.BeginUpdate();
        _lvDiags.Items.Clear();
        foreach (var d in g.Diagnostics)
        {
            var it = new ListViewItem(d.Severity.ToString().ToUpperInvariant())
            {
                ForeColor = d.Severity == AuditSeverity.Warning ? DarkTheme.Warning : DarkTheme.Accent
            };
            it.SubItems.Add(d.RuleId);
            it.SubItems.Add(d.Title);
            it.SubItems.Add(d.Detail);
            _lvDiags.Items.Add(it);
        }
        if (g.Diagnostics.Count == 0)
        {
            var ok = new ListViewItem("PASS") { ForeColor = DarkTheme.Success };
            ok.SubItems.Add("FlowClean");
            ok.SubItems.Add("Clean navigation graph");
            ok.SubItems.Add("No deep modal chains or dead-ends detected.");
            _lvDiags.Items.Add(ok);
        }
        _lvDiags.EndUpdate();

        _txtMermaid.Text = NavigationFlowAnalyzer.ToMermaidFlowchart(g);
    }

    private void WriteAndOpenFlowHtml()
    {
        try
        {
            string flowPath = Path.Combine(_store.OutputDirectory, "flow.html");
            string html = OfflineReviewAppBuilder.BuildOfflineReviewHtml(_store.Manifest, _store.OutputDirectory, _repoRootPath, startOnFlowTab: true);
            AtomicFile.Write(flowPath, html);
            _lblSummary.Text = $"Wrote interactive flow app -> {flowPath}";
            Process.Start(new ProcessStartInfo(flowPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _lblSummary.Text = $"Could not write/open flow.html: {ex.Message}";
        }
    }

    private static ListView MakeListView() => new()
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
