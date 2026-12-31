using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using TacSimShot.Models;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace TacSimShot.Vision;

public sealed class VisionAnalysisResult
{
    public required VisionChunk Vision { get; init; }
    public required long ElapsedMs { get; init; }
}

/// <summary>
/// Local offline Computer Vision + Windows WinRT OCR analyzer for TacSim 3D screenshots.
/// Extracts every visible text line with screen-space bounding boxes, performs 2x upscaled
/// header/context OCR for robust fallback naming, and detects TacSim dark-slate UI panel regions
/// and modal overlays directly from the captured bitmap pixels.
/// </summary>
public static partial class ScreenVisionAnalyzer
{
    private static readonly Lazy<OcrEngine?> SharedEngine = new(() =>
    {
        try
        {
            var eng = OcrEngine.TryCreateFromUserProfileLanguages();
            if (eng != null) return eng;
            return OcrEngine.TryCreateFromLanguage(new Language("en-US"));
        }
        catch
        {
            return null;
        }
    });

    [GeneratedRegex(@"\[FLOOR\s+(\d)[1lI\|]\b", RegexOptions.IgnoreCase)]
    private static partial Regex FloorBracketGlitchRegex();

    [GeneratedRegex(@"\[Step\s+(\d+/\d+)[1lI\|]\b", RegexOptions.IgnoreCase)]
    private static partial Regex StepBracketGlitchRegex();

