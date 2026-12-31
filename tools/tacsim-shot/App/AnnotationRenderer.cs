using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using TacSimShot.Models;

namespace TacSimShot.App;

/// <summary>
/// Pure-C# GDI+ renderer for non-destructive canvas markup (Redline Pins, Arrows, Boxes,
/// Spotlights, Pixelated Redact Boxes), Safe-Area/Alignment Grids, and Pixel Rulers.
/// Also bakes annotations onto a clean copy for clipboard/PNG export without modifying raw files.
/// </summary>
public static class AnnotationRenderer
{
    public static Color SeverityColor(AnnotationSeverity severity) => severity switch
    {
        AnnotationSeverity.Bug => Color.FromArgb(242, 85, 92),
        AnnotationSeverity.Clutter => Color.FromArgb(247, 185, 65),
        AnnotationSeverity.Hierarchy => Color.FromArgb(78, 168, 255),
        AnnotationSeverity.Copy => Color.FromArgb(182, 132, 255),
        AnnotationSeverity.Idea => Color.FromArgb(58, 210, 159),
        _ => DarkTheme.Accent
    };

    public static Color ResolveAnnotationColor(CanvasAnnotation ann)
    {
        if (!string.IsNullOrWhiteSpace(ann.ColorHex))
        {
            try { return ColorTranslator.FromHtml(ann.ColorHex); }
            catch { }
        }
        return SeverityColor(ann.Severity);
    }

