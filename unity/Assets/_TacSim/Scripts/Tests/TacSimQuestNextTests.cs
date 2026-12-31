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
    /// <summary>What comes next for a quest: the tracker, the page, the map of the deck, the trail and the quick bar name one place, and the news says nothing twice.</summary>
    [TestFixture]
    internal sealed class TacSimQuestNextTests
    {
        private const string Tour = QuestFrames.Tour, FitOut = QuestFrames.FitOut, Exchange = "room.c07_exchange", Chandlery = "room.c08_chandlery", Registry = "room.c05_registry", Gallery = "room.c01_berth_gallery";
        private const string Rosalind = "#326", Ilse = "#318";

        private static JsonNode[] One(JsonNode row) => new[] { row };

        private static void With(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            ScreenStage.AMoment();
            check(stage);
        }

        private static void Quests(ScreenStage stage, JsonNode[] active = null, JsonNode[] offers = null, JsonNode[] done = null)
        {
            // The client asks for them again in each room.
            stage.Push("tacsim.quests", stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(active, offers, done));
            stage.Pass(300);
            ScreenStage.AMoment();
        }

        /// <param name="items">What lies in the hold, as the feed lists it.</param>
        private static void Ship(ScreenStage stage, int stores = 0, int tank = 0, string items = "") => stage.Game.TradeState.ApplyPortTradeFeed(JsonNode.Parse(
            $@"{{""enabled"":true,""venue"":""ceres"",""listings"":[],""ship"":{{""hull_id"":""#411"",""unit"":""tacsim.unit.dray_p"",""docked"":true,""port"":""ceres"",
            ""stowage"":{{""cargo_kg"":{(items.Length > 0 ? 60_000 : 0)},""cargo_limit_kg"":86000,""tank_kg"":{tank * 1000},""tank_limit_kg"":80000,""stores_days"":{stores},""stores_limit_days"":120,""items"":[{items}]}}}}}}"));
        private const string Metals = @"{""good"":""tacsim:metals"",""label"":""Metals"",""qty"":60}";

        private static string[] QuickBar(ScreenStage stage) => stage.Hud.GetComponentsInChildren<Button>().Where(one => one.name.StartsWith("Quick", StringComparison.Ordinal))
            .Select(one => one.GetComponentsInChildren<Text>()[0].text).ToArray();

        // ---- What is recorded first ----------------------------------------------------------------------------

        /// <summary>`rm` is recorded and met, `m` is met, `-` is open; `!` before one that is met in person.</summary>
        [TestCase("-", false)]
        [TestCase("m", true)]
        [TestCase("m -", false, Description = "the open step comes first, and one check later records both")]
        [TestCase("- m", false)]
        [TestCase("rm m m", true)]
        [TestCase("rm m -", false)]
        [TestCase("rm rm", false, Description = "all of it is recorded, and nothing is to be checked")]
        [TestCase("!m -", true, Description = "whom one has met is recorded there, before anything else")]
        [TestCase("!- m", false, Description = "nobody was met yet")]
        [TestCase("m !-", true)]
        [TestCase("m m !-", true)]
        public void AStepIsRecordedFirst_ByTheRuleOfTheServer(string steps, bool records)
        {
            var quest = new MushActiveQuest { Key = "a/quest.b", CanCheckNow = true };
            foreach (string step in steps.Split(' '))
                quest.Checkpoints.Add(new MushQuestCheckpoint { Checked = step == "rm", LiveReady = step.EndsWith("m"), Objective = new MushQuestObjective { Kind = step[0] == '!' ? "contact" : "rig_aboard" } });
            Assert.AreEqual(records, TacSimQuestJournal.RecordsNext(quest));
            Assert.AreEqual(records, TacSimQuestJournal.VerifiesNow(quest));
            quest.CanCheckNow = false;
            Assert.IsFalse(TacSimQuestJournal.VerifiesNow(quest), "the server takes no check here");
        }

        // ---- One place for all --------------------------------------------------------------------------------

        [Test]
        public void TrackerPageMapTrailAndQuickBarNameOnePlace() => With("main-log", stage =>
        {
            var (hud, journal) = (stage.Hud, stage.Hud.QuestJournal);
            int led = 0;
            void Check(string when)
            {
                string command = journal.TrackerRouteCommand, goal = command.StartsWith("ui:walk_to ", StringComparison.Ordinal) ? command.Substring("ui:walk_to ".Length) : string.Empty;
                var main = journal.ShownCard.Main;
                if (goal.Length == 0)
                {
                    Assert.AreNotEqual("Show route", main.Label, when);
                    Assert.IsFalse(QuickBar(stage).Any(word => word.StartsWith("Walk to ", StringComparison.Ordinal)), when);
                    return;
                }
                led++;
                string name = stage.Game.StationWorld.Pack.Rooms[goal].Name;
                // The room of a license is no place to go to, and its trail leads to where it is recorded.
                if (main.Label != "Buy license") Assert.AreEqual(goal, hud.DeckMap.QuestRoom, when);
                CollectionAssert.Contains(QuickBar(stage), $"Walk to {name}", when);
                Assert.IsTrue(journal.TriggerTrackerWayfinder(), when);
                Assert.AreEqual(goal, stage.Game.Wayfinder.TargetId, when);
                if (main.Label != "Buy license") Assert.AreEqual(name, journal.ShownCard.Room, when);
                stage.Game.Wayfinder.ClearRoute();
                var quest = journal.GetTrackedActiveQuest();
                if (quest == null) return;
                journal.OpenQuestDialogByKey(quest.Key);
                ScreenStage.AMoment();
                var route = journal.QuestPanel.ButtonOf("Show route");
                if (route != null)
                {
                    Assert.IsTrue(journal.QuestPanel.Press("Show route"), when);
                    Assert.AreEqual(goal, stage.Game.Wayfinder.TargetId, $"{when}, from the page");
                }
                journal.CloseQuestDialog();
                stage.Game.Wayfinder.ClearRoute();
            }

            foreach (var (pack, entry) in QuestFrames.All)
            {
                int steps = QuestFrames.InHand(pack, entry, 0)["checkpoints"].AsArray().Count;
                for (int recorded = 0; recorded <= steps; recorded++)
                    foreach (int ready in new[] { 0, 1, steps - recorded }.Distinct().Where(ready => ready <= steps - recorded))
                        foreach (bool stocked in new[] { false, true })
                        {
                            Ship(stage, stocked ? 90 : 0, stocked ? 78 : 0, stocked ? Metals : "");
                            Quests(stage, One(QuestFrames.InHand(pack, entry, recorded, ready)));
                            Check($"{entry}: {recorded} recorded, {ready} met{(stocked ? ", with stores and metals" : "")}");
                        }
            }
            for (int done = 1; done < 8; done++)
                foreach (bool stocked in new[] { false, true })
                {
                    Ship(stage, stocked ? 90 : 0, stocked ? 78 : 0);
                    Quests(stage, done: QuestFrames.TourUpTo(done));
                    Check($"after step {done} of the tour{(stocked ? ", with stores" : "")}");
                }
            Assert.Greater(led, 60);
        });

        [Test]
        public void WhatIsLeftToRecordAndToHandInHere_IsDoneHere() => With("quests-refused", stage =>
        {
            var journal = stage.Hud.QuestJournal;
            Assert.AreEqual((Exchange, Exchange), (journal.NextPlaceOf(journal.GetTrackedActiveQuest()), stage.Hud.DeckMap.QuestRoom));
            Assert.IsFalse(QuickBar(stage).Any(word => word.StartsWith("Walk to ", StringComparison.Ordinal)));
            Assert.AreEqual(("Ready to turn in · step 3", "Turn in to Rosalind Qureshi-Mbeki", "Exchange Hall · you are here", "Verify", TacSimKitKind.Ready),
                (journal.ShownCard.Kicker, journal.ShownCard.Next, journal.ShownCard.PlaceWords, journal.ShownCard.Main.Label, journal.ShownCard.Main.Kind));
            var badges = new List<DeckStep>();
            journal.DeckStepsInto(badges);
            CollectionAssert.IsEmpty(badges, "no room has anything left to do");
            // Also when the server still names the room of a step.
            var row = QuestFrames.InHand(Tour, FitOut, 2, 2, isTakerHere: true);
            (row["next_room_entry"], row["next_room_name"]) = (JsonNode.FromString(Chandlery), JsonNode.FromString("Co-op Chandlery"));
            Quests(stage, One(row));
            Assert.AreEqual(Exchange, stage.Hud.DeckMap.QuestRoom);
            Assert.AreEqual(string.Empty, journal.TrackerRouteCommand);
        });

        // ---- The main button ----------------------------------------------------------------------------------

        [Test]
        public void VerifyStandsThereOnlyWhereACheckBringsTheQuestOn() => With("main-log", stage =>
        {
            var journal = stage.Hud.QuestJournal;
            string Main() => journal.ShownCard.Main.Label;
            // The propellant is met, and the provisions wait in the next room. A check would record the one and leave the other.
            Quests(stage, One(QuestFrames.InHand(Tour, FitOut, 2, alsoMet: "buy_propellant")));
            Assert.AreEqual(("Show route", "Co-op Chandlery · 1 room"), (Main(), journal.ShownCard.RoomWords));
            Quests(stage, One(QuestFrames.InHand(Tour, QuestFrames.Mining, 0, 1)));
            Assert.AreNotEqual("Verify", Main(), "the scan is met, and the sounding is not");
            Quests(stage, One(QuestFrames.InHand(Tour, FitOut, 2, 2)));
            Assert.AreEqual("Verify", Main(), "the tour is recorded wherever the player is");
        });

        [TestCase("main-log", "Show route")]
        [TestCase("main-bridge", "Show route")]
        [TestCase("main-under-way", "Open quest")]
        [TestCase("main-simulator", "Open quest")]
        [TestCase("main-deck-crowded", "Show route")]
        public void WhereACheckCannotSucceed_TheButtonLeadsOn(string id, string main) => With(id, stage =>
        {
            var journal = stage.Hud.QuestJournal;
            Assert.AreEqual(main, journal.ShownCard.Main.Label);
            if (main != "Show route") return;
            journal.TriggerTrackerQuickAction();
            Assert.IsTrue(stage.Game.Wayfinder.HasActiveRoute);
        });

        [Test]
        public void GoodsAreBoughtInTheRoomWhereTheTrackerLeads() => With("main-log", stage =>
        {
            var journal = stage.Hud.QuestJournal;
            (string Label, string Room) Now() => (journal.ShownCard.Main.Label, journal.NextPlaceOf(journal.GetTrackedActiveQuest()));
            Ship(stage, stores: 90);
            Quests(stage, One(QuestFrames.InHand(Tour, "quest.guide_02_provisions_fuel", 1)));
            Assert.AreEqual(("Open shop", Exchange), Now());
            // The same for what the flight lacks: the metals are aboard and the tank is empty.
            Ship(stage, stores: 90, items: Metals);
            Quests(stage, One(QuestFrames.InHand(Tour, QuestFrames.Metals, 1)));
            Assert.AreEqual(("Open shop", Exchange), Now());
            Ship(stage, stores: 90, tank: 78, items: Metals);
            Quests(stage, One(QuestFrames.InHand(Tour, QuestFrames.Metals, 1)));
            Assert.AreEqual("Sail to Stickney Yards", Now().Label);
            // The hold has to be empty for the refit, and what is in it is sold here.
            Quests(stage, One(QuestFrames.InHand(Tour, QuestFrames.Refit, 0)));
            Assert.AreEqual(("Clear the hold", Exchange), Now());
            journal.OpenQuestDialogByKey(QuestFrames.KeyOf(Tour, QuestFrames.Refit));
            Assert.IsNull(journal.QuestPanel.ButtonOf("Show route"), "the page sends nobody to the yard with a full hold");
            journal.CloseQuestDialog();
            Ship(stage);
            Quests(stage, One(QuestFrames.InHand(Tour, QuestFrames.Refit, 0)));
            Assert.AreEqual(("Show route", Registry), Now());
            // Between two steps of the tour: the flight to the next person lacks provisions.
            Ship(stage, tank: 78);
            Quests(stage, done: QuestFrames.TourUpTo(7));
            Assert.AreEqual(("Show route", "Co-op Chandlery · 1 room", Chandlery), (journal.ShownCard.Main.Label, journal.ShownCard.RoomWords, stage.Hud.DeckMap.QuestRoom));
            journal.TriggerTrackerQuickAction();
            Assert.AreEqual(Chandlery, stage.Game.Wayfinder.TargetId);
            // The button opens what can be sold, and not what is for sale.
            Ship(stage, stores: 90, items: Metals);
            Quests(stage, One(QuestFrames.InHand(Tour, QuestFrames.Refit, 0)));
            Assert.AreEqual(("Clear the hold", Exchange), Now());
            ScreenStage.AMoment();
            journal.TriggerTrackerQuickAction();
            Assert.AreEqual((true, TacSimTradeView.InHold), (stage.Hud.IsTradePanelOpen, stage.Hud.Exchange.View));
        });

        // ---- Where it is --------------------------------------------------------------------------------------

        [TestCase("main-bridge", "Co-op Chandlery", Description = "she lies at Ceres, and the feed of the port does not say it aboard")]
        [TestCase("main-under-way", "Co-op Chandlery, Ceres Freeport")]
        [TestCase("main-simulator", "Co-op Chandlery, Ceres Freeport")]
        [TestCase("main-deck-crowded", "Co-op Chandlery, Ceres Freeport · another port")]
        public void APortIsAnotherOneOnlySeenFromAPort(string id, string place) => With(id, stage => Assert.AreEqual(place, stage.Hud.QuestJournal.ShownCard.PlaceWords));

        // ---- The news -----------------------------------------------------------------------------------------

        private static string Banner(ScreenStage stage) => stage.Hud.FloatingCallouts.IsMilestoneBannerVisible ? stage.Hud.FloatingCallouts.ActiveMilestoneBannerText : string.Empty;
        private static string News(ScreenStage stage) => stage.Hud.FloatingCallouts.LastShownText;

        [TestCase("quests-offer")]
        [TestCase("quests-complete")]
        [TestCase("quests-recover-rig")]
        public void WhatThePageSaysIsNotSaidOverTheFloor(string id) => With(id, stage => Assert.AreEqual((string.Empty, string.Empty), (Banner(stage), News(stage))));

        [Test]
        public void WhereNoPageOpens_ThePlayerReadsInPlainWordsWhatIsDone() => With("main-log", stage =>
        {
            void Done(JsonNode before, JsonNode[] offers, JsonNode[] after)
            {
                stage.Hud.CommandPalette.SetOpen(false);
                Quests(stage, One(before), done: after.Skip(1).ToArray());
                stage.Hud.CommandPalette.SetOpen(true);
                stage.Game.ExecutePlayerCommand(before.Str("finish_cmd"));
                Quests(stage, offers: offers, done: after);
            }
            Done(QuestFrames.InHand(Tour, QuestFrames.Refit, 1, isTakerHere: true), One(QuestFrames.Offer(Tour, FitOut)), QuestFrames.TourUpTo(2));
            StringAssert.Contains("Quest complete, step 2 of 8: Refit the Dray for Surface Mining", stage.Words);
            Assert.AreEqual("Next, step 3 of 8: speak with Rosalind Qureshi-Mbeki here", News(stage));
            Done(QuestFrames.InHand(Tour, QuestFrames.Return, 1, isTakerHere: true), null, QuestFrames.TourUpTo(8));
            Assert.AreEqual((TacSimFloatingCallouts.TourIsOver, string.Empty), (News(stage), Banner(stage)));
        });

        [Test]
        public void TheNewsOfAQuestIsPlain_AndGoesToThePageThatIsOpen() => With("main-log", stage =>
        {
            var journal = stage.Hud.QuestJournal;
            void Empty() => stage.Hud.FloatingCallouts.ResetSessionState();
            Quests(stage);
            Empty();
            Quests(stage, One(QuestFrames.InHand(Tour, FitOut, 0)));
            Assert.AreEqual("Quest accepted, step 3 of 8: Fit Out for the Surface", News(stage));
            Quests(stage, One(QuestFrames.InHand(Tour, FitOut, 1)));
            Assert.AreEqual("Recorded, step 3 of 8: Get a prospecting license", News(stage));
            Empty();
            journal.OpenQuestDialogByKey(QuestFrames.KeyOf(Tour, FitOut));
            Quests(stage, One(QuestFrames.InHand(Tour, FitOut, 2)));
            Assert.AreEqual(string.Empty, News(stage), "its row says so");
            journal.CloseQuestDialog();
            journal.OpenQuestDialogByKey("another");
            Quests(stage, One(QuestFrames.InHand(Tour, FitOut, 4, isTakerHere: true)));
            Assert.AreEqual("Ready to turn in, step 3 of 8: Fit Out for the Surface · Rosalind Qureshi-Mbeki, Exchange Hall", News(stage), "the page is of another quest");
            Quests(stage);
            Assert.AreEqual("Quest abandoned, step 3 of 8: Fit Out for the Surface. You can take it again from Rosalind Qureshi-Mbeki, Exchange Hall.", News(stage));
        });

        [Test]
        public void InTheRoomOfTheQuest_ALineComesOnlyWhereTheTrackerDoesNotSayIt() => With("main-log", stage =>
        {
            var journal = stage.Hud.QuestJournal;
            string Arrive()
            {
                stage.StandIn("neighborhood.ceres_freeport", Registry);
                stage.Pass(200);
                stage.Hud.FloatingCallouts.ResetSessionState();
                stage.StandIn("neighborhood.ceres_freeport", Exchange);
                stage.Pass(200);
                return News(stage);
            }
            Quests(stage, One(QuestFrames.InHand(Tour, FitOut, 1)));
            Assert.AreEqual(string.Empty, Arrive(), "the tracker has the step, its room and that the player is there");
            journal.ToggleTrackerCollapsed();
            Assert.AreEqual("The quest goes on here.", Arrive());
            journal.OpenQuestDialogByKey(QuestFrames.KeyOf(Tour, FitOut));
            Assert.AreEqual(string.Empty, Arrive(), "the page says it");
            journal.CloseQuestDialog();
            Quests(stage, One(QuestFrames.InHand(Tour, FitOut, 4, isTakerHere: true)));
            Assert.AreEqual("You can turn in the quest here.", Arrive());
        });

        [Test]
        public void NoNewsOfAQuestHasBracketsCapitalsOrACommand()
        {
            var all = new[] { "completed", "recover_rig", "ready", "checkpoint", "accepted", "abandoned" }.Select(kind => TacSimFloatingCallouts.QuestNews(kind, "First Papers", 1))
                .Append(TacSimFloatingCallouts.TourIsOver)
                .Concat(new[] { TacSimFloatingCallouts.QuestPlaceWords(), TacSimFloatingCallouts.QuestPlaceWords(isTurnIn: true), TacSimFloatingCallouts.QuestPlaceWords(giver: "Dov Akintola"),
                    TacSimFloatingCallouts.QuestPlaceWords(isBoarding: true), TacSimFloatingCallouts.QuestPlaceWords(isRecoverRig: true) }).ToList();
            foreach (string words in all)
            {
                Assert.IsFalse(words.IndexOfAny(new[] { '[', ']', '+', '→', '/' }) >= 0, words);
                Assert.IsFalse(words.Split(' ').Any(word => word.Length > 1 && word.All(char.IsUpper)), words);
            }
            Assert.AreEqual(all.Count, all.Distinct().Count());
            Assert.AreEqual("Quest complete: a quest", TacSimFloatingCallouts.QuestNews("completed", " "));
        }
    }
}
