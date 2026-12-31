using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using NUnit.Framework;
using TacSimShot.App;
using TacSimShot.Audit;
using TacSimShot.Export;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class StyleDnaTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_styledna_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    public void StyleDnaAnalyzer_DetectsPaletteDrift_TypeSprawl_AndChromeBudgetOverruns()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "drift_session"), "Drift Session");

        // 5 screens using 5 noticeably different dark-navy/slate surface fills + 5 amber warning shades
        Color[] surfaces =
        [
            Color.FromArgb(10, 14, 22),
            Color.FromArgb(26, 36, 54),
            Color.FromArgb(44, 58, 82),
            Color.FromArgb(14, 42, 62),
            Color.FromArgb(58, 42, 68)
        ];
        Color[] warnings =
        [
            Color.FromArgb(245, 200, 60),
            Color.FromArgb(230, 155, 40),
            Color.FromArgb(255, 230, 110),
            Color.FromArgb(205, 130, 20),
            Color.FromArgb(245, 180, 95)
        ];

        // 8 distinct widely spaced OCR line heights + header height jumping 16px..32px
        int[] lineHeightsPerShot = [9, 13, 17, 21, 26];
        double[] coverages = [0.28, 0.52, 0.61, 0.72, 0.35];
        bool[] hasModals = [false, false, false, true, false];

        for (int i = 0; i < 5; i++)
        {
            int seq = i + 1;
            string file = $"{seq:D3}_screen_{seq}.png";
            var vision = new VisionChunk
            {
                ImageWidth = 320,
                ImageHeight = 180,
                OcrAvailable = true,
                UiCoverageRatio = coverages[i],
                HasVisualModalOverlay = hasModals[i],
                OcrLines =
                [
                    new OcrLineInfo
                    {
                        Text = $"STATION SECTOR {seq}",
                        Zone = "TopLeft",
                        PixelBounds = new PixelRect { X = 8, Y = 6, Width = 180, Height = 16 + i * 4 },
                        NormalizedBounds = new NormalizedRect { X = 0.025, Y = 0.03, Width = 0.56, Height = (16 + i * 4) / 180.0 }
                    },
                    new OcrLineInfo
                    {
                        Text = $"Body telemetry value {seq}",
                        Zone = "LeftRail",
                        PixelBounds = new PixelRect { X = 8, Y = 40, Width = 150, Height = lineHeightsPerShot[i] },
                        NormalizedBounds = new NormalizedRect { X = 0.025, Y = 0.22, Width = 0.46, Height = lineHeightsPerShot[i] / 180.0 }
                    },
                    new OcrLineInfo
                    {
                        Text = $"Extra sub-label {seq}",
                        Zone = "RightRail",
                        PixelBounds = new PixelRect { X = 200, Y = 60, Width = 100, Height = 9 + i * 6 },
                        NormalizedBounds = new NormalizedRect { X = 0.62, Y = 0.33, Width = 0.31, Height = (9 + i * 6) / 180.0 }
                    }
                ]
            };

            byte[] png = CreateTwoToneUiPng(320, 180, surfaces[i], warnings[i], vision, hasModals[i]);
            store.SaveShot(new SessionShotEntry
            {
                Sequence = seq,
                FileName = file,
                InferredTitle = $"Screen {seq}",
                ActiveScreen = $"screen-{seq}",
                OpenModals = hasModals[i] ? ["trade"] : [],
                Width = 320,
                Height = 180
            }, png);
        }

        var report = StyleDnaAnalyzer.AnalyzeSession(store.Manifest.SessionName, store.OutputDirectory, store.Manifest.Shots);

        Assert.That(report.TotalShots, Is.EqualTo(5));
        Assert.That(report.DriftingFamilyCount, Is.GreaterThanOrEqualTo(1), "Distinct surface/warning shades across shots should flag palette drift.");
        Assert.That(report.PaletteFamilies.Any(f => f.HasDrift), Is.True);
        Assert.That(report.Findings.Any(f => f.Category == "PaletteDrift"), Is.True);

        Assert.That(report.Typography.TotalOcrLines, Is.EqualTo(15));
        Assert.That(report.Typography.ClusteredStepCount, Is.GreaterThanOrEqualTo(6));
        Assert.That(report.Typography.HasHeaderSizeDrift, Is.True);
        Assert.That(report.Typography.RecommendedRamp, Has.Count.EqualTo(5));

        Assert.That(report.Chrome.GameplayScreenCount, Is.EqualTo(4));
        Assert.That(report.Chrome.ModalScreenCount, Is.EqualTo(1));
        Assert.That(report.Chrome.GameplayOverBudgetCount, Is.EqualTo(2), "0.52 and 0.61 gameplay shots exceed 45% budget.");
        Assert.That(report.Chrome.RankedScreens[0].UiCoverageRatio, Is.EqualTo(0.72));
        Assert.That(report.Findings.Any(f => f.Category == "ChromeBudget"), Is.True);
        Assert.That(report.OverallScore, Is.LessThan(90));
    }

    [Test]
    public void StyleDnaAnalyzer_EmitsValidDesignTokens_Css_UnityStub_SwatchPng_AndPackBundle()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "clean_session"), "Clean Theme");

        var vision = new VisionChunk
        {
            ImageWidth = 320,
            ImageHeight = 180,
            OcrAvailable = true,
            UiCoverageRatio = 0.25,
            OcrLines =
            [
                new OcrLineInfo { Text = "PORT WATCH ARRIVALS", Zone = "TopLeft", PixelBounds = new PixelRect { X = 10, Y = 6, Width = 180, Height = 22 }, NormalizedBounds = new NormalizedRect { X = 0.03, Y = 0.03, Width = 0.56, Height = 0.12 } },
                new OcrLineInfo { Text = "Credits: 1,200 cr", Zone = "LeftRail", PixelBounds = new PixelRect { X = 10, Y = 42, Width = 120, Height = 14 }, NormalizedBounds = new NormalizedRect { X = 0.03, Y = 0.23, Width = 0.37, Height = 0.08 } }
            ]
        };

        byte[] png = CreateTwoToneUiPng(320, 180, Color.FromArgb(18, 26, 40), Color.FromArgb(78, 168, 255), vision, hasModal: false);
        store.SaveShot(new SessionShotEntry
        {
            Sequence = 1,
            FileName = "001_port-watch.png",
            InferredTitle = "Port Watch Arrivals",
            ActiveScreen = "station-walk",
            Width = 320,
            Height = 180
        }, png);

        var report = StyleDnaAnalyzer.AnalyzeSession(store.Manifest.SessionName, store.OutputDirectory, store.Manifest.Shots);
        Assert.That(report.OverallScore, Is.GreaterThanOrEqualTo(85));

        string tokensJson = StyleDnaAnalyzer.BuildDesignTokensJson(report);
        using (var doc = JsonDocument.Parse(tokensJson))
        {
            Assert.That(doc.RootElement.TryGetProperty("color", out var colEl), Is.True);
            Assert.That(colEl.EnumerateObject().Count(), Is.GreaterThanOrEqualTo(1));
            Assert.That(doc.RootElement.GetProperty("typography").GetProperty("scale").TryGetProperty("body", out _), Is.True);
        }

        string css = StyleDnaAnalyzer.BuildCssVariables(report);
        Assert.That(css, Does.Contain(":root {"));
        Assert.That(css, Does.Contain("--ts-font-body:"));

        string unityCs = StyleDnaAnalyzer.BuildUnityThemeStub(report);
        Assert.That(unityCs, Does.Contain("class TacSimDesignTokens"));
        Assert.That(unityCs, Does.Contain("new Color32("));

        using (var card = StyleDnaAnalyzer.RenderSwatchCardPng(report))
        {
            Assert.That(card.Width, Is.EqualTo(1400));
            Assert.That(card.Height, Is.GreaterThanOrEqualTo(520));
        }

        // Verify DesignPackExporter writes all 5 Style DNA artifacts and brief section
        string packOut = Path.Combine(_tempDir, "pack_out");
        var packRes = DesignPackExporter.ExportDesignPack(store, packOut, new DesignPackOptions(
            IncludeRawPngs: false, IncludeAnnotatedPngs: false, IncludePanelSchemas: false, IncludeQaAudit: false, IncludeStyleDna: true));
        Assert.That(File.Exists(Path.Combine(packRes.OutputPath, "design-tokens.json")), Is.True);
        Assert.That(File.Exists(Path.Combine(packRes.OutputPath, "design-tokens.css")), Is.True);
        Assert.That(File.Exists(Path.Combine(packRes.OutputPath, "TacSimDesignTokens.cs")), Is.True);
        Assert.That(File.Exists(Path.Combine(packRes.OutputPath, "style-dna-swatch-card.png")), Is.True);
        Assert.That(File.ReadAllText(Path.Combine(packRes.OutputPath, "DESIGN_BRIEF.md")), Does.Contain("## Style DNA & Visual Consistency"));
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void StyleDnaDialog_HeaderHasCompactSingleRowHeightWithoutGap()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "dlg_session"), "Dialog Test");
        using var dlg = new StyleDnaDialog(store);
        dlg.CreateControl();
        dlg.ClientSize = new Size(DarkTheme.S(dlg, 1260), DarkTheme.S(dlg, 820));
        dlg.PerformLayout();

        var header = dlg.Controls.OfType<DarkTheme.AutoHeightPanel>().Single();
        Assert.That(header.Height, Is.InRange(DarkTheme.S(dlg, 40), DarkTheme.S(dlg, 80)),
            $"StyleDnaDialog header should stay a compact single bar, got {header.Height}px.");
    }

    private static byte[] CreateTwoToneUiPng(int w, int h, Color panelBg, Color accent, VisionChunk vision, bool hasModal)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(panelBg);
            using var accentBrush = new SolidBrush(accent);
            g.FillRectangle(accentBrush, 10, 10, w / 2, h / 3);
            using var textBrush = new SolidBrush(Color.FromArgb(232, 239, 250));
            g.FillRectangle(textBrush, 10, h - 30, w / 3, 14);
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);

        var hud = new HudChunk
        {
            LocationText = "Station",
            Modals = hasModal ? [new ModalSnapshot { Id = "trade", DisplayName = "Trade", IsOpen = true }] : []
        };
        return PngMetadataCodec.InjectItxtChunks(ms.ToArray(),
        [
            new PngTextChunk(PngChunkKeywords.Hud, JsonSerializer.Serialize(hud, TacSimJsonOptions.Compact), Compressed: true),
            new PngTextChunk(PngChunkKeywords.Vision, JsonSerializer.Serialize(vision, TacSimJsonOptions.Compact), Compressed: true)
        ]);
    }
}
