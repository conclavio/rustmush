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
    /// <summary>The Journal in the whole client: its place, its rows, what a press on one does, and what it shows while something is missing.</summary>
    [TestFixture]
    internal sealed class TacSimJournalPageTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Trade = "TradeAndSailingTerminal";
        private const string Tour = "tacsim.quests.guided_onboarding/quest.";

        [SetUp]
        public void SetUp() => TacSimOwnTime.ZoneMinutesForTests = 0;

        [TearDown]
        public void TearDown() => TacSimOwnTime.ZoneMinutesForTests = null;

        /// <summary>A client at this picture, before the way to its window, or after it.</summary>
        private static void With(string id, Action<ScreenStage, TacSimQuestJournal> check, bool goes = false)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in goes ? picture.Go : Array.Empty<Action<ScreenStage>>())
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            Frame(stage);
            check(stage, stage.Hud.QuestJournal);
        }

        private static void Frame(ScreenStage stage, float width = 1600f, float height = 900f)
        {
            ((RectTransform)stage.Hud.Room.Named(Trade).parent).sizeDelta = new Vector2(width, height);
            stage.Minds.SyncPresentationLayer();
            typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
        }

        private static TacSimSidePanel Open(ScreenStage stage)
        {
            stage.PressNamed("Nav_Journal");
            Settle(stage);
            return stage.Hud.QuestJournal.JournalPanel;
        }

        /// <summary>The answers come in, and the player looks before they press.</summary>
        private static void Settle(ScreenStage stage, float seconds = 1f)
        {
            Time.frameCount += Mathf.RoundToInt(seconds * 60f);
            stage.Pass(ScreenStage.SettleMs);
            Frame(stage);
            ScreenStage.AMoment();
        }

        private static void Quests(ScreenStage stage, string active = "", string available = "", string completed = "", string room = "Exchange Hall")
        {
            // The Journal asks again when it opens.
            stage.Push("tacsim.quests", stage.Server.Frames["tacsim.quests"] = JsonNode.Parse($@"{{""schema"":1,""room_name"":""{room}"",""active"":[{active}],""available"":[{available}],""completed"":[{completed}]}}"));
            stage.Pass(ScreenStage.SettleMs);
            ScreenStage.AMoment();
        }

        private static string Quest(string key, string title, string more = "") =>
            $@"{{""key"":""{key}"",""title"":""{title}"",""next_step"":""Do it"",""next_room_entry"":""room.c07_exchange"",""next_room_name"":""Exchange Hall"",""checkpoints"":[{{""id"":""a"",""title"":""Do it"",""room_entry"":""room.c07_exchange""}}]{more}}}";

        private static string Done(params string[] steps) => string.Join(",", steps.Select(step => $@"{{""key"":""{Tour}{step}"",""title"":""{step}"",""completion"":""Well done.""}}"));

        private static readonly string[] AllSteps =
            { "guide_01_coop_enroll", "guide_05_refit_prospector", "guide_08_preflight", "guide_06_surface_mining", "guide_07_sell_mined_ore", "guide_02_provisions_fuel", "guide_03_metals_delivery", "guide_04_return_haul" };

        private static List<RectTransform> RowsOf(TacSimSidePanel panel) => panel.Root.GetComponentsInChildren<RectTransform>(false).Where(part => part.name == "JournalRow").OrderByDescending(part => part.offsetMax.y).ToList();

        // ---- The list -----------------------------------------------------------------------------------------

        [Test]
        public void ItHasTheQuestsByTheirPlace_AndUnderThemThePlanAndTheCharter() => With("quests-log-plan", (stage, journal) =>
        {
            var panel = Open(stage);
            string leaves = TacSimOwnTime.DayAndHour(ScreenPictures.FirstDepartureBy);
            string words = panel.Words;
            foreach (string part in new[]
            {
                "Quests, plans and charters\nJournal\nIn progress 4\nAvailable here 0\nCompleted 0\n",
                "HERE IN THE EXCHANGE HALL\n1\nFit Out for the Surface\nGUIDED TOUR · STEP 3 OF 8\nON HUD\nNext: Get a prospecting license · anywhere\n1 of 4 ready\n",
                "ELSEWHERE ON CERES FREEPORT\n1\nSomeone at the next table\nOPTIONAL\nNext: Meet Nadia and learn her public route · The Slack Line, ",
                "PLAN AND CHARTER\n2\nTo Stickney Yards\nSAILING PLAN · HELD\nNext due: nothing while order 1 is held. · The hold is full.\n0 of 7 orders\n",
                $"Drift Barge 31 charter\nCO-OP CHARTER · FPC-D-0401\nDepart by {leaves} · buyout 65,200 cr short\n6 d 14 h left\n",
                "\nHaul board\nEscort jobs",
            }) StringAssert.Contains(part, words);
            Assert.AreEqual("quests", stage.Open);
        });

        [TestCase("main-log", 1600f, 900f, 124f)]
        [TestCase("main-log", 2133f, 900f, 124f)]
        [TestCase("main-bridge", 1600f, 900f, 124f)]
        [TestCase("space-bridge", 1600f, 900f, 78f)]
        [TestCase("quarry-site", 1600f, 900f, 78f)]
        public void ItStandsAtTheRightEdge_InEveryMode(string id, float width, float height, float top) => With(id, (stage, journal) =>
        {
            journal.SetOpen(true);
            Frame(stage, width, height);
            var place = stage.Hud.Room.Place(journal.JournalPanel.Root, new Vector2(width, height));
            Assert.AreEqual((width - 544f, width - 24f, 20f, height - top), (place.xMin, place.xMax, place.yMin, place.yMax));
        }, goes: true);

        [Test]
        public void OnFootTheWorldGoesOnBesideIt() => With("main-log", (stage, journal) =>
        {
            Open(stage);
            Assert.AreEqual((true, false), (stage.Hud.IsModalOpen, stage.Hud.HoldsControls));
            var strip = stage.Hud.GetComponentsInChildren<RectTransform>(true).First(part => part.name == TacSimPanelBar.StatusStrip);
            Assert.IsTrue(strip.gameObject.activeInHierarchy);
            stage.PressNamed("Nav_Journal");
            Assert.IsFalse(journal.IsOpen);
        });

        [TestCase("prospecting_license", false, "HERE IN THE EXCHANGE HALL\n1\nWork\nOPTIONAL\nON HUD\nNext: Do it · anywhere\n")]
        [TestCase("market_purchase", false, "ELSEWHERE ON CERES FREEPORT\n1\nWork\nOPTIONAL\nON HUD\nNext: Do it · Co-op Chandlery, 1 room away\n")]
        [TestCase("survey", false, "AWAY FROM CERES FREEPORT\n1\nWork\nOPTIONAL\nON HUD\nNext: Do it\n")]
        [TestCase("surface_mine", true, "ELSEWHERE ON CERES FREEPORT\n1\nWork\nOPTIONAL\nON HUD\nNext: Do it · Co-op Chandlery, 1 room away\n1 of 1 ready\n")]
        public void WhereAStepIsDoneGoesByItsKind(string kind, bool isReady, string words) => With("main-log", (stage, journal) =>
        {
            Quests(stage, $@"{{""key"":""work"",""title"":""Work"",""next_step"":""Do it"",""next_room_entry"":""room.c08_chandlery"",""next_room_name"":""Co-op Chandlery"",""checkpoints"":[
                {{""id"":""a"",""title"":""Do it"",""room_entry"":""room.c08_chandlery"",""live_ready"":{(isReady ? "true" : "false")},""objective"":{{""kind"":""{kind}""}}}}]}}");
            StringAssert.Contains(words, Open(stage).Words);
        });

        [Test]
        public void WithoutTheRoomOfTheQuestTheRoomOfItsStepCounts() => With("main-log", (stage, journal) =>
        {
            Quests(stage, @"{""key"":""work"",""title"":""Work"",""next_step"":""Do it"",""checkpoints"":[{""id"":""a"",""title"":""Do it"",""room_entry"":""room.c08_chandlery"",""room_name"":""Co-op Chandlery""}]}");
            StringAssert.Contains("\nNext: Do it · Co-op Chandlery, 1 room away\n", Open(stage).Words);
            Quests(stage, @"{""key"":""work"",""title"":"""",""checkpoints"":[]}");
            StringAssert.Contains("HERE IN THE EXCHANGE HALL\n1\nA quest\nOPTIONAL\nON HUD\nPLAN", journal.JournalBodySnapshot);
        });

        /// <summary>Greedy, as the engine breaks lines, with the letters of the font.</summary>
        private static TacSimLinesOf RealLines()
        {
            var fonts = new Dictionary<TacSimFace, FontFile>
            {
                [TacSimFace.Body] = new FontFile("IBMPlexSans-Regular"), [TacSimFace.Title] = new FontFile("IBMPlexSansCondensed-SemiBold"), [TacSimFace.Label] = new FontFile("IBMPlexSansCondensed-SemiBold"),
            };
            return (plain, face, size, width) =>
            {
                float Wide(string words) => words.Sum(letter => Mathf.Round(fonts[face].Advance(fonts[face].Has(letter) ? letter : 'x') * size));
                int lines = 1;
                string line = string.Empty;
                foreach (string word in plain.Split(' '))
                {
                    string longer = line.Length == 0 ? word : $"{line} {word}";
                    if (line.Length > 0 && Wide(longer) > width) (lines, line) = (lines + 1, word);
                    else line = longer;
                }
                return lines;
            };
        }

        [TestCase("quests-log-plan", "active")]
        [TestCase("quests-log-completed", "completed")]
        [TestCase("quests-log-here", "available")]
        [TestCase("quests-log", "active")]
        public void NoWordLiesOverAnother_AndNoneLeavesItsRow(string id, string tab) => With(id, (stage, journal) =>
        {
            journal.JournalPanel.LinesOf = RealLines();
            var panel = Open(stage);
            journal.SelectQuestSubTab(tab);
            var rows = RowsOf(panel);
            CollectionAssert.IsNotEmpty(rows);
            foreach (var row in rows)
            {
                Assert.AreEqual(518f, row.sizeDelta.x);
                var texts = row.GetComponentsInChildren<Text>(false).Where(text => text.transform.parent == row).ToList();
                CollectionAssert.IsNotEmpty(texts);
                Rect Of(RectTransform part) => new Rect(part.offsetMin, part.offsetMax - part.offsetMin);
                foreach (var text in texts)
                {
                    var at = Of(text.rectTransform);
                    Assert.GreaterOrEqual(at.xMin, 19.9f, text.text);
                    Assert.LessOrEqual(at.xMax, 498.1f, text.text);
                    Assert.LessOrEqual(at.yMax, -13.9f, text.text);
                    Assert.GreaterOrEqual(at.yMin, 13.9f - row.sizeDelta.y, text.text);
                    foreach (var other in texts.Where(other => other != text)) Assert.IsFalse(at.Overlaps(Of(other.rectTransform)), $"{text.text} over {other.text}");
                }
            }
            for (int i = 1; i < rows.Count; i++) Assert.LessOrEqual(rows[i].offsetMax.y, rows[i - 1].offsetMin.y + 0.01f, "one under the other");
        });

        [Test]
        public void TheClosingWordsStandWhole() => With("quests-log-completed", (stage, journal) =>
        {
            journal.JournalPanel.LinesOf = RealLines();
            Open(stage);
            journal.SelectQuestSubTab("completed");
            var completed = stage.Server.Frames["tacsim.quests"]["completed"].AsArray();
            Assert.AreEqual(8, completed.Count);
            foreach (var quest in completed) StringAssert.Contains($"\n{quest.Str("completion")}\nReward: {quest.Str("reward_summary")}", journal.JournalBodySnapshot);
            // The last step of the tour is the newest, and the whole tour stands over it.
            StringAssert.Contains("Completed 8\nCorridor Captain\nGUIDED TOUR · 8 OF 8\nGuided Tour Complete\nJobs board\nA Return Load for Ceres\nGUIDED TOUR · STEP 8 OF 8", journal.JournalBodySnapshot);
            Assert.Greater(journal.JournalPanel.Body.Height, journal.JournalPanel.Body.Room, "it scrolls");
        });

        // ---- What a press does --------------------------------------------------------------------------------

        [Test]
        public void ARowOpensItsQuest_AndTheWayBackFindsTheSamePlace() => With("main-log", (stage, journal) =>
        {
            Quests(stage, string.Join(",", Enumerable.Range(0, 12).Select(at => Quest($"q{at}", $"Quest {at}"))), completed: string.Join(",", Enumerable.Range(0, 12).Select(at => $@"{{""key"":""d{at}"",""title"":""Done {at}""}}")));
            var panel = Open(stage);
            var content = (RectTransform)panel.Root.Find("PanelBody").Find("Content");
            void Scroll(float down) => content.anchoredPosition = new Vector2(0f, down);
            Scroll(300f);
            Assert.IsTrue(panel.Press("Quest 7"));
            Assert.AreEqual((false, true, "q7"), (journal.IsOpen, journal.IsQuestDialogOpen, journal.DialogQuestKey));
            journal.SetOpen(true);
            Assert.AreEqual((true, false, 300f), (journal.IsOpen, journal.IsQuestDialogOpen, panel.Body.Down));
            // Drawn again it stays there. Another tab, and the Journal opened anew, begin at the top.
            Quests(stage, string.Join(",", Enumerable.Range(0, 12).Select(at => Quest($"q{at}", $"Quest {at}"))));
            Assert.AreEqual(300f, panel.Body.Down);
            journal.SelectQuestSubTab("completed");
            Assert.AreEqual(0f, panel.Body.Down);
            journal.SelectQuestSubTab("active");
            Scroll(300f);
            journal.SetOpen(false);
            journal.SetOpen(true);
            Assert.AreEqual(0f, panel.Body.Down);
        });

        [Test]
        public void ARowThatHasJustMovedTakesNoPress() => With("main-log", (stage, journal) =>
        {
            Quests(stage, Quest("a", "First") + "," + Quest("b", "Second"));
            var panel = Open(stage);
            void Now(string active) => journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse($@"{{""schema"":1,""room_name"":""Exchange Hall"",""active"":[{active}]}}")));
            Now(Quest("c", "New", @",""can_finish_now"":true") + "," + Quest("a", "First") + "," + Quest("b", "Second"));
            Assert.IsTrue(panel.Press("New"));
            Assert.IsFalse(journal.IsQuestDialogOpen, "it came under the mouse");
            ScreenStage.AMoment();
            // The same rows again hold nothing back.
            Now(Quest("c", "New", @",""can_finish_now"":true") + "," + Quest("a", "First") + "," + Quest("b", "Second"));
            Assert.IsTrue(panel.Press("New"));
            Assert.AreEqual("c", journal.DialogQuestKey);
        });

        [Test]
        public void ARowKeepsItsPartOfTheSceneWhenAnotherComesBeforeIt() => With("main-log", (stage, journal) =>
        {
            Quests(stage, Quest("a", "On the HUD") + "," + Quest("z", "Last"));
            var panel = Open(stage);
            var button = panel.ButtonOf("Last");
            Quests(stage, Quest("a", "On the HUD") + "," + Quest("z", "Last") + "," + Quest("b", "Ready", @",""ready_to_finish"":true"));
            CollectionAssert.AreEqual(new[] { "On the HUD", "Ready", "Last" }, RowsOf(panel).Take(3).Select(row => row.GetComponentInChildren<Text>(true).text).ToList());
            Assert.AreSame(button, panel.ButtonOf("Last"));
        });

        [Test]
        public void ThePlanOpensItsDesk_AndTheCharterItsOwn() => With("quests-log-plan", (stage, journal) =>
        {
            var asked = new List<string>();
            journal.OnCommandRequested += asked.Add;
            var panel = Open(stage);
            stage.Server.Commands.Clear();
            Assert.IsTrue(panel.Press("To Stickney Yards"));
            Settle(stage);
            Assert.AreEqual((true, TradeTerminalTab.Sailing), (stage.Hud.IsTradePanelOpen, stage.Hud.ActiveTradeTab));
            Assert.IsTrue(journal.IsOpen, "it steps back under the desk, and is there again after it");
            stage.Hud.TryCloseTopmostModal();
            Settle(stage);
            Assert.IsFalse(stage.Hud.IsTradePanelOpen);
            Assert.IsTrue(panel.Press("Drift Barge 31 charter"));
            CollectionAssert.AreEqual(new[] { "ui:open_sailing", "ui:open_coop_enrol" }, asked);
            CollectionAssert.IsEmpty(stage.Server.Commands, "to look at it sends nothing to the game");
        });

        [Test]
        public void TheBoardsAskTheGameOnce_AndTheAnswerStandsInTheLog() => With("main-log", (stage, journal) =>
        {
            var panel = Open(stage);
            stage.Server.Commands.Clear();
            Assert.IsTrue(panel.Press("Haul board"));
            Assert.IsFalse(panel.Press("Haul board"), "it is on its way");
            Assert.IsTrue(panel.Press("Escort jobs"));
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { "+haul", "+escort" }, stage.Server.Commands);
            Assert.IsTrue(journal.IsOpen);
        });

        [Test]
        public void AnOfferOpensItsPageAndIsNotTaken() => With("main-log", (stage, journal) =>
        {
            var panel = Open(stage);
            Assert.IsTrue(panel.Press("Available here"));
            ScreenStage.AMoment();
            StringAssert.Contains("Someone at the next table\nQUEST OFFERED · OPTIONAL\nFrom Yusra \"Ma\" Petrossian", panel.Words);
            stage.Server.Commands.Clear();
            Assert.IsTrue(panel.Press("Someone at the next table"));
            Assert.IsTrue(journal.IsQuestDialogOpen);
            CollectionAssert.IsEmpty(stage.Server.Commands);
        });

        // ---- The guided tour between two steps ----------------------------------------------------------------

        [Test]
        public void TheNextStepOfTheTourLeadsToItsPerson_AlsoWhileAnotherQuestIsTracked() => With("main-log", (stage, journal) =>
        {
            Quests(stage, Quest("side", "A side job"), completed: Done("guide_01_coop_enroll"));
            journal.TrackQuest("side");
            var panel = Open(stage);
            StringAssert.Contains($"\n{TacSimQuestJournal.TourTitleOf(2)}\nGUIDED TOUR · NEXT STEP 2 OF 8\nSpeak to Ilse Oduya-Brandt · Registry & Co-op Desk, ", panel.Words);
            StringAssert.Contains("In progress 4", panel.Words, "with the plan and the charter of the samples");
            string way = null;
            journal.OnWayfinderRoomRequested += (room, _) => way = room;
            Assert.IsTrue(panel.Press("Show route"));
            Assert.AreEqual(("room.c05_registry", false), (way, journal.IsOpen));

            // On another port the button leads to the desk for a voyage, and she never leaves by it.
            Quests(stage, completed: Done(AllSteps.Take(7).ToArray()));
            stage.Server.Commands.Clear();
            Open(stage);
            StringAssert.Contains("Speak to Jonas Achterberg-Nkemelu · Receiving Counter, Stickney Yards", panel.Words);
            Assert.IsTrue(panel.Press("Sail to Stickney Yards"));
            Settle(stage);
            Assert.AreEqual((true, "stickney"), (stage.Hud.IsTradePanelOpen, stage.Game.TradeState.SelectedDestinationPort));
            CollectionAssert.IsEmpty(stage.Server.Commands);

            // Offered in this room it is no step to walk to.
            Quests(stage, available: Quest($"{Tour}guide_04_return_haul", "A Return Load for Ceres"), completed: Done(AllSteps.Take(7).ToArray()));
            StringAssert.DoesNotContain("NEXT STEP", panel.Words);
        });

        [Test]
        public void WithoutAQuestTheJournalSaysWhatThereIsToDo() => With("main-log", (stage, journal) =>
        {
            Quests(stage);
            var panel = Open(stage);
            StringAssert.Contains("The guided tour begins with Maren Halvorsen, Port Watch Arrivals.", panel.Words);
            StringAssert.Contains("PLAN AND CHARTER", panel.Words, "they stay");
            Quests(stage, available: Quest("a", "An offer"));
            StringAssert.Contains("You have no quest in hand. One is offered in the Exchange Hall.", panel.Words);
            Assert.IsTrue(panel.Press("See the offer"));
            Assert.AreEqual("available", journal.ActiveQuestSubTab);
            Quests(stage, room: "The Slack Line");
            StringAssert.Contains("Nothing on offer in The Slack Line right now.", panel.Words);
            journal.SelectQuestSubTab("completed");
            StringAssert.Contains("You have not completed a quest yet.", panel.Words);
            journal.SelectQuestSubTab("active");
            Quests(stage, completed: Done(AllSteps));
            StringAssert.Contains("All 8 steps of the guided tour are done.", panel.Words);
            StringAssert.DoesNotContain("Maren Halvorsen", panel.Words);
            stage.Server.Commands.Clear();
            Assert.IsTrue(panel.Press("Jobs board"));
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { "+market/jobs" }, stage.Server.Commands);
        });

        // ---- What is missing ----------------------------------------------------------------------------------

        [Test]
        public void BeforeTheFirstFrameItSaysThatItLoads_AndThenThatNoneCame()
        {
            var root = new GameObject("Hud", typeof(RectTransform));
            float was = Time.unscaledTime;
            try
            {
                ((RectTransform)root.transform).sizeDelta = new Vector2(1600f, 900f);
                var journal = root.AddComponent<TacSimQuestJournal>();
                int asked = 0;
                journal.OnRefreshRequested += () => asked++;
                journal.BuildUi(root.transform, null);
                Assert.AreEqual((false, string.Empty), (journal.IsOpen, journal.JournalBodySnapshot));
                journal.SetOpen(true);
                StringAssert.Contains("Journal\nLoading...", journal.JournalBodySnapshot);
                StringAssert.DoesNotContain("In progress", journal.JournalBodySnapshot, "nobody has said how many");
                Assert.AreEqual(1, asked);
                Time.unscaledTime += 5.1f;
                journal.FollowFeeds(null);
                StringAssert.Contains("The game has not sent your quests.\nTry again", journal.JournalBodySnapshot);
                Time.unscaledTime += 1f;
                Assert.IsTrue(journal.JournalPanel.Press("Try again"));
                Assert.AreEqual(2, asked);
                StringAssert.Contains("Loading...", journal.JournalBodySnapshot);
                journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{""schema"":1}")));
                StringAssert.Contains("In progress 0", journal.JournalBodySnapshot);
            }
            finally
            {
                Time.unscaledTime = was;
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ThePlanAndTheCharterSayTheirOwnTrouble_AndTheQuestsStay() => With("quests-log-plan", (stage, journal) =>
        {
            stage.Server.Refusal = "Busy.";
            var panel = Open(stage);
            Settle(stage);
            StringAssert.Contains("Fit Out for the Surface", panel.Words);
            StringAssert.Contains("In progress 2", panel.Words);
            StringAssert.Contains("PLAN AND CHARTER\nSailing plan: Busy.\nCo-op charter: Busy.\nTry again", panel.Words);
            stage.Server.Refusal = null;
            Assert.IsTrue(panel.Press("Try again"));
            Settle(stage);
            StringAssert.DoesNotContain("Busy.", panel.Words);
            StringAssert.Contains("In progress 4", panel.Words);
        });

        [Test]
        public void ItAsksForThePlanAndTheCharterOnlyWhileItIsOpen() => With("main-log", (stage, journal) =>
        {
            stage.Server.Asked.Clear();
            Settle(stage);
            Assert.IsFalse(stage.Server.Asked.Any(one => one.Contains("coop")), "nothing before");
            Open(stage);
            string asked = string.Join("\n", stage.Server.Asked);
            foreach (string section in new[] { "\"coop\"", "\"coop_offer\"", "\"hulls\"" }) StringAssert.Contains(section, asked);
            journal.SetOpen(false);
            Settle(stage);
            Assert.IsFalse(stage.Hud.Panels.Wants(TacSimPanelFeeds.Charter | TacSimPanelFeeds.Hulls));
        });

        [Test]
        public void TheTimeForTheFirstDepartureGoesOnByItself() => With("quests-log-plan", (stage, journal) =>
        {
            var panel = Open(stage);
            StringAssert.Contains("6 d 14 h left", panel.Words);
            Settle(stage, seconds: 3_700f);
            StringAssert.Contains("6 d 13 h left", panel.Words);
        });

        [Test]
        public void WithoutAConnectionTheRowsStay_AndWhatAsksTheGameIsOff() => With("quests-log-plan", (stage, journal) =>
        {
            var panel = Open(stage);
            stage.SetConnection(MushWsConnectionState.Reconnecting, 14.5);
            Frame(stage);
            StringAssert.Contains("Fit Out for the Surface", panel.Words);
            StringAssert.Contains("Drift Barge 31 charter", panel.Words);
            StringAssert.Contains("\nReconnecting.", panel.Words);
            Assert.IsFalse(panel.Press("Haul board"));
            Assert.IsTrue(panel.Press("Fit Out for the Surface"), "to read it needs no connection");
            Assert.IsTrue(journal.IsQuestDialogOpen);
        });

        [Test]
        public void AnotherCharacterFindsNothingOfTheLastOne() => With("quests-log-plan", (stage, journal) =>
        {
            Open(stage);
            journal.SelectQuestSubTab("completed");
            stage.Hud.ResetSessionState();
            stage.Server.Frames["tacsim.quests"] = JsonNode.Parse(@"{""schema"":1}");
            stage.Server.Silent = true;
            stage.Server.Login("#8");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual((false, string.Empty, "active"), (journal.IsOpen, journal.JournalBodySnapshot, journal.ActiveQuestSubTab));
            journal.SetOpen(true);
            foreach (string gone in new[] { "Fit Out", "Drift Barge", "Stickney" }) StringAssert.DoesNotContain(gone, journal.JournalBodySnapshot);
        });
    }
}