    /// <summary>
    /// Creates a brand-new full-resolution Bitmap with all non-destructive annotations baked onto it.
    /// </summary>
    public static Bitmap BakeAnnotatedBitmap(Image rawImage, AnnotationsChunk? annotations)
    {
        var bmp = new Bitmap(rawImage.Width, rawImage.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.DrawImage(rawImage, 0, 0, rawImage.Width, rawImage.Height);

        if (annotations != null && annotations.Items.Count > 0)
        {
            DrawAnnotations(g, rawImage, new RectangleF(0, 0, rawImage.Width, rawImage.Height),
                annotations.Items, selectedId: null, scaleMultiplier: Math.Max(1.0f, rawImage.Width / 1280f));
        }

        return bmp;
    }

    public static void DrawAnnotations(
        Graphics g,
        Image? sourceImage,
        RectangleF imgRect,
        IReadOnlyList<CanvasAnnotation> items,
        string? selectedId = null,
        float scaleMultiplier = 1.0f)
    {
        if (items.Count == 0 || imgRect.Width <= 2 || imgRect.Height <= 2) return;

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        // 1. Redact boxes first (pixelate underlying image area)
        foreach (var item in items)
        {
            if (item.Kind != AnnotationKind.Redact) continue;
            DrawRedact(g, sourceImage, imgRect, item, selectedId == item.Id, scaleMultiplier);
        }

        // 2. Spotlight dimming overlay (dims everything outside all spotlight rects)
        var spotlights = items.Where(i => i.Kind == AnnotationKind.Spotlight).ToList();
        if (spotlights.Count > 0)
        {
            DrawSpotlights(g, imgRect, spotlights, selectedId, scaleMultiplier);
        }

        // 3. Boxes and Arrows
        foreach (var item in items)
        {
            if (item.Kind == AnnotationKind.Box)
                DrawBox(g, imgRect, item, selectedId == item.Id, scaleMultiplier);
            else if (item.Kind == AnnotationKind.Arrow)
                DrawArrow(g, imgRect, item, selectedId == item.Id, scaleMultiplier);
        }

        // 4. Numbered Redline Pins on top so they're always clickable & readable
        foreach (var item in items)
        {
            if (item.Kind == AnnotationKind.Pin)
                DrawPin(g, imgRect, item, selectedId == item.Id, scaleMultiplier);
        }
    }

    public static void DrawOverlayGrid(Graphics g, RectangleF imgRect, int imageWidth, int imageHeight, OverlayGridMode mode)
    {
        if (mode == OverlayGridMode.None || imgRect.Width <= 4 || imgRect.Height <= 4) return;

        if (mode == OverlayGridMode.Ultrawide16x9SafeZone)
        {
            TacSimShot.Compare.AspectRatioMatrixEngine.DrawUltrawideSafeZoneOverlay(g, imgRect, imageWidth, imageHeight);
            return;
        }

        if (mode == OverlayGridMode.SafeAreas)
        {
            // 5% action-safe & 10% title-safe margins + rule-of-thirds + 21:9 center letterbox guides
            using var actionPen = new Pen(Color.FromArgb(145, 78, 168, 255), 1.2f) { DashStyle = DashStyle.Dash };
            using var titlePen = new Pen(Color.FromArgb(145, 58, 210, 159), 1.2f) { DashStyle = DashStyle.Dot };
            using var thirdPen = new Pen(Color.FromArgb(80, 232, 239, 250), 1f);

            var action = InflateByFraction(imgRect, 0.05f);
            var title = InflateByFraction(imgRect, 0.10f);
            g.DrawRectangle(actionPen, action.X, action.Y, action.Width, action.Height);
            g.DrawRectangle(titlePen, title.X, title.Y, title.Width, title.Height);

            for (int i = 1; i <= 2; i++)
            {
                float vx = imgRect.X + imgRect.Width * i / 3f;
                float hy = imgRect.Y + imgRect.Height * i / 3f;
                g.DrawLine(thirdPen, vx, imgRect.Top, vx, imgRect.Bottom);
                g.DrawLine(thirdPen, imgRect.Left, hy, imgRect.Right, hy);
            }

            // If image is ultrawide (>1.9:1), show 16:9 center safe pillarbox guides
            if (imageWidth > 0 && imageHeight > 0 && (double)imageWidth / imageHeight > 1.9)
            {
                float w169 = imgRect.Height * (16f / 9f);
                if (w169 < imgRect.Width)
                {
                    float x0 = imgRect.X + (imgRect.Width - w169) / 2f;
                    using var widePen = new Pen(Color.FromArgb(180, 247, 185, 85), 1.5f) { DashStyle = DashStyle.DashDot };
                    g.DrawLine(widePen, x0, imgRect.Top, x0, imgRect.Bottom);
                    g.DrawLine(widePen, x0 + w169, imgRect.Top, x0 + w169, imgRect.Bottom);
                }
            }
        }
        else if (mode == OverlayGridMode.Grid32Px && imageWidth > 0 && imageHeight > 0)
        {
            float sx = imgRect.Width / imageWidth;
            float sy = imgRect.Height / imageHeight;
            using var minorPen = new Pen(Color.FromArgb(55, 130, 175, 240), 1f);
            using var majorPen = new Pen(Color.FromArgb(105, 78, 168, 255), 1f);

            for (int px = 32; px < imageWidth; px += 32)
            {
                float x = imgRect.X + px * sx;
                g.DrawLine(px % 128 == 0 ? majorPen : minorPen, x, imgRect.Top, x, imgRect.Bottom);
            }
            for (int py = 32; py < imageHeight; py += 32)
            {
                float y = imgRect.Y + py * sy;
                g.DrawLine(py % 128 == 0 ? majorPen : minorPen, imgRect.Left, y, imgRect.Right, y);
            }
        }
    }

    public static void DrawRuler(Graphics g, RectangleF imgRect, RulerMeasurement m, int imageWidth, int imageHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0) return;
        float sx = imgRect.Width / imageWidth;
        float sy = imgRect.Height / imageHeight;

        float x1 = imgRect.X + m.X1 * sx;
        float y1 = imgRect.Y + m.Y1 * sy;
        float x2 = imgRect.X + m.X2 * sx;
        float y2 = imgRect.Y + m.Y2 * sy;

        using var guidePen = new Pen(Color.FromArgb(165, 78, 168, 255), 1.2f) { DashStyle = DashStyle.Dash };
        using var linePen = new Pen(Color.FromArgb(255, 247, 185, 65), 2f);
        using var dotBr = new SolidBrush(Color.FromArgb(255, 247, 185, 65));

        // Right-triangle orthogonal legs + diagonal
        g.DrawLine(guidePen, x1, y1, x2, y1);
        g.DrawLine(guidePen, x2, y1, x2, y2);
        g.DrawLine(linePen, x1, y1, x2, y2);
        g.FillEllipse(dotBr, x1 - 4, y1 - 4, 8, 8);
        g.FillEllipse(dotBr, x2 - 4, y2 - 4, 8, 8);

        string pill = $"ΔX {m.DeltaX}px ({m.PercentWidth:0.0}%) · ΔY {m.DeltaY}px ({m.PercentHeight:0.0}%) · {m.DistancePx:0.0}px";
        var sz = g.MeasureString(pill, DarkTheme.SmallBold);
        float px = Math.Clamp((x1 + x2) / 2f - sz.Width / 2f, imgRect.Left + 4, Math.Max(imgRect.Left + 4, imgRect.Right - sz.Width - 16));
        float py = Math.Clamp(Math.Min(y1, y2) - sz.Height - 12, imgRect.Top + 4, Math.Max(imgRect.Top + 4, imgRect.Bottom - sz.Height - 10));

        var rect = new RectangleF(px, py, sz.Width + 12, sz.Height + 6);
        using var bg = new SolidBrush(Color.FromArgb(230, 11, 16, 25));
        using var border = new Pen(DarkTheme.Warning, 1.2f);
        using var fg = new SolidBrush(DarkTheme.Text);
        g.FillRectangle(bg, rect);
        g.DrawRectangle(border, rect.X, rect.Y, rect.Width, rect.Height);
        g.DrawString(pill, DarkTheme.SmallBold, fg, rect.X + 6, rect.Y + 3);
    }

