using System.Drawing;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// Cross-Session Global Search dialog (<c>Ctrl+Shift+F</c>) searching across every session under
/// the shots root at once by <c>feed:</c>, <c>modal:</c>, <c>screen:</c>, <c>room:</c>,
/// <c>triage:</c>, <c>tag:</c>, <c>client:</c>, <c>session:</c>, <c>rule:</c>, <c>ocr:</c>,
/// <c>note:</c>, or free text. Double-clicking any result switches Studio straight to that session &amp; shot.
/// </summary>
public sealed class GlobalSearchDialog : Form
{
    private readonly SessionManager _manager;
    private readonly string? _repoRootPath;

    private readonly TextBox _txtQuery;
    private readonly Button _btnSearch;
    private readonly Label _lblStatus;
    private readonly ListView _lvResults;
    private CancellationTokenSource? _searchCts;

    public event Action<string, int>? JumpToSessionShotRequested;

    private int S(int px) => DarkTheme.S(this, px);

    public GlobalSearchDialog(SessionManager manager, string? repoRootPath, string? initialQuery = null)
    {
        _manager = manager;
        _repoRootPath = repoRootPath;

        Text = "Global Search Across All Sessions — TacSim Shot Studio";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(S(1180), S(740));
        MinimumSize = new Size(S(860), S(540));
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        KeyPreview = true;
        HandleCreated += (_, _) => DarkTheme.EnableDarkTitleBar(this);

        // ── Top Search Strip ─────────────────────────────────────────
        var topHost = new DarkTheme.AutoHeightPanel
        {
            Dock = DockStyle.Top,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(S(14), S(10), S(14), S(10)),
            Margin = new Padding(0)
        };
        topHost.Paint += (_, e) =>
        {
            using var p = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(p, 0, topHost.Height - 1, topHost.Width, topHost.Height - 1);
        };

        var queryRow = new DarkTheme.AutoHeightPanel
        {
            Dock = DockStyle.Top,
            Padding = new Padding(0, 0, 0, S(6)),
            Margin = new Padding(0)
        };

        _txtQuery = DarkTheme.MakeTextBox("Search all sessions: feed:port.trade modal:trade triage:NeedsRedesign rule:LowTextContrast ocr:\"credits\" ...");
        _txtQuery.Dock = DockStyle.Fill;
        _txtQuery.Font = DarkTheme.UiFontBold;
        if (!string.IsNullOrWhiteSpace(initialQuery))
            _txtQuery.Text = initialQuery;
        _txtQuery.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await RunSearchAsync();
            }
        };

        var rightBtns = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Padding = new Padding(S(8), 0, 0, 0),
            Margin = new Padding(0)
        };
        _btnSearch = DarkTheme.MakeScaledButton(this, "🔎 Search", primary: true, minLogicalHeight: 30);
        _btnSearch.Click += async (_, _) => await RunSearchAsync();
        var btnClear = DarkTheme.MakeScaledButton(this, "Clear", minLogicalHeight: 30);
        btnClear.Click += async (_, _) =>
        {
            _txtQuery.Clear();
            await RunSearchAsync();
        };
        rightBtns.Controls.AddRange([_btnSearch, btnClear]);

        queryRow.Controls.Add(_txtQuery);
        queryRow.Controls.Add(rightBtns);

        // Quick filter chips
        var chipRow = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Top,
            Padding = new Padding(0, S(2), 0, S(2)),
            Margin = new Padding(0)
        };
        var lblChips = new Label
        {
            Text = "Quick filters:",
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Margin = new Padding(0, S(6), S(6), 0)
        };
        chipRow.Controls.Add(lblChips);

        string[] chips =
        [
            "triage:NeedsRedesign",
            "triage:Bug",
            "feed:",
            "modal:",
            "ocr:",
            "rule:LowTextContrast",
            "rule:ExcessiveUiCoverage",
            "rule:StaleOrBrokenPortFeed",
            "client:unity",
            "client:web",
            "client:terminal"
        ];
        foreach (string chip in chips)
        {
            string token = chip;
            var btn = DarkTheme.MakeScaledButton(this, token, minLogicalHeight: 24, padX: 7, padY: 2);
            btn.Font = DarkTheme.SmallFont;
            btn.Margin = new Padding(S(2), S(2), S(2), S(2));
            btn.Click += async (_, _) =>
            {
                string cur = _txtQuery.Text.Trim();
                _txtQuery.Text = string.IsNullOrEmpty(cur) ? token : $"{cur} {token}";
                _txtQuery.SelectionStart = _txtQuery.Text.Length;
                _txtQuery.Focus();
                if (!token.EndsWith(':'))
                    await RunSearchAsync();
            };
            chipRow.Controls.Add(btn);
        }

        _lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Height = S(22),
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(0, S(4), 0, 0),
            Text = "Type a query and press Enter. Prefix with '-' to exclude (e.g. -triage:Approved). Double-click a result to open."
        };

        topHost.Controls.Add(_lblStatus);
        topHost.Controls.Add(chipRow);
        topHost.Controls.Add(queryRow);

        // ── Results Table ────────────────────────────────────────────
        _lvResults = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.None,
            Font = DarkTheme.UiFont
        };
        _lvResults.Columns.Add("Session", S(190));
        _lvResults.Columns.Add("Shot", S(66));
        _lvResults.Columns.Add("Client", S(76));
        _lvResults.Columns.Add("Triage", S(112));
        _lvResults.Columns.Add("Title / Screen", S(260));
        _lvResults.Columns.Add("Matched", S(150));
        _lvResults.Columns.Add("Snippet", S(300));
        _lvResults.DoubleClick += (_, _) => OpenSelectedHit();
        _lvResults.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                OpenSelectedHit();
            }
        };

        Controls.Add(_lvResults);
        Controls.Add(topHost);

        Load += async (_, _) =>
        {
            DarkTheme.FitAndCenterDialog(this, logicalWidth: 1180, logicalHeight: 740, minLogicalWidth: 860, minLogicalHeight: 540);
            _txtQuery.Focus();
            await RunSearchAsync();
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _searchCts?.Cancel();
            _searchCts?.Dispose();
            _searchCts = null;
        }
        base.Dispose(disposing);
    }

    private async Task RunSearchAsync()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        string query = _txtQuery.Text.Trim();
        _lblStatus.ForeColor = DarkTheme.Accent;
        _lblStatus.Text = string.IsNullOrEmpty(query)
            ? "Listing recent shots across all sessions..."
            : $"Searching all sessions for: {query} ...";
        UseWaitCursor = true;
        try
        {
            var result = await Task.Run(
                () => GlobalSessionSearch.SearchAllSessions(_manager, query, _repoRootPath, maxResults: 300, ct),
                ct);

            if (IsDisposed || ct.IsCancellationRequested) return;

            _lvResults.BeginUpdate();
            _lvResults.Items.Clear();
            foreach (var hit in result.Hits)
            {
                var item = new ListViewItem(hit.SessionName) { Tag = hit };
                item.SubItems.Add($"#{hit.Shot.Sequence:D3}");
                item.SubItems.Add(hit.ClientKind);
                item.SubItems.Add(hit.Shot.TriageStatus ?? string.Empty);
                item.SubItems.Add(hit.Shot.InferredTitle);
                item.SubItems.Add(string.Join(", ", hit.MatchedReasons));
                item.SubItems.Add(hit.Snippet);
                if (string.Equals(hit.Shot.TriageStatus, "Bug", StringComparison.OrdinalIgnoreCase))
                    item.ForeColor = DarkTheme.Danger;
                else if (string.Equals(hit.Shot.TriageStatus, "NeedsRedesign", StringComparison.OrdinalIgnoreCase))
                    item.ForeColor = DarkTheme.Warning;
                else if (string.Equals(hit.Shot.TriageStatus, "Approved", StringComparison.OrdinalIgnoreCase))
                    item.ForeColor = DarkTheme.Success;
                _lvResults.Items.Add(item);
            }
            _lvResults.EndUpdate();

            _lblStatus.ForeColor = result.Hits.Count > 0 ? DarkTheme.Success : DarkTheme.Muted;
            _lblStatus.Text =
                $"{result.Hits.Count} match(es) across {result.SessionsScanned} session(s) ({result.ShotsScanned} shot(s) scanned in {result.ElapsedMs} ms). Double-click to open.";
        }
        catch (OperationCanceledException)
        {
            // Newer search superseded this one
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Danger;
                _lblStatus.Text = $"Search failed: {ex.Message}";
            }
        }
        finally
        {
            if (!IsDisposed && !ct.IsCancellationRequested)
                UseWaitCursor = false;
        }
    }

    private void OpenSelectedHit()
    {
        if (_lvResults.SelectedItems.Count == 0 || _lvResults.SelectedItems[0].Tag is not GlobalSearchHit hit)
            return;
        JumpToSessionShotRequested?.Invoke(hit.SessionFullPath, hit.Shot.Sequence);
    }
}
