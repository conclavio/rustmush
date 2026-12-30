using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using TacSimShot.Compare;

namespace TacSimShot.App;

public enum CompareViewMode
{
    SwipeSlider,
    SideBySide,
    DiffHeatmap
}

/// <summary>
/// High-performance double-buffered visual comparison canvas supporting:
/// 1) Interactive Swipe Curtain (Before/After A|B slider with synced zoom/pan),
/// 2) Side-by-Side synced pan &amp; zoom,
/// 3) Pixel Diff Heatmap with optional changed-region bounding boxes.
/// </summary>
public sealed class CompareCanvasPanel : Panel
{
    private Bitmap? _leftImage;
    private Bitmap? _rightImage;
    private Bitmap? _heatmapImage;
    private IReadOnlyList<NormalizedRectF> _diffBoxes = Array.Empty<NormalizedRectF>();

    private CompareViewMode _mode = CompareViewMode.SwipeSlider;
    private bool _actualSize;
    private bool _showDiffBoxes = true;
    private float _sliderFraction = 0.5f;
    private PointF _panOffset = PointF.Empty;
    private bool _draggingSlider;
    private bool _panning;
    private Point _dragStart;

    private string _leftLabel = "A";
    private string _rightLabel = "B";

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CompareViewMode ViewMode
    {
        get => _mode;
        set { _mode = value; _panOffset = PointF.Empty; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ActualSizeMode
    {
        get => _actualSize;
        set { _actualSize = value; _panOffset = PointF.Empty; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowDiffBoxes
    {
        get => _showDiffBoxes;
        set { _showDiffBoxes = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float SliderFraction
    {
        get => _sliderFraction;
        set { _sliderFraction = Math.Clamp(value, 0.02f, 0.98f); Invalidate(); }
    }

    public CompareCanvasPanel()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(7, 10, 16);
        ResizeRedraw = true;
    }

    public void SetComparison(
        Bitmap? left,
        string leftLabel,
        Bitmap? right,
        string rightLabel,
        Bitmap? heatmap,
        IReadOnlyList<NormalizedRectF>? diffBoxes)
    {
        _leftImage = left;
        _rightImage = right;
        _heatmapImage = heatmap;
        _leftLabel = leftLabel;
        _rightLabel = rightLabel;
        _diffBoxes = diffBoxes ?? Array.Empty<NormalizedRectF>();
        _panOffset = PointF.Empty;
        if (!IsDisposed) Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;

        if (_mode == CompareViewMode.SwipeSlider)
        {
            var dest = ComputeSingleImageRect(_leftImage ?? _rightImage);
            if (!dest.IsEmpty)
            {
                float splitX = dest.X + dest.Width * _sliderFraction;
                if (Math.Abs(e.X - splitX) <= 18f || !_actualSize)
                {
                    _draggingSlider = true;
                    UpdateSliderFromX(e.X, dest);
                    return;
                }
            }
        }

        if (_actualSize && (_leftImage != null || _rightImage != null))
        {
            _panning = true;
            _dragStart = e.Location;
            Cursor = Cursors.SizeAll;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_draggingSlider)
        {
            var dest = ComputeSingleImageRect(_leftImage ?? _rightImage);
            UpdateSliderFromX(e.X, dest);
            return;
        }
        if (_panning)
        {
            _panOffset.X += e.X - _dragStart.X;
            _panOffset.Y += e.Y - _dragStart.Y;
            _dragStart = e.Location;
            Invalidate();
            return;
        }

        if (_mode == CompareViewMode.SwipeSlider)
        {
            var dest = ComputeSingleImageRect(_leftImage ?? _rightImage);
            float splitX = dest.X + dest.Width * _sliderFraction;
            Cursor = !dest.IsEmpty && Math.Abs(e.X - splitX) <= 14f
                ? Cursors.SizeWE
                : (_actualSize ? Cursors.SizeAll : Cursors.Default);
        }
        else
        {
            Cursor = _actualSize ? Cursors.SizeAll : Cursors.Default;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _draggingSlider = false;
        _panning = false;
        Cursor = Cursors.Default;
    }

    private void UpdateSliderFromX(int mouseX, RectangleF dest)
    {
        if (dest.Width <= 1f) return;
        _sliderFraction = Math.Clamp((mouseX - dest.X) / dest.Width, 0.02f, 0.98f);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = _actualSize ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;

        if (_leftImage == null && _rightImage == null)
        {
            using var br = new SolidBrush(DarkTheme.Muted);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("Select a matched screenshot pair on the left to compare.", DarkTheme.UiFont, br, ClientRectangle, sf);
            return;
        }

        switch (_mode)
        {
            case CompareViewMode.SwipeSlider:
                PaintSwipeSlider(g);
                break;
            case CompareViewMode.SideBySide:
                PaintSideBySide(g);
                break;
            case CompareViewMode.DiffHeatmap:
                PaintHeatmap(g);
                break;
        }
    }

    private void PaintSwipeSlider(Graphics g)
    {
        var primary = _leftImage ?? _rightImage!;
        var dest = ComputeSingleImageRect(primary);
        if (dest.IsEmpty) return;

        float splitX = dest.X + dest.Width * _sliderFraction;

        // Draw right (B) full background first
        if (_rightImage != null)
            g.DrawImage(_rightImage, dest);
        else
            DrawMissingPlaceholder(g, dest, "No image in B");

        // Clip left half and draw left (A)
        using (var oldClip = g.Clip)
        {
            try
            {
                g.SetClip(new RectangleF(dest.X, dest.Y, Math.Max(0, splitX - dest.X), dest.Height));
                if (_leftImage != null)
                    g.DrawImage(_leftImage, dest);
                else
                    DrawMissingPlaceholder(g, dest, "No image in A");
            }
            finally
            {
                g.Clip = oldClip;
            }
        }

        // Border around image
        using (var borderPen = new Pen(DarkTheme.Border))
            g.DrawRectangle(borderPen, dest.X, dest.Y, dest.Width, dest.Height);

        // Curtain divider line + handle
        using (var linePen = new Pen(DarkTheme.Accent, 2.2f))
            g.DrawLine(linePen, splitX, dest.Y, splitX, dest.Bottom);

        float handleY = dest.Y + dest.Height * 0.5f;
        var handleRect = new RectangleF(splitX - 15, handleY - 15, 30, 30);
        using (var handleFill = new SolidBrush(Color.FromArgb(235, 18, 28, 44)))
        using (var handleBorder = new Pen(DarkTheme.Accent, 2f))
        {
            g.FillEllipse(handleFill, handleRect);
            g.DrawEllipse(handleBorder, handleRect);
        }
        using (var arrowBr = new SolidBrush(DarkTheme.Text))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.DrawString("◄►", DarkTheme.SmallBold, arrowBr, handleRect, sf);
        }

        // Floating A / B pills
        DrawCornerPill(g, _leftLabel, new PointF(dest.X + 10, dest.Y + 10), DarkTheme.Accent);
        DrawCornerPill(g, _rightLabel, new PointF(dest.Right - 10, dest.Y + 10), DarkTheme.Success, rightAlign: true);
    }

    private void PaintSideBySide(Graphics g)
    {
        const int pad = 10;
        const int gap = 10;
        int halfW = Math.Max(40, (Width - pad * 2 - gap) / 2);
        int availH = Math.Max(40, Height - pad * 2);

        var leftBounds = new RectangleF(pad, pad, halfW, availH);
        var rightBounds = new RectangleF(pad + halfW + gap, pad, halfW, availH);

        PaintInSlot(g, _leftImage, leftBounds, _leftLabel, DarkTheme.Accent, "Not present in A");
        PaintInSlot(g, _rightImage, rightBounds, _rightLabel, DarkTheme.Success, "Not present in B");
    }

    private void PaintInSlot(Graphics g, Bitmap? img, RectangleF slot, string label, Color accent, string missingText)
    {
        using (var bg = new SolidBrush(Color.FromArgb(11, 16, 25)))
        using (var border = new Pen(DarkTheme.Border))
        {
            g.FillRectangle(bg, slot);
            g.DrawRectangle(border, slot.X, slot.Y, slot.Width, slot.Height);
        }

        if (img == null)
        {
            DrawMissingPlaceholder(g, slot, missingText);
        }
        else
        {
            var dest = ComputeImageRectInBounds(img, slot);
            using var oldClip = g.Clip;
            try
            {
                g.SetClip(slot);
                g.DrawImage(img, dest);
            }
            finally
            {
                g.Clip = oldClip;
            }
        }

        DrawCornerPill(g, label, new PointF(slot.X + 8, slot.Y + 8), accent);
    }

    private void PaintHeatmap(Graphics g)
    {
        var bmp = _heatmapImage ?? _leftImage ?? _rightImage;
        if (bmp == null) return;
        var dest = ComputeSingleImageRect(bmp);
        if (dest.IsEmpty) return;

        g.DrawImage(bmp, dest);
        using (var borderPen = new Pen(DarkTheme.Border))
            g.DrawRectangle(borderPen, dest.X, dest.Y, dest.Width, dest.Height);

        if (_showDiffBoxes && _diffBoxes.Count > 0)
        {
            using var boxPen = new Pen(Color.FromArgb(220, 255, 210, 75), 2f);
            foreach (var r in _diffBoxes)
            {
                float x = dest.X + (float)(r.X * dest.Width);
                float y = dest.Y + (float)(r.Y * dest.Height);
                float w = Math.Max(4f, (float)(r.Width * dest.Width));
                float h = Math.Max(4f, (float)(r.Height * dest.Height));
                g.DrawRectangle(boxPen, x, y, w, h);
            }
        }

        DrawCornerPill(g, $"Diff Heatmap ({_diffBoxes.Count} changed region{(_diffBoxes.Count == 1 ? "" : "s")})",
            new PointF(dest.X + 10, dest.Y + 10), DarkTheme.Warning);
    }

    private RectangleF ComputeSingleImageRect(Bitmap? img)
    {
        if (img == null) return RectangleF.Empty;
        var bounds = new RectangleF(10, 10, Math.Max(20, Width - 20), Math.Max(20, Height - 20));
        return ComputeImageRectInBounds(img, bounds);
    }

    private RectangleF ComputeImageRectInBounds(Bitmap img, RectangleF bounds)
    {
        if (_actualSize)
        {
            float cx = bounds.X + (bounds.Width - img.Width) / 2f + _panOffset.X;
            float cy = bounds.Y + (bounds.Height - img.Height) / 2f + _panOffset.Y;
            return new RectangleF(cx, cy, img.Width, img.Height);
        }

        float scale = Math.Min(bounds.Width / img.Width, bounds.Height / img.Height);
        float dw = img.Width * scale;
        float dh = img.Height * scale;
        return new RectangleF(
            bounds.X + (bounds.Width - dw) / 2f,
            bounds.Y + (bounds.Height - dh) / 2f,
            dw, dh);
    }

    private static void DrawMissingPlaceholder(Graphics g, RectangleF rect, string text)
    {
        using var br = new SolidBrush(DarkTheme.Muted);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, DarkTheme.UiFontBold, br, rect, sf);
    }

    private static void DrawCornerPill(Graphics g, string text, PointF anchor, Color accent, bool rightAlign = false)
    {
        var size = g.MeasureString(text, DarkTheme.SmallBold);
        float w = size.Width + 16;
        float h = size.Height + 6;
        float x = rightAlign ? anchor.X - w : anchor.X;
        var rect = new RectangleF(x, anchor.Y, w, h);

        using var bg = new SolidBrush(Color.FromArgb(215, 11, 16, 25));
        using var pen = new Pen(accent, 1.2f);
        using var fg = new SolidBrush(DarkTheme.Text);
        g.FillRectangle(bg, rect);
        g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
        g.DrawString(text, DarkTheme.SmallBold, fg, rect.X + 8, rect.Y + 3);
    }
}
