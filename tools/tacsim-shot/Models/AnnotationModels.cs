using System.Drawing;

namespace TacSimShot.Models;

public enum AnnotationKind
{
    Pin,
    Arrow,
    Box,
    Spotlight,
    Redact
}

public enum AnnotationSeverity
{
    Clutter,
    Hierarchy,
    Bug,
    Copy,
    Idea
}

public enum CanvasToolMode
{
    Pan,
    Pin,
    Arrow,
    Box,
    Spotlight,
    Redact,
    Ruler,
    Eyedropper
}

public enum OverlayGridMode
{
    None,
    SafeAreas,
    Grid32Px,
    Ultrawide16x9SafeZone
}

/// <summary>
/// Single non-destructive vector annotation stored in normalized image coordinates (0..1)
/// inside the PNG `tacsim.annotations` iTXt chunk without altering raw screenshot pixels.
/// </summary>
public sealed class CanvasAnnotation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public AnnotationKind Kind { get; set; } = AnnotationKind.Pin;
    public int Number { get; set; }
    public AnnotationSeverity Severity { get; set; } = AnnotationSeverity.Clutter;
    public string Label { get; set; } = string.Empty;
    public string? Note { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
    public string? ColorHex { get; set; }

    public CanvasAnnotation Clone() => new()
    {
        Id = Id,
        Kind = Kind,
        Number = Number,
        Severity = Severity,
        Label = Label,
        Note = Note,
        X = X,
        Y = Y,
        X2 = X2,
        Y2 = Y2,
        ColorHex = ColorHex
    };
}

/// <summary>
/// Payload serialized into the RFC 2083 PNG `tacsim.annotations` iTXt chunk.
/// </summary>
public sealed class AnnotationsChunk
{
    public int SchemaVersion { get; set; } = 1;
    public string UpdatedAtUtc { get; set; } = DateTime.UtcNow.ToString("O");
    public List<CanvasAnnotation> Items { get; set; } = new();

    public int NextPinNumber()
    {
        int max = 0;
        foreach (var item in Items)
        {
            if (item.Kind == AnnotationKind.Pin && item.Number > max)
                max = item.Number;
        }
        return max + 1;
    }

    public void RenumberPins()
    {
        int n = 1;
        foreach (var item in Items)
        {
            if (item.Kind == AnnotationKind.Pin)
                item.Number = n++;
        }
    }
}

public sealed record RulerMeasurement(
    int X1,
    int Y1,
    int X2,
    int Y2,
    int DeltaX,
    int DeltaY,
    double DistancePx,
    double PercentWidth,
    double PercentHeight);

public sealed record WcagContrastResult(
    Color Foreground,
    Color Background,
    double ForegroundLuminance,
    double BackgroundLuminance,
    double ContrastRatio,
    bool PassesAaLarge,
    bool PassesAaNormal,
    bool PassesAaaLarge,
    bool PassesAaaNormal)
{
    public string GradeLabel =>
        PassesAaaNormal ? "AAA" :
        PassesAaNormal ? "AA" :
        PassesAaLarge ? "AA Large" : "FAIL";

    public string ForegroundHex => $"#{Foreground.R:X2}{Foreground.G:X2}{Foreground.B:X2}";
    public string BackgroundHex => $"#{Background.R:X2}{Background.G:X2}{Background.B:X2}";
}

/// <summary>
/// Exact W3C WCAG 2.1 color luminance/contrast math and pixel caliper calculations.
/// </summary>
public static class DesignCalipersMath
{
    public static double RelativeLuminance(Color c)
    {
        double r = LinearizeSrgb(c.R / 255.0);
        double g = LinearizeSrgb(c.G / 255.0);
        double b = LinearizeSrgb(c.B / 255.0);
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    public static WcagContrastResult ComputeContrast(Color foreground, Color background)
    {
        double l1 = RelativeLuminance(foreground);
        double l2 = RelativeLuminance(background);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        double ratio = (lighter + 0.05) / (darker + 0.05);

        return new WcagContrastResult(
            Foreground: foreground,
            Background: background,
            ForegroundLuminance: Math.Round(l1, 4),
            BackgroundLuminance: Math.Round(l2, 4),
            ContrastRatio: Math.Round(ratio, 2),
            PassesAaLarge: ratio >= 3.0,
            PassesAaNormal: ratio >= 4.5,
            PassesAaaLarge: ratio >= 4.5,
            PassesAaaNormal: ratio >= 7.0);
    }

    public static RulerMeasurement MeasurePixels(int imageWidth, int imageHeight, int x1, int y1, int x2, int y2)
    {
        int dx = Math.Abs(x2 - x1);
        int dy = Math.Abs(y2 - y1);
        double dist = Math.Sqrt((double)dx * dx + (double)dy * dy);
        double pctW = imageWidth > 0 ? dx * 100.0 / imageWidth : 0;
        double pctH = imageHeight > 0 ? dy * 100.0 / imageHeight : 0;
        return new RulerMeasurement(x1, y1, x2, y2, dx, dy, Math.Round(dist, 1), Math.Round(pctW, 1), Math.Round(pctH, 1));
    }

    private static double LinearizeSrgb(double channel) =>
        channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
}
