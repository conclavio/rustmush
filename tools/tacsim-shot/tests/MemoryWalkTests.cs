using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSimShot.App;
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

    [TestCase(1, "_treasuryDeskPanel", "TreasuryDesk,LotInspector,PostBid")]
    [TestCase(1, null, "TreasuryDesk,LotInspector,PostBid")]
    [TestCase(1, "_lotInspectorPanel", "LotInspector,TreasuryDesk,PostBid")]
    [TestCase(3, "_treasuryDeskPanel", "Operations")]
    [TestCase(0, "_treasuryDeskPanel", "")]
    [TestCase(5, "_treasuryDeskPanel", "")]
    [TestCase(5, "_treasuryDeskPanel", "Debts", true)]
    [TestCase(1, "_treasuryDeskPanel", "Lots", true)]
    public void TheDesksOfTheOpenTab_AreReadWithTheFrontOneFirst(int tab, string? front, string open, bool offered = false)
    {
        var econ = new TacSimEconomyPanels();
        foreach (var panel in new[] { econ._lotInspectorPanel, econ._treasuryDeskPanel, econ._postBidPanel })
            panel.activeSelf = true;
        econ._frontDesk = front == null ? econ._vaultsPanel : (GameObject)typeof(TacSimEconomyPanels).GetField(front)!.GetValue(econ)!;
        var hud = new TacSimHudController { _tradePanel = new GameObject { activeSelf = true }, ActiveTradeTab = tab, EconomyPanels = econ, Works = new TacSimWorksTab { OpenSection = "Operations" },
            Money = new TacSimDeskTab { OpenSection = "Debts", IsOffered = offered }, Prices = new TacSimDeskTab { OpenSection = "Lots", IsOffered = offered } };
        var trade = Modal(Read(new FakeMonoHeap(), hud), "trade_terminal");
        string subs = trade.Extra == null ? "" : string.Join(",", (List<string>)trade.Extra["openSubPanels"]!);
        Assert.That(subs, Is.EqualTo(open));
    }

    /// <summary>The ids are those that the client gives them in its own export.</summary>
    [TestCase("question", "question")]
    [TestCase("coop_desk", "coop-desk")]
    public void ThePanelsWithoutAnOldField_AreWindowsToo(string id, string slug)
    {
        var panel = new TacSimSidePanel { WordsText = new UnityEngine.UI.Text { m_Text = "The words of the page" } };
        var hud = new TacSimHudController { QuestionPanel = id == "question" ? panel : null, CoopPanel = id == "question" ? null : panel };
        Assert.That(Modal(Read(new FakeMonoHeap(), hud), id).IsOpen, Is.False, "it has no page while it is closed");
        panel.Page = new TacSimPanelPage { Head = new TacSimPanelHead { Title = "A title", Line = "1 of 2" } };
        var read = Read(new FakeMonoHeap(), hud).Hud!;
        var window = read.Modals.Single(m => m.IsOpen);
        Assert.That((window.Id, window.Title, window.Subtitle, window.BodyPreview), Is.EqualTo((id, "A title", "1 of 2", "The words of the page")));
        Assert.That(ScreenshotNamer.Infer(1, read, null).OpenModals, Is.EqualTo(new[] { id }));
        Assert.That(ScreenshotNamer.Infer(1, read, null).ToString(), Does.Contain(slug));
    }

    [TestCase("room.c07_exchange", null, 0, "room.c07_exchange", "Station Walk")]
    [TestCase("", "bridge", 1, "bridge", "Ship Deck")]
    [TestCase("", "bridge", 2, "bridge", "Space Helm")]
    [TestCase(null, null, 4, null, "Ground Combat")]
    public void TheRoomComesFromTheLastViewOfIt_AndTheStageFromTheHud(string? entry, string? compartment, int stage, string? expected, string label)
    {
        var hud = new TacSimHudController
        {
            Stage = stage,
            OpsDirectory = new TacSimOpsDirectory
            {
                _lastRoomView = new MushRoomView
                {
                    Atlas = new AtlasRoomAmbient { Entry = entry },
                    TacSim = new TacSimRoomAmbient { RoomTemplateId = compartment }
                }
            }
        };
        var read = Read(new FakeMonoHeap(), hud).Hud!;
        Assert.That((read.RoomId, read.StageLabel), Is.EqualTo((expected, label)));
    }

    [Test]
    public void TheConnectionThePeopleAndTheLog_AreReadWhereTheClientHasThem()
    {
        var log = new TacSimCommsLog();
        for (int i = 0; i < 30; i++) log._lines.Add((new TacSimLogLine { Source = LogSource.Room, Topic = "Bridge" }, $"line {i}"));
        log._lines.Add((new TacSimLogLine { Source = LogSource.System, Topic = "page", Markup = "not this" }, "<b>You</b> paged Ada."));
        log._lines.Add((new TacSimLogLine { Source = LogSource.Cockpit }, "Engine on"));
        var hud = new TacSimHudController
        {
            PanelBar = new TacSimPanelBar { _state = new UnityEngine.UI.Text { m_Text = "Online" } },
            CommsLog = log,
            OpsDirectory = new TacSimOpsDirectory
            {
                _lastRoomView = new MushRoomView
                {
                    Contents = [new MushObjRef { Id = "#1", Name = "Ada" }, new MushObjRef { Id = "#2", Name = "Dov Akintola" }, new MushObjRef { Id = "#3", Name = "Ma" }, new MushObjRef { Id = "#4", Name = "a crate" }],
                    PlayerIds = ["#1"], NpcIds = ["#2", "#3"], DormantNpcIds = ["#3"]
                }
            }
        };
        var read = Read(new FakeMonoHeap(), hud).Hud!;
        Assert.That(read.NetBadgeText, Is.EqualTo("Online"));
        Assert.That(read.RoomNpcNames, Is.EqualTo(new[] { "Dov Akintola" }));
        Assert.That(read.RoomAllActorNames, Is.EqualTo(new[] { "Ada", "Dov Akintola", "Ma" }));
        Assert.That(read.RecentChatLog, Has.Count.EqualTo(25));
        Assert.That(read.RecentChatLog.TakeLast(3).Select(row => $"{row.Tab}: {row.Line}"), Is.EqualTo(new[] { "Local: line 29", "Comms: You paged Ada.", "Combat: Engine on" }));
    }

    [Test]
    public void ANameThatTheClientDoesNotHave_IsAWarning()
    {
        var result = Read(new FakeMonoHeap(), new TacSimHudController());
        Assert.That(result.Warnings, Has.Some.Contains("TacSimHudController._modalPanel"));
        Assert.That(result.Warnings, Has.None.Contains("<DisplayOptions>"));
    }

    private const string Unread = "\"<unread: JsonNode>\"";

    [TestCase(null, """{"b":true,"i":7,"u":18446744073709551615,"f":1.5,"s":"a","l":[1],"n":null}""")]
    [TestCase("<Kind>k__BackingField", Unread)]
    [TestCase("_boolVal", $$"""{"b":{{Unread}},"i":7,"u":18446744073709551615,"f":1.5,"s":"a","l":[1],"n":null}""")]
    [TestCase("_intVal", $$"""{"b":true,"i":{{Unread}},"u":18446744073709551615,"f":1.5,"s":"a","l":[{{Unread}}],"n":null}""")]
    [TestCase("_hasUlongVal", $$"""{"b":true,"i":7,"u":{{Unread}},"f":1.5,"s":"a","l":[1],"n":null}""")]
    [TestCase("_ulongVal", $$"""{"b":true,"i":7,"u":{{Unread}},"f":1.5,"s":"a","l":[1],"n":null}""")]
    [TestCase("_floatVal", $$"""{"b":true,"i":7,"u":18446744073709551615,"f":{{Unread}},"s":"a","l":[1],"n":null}""")]
    [TestCase("_strVal", $$"""{"b":true,"i":7,"u":18446744073709551615,"f":1.5,"s":{{Unread}},"l":[1],"n":null}""")]
    [TestCase("_arrVal", $$"""{"b":true,"i":7,"u":18446744073709551615,"f":1.5,"s":"a","l":{{Unread}},"n":null}""")]
    [TestCase("_objVal", Unread)]
    public void ARenamedFieldOfTheJson_IsAMarkAndAWarning(string? renamed, string expected)
    {
        var ws = new MushWsClient();
        ws._panelFeeds["x"] = JsonNode.Parse("""{"b":true,"i":7,"u":18446744073709551615,"f":1.5,"s":"a","l":[1],"n":null}""");
        var result = Read(new FakeMonoHeap { RenamedField = renamed }, ws: ws);
        Assert.That(result.Panels!.PanelFeeds["x"]!.ToJsonString(TacSimJsonOptions.Compact), Is.EqualTo(expected));
        Assert.That(result.Warnings.Where(w => w.Contains("JsonNode")),
            Is.EqualTo(renamed == null ? [] : new[] { $"This client has no JsonNode.{renamed}, so it was not read." }));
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

    [TestCase(1, false)]
    [TestCase(int.MaxValue, true)]
    public void StateThatChangesDuringTheRead_IsReadOnceMoreAndThenAWarning(int changes, bool warns)
    {
        var heap = new FakeMonoHeap();
        var ws = new MushWsClient { _lastSeq = 40 };
        heap.Put(ws);
        ulong seq = heap.AddressOf(ws, "_lastSeq"), feeds = heap.AddressOf(ws, "_panelFeeds");
        int walks = 0;
        heap.OnRead = addr =>
        {
            if (addr == feeds && ++walks <= changes) heap.U64(seq, 40 + (ulong)walks);
        };
        var result = Read(heap, ws: ws);
        Assert.That(walks, Is.EqualTo(2));
        Assert.That(result.Warnings.Where(w => w.Contains("changed")),
            Is.EqualTo(warns ? new[] { "The state changed while it was read (seq 41 to 42)." } : []));
        Assert.That(result.Warnings, Is.Unique);
    }

    [Test]
    public void AReadThatFails_IsAWarning()
    {
        var heap = new FakeMonoHeap();
        var ws = new MushWsClient();
        heap.Put(ws);
        Assert.That(Read(heap, ws: ws).Warnings, Has.None.Contains("failed"));
        heap.MakeUnreadable(heap.AddressOf(ws, "_panelFeeds"));
        Assert.That(Read(heap, ws: ws).Warnings, Has.Some.StartsWith("Reads of the game's memory that failed: 1."));
    }

    [Test]
    public void TheOverview_ShowsTheWarnings()
    {
        var meta = new MetaChunk { Diagnostics = new CaptureDiagnostics { Warnings = ["This client has no A._b, so it was not read."] } };
        Assert.That(MetadataInspectorControl.BuildOverviewText(new SessionShotEntry(), meta, null),
            Does.Contain("WARNINGS (1)").And.Contain("! This client has no A._b"));
        Assert.That(MetadataInspectorControl.BuildOverviewText(new SessionShotEntry(), new MetaChunk(), null), Does.Not.Contain("WARNINGS"));
    }

    private static PortFeedStore.Slot Slot(string feed, string section, PortSectionView view, int shown = 1, string queryParams = "{}") =>
        new() { Feed = feed, Section = section, View = view, Shown = shown, Params = JsonNode.Parse(queryParams) };

    [Test]
    public void ThePortFeeds_AreReadWithTheirStateAndOneHeaderForEachAnswer()
    {
        var frame = JsonNode.Parse("""{"now_utc":5,"port":{"venue":"ceres"},"balance_minor":900,"ship":{"tank_kg":7},"locker":null,"listings":[{"id":1}]}""");
        var ws = new MushWsClient();
        ws._panelFeeds["tacsim.quests"] = JsonNode.Parse("""{"active":[]}""");
        ws.PortFeeds._slots.AddRange(
        [
            Slot("port.jobs", "board", new PortSectionView { State = PortSectionState.Refused, Trouble = "Not here." }, shown: 0),
            Slot("port.trade", "ship", new PortSectionView { State = PortSectionState.Data, Data = frame["ship"], Frame = frame }),
            Slot("port.trade", "listings", new PortSectionView { State = PortSectionState.Data, Data = frame["listings"], Frame = frame, Old = true }, queryParams: """{"good":"metals"}"""),
            Slot("port.trade", "locker", new PortSectionView { State = PortSectionState.NotHere }),
            Slot("scenes", "", new PortSectionView { State = PortSectionState.Data, Data = frame, Frame = frame })
        ]);

        var result = Read(new FakeMonoHeap(), ws: ws);
        var panels = result.Panels!;
        Assert.That(panels.PortFeeds.Select(p => $"{p.Key} {p.State} {p.Shown}"), Is.EqualTo(new[]
        {
            "port.trade/ship Data 1", "port.trade/listings Data 1", "port.trade/locker NotHere 1", "scenes Data 1", "port.jobs/board Refused 0"
        }));
        Assert.That(panels.PortFeeds[0].Data!.ToJsonString(), Is.EqualTo("""{"tank_kg":7}"""));
        Assert.That(panels.PortFeeds[0].Params, Is.Null);
        Assert.That(panels.PortFeeds[1].Old, Is.True);
        Assert.That(panels.PortFeeds[1].Params!.ToJsonString(), Is.EqualTo("""{"good":"metals"}"""));
        Assert.That(panels.PortFeeds[1].Answer, Is.EqualTo(panels.PortFeeds[0].Answer));
        Assert.That(panels.PortFeeds[4].Trouble, Is.EqualTo("Not here."));
        Assert.That(panels.PortFeedAnswers, Has.Count.EqualTo(1));
        Assert.That(panels.PortFeedAnswers[panels.PortFeeds[0].Answer!]!.ToJsonString(),
            Is.EqualTo("""{"now_utc":5,"port":{"venue":"ceres"},"balance_minor":900}"""));
        Assert.That(panels.FeedKeys(), Is.EqualTo(new[] { "port.trade/listings", "port.trade/ship", "scenes", "tacsim.quests" }));
    }

    [Test]
    public void StateThatComesInNoPanelFrame_IsRead()
    {
        var ws = new MushWsClient
        {
            _activeAuth = new MushAuthSession { Token = "never-in-a-capture" }
        };
        ws.Offers._offers.Add(JsonNode.Parse("""{"id":"party:3"}"""));
        ws.Offers._dismissed.Add("party:2");
        var hud = new TacSimHudController
        {
            SocialModal = new TacSimSocialAndMailModal { _activeMailFolder = "sent", _selectedChannelName = "Public" },
            _activeServerRequest = new MushServerRequest { Prompt = "Leave?" },
            _planDraft = new TacSimPlanDraft { _send = _ => { }, Label = "Ore run", State = TacSimPlanDraft.Stage.Checked, Answer = new TacSimPlanAnswer { Good = true } }
        };
        hud.SocialModal._whoEntries.Add(new MushWhoEntry { Name = "Ada", IdleSeconds = 4 });
        hud._planDraft.Orders.Add(new TacSimDraftOrder { Text = "buy metals 20", Limit = "210" });
        hud._planDraft.Answer.Rows.Add(("1. Buy", "It fits.", false));
        var mind = new TacSimMindTerminal { LoadedMindName = "scout", LoadedDraft = JsonNode.Parse("""{"source":"fn"}"""), StatusBanner = "Ready." };
        mind._libraryNames.Add("scout");
        mind._lastDiagnostics.Add(new MindDiagnosticView { Message = "no such call", Line = 3 });
        mind._lastReports.Add(new MindPictureReportView { Picture = "p1", Intents = ["hold"] });

        var panels = Read(new FakeMonoHeap(), hud, ws, mind).Panels!;
        string Compact(System.Text.Json.Nodes.JsonNode? node) => node!.ToJsonString(TacSimJsonOptions.Compact);
        Assert.Multiple(() =>
        {
            Assert.That(Compact(panels.Offers), Is.EqualTo("""{"offers":[{"id":"party:3"}],"dismissed":["party:2"]}"""));
            Assert.That(Compact(panels.ServerRequest), Is.EqualTo("""{"prompt":"Leave?"}"""));
            Assert.That(Compact(panels.PlanDraft), Is.EqualTo(
                """{"label":"Ore run","orders":[{"text":"buy metals 20","limit":"210"}],"answer":{"good":true,"rows":[{"item1":"1. Buy","item2":"It fits.","item3":false}],"rev":null},"state":"Checked"}"""));
            Assert.That(Compact(panels.Social), Is.EqualTo("""{"who":[{"name":"Ada","idleSeconds":4}],"mailFolder":"sent","channel":"Public"}"""));
            Assert.That(Compact(panels.MindWorkshop), Is.EqualTo(
                """{"library":["scout"],"loadedMindName":"scout","loadedDraft":{"source":"fn"},"statusBanner":"Ready.","diagnostics":[{"message":"no such call","line":3}],"reports":[{"picture":"p1","intents":["hold"]}]}"""));
            Assert.That(System.Text.Json.JsonSerializer.Serialize(panels, TacSimJsonOptions.Compact), Does.Not.Contain("never-in-a-capture"));
        });
    }

    [Test]
    public void TheInspector_ListsThePortFeedsAndTakesAnOldCapture()
    {
        var panels = new PanelsChunk
        {
            PortFeeds =
            [
                new PortFeedSnapshot { Feed = "port.trade", Section = "ship", Shown = 1, State = "Data", Old = true, Data = 1 },
                new PortFeedSnapshot { Feed = "scenes", State = "Loading", Params = System.Text.Json.Nodes.JsonNode.Parse("""{"id":3}""") }
            ]
        };
        string json = System.Text.Json.JsonSerializer.Serialize(panels, TacSimJsonOptions.Compact);
        Assert.That(MetadataInspectorControl.PortFeedRows(System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject()).Select(r => r.Label),
            Is.EqualTo(new[] { "port.trade/ship (Data, old, shown)", """scenes {"id":3} (Loading)""" }));
        Assert.That(MetadataInspectorControl.PortFeedRows([]), Is.Empty);
    }

    [Test]
    public void TooManySections_AreCutWithAWarningAndTheShownOnesStay()
    {
        var ws = new MushWsClient();
        var view = new PortSectionView { State = PortSectionState.NotHere };
        for (int i = 0; i < TacSimStateExtractor.MaxPortFeedSlots; i++) ws.PortFeeds._slots.Add(Slot("port.trade", $"s{i}", view, shown: 0));
        ws.PortFeeds._slots.Add(Slot("port.trade", "ship", view));
        var result = Read(new FakeMonoHeap(), ws: ws);
        Assert.That(result.Panels!.PortFeeds, Has.Count.EqualTo(TacSimStateExtractor.MaxPortFeedSlots));
        Assert.That(result.Panels.PortFeeds[0].Section, Is.EqualTo("ship"));
        Assert.That(result.Warnings, Has.Some.EqualTo("Only 256 of 257 sections of the port feeds were read."));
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
