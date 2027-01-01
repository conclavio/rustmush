using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.App;

public enum MockupOverlayMode
{
    Off,
    OnionSkin,
    SwipeSplit,
    DiffHeatmap
}

/// <summary>
/// High-quality double-buffered screenshot &amp; video-poster preview surface supporting Fit/1:1 zoom,
/// click-drag pan, OCR/CV overlays, non-destructive vector markup (Redline Pins, Arrows, Boxes,
/// Spotlights, Pixelated Redact boxes), Safe-Area/32px grids, Pixel Ruler calipers, and a WCAG
/// Contrast Eyedropper.
/// </summary>
public sealed class PreviewCanvasPanel : Panel
{
    private Image? _image;
    private Image? _mockupImage;
    private Bitmap? _mockupDiffHeatmap;
    private bool _mockupDiffFailed;
    private MockupOverlayMode _mockupMode = MockupOverlayMode.Off;
    private float _mockupOpacity = 0.40f;
    private float _mockupSwipeRatio = 0.50f;
    private bool _draggingMockupSwipe;
    private VisionChunk? _vision;
    private AnnotationsChunk _annotations = new();
    private string? _selectedAnnotationId;

    private bool _isVideo;
    private string? _videoBannerText;
    private RectangleF _playPillRect = RectangleF.Empty;
    private bool _showOcrOverlay;
    private bool _showCvOverlay;
    private bool _showAnnotations = true;
    private OverlayGridMode _gridMode = OverlayGridMode.None;
    private CanvasToolMode _toolMode = CanvasToolMode.Pan;
    private AnnotationSeverity _activeSeverity = AnnotationSeverity.Clutter;
    private bool _actualSizeMode;
    private PointF _panOffset = PointF.Empty;

    private Point _dragStart;
    private Point _panDownPoint;
    private bool _panMoved;
    private CanvasAnnotation? _pendingPanHit;
    private bool _panning;
    private bool _drawingShape;
    private CanvasAnnotation? _draftShape;
    private RulerMeasurement? _rulerMeasurement;
    private Point? _rulerStartPx;

    // Eyedropper FG/BG samples for live WCAG contrast calculation
    private Color? _sampledFg;
    private PointF? _sampledFgNorm;
    private Color? _sampledBg;
    private PointF? _sampledBgNorm;
    private bool _nextSampleIsBg;

    private string _emptyPrompt = "Press F4 while playing TacSim 3D to capture your first screenshot.";

