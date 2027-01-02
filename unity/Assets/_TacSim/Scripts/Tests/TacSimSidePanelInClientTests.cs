using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>A side panel in the whole client: the world beside it, the other windows, the keys, the room and the feeds.</summary>
    [TestFixture]
    internal sealed class TacSimSidePanelInClientTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Social = "SocialMailCommsModal", Trade = "TradeAndSailingTerminal";
        private static readonly Vector2 Board = new Vector2(1600f, 900f);

        private static void With(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            Frame(stage);
            check(stage);
        }

        /// <summary>What the client does at the end of each frame, on a screen of this size.</summary>
        private static void Frame(ScreenStage stage, Vector2? screen = null)
        {
            ((RectTransform)stage.Hud.Room.Named(Trade).parent).sizeDelta = screen ?? Board;
            stage.Minds.SyncPresentationLayer();
            typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
        }

        private static TacSimPanelPage Page(string person = null, bool endsWithRoom = false) => new TacSimPanelPage
        {
            Key = "a", PersonId = person, EndsWithRoom = endsWithRoom, Head = new TacSimPanelHead { Title = "A sample" }, Field = new TacSimKitFieldLook { Hint = "Ask something" },
        };

        private static TacSimSidePanel Open(ScreenStage stage, Func<TacSimPanelPage> page = null)
        {
            stage.Hud.QuestionPanel.Show(page ?? (() => Page()));
            Frame(stage);
            return stage.Hud.QuestionPanel;
        }

        private static RectTransform Part(ScreenStage stage, string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).First(one => one.name == name);
        private static bool IsSeen(ScreenStage stage, string name)
        {
            var part = Part(stage, name);
            var group = part.GetComponent<CanvasGroup>();
            return part.gameObject.activeInHierarchy && (group == null || group.alpha > 0f);
        }

        // ---- Its place ----------------------------------------------------------------------------------------

        [TestCase("main-log", 1600f, 900f, 124f)]
        [TestCase("main-log", 2133f, 900f, 124f)]
        [TestCase("main-log", 1920f, 1080f, 124f)]
        [TestCase("space-bridge", 1600f, 900f, 78f)]
        [TestCase("space-bridge", 2133f, 900f, 78f)]
        public void ItStandsAtTheRightEdge_AndTheRoomOfTheWindowsLeavesItThere(string id, float width, float height, float top) => With(id, stage =>
        {
            var screen = new Vector2(width, height);
            Frame(stage, screen);
            var panel = Open(stage);
            Frame(stage, screen);
            var place = stage.Hud.Room.Place(panel.Root, screen);
            Assert.AreEqual((width - 544f, width - 24f), (place.xMin, place.xMax));
            Assert.AreEqual((20f, height - top), (place.yMin, place.yMax));
            Assert.AreEqual(height - top - 20f, panel.Height);
            Assert.IsTrue(stage.Hud.Room.Covered(screen).Contains(new Rect(place.x - width / 2f, place.y - height / 2f, place.width, place.height)), "no name of a person shows through it");
        });

        [Test]
        public void OnFootTheWorldGoesOnBesideIt() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            Assert.IsTrue(IsSeen(stage, TacSimPanelBar.StatusStrip));
            Open(stage);
            Assert.AreEqual((true, false), (hud.IsModalOpen, hud.HoldsControls));
            Assert.IsTrue(IsSeen(stage, TacSimPanelBar.StatusStrip), "the figures of the ship");
            Assert.IsFalse(Part(stage, TacSimWindowRoom.Shield).gameObject.activeSelf, "the mouse is for the world");
            Assert.IsFalse(IsSeen(stage, "PinnedObjectiveTracker"), "the tracker has its place");
            Assert.IsFalse(hud.PanelBar.IsKeyLive(KeyCode.Escape), "Esc closes the panel first");
            Assert.AreEqual((520f, 750f), (hud.SideWidth, TacSimFrameLayout.MiddleOf(1600f, hud.SideWidth)));
            var bar = Part(stage, "QuickActionBar");
            Assert.AreEqual(750f, (bar.offsetMin.x + bar.offsetMax.x) / 2f, 1f);

            hud.SocialModal.SetOpen(true);
            Frame(stage);
            Assert.IsTrue(hud.HoldsControls);
            Assert.IsTrue(Part(stage, TacSimWindowRoom.Shield).gameObject.activeSelf);
            Assert.IsFalse(IsSeen(stage, TacSimPanelBar.StatusStrip));
            hud.SocialModal.SetOpen(false);
            hud.QuestionPanel.Close();
            Frame(stage);
            Assert.AreEqual((false, 320f), (hud.IsModalOpen, hud.SideWidth));
            Assert.IsTrue(IsSeen(stage, "PinnedObjectiveTracker"));
            Assert.AreEqual(850f, (bar.offsetMin.x + bar.offsetMax.x) / 2f, 1f);
        });

        [Test]
        public void AtTheHelmItHoldsTheKeys() => With("space-bridge", stage =>
        {
            Open(stage);
            Assert.IsTrue(stage.Hud.HoldsControls);
            Assert.IsTrue(Part(stage, TacSimWindowRoom.Shield).gameObject.activeSelf);
            Assert.AreEqual(320f, stage.Hud.SideWidth);
        });

        [Test]
        public void ThePromptStays_ButNotForWhatIsOpenAlready() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            var who = stage.Game.StationWorld.GetActiveRoomTargetables().First(one => one.kind == InteractableKind.NpcActor && TacSimNearby.NameOf(one).Contains("Nadia"));
            hud.SetFocusedInteractable(who);
            Assert.IsTrue(hud.Prompt.IsShown);
            Open(stage, () => Page("#999"));
            // It gives way in the first frame, and stands in its new place in the next.
            Frame(stage);
            Assert.IsTrue(IsSeen(stage, "InteractBanner"));
            hud.QuestionPanel.Close();

            // The talk is still an older window, so a panel with its name stands in for it.
            var talk = hud.MakePanel(hud.QuestionPanel.Root.parent, TacSimHudController.TalkPanelName);
            var quest = hud.QuestJournal.QuestPanel;
            foreach (var (open, stands) in new[] { (talk, false), (quest, true) })
            {
                open.Show(() => Page(who.actorId));
                Frame(stage);
                Assert.AreEqual(stands, hud.Prompt.IsShown, open.Root.name);
                stage.Game.TriggerWorldInteractableForTests(who);
                Assert.AreEqual(stands, hud.IsDetailModalOpen, "E at this person opens the talk");
                hud.CloseDetailModal();
            }
            quest.Close();
            Frame(stage);
            Assert.IsTrue(hud.Prompt.IsShown);
        });

        // ---- The other windows --------------------------------------------------------------------------------

        [Test]
        public void ATerminalStepsBack_AndEscBringsItBack() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            var room = hud.Room;
            hud.OpenTradeAndSailingModal("TRADE", openSailingTab: false);
            Frame(stage);
            var panel = Open(stage);
            Assert.IsTrue(hud.IsTradePanelOpen);
            Assert.AreEqual((false, true), (IsSeen(stage, Trade), IsSeen(stage, panel.Root.name)));
            var place = room.Place(room.Named(Trade), Board);
            Assert.IsFalse(room.Covered(Board).Contains(new Rect(place.x - 800f, place.y - 450f, place.width, place.height)));

            // Pressed again, it comes over the panel, and the panel is what steps back.
            room.Named(Trade).SetAsLastSibling();
            Frame(stage);
            Assert.AreEqual((true, false, true), (IsSeen(stage, Trade), IsSeen(stage, panel.Root.name), panel.IsAway));
            Assert.IsFalse(hud.Panels.TakesEnter(), "nobody sees what they would write there");
            panel.Show(() => Page());
            Frame(stage);
            Assert.AreEqual((false, true), (IsSeen(stage, Trade), IsSeen(stage, panel.Root.name)));

            Assert.IsTrue(hud.TryCloseTopmostModal());
            Frame(stage);
            Assert.IsFalse(panel.IsOpen);
            Assert.IsTrue(IsSeen(stage, Trade));
            Assert.IsTrue(hud.IsTradePanelOpen);
        });

        [Test]
        public void OnAWideScreenAWindowStandsBesideIt_ButTheTerminalFillsThatToo() => With("main-log", stage =>
        {
            var wide = new Vector2(2133f, 900f);
            stage.Hud.CharacterSheet.SetOpen(true);
            var panel = Open(stage);
            Frame(stage, wide);
            Assert.AreEqual((true, true), (IsSeen(stage, "CharacterShipSheetModal"), IsSeen(stage, panel.Root.name)));
            stage.Hud.CharacterSheet.SetOpen(false);
            panel.Close();
            stage.Hud.OpenTradeAndSailingModal("TRADE", openSailingTab: false);
            panel = Open(stage);
            Frame(stage, wide);
            Assert.AreEqual((false, true), (IsSeen(stage, Trade), IsSeen(stage, panel.Root.name)));
        });

        [Test]
        public void TheMindsLieOverItOrUnderIt() => With("main-log", stage =>
        {
            bool MindsSeen() => !(stage.Minds.Window.GetComponent<CanvasGroup>() is { } group && group != null && group.alpha <= 0f);
            var panel = Open(stage);
            stage.Hud.OpenMinds();
            Frame(stage);
            Assert.AreEqual((true, false), (MindsSeen(), IsSeen(stage, panel.Root.name)));
            panel.Show(() => Page());
            Frame(stage);
            Frame(stage);
            Assert.AreEqual((false, true), (MindsSeen(), IsSeen(stage, panel.Root.name)));
            panel.Close();
            Frame(stage);
            Assert.IsTrue(MindsSeen());
        });

        [Test]
        public void ACardAtTheRightStepsBackWhole() => With("space-bridge", stage =>
        {
            var card = stage.Hud.Room.Named("DockingHud");
            card.gameObject.SetActive(true);
            Frame(stage);
            Assert.IsTrue(IsSeen(stage, card.name));
            Open(stage);
            Assert.IsFalse(IsSeen(stage, card.name));
            stage.Hud.QuestionPanel.Close();
            Frame(stage);
            Assert.IsTrue(IsSeen(stage, card.name));
        });

        // ---- The keys -----------------------------------------------------------------------------------------

        [Test]
        public void TheFirstEscLeavesTheField_AndTheSecondClosesThePanel() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            var panel = Open(stage);
            Assert.IsTrue(hud.TryHandleChatActivationInput(string.Empty, false, false, false, true));
            Assert.AreEqual((true, false), (panel.Field.Input.isFocused, hud.ChatInputForTests.isFocused), "Enter goes to the panel while it has a field");
            panel.Field.Input.text = "half a sentence";
            Frame(stage);
            TacSimSidePanelTests.Escapes(panel.Field.Input);
            hud.HandleEscape();
            Assert.AreEqual((true, "half a sentence"), (panel.IsOpen, panel.Field.Input.text));
            Frame(stage);
            hud.HandleEscape();
            Assert.IsFalse(panel.IsOpen);

            Assert.IsTrue(hud.TryHandleChatActivationInput(string.Empty, false, false, false, true));
            Assert.IsTrue(hud.ChatInputForTests.isFocused);
            hud.ChatInputForTests.DeactivateInputField();
            Open(stage);
            Assert.IsTrue(hud.TryHandleChatActivationInput("/", false, false, false, false));
            Assert.IsTrue(hud.ChatInputForTests.isFocused, "a command goes to the log");
        });

        [Test]
        public void InAPaletteOverThePanelEscLeavesItsField_AndThenClosesThePaletteAlone() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            var panel = Open(stage);
            hud.CommandPalette.SetOpen(true);
            var field = hud.Room.Named("CommandPaletteModal").GetComponentsInChildren<InputField>(true).First();
            field.text = "market";
            field.ActivateInputField();
            Frame(stage);
            hud.HandleEscape();
            Assert.AreEqual((true, true, false), (hud.CommandPalette.IsOpen, panel.IsOpen, hud.IsTextInputFocused));
            Frame(stage);
            hud.HandleEscape();
            Assert.AreEqual((false, true), (hud.CommandPalette.IsOpen, panel.IsOpen));
        });

        // ---- The room, the lines and the feeds ----------------------------------------------------------------

        [Test]
        public void APageAboutTheRoomEndsWithIt() => With("main-log", stage =>
        {
            void Enter(string id, string entry = null)
            {
                var room = stage.Parts["rooms"]["exchange"].Clone();
                room["id"] = JsonNode.FromString(id);
                if (entry != null) room["ambient"]["atlas"]["entry"] = JsonNode.FromString(entry);
                room["contents"] = JsonNode.NewArray();
                stage.Tell("room", room);
                stage.Pass(ScreenStage.SettleMs);
            }
            string here = stage.Parts["rooms"]["exchange"].Str("id");
            var panel = Open(stage);
            Enter("#901");
            Assert.IsTrue(panel.IsOpen, "the Journal goes with the player");
            Enter(here);
            panel.Show(() => Page(endsWithRoom: true));
            Enter(here);
            Assert.IsTrue(panel.IsOpen, "the same room again, after a break of the connection");
            Enter("#901");
            Assert.IsFalse(panel.IsOpen);

            // The body goes through the door first, and what it opens there is about the new room.
            const string next = "room.c08_chandlery", third = "room.c05_registry";
            var game = stage.Game;
            Enter(here, "room.c07_exchange");
            game.Player.transform.position = game.StationWorld.GetRoomSpawnPosition(next);
            panel.Show(() => Page(endsWithRoom: true));
            Enter("#908", next);
            Assert.AreEqual((true, next), (panel.IsOpen, panel.OpenedIn));
            Enter("#905", third);
            Assert.IsFalse(panel.IsOpen);
            // It was opened before the door.
            panel.Show(() => Page(endsWithRoom: true));
            game.Player.transform.position = game.StationWorld.GetRoomSpawnPosition(next);
            Enter("#908", next);
            Assert.IsFalse(panel.IsOpen);
        });

        [TestCase("#901", false)]
        [TestCase(null, true)]
        public void OnlyWhenThePersonLeavesIsItSaid(string goesTo, bool isSaid) => With("main-log", stage =>
        {
            var room = stage.Parts["rooms"]["exchange"].Clone();
            string there = room["contents"].AsArray().First(one => one.Str("name").Length > 0).Str("name");
            stage.Hud.ShowDetailModal(there, "Hello.", npcName: there);
            if (goesTo != null) room["id"] = JsonNode.FromString(goesTo);
            room["contents"] = JsonNode.NewArray();
            stage.Tell("room", room);
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsFalse(stage.Hud.IsDetailModalOpen);
            Assert.AreEqual(isSaid, string.Join("\n", stage.Hud.GetRecentCommsLogLines()).Contains($"{there} is no longer here"));
        });

        [Test]
        public void ThePageHearsTheServerAndWhatIsSent() => With("main-log", stage =>
        {
            var heard = new List<string>();
            Open(stage, () =>
            {
                var page = Page();
                page.Hear = line => heard.Add(line.Plain);
                page.Sent = heard.Add;
                return page;
            });
            stage.Game.ExecutePlayerCommand("+coop");
            stage.Tell("sys", JsonNode.Parse(@"[{""text"":""The terms of the charter.""}]"));
            stage.Pass(ScreenStage.SettleMs);
            stage.Game.HandleServerSystemLine("A letter from Bix.", null, playerText: true);
            stage.Game.HandleServerSystemLine("The lights flicker.", null, unasked: true);
            CollectionAssert.AreEqual(new[] { "+coop", "The terms of the charter." }, heard);
        });

        [Test]
        public void ThePageHearsAStepOfTheWalk_AndNotWhatNeverLeft() => With("main-log", stage =>
        {
            var heard = new List<string>();
            Open(stage, () =>
            {
                var page = Page();
                page.Sent = heard.Add;
                return page;
            });
            void Step() => typeof(TacSimGameCoordinator).GetMethod("DispatchNavHop", Hidden).Invoke(stage.Game,
                new object[] { new QueuedNavHop(NavWalkerScope.Station, "room.c07_exchange", "room.c08_chandlery", "chandlery"), 0.35f });
            Step();
            CollectionAssert.AreEqual(new[] { "chandlery" }, heard);
            var plaque = new GameObject("Plaque").AddComponent<WorldInteractable>();
            (plaque.kind, plaque.commandOrKey) = (InteractableKind.RoomDetailPlaque, "look board");
            stage.Game.TriggerWorldInteractableForTests(plaque);
            UnityEngine.Object.DestroyImmediate(plaque.gameObject);
            CollectionAssert.AreEqual(new[] { "chandlery", "look board" }, heard);
            stage.SetConnection(MushWsConnectionState.Reconnecting, 14.5);
            Step();
            stage.Game.ExecutePlayerCommand("+coop");
            Assert.AreEqual(2, heard.Count);
        });

        [Test]
        public void TheLeaseIsOffFromTheEndOfATerm_UntilTheListIsReadAgain() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            var frame = RecordedPortServer.Sample("port_operations_field.json");
            frame["rigs"]["lease_offers"][0]["can_lease"] = JsonNode.FromBool(true);
            var rig = frame["rigs"]["rows"][0];
            foreach (var (key, json) in new[] { ("status", @"""active"""), ("lease_ended", "false"), ("past_term", "false"), ("terms_due", "0") }) rig[key] = JsonNode.Parse(json);
            frame["rigs"]["rows"] = JsonNode.NewArray();
            frame["rigs"]["rows"].Add(rig);
            long ends = rig.Long("term_ends_ic");
            // Ten seconds of the player's.
            frame["now_ic"] = JsonNode.Parse($"{ends - 240}");
            stage.Server.Frames["port.operations"] = frame;
            TacSimAct lease = null;
            Open(stage, () =>
            {
                var page = Page();
                page.Feeds = TacSimPanelFeeds.Rigs;
                lease = TacSimPortActs.Lease(hud.RigOffers.View("rigs"), "Lease a surface rig", hud.RigTermEnded);
                return page;
            });
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("+tv/lease go", lease.Command);

            stage.Server.Refusal = "Busy.";
            stage.Server.Asked.Clear();
            void Later(float seconds)
            {
                // The clock of a picture counts its frames.
                Time.frameCount += Mathf.RoundToInt(seconds * 60f);
                stage.Pass(ScreenStage.SettleMs);
            }
            Later(9f);
            Assert.AreEqual("+tv/lease go", lease.Command);
            Later(1.2f);
            CollectionAssert.IsEmpty(stage.Server.Asked, "the client asks a second later");
            const string ended = "The term of a rig has ended since this list was read.";
            Assert.AreEqual(((string)null, ended), (lease.Command, lease.Reason));
            for (int i = 0; i < 3; i++) Later(2f);
            Assert.AreEqual(ended, lease.Reason, "the old deed does not come back when the request fails");

            stage.Server.Refusal = null;
            (rig["past_term"], rig["terms_due"]) = (JsonNode.FromBool(true), JsonNode.Parse("1"));
            frame["now_ic"] = JsonNode.Parse($"{ends + 24}");
            stage.Server.Change("port.operations/rigs");
            stage.Pass(ScreenStage.SettleMs);
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsFalse(hud.RigTermEnded);
            Assert.AreEqual("+tv/lease go", lease.Command);
            StringAssert.Contains(" First Occator takes what you owe for rigs past their term: ", lease.Names);
        });

        [Test]
        public void TheFeedsOfThePageAreRead_AndDrawIt() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            var charter = stage.Game.TradeState.Charter;
            Assert.IsNull(charter.Offer.Data);
            Assert.IsNull(hud.RigOffers.View("rigs").Data);
            Assert.IsFalse(hud.ShowsPrices);
            int drawn = 0;
            Open(stage, () =>
            {
                drawn++;
                var page = Page();
                page.Feeds = TacSimPanelFeeds.Charter | TacSimPanelFeeds.License | TacSimPanelFeeds.Rigs | TacSimPanelFeeds.Board;
                return page;
            });
            Assert.IsTrue(hud.ShowsPrices);
            int before = drawn;
            stage.Pass(ScreenStage.SettleMs);
            Assert.Greater(drawn, before);
            Assert.IsNotNull(charter.Offer.Data);
            Assert.IsNotNull(charter.Coop.Data);
            Assert.IsNotNull(charter.License.Data);
            Assert.IsNotNull(hud.RigOffers.View("rigs").Data);
            Assert.AreEqual("Lease", TacSimPortActs.Lease(hud.RigOffers.View("rigs"), "Lease", termEnded: hud.RigTermEnded).Label);

            before = drawn;
            hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{""schema"":1,""available"":[],""completed"":[],""active"":[]}")));
            Assert.Greater(drawn, before, "what a quest asks for has changed");
        });

        /// <summary>The counter of a talk says what the player gets, and the trade window is closed there.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void APageWithPricesReadsThePapersOfACharteredHold(bool isChartered) => With("main-log", stage =>
        {
            stage.Server.Frames["port.trade"]["ship"]["stowage"]["charter_locked"] = JsonNode.FromBool(isChartered);
            stage.Server.Change("port.trade/ship");
            stage.Pass(ScreenStage.SettleMs);
            Open(stage, () =>
            {
                var page = Page();
                page.Feeds = TacSimPanelFeeds.Board;
                return page;
            });
            stage.Pass(ScreenStage.SettleMs);
            stage.Pass(ScreenStage.SettleMs);
            var charter = stage.Game.TradeState.Charter;
            Assert.AreEqual((isChartered, true), (charter.Coop.Data != null, charter.Offer.Data == null));
        });

        [Test]
        public void AnotherCharacterFindsNoPanel() => With("main-log", stage =>
        {
            var panel = Open(stage);
            stage.Hud.ResetSessionState();
            Assert.IsFalse(panel.IsOpen);
            Assert.AreEqual(string.Empty, panel.Words);
        });

        [Test]
        public void TheConnectionIsLost_AndTheWordsStay() => With("main-log", stage =>
        {
            var panel = Open(stage);
            panel.Field.Input.text = "wait for me";
            stage.SetConnection(MushWsConnectionState.Reconnecting, 14.5);
            Frame(stage);
            Assert.AreEqual("wait for me", panel.Field.Input.text);
            StringAssert.StartsWith("Reconnecting.", panel.Field.Line);
            stage.SetConnection(MushWsConnectionState.Online, 0.0);
            Frame(stage);
            Assert.AreEqual(string.Empty, panel.Field.Line);
        });

        // ---- What the ship lacks ------------------------------------------------------------------------------

        private static MushActiveQuest InHand(ScreenStage stage, string more, params string[] steps)
        {
            var panel = MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                $@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{{""key"":""q"",""title"":""An errand""{more},""checkpoints"":[{string.Join(",", steps)}]}}]}}"));
            stage.Hud.QuestJournal.ApplyQuestsPanel(panel);
            return panel.Active[0];
        }

        private static string Step(string objective, bool isReady = false) =>
            $@"{{""id"":""s"",""title"":""A step"",""room_entry"":""room.c07_exchange"",""checked"":false,""live_ready"":{(isReady ? "true" : "false")},""objective"":{{{objective}}}}}";

        [Test]
        public void WhatTheShipLacksIsSaidWithoutATag() => With("main-log", stage =>
        {
            var journal = stage.Hud.QuestJournal;
            TacSimQuestReadiness Hold(MushActiveQuest quest, string summary, out bool isReady)
            {
                Assert.IsTrue(journal.TryGetQuestHoldReadinessSummary(quest, out string says, out isReady));
                StringAssert.StartsWith(summary, says);
                return journal.ReadinessOf(quest).Value;
            }
            var said = Hold(InHand(stage, string.Empty, Step(@"""kind"":""market_purchase"",""commodity"":""structural_alloys"",""quantity"":900"),
                Step(@"""kind"":""market_purchase"",""commodity"":""propellant"",""quantity"":990")), "[HOLD] STRUCTURAL ALLOYS: ", out bool isReady);
            StringAssert.IsMatch(@"^Structural alloys \d+ of 900 t · propellant \d+ of 990 t aboard$", said.Words);
            Assert.AreEqual((false, false, false), (said.IsReady, said.IsRigFirst, isReady));

            // The flight lacks something as well, and nobody flies without the goods.
            var haul = InHand(stage, @",""next_step"":""Sail with +ship/plan stickney""", Step(@"""kind"":""trade"",""origin"":""ceres"",""destination"":""stickney"",""commodity"":""structural_alloys"",""quantity"":900"));
            Assert.IsTrue(journal.TryGetQuestPreflightReadinessSummary(haul, out string flight, out bool isStocked));
            Assert.IsFalse(isStocked, flight);
            StringAssert.IsMatch(@"^Structural alloys \d+ of 900 t aboard$", journal.ReadinessOf(haul).Value.Words);

            // What was bought before the quest is aboard, and is neither short nor ready.
            var early = InHand(stage, string.Empty, Step(@"""kind"":""market_purchase"",""commodity"":""metals"",""quantity"":1"));
            said = Hold(early, "[ABOARD] METALS: ", out isReady);
            StringAssert.IsMatch(@"^Metals 3 t aboard, the purchase is not recorded yet$", said.Words);
            Assert.AreEqual((false, false, false), (said.IsReady, said.IsShort, isReady));
            // So it does not hide what the flight lacks.
            early = InHand(stage, @",""next_step"":""Sail with +ship/plan stickney""", Step(@"""kind"":""market_purchase"",""commodity"":""metals"",""quantity"":1"),
                Step(@"""kind"":""trade"",""origin"":""ceres"",""destination"":""stickney"",""commodity"":""metals"",""quantity"":1"));
            Assert.IsTrue(journal.TryGetQuestPreflightReadinessSummary(early, out flight, out isStocked));
            Assert.IsFalse(isStocked, flight);
            StringAssert.DoesNotContain("aboard, the purchase", journal.ReadinessOf(early).Value.Words);

            // Of a run the server counts what was bought for it.
            var run = InHand(stage, string.Empty, Step(@"""kind"":""trade"",""origin"":""ceres"",""destination"":""stickney"",""commodity"":""structural_alloys"",""quantity"":20")
                .Replace(@"""objective""", @"""progress"":{""have"":0,""need"":20,""pending"":0,""stage"":""buy""},""objective"""));
            said = Hold(run, "[HOLD] STRUCTURAL ALLOYS: 0/20 ", out _);
            Assert.AreEqual(("Structural alloys 0 of 20 t bought for this quest", true), (said.Words, said.IsShort));

            var mine = InHand(stage, string.Empty, Step(@"""kind"":""surface_mine"",""commodity"":""carbon_ore"",""quantity"":1", isReady: true));
            mine.RigOut = true;
            said = Hold(mine, "[RECOVER RIG FIRST] CARBON ORE: 0/1 t (run ", out _);
            Assert.AreEqual(("Recover rig first: carbon ore 0 of 1 t in the hold", false, true), (said.Words, said.IsReady, said.IsRigFirst));

            Assert.IsNull(journal.ReadinessOf(null));
            Assert.IsNull(journal.ReadinessOf(InHand(stage, string.Empty, Step(@"""kind"":""observation"""))));
        });

        // ---- The way ------------------------------------------------------------------------------------------

        [Test]
        public void TheJournalKnowsHowFarARoomIs() => With("main-log", stage =>
        {
            var way = stage.Hud.QuestJournal.WayTo;
            Assert.IsTrue(way("room.c07_exchange").IsHere);
            Assert.Greater(way("room.c08_chandlery").Rooms.Value, 0);
            Assert.AreEqual((false, (int?)null, "Stickney Yards"), (way("room.p01_gallery").IsHere, way("room.p01_gallery").Rooms, way("room.p01_gallery").OtherPort));
            Assert.AreEqual((false, (int?)null, string.Empty), (way("somewhere").IsHere, way("somewhere").Rooms, way("somewhere").OtherPort));
        });
    }
}