    private static void DrawRedact(Graphics g, Image? sourceImage, RectangleF imgRect, CanvasAnnotation item, bool selected, float scale)
    {
        var screenRect = ToScreenRect(imgRect, item);
        if (screenRect.Width < 2 || screenRect.Height < 2) return;

        if (sourceImage != null)
        {
            int srcX = Math.Clamp((int)(Math.Min(item.X, item.X2) * sourceImage.Width), 0, Math.Max(0, sourceImage.Width - 1));
            int srcY = Math.Clamp((int)(Math.Min(item.Y, item.Y2) * sourceImage.Height), 0, Math.Max(0, sourceImage.Height - 1));
            int srcW = Math.Clamp((int)(Math.Abs(item.X2 - item.X) * sourceImage.Width), 1, sourceImage.Width - srcX);
            int srcH = Math.Clamp((int)(Math.Abs(item.Y2 - item.Y) * sourceImage.Height), 1, sourceImage.Height - srcY);

            int blocksX = Math.Clamp(srcW / 12, 2, 24);
            int blocksY = Math.Clamp(srcH / 12, 2, 24);

            // Crop patch first and use HighQualityBilinear + TileFlipXY so edge pixels never bleed
            using var cropped = new Bitmap(srcW, srcH, PixelFormat.Format32bppArgb);
            using (var cg = Graphics.FromImage(cropped))
            {
                cg.DrawImage(sourceImage, new Rectangle(0, 0, srcW, srcH), new Rectangle(srcX, srcY, srcW, srcH), GraphicsUnit.Pixel);
            }

            using var tiny = new Bitmap(blocksX, blocksY, PixelFormat.Format32bppArgb);
            using (var tg = Graphics.FromImage(tiny))
            using (var attrs = new ImageAttributes())
            {
                attrs.SetWrapMode(WrapMode.TileFlipXY);
                tg.InterpolationMode = InterpolationMode.HighQualityBilinear;
                tg.DrawImage(cropped, new Rectangle(0, 0, blocksX, blocksY), 0, 0, srcW, srcH, GraphicsUnit.Pixel, attrs);
            }

            var prevInterp = g.InterpolationMode;
            var prevOffset = g.PixelOffsetMode;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(tiny, screenRect);
            g.InterpolationMode = prevInterp;
            g.PixelOffsetMode = prevOffset;
        }
        else
        {
            using var br = new SolidBrush(Color.FromArgb(240, 18, 22, 30));
            g.FillRectangle(br, screenRect);
        }

        var color = ResolveAnnotationColor(item);
        using var pen = new Pen(selected ? Color.White : Color.FromArgb(160, 143, 164, 194), (selected ? 2f : 1f) * scale)
        {
            DashStyle = DashStyle.Dash
        };
        g.DrawRectangle(pen, screenRect.X, screenRect.Y, screenRect.Width, screenRect.Height);

        if (!string.IsNullOrWhiteSpace(item.Label))
            DrawFloatingTag(g, imgRect, item.Label, new PointF(screenRect.X, screenRect.Y - 22 * scale), color, scale);
    }

