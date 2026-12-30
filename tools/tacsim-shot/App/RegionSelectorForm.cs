using System.Drawing;
using System.Drawing.Drawing2D;
using TacSimShot.Capture;
using TacSimShot.Models;

namespace TacSimShot.App;

public enum RegionSelectionAction
{
    Cancel = 0,
    CaptureShot = 1,
    RecordVideo = 2,
    SetRegionOnly = 3
}

/// <summary>
/// Full-client-area interactive selection overlay snapped directly over the TacSim 3D window.
/// Supports both click-drag-release and two-click (click top-left, move, click bottom-right),
/// renders live crosshairs &amp; pixel dimensions, and offers 1-click Capture Shot / Record Video / Set Region.
/// </summary>
public sealed class RegionSelectorForm : Form
{
    private const int DragThresholdPx = 10;
    private const int MinSelectionPx = 16;

    private readonly Bitmap _snapshot;
    private readonly WindowClientGeometry _geom;
    private readonly Rectangle? _previousRect;

    private Point _anchor;
    private Point _current;
    private Point _mousePos;
    private bool _isDragging;
    private bool _awaitingSecondClick;
    private Rectangle _selectedRect = Rectangle.Empty;
    private Rectangle _preClickRect = Rectangle.Empty;

    private readonly Panel _actionBar;
    private readonly Label _lblDims;

    public RegionSelectionAction ChosenAction { get; private set; } = RegionSelectionAction.Cancel;
    public CaptureRegion? SelectedRegion { get; private set; }

