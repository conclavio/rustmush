using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using NUnit.Framework;
using TacSimShot.Audit;
using TacSimShot.Models;
using TacSimShot.Png;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class SessionAuditTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_audit_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    public void AuditSession_DetectsBrokenAndStalePortFeeds()
    {
        string png = Path.Combine(_tempDir, "001_trade.png");
        WriteRichPng(png,
            panelsJson: """
            {
              "portFeeds": [
                {"feed":"port.trade","section":"bids","shown":1,"state":"Loading","old":false},
                {"feed":"port.trade","section":"balance","shown":1,"state":"Data","old":true,"trouble":"timeout"},
                {"feed":"port.hidden","section":"x","shown":0,"state":"Refused","old":false}
              ]
            }
            """);

        var report = SessionAuditEngine.AuditSession("Test", _tempDir, new[]
        {
            new SessionShotEntry { Sequence = 1, FileName = "001_trade.png", Width = 160, Height = 90, Tags = ["catalog-unity"] }
        }, new AuditOptions(EnablePixelContrastCheck: false, EnableDuplicateDetection: false));

        Assert.That(report.ErrorCount, Is.EqualTo(1));
        Assert.That(report.WarningCount, Is.EqualTo(1));
        Assert.That(report.Findings.Any(f => f.RuleId == "StaleOrBrokenPortFeed" && f.Severity == AuditSeverity.Error && f.Title.Contains("port.trade/bids")), Is.True);
        Assert.That(report.Findings.Any(f => f.RuleId == "StaleOrBrokenPortFeed" && f.Severity == AuditSeverity.Warning && f.Title.Contains("port.trade/balance")), Is.True);
        // Hidden feed (shown=0) must NOT be flagged
        Assert.That(report.Findings.Any(f => f.Title.Contains("port.hidden")), Is.False);
    }

    [Test]
    public void AuditSession_FlagsHighCoverageOnGameplayOnlyAndDetectsTinyAndEdgeClippedOcr()
    {
        string png1 = Path.Combine(_tempDir, "001_hud.png");
        string png2 = Path.Combine(_tempDir, "002_modal.png");

        var vision1 = new VisionChunk
        {
            ImageWidth = 1600,
            ImageHeight = 900,
            UiCoverageRatio = 0.78,
            OcrLines =
            [
                new OcrLineInfo { Text = "Micro label", PixelBounds = new PixelRect { X = 100, Y = 100, Width = 80, Height = 8 }, NormalizedBounds = new NormalizedRect { X = 0.06, Y = 0.11, Width = 0.05, Height = 0.009 } },
                new OcrLineInfo { Text = "Truncated Button Title", PixelBounds = new PixelRect { X = 1520, Y = 40, Width = 80, Height = 18 }, NormalizedBounds = new NormalizedRect { X = 0.95, Y = 0.04, Width = 0.05, Height = 0.02 } }
            ]
        };
        var vision2 = new VisionChunk { ImageWidth = 1600, ImageHeight = 900, UiCoverageRatio = 0.85, HasVisualModalOverlay = true };

        WriteRichPng(png1, vision: vision1);
        WriteRichPng(png2, vision: vision2);

        var report = SessionAuditEngine.AuditSession("Layout", _tempDir, new[]
        {
            new SessionShotEntry { Sequence = 1, FileName = "001_hud.png", Width = 1600, Height = 900, Tags = ["catalog-unity"] },
            new SessionShotEntry { Sequence = 2, FileName = "002_modal.png", Width = 1600, Height = 900, Tags = ["catalog-unity"], OpenModals = ["trade"] }
        }, new AuditOptions(EnablePixelContrastCheck: false, EnableDuplicateDetection: false));

        Assert.That(report.Findings.Any(f => f.Sequence == 1 && f.RuleId == "ExcessiveUiCoverage"), Is.True);
        Assert.That(report.Findings.Any(f => f.Sequence == 2 && f.RuleId == "ExcessiveUiCoverage"), Is.False);
        Assert.That(report.Findings.Any(f => f.Sequence == 1 && f.RuleId == "TinyOcrText"), Is.True);
        Assert.That(report.Findings.Any(f => f.Sequence == 1 && f.RuleId == "EdgeClippedOcrText"), Is.True);
    }

    [Test]
    public void AuditSession_DetectsLowContrastOcrBoxAndConsecutiveDuplicateFrames()
    {
        string png1 = Path.Combine(_tempDir, "001_low.png");
        string png2 = Path.Combine(_tempDir, "002_dup.png");

        var vision = new VisionChunk
        {
            ImageWidth = 120,
            ImageHeight = 80,
            OcrLines =
            [
                new OcrLineInfo { Text = "Faint Gray Label", PixelBounds = new PixelRect { X = 10, Y = 10, Width = 80, Height = 18 }, NormalizedBounds = new NormalizedRect { X = 0.08, Y = 0.12, Width = 0.66, Height = 0.22 } }
            ]
        };

        // Uniform dark slate box (1.0:1 contrast) in both shots -> triggers BOTH LowTextContrast and DuplicateConsecutiveFrame
        WriteRichPng(png1, vision: vision, fill: Color.FromArgb(42, 46, 54));
        WriteRichPng(png2, vision: vision, fill: Color.FromArgb(42, 46, 54));

        var report = SessionAuditEngine.AuditSession("ContrastAndDup", _tempDir, new[]
        {
            new SessionShotEntry { Sequence = 1, FileName = "001_low.png", Width = 120, Height = 80 },
            new SessionShotEntry { Sequence = 2, FileName = "002_dup.png", Width = 120, Height = 80 }
        }, new AuditOptions(EnablePixelContrastCheck: true, EnableDuplicateDetection: true));

        Assert.That(report.Findings.Any(f => f.Sequence == 1 && f.RuleId == "LowTextContrast"), Is.True);
        Assert.That(report.Findings.Any(f => f.Sequence == 2 && f.RuleId == "DuplicateConsecutiveFrame"), Is.True);
        Assert.That(report.HealthScore, Is.LessThan(100));
    }

    [Test]
    public void AuditSession_ComputesCatalogCoverageGapAgainstScreensJson()
    {
        // Create fake mini repo with docs/interface/screens.json
        string repo = Path.Combine(_tempDir, "repo");
        Directory.CreateDirectory(Path.Combine(repo, "docs", "interface"));
        File.WriteAllText(Path.Combine(repo, "docs", "interface", "screens.json"), """
        [
          {"id":"login","title":"Login","group":"Sign-in","clients":{"unity":true}},
          {"id":"trade-exchange","title":"Trade","group":"Port","clients":{"unity":true}},
          {"id":"nav-map","title":"Map","group":"Space","clients":{"unity":true}}
        ]
        """);

        string png = Path.Combine(_tempDir, "001_login.png");
        WriteRichPng(png);

        var report = SessionAuditEngine.AuditSession("CatalogCheck", _tempDir, new[]
        {
            new SessionShotEntry { Sequence = 1, FileName = "001_login.png", ActiveScreen = "login", Width = 120, Height = 80, Tags = ["catalog-unity"] }
        }, new AuditOptions(EnablePixelContrastCheck: false, EnableDuplicateDetection: false, RepoRootPath: repo));

        Assert.That(report.CatalogClientId, Is.EqualTo("unity"));
        Assert.That(report.CatalogExpectedCount, Is.EqualTo(3));
        Assert.That(report.MissingCatalogScreens, Is.EquivalentTo(new[] { "trade-exchange", "nav-map" }));
        Assert.That(report.Findings.Any(f => f.RuleId == "CatalogCoverageGap"), Is.True);
    }

    private static void WriteRichPng(string path, string? panelsJson = null, VisionChunk? vision = null, Color? fill = null)
    {
        using var bmp = new Bitmap(120, 80, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(fill ?? Color.FromArgb(16, 22, 34));
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);

        var chunks = new List<PngTextChunk>();
        if (panelsJson != null) chunks.Add(new PngTextChunk(PngChunkKeywords.Panels, panelsJson, true));
        if (vision != null) chunks.Add(new PngTextChunk(PngChunkKeywords.Vision, JsonSerializer.Serialize(vision, TacSimJsonOptions.Compact), true));

        byte[] bytes = chunks.Count > 0 ? PngMetadataCodec.InjectItxtChunks(ms.ToArray(), chunks) : ms.ToArray();
        File.WriteAllBytes(path, bytes);
    }
}