    private static void DrawSpotlights(Graphics g, RectangleF imgRect, List<CanvasAnnotation> spotlights, string? selectedId, float scale)
    {
        using var region = new Region(imgRect);
        foreach (var sp in spotlights)
        {
            var r = ToScreenRect(imgRect, sp);
            if (r.Width >= 2 && r.Height >= 2)
                region.Exclude(r);
        }

        using var dimBrush = new SolidBrush(Color.FromArgb(150, 4, 8, 16));
        g.FillRegion(dimBrush, region);

        foreach (var sp in spotlights)
        {
            var r = ToScreenRect(imgRect, sp);
            bool sel = sp.Id == selectedId;
            var color = ResolveAnnotationColor(sp);
            using var pen = new Pen(sel ? Color.White : color, (sel ? 2.6f : 2f) * scale);
            g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);

            if (!string.IsNullOrWhiteSpace(sp.Label))
                DrawFloatingTag(g, imgRect, sp.Label, new PointF(r.X, r.Y - 22 * scale), color, scale);
        }
    }

    private static void DrawBox(Graphics g, RectangleF imgRect, CanvasAnnotation item, bool selected, float scale)
    {
        var r = ToScreenRect(imgRect, item);
        var color = ResolveAnnotationColor(item);
        using var fill = new SolidBrush(Color.FromArgb(26, color));
        using var pen = new Pen(selected ? Color.White : color, (selected ? 3f : 2.2f) * scale);
        g.FillRectangle(fill, r);
        g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);

        if (!string.IsNullOrWhiteSpace(item.Label))
            DrawFloatingTag(g, imgRect, item.Label, new PointF(r.X, r.Y - 22 * scale), color, scale);
    }

    private static void DrawArrow(Graphics g, RectangleF imgRect, CanvasAnnotation item, bool selected, float scale)
    {
        var p1 = ToScreenPoint(imgRect, item.X, item.Y);
        var p2 = ToScreenPoint(imgRect, item.X2, item.Y2);
        var color = ResolveAnnotationColor(item);

        using var pen = new Pen(selected ? Color.White : color, (selected ? 3.5f : 2.6f) * scale)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawLine(pen, p1, p2);

        // Filled triangular arrowhead at p2
        float dx = p2.X - p1.X;
        float dy = p2.Y - p1.Y;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len >= 6f)
        {
            float ux = dx / len, uy = dy / len;
            float headLen = 13f * scale;
            float headW = 6.5f * scale;
            PointF basePt = new(p2.X - ux * headLen, p2.Y - uy * headLen);
            PointF leftPt = new(basePt.X - uy * headW, basePt.Y + ux * headW);
            PointF rightPt = new(basePt.X + uy * headW, basePt.Y - ux * headW);
            using var headBrush = new SolidBrush(selected ? Color.White : color);
            g.FillPolygon(headBrush, [p2, leftPt, rightPt]);
        }

        if (!string.IsNullOrWhiteSpace(item.Label))
            DrawFloatingTag(g, imgRect, item.Label, new PointF(p1.X + 6, p1.Y - 22 * scale), color, scale);
    }

    private static void DrawPin(Graphics g, RectangleF imgRect, CanvasAnnotation item, bool selected, float scale)
    {
        var center = ToScreenPoint(imgRect, item.X, item.Y);
        var color = ResolveAnnotationColor(item);
        float radius = 13f * scale;
        var circle = new RectangleF(center.X - radius, center.Y - radius, radius * 2, radius * 2);

        if (selected)
        {
            var outer = RectangleF.Inflate(circle, 4f * scale, 4f * scale);
            using var ringPen = new Pen(Color.White, 2f * scale);
            g.DrawEllipse(ringPen, outer);
        }

        using var shadow = new SolidBrush(Color.FromArgb(140, 0, 0, 0));
        g.FillEllipse(shadow, circle.X + 1.5f, circle.Y + 2f, circle.Width, circle.Height);

        using var fill = new SolidBrush(color);
        using var border = new Pen(Color.FromArgb(245, 11, 16, 25), 2f * scale);
        g.FillEllipse(fill, circle);
        g.DrawEllipse(border, circle);

        using var font = new Font("Segoe UI Semibold", Math.Max(8.5f, 9.5f * scale), FontStyle.Bold);
        using var textBr = new SolidBrush(Color.FromArgb(11, 16, 25));
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(item.Number.ToString(), font, textBr, circle, sf);

        if (!string.IsNullOrWhiteSpace(item.Label))
        {
            string tagText = $"#{item.Number} {item.Label}";
            using var tagFont = new Font("Segoe UI Semibold", Math.Max(8f, 8.5f * scale), FontStyle.Bold);
            float estW = g.MeasureString(tagText, tagFont).Width + 10;
            float rightX = center.X + radius + 5;
            float x = (rightX + estW > imgRect.Right - 2)
                ? center.X - radius - 5 - estW
                : rightX;
            DrawFloatingTag(g, imgRect, tagText, new PointF(x, center.Y - 11 * scale), color, scale);
        }
    }

    private static void DrawFloatingTag(Graphics g, RectangleF imgRect, string text, PointF origin, Color accent, float scale)
    {
        using var font = new Font("Segoe UI Semibold", Math.Max(8f, 8.5f * scale), FontStyle.Bold);
        var sz = g.MeasureString(text, font);
        float w = sz.Width + 10;
        float h = sz.Height + 4;
        float maxX = Math.Max(imgRect.Left + 2, imgRect.Right - w - 2);
        float maxY = Math.Max(imgRect.Top + 2, imgRect.Bottom - h - 2);
        float x = Math.Clamp(origin.X, imgRect.Left + 2, maxX);
        float y = Math.Clamp(origin.Y, imgRect.Top + 2, maxY);
        var rect = new RectangleF(x, y, w, h);
        using var bg = new SolidBrush(Color.FromArgb(220, 11, 16, 25));
        using var pen = new Pen(accent, 1.1f);
        using var fg = new SolidBrush(DarkTheme.Text);
        g.FillRectangle(bg, rect);
        g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
        g.DrawString(text, font, fg, rect.X + 5, rect.Y + 2);
    }

    private static RectangleF InflateByFraction(RectangleF r, float frac) => new(
        r.X + r.Width * frac,
        r.Y + r.Height * frac,
        r.Width * (1f - 2f * frac),
        r.Height * (1f - 2f * frac));

    public static PointF ToScreenPoint(RectangleF imgRect, double nx, double ny) => new(
        imgRect.X + (float)(Math.Clamp(nx, 0, 1) * imgRect.Width),
        imgRect.Y + (float)(Math.Clamp(ny, 0, 1) * imgRect.Height));

    public static RectangleF ToScreenRect(RectangleF imgRect, CanvasAnnotation item)
    {
        double x1 = Math.Min(item.X, item.X2);
        double y1 = Math.Min(item.Y, item.Y2);
        double x2 = Math.Max(item.X, item.X2);
        double y2 = Math.Max(item.Y, item.Y2);
        return new RectangleF(
            imgRect.X + (float)(x1 * imgRect.Width),
            imgRect.Y + (float)(y1 * imgRect.Height),
            Math.Max(2f, (float)((x2 - x1) * imgRect.Width)),
            Math.Max(2f, (float)((y2 - y1) * imgRect.Height)));
    }
}
