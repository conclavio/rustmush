using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using TacSimShot.Models;

namespace TacSimShot.App;

/// <summary>
/// High-quality double-buffered screenshot &amp; video-poster preview surface supporting Fit/1:1 zoom,
/// click-drag pan when zoomed, optional live OCR &amp; CV UI-region overlays, and 1-click video playback.
/// </summary>
public sealed class PreviewCanvasPanel : Panel
{
    private Image? _image;
    private VisionChunk? _vision;
    private bool _isVideo;
    private string? _videoBannerText;
    private RectangleF _playPillRect = RectangleF.Empty;
    private bool _showOcrOverlay;
    private bool _showCvOverlay;
    private bool _actualSizeMode;
    private PointF _panOffset = PointF.Empty;
    private Point _dragStart;
    private bool _dragging;
    private string _emptyPrompt = "Press F4 while playing TacSim 3D to capture your first screenshot.";

    public event EventHandler? PlayVideoRequested;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowOcrOverlay
    {
        get => _showOcrOverlay;
        set { _showOcrOverlay = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowCvOverlay
    {
        get => _showCvOverlay;
        set { _showCvOverlay = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ActualSizeMode
    {
        get => _actualSizeMode;
        set
        {
            _actualSizeMode = value;
            _panOffset = PointF.Empty;
            UpdateCursor();
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string EmptyPrompt
    {
        get => _emptyPrompt;
        set { _emptyPrompt = value; if (_image == null) Invalidate(); }
    }

    public PreviewCanvasPanel()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(7, 10, 16);
        ResizeRedraw = true;
    }

    public void SetScreenshot(Image? image, VisionChunk? vision)
    {
        var old = _image;
        _image = image;
        _vision = vision;
        _isVideo = false;
        _videoBannerText = null;
        _playPillRect = RectangleF.Empty;
        _panOffset = PointF.Empty;
        UpdateCursor();
        old?.Dispose();
        Invalidate();
    }

    public void SetVideoPreview(Image? posterImage, double? durationSeconds, int? frameCount, double? avgFps, VisionChunk? vision)
    {
        var old = _image;
        _image = posterImage;
        _vision = vision;
        _isVideo = true;
        string dur = durationSeconds.HasValue ? $"{durationSeconds.Value:0.0}s" : "MP4";
        string fps = avgFps.HasValue ? $" · {avgFps.Value:0.0} fps" : string.Empty;
        string frames = frameCount.HasValue ? $" · {frameCount.Value} frames" : string.Empty;
        _videoBannerText = $"▶  PLAY VIDEO  ({dur}{fps}{frames})";
        _panOffset = PointF.Empty;
        UpdateCursor();
        old?.Dispose();
        Invalidate();
    }

    private void UpdateCursor()
    {
        if (_isVideo && !_actualSizeMode)
            Cursor = Cursors.Hand;
        else
            Cursor = _actualSizeMode && _image != null ? Cursors.SizeAll : Cursors.Default;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && _isVideo && !_playPillRect.IsEmpty && _playPillRect.Contains(e.Location))
        {
            PlayVideoRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (e.Button == MouseButtons.Left && _actualSizeMode && _image != null)
        {
            _dragging = true;
            _dragStart = e.Location;
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && _isVideo)
            PlayVideoRequested?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging && _actualSizeMode && _image != null)
        {
            _panOffset.X += e.X - _dragStart.X;
            _panOffset.Y += e.Y - _dragStart.Y;
            _dragStart = e.Location;
            ClampPan();
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragging = false;
    }

    private void ClampPan()
    {
        if (_image == null) return;
        float maxX = Math.Max(0, (_image.Width - ClientSize.Width) / 2f + 40);
        float maxY = Math.Max(0, (_image.Height - ClientSize.Height) / 2f + 40);
        _panOffset.X = Math.Clamp(_panOffset.X, -maxX, maxX);
        _panOffset.Y = Math.Clamp(_panOffset.Y, -maxY, maxY);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);

        if (_image == null)
        {
            if (_isVideo)
                DrawVideoPlayPill(g, new RectangleF(0, 0, ClientSize.Width, ClientSize.Height));
            else
                DrawEmptyState(g);
            return;
        }

        RectangleF drawRect = ComputeImageRect();
        g.InterpolationMode = _actualSizeMode ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.DrawImage(_image, drawRect);

        using (var borderPen = new Pen(DarkTheme.Border, 1f))
            g.DrawRectangle(borderPen, drawRect.X, drawRect.Y, drawRect.Width, drawRect.Height);

        if (_vision != null)
        {
            if (_showCvOverlay && _vision.DetectedUiRegions.Count > 0)
                DrawCvRegions(g, drawRect, _vision);
            if (_showOcrOverlay && _vision.OcrLines.Count > 0)
                DrawOcrBoxes(g, drawRect, _vision);
        }

        if (_isVideo)
            DrawVideoPlayPill(g, drawRect);
    }

    private void DrawVideoPlayPill(Graphics g, RectangleF area)
    {
        string text = _videoBannerText ?? "▶  PLAY VIDEO";
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        SizeF sz = g.MeasureString(text, DarkTheme.TitleFont);
        float w = sz.Width + 38;
        float h = sz.Height + 20;
        float x = area.X + (area.Width - w) / 2f;
        float y = area.Y + (area.Height - h) / 2f;
        _playPillRect = new RectangleF(x, y, w, h);

        using var bg = new SolidBrush(Color.FromArgb(215, 14, 21, 34));
        using var pen = new Pen(Color.FromArgb(232, 62, 72), 2f);
        using var fg = new SolidBrush(Color.White);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        g.FillRectangle(bg, _playPillRect);
        g.DrawRectangle(pen, _playPillRect.X, _playPillRect.Y, _playPillRect.Width, _playPillRect.Height);
        g.DrawString(text, DarkTheme.TitleFont, fg, _playPillRect, fmt);
    }

    private RectangleF ComputeImageRect()
    {
        if (_image == null || ClientSize.Width <= 4 || ClientSize.Height <= 4)
            return RectangleF.Empty;

        const float pad = 12f;
        if (_actualSizeMode)
        {
            float x = (ClientSize.Width - _image.Width) / 2f + _panOffset.X;
            float y = (ClientSize.Height - _image.Height) / 2f + _panOffset.Y;
            return new RectangleF(x, y, _image.Width, _image.Height);
        }

        float availW = Math.Max(1f, ClientSize.Width - pad * 2);
        float availH = Math.Max(1f, ClientSize.Height - pad * 2);
        float scale = Math.Min(availW / _image.Width, availH / _image.Height);
        float w = _image.Width * scale;
        float h = _image.Height * scale;
        float ox = (ClientSize.Width - w) / 2f;
        float oy = (ClientSize.Height - h) / 2f;
        return new RectangleF(ox, oy, w, h);
    }

    private static void DrawCvRegions(Graphics g, RectangleF imgRect, VisionChunk vision)
    {
        using var pen = new Pen(Color.FromArgb(200, 247, 185, 85), 1.5f) { DashStyle = DashStyle.Dash };
        using var fill = new SolidBrush(Color.FromArgb(24, 247, 185, 85));
        using var tagBg = new SolidBrush(Color.FromArgb(195, 11, 16, 25));
        using var tagFg = new SolidBrush(DarkTheme.Warning);

        foreach (var box in vision.DetectedUiRegions)
        {
            var r = ToScreenRect(imgRect, box.NormalizedBounds);
            g.FillRectangle(fill, r);
            g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);

            string label = $"{box.RegionKind} ({box.FillDensity:P0})";
            var sz = g.MeasureString(label, DarkTheme.SmallFont);
            var tagRect = new RectangleF(r.X + 2, r.Y + 2, sz.Width + 4, sz.Height);
            g.FillRectangle(tagBg, tagRect);
            g.DrawString(label, DarkTheme.SmallFont, tagFg, tagRect.X + 2, tagRect.Y);
        }
    }

    private static void DrawOcrBoxes(Graphics g, RectangleF imgRect, VisionChunk vision)
    {
        using var pen = new Pen(Color.FromArgb(200, 78, 168, 255), 1.25f);
        using var fill = new SolidBrush(Color.FromArgb(28, 78, 168, 255));

        foreach (var line in vision.OcrLines)
        {
            var r = ToScreenRect(imgRect, line.NormalizedBounds);
            g.FillRectangle(fill, r);
            g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
        }
    }

    private static RectangleF ToScreenRect(RectangleF imgRect, NormalizedRect norm) => new(
        imgRect.X + (float)(norm.X * imgRect.Width),
        imgRect.Y + (float)(norm.Y * imgRect.Height),
        Math.Max(2f, (float)(norm.Width * imgRect.Width)),
        Math.Max(2f, (float)(norm.Height * imgRect.Height)));

    private void DrawEmptyState(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(40, 40, Math.Max(100, ClientSize.Width - 80), Math.Max(80, ClientSize.Height - 80));
        using var titleBrush = new SolidBrush(DarkTheme.Text);
        using var mutedBrush = new SolidBrush(DarkTheme.Muted);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        var titleRect = new RectangleF(rect.X, rect.Y + rect.Height / 2f - 46, rect.Width, 32);
        var subRect = new RectangleF(rect.X, rect.Y + rect.Height / 2f - 8, rect.Width, 48);
        g.DrawString("No Screenshot Selected", DarkTheme.TitleFont, titleBrush, titleRect, fmt);
        g.DrawString(_emptyPrompt, DarkTheme.UiFont, mutedBrush, subRect, fmt);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _image?.Dispose();
            _image = null;
        }
        base.Dispose(disposing);
    }
}
