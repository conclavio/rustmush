using NUnit.Framework;
using TacSim.UI;
using TacSimShot.Memory;
using TacSimShot.Models;
using TacSimShot.Naming;
using UnityEngine;

namespace TacSimShot.Tests;

/// <summary>Walks a made-up client in the memory of a <see cref="FakeMonoHeap"/>.</summary>
[TestFixture]
public sealed class MemoryWalkTests
{
    private static MemoryExtractionResult Read(FakeMonoHeap heap, TacSimHudController? hud = null, object? ws = null, object? mind = null)
    {
        var result = new MemoryExtractionResult { Attached = true };
        TacSimStateExtractor.ReadState(heap.Reader(), heap.Put(hud), heap.Put(ws), heap.Put(mind), 0, result);
        return result;
    }

    private static ModalSnapshot Modal(MemoryExtractionResult result, string id) => result.Hud!.Modals.Single(m => m.Id == id);

    [Test]
    public void Options_AreReadWithTheirTabAndTheStaticDensity()
    {
        var hud = new TacSimHudController
        {
            DisplayOptions = new TacSimDisplayOptions { ActiveTab = 1, _selectedMode = 2, _modalOverlay = new GameObject { activeSelf = true } }
        };
        var options = Modal(Read(new FakeMonoHeap(), hud), "display_options");
        Assert.That(options.IsOpen, Is.True);
        Assert.That(options.ActiveTab, Is.EqualTo("Audio"));
        Assert.That(options.Extra!["displayMode"], Is.EqualTo("ExclusiveFullscreen"));
        Assert.That(options.Extra["hudDensity"], Is.EqualTo("Cinematic"));
    }

    [Test]
    public void ANameThatTheClientDoesNotHave_IsAWarning()
    {
        var result = Read(new FakeMonoHeap(), new TacSimHudController());
        Assert.That(result.Warnings, Has.Some.Contains("TacSimHudController._tradePanel"));
        Assert.That(result.Warnings, Has.None.Contains("<DisplayOptions>"));
    }

    [Test]
    public void AStaticField_IsNoFieldOfTheObject()
    {
        var heap = new FakeMonoHeap();
        var reader = heap.Reader();
        ulong options = heap.Put(new TacSimDisplayOptions());
        const string density = "<CurrentHudDensity>k__BackingField";
        Assert.That(reader.ReadInt32Field(options, density), Is.Null);
        Assert.That(reader.MissingFields, Is.EqualTo(new[] { $"TacSimDisplayOptions.{density}" }));
        Assert.That(reader.ReadStaticInt32Field(options, density), Is.EqualTo(2));
    }

    [TestCase("display_options", "options", "Options")]
    [TestCase("trade_terminal", "trade", "Trade Terminal")]
    [TestCase("quest_journal", "journal", "Quest Journal")]
    public void ATabThatWasNotRead_IsNotInTheName(string modal, string slug, string title)
    {
        var hud = new HudChunk { LocationText = "Docks", Modals = [new ModalSnapshot { Id = modal, IsOpen = true }] };
        var name = ScreenshotNamer.Infer(1, hud, null);
        Assert.That(name.FileName, Is.EqualTo($"001_docks_{slug}.png"));
        Assert.That(name.HumanTitle, Is.EqualTo($"Docks — {title}"));
    }
}
