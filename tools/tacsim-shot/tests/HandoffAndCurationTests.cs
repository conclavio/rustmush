using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Text.Json;
using NUnit.Framework;
using TacSimShot.Export;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class HandoffAndCurationTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_handoff_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    public void UpdateShotsTriageAndTags_PersistsToManifestAndPngMetaChunk()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "s1"), "Triage Test");
        SeedShot(store, 1, "first", """{"panelFeeds":{"port.trade":{"credits":100}}}""");
        SeedShot(store, 2, "second", """{"panelFeeds":{"port.trade":{"credits":200}}}""");

        int count = store.UpdateShotsTriageAndTags([1, 2], "NeedsRedesign", setTriageStatus: true, addTag: "hud-pass");
        Assert.That(count, Is.EqualTo(2));

        var reopened = new SessionStore(store.OutputDirectory);
        Assert.That(reopened.Manifest.Shots[0].TriageStatus, Is.EqualTo("NeedsRedesign"));
        Assert.That(reopened.Manifest.Shots[0].Tags, Does.Contain("hud-pass"));

        var chunks = PngMetadataCodec.ReadTextChunksFromFile(Path.Combine(store.OutputDirectory, reopened.Manifest.Shots[0].FileName));
        var meta = JsonSerializer.Deserialize<MetaChunk>(chunks[PngChunkKeywords.Meta].Text, TacSimJsonOptions.Pretty)!;
        Assert.That(meta.TriageStatus, Is.EqualTo("NeedsRedesign"));
    }

    [Test]
    public void ReorderShots_RenamesFilesCollisionSafelyAndUpdatesEmbeddedSequence()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "reorder"), "Reorder");
        SeedShot(store, 1, "alpha", """{"panelFeeds":{"a":{"v":1}}}""");
        SeedShot(store, 2, "beta", """{"panelFeeds":{"b":{"v":2}}}""");
        SeedShot(store, 3, "gamma", """{"panelFeeds":{"c":{"v":3}}}""");

        Assert.That(store.ReorderShots([3, 1, 2]), Is.True);

        var reloaded = new SessionStore(store.OutputDirectory);
        Assert.That(reloaded.Manifest.Shots.Select(s => s.FileName).ToArray(),
            Is.EqualTo(new[] { "001_gamma.png", "002_alpha.png", "003_beta.png" }));
        Assert.That(reloaded.Manifest.Shots.Select(s => s.Sequence).ToArray(),
            Is.EqualTo(new[] { 1, 2, 3 }));

        var chunks = PngMetadataCodec.ReadTextChunksFromFile(Path.Combine(store.OutputDirectory, "001_gamma.png"));
        var meta = JsonSerializer.Deserialize<MetaChunk>(chunks[PngChunkKeywords.Meta].Text, TacSimJsonOptions.Pretty)!;
        Assert.That(meta.Sequence, Is.EqualTo(1));
        Assert.That(meta.FileName, Is.EqualTo("001_gamma.png"));
    }

    [Test]
    public void CopyOrMoveShotsToSession_TransfersShotsAndUpdatesTargetSequence()
    {
        var src = new SessionStore(Path.Combine(_tempDir, "src"), "Source");
        var dst = new SessionStore(Path.Combine(_tempDir, "dst"), "Destination");
        SeedShot(src, 1, "keep", """{"panelFeeds":{"x":{"v":1}}}""");
        SeedShot(src, 2, "move-me", """{"panelFeeds":{"y":{"v":2}}}""");

        int moved = src.CopyOrMoveShotsToSession([2], dst, move: true);
        Assert.That(moved, Is.EqualTo(1));
        Assert.That(new SessionStore(src.OutputDirectory).Manifest.Shots, Has.Count.EqualTo(1));

        var dstCheck = new SessionStore(dst.OutputDirectory);
        Assert.That(dstCheck.Manifest.Shots, Has.Count.EqualTo(1));
        Assert.That(dstCheck.Manifest.Shots[0].FileName, Is.EqualTo("001_move-me.png"));
        Assert.That(File.Exists(Path.Combine(dst.OutputDirectory, "001_move-me.png")), Is.True);
    }

    [Test]
    public void DesignPackExporter_ExportsZipWithBriefDeduplicatedSchemasAndBakedAnnotations()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "pack_src"), "Tutorial Redesign", "Fix 80s Tcl/Tk chrome");
        SeedShot(store, 1, "trade-a", """{"panelFeeds":{"port.trade":{"credits":100,"hull":"Ceres"}},"portFeeds":[{"feed":"port.fleet","section":"hulls","shown":1,"state":"Data","data":{"count":3}}]}""", activeScreen: "trade-exchange");
        SeedShot(store, 2, "trade-b", """{"panelFeeds":{"port.trade":{"credits":250,"hull":"Vesta","taxRate":0.05}}}""", activeScreen: "trade-bids");

        string png1 = Path.Combine(store.OutputDirectory, "001_trade-a.png");
        store.SaveCanvasAnnotations(png1, new AnnotationsChunk
        {
            Items = [new CanvasAnnotation { Kind = AnnotationKind.Pin, Number = 1, Severity = AnnotationSeverity.Clutter, Label = "Trim header", Note = "Merge 3 bars into 1", X = 0.5, Y = 0.5 }]
        });

        string zipPath = Path.Combine(_tempDir, "handoff.zip");
        var res = DesignPackExporter.ExportDesignPack(store, zipPath, new DesignPackOptions(ExportAsZip: true));

        Assert.That(File.Exists(zipPath), Is.True);
        Assert.That(res.ExportedShots, Is.EqualTo(2));
        Assert.That(res.AnnotatedCopiesWritten, Is.EqualTo(1));
        Assert.That(res.UniqueFeedSchemas, Is.GreaterThanOrEqualTo(2)); // port.trade + port.fleet/hulls

        using var zip = ZipFile.OpenRead(zipPath);
        var entryNames = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToHashSet();
        Assert.That(entryNames, Does.Contain("DESIGN_BRIEF.md"));
        Assert.That(entryNames, Does.Contain("panel-schemas.json"));
        Assert.That(entryNames, Does.Contain("audit-report.json"));
        Assert.That(entryNames, Does.Contain("images/001_trade-a.png"));
        Assert.That(entryNames, Does.Contain("annotated/001_trade-a.png"));

        using var reader = new StreamReader(zip.GetEntry("DESIGN_BRIEF.md")!.Open());
        string brief = reader.ReadToEnd();
        Assert.That(brief, Does.Contain("Tutorial Redesign"));
        Assert.That(brief, Does.Contain("Trim header"));
        Assert.That(brief, Does.Contain("port.trade"));
        Assert.That(brief, Does.Contain("taxRate"));

        string gh = DesignPackExporter.FormatGitHubIssueMarkdown(store.Manifest.Shots[0], png1);
        Assert.That(gh, Does.Contain("trade-exchange"));
        Assert.That(gh, Does.Contain("Trim header"));
    }

    private static void SeedShot(SessionStore store, int seq, string slug, string panelsJson, string? activeScreen = null)
    {
        string fileName = $"{seq:D3}_{slug}.png";
        string path = Path.Combine(store.OutputDirectory, fileName);
        using var bmp = new Bitmap(80, 60, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.FromArgb(18, 26, 40));
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);

        var meta = new MetaChunk
        {
            Sequence = seq,
            FileName = fileName,
            InferredTitle = slug,
            ActiveScreen = activeScreen,
            Location = "Port Watch",
            Window = new WindowCaptureInfo { Width = 80, Height = 60 }
        };
        byte[] withChunks = PngMetadataCodec.InjectItxtChunks(ms.ToArray(), new[]
        {
            new PngTextChunk(PngChunkKeywords.Schema, """{"version":1,"chunks":["tacsim.schema","tacsim.meta","tacsim.panels"]}""", false),
            new PngTextChunk(PngChunkKeywords.Meta, JsonSerializer.Serialize(meta, TacSimJsonOptions.Pretty), false),
            new PngTextChunk(PngChunkKeywords.Panels, panelsJson, true)
        });
        File.WriteAllBytes(path, withChunks);
        store.RebuildIndex();
    }
}
