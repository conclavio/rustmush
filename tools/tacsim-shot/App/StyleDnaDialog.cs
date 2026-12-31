using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;
using TacSimShot.Audit;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// Cross-screen Style DNA &amp; Visual Consistency Audit dialog showing palette drift by color family,
/// OCR typography scale histogram, chrome-vs-viewport density ranking, and 1-click Design Token
/// / Swatch Card export.
/// </summary>
public sealed class StyleDnaDialog : Form
{
    private readonly SessionStore _store;
    private StyleDnaReport? _report;
    private Bitmap? _swatchCardBmp;
    private bool _running;
    private CancellationTokenSource? _analysisCts;

    private readonly Label _lblScoreBadge;
    private readonly Label _lblSummary;
    private readonly Button _btnRerun;
    private readonly Button _btnExportBundle;
    private readonly Button _btnCopyCss;
    private readonly Button _btnCopyUnity;

    private readonly Panel _paletteHost;
    private readonly ListView _lvFindings;
    private readonly ListView _lvTypography;
    private readonly Label _lblTypeSummary;
    private readonly ListView _lvChrome;
    private readonly Label _lblChromeSummary;
    private readonly PictureBox _picSwatchCard;
    private readonly ComboBox _cmbTokenFormat;
    private readonly TextBox _txtTokenPreview;

    public event Action<int>? JumpToShotRequested;

    private int S(int px) => DarkTheme.S(this, px);

    public StyleDnaDialog(SessionStore store)
    {
        _store = store;

        Text = $"Style DNA & Visual Consistency — {store.Manifest.SessionName}";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(S(1260), S(820));
        MinimumSize = new Size(S(900), S(620));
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
            Text = "STYLE —",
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
            Text = "Analyzing cross-screen palette, typography ramp, and viewport chrome budget..."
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
        _btnRerun = DarkTheme.MakeScaledButton(this, "↻ Re-analyze", primary: true);
        _btnRerun.Click += async (_, _) => await RunAnalysisAsync();
        _btnCopyCss = DarkTheme.MakeScaledButton(this, "Copy CSS");
        _btnCopyCss.Click += (_, _) => CopyTokenText(StyleDnaAnalyzer.BuildCssVariables, "CSS variables");
        _btnCopyUnity = DarkTheme.MakeScaledButton(this, "Copy Unity C#");
        _btnCopyUnity.Click += (_, _) => CopyTokenText(StyleDnaAnalyzer.BuildUnityThemeStub, "Unity C# tokens");
        _btnExportBundle = DarkTheme.MakeScaledButton(this, "Export Tokens + Swatch...");
        _btnExportBundle.Click += (_, _) => ExportTokenBundle();
        actions.Controls.AddRange([_btnRerun, _btnCopyCss, _btnCopyUnity, _btnExportBundle]);

        header.Controls.Add(_lblSummary);
        header.Controls.Add(leftHdr);
        header.Controls.Add(actions);

        // ── Tabs ─────────────────────────────────────────────────────
        var tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            Font = DarkTheme.UiFontBold
        };