    public event EventHandler? PlayVideoRequested;
    public event Action<AnnotationsChunk>? AnnotationsChanged;
    public event Action<CanvasAnnotation>? AnnotationSelected;
    public event Action<RulerMeasurement>? RulerMeasured;
    public event Action<WcagContrastResult>? ContrastSampled;
    public event Action<Color>? EyedropperForegroundSampled;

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
    public bool ShowAnnotations
    {
        get => _showAnnotations;
        set { _showAnnotations = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public OverlayGridMode GridMode
    {
        get => _gridMode;
        set { _gridMode = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public MockupOverlayMode MockupMode
    {
        get => _mockupMode;
        set
        {
            if (_mockupMode == value) return;
            _mockupMode = value;
            _draggingMockupSwipe = false;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float MockupOpacity
    {
        get => _mockupOpacity;
        set { _mockupOpacity = Math.Clamp(value, 0.05f, 0.95f); Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float MockupSwipeRatio
    {
        get => _mockupSwipeRatio;
        set { _mockupSwipeRatio = Math.Clamp(value, 0.02f, 0.98f); Invalidate(); }
    }

    public bool HasTargetMockup => _mockupImage != null;

    public void SetTargetMockup(Image? mockupImage)
    {
        var old = _mockupImage;
        if (ReferenceEquals(old, mockupImage)) return;
        _mockupImage = mockupImage;
        _draggingMockupSwipe = false;
        ClearMockupDiffHeatmap();
        old?.Dispose();
        Invalidate();
    }

    private void ClearMockupDiffHeatmap()
    {
        _mockupDiffHeatmap?.Dispose();
        _mockupDiffHeatmap = null;
        _mockupDiffFailed = false;
    }

    private void RebuildMockupDiffHeatmap()
    {
        ClearMockupDiffHeatmap();
        if (_image is not Bitmap curBmp || _mockupImage is not Bitmap mockBmp) return;
        try
        {
            using var diff = MockupStore.ComputeTargetDiff(curBmp, mockBmp);
            _mockupDiffHeatmap = (Bitmap)diff.Heatmap.Clone();
        }
        catch
        {
            _mockupDiffFailed = true;
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CanvasToolMode ToolMode
    {
        get => _toolMode;
        set
        {
            _toolMode = value;
            _draggingMockupSwipe = false;
            _drawingShape = false;
            _draftShape = null;
            _rulerStartPx = null;
            if (value != CanvasToolMode.Ruler) _rulerMeasurement = null;
            UpdateCursor();
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AnnotationSeverity ActiveSeverity
    {
        get => _activeSeverity;
        set => _activeSeverity = value;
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

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AnnotationsChunk CurrentAnnotations => _annotations;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? SelectedAnnotationId => _selectedAnnotationId;

    public PreviewCanvasPanel()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(7, 10, 16);
        ResizeRedraw = true;
    }

    private void ResetInteractionState()
    {
        _selectedAnnotationId = null;
        _draggingMockupSwipe = false;
        _panning = false;
        _panMoved = false;
        _pendingPanHit = null;
        _drawingShape = false;
        _draftShape = null;
        _rulerStartPx = null;
        _rulerMeasurement = null;
        _sampledFg = null;
        _sampledBg = null;
        _sampledFgNorm = null;
        _sampledBgNorm = null;
        _nextSampleIsBg = false;
        _playPillRect = RectangleF.Empty;
        _panOffset = PointF.Empty;
    }

    public void SetScreenshot(Image? image, VisionChunk? vision, AnnotationsChunk? annotations = null)
    {
        var old = _image;
        _image = image;
        _vision = vision;
        _annotations = annotations ?? new AnnotationsChunk();
        ClearMockupDiffHeatmap();
        ResetInteractionState();
        _isVideo = false;
        _videoBannerText = null;
        UpdateCursor();
        old?.Dispose();
        Invalidate();
    }

    public void SetVideoPreview(Image? posterImage, double? durationSeconds, int? frameCount, double? avgFps, VisionChunk? vision)
    {
        var old = _image;
        var oldMockup = _mockupImage;
        _image = posterImage;
        _mockupImage = null;
        _vision = vision;
        _annotations = new AnnotationsChunk();
        ClearMockupDiffHeatmap();
        ResetInteractionState();
        _isVideo = true;
        string dur = durationSeconds.HasValue ? $"{durationSeconds.Value:0.0}s" : "MP4";
        string fps = avgFps.HasValue ? $" · {avgFps.Value:0.0} fps" : string.Empty;
        string frames = frameCount.HasValue ? $" · {frameCount.Value} frames" : string.Empty;
        _videoBannerText = $"▶  PLAY VIDEO  ({dur}{fps}{frames})";
        UpdateCursor();
        old?.Dispose();
        oldMockup?.Dispose();
        Invalidate();
    }

    public void UpdateAnnotations(AnnotationsChunk annotations, string? selectedId = null)
    {
        _annotations = annotations;
        _selectedAnnotationId = selectedId;
        Invalidate();
    }

    public void SelectAnnotation(string? annotationId)
    {
        _selectedAnnotationId = annotationId;
        Invalidate();
    }

    public bool UndoLastAnnotation()
    {
        if (_annotations.Items.Count == 0) return false;
        _annotations.Items.RemoveAt(_annotations.Items.Count - 1);
        _annotations.RenumberPins();
        _selectedAnnotationId = _annotations.Items.LastOrDefault()?.Id;
        AnnotationsChanged?.Invoke(_annotations);
        Invalidate();
        return true;
    }

    public Bitmap? BakeAnnotatedCopy() => _image != null ? AnnotationRenderer.BakeAnnotatedBitmap(_image, _annotations) : null;

    private void UpdateCursor()
    {
        if (_isVideo && !_actualSizeMode && _toolMode == CanvasToolMode.Pan)
            Cursor = Cursors.Hand;
        else if (_toolMode != CanvasToolMode.Pan && _image != null)
            Cursor = Cursors.Cross;
        else
            Cursor = _actualSizeMode && _image != null ? Cursors.SizeAll : Cursors.Default;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;

        if (_isVideo && _toolMode == CanvasToolMode.Pan && !_playPillRect.IsEmpty && _playPillRect.Contains(e.Location))
        {
            PlayVideoRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (_image == null) return;
        RectangleF imgRect = ComputeImageRect();
        if (imgRect.IsEmpty) return;

        // Allow dragging the vertical SwipeSplit divider when comparing against a Target Mockup
        if (!_isVideo && _toolMode == CanvasToolMode.Pan && _mockupImage != null && _mockupMode == MockupOverlayMode.SwipeSplit && imgRect.Contains(e.Location))
        {
            float divX = imgRect.X + imgRect.Width * _mockupSwipeRatio;
            if (Math.Abs(e.X - divX) <= 14f || !_actualSizeMode)
            {
                _draggingMockupSwipe = true;
                _mockupSwipeRatio = Math.Clamp((e.X - imgRect.X) / imgRect.Width, 0.02f, 0.98f);
                Invalidate();
                return;
            }
        }

        // Pan tool: in 1:1 zoom allow drag-panning even when starting inside a shape,
        // and select the hit annotation on click (mouse-up without drag).
        if (_toolMode == CanvasToolMode.Pan)
        {
            CanvasAnnotation? hit = null;
            bool hasHit = _showAnnotations && TryHitTestAnnotation(imgRect, e.Location, out hit);
            if (_actualSizeMode)
            {
                _panning = true;
                _panMoved = false;
                _dragStart = e.Location;
                _panDownPoint = e.Location;
                _pendingPanHit = hasHit ? hit : null;
                return;
            }
            if (hasHit && hit != null)
            {
                _selectedAnnotationId = hit.Id;
                AnnotationSelected?.Invoke(hit);
                Invalidate();
            }
            return;
        }

        if (!imgRect.Contains(e.Location)) return;
        double nx = Math.Clamp((e.X - imgRect.X) / imgRect.Width, 0.0, 1.0);
        double ny = Math.Clamp((e.Y - imgRect.Y) / imgRect.Height, 0.0, 1.0);

        if (_toolMode == CanvasToolMode.Pin && !_isVideo)
        {
            var pin = new CanvasAnnotation
            {
                Kind = AnnotationKind.Pin,
                Number = _annotations.NextPinNumber(),
                Severity = _activeSeverity,
                Label = $"{_activeSeverity} note",
                X = Math.Round(nx, 4),
                Y = Math.Round(ny, 4),
                X2 = Math.Round(nx, 4),
                Y2 = Math.Round(ny, 4)
            };
            _annotations.Items.Add(pin);
            _selectedAnnotationId = pin.Id;
            _showAnnotations = true;
            AnnotationsChanged?.Invoke(_annotations);
            AnnotationSelected?.Invoke(pin);
            Invalidate();
            return;
        }

        if (_toolMode == CanvasToolMode.Eyedropper && _image is Bitmap sampleBmp)
        {
            int px = Math.Clamp((int)(nx * sampleBmp.Width), 0, sampleBmp.Width - 1);
            int py = Math.Clamp((int)(ny * sampleBmp.Height), 0, sampleBmp.Height - 1);
            Color sampled = sampleBmp.GetPixel(px, py);
            if (!_nextSampleIsBg || _sampledFg == null)
            {
                _sampledFg = sampled;
                _sampledFgNorm = new PointF((float)nx, (float)ny);
                _nextSampleIsBg = true;
                if (_sampledBg.HasValue)
                    ContrastSampled?.Invoke(DesignCalipersMath.ComputeContrast(sampled, _sampledBg.Value));
                else
                    EyedropperForegroundSampled?.Invoke(sampled);
            }
            else
            {
                _sampledBg = sampled;
                _sampledBgNorm = new PointF((float)nx, (float)ny);
                _nextSampleIsBg = false;
                ContrastSampled?.Invoke(DesignCalipersMath.ComputeContrast(_sampledFg.Value, sampled));
            }
            Invalidate();
            return;
        }

        if (_toolMode == CanvasToolMode.Ruler)
        {
            int px = Math.Clamp((int)(nx * _image.Width), 0, _image.Width - 1);
            int py = Math.Clamp((int)(ny * _image.Height), 0, _image.Height - 1);
            _rulerStartPx = new Point(px, py);
            _rulerMeasurement = DesignCalipersMath.MeasurePixels(_image.Width, _image.Height, px, py, px, py);
            Invalidate();
            return;
        }

        if (!_isVideo && _toolMode is CanvasToolMode.Arrow or CanvasToolMode.Box or CanvasToolMode.Spotlight or CanvasToolMode.Redact)
        {
            _drawingShape = true;
            _draftShape = new CanvasAnnotation
            {
                Kind = _toolMode switch
                {
                    CanvasToolMode.Arrow => AnnotationKind.Arrow,
                    CanvasToolMode.Box => AnnotationKind.Box,
                    CanvasToolMode.Spotlight => AnnotationKind.Spotlight,
                    _ => AnnotationKind.Redact
                },
                Severity = _activeSeverity,
                X = Math.Round(nx, 4),
                Y = Math.Round(ny, 4),
                X2 = Math.Round(nx, 4),
                Y2 = Math.Round(ny, 4)
            };
            _showAnnotations = true;
            Invalidate();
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
        if (_draggingMockupSwipe && _image != null)
        {
            if ((e.Button & MouseButtons.Left) == 0)
            {
                _draggingMockupSwipe = false;
                return;
            }
            RectangleF swipeRect = ComputeImageRect();
            if (!swipeRect.IsEmpty)
            {
                _mockupSwipeRatio = Math.Clamp((e.X - swipeRect.X) / swipeRect.Width, 0.02f, 0.98f);
                Invalidate();
            }
            return;
        }
        if (_panning && _actualSizeMode && _image != null)
        {
            if (!_panMoved && (Math.Abs(e.X - _panDownPoint.X) >= 4 || Math.Abs(e.Y - _panDownPoint.Y) >= 4))
                _panMoved = true;
            if (_panMoved)
            {
                _panOffset.X += e.X - _dragStart.X;
                _panOffset.Y += e.Y - _dragStart.Y;
                _dragStart = e.Location;
                ClampPan();
                Invalidate();
            }
            return;
        }

        if (_image == null) return;
        RectangleF imgRect = ComputeImageRect();
        if (imgRect.IsEmpty) return;

        // Show VSplit hover cue near the SwipeSplit divider without grabbing on hover
        if (!_isVideo && _toolMode == CanvasToolMode.Pan && _mockupImage != null && _mockupMode == MockupOverlayMode.SwipeSplit && imgRect.Contains(e.Location))
        {
            float divX = imgRect.X + imgRect.Width * _mockupSwipeRatio;
            Cursor = Math.Abs(e.X - divX) <= 14f ? Cursors.VSplit : (_actualSizeMode ? Cursors.Hand : Cursors.Default);
        }

        double nx = Math.Clamp((e.X - imgRect.X) / imgRect.Width, 0.0, 1.0);
        double ny = Math.Clamp((e.Y - imgRect.Y) / imgRect.Height, 0.0, 1.0);

        if (_rulerStartPx.HasValue)
        {
            int px = Math.Clamp((int)(nx * _image.Width), 0, _image.Width - 1);
            int py = Math.Clamp((int)(ny * _image.Height), 0, _image.Height - 1);
            _rulerMeasurement = DesignCalipersMath.MeasurePixels(_image.Width, _image.Height, _rulerStartPx.Value.X, _rulerStartPx.Value.Y, px, py);
            RulerMeasured?.Invoke(_rulerMeasurement);
            Invalidate();
            return;
        }

        if (_drawingShape && _draftShape != null)
        {
            _draftShape.X2 = Math.Round(nx, 4);
            _draftShape.Y2 = Math.Round(ny, 4);
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_draggingMockupSwipe)
        {
            _draggingMockupSwipe = false;
            return;
        }
        if (_panning)
        {
            _panning = false;
            var hit = _pendingPanHit;
            bool wasClick = !_panMoved;
            _pendingPanHit = null;
            _panMoved = false;
            if (wasClick && hit != null)
            {
                _selectedAnnotationId = hit.Id;
                AnnotationSelected?.Invoke(hit);
                Invalidate();
            }
        }
        _rulerStartPx = null;

        if (_drawingShape && _draftShape != null)
        {
            _drawingShape = false;
            double dx = Math.Abs(_draftShape.X2 - _draftShape.X);
            double dy = Math.Abs(_draftShape.Y2 - _draftShape.Y);
            if (dx >= 0.008 || dy >= 0.008)
            {
                _annotations.Items.Add(_draftShape);
                _selectedAnnotationId = _draftShape.Id;
                AnnotationsChanged?.Invoke(_annotations);
                AnnotationSelected?.Invoke(_draftShape);
            }
            _draftShape = null;
            Invalidate();
        }
    }

    private bool TryHitTestAnnotation(RectangleF imgRect, Point pt, out CanvasAnnotation? match)
    {
        // Prefer pins first (topmost)
        for (int i = _annotations.Items.Count - 1; i >= 0; i--)
        {
            var ann = _annotations.Items[i];
            if (ann.Kind == AnnotationKind.Pin)
            {
                var c = AnnotationRenderer.ToScreenPoint(imgRect, ann.X, ann.Y);
                float dx = pt.X - c.X, dy = pt.Y - c.Y;
                if (dx * dx + dy * dy <= 18f * 18f)
                {
                    match = ann;
                    return true;
                }
            }
        }
        for (int i = _annotations.Items.Count - 1; i >= 0; i--)
        {
            var ann = _annotations.Items[i];
            if (ann.Kind == AnnotationKind.Arrow)
            {
                var p1 = AnnotationRenderer.ToScreenPoint(imgRect, ann.X, ann.Y);
                var p2 = AnnotationRenderer.ToScreenPoint(imgRect, ann.X2, ann.Y2);
                if (DistancePointToSegment(pt, p1, p2) <= 9f)
                {
                    match = ann;
                    return true;
                }
            }
        }
        for (int i = _annotations.Items.Count - 1; i >= 0; i--)
        {
            var ann = _annotations.Items[i];
            if (ann.Kind is AnnotationKind.Box or AnnotationKind.Spotlight or AnnotationKind.Redact)
            {
                var r = AnnotationRenderer.ToScreenRect(imgRect, ann);
                if (r.Contains(pt))
                {
                    match = ann;
                    return true;
                }
            }
        }
        match = null;
        return false;
    }

    private static float DistancePointToSegment(PointF p, PointF a, PointF b)
    {
        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        float lenSq = dx * dx + dy * dy;
        if (lenSq < 1e-4f)
            return MathF.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));
        float t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq, 0f, 1f);
        float px = a.X + t * dx;
        float py = a.Y + t * dy;
        return MathF.Sqrt((p.X - px) * (p.X - px) + (p.Y - py) * (p.Y - py));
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

        if (_mockupImage != null && _mockupMode != MockupOverlayMode.Off && !_isVideo)
            DrawMockupOverlay(g, drawRect);

        using (var borderPen = new Pen(DarkTheme.Border, 1f))
            g.DrawRectangle(borderPen, drawRect.X, drawRect.Y, drawRect.Width, drawRect.Height);

        if (_gridMode != OverlayGridMode.None)
            AnnotationRenderer.DrawOverlayGrid(g, drawRect, _image.Width, _image.Height, _gridMode);

        if (_vision != null)
        {
            if (_showCvOverlay && _vision.DetectedUiRegions.Count > 0)
                DrawCvRegions(g, drawRect, _vision);
            if (_showOcrOverlay && _vision.OcrLines.Count > 0)
                DrawOcrBoxes(g, drawRect, _vision);
        }

        if (_showAnnotations && !_isVideo)
        {
            List<CanvasAnnotation> toDraw = _draftShape != null
                ? [.. _annotations.Items, _draftShape]
                : _annotations.Items;
            if (toDraw.Count > 0)
                AnnotationRenderer.DrawAnnotations(g, _image, drawRect, toDraw, _selectedAnnotationId);
        }

        if (_rulerMeasurement != null)
            AnnotationRenderer.DrawRuler(g, drawRect, _rulerMeasurement, _image.Width, _image.Height);

        DrawEyedropperReticles(g, drawRect);

        if (_isVideo)
            DrawVideoPlayPill(g, drawRect);
    }

    private void DrawEyedropperReticles(Graphics g, RectangleF imgRect)
    {
        if (_toolMode != CanvasToolMode.Eyedropper) return;
        if (_sampledFgNorm.HasValue && _sampledFg.HasValue)
            DrawColorSampleMarker(g, imgRect, _sampledFgNorm.Value, _sampledFg.Value, "FG");
        if (_sampledBgNorm.HasValue && _sampledBg.HasValue)
            DrawColorSampleMarker(g, imgRect, _sampledBgNorm.Value, _sampledBg.Value, "BG");
    }

    private static void DrawColorSampleMarker(Graphics g, RectangleF imgRect, PointF norm, Color color, string tag)
    {
        var pt = AnnotationRenderer.ToScreenPoint(imgRect, norm.X, norm.Y);
        using var fill = new SolidBrush(color);
        using var outer = new Pen(Color.White, 2f);
        using var inner = new Pen(Color.Black, 1f);
        g.FillEllipse(fill, pt.X - 7, pt.Y - 7, 14, 14);
        g.DrawEllipse(outer, pt.X - 8, pt.Y - 8, 16, 16);
        g.DrawEllipse(inner, pt.X - 6, pt.Y - 6, 12, 12);
        using var bg = new SolidBrush(Color.FromArgb(215, 11, 16, 25));
        using var fg = new SolidBrush(DarkTheme.Text);
        g.FillRectangle(bg, pt.X + 10, pt.Y - 9, 26, 16);
        g.DrawString(tag, DarkTheme.SmallBold, fg, pt.X + 12, pt.Y - 9);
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

    private void DrawMockupOverlay(Graphics g, RectangleF drawRect)
    {
        if (_mockupImage == null) return;

        switch (_mockupMode)
        {
            case MockupOverlayMode.OnionSkin:
            {
                var cm = new ColorMatrix { Matrix33 = _mockupOpacity };
                using var attrs = new ImageAttributes();
                attrs.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                var dest = Rectangle.Round(drawRect);
                g.DrawImage(_mockupImage, dest, 0, 0, _mockupImage.Width, _mockupImage.Height, GraphicsUnit.Pixel, attrs);
                break;
            }
            case MockupOverlayMode.SwipeSplit:
            {
                float splitX = drawRect.X + drawRect.Width * _mockupSwipeRatio;
                var state = g.Save();
                try
                {
                    g.SetClip(new RectangleF(splitX, drawRect.Y, Math.Max(0, drawRect.Right - splitX), drawRect.Height));
                    g.DrawImage(_mockupImage, drawRect);
                }
                finally
                {
                    g.Restore(state);
                }
                using var divPen = new Pen(DarkTheme.Accent, 2f);
                g.DrawLine(divPen, splitX, drawRect.Y, splitX, drawRect.Bottom);
                using var pillBg = new SolidBrush(Color.FromArgb(210, 14, 21, 34));
                using var fg = new SolidBrush(DarkTheme.Accent);
                var curSz = g.MeasureString("CURRENT", DarkTheme.SmallBold);
                float curW = curSz.Width + 12f, curH = curSz.Height + 4f;
                g.FillRectangle(pillBg, drawRect.X + 8, drawRect.Y + 8, curW, curH);
                g.DrawString("CURRENT", DarkTheme.SmallBold, fg, drawRect.X + 14, drawRect.Y + 10);
                var tgtSz = g.MeasureString("TARGET", DarkTheme.SmallBold);
                float tgtW = tgtSz.Width + 12f, tgtH = tgtSz.Height + 4f;
                float tgtX = Math.Max(drawRect.X + curW + 16f, drawRect.Right - tgtW - 8f);
                g.FillRectangle(pillBg, tgtX, drawRect.Y + 8, tgtW, tgtH);
                g.DrawString("TARGET", DarkTheme.SmallBold, fg, tgtX + 6f, drawRect.Y + 10);
                break;
            }
            case MockupOverlayMode.DiffHeatmap:
            {
                if (_mockupDiffHeatmap == null && !_mockupDiffFailed) RebuildMockupDiffHeatmap();
                if (_mockupDiffHeatmap != null)
                {
                    var cm = new ColorMatrix { Matrix33 = Math.Max(0.35f, _mockupOpacity) };
                    using var attrs = new ImageAttributes();
                    attrs.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                    var dest = Rectangle.Round(drawRect);
                    g.DrawImage(_mockupDiffHeatmap, dest, 0, 0, _mockupDiffHeatmap.Width, _mockupDiffHeatmap.Height, GraphicsUnit.Pixel, attrs);
                }
                break;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _image?.Dispose();
            _image = null;
            _mockupImage?.Dispose();
            _mockupImage = null;
            ClearMockupDiffHeatmap();
        }
        base.Dispose(disposing);
    }
}
