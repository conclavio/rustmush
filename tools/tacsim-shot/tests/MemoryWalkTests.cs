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

    private sealed class Lot
    {
        public string Good = "";
        public long? CostMinor;
        public ulong? NextId { get; init; }
        public bool? IsHeld;
        public string? Note { get; init; }
        public List<(int Slot, string State)>? Rigs;
        public (int Id, string? Trouble) Last;
    }

    private sealed class Tree
    {
        public Tree? Up;
        public Lot? First;
        public Lot? Second;
        public List<Tree>? Children;
        public List<string>? Words;
        public int[]? Numbers;
        public Dictionary<string, int>? ByName;
        public HashSet<string>? Names;
    }

    private static string Json(object value, int maxDepth = 5)
    {
        var heap = new FakeMonoHeap();
        return heap.Reader().SerializeManagedObject(heap.Put(value), maxDepth)!.ToJsonString(TacSimJsonOptions.Compact);
    }

    [Test]
    public void NullablesAndTuples_AreRead()
    {
        string json = Json(new Lot { Good = "metals", CostMinor = 21000, IsHeld = false, Rigs = [(1, "bay"), (2, "out")], Last = (7, "no") });
        Assert.That(json, Is.EqualTo(
            """{"good":"metals","costMinor":21000,"nextId":null,"isHeld":false,"rigs":[{"item1":1,"item2":"bay"},{"item1":2,"item2":"out"}],"last":{"item1":7,"item2":"no"}}"""));
    }

    [Test]
    public void AnObjectInTwoFields_IsWrittenTwiceAndOnlyACycleStops()
    {
        var lot = new Lot { Good = "water" };
        var tree = new Tree { First = lot, Second = lot, Children = [new Tree()] };
        tree.Children[0].Up = tree;
        string json = Json(tree);
        string water = """{"good":"water","costMinor":null,"nextId":null,"isHeld":null,"last":{"item1":0}}""";
        Assert.That(json, Is.EqualTo($$"""{"first":{{water}},"second":{{water}},"children":[{"up":"<cycle>"}]}"""));
    }

    [Test]
    public void TheEndOfTheDepth_IsMarked()
    {
        var tree = new Tree { Words = ["a"], Children = [new Tree { Children = [new Tree()] }] };
        Assert.That(Json(tree, 2), Is.EqualTo("""{"children":[{"children":"<depth>"}],"words":["a"]}"""));
        Assert.That(Json(tree, 1), Is.EqualTo("""{"children":["<depth>"],"words":["a"]}"""));
    }

    [Test]
    public void ACutList_SaysHowManyAreLeft()
    {
        var names = Enumerable.Range(0, 300).Select(i => $"n{i}").ToList();
        var json = System.Text.Json.Nodes.JsonNode.Parse(Json(new Tree
        {
            Words = names,
            Numbers = Enumerable.Range(0, 257).ToArray(),
            ByName = names.ToDictionary(n => n, _ => 1),
            Names = [.. names]
        }))!;
        Assert.That(json["words"]!.AsArray(), Has.Count.EqualTo(257));
        Assert.That((string?)json["words"]![256], Is.EqualTo("<+44 more>"));
        Assert.That((string?)json["numbers"]![256], Is.EqualTo("<+1 more>"));
        Assert.That((string?)json["byName"]!["<more>"], Is.EqualTo("<+172 more>"));
        Assert.That((string?)json["names"]![256], Is.EqualTo("<+44 more>"));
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
