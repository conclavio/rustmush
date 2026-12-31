using System;
using System.Collections.Generic;
using System.IO;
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
    /// <summary>The card of the quest at the right: what it says in each state, what its button does, and that it goes and stays away.</summary>
    [TestFixture]
    internal sealed class TacSimTrackerTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Registry = "room.c05_registry", Exchange = "room.c07_exchange", Chandlery = "room.c08_chandlery", Receiving = "room.p07_receiving", TourPack = "tacsim.quests.guided_onboarding/quest.guide_";
        private static readonly string[] Tour = { "01_coop_enroll", "05_refit_prospector", "08_preflight", "06_surface_mining", "07_sell_mined_ore", "02_provisions_fuel", "03_metals_delivery", "04_return_haul" };
        private const string Side = "tacsim.quests.first_steps/quest.ma_connections";

        private GameObject _root;
        private TacSimHudController _hud;
        private readonly TacSimTradeAndShipState _trade = new TacSimTradeAndShipState();
        private readonly List<string> _sent = new List<string>();
        private readonly List<string> _ways = new List<string>();
        private string _player = "#7";
        private TacSimQuestJournal Journal => _hud.QuestJournal;
        private TacSimTrackerPanel Panel => Journal.Tracker;
        private TacSimTrackerCard Card => Journal.ShownCard;

        [SetUp]
        public void SetUp()
        {
            PlayerPrefs.InMemory = new Dictionary<string, object>();
            _sent.Clear();
            _ways.Clear();
            _player = "#7";
            _root = new GameObject("Tracker");
            _hud = _root.AddComponent<TacSimHudController>();
            _hud.BuildHud();
            _hud.ShowLoginOverlay(false);
            _hud.BindWsClient(null);
            _hud.BindTradeState(_trade);
            _trade.StandAshore();
            Journal.PlayerId = () => _player;
            Journal.OnCommandRequested += _sent.Add;
            Journal.OnWayfinderRoomRequested += (to, _) => _ways.Add(to);
            Journal.WayTo = entry => entry == Exchange ? TacSimWay.Here : entry.StartsWith("room.c") ? TacSimWay.Away(3) : entry.StartsWith("room.p") ? TacSimWay.At("Stickney Yards") : TacSimWay.Unknown;
            Frame();
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
            PlayerPrefs.InMemory = null;
        }

        private void Frame(TacSimActiveStage stage = TacSimActiveStage.StationWalk, bool busy = false, bool compact = false) => Journal.SyncTrackerVisibility(stage, busy, compact);

        /// <summary>The time that a player needs before the next press.</summary>
        private static void AMoment() => Time.unscaledTime += 0.6f;

        private static string Key(int step) => TourPack + Tour[step - 1];

        private static string Step(string title, string room = Exchange, string kind = "contact", bool done = false, bool ready = false, string more = "") =>
            $@"{{""id"":""{title}"",""title"":""{title}"",""room_entry"":""{room}"",""room_name"":""{NameOf(room)}"",""checked"":{(done ? "true" : "false")},""live_ready"":{(ready ? "true" : "false")},""also_rooms"":[],""objective"":{{""kind"":""{kind}""{more}}}}}";

        private static string NameOf(string room) => room == Registry ? "Registry & Co-op Desk" : room == Exchange ? "Exchange Hall" : room == Chandlery ? "Co-op Chandlery" : room == Receiving ? "Receiving Counter" : "Berth Gallery";

        private static string Quest(string key, string title, string more, params string[] steps) =>
            $@"{{""key"":""{key}"",""title"":""{title}"",""category"":""{(key.StartsWith(TourPack) ? "guided" : "optional")}"",""giver_id"":""#8"",""giver_name"":""Maren Halvorsen"",""turn_in_id"":""#9"",""turn_in_name"":""Ilse Oduya-Brandt""{more},""checkpoints"":[{string.Join(",", steps)}]}}";

        private static string Next(string says, string room) => $@",""next_step"":""{says}"",""next_room_entry"":""{room}"",""next_room_name"":""{NameOf(room)}""";
        private const string Finish = @",""ready_to_finish"":true,""can_finish_now"":true,""turn_in_here"":true,""finish_cmd"":""+quest/finish #9=x""";

        private static string Offer(string key, string title, string token = "1.a") =>
            $@"{{""key"":""{key}"",""title"":""{title}"",""category"":""{(key.StartsWith(TourPack) ? "guided" : "optional")}"",""giver_id"":""#8"",""giver_name"":""Maren Halvorsen"",""accept_cmd"":""+quest/accept #8={token}"",""checkpoints"":[]}}";

        private void Show(string active = "", string offers = "", int done = 0)
        {
            Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                $@"{{""schema"":1,""active"":[{active}],""available"":[{offers}],""completed"":[{string.Join(",", Enumerable.Range(1, done).Select(step => $@"{{""key"":""{Key(step)}"",""title"":""S""}}"))}]}}")));
            Frame();
        }

        private void Ship(string venue = "ceres", bool sails = false) => _trade.ApplyPortTradeFeed(JsonNode.Parse(
            $@"{{""enabled"":true,""venue"":""{venue}"",""listings"":[],""ship"":{{""hull_id"":""#99"",{(sails ? @"""voyage"":{""status"":""under_way"",""origin"":""ceres"",""destination"":""stickney"",""eta_real_seconds"":600}," : string.Empty)}
                ""stowage"":{{""cargo_kg"":0,""cargo_limit_kg"":100000,""tank_kg"":60000,""tank_limit_kg"":80000,""stores_days"":60,""stores_limit_days"":120,""items"":[]}}}}}}"));

        private Button Named(string name) => Panel.Root.GetComponentsInChildren<Button>(true).Single(button => button.name == name);

        private void Press(Button button)
        {
            AMoment();
            Assert.IsTrue(button.gameObject.activeInHierarchy && button.interactable, button.name);
            button.onClick.Invoke();
        }

        private static string Ticks(TacSimTrackerCard card) => string.Concat(card.Ticks.Select(tick => tick == TacSimTourTick.Done ? "#" : tick == TacSimTourTick.Now ? "o" : "."));

        // ---- What it says ---------------------------------------------------------------------------------------

        [Test]
        public void SomebodyHereOffersAQuest_AndTheButtonOpensTheTerms()
        {
            Show(offers: Offer(Key(1), "First Papers at the Registry"));
            Assert.AreEqual("Guided tour 0 of 8\nQuest offered · step 1\nFirst Papers at the Registry\nMaren Halvorsen offers a quest. It is optional.\nMaren Halvorsen · here", Card.Plain);
            Assert.AreEqual("o.......", Ticks(Card));
            Assert.AreEqual(("Read the offer", TacSimKitKind.Quest, "Not now"), (Card.Main.Label, Card.Main.Kind, Card.Aside.Label));
            Press(Panel.MainButton);
            Assert.AreEqual((true, Key(1)), (Journal.IsQuestDialogOpen, Journal.DialogQuestKey));
            CollectionAssert.IsEmpty(_sent, "nothing is accepted without the terms");
            Show(offers: Offer(Side, "Someone at the next table"));
            StringAssert.StartsWith("Quest\nQuest offered · optional\nSomeone at the next table", Card.Plain);
            CollectionAssert.IsEmpty(Card.Ticks);
        }

        [Test]
        public void AQuestInHand_HasItsStepsWithTheNumbersOfTheMap()
        {
            Show(Quest(Key(3), "Fit Out for the Surface", Next("Lease a rig into your bay", Registry),
                Step("Get a prospecting license", kind: "prospecting_license", done: true), Step("Lease a rig into your bay", Registry, "rig_aboard"), Step("Have at least 10 provisions aboard", Chandlery), Step("Have fuel aboard", ready: true)), done: 2);
            Assert.AreEqual("Guided tour 2 of 8\nIn hand · step 3\nFit Out for the Surface\n✓ Get a prospecting license\n2 Lease a rig into your bay\n3 Have at least 10 provisions aboard\n4 Have fuel aboard\nReady\n" +
                "Next Lease a rig into your bay\nRegistry & Co-op Desk · 3 rooms", Card.Plain);
            Assert.AreEqual("##o.....", Ticks(Card));
            CollectionAssert.AreEqual(new[] { TacSimStepState.Recorded, TacSimStepState.Next, TacSimStepState.Open, TacSimStepState.Ready }, Card.Steps.Select(step => step.State));
            Assert.AreEqual(4, Panel.StepsShown);
        }

        [Test]
        public void OfMoreThanFourStepsOnlyTheOpenOnesStandThere_AndASingleOneIsNotSaidTwice()
        {
            Show(Quest(Side, "A long one", Next("Step 3", Registry), Enumerable.Range(1, 6).Select(i => Step($"Step {i}", Registry, done: i < 3)).ToArray()));
            CollectionAssert.AreEqual(new[] { 3, 4, 5, 6 }, Card.Steps.Select(step => step.Number));
            Assert.AreEqual(("Quest", "2 of 6 recorded"), (Card.Head, Card.Figure));
            Show(Quest(Side, "Someone at the next table", Next("Meet Nadia", Registry), Step("Meet Nadia", Registry)));
            CollectionAssert.IsEmpty(Card.Steps);
            StringAssert.Contains("Next Meet Nadia\nRegistry & Co-op Desk", Card.Plain);
        }

        [Test]
        public void WhatIsDoneIsHandedInOnItsPage_AndNothingIsSentFromHere()
        {
            Show(Quest(Key(5), "Deliver Your Mined Ore to Market", Next("Turn in to Ilse Oduya-Brandt", Exchange) + Finish, Step("Sell the ore", done: true)), done: 4);
            Assert.AreEqual(("Ready to turn in · step 5", "Turn in", TacSimKitKind.Ready), (Card.Kicker, Card.Main.Label, Card.Main.Kind));
            StringAssert.EndsWith("Next Turn in to Ilse Oduya-Brandt\nExchange Hall · you are here", Card.Plain);
            _sent.Clear();
            Press(Panel.MainButton);
            Assert.AreEqual((true, Key(5), "#9"), (Journal.IsQuestDialogOpen, Journal.DialogQuestKey, Journal.DialogNpcId));
            Journal.CloseQuestDialog();
            Show(Quest(Side, "A step to record", Next("Record it", Exchange) + @",""can_check_now"":true,""check_cmd"":""+quest/check #9=y""", Step("Record it", ready: true)));
            Assert.AreEqual("Verify", Card.Main.Label);
            _sent.Clear();
            Press(Panel.MainButton);
            Assert.AreEqual((true, 0), (Journal.IsQuestDialogOpen, _sent.Count));
        }

        [Test]
        public void ALicenseIsBoughtAnywhere_AndALandingSiteHasNoRoom()
        {
            Show(Quest(Side, "Fit out", Next("Get a prospecting license", Registry), Step("Get a prospecting license", Registry, "prospecting_license"), Step("Lease a rig", Registry, "rig_aboard")));
            Journal.SetTrackerRouteBreadcrumb("Registry & Co-op Desk", $"ui:walk_to {Registry}", 3);
            Assert.AreEqual(("Anywhere", string.Empty, "Buy license"), (Card.PlaceWords, Card.Room, Card.Main.Label));
            Show(Quest(Side, "Scan it", Next("Complete a surface scan", Registry), Step("Complete a surface scan", Registry, "survey", more: @",""mode"":""scan""")));
            Journal.SetTrackerRouteBreadcrumb("Berth Gallery", "ui:walk_to room.c01_berth_gallery", 2);
            Assert.AreEqual((string.Empty, "Berth Gallery · 2 rooms"), (Card.PlaceWords, Card.RoomWords), "only the way to the ship");
        }

        [Test]
        public void WhoWasMetIsRecordedInThatRoom_BeforeWhatCanBeDoneHere()
        {
            // The player has met somebody in the Registry, has not recorded it, and went on to the Exchange, where the next two steps are done.
            Journal.ObserveRoom("#7", Exchange);
            string Here(string title, string kind) => Step(title, Chandlery, kind).Replace(@"""also_rooms"":[]", @"""also_rooms"":[""#7""]");
            foreach (string kind in new[] { "prospecting_license", "rig_aboard" })
            {
                Show(Quest(Side, "Fit out", Next("Record this step", Registry), Step("Meet Nadia", Registry, ready: true), Here("The next one", kind)));
                Assert.AreEqual(("Show route", Registry), (Card.Main.Label, Journal.NextPlaceOf(Journal.GetTrackedActiveQuest())), kind);
            }
        }

        [Test]
        public void TheRoomIsWhereAPressWalksTo_AndTheButtonShowsTheWay()
        {
            Show(Quest(Side, "Someone at the next table", Next("Meet Nadia", Registry), Step("Meet Nadia", Registry)));
            Journal.SetTrackerRouteBreadcrumb("Registry & Co-op Desk", $"ui:walk_to {Registry}", 3);
            Assert.AreEqual((string.Empty, "Registry & Co-op Desk · 3 rooms", "Show route"), (Card.Place, Card.RoomWords, Card.Main.Label));
            Press(Panel.MainButton);
            Assert.AreEqual((Registry, 0), (_ways.Single(), _sent.Count));
            Press(Named(TacSimTrackerPanel.RoomButton));
            CollectionAssert.AreEqual(new[] { $"ui:walk_to {Registry}" }, _sent);

            // Goods are fetched first: both rooms stand there, and the walk goes to the first of them.
            Journal.SetTrackerRouteBreadcrumb("Co-op Chandlery", $"ui:walk_to {Chandlery}", 1);
            Assert.AreEqual(("Registry & Co-op Desk · 3 rooms", "Co-op Chandlery · 1 room"), (Card.PlaceWords, Card.RoomWords));
        }

        [TestCase("+ship/board", "Board ship")]
        [TestCase("+ship/leave", "Step ashore")]
        [TestCase("+tv/bay in", "Vehicle bay")]
        public void AWayThroughALockIsAnActOfTheServer(string command, string label)
        {
            Show(Quest(Side, "Someone at the next table", Next("Meet Nadia", Registry), Step("Meet Nadia", Registry)));
            Journal.SetTrackerRouteBreadcrumb("The other side", command, 1);
            Assert.AreEqual((label, string.Empty), (Card.Main.Label, Card.Room));
            Press(Panel.MainButton);
            Press(Panel.MainButton.interactable ? Panel.MainButton : Named(TacSimTrackerPanel.SizeButton));
            CollectionAssert.AreEqual(new[] { command }, _sent, "it goes out once");
        }

        [TestCase("rig_aboard", "Lease rig", "ui:open_fitout")]
        [TestCase("works_order", "Open works", "ui:open_industry")]
        [TestCase("coop_enrolment", "Enroll a ship", "ui:open_coop_enrol")]
        public void WhereTheNextStepIsDone_TheButtonOpensItsDesk(string kind, string label, string command)
        {
            Journal.ObserveRoom("#7", Exchange);
            Show(Quest(Side, "A step at a desk", Next("Do it", Exchange), Step("Do it", kind: kind, more: @",""market"":""ceres"",""recipe"":""metals"",""runs"":1")));
            Assert.AreEqual((label, true), (Card.Main.Label, Card.Main.Local != null), "a window opens without a connection too");
            Press(Panel.MainButton);
            CollectionAssert.AreEqual(new[] { command }, _sent);
            Journal.ObserveRoom("#8", Registry);
            Show(Quest(Side, "A step at a desk", Next("Do it", Exchange), Step("Do it", kind: kind, more: @",""market"":""ceres"",""recipe"":""metals"",""runs"":1")));
            Assert.AreNotEqual(label, Card.Main.Label);
        }

        [Test]
        public void BetweenTwoSteps_ItNamesThePersonAndTheRoom()
        {
            Show(done: 1);
            Assert.AreEqual("Guided tour 1 of 8\nNext step · 2 of 8\nRefit the Dray for Surface Mining\nSpeak to Ilse Oduya-Brandt\nRegistry & Co-op Desk · 3 rooms", Card.Plain);
            Assert.AreEqual(("#o......", "Show route"), (Ticks(Card), Card.Main.Label));
        }

        [Test]
        public void TheNextStepAtAnotherPort_IsAFlight_WhichTheButtonOnlyPrepares()
        {
            Ship();
            Show(done: 7);
            Journal.SetTrackerRouteBreadcrumb("Berth Gallery", "ui:walk_to room.c01_berth_gallery", 2);
            Assert.AreEqual("Guided tour 7 of 8\nNext step · 8 of 8\nA Return Load for Ceres\nSpeak to Jonas Achterberg-Nkemelu\nReceiving Counter, Stickney Yards · another port\nBerth Gallery · 2 rooms", Card.Plain);
            Assert.AreEqual("Sail to Stickney Yards", Card.Main.Label);
            _trade.SelectedDestinationPort = "luna";
            Press(Panel.MainButton);
            Assert.AreEqual(("stickney", "ui:open_sailing"), (_trade.SelectedDestinationPort, _sent.Single()));

            // On her way there is nothing to prepare.
            _sent.Clear();
            Journal.SetTrackerRouteBreadcrumb(string.Empty, string.Empty, 0);
            Ship(sails: true);
            Assert.AreEqual("Open Journal", Card.Main.Label, "also while the feed still names the port");
            _trade.StandAboard("#99", docked: false, settledPad: false, port: string.Empty);
            Ship(string.Empty, sails: true);
            Assert.IsTrue(_trade.HasActiveVoyage);
            Assert.AreEqual("Open Journal", Card.Main.Label);
            Press(Panel.MainButton);
            Assert.AreEqual((true, 0), (Journal.IsOpen, _sent.Count));
        }

        [Test]
        public void AfterTheTour_ItLeadsToTheJobs()
        {
            Show(done: 8);
            Assert.AreEqual(("########", "8 of 8", "Corridor Captain"), (Ticks(Card), Card.Figure, Card.Kicker));
            Press(Panel.MainButton);
            CollectionAssert.AreEqual(new[] { "+market/jobs" }, _sent);
            Show(Quest(Side, "Someone at the next table", Next("Meet Nadia", Registry), Step("Meet Nadia", Registry)), done: 8);
            Assert.AreEqual(("Quest", 0), (Card.Head, Card.Ticks.Count), "a quest after the tour has nothing of it");
        }

        [Test]
        public void WhatTheServerDoesNotSay_LeavesNoHole()
        {
            Show(@"{""key"":""a/quest.bare"",""title"":""""}");
            Assert.AreEqual("Quest\nIn hand · optional\nA quest", Card.Plain);
            Assert.AreEqual((true, "Open quest"), (Journal.IsTrackerVisible, Card.Main.Label));
            Show(offers: @"{""key"":""a/quest.bare"",""title"":""""}");
            Assert.AreEqual("Quest\nQuest offered · optional\nA quest\nSomebody here offers a quest. It is optional.", Card.Plain);
        }

        [Test]
        public void TheTitlesOfTheTourAreThoseOfItsQuests()
        {
            var entries = RecordedPortServer.InRepository("crates/tacsim/content/quests/guided_onboarding.json")["entries"];
            for (int step = 1; step <= TacSimQuestJournal.TourSteps; step++)
                Assert.AreEqual(entries[$"quest.guide_{Tour[step - 1]}"]["def"].Str("title"), TacSimQuestJournal.TourTitleOf(step));
            Assert.AreEqual((string.Empty, string.Empty), (TacSimQuestJournal.TourTitleOf(0), TacSimQuestJournal.TourTitleOf(9)));
        }

        // ---- The row at its foot --------------------------------------------------------------------------------

        [Test]
        public void TheFootNamesWhatCanBeHandedInHere_ThenElsewhere_ThenAnOffer()
        {
            string tracked = Quest(Side, "Someone at the next table", Next("Meet Nadia", Registry), Step("Meet Nadia", Registry));
            string here = Quest("a/quest.here", "Fuel for Ma", Next("Turn in", Exchange) + Finish, Step("Do it", done: true));
            string there = Quest("a/quest.there", "Bolts for Dov", Next("Turn in", Registry) + @",""ready_to_finish"":true", Step("Do it", done: true));
            Show($"{tracked},{there},{here}", Offer("a/quest.other", "A letter home"));
            Assert.AreEqual(("Ready to hand in", "Fuel for Ma · Ilse Oduya-Brandt"), (Card.Note.Head, Card.Note.Line));
            Press(Named(TacSimTrackerPanel.NoteButton));
            Assert.AreEqual((true, "a/quest.here", Side, 0), (Journal.IsQuestDialogOpen, Journal.DialogQuestKey, Journal.TrackedQuestKey, _ways.Count));
            Journal.CloseQuestDialog();

            Show($"{tracked},{there}", Offer("a/quest.other", "A letter home"));
            Assert.AreEqual("Bolts for Dov · Ilse Oduya-Brandt", Card.Note.Line);
            Press(Named(TacSimTrackerPanel.NoteButton));
            Assert.AreEqual(("a/quest.there", Registry), (Journal.TrackedQuestKey, _ways.Single()));

            Show(tracked, $"{Offer("a/quest.other", "A letter home")},{Offer("a/quest.third", "Three")}");
            Assert.AreEqual(("2 offers here", "A letter home · Maren Halvorsen · 1 more", false), (Card.Note.Head, Card.Note.Line, Card.Note.IsReady));
            Show(tracked);
            Assert.IsNull(Card.Note);
            Assert.IsFalse(Named(TacSimTrackerPanel.NoteButton).gameObject.activeInHierarchy);
        }

        // ---- It goes, and stays away ------------------------------------------------------------------------------

        [Test]
        public void UnpinHolds_UntilThereIsSomethingElse()
        {
            string first = Quest(Side, "Someone at the next table", Next("Meet Nadia", Registry), Step("Meet Nadia", Registry)), other = Quest("a/quest.other", "Bolts", Next("Buy", Registry), Step("Buy", Registry));
            Show($"{first},{other}");
            Assert.IsTrue(Journal.IsOnHud(Side));
            Press(Named(TacSimTrackerPanel.AwayButton));
            for (int frame = 0; frame < 10; frame++)
            {
                Show($"{first},{other}");
                Journal.SetTrackerRouteBreadcrumb("Registry & Co-op Desk", $"ui:walk_to {Registry}", 1 + frame % 3);
                Frame();
                Assert.AreEqual((false, false, false), (Journal.IsTrackerVisible, Journal.HasPinnedObjective, Journal.IsOnHud(Side)), $"frame {frame}");
            }
            Assert.AreEqual(Side, Journal.GetTrackedActiveQuest().Key, "the trail and the amber buttons still go by it");
            Journal.TrackQuest(Side);
            Frame();
            Assert.AreEqual((true, true), (Journal.IsTrackerVisible, Journal.IsOnHud(Side)));

            Press(Named(TacSimTrackerPanel.AwayButton));
            Show(other);
            Assert.AreEqual((true, "Bolts"), (Journal.IsTrackerVisible, Card.Title), "another quest");
            Show($"{first},{other}");
            Journal.TrackQuest(Side);
            Assert.IsTrue(Journal.IsOnHud(Side));
        }

        [Test]
        public void NotNowHolds_AlsoWhenTheOfferGetsAnotherToken()
        {
            Show(offers: Offer(Key(1), "First Papers"));
            Press(Named(TacSimTrackerPanel.AwayButton));
            Show(offers: Offer(Key(1), "First Papers", "2.b"));
            Assert.IsFalse(Journal.IsTrackerVisible);
            Show();
            Show(offers: Offer(Key(1), "First Papers", "3.c"));
            Assert.IsFalse(Journal.IsTrackerVisible, "the player walked out and in again");
            // The player reads it with the person, and takes it.
            Journal.NoteSent("+quest/accept #8=3.c");
            Show(Quest(Key(1), "First Papers", Next("Enroll", Registry), Step("Enroll", Registry)));
            Assert.IsTrue(Journal.IsTrackerVisible);
        }

        [Test]
        public void TheCardOfTheFinishedTourGoesForGood_ForThisCharacterAlone()
        {
            Show(done: 8);
            Press(Named(TacSimTrackerPanel.AwayButton));
            Journal.ResetSessionState();
            Show(done: 8);
            Assert.IsFalse(Journal.IsTrackerVisible, "after the next sign-in");
            string side = Quest(Side, "Someone at the next table", Next("Meet Nadia", Registry), Step("Meet Nadia", Registry));
            Show(side, done: 8);
            Assert.IsTrue(Journal.IsTrackerVisible);
            Show(done: 8);
            Assert.IsFalse(Journal.IsTrackerVisible, "and after another quest");
            Journal.ResetSessionState();
            _player = "#8";
            Show(done: 8);
            Assert.IsTrue(Journal.IsTrackerVisible);
        }

        [Test]
        public void AnotherCharacterGetsNothingOfTheLastOne()
        {
            string side = Quest(Side, "Someone at the next table", Next("Meet Nadia", Registry), Step("Meet Nadia", Registry));
            Show(side);
            Press(Named(TacSimTrackerPanel.AwayButton));
            Journal.ResetSessionState();
            Frame();
            Assert.AreEqual((false, string.Empty, string.Empty), (Journal.IsTrackerVisible, Journal.TrackerDetailSnapshot, Journal.PinnedTitle));
            Show(side);
            Assert.IsTrue(Journal.IsTrackerVisible, "what one put away is there for the other");
        }

        // ---- Its size and its place -------------------------------------------------------------------------------

        [Test]
        public void ItCanBeMadeSmall_AndTheCompactHudHasItSmall()
        {
            Show(Quest(Key(1), "First Papers at the Registry", Next("Enroll", Registry), Step("Enroll", Registry), Step("Pay for it", Registry)));
            Panel.LinesOf = RealLines;
            Panel.Show(new TacSimTrackerCard(), false);
            Panel.Show(Card, false);
            float whole = Panel.Height;
            Press(Named(TacSimTrackerPanel.SizeButton));
            Assert.Less(Panel.Height, 100f);
            Assert.IsNull(Panel.MainButton);
            Assert.AreEqual((true, 0), (Journal.IsTrackerCollapsed, Panel.StepsShown));
            Assert.IsFalse(Named(TacSimTrackerPanel.AwayButton).gameObject.activeInHierarchy);
            Press(Named(TacSimTrackerPanel.SizeButton));
            Assert.AreEqual(whole, Panel.Height);

            Frame(compact: true);
            Assert.AreEqual((true, true), (Journal.IsTrackerVisible, Journal.IsTrackerCollapsed));
            Press(Named(TacSimTrackerPanel.SizeButton));
            Frame(compact: true);
            Assert.IsFalse(Journal.IsTrackerCollapsed, "the player opened it by hand");
            Frame(compact: false);
            Assert.IsFalse(Journal.IsTrackerCollapsed);
            Frame(compact: true);
            Assert.IsTrue(Journal.IsTrackerCollapsed);
        }

        [Test]
        public void AQuestBesideTheTourHasNothingOfTheTour_AndTheSmallCardSaysThatItIsOptional()
        {
            string side = Quest(Side, "Someone at the next table", Next("Meet Nadia", Registry), Step("Meet Nadia", Registry), Step("Pay for it", Registry, done: true));
            Show(side, done: 6);
            Journal.TrackQuest(Side);
            Assert.AreEqual(("Quest", "1 of 2 recorded", 0), (Card.Head, Card.Figure, Card.Ticks.Count));
            string Seen() => string.Join("|", Panel.Root.GetComponentsInChildren<Text>().Where(text => text.text.Length > 0).Select(text => text.text));
            Press(Named(TacSimTrackerPanel.SizeButton));
            StringAssert.Contains("IN HAND · OPTIONAL", Seen());
            StringAssert.DoesNotContain("TOUR", Seen());
            NothingLiesOverAnother();
            Show(Quest(Key(7), "Metals Down the Corridor", Next("Buy", Registry), Step("Buy", Registry)), done: 6);
            Assert.AreEqual(("Guided tour", "6 of 8", "######o."), (Card.Head, Card.Figure, Ticks(Card)));
            StringAssert.DoesNotContain("IN HAND", Seen(), "the ticks say where the tour stands");
        }

        [TestCase(TacSimActiveStage.StationWalk, false, true)]
        [TestCase(TacSimActiveStage.ShipInteriorWalk, false, true)]
        [TestCase(TacSimActiveStage.ShipHelmSeated, false, true)]
        [TestCase(TacSimActiveStage.ShipHelmSeated, true, false)]
        [TestCase(TacSimActiveStage.SimulatorArena, false, false)]
        [TestCase(TacSimActiveStage.StationWalk, true, false)]
        public void ItIsThereWhereNothingElseHasItsPlace(TacSimActiveStage stage, bool busy, bool isThere)
        {
            Show(done: 1);
            Frame(stage, busy);
            Assert.AreEqual(isThere, Journal.IsTrackerVisible);
        }

        private static readonly Dictionary<TacSimFace, FontFile> Faces = new Dictionary<TacSimFace, FontFile>();

        /// <summary>The lines with the letters of the real font.</summary>
        private static int RealLines(string plain, TacSimFace face, int size, float width)
        {
            if (!Faces.TryGetValue(face, out var file)) Faces.Add(face, file = new FontFile(TacSimFonts.Files[(int)face]));
            int lines = 0;
            foreach (string paragraph in plain.Split('\n'))
            {
                string line = string.Empty;
                lines++;
                foreach (string word in paragraph.Split(' '))
                {
                    string longer = line.Length == 0 ? word : $"{line} {word}";
                    if (line.Length > 0 && file.Width(longer, size) > width)
                    {
                        lines++;
                        line = word;
                    }
                    else line = longer;
                }
            }
            return lines;
        }

        /// <summary>Every quest that there is.</summary>
        private static IEnumerable<TestCaseData> AllQuests()
        {
            string folder = Path.Combine(RecordedPortServer.Root("crates/tacsim/content/quests/guided_onboarding.json"), "crates/tacsim/content/quests");
            foreach (string file in Directory.GetFiles(folder, "*.json"))
                foreach (var entry in JsonNode.Parse(File.ReadAllText(file))["entries"].AsObject().Where(entry => entry.Value["def"]["checkpoints"].IsArray))
                    yield return new TestCaseData(entry.Key, entry.Value["def"]).SetName($"ItsLongestWordsHaveRoom {entry.Key}");
        }

        [TestCaseSource(nameof(AllQuests))]
        public void ItsLongestWordsHaveRoom(string key, JsonNode quest)
        {
            Panel.LinesOf = RealLines;
            Ship();
            var steps = quest["checkpoints"].AsArray();
            string Of(JsonNode step) => Step(step.Str("title"), step.Str("room_entry", Registry), step["objective"].Str("kind"));
            // The longest step is the next one.
            string next = steps.Select(step => step.Str("title")).OrderByDescending(title => title.Length).First();
            Show($"{Quest($"a/{key}", quest.Str("title"), Next(next, Registry), steps.Select(Of).ToArray())},{Quest("a/quest.done", quest.Str("title"), Next("Turn in", Registry) + @",""ready_to_finish"":true", Step("Do it", done: true))}");
            Journal.TrackQuest($"a/{key}");
            Journal.SetTrackerRouteBreadcrumb("Registry & Co-op Desk", $"ui:walk_to {Registry}", 3);
            Frame();
            Assert.AreEqual(steps.Count == 1 ? 0 : steps.Count, Panel.StepsShown);
            Assert.LessOrEqual(Panel.Height, 900f - 124f - 20f);
            NothingLiesOverAnother();
            Frame(TacSimActiveStage.ShipHelmSeated);
            Assert.LessOrEqual(Panel.Height, TacSimQuestJournal.TrackerMostUnderMap, "over the bars of the helm");
            StringAssert.Contains(Card.Next, string.Join("\n", Panel.Root.GetComponentsInChildren<Text>().Select(text => TacSimButtonWords.Plain(text.text))), "what comes next is always there");
            Assert.AreEqual(0, Panel.StepsShown);
            NothingLiesOverAnother();
        }

        private void NothingLiesOverAnother()
        {
            Assert.AreEqual(Panel.Height, Panel.Root.offsetMax.y - Panel.Root.offsetMin.y, 0.01f);
            var parts = Panel.Root.Cast<Transform>().Select(part => (RectTransform)part).Where(part => part.gameObject.activeSelf && part.sizeDelta.x > 0f && part.sizeDelta.y > 0f).ToList();
            // A button and a line of the kit are put in place by their corner alone, which CI's stand-in keeps apart from the offsets.
            Rect Of(RectTransform part)
            {
                var at = part.pivot == Vector2.up && part.anchoredPosition != Vector2.zero ? part.anchoredPosition : new Vector2(part.offsetMin.x, part.offsetMax.y);
                return new Rect(at.x + 0.1f, -at.y + 0.1f, part.sizeDelta.x - 0.2f, part.sizeDelta.y - 0.2f);
            }
            foreach (var part in parts)
            {
                var place = Of(part);
                Assert.IsTrue(place.xMin >= 0f && place.yMin >= 0f && place.yMax <= Panel.Height, $"{part.name} {place} in {Panel.Height}");
                foreach (var other in parts.Where(other => other != part))
                    Assert.IsFalse(place.Overlaps(Of(other)), $"{part.name} \"{part.GetComponentInChildren<Text>()?.text}\" lies over {other.name} \"{other.GetComponentInChildren<Text>()?.text}\"");
            }
        }

        [Test]
        public void UnderTheMinimapThereIsOnlyTheNextStep_AndTheShipStaysLongerThanTheOtherQuest()
        {
            Panel.LinesOf = RealLines;
            Ship();
            string Fuel(string title) => Quest(Side, title, Next("Buy fuel", Registry), Step("Buy 70 tonnes of propellant", Exchange, "market_purchase", more: @",""market"":""ceres"",""commodity"":""propellant"",""quantity"":70"), Step("Pay for it", Registry));
            string done = Quest("a/quest.done", "Bolts for Dov", Next("Turn in", Registry) + @",""ready_to_finish"":true", Step("Do it", done: true));
            string Says() => string.Join("\n", Panel.Root.GetComponentsInChildren<Text>().Select(text => text.text));
            Show(Fuel("Fuel"));
            Assert.AreEqual(2, Panel.StepsShown);
            Assert.Less(Panel.Height, TacSimQuestJournal.TrackerMostUnderMap);
            Frame(TacSimActiveStage.ShipHelmSeated);
            Assert.AreEqual(0, Panel.StepsShown, "also where they had room");
            Show($"{Fuel("Fuel")},{done}");
            Frame(TacSimActiveStage.ShipHelmSeated);
            StringAssert.Contains("Ready to hand in", Says());
            StringAssert.Contains("Propellant 60 of 70 t", Says());
            Show($"{Fuel(string.Join(" ", Enumerable.Repeat("A very long title", 9)))},{done}");
            Frame(TacSimActiveStage.ShipHelmSeated);
            Assert.LessOrEqual(Panel.Height, TacSimQuestJournal.TrackerMostUnderMap);
            StringAssert.DoesNotContain("Ready to hand in", Says());
            StringAssert.Contains("Propellant 60 of 70 t", Says());
        }

        [Test]
        public void WithMoreStepsThanHaveRoom_ItSaysHowManyAreMissing()
        {
            Show(Quest(Side, "Eight", Next("Step 1", Registry), Enumerable.Range(1, 8).Select(i => Step($"Step {i} " + string.Join(" ", Enumerable.Repeat("carries a crate of yard fittings", 5)), Registry)).ToArray()));
            Assert.LessOrEqual(Panel.Height, 756f);
            Assert.That(Panel.StepsShown, Is.InRange(1, 7));
            StringAssert.Contains($"{8 - Panel.StepsShown} more step", string.Join("\n", Panel.Root.GetComponentsInChildren<Text>().Select(text => text.text)));
            NothingLiesOverAnother();
        }

        [Test]
        public void ALongNameOfTheButtonIsNeverCut()
        {
            Show(done: 1);
            string port = "Voltaire Anchorage";
            Journal.WayTo = _ => TacSimWay.At(port);
            var card = new TacSimTrackerCard { Subject = "x", Title = "T", Main = new TacSimAct { Id = "a", Label = $"Sail to {port} now", Local = () => { } }, Aside = new TacSimAct { Id = "b", Label = "Unpin", Local = () => { } } };
            Panel.Show(card, false);
            Assert.AreEqual(card.Main.Label, Panel.MainButton.GetComponentInChildren<Text>().text);
            NothingLiesOverAnother();
        }

        // ---- The mouse and the connection ---------------------------------------------------------------------------

        [Test]
        public void RightAfterTheCardChanged_NoPressCounts()
        {
            Show(Quest(Side, "Someone at the next table", Next("Meet Nadia", Registry), Step("Meet Nadia", Registry)));
            AMoment();
            // The quest is done in this moment, and the button is another one.
            Show(Quest(Key(5), "Deliver Your Mined Ore", Next("Turn in", Exchange) + Finish, Step("Sell", done: true), Step("Sell more", done: true)));
            _sent.Clear();
            Panel.MainButton.onClick.Invoke();
            Assert.IsFalse(Journal.IsQuestDialogOpen);
            Named(TacSimTrackerPanel.AwayButton).onClick.Invoke();
            Assert.IsTrue(Journal.IsTrackerVisible);
            Press(Panel.MainButton);
            Assert.IsTrue(Journal.IsQuestDialogOpen);
        }

        [Test]
        public void WithoutAConnection_WhatSendsIsOff_AndSaysWhy()
        {
            string why = null;
            var desk = new TacSimKitDesk(_sent.Add, () => why, () => true);
            var panel = new TacSimTrackerPanel(Panel.Root.parent, null, desk, () => { }, () => { });
            var card = new TacSimTrackerCard
            {
                Subject = "x", Title = "T", Next = "Walk", Room = "Registry", Far = "3 rooms", Walk = $"ui:walk_to {Registry}",
                Main = new TacSimAct { Id = "a", Label = "Board ship", Command = "+ship/board" },
            };
            panel.Show(card, false);
            panel.SetShown(true);
            var room = panel.Root.GetComponentsInChildren<Button>(true).Single(button => button.name == TacSimTrackerPanel.RoomButton);
            Assert.AreEqual((true, true), (panel.MainButton.interactable, room.interactable));
            float high = panel.Height;
            why = "Reconnecting. Nothing can be sent now.";
            desk.Tick();
            Assert.AreEqual((false, false), (panel.MainButton.interactable, room.interactable));
            StringAssert.Contains(why, string.Join("\n", panel.Root.GetComponentsInChildren<Text>().Select(text => text.text)));
            Assert.Greater(panel.Height, high);
            why = null;
            desk.Tick();
            Assert.AreEqual((true, high), (room.interactable, panel.Height));
        }

        [Test]
        public void TheSameCardIsNotDrawnAgain()
        {
            string quest = Quest(Side, "Someone at the next table", Next("Meet Nadia", Registry), Step("Meet Nadia", Registry));
            Show(quest);
            string signature = Card.Signature;
            Show(quest);
            Assert.AreEqual(signature, Card.Signature);
            AMoment();
            Show(quest);
            Named(TacSimTrackerPanel.AwayButton).onClick.Invoke();
            Assert.IsFalse(Journal.IsTrackerVisible, "a frame that changes nothing holds no press back");
        }

        // ---- Around it --------------------------------------------------------------------------------------------

        [Test]
        public void TheJournalInTheBarSaysWhatWaits()
        {
            string Badge() => _hud.PanelBar.BadgeOf("Nav_Journal");
            Show(Quest(Side, "Someone at the next table", Next("Meet Nadia", Registry), Step("Meet Nadia", Registry)));
            Assert.AreEqual("1", Badge());
            Show(offers: Offer(Side, "Someone at the next table"));
            Assert.AreEqual("!", Badge());
            Show(Quest(Side, "Someone at the next table", Finish, Step("Meet Nadia", done: true)));
            Assert.AreEqual("?", Badge());
            Show(done: 1);
            Assert.AreEqual("!", Badge());
            Show(done: 8);
            Assert.AreEqual(string.Empty, Badge());
        }

        [Test]
        public void ThePillOfTheScene_KeepsWhoseTurnItIs()
        {
            var pill = new TacSimScenePill(Panel.Root.parent, null, () => _sent.Add("open"));
            pill.Say("Timestop in The Tap Room", "your turn", true);
            Assert.AreEqual("Timestop in The Tap Room · your turn", pill.Words);
            float narrow = pill.Root.sizeDelta.x;
            pill.Say(string.Join(" ", Enumerable.Repeat("A very long title of a scene", 6)), "turn: Margit Søndergaard-Achebe", false);
            StringAssert.EndsWith("… · turn: Margit Søndergaard-Achebe", pill.Words);
            Assert.That(pill.Root.sizeDelta.x, Is.InRange(narrow, TacSimScenePill.Widest));
            pill.Root.GetComponent<Button>().onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "open" }, _sent);
        }

        [TestCase(true, 0)]
        [TestCase(false, 1)]
        public void MyTurnFloatsUpOnlyWhereThePillIsNot(bool walks, int lines)
        {
            using var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == "main-log"));
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Tell("panel", JsonNode.Parse(@"{""feed"":""scenes"",""kind"":""keyframe"",""data"":null}"));
            stage.Hud.SceneIntelModal.SetBannerSuppressed(!walks);
            stage.Hud.FloatingCallouts.ResetSessionState();
            stage.Hud.SceneIntelModal.SetLocalCharacter("#7", "Ann");
            var scene = RecordedPortServer.Sample("scenes.json");
            scene["current_actor"]["id"] = JsonNode.FromString("#7");
            stage.Hud.SceneIntelModal.ApplyScenesPanel(scene);
            Assert.AreEqual(walks, stage.Hud.SceneIntelModal.IsSceneBannerVisible);
            Assert.AreEqual(lines, stage.Hud.FloatingCallouts.GetComponentsInChildren<Text>().Count(text => text.text.StartsWith("YOUR TURN")));
        }

        [TestCase("main-log", 1600f)]
        [TestCase("main-log", 2133f)]
        [TestCase("space-bridge", 1600f)]
        [TestCase("space-bridge", 2133f)]
        [TestCase("main-bridge", 1600f)]
        public void NothingOfTheHudLiesUnderIt(string id, float width)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            // In a fight the card of the fire control has its place. In quiet flight it is there.
            bool walks = stage.Hud.OnFoot;
            if (!walks) stage.Hud.QuestJournal.SyncTrackerVisibility(stage.Hud.Stage, rightCornerBusy: false);
            var screen = new Vector2(width, 900f);
            var room = stage.Hud.Room;
            ((RectTransform)room.Named("TradeAndSailingTerminal").parent).sizeDelta = screen;
            room.Arrange(screen, false);
            bool Seen(string name) => room.Named(name) is { } part && part.gameObject.activeInHierarchy && !(part.GetComponent<CanvasGroup>() is { } group && group != null && group.alpha <= 0f);
            Assert.IsTrue(Seen(TacSimTrackerPanel.ObjectName));
            var place = room.Place(room.Named(TacSimTrackerPanel.ObjectName), screen);
            Assert.AreEqual((width - 344f, width - 24f), (place.xMin, place.xMax));
            foreach (string name in TacSimWindowRoom.PartNames.Concat(walks ? TacSimWindowRoom.RightCards : new string[0]).Append(TacSimPanelBar.BarName).Where(name => name != TacSimTrackerPanel.ObjectName && Seen(name)))
                Assert.IsFalse(place.Overlaps(room.Place(room.Named(name), screen)), $"{name}: {room.Place(room.Named(name), screen)} and {place}");
        }
    }
}
