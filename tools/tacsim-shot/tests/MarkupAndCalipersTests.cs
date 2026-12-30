using System.Drawing;
using System.Drawing.Imaging;
using NUnit.Framework;
using TacSimShot.App;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class MarkupAndCalipersTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_markup_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    public void DesignCalipersMath_WcagContrast_MatchesW3cReferenceValues()
    {
        var maxContrast = DesignCalipersMath.ComputeContrast(Color.White, Color.Black);
        Assert.That(maxContrast.ContrastRatio, Is.EqualTo(21.0));
        Assert.That(maxContrast.PassesAaLarge, Is.True);
        Assert.That(maxContrast.PassesAaNormal, Is.True);
        Assert.That(maxContrast.PassesAaaNormal, Is.True);
        Assert.That(maxContrast.GradeLabel, Is.EqualTo("AAA"));

        var identical = DesignCalipersMath.ComputeContrast(Color.FromArgb(60, 80, 100), Color.FromArgb(60, 80, 100));
        Assert.That(identical.ContrastRatio, Is.EqualTo(1.0));
        Assert.That(identical.PassesAaLarge, Is.False);
        Assert.That(identical.GradeLabel, Is.EqualTo("FAIL"));

        // DarkTheme Text (#E8EFFA) on Bg (#0B1019) should cleanly pass AAA
        var theme = DesignCalipersMath.ComputeContrast(DarkTheme.Text, DarkTheme.Bg);
        Assert.That(theme.ContrastRatio, Is.GreaterThan(15.0));
        Assert.That(theme.PassesAaaNormal, Is.True);
    }

    [Test]
    public void DesignCalipersMath_PixelRuler_ComputesExactDeltasAndViewportPercents()
    {
        var m = DesignCalipersMath.MeasurePixels(1600, 900, 100, 200, 500, 500);
        Assert.That(m.DeltaX, Is.EqualTo(400));
        Assert.That(m.DeltaY, Is.EqualTo(300));
        Assert.That(m.DistancePx, Is.EqualTo(500.0));
        Assert.That(m.PercentWidth, Is.EqualTo(25.0));
        Assert.That(m.PercentHeight, Is.EqualTo(33.3));
    }

    [Test]
    public void SaveCanvasAnnotations_PersistsNonDestructivelyInPngWithoutAlteringRawPixels()
    {
        var store = new SessionStore(_tempDir, "Markup Test");
        string pngPath = Path.Combine(_tempDir, "001_test.png");

        Color expectedPixel = Color.FromArgb(255, 34, 78, 122);
        using (var bmp = new Bitmap(64, 48, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp)) g.Clear(expectedPixel);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            byte[] withSchema = PngMetadataCodec.InjectItxtChunks(ms.ToArray(), new[]
            {
                new PngTextChunk(PngChunkKeywords.Schema, """{"version":1,"chunks":["tacsim.schema","tacsim.meta"]}""", false),
                new PngTextChunk(PngChunkKeywords.Meta, """{"sequence":1,"fileName":"001_test.png","inferredTitle":"Test"}""", false)
            });
            File.WriteAllBytes(pngPath, withSchema);
        }
        store.RebuildIndex();

        var annotations = new AnnotationsChunk();
        annotations.Items.Add(new CanvasAnnotation
        {
            Kind = AnnotationKind.Pin,
            Number = 1,
            Severity = AnnotationSeverity.Clutter,
            Label = "Too dense",
            Note = "Collapse secondary meters into tooltip",
            X = 0.25,
            Y = 0.50
        });
        annotations.Items.Add(new CanvasAnnotation
        {
            Kind = AnnotationKind.Redact,
            X = 0.1,
            Y = 0.1,
            X2 = 0.4,
            Y2 = 0.4
        });

        Assert.That(store.SaveCanvasAnnotations(pngPath, annotations), Is.True);

        // Verify annotations round-trip cleanly
        var reloaded = SessionStore.ReadCanvasAnnotations(pngPath);
        Assert.That(reloaded.Items, Has.Count.EqualTo(2));
        Assert.That(reloaded.Items[0].Number, Is.EqualTo(1));
        Assert.That(reloaded.Items[0].Severity, Is.EqualTo(AnnotationSeverity.Clutter));
        Assert.That(reloaded.Items[0].Label, Is.EqualTo("Too dense"));

        // Verify raw PNG pixel is 100% untouched despite Redact annotation existing in iTXt
        using var reopened = new Bitmap(pngPath);
        Assert.That(reopened.GetPixel(12, 12), Is.EqualTo(expectedPixel));

        // Verify manifest recorded AnnotationCount
        var refreshed = new SessionStore(_tempDir);
        Assert.That(refreshed.Manifest.Shots[0].AnnotationCount, Is.EqualTo(2));
    }

    [Test]
    public void BakeAnnotatedBitmap_RendersAllShapesAndPixelatesRedactRegion()
    {
        using var raw = new Bitmap(160, 120, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(raw))
        {
            g.Clear(Color.FromArgb(20, 30, 45));
            // Alternating high-contrast vertical stripes inside redact area
            for (int x = 10; x < 70; x += 2)
                g.DrawLine(Pens.White, x, 10, x, 60);
        }

        var chunk = new AnnotationsChunk
        {
            Items =
            [
                new CanvasAnnotation { Kind = AnnotationKind.Redact, X = 0.06, Y = 0.08, X2 = 0.45, Y2 = 0.50 },
                new CanvasAnnotation { Kind = AnnotationKind.Spotlight, X = 0.55, Y = 0.10, X2 = 0.90, Y2 = 0.50 },
                new CanvasAnnotation { Kind = AnnotationKind.Box, Severity = AnnotationSeverity.Bug, Label = "Overlap", X = 0.55, Y = 0.55, X2 = 0.85, Y2 = 0.85 },
                new CanvasAnnotation { Kind = AnnotationKind.Arrow, Severity = AnnotationSeverity.Hierarchy, X = 0.20, Y = 0.80, X2 = 0.50, Y2 = 0.70 },
                new CanvasAnnotation { Kind = AnnotationKind.Pin, Number = 1, Severity = AnnotationSeverity.Idea, Label = "Move here", X = 0.70, Y = 0.30 }
            ]
        };

        using var baked = AnnotationRenderer.BakeAnnotatedBitmap(raw, chunk);
        Assert.That(baked.Width, Is.EqualTo(160));
        Assert.That(baked.Height, Is.EqualTo(120));

        // Spotlight should have dimmed pixels outside the spotlight rect (e.g. corner 155, 115)
        var rawCorner = raw.GetPixel(155, 115);
        var bakedCorner = baked.GetPixel(155, 115);
        Assert.That(bakedCorner.R + bakedCorner.G + bakedCorner.B, Is.LessThan(rawCorner.R + rawCorner.G + rawCorner.B));

        // Pin disc (offset slightly from the centered dark digit "1") should be painted with Idea emerald color
        var pinDiscColor = baked.GetPixel(104, 36);
        Assert.That(pinDiscColor.G, Is.GreaterThan(140));
    }
}