    public RegionSelectorForm(Bitmap clientSnapshot, WindowClientGeometry geom, CaptureRegion? existingRegion = null)
    {
        _snapshot = (Bitmap)clientSnapshot.Clone();
        _geom = geom;

        if (existingRegion != null)
        {
            var r = existingRegion.ResolveForClient(clientSnapshot.Width, clientSnapshot.Height);
            _previousRect = new Rectangle(r.X, r.Y, r.Width, r.Height);
        }

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(geom.ScreenX, geom.ScreenY, geom.ClientWidth, geom.ClientHeight);
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        BackColor = Color.Black;

        // Floating confirmation action bar shown once a rectangle is selected
        _actionBar = new Panel
        {
            Visible = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(10, 7, 10, 7),
            Cursor = Cursors.Default
        };
        _actionBar.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Accent, 1.5f);
            e.Graphics.DrawRectangle(pen, 0, 0, _actionBar.Width - 1, _actionBar.Height - 1);
        };

        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        _lblDims = new Label
        {
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.UiFontBold,
            AutoSize = true,
            Margin = new Padding(2, 8, 10, 0)
        };

        var btnCapture = DarkTheme.MakeButton("Capture Shot [Enter]", primary: true);
        btnCapture.Click += (_, _) => Confirm(RegionSelectionAction.CaptureShot);

        var btnRecord = DarkTheme.MakeButton("● Record Video", danger: true);
        btnRecord.BackColor = Color.FromArgb(148, 34, 46);
        btnRecord.ForeColor = Color.White;
        btnRecord.FlatAppearance.BorderColor = Color.FromArgb(220, 68, 82);
        btnRecord.FlatAppearance.MouseOverBackColor = Color.FromArgb(182, 42, 56);
        btnRecord.Click += (_, _) => Confirm(RegionSelectionAction.RecordVideo);

        var btnKeep = DarkTheme.MakeButton("Use Region Only");
        btnKeep.Click += (_, _) => Confirm(RegionSelectionAction.SetRegionOnly);

        var btnRedraw = DarkTheme.MakeButton("Redraw");
        btnRedraw.Click += (_, _) => ResetSelection();

        var btnCancel = DarkTheme.MakeButton("Cancel");
        btnCancel.Click += (_, _) => { ChosenAction = RegionSelectionAction.Cancel; DialogResult = DialogResult.Cancel; Close(); };

        flow.Controls.AddRange([_lblDims, btnCapture, btnRecord, btnKeep, btnRedraw, btnCancel]);
        _actionBar.Controls.Add(flow);
        Controls.Add(_actionBar);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            if (_isDragging || _awaitingSecondClick || !_selectedRect.IsEmpty)
            {
                if (_isDragging || _awaitingSecondClick)
                    ResetSelection();
                else
                {
                    ChosenAction = RegionSelectionAction.Cancel;
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            }
            else
            {
                ChosenAction = RegionSelectionAction.Cancel;
                DialogResult = DialogResult.Cancel;
                Close();
            }
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter && !_selectedRect.IsEmpty)
        {
            Confirm(RegionSelectionAction.CaptureShot);
            e.Handled = true;
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button == MouseButtons.Right)
        {
            if (_isDragging || _awaitingSecondClick || !_selectedRect.IsEmpty)
                ResetSelection();
            else
            {
                ChosenAction = RegionSelectionAction.Cancel;
                DialogResult = DialogResult.Cancel;
                Close();
            }
            return;
        }

        if (e.Button != MouseButtons.Left) return;

        Point pt = ClampToClient(e.Location);
        _mousePos = pt;

        // Confirm immediately on double-click inside the selection that existed before click 1
        if (e.Clicks >= 2 && !_preClickRect.IsEmpty && _preClickRect.Contains(pt))
        {
            _awaitingSecondClick = false;
            _isDragging = false;
            _selectedRect = _preClickRect;
            _preClickRect = Rectangle.Empty;
            Confirm(RegionSelectionAction.CaptureShot);
            return;
        }

        // If awaiting the second click (bottom-right) in two-click mode, complete immediately!
        if (_awaitingSecondClick)
        {
            _current = pt;
            _awaitingSecondClick = false;
            _preClickRect = Rectangle.Empty;
            FinalizeRectangle(NormalizeRect(_anchor, _current));
            return;
        }

        // Remember prior rect if click 1 landed inside it so a double-click can confirm
        _preClickRect = (!_selectedRect.IsEmpty && _selectedRect.Contains(pt))
            ? _selectedRect
            : Rectangle.Empty;

        // Start a fresh selection (whether from empty or redrawing after a prior box)
        _actionBar.Visible = false;
        _selectedRect = Rectangle.Empty;
        _anchor = pt;
        _current = pt;
        _isDragging = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point pt = ClampToClient(e.Location);
        _mousePos = pt;
        if (_isDragging || _awaitingSecondClick)
        {
            _current = pt;
            if (Math.Abs(pt.X - _anchor.X) >= DragThresholdPx || Math.Abs(pt.Y - _anchor.Y) >= DragThresholdPx)
                _preClickRect = Rectangle.Empty;
        }
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !_isDragging) return;

        Point pt = ClampToClient(e.Location);
        _current = pt;
        _isDragging = false;

        int dx = Math.Abs(pt.X - _anchor.X);
        int dy = Math.Abs(pt.Y - _anchor.Y);

        if (dx < DragThresholdPx && dy < DragThresholdPx)
        {
            // User clicked top-left without dragging far -> seamlessly switch to two-click mode!
            _awaitingSecondClick = true;
            Invalidate();
            return;
        }

        _preClickRect = Rectangle.Empty;
        FinalizeRectangle(NormalizeRect(_anchor, _current));
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && !_selectedRect.IsEmpty && _selectedRect.Contains(e.Location))
            Confirm(RegionSelectionAction.CaptureShot);
    }

    private void FinalizeRectangle(Rectangle rect)
    {
        if (rect.Width < MinSelectionPx || rect.Height < MinSelectionPx)
        {
            ResetSelection();
            return;
        }

        _preClickRect = Rectangle.Empty;
        _selectedRect = rect;
        _lblDims.Text = $"{rect.Width} × {rect.Height} px";
        _actionBar.Visible = true;
        _actionBar.PerformLayout();
        PositionActionBar(rect);
        Invalidate();
    }

    private void PositionActionBar(Rectangle rect)
    {
        int barW = _actionBar.Width;
        int barH = _actionBar.Height;
        int x = Math.Clamp(rect.Left, 12, Math.Max(12, ClientSize.Width - barW - 12));
        int y = rect.Bottom + 10;
        if (y + barH > ClientSize.Height - 12)
            y = rect.Top - barH - 10;
        if (y < 52)
            y = Math.Clamp(rect.Bottom - barH - 10, 52, Math.Max(52, ClientSize.Height - barH - 12));
        _actionBar.Location = new Point(x, y);
    }

    private void ResetSelection()
    {
        _isDragging = false;
        _awaitingSecondClick = false;
        _selectedRect = Rectangle.Empty;
        _actionBar.Visible = false;
        Invalidate();
    }

    private void Confirm(RegionSelectionAction action)
    {
        if (_selectedRect.IsEmpty) return;

        // Map form client pixels cleanly into snapshot pixel coordinates (handles any DPI scaling cleanly)
        double sx = _snapshot.Width / (double)Math.Max(1, ClientSize.Width);
        double sy = _snapshot.Height / (double)Math.Max(1, ClientSize.Height);
        int px = (int)Math.Round(_selectedRect.X * sx);
        int py = (int)Math.Round(_selectedRect.Y * sy);
        int pw = Math.Max(MinSelectionPx, (int)Math.Round(_selectedRect.Width * sx));
        int ph = Math.Max(MinSelectionPx, (int)Math.Round(_selectedRect.Height * sy));

        SelectedRegion = CaptureRegion.FromClientRect(px, py, pw, ph, _snapshot.Width, _snapshot.Height);
        ChosenAction = action;
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        // 1. Draw the frozen live TacSim 3D game frame at 1:1
        g.DrawImage(_snapshot, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));

        Rectangle activeRect = (_isDragging || _awaitingSecondClick)
            ? NormalizeRect(_anchor, _current)
            : _selectedRect;

        // 2. Dim everything outside the selected rectangle so the crop pops vividly
        using (var dimBrush = new SolidBrush(Color.FromArgb(135, 6, 10, 18)))
        {
            if (activeRect.Width > 0 && activeRect.Height > 0)
            {
                using var dimRegion = new Region(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                dimRegion.Exclude(activeRect);
                g.FillRegion(dimBrush, dimRegion);
            }
            else
            {
                g.FillRectangle(dimBrush, ClientRectangle);
            }
        }

        // 3. Draw previous active region hint (if any) when idle
        if (activeRect.IsEmpty && _previousRect.HasValue)
        {
            double invX = ClientSize.Width / (double)Math.Max(1, _snapshot.Width);
            double invY = ClientSize.Height / (double)Math.Max(1, _snapshot.Height);
            var pr = _previousRect.Value;
            var prevScreen = new Rectangle(
                (int)Math.Round(pr.X * invX),
                (int)Math.Round(pr.Y * invY),
                (int)Math.Round(pr.Width * invX),
                (int)Math.Round(pr.Height * invY));
            using var prevPen = new Pen(Color.FromArgb(160, 247, 185, 85), 1.5f) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(prevPen, prevScreen);
        }

        // 4. Crosshair guides while selecting
        if (_selectedRect.IsEmpty)
        {
            using var crossPen = new Pen(Color.FromArgb(120, 78, 168, 255), 1f) { DashStyle = DashStyle.Dot };
            g.DrawLine(crossPen, _mousePos.X, 0, _mousePos.X, ClientSize.Height);
            g.DrawLine(crossPen, 0, _mousePos.Y, ClientSize.Width, _mousePos.Y);
        }

        // 5. Crisp cyan border + corner handles around selection rectangle
        if (activeRect.Width > 0 && activeRect.Height > 0)
        {
            using var borderPen = new Pen(DarkTheme.Accent, 2f);
            g.DrawRectangle(borderPen, activeRect);

            using var handleBrush = new SolidBrush(DarkTheme.Accent);
            const int hs = 6;
            g.FillRectangle(handleBrush, activeRect.Left - hs / 2, activeRect.Top - hs / 2, hs, hs);
            g.FillRectangle(handleBrush, activeRect.Right - hs / 2, activeRect.Top - hs / 2, hs, hs);
            g.FillRectangle(handleBrush, activeRect.Left - hs / 2, activeRect.Bottom - hs / 2, hs, hs);
            g.FillRectangle(handleBrush, activeRect.Right - hs / 2, activeRect.Bottom - hs / 2, hs, hs);

            // Live pixel size badge at top-left of selection while dragging
            if (_isDragging || _awaitingSecondClick)
            {
                string dimText = $"{activeRect.Width} × {activeRect.Height} px  @ ({activeRect.X}, {activeRect.Y})";
                SizeF sz = g.MeasureString(dimText, DarkTheme.SmallBold);
                int bx = Math.Clamp(activeRect.Left, 8, Math.Max(8, ClientSize.Width - (int)sz.Width - 20));
                int by = activeRect.Top >= 32 ? activeRect.Top - 28 : activeRect.Top + 6;
                var pill = new Rectangle(bx, by, (int)Math.Ceiling(sz.Width) + 14, (int)Math.Ceiling(sz.Height) + 6);
                using var pBg = new SolidBrush(Color.FromArgb(225, 11, 16, 25));
                using var pPen = new Pen(DarkTheme.Accent, 1f);
                using var pFg = new SolidBrush(DarkTheme.Text);
                g.FillRectangle(pBg, pill);
                g.DrawRectangle(pPen, pill);
                g.DrawString(dimText, DarkTheme.SmallBold, pFg, pill.X + 7, pill.Y + 3);
            }
        }

        // 6. Top-center instruction banner
        string hint = _awaitingSecondClick
            ? "Top-left corner locked — move to bottom-right and click to complete selection · Right-click or Esc to redraw"
            : !_selectedRect.IsEmpty
                ? $"Selected {_selectedRect.Width} × {_selectedRect.Height} px — choose Capture Shot, Record Video, or drag anywhere to redraw"
                : "Click top-left & drag (or click top-left, then click bottom-right) to select a subsection of TacSim 3D · Esc to cancel";

        SizeF hintSz = g.MeasureString(hint, DarkTheme.UiFontBold);
        int hw = (int)Math.Ceiling(hintSz.Width) + 28;
        int hh = (int)Math.Ceiling(hintSz.Height) + 12;
        var banner = new Rectangle((ClientSize.Width - hw) / 2, 12, hw, hh);
        using (var bBg = new SolidBrush(Color.FromArgb(230, 14, 21, 34)))
        using (var bPen = new Pen(DarkTheme.Border, 1.5f))
        using (var bFg = new SolidBrush(DarkTheme.Text))
        {
            g.FillRectangle(bBg, banner);
            g.DrawRectangle(bPen, banner);
            g.DrawString(hint, DarkTheme.UiFontBold, bFg, banner.X + 14, banner.Y + 6);
        }
    }

    private Point ClampToClient(Point p) => new(
        Math.Clamp(p.X, 0, Math.Max(0, ClientSize.Width - 1)),
        Math.Clamp(p.Y, 0, Math.Max(0, ClientSize.Height - 1)));

    public static Rectangle NormalizeRect(Point a, Point b)
    {
        int x1 = Math.Min(a.X, b.X);
        int y1 = Math.Min(a.Y, b.Y);
        int x2 = Math.Max(a.X, b.X);
        int y2 = Math.Max(a.Y, b.Y);
        return new Rectangle(x1, y1, x2 - x1, y2 - y1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _snapshot.Dispose();
        base.Dispose(disposing);
    }
}