    public static async Task<VisionAnalysisResult> AnalyzeAsync(Bitmap bitmap, bool runOcr = true)
    {
        var sw = Stopwatch.StartNew();
        var vision = new VisionChunk
        {
            ImageWidth = bitmap.Width,
            ImageHeight = bitmap.Height
        };

        // 1. Pixel-level Computer Vision panel & modal layout analysis
        AnalyzeVisualUiRegions(bitmap, vision);

        // 2. Windows built-in WinRT OCR (full frame + targeted 2x upscaled HUD header crops)
        OcrEngine? engine = runOcr ? SharedEngine.Value : null;
        if (engine != null)
        {
            vision.OcrAvailable = true;
            vision.OcrLanguage = engine.RecognizerLanguage?.LanguageTag;

            try
            {
                using var fullSb = BitmapToSoftwareBitmap(bitmap);
                var ocrRes = await engine.RecognizeAsync(fullSb).AsTask().ConfigureAwait(false);
                double invW = 1.0 / Math.Max(1, bitmap.Width);
                double invH = 1.0 / Math.Max(1, bitmap.Height);

                foreach (var line in ocrRes.Lines)
                {
                    if (line.Words.Count == 0) continue;
                    double minX = double.MaxValue, minY = double.MaxValue;
                    double maxX = 0, maxY = 0;
                    foreach (var w in line.Words)
                    {
                        var r = w.BoundingRect;
                        if (r.X < minX) minX = r.X;
                        if (r.Y < minY) minY = r.Y;
                        if (r.X + r.Width > maxX) maxX = r.X + r.Width;
                        if (r.Y + r.Height > maxY) maxY = r.Y + r.Height;
                    }

                    var norm = new NormalizedRect
                    {
                        X = Math.Round(minX * invW, 4),
                        Y = Math.Round(minY * invH, 4),
                        Width = Math.Round((maxX - minX) * invW, 4),
                        Height = Math.Round((maxY - minY) * invH, 4)
                    };

                    vision.OcrLines.Add(new OcrLineInfo
                    {
                        Text = RepairCommonOcrGlitches(line.Text.Trim()),
                        Zone = ClassifyHudZone(norm),
                        PixelBounds = new PixelRect
                        {
                            X = (int)Math.Round(minX),
                            Y = (int)Math.Round(minY),
                            Width = (int)Math.Round(maxX - minX),
                            Height = (int)Math.Round(maxY - minY)
                        },
                        NormalizedBounds = norm
                    });
                }

                // Targeted 2x upscaled crop OCR on upper-left location strip for crisp small-text accuracy
                vision.InferredLocationOcr = await RecognizeUpscaledCropAsync(
                    engine, bitmap, 0.0, 0.0, 0.42, 0.08, scale: 2.0).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(vision.InferredLocationOcr))
                {
                    vision.InferredLocationOcr = vision.OcrLines
                        .FirstOrDefault(l => l.Zone == "top_left_location")?.Text;
                }

                // Targeted 2x upscaled crop OCR on bottom context strip ("Station Walk | Room: ...")
                vision.InferredContextStripOcr = await RecognizeUpscaledCropAsync(
                    engine, bitmap, 0.28, 0.885, 0.42, 0.045, scale: 2.0).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(vision.InferredContextStripOcr))
                {
                    vision.InferredContextStripOcr = vision.OcrLines
                        .FirstOrDefault(l => l.Zone == "bottom_center_context")?.Text;
                }

                // If CV detected a central modal overlay, infer its headline from the topmost OCR line inside it
                if (vision.HasVisualModalOverlay && vision.EstimatedModalBounds != null)
                {
                    var mb = vision.EstimatedModalBounds;
                    vision.InferredModalTitleOcr = vision.OcrLines
                        .Where(l =>
                            l.NormalizedBounds.X >= mb.X - 0.02 &&
                            l.NormalizedBounds.X <= mb.X + mb.Width &&
                            l.NormalizedBounds.Y >= mb.Y - 0.02 &&
                            l.NormalizedBounds.Y <= mb.Y + 0.14 &&
                            l.Text.Length >= 3)
                        .OrderBy(l => l.NormalizedBounds.Y)
                        .ThenBy(l => l.NormalizedBounds.X)
                        .Select(l => l.Text)
                        .FirstOrDefault();
                }
            }
            catch
            {
                // Keep CV results even if OCR throws on an unusual frame
            }
        }

        sw.Stop();
        return new VisionAnalysisResult
        {
            Vision = vision,
            ElapsedMs = sw.ElapsedMilliseconds
        };
    }

    private static async Task<string?> RecognizeUpscaledCropAsync(
        OcrEngine engine,
        Bitmap source,
        double normX,
        double normY,
        double normW,
        double normH,
        double scale)
    {
        int x = Math.Clamp((int)(source.Width * normX), 0, Math.Max(0, source.Width - 1));
        int y = Math.Clamp((int)(source.Height * normY), 0, Math.Max(0, source.Height - 1));
        int w = Math.Clamp((int)(source.Width * normW), 1, source.Width - x);
        int h = Math.Clamp((int)(source.Height * normH), 1, source.Height - y);
        if (w < 8 || h < 8) return null;

        int dstW = Math.Max(16, (int)(w * scale));
        int dstH = Math.Max(16, (int)(h * scale));

        using var crop = new Bitmap(dstW, dstH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(crop))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawImage(source, new Rectangle(0, 0, dstW, dstH), new Rectangle(x, y, w, h), GraphicsUnit.Pixel);
        }

        using var sb = BitmapToSoftwareBitmap(crop);
        var res = await engine.RecognizeAsync(sb).AsTask().ConfigureAwait(false);
        if (res.Lines.Count == 0) return null;

        string joined = string.Join(" ", res.Lines.Select(l => l.Text.Trim()).Where(s => s.Length > 0));
        return string.IsNullOrWhiteSpace(joined) ? null : RepairCommonOcrGlitches(joined);
    }

    private static SoftwareBitmap BitmapToSoftwareBitmap(Bitmap bmp)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            int byteCount = Math.Abs(data.Stride) * bmp.Height;
            var bytes = new byte[byteCount];
            if (data.Stride == bmp.Width * 4)
            {
                Marshal.Copy(data.Scan0, bytes, 0, byteCount);
            }
            else
            {
                int rowBytes = bmp.Width * 4;
                bytes = new byte[rowBytes * bmp.Height];
                for (int row = 0; row < bmp.Height; row++)
                    Marshal.Copy(IntPtr.Add(data.Scan0, row * data.Stride), bytes, row * rowBytes, rowBytes);
            }

            var buf = CryptographicBuffer.CreateFromByteArray(bytes);
            return SoftwareBitmap.CreateCopyFromBuffer(buf, BitmapPixelFormat.Bgra8, bmp.Width, bmp.Height, BitmapAlphaMode.Premultiplied);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    /// <summary>
    /// Fast grid-based Computer Vision detector for TacSim's dark blue-slate translucent UI chrome
    /// and dimmed central modal overlays. Runs in ~10-20 ms on a 2560x1440 frame.
    /// </summary>
    private static unsafe void AnalyzeVisualUiRegions(Bitmap bmp, VisionChunk vision)
    {
        const int cols = 160;
        const int rows = 90;
        bool[,] uiMask = new bool[rows, cols];

        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte* basePtr = (byte*)data.Scan0;
            int uiCells = 0;

            for (int gy = 0; gy < rows; gy++)
            {
                int py0 = (gy * bmp.Height) / rows;
                int py1 = Math.Max(py0 + 1, ((gy + 1) * bmp.Height) / rows);
                int pyMid = (py0 + py1) / 2;
                byte* rowPtr = basePtr + pyMid * data.Stride;

                for (int gx = 0; gx < cols; gx++)
                {
                    int px0 = (gx * bmp.Width) / cols;
                    int px1 = Math.Max(px0 + 1, ((gx + 1) * bmp.Width) / cols);
                    int pxMid = (px0 + px1) / 2;

                    byte b = rowPtr[pxMid * 4];
                    byte g = rowPtr[pxMid * 4 + 1];
                    byte r = rowPtr[pxMid * 4 + 2];

                    // TacSim UI chrome signature: dark slate-navy panels (#070E1A .. #263A56)
                    // characterized by low luminance and cool blue dominance (b > r + 4, b >= g).
                    int lum = (r * 30 + g * 59 + b * 11) / 100;
                    bool isDarkNavyChrome = lum >= 5 && lum <= 68 && b >= r + 4 && b >= g && (b - r) <= 55;
                    // Also capture deep charcoal-brown/amber quest banners & dark chat backgrounds
                    bool isDarkBanner = lum >= 8 && lum <= 52 && r >= b + 12 && g >= b + 4 && (r - b) <= 65;

                    if (isDarkNavyChrome || isDarkBanner)
                    {
                        uiMask[gy, gx] = true;
                        uiCells++;
                    }
                }
            }

            vision.UiCoverageRatio = Math.Round(uiCells / (double)(cols * rows), 4);
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        // Connected-component labeling over the 160x90 UI grid to find distinct UI panel boxes
        bool[,] visited = new bool[rows, cols];
        var queue = new Queue<(int y, int x)>();
        var boxes = new List<DetectedPanelBox>();

        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                if (!uiMask[y, x] || visited[y, x]) continue;
                visited[y, x] = true;
                queue.Enqueue((y, x));
                int minX = x, maxX = x, minY = y, maxY = y, count = 0;

                while (queue.Count > 0)
                {
                    var (cy, cx) = queue.Dequeue();
                    count++;
                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;

                    TryEnqueue(cy - 1, cx);
                    TryEnqueue(cy + 1, cx);
                    TryEnqueue(cy, cx - 1);
                    TryEnqueue(cy, cx + 1);
                }

                void TryEnqueue(int ny, int nx)
                {
                    if (ny >= 0 && ny < rows && nx >= 0 && nx < cols && uiMask[ny, nx] && !visited[ny, nx])
                    {
                        visited[ny, nx] = true;
                        queue.Enqueue((ny, nx));
                    }
                }

                // Ignore tiny noisy specks (< 0.4% of screen)
                if (count < 55) continue;

                double nx0 = minX / (double)cols;
                double ny0 = minY / (double)rows;
                double nw = (maxX - minX + 1) / (double)cols;
                double nh = (maxY - minY + 1) / (double)rows;
                int boxArea = (maxX - minX + 1) * (maxY - minY + 1);
                double density = count / (double)Math.Max(1, boxArea);

                string kind = ClassifyPanelBoxKind(nx0, ny0, nw, nh, density);
                boxes.Add(new DetectedPanelBox
                {
                    RegionKind = kind,
                    FillDensity = Math.Round(density, 3),
                    NormalizedBounds = new NormalizedRect
                    {
                        X = Math.Round(nx0, 4),
                        Y = Math.Round(ny0, 4),
                        Width = Math.Round(nw, 4),
                        Height = Math.Round(nh, 4)
                    },
                    PixelBounds = new PixelRect
                    {
                        X = (int)Math.Round(nx0 * bmp.Width),
                        Y = (int)Math.Round(ny0 * bmp.Height),
                        Width = (int)Math.Round(nw * bmp.Width),
                        Height = (int)Math.Round(nh * bmp.Height)
                    }
                });
            }
        }

        vision.DetectedUiRegions = boxes
            .OrderByDescending(b => b.NormalizedBounds.Width * b.NormalizedBounds.Height)
            .Take(24)
            .ToList();

        // Check if there is a large centered modal dialog covering the middle viewport
        var modalCandidate = vision.DetectedUiRegions.FirstOrDefault(b =>
            b.RegionKind == "center_modal" &&
            b.NormalizedBounds.Width >= 0.35 &&
            b.NormalizedBounds.Height >= 0.35 &&
            b.FillDensity >= 0.45);

        if (modalCandidate != null)
        {
            vision.HasVisualModalOverlay = true;
            vision.EstimatedModalBounds = modalCandidate.NormalizedBounds;
        }
        else
        {
            // Also check center viewport UI density directly (handles full-screen darkened modal overlays)
            int centerTotal = 0, centerUi = 0;
            for (int y = (int)(rows * 0.14); y < (int)(rows * 0.80); y++)
            {
                for (int x = (int)(cols * 0.16); x < (int)(cols * 0.82); x++)
                {
                    centerTotal++;
                    if (uiMask[y, x]) centerUi++;
                }
            }
            if (centerTotal > 0 && centerUi / (double)centerTotal >= 0.58)
            {
                vision.HasVisualModalOverlay = true;
                vision.EstimatedModalBounds = new NormalizedRect { X = 0.12, Y = 0.10, Width = 0.76, Height = 0.76 };
            }
        }
    }

    private static string ClassifyPanelBoxKind(double x, double y, double w, double h, double density)
    {
        if (y < 0.08 && w > 0.60 && h < 0.14) return "top_bar";
        if (x < 0.05 && y > 0.60 && w < 0.35 && h > 0.20) return "chat_panel";
        if (x > 0.78 && y > 0.08 && w < 0.24) return "right_sidebar";
        if (x < 0.05 && y >= 0.06 && y < 0.25 && w < 0.26 && h < 0.20) return "ship_card";
        if (y > 0.80 && w > 0.40 && h < 0.20) return "bottom_action_bar";
        if (x >= 0.06 && x <= 0.40 && y >= 0.06 && y <= 0.35 && w >= 0.35 && h >= 0.35 && density >= 0.45)
            return "center_modal";
        return "ui_panel";
    }

    public static string ClassifyHudZone(NormalizedRect r)
    {
        double cx = r.X + r.Width * 0.5;
        double cy = r.Y + r.Height * 0.5;

        if (cy < 0.075)
            return cx < 0.42 ? "top_left_location" : "top_nav_bar";
        if (cx < 0.22 && cy < 0.22)
            return "upper_left_ship_card";
        if (cx >= 0.30 && cx <= 0.84 && cy < 0.13)
            return "top_center_banner";
        if (cx >= 0.83 && cy < 0.13)
            return "top_right_status";
        if (cx >= 0.83 && cy >= 0.13 && cy < 0.41)
            return "right_minimap";
        if (cx >= 0.83 && cy >= 0.41 && cy < 0.70)
            return "right_quest_tracker";
        if (cx < 0.29 && cy >= 0.66)
            return "bottom_left_chat";
        if (cx >= 0.28 && cy >= 0.81 && cy < 0.885)
            return "bottom_center_welcome";
        if (cx >= 0.28 && cy >= 0.885 && cy < 0.925)
            return "bottom_center_context";
        if (cx >= 0.28 && cy >= 0.925)
            return "bottom_action_bar";
        return "center_modal_or_world";
    }

    public static string RepairCommonOcrGlitches(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        string s = FloorBracketGlitchRegex().Replace(text, "[FLOOR $1]");
        s = StepBracketGlitchRegex().Replace(s, "[Step $1]");
        return s;
    }
}