        // TAB 1: Palette DNA & Consistency Findings
        var tabPalette = new TabPage("Palette & Drift") { BackColor = DarkTheme.Bg, ForeColor = DarkTheme.Text };
        var palSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = S(5),
            BackColor = DarkTheme.Border
        };
        palSplit.Panel1.BackColor = DarkTheme.Bg;
        palSplit.Panel2.BackColor = DarkTheme.Surface;

        _paletteHost = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = DarkTheme.Bg,
            Padding = new Padding(S(12))
        };
        palSplit.Panel1.Controls.Add(_paletteHost);

        var lblFindHdr = new Label
        {
            Dock = DockStyle.Top,
            Height = S(28),
            BackColor = DarkTheme.SurfaceElevated,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            Padding = new Padding(S(10), S(5), S(10), S(4)),
            Text = "CROSS-SCREEN STYLE CONSISTENCY FINDINGS (Double-click to jump to affected shot)"
        };
        _lvFindings = MakeStyledListView();
        _lvFindings.Columns.Add("Severity", S(86));
        _lvFindings.Columns.Add("Category", S(155));
        _lvFindings.Columns.Add("Finding", S(320));
        _lvFindings.Columns.Add("Detail", S(580));
        _lvFindings.DoubleClick += (_, _) =>
        {
            if (_lvFindings.SelectedItems.Count > 0 &&
                _lvFindings.SelectedItems[0].Tag is StyleDnaFinding f &&
                f.AffectedSequences.Count > 0)
            {
                JumpToShotRequested?.Invoke(f.AffectedSequences[0]);
            }
        };
        palSplit.Panel2.Controls.Add(_lvFindings);
        palSplit.Panel2.Controls.Add(lblFindHdr);
        tabPalette.Controls.Add(palSplit);

        // TAB 2: Typography Ramp
        var tabType = new TabPage("Typography Ramp") { BackColor = DarkTheme.Bg, ForeColor = DarkTheme.Text };
        _lblTypeSummary = new Label
        {
            Dock = DockStyle.Top,
            Height = S(36),
            BackColor = Color.FromArgb(14, 21, 33),
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.UiFontBold,
            Padding = new Padding(S(14), S(8), S(14), S(6)),
            Text = "Typography scale summary"
        };
        _lvTypography = MakeStyledListView();
        _lvTypography.Columns.Add("Height (px)", S(105));
        _lvTypography.Columns.Add("Cluster Role", S(130));
        _lvTypography.Columns.Add("OCR Lines", S(110));
        _lvTypography.Columns.Add("Screens", S(95));
        _lvTypography.Columns.Add("Share", S(95));
        _lvTypography.Columns.Add("Distribution", S(440));
        tabType.Controls.Add(_lvTypography);
        tabType.Controls.Add(_lblTypeSummary);

        // TAB 3: Chrome vs Viewport Budget
        var tabChrome = new TabPage("Chrome Budget") { BackColor = DarkTheme.Bg, ForeColor = DarkTheme.Text };
        _lblChromeSummary = new Label
        {
            Dock = DockStyle.Top,
            Height = S(36),
            BackColor = Color.FromArgb(14, 21, 33),
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.UiFontBold,
            Padding = new Padding(S(14), S(8), S(14), S(6)),
            Text = "Chrome vs. viewport budget summary (double-click any screen to jump in Studio)"
        };
        _lvChrome = MakeStyledListView();
        _lvChrome.Columns.Add("Shot", S(74));
        _lvChrome.Columns.Add("Screen / Title", S(340));
        _lvChrome.Columns.Add("Client", S(92));
        _lvChrome.Columns.Add("Mode", S(100));
        _lvChrome.Columns.Add("UI Coverage", S(110));
        _lvChrome.Columns.Add("Budget", S(96));
        _lvChrome.Columns.Add("OCR Lines", S(96));
        _lvChrome.Columns.Add("UI Boxes", S(90));
        _lvChrome.DoubleClick += (_, _) =>
        {
            if (_lvChrome.SelectedItems.Count > 0 && _lvChrome.SelectedItems[0].Tag is ScreenChromeMetric m)
                JumpToShotRequested?.Invoke(m.Sequence);
        };
        tabChrome.Controls.Add(_lvChrome);
        tabChrome.Controls.Add(_lblChromeSummary);

        // TAB 4: Tokens & Swatch Card Preview
        var tabTokens = new TabPage("Tokens & Swatch Card") { BackColor = DarkTheme.Bg, ForeColor = DarkTheme.Text };
        var tokSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = S(5),
            BackColor = DarkTheme.Border
        };
        tokSplit.Panel1.BackColor = DarkTheme.Bg;
        tokSplit.Panel2.BackColor = DarkTheme.Surface;

        _picSwatchCard = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = DarkTheme.Bg
        };
        var swatchTop = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Top,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(S(10), S(6), S(10), S(6))
        };
        var btnSaveCard = DarkTheme.MakeScaledButton(this, "Save Swatch Card PNG...", primary: true);
        btnSaveCard.Click += (_, _) => SaveSwatchCardPng();
        swatchTop.Controls.Add(btnSaveCard);
        tokSplit.Panel1.Controls.Add(_picSwatchCard);
        tokSplit.Panel1.Controls.Add(swatchTop);

        var tokTop = new DarkTheme.WrappingFlowPanel
        {
            Dock = DockStyle.Top,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(S(10), S(6), S(10), S(6))
        };
        var lblFmt = new Label { Text = "Format:", UseMnemonic = false, ForeColor = DarkTheme.Accent, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(0, S(7), S(6), 0) };
        _cmbTokenFormat = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallBold,
            Width = S(220),
            Margin = new Padding(0, S(3), S(8), 0)
        };
        _cmbTokenFormat.Items.AddRange(["W3C design-tokens.json", "CSS Custom Properties (.css)", "Unity Theme Stub (.cs)"]);
        _cmbTokenFormat.SelectedIndex = 0;
        _cmbTokenFormat.SelectedIndexChanged += (_, _) => RefreshTokenPreview();
        var btnCopyCur = DarkTheme.MakeScaledButton(this, "Copy Preview");
        tokTop.Controls.AddRange([lblFmt, _cmbTokenFormat, btnCopyCur]);

        _txtTokenPreview = new TextBox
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
        btnCopyCur.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_txtTokenPreview.Text))
            {
                TryCopyToClipboard(_txtTokenPreview.Text, "Copied token preview to clipboard.");
            }
        };
        tokSplit.Panel2.Controls.Add(_txtTokenPreview);
        tokSplit.Panel2.Controls.Add(tokTop);
        tabTokens.Controls.Add(tokSplit);

        tabs.TabPages.AddRange([tabPalette, tabType, tabChrome, tabTokens]);

        bool tokSplitInitialized = false;
        void EnsureTokSplitSized()
        {
            if (tokSplitInitialized || tokSplit.IsDisposed || tokSplit.Width <= 200) return;
            if (DarkTheme.SetSafeSplitterDistance(tokSplit, Math.Max(S(380), (int)(tokSplit.Width * 0.56))))
                tokSplitInitialized = true;
        }
        tabs.SelectedIndexChanged += (_, _) =>
        {
            if (tabs.SelectedTab == tabTokens) EnsureTokSplitSized();
        };
        tokSplit.SizeChanged += (_, _) =>
        {
            if (tabs.SelectedTab == tabTokens) EnsureTokSplitSized();
        };

        Controls.Add(tabs);
        Controls.Add(header);

        Load += async (_, _) =>
        {
            DarkTheme.FitAndCenterDialog(this, logicalWidth: 1260, logicalHeight: 820, minLogicalWidth: 900, minLogicalHeight: 620);
            DarkTheme.SetSafeSplitterDistance(palSplit, Math.Max(S(240), (int)(palSplit.Height * 0.56)));
            await RunAnalysisAsync();
        };
        FormClosing += (_, _) =>
        {
            try { _analysisCts?.Cancel(); } catch { }
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { _analysisCts?.Cancel(); } catch { }
            _analysisCts?.Dispose();
            _analysisCts = null;
            _picSwatchCard.Image = null;
            _swatchCardBmp?.Dispose();
            _swatchCardBmp = null;
        }
        base.Dispose(disposing);
    }

    private async Task RunAnalysisAsync()
    {
        if (_running || IsDisposed || Disposing) return;
        _running = true;
        _btnRerun.Enabled = false;
        _lblSummary.Text = "Quantizing UI palettes, clustering OCR type sizes, and ranking chrome density...";
        UseWaitCursor = true;
        _analysisCts?.Cancel();
        _analysisCts?.Dispose();
        var cts = new CancellationTokenSource();
        _analysisCts = cts;
        try
        {
            var man = _store.Manifest;
            var shotsCopy = man.Shots.ToList();
            string name = man.SessionName;
            string dir = _store.OutputDirectory;
            var ct = cts.Token;

            var (report, cardBmp) = await Task.Run(() =>
            {
                var rep = StyleDnaAnalyzer.AnalyzeSession(name, dir, shotsCopy, options: null, ct);
                ct.ThrowIfCancellationRequested();
                var bmp = StyleDnaAnalyzer.RenderSwatchCardPng(rep);
                return (rep, bmp);
            }, ct);

            if (IsDisposed || Disposing || ct.IsCancellationRequested)
            {
                cardBmp.Dispose();
                return;
            }

            _report = report;
            _picSwatchCard.Image = null;
            _swatchCardBmp?.Dispose();
            _swatchCardBmp = cardBmp;
            _picSwatchCard.Image = _swatchCardBmp;

            _lblScoreBadge.Text = $"STYLE {report.OverallScore}/100";
            _lblScoreBadge.ForeColor = report.OverallScore >= 85 ? DarkTheme.Success
                : (report.OverallScore >= 60 ? DarkTheme.Warning : DarkTheme.Danger);
            _lblSummary.Text =
                $"Palette {report.PaletteScore}/100 ({report.TotalDistinctSwatches} swatches, {report.DriftingFamilyCount} drifting)  ·  " +
                $"Type {report.TypographyScore}/100 ({report.Typography.ClusteredStepCount} steps)  ·  " +
                $"Chrome {report.ChromeScore}/100 (median gameplay {report.Chrome.MedianGameplayCoverage:P0})";

            RenderPaletteCards(report);
            PopulateFindings(report);
            PopulateTypography(report);
            PopulateChrome(report);
            RefreshTokenPreview();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
            {
                _lblScoreBadge.Text = "ERROR";
                _lblScoreBadge.ForeColor = DarkTheme.Danger;
                _lblSummary.Text = $"Style DNA analysis failed: {ex.Message}";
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

    private void RenderPaletteCards(StyleDnaReport report)
    {
        _paletteHost.SuspendLayout();
        var oldControls = _paletteHost.Controls.Cast<Control>().ToArray();
        _paletteHost.Controls.Clear();
        foreach (var oldCtrl in oldControls) oldCtrl.Dispose();

        if (report.PaletteFamilies.Count == 0)
        {
            _paletteHost.Controls.Add(new Label
            {
                Text = "No screenshot pixel data found in this session yet.",
                ForeColor = DarkTheme.Muted,
                AutoSize = true,
                Location = new Point(S(14), S(14))
            });
            _paletteHost.ResumeLayout(true);
            return;
        }

        // Stack families top-to-bottom (Dock=Top added in reverse order so first family is at top)
        for (int idx = report.PaletteFamilies.Count - 1; idx >= 0; idx--)
        {
            var fam = report.PaletteFamilies[idx];
            var sec = new DarkTheme.AutoHeightPanel
            {
                Dock = DockStyle.Top,
                BackColor = DarkTheme.Surface,
                Padding = new Padding(S(12), S(8), S(12), S(10)),
                Margin = new Padding(0, 0, 0, S(10))
            };
            sec.Paint += (_, e) =>
            {
                using var p = new Pen(fam.HasDrift ? DarkTheme.Warning : DarkTheme.Border);
                e.Graphics.DrawRectangle(p, 0, 0, sec.Width - 1, sec.Height - 1);
            };

            var hdr = new Label
            {
                Dock = DockStyle.Top,
                Height = S(24),
                UseMnemonic = false,
                Font = DarkTheme.UiFontBold,
                ForeColor = fam.HasDrift ? DarkTheme.Warning : DarkTheme.Accent,
                Text = $"{fam.Family}  —  {fam.DistinctSwatchCount} swatch(es), {fam.TotalPixelShare:P1} UI share" +
                       (fam.HasDrift ? "  [PALETTE DRIFT]" : "")
            };

            var flow = new DarkTheme.WrappingFlowPanel
            {
                Dock = DockStyle.Top,
                Padding = new Padding(0, S(4), 0, 0),
                Margin = new Padding(0)
            };

            foreach (var sw in fam.Swatches.Take(12))
            {
                var card = new Panel
                {
                    Size = new Size(S(198), S(56)),
                    BackColor = DarkTheme.SurfaceElevated,
                    Margin = new Padding(0, 0, S(8), S(8)),
                    Cursor = Cursors.Hand
                };
                card.Paint += (_, e) =>
                {
                    using var p = new Pen(DarkTheme.Border);
                    e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1);
                };

                var chip = new Panel
                {
                    Location = new Point(S(6), S(6)),
                    Size = new Size(S(44), S(44)),
                    BackColor = Color.FromArgb(255, sw.R, sw.G, sw.B)
                };
                chip.Paint += (_, e) =>
                {
                    using var p = new Pen(DarkTheme.Border);
                    e.Graphics.DrawRectangle(p, 0, 0, chip.Width - 1, chip.Height - 1);
                };

                var lblHex = new Label
                {
                    Location = new Point(S(58), S(8)),
                    AutoSize = true,
                    Font = DarkTheme.MonoFont,
                    ForeColor = DarkTheme.Text,
                    Text = sw.Hex
                };
                var lblMeta = new Label
                {
                    Location = new Point(S(58), S(29)),
                    AutoSize = true,
                    Font = DarkTheme.SmallFont,
                    ForeColor = DarkTheme.Muted,
                    Text = $"{sw.PixelShare:P1} · {sw.ScreenCount} scr"
                };

                EventHandler copyHex = (_, _) =>
                {
                    TryCopyToClipboard(sw.Hex, $"Copied swatch {sw.Hex} ({fam.Family}) to clipboard.");
                };
                card.Click += copyHex;
                chip.Click += copyHex;
                lblHex.Click += copyHex;
                lblMeta.Click += copyHex;

                card.Controls.AddRange([chip, lblHex, lblMeta]);
                flow.Controls.Add(card);
            }

            sec.Controls.Add(flow);
            sec.Controls.Add(hdr);

            var spacer = new Panel { Dock = DockStyle.Top, Height = S(8), BackColor = DarkTheme.Bg };
            _paletteHost.Controls.Add(spacer);
            _paletteHost.Controls.Add(sec);
        }

        _paletteHost.ResumeLayout(true);
    }

    private void PopulateFindings(StyleDnaReport report)
    {
        _lvFindings.BeginUpdate();
        _lvFindings.Items.Clear();
        foreach (var f in report.Findings)
        {
            var item = new ListViewItem(f.Severity.ToString().ToUpperInvariant())
            {
                Tag = f,
                ForeColor = f.Severity == AuditSeverity.Error ? DarkTheme.Danger
                    : (f.Severity == AuditSeverity.Warning ? DarkTheme.Warning : DarkTheme.Accent)
            };
            item.SubItems.Add(f.Category);
            item.SubItems.Add(f.Title);
            item.SubItems.Add(f.Detail);
            _lvFindings.Items.Add(item);
        }
        if (report.Findings.Count == 0)
        {
            var ok = new ListViewItem("PASS") { ForeColor = DarkTheme.Success };
            ok.SubItems.Add("StyleDNA");
            ok.SubItems.Add("Consistent palette, type ramp, and chrome budget");
            ok.SubItems.Add("No visual drift thresholds exceeded in this session.");
            _lvFindings.Items.Add(ok);
        }
        _lvFindings.EndUpdate();
    }

    private void PopulateTypography(StyleDnaReport report)
    {
        var t = report.Typography;
        string ramp = string.Join(" · ", t.RecommendedRamp.Select(r => $"{r.Role} {r.CenterPx}px"));
        _lblTypeSummary.Text =
            $"{t.TotalOcrLines} OCR lines · {t.DistinctRawHeights} raw heights -> {t.ClusteredStepCount} clustered step(s) · " +
            $"Sub-11px: {t.SubMinimumRatio:P1} · Recommended ramp: {ramp}";

        _lvTypography.BeginUpdate();
        _lvTypography.Items.Clear();
        int maxLines = Math.Max(1, t.Histogram.Count > 0 ? t.Histogram.Max(h => h.LineCount) : 1);
        foreach (var b in t.Histogram)
        {
            int barLen = Math.Max(1, (int)Math.Round(34.0 * b.LineCount / maxLines));
            string bar = new string('█', barLen);
            var item = new ListViewItem($"{b.HeightPx} px")
            {
                ForeColor = b.HeightPx < 11 ? DarkTheme.Danger : DarkTheme.Text
            };
            item.SubItems.Add(b.AssignedStep);
            item.SubItems.Add(b.LineCount.ToString());
            item.SubItems.Add(b.ScreenCount.ToString());
            item.SubItems.Add($"{b.Share:P1}");
            item.SubItems.Add(bar);
            _lvTypography.Items.Add(item);
        }
        _lvTypography.EndUpdate();
    }

    private void PopulateChrome(StyleDnaReport report)
    {
        var c = report.Chrome;
        _lblChromeSummary.Text =
            $"Gameplay ({c.GameplayScreenCount}): median {c.MedianGameplayCoverage:P1}, p90 {c.P90GameplayCoverage:P1}, {c.GameplayOverBudgetCount} over 45% budget  ·  " +
            $"Modals ({c.ModalScreenCount}): median {c.MedianModalCoverage:P1}, {c.ModalOverBudgetCount} over 75%";

        _lvChrome.BeginUpdate();
        _lvChrome.Items.Clear();
        foreach (var scr in c.RankedScreens)
        {
            var item = new ListViewItem($"#{scr.Sequence:D3}")
            {
                Tag = scr,
                ForeColor = scr.ExceedsBudget ? (scr.HasModal ? DarkTheme.Warning : DarkTheme.Danger) : DarkTheme.Success
            };
            item.SubItems.Add(scr.Title);
            item.SubItems.Add(scr.ClientKind);
            item.SubItems.Add(scr.HasModal ? "Modal" : "Gameplay");
            item.SubItems.Add($"{scr.UiCoverageRatio:P1}");
            item.SubItems.Add($"≤ {scr.BudgetThreshold:P0}");
            item.SubItems.Add(scr.OcrLineCount.ToString());
            item.SubItems.Add(scr.DetectedRegionCount.ToString());
            _lvChrome.Items.Add(item);
        }
        _lvChrome.EndUpdate();
    }

    private void RefreshTokenPreview()
    {
        if (_report == null) return;
        _txtTokenPreview.Text = _cmbTokenFormat.SelectedIndex switch
        {
            1 => StyleDnaAnalyzer.BuildCssVariables(_report),
            2 => StyleDnaAnalyzer.BuildUnityThemeStub(_report),
            _ => StyleDnaAnalyzer.BuildDesignTokensJson(_report)
        };
    }

    private void TryCopyToClipboard(string text, string successMessage)
    {
        try
        {
            Clipboard.SetText(text);
            _lblSummary.Text = successMessage;
        }
        catch (Exception ex)
        {
            _lblSummary.Text = $"Clipboard unavailable: {ex.Message}";
        }
    }

    private void CopyTokenText(Func<StyleDnaReport, string> formatter, string label)
    {
        if (_report == null) return;
        TryCopyToClipboard(formatter(_report), $"Copied {label} to clipboard.");
    }

    private void SaveSwatchCardPng()
    {
        if (_swatchCardBmp == null) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Save Style DNA Swatch Card PNG",
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"{Path.GetFileName(_store.OutputDirectory)}_style-dna-swatch-card.png"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _swatchCardBmp.Save(sfd.FileName, ImageFormat.Png);
            _lblSummary.Text = $"Saved swatch card -> {Path.GetFileName(sfd.FileName)}";
        }
        catch (Exception ex)
        {
            _lblSummary.Text = $"Could not save swatch card: {ex.Message}";
        }
    }

    private void ExportTokenBundle()
    {
        if (_report == null) return;
        using var fbd = new FolderBrowserDialog { Description = "Choose folder to write Style DNA report, design-tokens.json, CSS, Unity C#, and Swatch Card PNG" };
        if (fbd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            StyleDnaAnalyzer.WriteTokenBundle(_report, fbd.SelectedPath);
            _lblSummary.Text = $"Exported Style DNA bundle (5 files) -> {fbd.SelectedPath}";
        }
        catch (Exception ex)
        {
            _lblSummary.Text = $"Could not export token bundle: {ex.Message}";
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
