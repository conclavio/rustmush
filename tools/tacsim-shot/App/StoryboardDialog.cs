using System.Drawing;
using TacSimShot.Compare;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// Storyboard &amp; Flow-Map curator dialog: displays session captures grouped by Location,
/// Stage, or Triage Status with modal-transition flow arrows, triage color strips, and
/// Up/Down sequence reordering persisted cleanly back into filenames and PNG tacsim.meta.
/// </summary>
public sealed class StoryboardDialog : Form
{
    private readonly SessionStore _store;
    private readonly string? _repoRootPath;
    private readonly ComboBox _cmbGroupBy;
    private readonly FlowLayoutPanel _boardFlow;
    private readonly Label _lblOrderStatus;
    private readonly Button _btnMoveLeft;
    private readonly Button _btnMoveRight;
    private readonly Button _btnApplyOrder;

    private List<SessionShotEntry> _workingOrder;
    private int _selectedSeq = -1;
    private bool _dirty;
    private readonly Dictionary<string, Bitmap> _thumbCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Panel Card, int Sequence)> _cardPanels = new();

    public event Action<int>? JumpToShotRequested;
    public bool OrderChanged { get; private set; }
    public bool HasPendingReorder => _dirty;

    public StoryboardDialog(SessionStore store, string? repoRootPath = null)
    {
        _store = store;
        _repoRootPath = repoRootPath;
        _workingOrder = store.Manifest.Shots.OrderBy(s => s.Sequence).ToList();

        Text = $"Storyboard & Flow Map — {store.Manifest.SessionName}";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(DarkTheme.S(this, 1340), DarkTheme.S(this, 840));
        MinimumSize = new Size(DarkTheme.S(this, 920), DarkTheme.S(this, 600));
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
            Padding = new Padding(DarkTheme.S(this, 12), DarkTheme.S(this, 8), DarkTheme.S(this, 12), DarkTheme.S(this, 8))
        };
        topBar.Paint += (_, e) =>
        {
            using var p = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(p, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
        };

        var lblGrp = new Label { Text = "Group By:", UseMnemonic = false, ForeColor = DarkTheme.Accent, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(0, DarkTheme.S(this, 8), DarkTheme.S(this, 6), 0) };
        _cmbGroupBy = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallBold,
            Width = DarkTheme.S(this, 210),
            Margin = new Padding(0, DarkTheme.S(this, 4), DarkTheme.S(this, 12), 0)
        };
        _cmbGroupBy.Items.AddRange(["Sequence Flow (Flat)", "Location / Room", "Stage / Phase", "Triage Status"]);
        _cmbGroupBy.SelectedIndex = 0;
        _cmbGroupBy.SelectedIndexChanged += (_, _) => RenderBoard();

        _btnMoveLeft = DarkTheme.MakeScaledButton(this, "← Move Earlier");
        _btnMoveLeft.Click += (_, _) => ShiftSelected(-1);
        _btnMoveRight = DarkTheme.MakeScaledButton(this, "Move Later →");
        _btnMoveRight.Click += (_, _) => ShiftSelected(+1);
        _btnApplyOrder = DarkTheme.MakeScaledButton(this, "Apply Reorder & Renumber", primary: true);
        _btnApplyOrder.Enabled = false;
        _btnApplyOrder.Click += (_, _) => ApplyReorder();

        var btnFlowGraph = DarkTheme.MakeScaledButton(this, "🔀 Flow Graph...");
        btnFlowGraph.Click += (_, _) =>
        {
            int? flowJumpSeq = null;
            using (var dlg = new FlowGraphDialog(_store, repoRootPath: _repoRootPath, overrideOrder: _dirty ? _workingOrder : null))
            {
                dlg.JumpToShotRequested += seq =>
                {
                    flowJumpSeq = seq;
                    dlg.Close();
                };
                dlg.ShowDialog(this);
            }
            if (flowJumpSeq.HasValue)
                JumpToShotRequested?.Invoke(flowJumpSeq.Value);
        };

        _lblOrderStatus = new Label
        {
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            Margin = new Padding(DarkTheme.S(this, 12), DarkTheme.S(this, 8), 0, 0),
            Text = "Click a card to select · Use arrows to reorder · Double-click to open in Studio"
        };

        topBar.Controls.AddRange([lblGrp, _cmbGroupBy, _btnMoveLeft, _btnMoveRight, _btnApplyOrder, btnFlowGraph, _lblOrderStatus]);

        _boardFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = DarkTheme.Bg,
            Padding = new Padding(DarkTheme.S(this, 14))
        };

        Controls.Add(_boardFlow);
        Controls.Add(topBar);

        Load += (_, _) =>
        {
            DarkTheme.FitAndCenterDialog(this, logicalWidth: 1340, logicalHeight: 840, minLogicalWidth: 920, minLogicalHeight: 600);
            RenderBoard();
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DisposeBoardControls();
            ClearThumbnails();
        }
        base.Dispose(disposing);
    }

    private void ClearThumbnails()
    {
        foreach (var bmp in _thumbCache.Values) bmp.Dispose();
        _thumbCache.Clear();
    }

    private void DisposeBoardControls()
    {
        _cardPanels.Clear();
        while (_boardFlow.Controls.Count > 0)
        {
            var ctrl = _boardFlow.Controls[0];
            _boardFlow.Controls.RemoveAt(0);
            ctrl.Dispose();
        }
    }

    private Bitmap? GetOrLoadCardThumbnail(string imgPath, long fileSize)
    {
        string key = $"{imgPath}|{fileSize}";
        if (_thumbCache.TryGetValue(key, out var cached)) return cached;
        try
        {
            using var full = ShotComparisonEngine.LoadBitmapUnlocked(imgPath);
            int maxW = 236, maxH = 132;
            double scale = Math.Min((double)maxW / Math.Max(1, full.Width), (double)maxH / Math.Max(1, full.Height));
            int tw = Math.Max(1, (int)Math.Round(full.Width * Math.Min(1.0, scale)));
            int th = Math.Max(1, (int)Math.Round(full.Height * Math.Min(1.0, scale)));
            var thumb = new Bitmap(tw, th);
            using (var g = Graphics.FromImage(thumb))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(full, 0, 0, tw, th);
            }
            _thumbCache[key] = thumb;
            return thumb;
        }
        catch
        {
            return null;
        }
    }

    private void UpdateCardSelectionVisuals()
    {
        foreach (var (card, seq) in _cardPanels)
        {
            if (card.IsDisposed) continue;
            bool selected = seq == _selectedSeq;
            card.BackColor = selected ? DarkTheme.Selection : DarkTheme.Surface;
            card.Invalidate();
        }
    }

    private void RenderBoard()
    {
        _boardFlow.SuspendLayout();
        DisposeBoardControls();

        int mode = _cmbGroupBy.SelectedIndex;
        if (mode == 0)
        {
            for (int i = 0; i < _workingOrder.Count; i++)
            {
                var shot = _workingOrder[i];
                _boardFlow.Controls.Add(CreateShotCard(shot, i + 1));
                if (i + 1 < _workingOrder.Count)
                    _boardFlow.Controls.Add(CreateFlowArrow(shot, _workingOrder[i + 1]));
            }
        }
        else
        {
            var groups = _workingOrder.GroupBy(s => mode switch
            {
                1 => string.IsNullOrWhiteSpace(s.Location) ? "(Unknown Location)" : s.Location,
                2 => string.IsNullOrWhiteSpace(s.Stage) ? "(Unclassified Stage)" : s.Stage!,
                _ => string.IsNullOrWhiteSpace(s.TriageStatus) ? "Untriaged" : s.TriageStatus!
            });

            foreach (var grp in groups)
            {
                var hdr = new Label
                {
                    Text = $"▸  {grp.Key}  ({grp.Count()} item{(grp.Count() == 1 ? "" : "s")})",
                    Width = Math.Max(800, _boardFlow.ClientSize.Width - 40),
                    Height = 30,
                    ForeColor = DarkTheme.Accent,
                    Font = DarkTheme.UiFontBold,
                    BackColor = DarkTheme.Surface,
                    Padding = new Padding(10, 5, 10, 4),
                    Margin = new Padding(4, 10, 4, 6)
                };
                _boardFlow.Controls.Add(hdr);
                _boardFlow.SetFlowBreak(hdr, true);

                var list = grp.ToList();
                for (int i = 0; i < list.Count; i++)
                {
                    _boardFlow.Controls.Add(CreateShotCard(list[i], _workingOrder.IndexOf(list[i]) + 1));
                    if (i + 1 < list.Count)
                        _boardFlow.Controls.Add(CreateFlowArrow(list[i], list[i + 1]));
                }
                if (_boardFlow.Controls.Count > 0)
                    _boardFlow.SetFlowBreak(_boardFlow.Controls[_boardFlow.Controls.Count - 1], true);
            }
        }

        _boardFlow.ResumeLayout();
    }

    private Control CreateShotCard(SessionShotEntry shot, int displayIndex)
    {
        bool selected = shot.Sequence == _selectedSeq;
        Color triageColor = TriageColor(shot.TriageStatus);

        var card = new Panel
        {
            Width = 248,
            Height = 224,
            BackColor = selected ? DarkTheme.Selection : DarkTheme.Surface,
            Margin = new Padding(4, 6, 4, 6),
            Padding = new Padding(6),
            Cursor = Cursors.Hand
        };
        card.Paint += (_, e) =>
        {
            bool isSel = shot.Sequence == _selectedSeq;
            using var bar = new SolidBrush(triageColor);
            e.Graphics.FillRectangle(bar, 0, 0, card.Width, 4);
            using var pen = new Pen(isSel ? DarkTheme.Accent : DarkTheme.Border, isSel ? 2f : 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };

        var pic = new PictureBox
        {
            Dock = DockStyle.Top,
            Height = 132,
            BackColor = Color.FromArgb(7, 10, 16),
            SizeMode = PictureBoxSizeMode.Zoom,
            Margin = new Padding(0, 4, 0, 4)
        };
        string? imgPath = shot.IsVideo
            ? (!string.IsNullOrEmpty(shot.PosterFileName) ? Path.Combine(_store.OutputDirectory, shot.PosterFileName.Replace('/', Path.DirectorySeparatorChar)) : null)
            : Path.Combine(_store.OutputDirectory, shot.FileName);
        if (imgPath != null && File.Exists(imgPath))
        {
            pic.Image = GetOrLoadCardThumbnail(imgPath, shot.FileSizeBytes);
        }

        var lblTitle = new Label
        {
            Dock = DockStyle.Top,
            Height = 22,
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.SmallBold,
            AutoEllipsis = true,
            Text = $"#{displayIndex:D3}  {shot.InferredTitle}"
        };

        string modals = shot.OpenModals.Count > 0 ? $"Modals: {string.Join(", ", shot.OpenModals)}" : shot.Location;
        var lblSub = new Label
        {
            Dock = DockStyle.Top,
            Height = 20,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            AutoEllipsis = true,
            Text = modals
        };

        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(shot.TriageStatus)) metaParts.Add($"[{shot.TriageStatus}]");
        if (shot.AnnotationCount > 0) metaParts.Add($"📌 {shot.AnnotationCount}");
        if (shot.WarningCount > 0) metaParts.Add($"⚠ {shot.WarningCount}");
        if (metaParts.Count == 0) metaParts.Add($"{shot.Width}×{shot.Height}");

        var lblMeta = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 20,
            ForeColor = triageColor,
            Font = DarkTheme.SmallBold,
            Text = string.Join("  ·  ", metaParts)
        };

        void OnClick(object? s, EventArgs e)
        {
            _selectedSeq = shot.Sequence;
            UpdateCardSelectionVisuals();
        }
        void OnDoubleClick(object? s, EventArgs e) => JumpToShotRequested?.Invoke(shot.Sequence);

        foreach (Control c in new Control[] { card, pic, lblTitle, lblSub, lblMeta })
        {
            c.Click += OnClick;
            c.DoubleClick += OnDoubleClick;
        }

        card.Controls.Add(lblMeta);
        card.Controls.Add(lblSub);
        card.Controls.Add(lblTitle);
        card.Controls.Add(pic);
        _cardPanels.Add((card, shot.Sequence));
        return card;
    }

    private static Control CreateFlowArrow(SessionShotEntry from, SessionShotEntry to)
    {
        string transition = "→";
        if (!string.Equals(from.RoomId, to.RoomId, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(to.RoomId))
            transition = "ROOM\n→";
        else if (to.OpenModals.Count > from.OpenModals.Count)
            transition = "MODAL\n→";

        return new Label
        {
            Text = transition,
            Width = 42,
            Height = 224,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            TextAlign = ContentAlignment.MiddleCenter,
            Margin = new Padding(0)
        };
    }

    private void ShiftSelected(int delta)
    {
        int idx = _workingOrder.FindIndex(s => s.Sequence == _selectedSeq);
        if (idx < 0) return;
        int next = idx + delta;
        if (next < 0 || next >= _workingOrder.Count) return;

        (_workingOrder[idx], _workingOrder[next]) = (_workingOrder[next], _workingOrder[idx]);
        _dirty = true;
        _btnApplyOrder.Enabled = true;
        _lblOrderStatus.ForeColor = DarkTheme.Warning;
        _lblOrderStatus.Text = "Order modified — click 'Apply Reorder & Renumber' to save.";
        RenderBoard();
    }

    private void ApplyReorder()
    {
        if (!_dirty) return;
        int selIdx = _workingOrder.FindIndex(s => s.Sequence == _selectedSeq);
        var seqs = _workingOrder.Select(s => s.Sequence).ToList();
        try
        {
            if (_store.ReorderShots(seqs))
            {
                OrderChanged = true;
                _dirty = false;
                _btnApplyOrder.Enabled = false;
                _workingOrder = _store.Manifest.Shots.OrderBy(s => s.Sequence).ToList();
                _selectedSeq = selIdx >= 0 && selIdx < _workingOrder.Count ? _workingOrder[selIdx].Sequence : -1;
                ClearThumbnails();
                _lblOrderStatus.ForeColor = DarkTheme.Success;
                _lblOrderStatus.Text = "Reordered and renumbered cleanly on disk.";
                RenderBoard();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _lblOrderStatus.ForeColor = DarkTheme.Danger;
            _lblOrderStatus.Text = $"Reorder failed (original files restored): {ex.Message}";
        }
    }

    public static Color TriageColor(string? status) => status?.ToLowerInvariant() switch
    {
        "needsredesign" or "needs redesign" => DarkTheme.Warning,
        "bug" => DarkTheme.Danger,
        "inprogress" or "in progress" => DarkTheme.Accent,
        "approved" => DarkTheme.Success,
        "archived" => DarkTheme.Muted,
        _ => DarkTheme.Border
    };
}
