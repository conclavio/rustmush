using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The buttons of the offers have the words that all three clients have (doc 53 unit CL.10b). The twin of
    /// `offers.test.ts`.
    /// </summary>
    public sealed class TacSimOffersTests
    {
        private static JsonNode Table() => JsonNode.Parse(File.ReadAllText(
            Path.Combine(Path.GetDirectoryName(TacSimReference.RepoPath()), "..", "fixtures", "offer_buttons.json")));

        [Test]
        public void TheButtons_HaveTheWordsOfTheTable()
        {
            var cases = Table()["cases"].AsArray();
            Assert.Greater(cases.Count, 15);
            foreach (var one in cases)
            {
                string name = one.Str("name");
                var made = TacSimOffers.ButtonOf(one["offer"], one["answer"]);
                var button = one["button"];
                Assert.AreEqual(button.IsNull, made == null, name);
                if (made == null) continue;
                Assert.AreEqual(one["offer"].Str("command"), made.Command, name);
                Assert.AreEqual(button.Str("label"), made.Label, name);
                Assert.AreEqual(button.Str("names"), made.Names, name);
                Assert.AreEqual(button.Bool("twice"), made.Twice, name);
                Assert.AreEqual(button.Bool("disabled"), !made.Gate.Interactable, name);
                Assert.AreEqual(button.Str("reason", null), made.Gate.Reason, name);
                var parts = button["parts"];
                Assert.AreEqual(
                    (parts.Str("act"), parts.Str("kind"), parts.Str("subject"), parts.Str("detail"), parts.Str("figure", null), parts.Str("money", "none")),
                    (made.Act, made.Kind, made.Subject, made.Detail, made.Figure, made.Money.ToString().ToLowerInvariant()), name);
                // What stands on the button is the server's figure, written as money is on a button.
                Assert.AreEqual(made.Figure == null || made.Figure == TacSimFeedWords.Unknown ? made.Figure
                    : (made.Money == TacSimOfferMoney.In ? "+" : string.Empty) + made.Figure.Replace(".00cr", " cr"), made.FigureShown, name);
            }
        }
    }

    /// <summary>The offers in the log, against the recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string Fare = "+passage/accept #805=30000.991.979a736e4e1bb0d6c95606dc";
        private const string HireRook = "+sortie/hire #803=ca1d3a514ffcbf9b60b954405a84b87e504f20dda472d976a2689440acee7f23";
        private const string FareLabel = "Accept Passage: Nadia Okafor-Sato (300.00cr)";
        private const string RookLabel = "Hire Rook Adeyemi (10.00cr an IC day)";
        // The envelopes of the recorded server say the first second of 1970, a minute goes by, and the fare ends at second 991. Every letter is 8 wide
        // here, so the row is cut in the log, where it is whole on the screen.
        private const string FareRow = "Passage · Nadia Okafor-Sa… | to Stickney… · 15 min left | Accept +300 cr";
        private const string FareWhole = "Passage · Nadia Okafor-Sato | to Stickney Yards · 15 min left | ";
        private const string RookRow = "Hire · Rook Adeyemi | 10.00cr an IC day | Hire";
        private const string RookDeed = "Press again to send: Hire Rook Adeyemi for 10.00cr an IC day";

        /// <summary>The offers of the server's sample whose ids start with one of <paramref name="ids"/>.</summary>
        private void Offer(params string[] ids)
        {
            var frame = Sample("panel_offers.json");
            var rows = JsonNode.NewArray();
            foreach (var row in frame["offers"]["rows"].AsArray().Where(row => ids.Any(row.Str("id").StartsWith))) rows.Add(row);
            frame["offers"]["rows"] = rows;
            Push(frame);
        }

        private void Push(JsonNode frame)
        {
            _server.Panel(PanelOffers.Feed, "keyframe", frame);
            _server.Client.PumpMainThread();
        }

        private void OpenWithCrew()
        {
            OpenClient();
            _server.Frames["port.jobs"] = Sample("port_jobs_crew.json");
            _coord.Hud.BindWsClient(_server.Client);
            _coord.Hud.ShowLog();
            _sent.Clear();
        }

        private IEnumerable<string> OfferTexts => _coord.Hud.ChatOfferTextsForTests;

        [Test]
        public void TheBar_DrawsTheServersList_WithItsCommandsAsTheyAre()
        {
            OpenWithCrew();
            var frame = Sample("panel_offers.json");
            Push(frame);
            _server.Panel("tacsim.quests", "keyframe", JsonNode.Parse(@"{""schema"":1,""active"":[],""completed"":[],""available"":[
                {""key"":""tacsim.quests.first_steps/quest.ma_connections"",""title"":""Ma's Connections"",""giver_id"":""#325"",""giver_name"":""Ma Okafor""}]}"));
            _server.Pass(AnsweredMs);
            // Order 1 and #802 are in no row of these samples: the player has hired her.
            CollectionAssert.AreEqual(
                new[] { FareLabel, "Accept Quest: Ma's Connections", RookLabel, "Hire Sana Okonkwo (20.00cr an IC day)", "Take Survey ahuna-a (500.00cr)" },
                _coord.Hud.ChatOffersForTests.Select(offer => offer.Label));
            var rows = frame["offers"]["rows"].AsArray();
            foreach (var offer in _coord.Hud.ChatOffersForTests)
                Assert.AreEqual(rows.Find(row => row.Str("id") == offer.Id).Str("command"), offer.Command);
            CollectionAssert.AreEqual(new[] { FareRow, "Quest · Ma's Connections | from Ma Okafor · 15 min left | Accept" }, OfferTexts);
            CollectionAssert.IsEmpty(_sent);

            // All that stand go, and not only the two that are shown.
            _coord.Hud.DismissChatOffersForTests();
            CollectionAssert.IsEmpty(OfferTexts);
            Assert.IsFalse(_coord.Hud.IsChatOfferBarVisible);
        }

        [Test]
        public void AListBeforeItsRows_WaitsForThem_AndEachNewOneAsksAgain()
        {
            OpenWithCrew();
            Offer("hire_crew:#803");
            CollectionAssert.IsEmpty(OfferTexts);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { RookRow }, OfferTexts);
            _server.Asked.Clear();
            Offer("hire_crew:#803", "hire_crew:#804");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(1, _server.Asked.Count(ask => ask.Contains("crew_for_hire")));
            Assert.AreEqual(2, OfferTexts.Count());
        }

        /// <summary>The rows come one after another, as their sections are read, and move each other.</summary>
        private static void AfterTheRowsCame() => Time.unscaledTime += TacSimKitDesk.HoldSeconds;

        [Test]
        public void AnOfferThatSpends_AsksTwiceWithItsFigures_AndAPlainOneGoesAtOnce()
        {
            OpenWithCrew();
            Offer("hire_crew:#803", "accept_fare");
            _server.Pass(AnsweredMs);
            AfterTheRowsCame();
            Assert.IsTrue(_coord.Hud.ClickChatOfferForTests(0));
            CollectionAssert.AreEqual(new[] { Fare }, _sent);
            CollectionAssert.AreEqual(new[] { FareWhole + "Sent", RookRow }, OfferTexts);
            Assert.IsFalse(_coord.Hud.ClickChatOfferForTests(0), "a double click sends it once");
            _coord.Hud.SelectChatLogTab(ChatLogTab.Combat);
            _coord.Hud.ToggleCommsSearch();
            _coord.Hud.SetCommsSearchQuery("nothing has these words");
            string log = _coord.Hud.ChatLogSnapshot;
            Assert.IsTrue(_coord.Hud.ClickChatOfferForTests(1));
            Assert.AreEqual(1, _sent.Count);
            // The question stands in the row, whole, so the player's tab and search stay.
            CollectionAssert.AreEqual(new[] { FareWhole + "Sent", $"Hire · Rook Adeyemi | 10.00cr an IC day | Confirm | {RookDeed}" }, OfferTexts);
            Assert.AreEqual(log, _coord.Hud.ChatLogSnapshot);
            Assert.AreEqual((ChatLogTab.Combat, true), (_coord.Hud.ActiveChatTab, _coord.Hud.IsCommsSearchOpen));
            Assert.IsTrue(_coord.Hud.ClickChatOfferForTests(1));
            CollectionAssert.AreEqual(new[] { Fare, HireRook }, _sent);

            // An offer that is gone from the list is gone from the screen, and so are its first press and that it was sent.
            Offer("accept_fare");
            CollectionAssert.AreEqual(new[] { FareWhole + "Sent" }, OfferTexts);
            Offer("hire_crew:#803");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { RookRow }, OfferTexts);
            _coord.Hud.ClickChatOfferForTests(0);
            Offer("accept_fare");
            Offer("accept_fare", "hire_crew:#803");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { FareRow, RookRow }, OfferTexts);
        }

        [Test]
        public void AClosedGate_ShowsItsReason_AndTakesNoPress()
        {
            OpenWithCrew();
            var row = _server.Frames["port.jobs"]["board"]["rows"][0];
            row["can_take"] = JsonNode.FromBool(false);
            row["take_blocked_text"] = JsonNode.FromString("You have a survey already.");
            Offer("accept_survey");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { "Survey · ahuna-a | Ahuna Flank,… · 15 min left | Take +500 cr | You have a survey already." }, OfferTexts);
            Assert.IsFalse(_coord.Hud.ClickChatOfferForTests(0));
            CollectionAssert.IsEmpty(_sent);
            Assert.IsFalse(_coord.Hud.ChatLogSnapshot.Contains("You have a survey already."), "the reason stands in the row");
        }

        [Test]
        public void TheFirstListOfALogin_CanComeBeforeTheServerSaysWhoPlays()
        {
            OpenWithCrew();
            _server.Deliver("hello", @"{""proto"":1,""server"":""test"",""features"":[],""panels"":[]}");
            Offer("accept_fare", "hire_crew:#803");
            _server.Take("#8");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { FareRow, RookRow }, OfferTexts);
        }

        /// <summary>The first press is over with its offer, and the row of the old price gives the new one no button.</summary>
        [Test]
        public void AnotherPriceBehindTheSameCommand_IsAnotherOffer()
        {
            OpenWithCrew();
            var one = JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(TacSimReference.RepoPath()), "..", "fixtures", "offer_buttons.json")))
                ["cases"].AsArray().Find(it => it["offer"].Str("verb") == "buy_core");
            void OfferCore(long minor, string text)
            {
                var row = one["answer"]["core_shop"]["offers"]["rows"][0];
                row["price_minor"] = JsonNode.FromLong(minor);
                row["price_text"] = JsonNode.FromString(text);
                _server.Frames["port.industry"]["core_shop"] = one["answer"]["core_shop"].Clone();
                var offer = one["offer"].Clone();
                offer["id"] = JsonNode.FromString($"buy_core:#902.991.{minor}");
                var frame = Sample("panel_offers.json");
                frame["offers"]["rows"] = JsonNode.NewArray();
                frame["offers"]["rows"].Add(offer);
                Push(frame);
            }
            OfferCore(9_000, "90.00cr");
            _server.Pass(AnsweredMs);
            _coord.Hud.ClickChatOfferForTests(0);
            CollectionAssert.AreEqual(new[] { "Core · #902 | from Ann | Confirm 90 cr | Press again to send: Buy core #902 from Ann for 90.00cr" }, OfferTexts);
            OfferCore(900_000, "9,000.00cr");
            CollectionAssert.IsEmpty(OfferTexts);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { "Core · #902 | from Ann | Buy 9,000 cr" }, OfferTexts);
            _coord.Hud.ClickChatOfferForTests(0);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void ADismissedOffer_StaysAwayUntilItsIdChanges_AlsoOverAReconnect()
        {
            OpenWithCrew();
            Offer("accept_fare");
            _coord.Hud.DismissChatOffersForTests();
            CollectionAssert.IsEmpty(OfferTexts);
            Offer();
            Offer("accept_fare");
            CollectionAssert.IsEmpty(OfferTexts);
            _server.Login("#7");
            Offer("accept_fare");
            CollectionAssert.IsEmpty(OfferTexts);
            var frame = Sample("panel_offers.json");
            var row = frame["offers"]["rows"][0];
            row["id"] = JsonNode.FromString("accept_fare:#805.1200.30000");
            Push(frame);
            CollectionAssert.AreEqual(new[] { FareRow }, OfferTexts);
        }

        [Test]
        public void AnotherCharacter_AndANewLogin_SeeNothingOfTheLastOne()
        {
            OpenWithCrew();
            Offer("accept_fare");
            _server.Login("#7");
            _server.Client.PumpMainThread();
            CollectionAssert.IsEmpty(OfferTexts);
            Offer("accept_fare");
            Assert.AreEqual(1, OfferTexts.Count());
            _coord.Hud.DismissChatOffersForTests();
            _server.Take("#8");
            _server.Client.PumpMainThread();
            CollectionAssert.IsEmpty(OfferTexts);
            Offer("accept_fare");
            Assert.AreEqual(1, OfferTexts.Count(), "the other character has dismissed nothing");
        }

        [Test]
        public void AServerTooOldForTheFeed_AndANewerVersionOfIt_OfferNothing()
        {
            OpenWithCrew();
            _server.Pass(AnsweredMs);
            Assert.IsFalse(_coord.Hud.IsChatOfferBarVisible);
            var frame = Sample("panel_offers.json");
            frame["schema"]["version"] = JsonNode.FromLong(2);
            Push(frame);
            CollectionAssert.IsEmpty(OfferTexts);
            Push(JsonNode.Null);
            CollectionAssert.IsEmpty(OfferTexts);
        }

        [Test]
        public void NoLineOfTheGame_MakesAButton_AndEachIsShownWhole()
        {
            OpenWithCrew();
            foreach (string tag in new[] { "offer", "player_text", "system" })
                _server.Deliver("sys", $@"[{{""text"":""{tag} {Fare}"",""tag"":""{tag}""}}]");
            _server.Deliver("narrative", $@"{{""kind"":""say"",""actor"":{{""id"":""#805"",""name"":""Nadia""}},""text"":[{{""text"":""say {Fare}""}}]}}");
            _server.Client.PumpMainThread();
            CollectionAssert.IsEmpty(OfferTexts);
            foreach (string way in new[] { "offer", "player_text", "system", "say" }) StringAssert.Contains($"{way} {Fare}", _coord.Hud.ChatLogSnapshot);
        }

        /// <summary>The server says each notice of a fight in a line and again in the next frame.</summary>
        [Test]
        public void ANoticeOfAFight_StandsInTheLogOnce_UnderCombat()
        {
            OpenClient();
            const string said = "BA's turret is destroyed.";
            _server.Deliver("sys", $@"[{{""text"":""{said}"",""tag"":""arena-notice""}}]");
            _server.Panel("arena.map", "keyframe", ScreenStage.Fixture("cockpit/arena_map.json"));
            _server.Panel("arena.cockpit", "keyframe", ScreenStage.Fixture("cockpit/cockpit_frame.json"));
            _server.Client.PumpMainThread();
            string log = _coord.Hud.ChatLogSnapshot;
            Assert.AreEqual(2, log.Split(new[] { said }, System.StringSplitOptions.None).Length, log);
            var line = _coord.Hud.CommsLog.Lines.Select(one => one.line).Single(one => one.Plain == said);
            Assert.AreEqual((ChatLogTab.Combat, LogSide.Outgoing), (line.Tab, line.Side), "the frame says whose hit it was");
            StringAssert.Contains($"Outgoing</b></color> {said}", log);
            Assert.IsTrue(_coord.ArenaStage.State.RecentNotices.Exists(notice => notice.Text == said), "the frame still feeds the cockpit");
        }

        /// <summary>The bay of a ship refuses a class and a mind, and has nothing to leave or end until somebody claims a slot.</summary>
        [Test]
        public void TheSimulatorOfAShip_ShowsOnlyWhatItsBayTakes()
        {
            OpenClient();
            var overlays = _coord.Hud.Overlays;
            overlays.ShowArenaLobbyModal(true);
            void Bay(string state, string rest) => _coord.ReadSimulatorForTests(JsonNode.Parse($@"{{ ""is_ship_sim"": true, ""max_pods"": 2, ""max_ai_per_side"": 3,
                ""default_unit"": ""tacsim.unit.biped_mk1"", ""match_state"": ""{state}"", ""mode"": ""hold"", ""ai_fill"": 1, ""slots"": [], {rest} }}"));
            var lobby = _coord.Hud.GetComponentsInChildren<Transform>(true).Single(part => part.name == "OocArenaLobbyModal");
            string Shown() => string.Join(" ", new[] { "LEAVE", "CONCEDE", "ABORT", "AI CLASS 0", "AI MIND: LINE", "MY MIND: DEFAULT", "SIM AI 3 (3v3)", "SIM AI 4 (4v4)", "SIM AI 6 (6v6 FULL)" }
                .Where(word => lobby.GetComponentsInChildren<Button>(true).Single(button => button.name == $"Btn_{word}").gameObject.activeSelf));

            Bay("idle", @"""my_unit"": null");
            Assert.AreEqual("SIM AI 3 (3v3)", Shown());
            Assert.AreEqual("biped_mk1", _coord.ArenaStage.SelectedLobbyUnit, "without a slot the bay fields its own unit");
            Assert.AreEqual("hold", _coord.ArenaStage.SelectedLobbyMode);
            Bay("selection", @"""my_unit"": ""tacsim.unit.scout_mk1""");
            Assert.AreEqual("LEAVE SIM AI 3 (3v3)", Shown());
            Assert.AreEqual("scout_mk1", _coord.ArenaStage.SelectedLobbyUnit);
            Bay("running", @"""my_unit"": ""tacsim.unit.scout_mk1""");
            Assert.AreEqual("LEAVE CONCEDE ABORT SIM AI 3 (3v3)", Shown());

            _coord.ReadSimulatorForTests(JsonNode.Parse(@"{ ""is_ship_sim"": false, ""match_state"": ""idle"", ""ai_fill"": 1, ""slots"": [] }"));
            Assert.AreEqual("LEAVE CONCEDE ABORT AI CLASS 0 AI MIND: LINE MY MIND: DEFAULT SIM AI 4 (4v4) SIM AI 6 (6v6 FULL)", Shown());
            Assert.AreEqual(("line_tank", "skirmish"), (_coord.ArenaStage.SelectedLobbyUnit, _coord.ArenaStage.SelectedLobbyMode), "those of the ship stay with her");
        }

        /// <summary>No hint of the server names the simulator, so the lobby asks after each of its own orders.</summary>
        [Test]
        public void AnOrderToTheSimulator_AsksForTheLobbyAgain()
        {
            OpenClient();
            _coord.Hud.Overlays.ShowArenaLobbyModal(true);
            _coord.FollowPortFeeds();
            _server.Pass(AnsweredMs);
            _server.Asked.Clear();
            _coord.FollowPortFeeds();
            _server.Pass(AnsweredMs);
            CollectionAssert.IsEmpty(_server.Asked, "it is on the screen already");
            _coord.Hud.GetComponentsInChildren<Transform>(true).Single(part => part.name == "OocArenaLobbyModal").GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "Btn_CLAIM BLUE TEAM SLOT (SIM TEAM BLUE)").onClick.Invoke();
            _coord.FollowPortFeeds();
            _server.Pass(AnsweredMs);
            Assert.IsTrue(_server.Asked.Any(ask => ask.Contains("\"simulator\"")), string.Join("\n", _server.Asked));
        }

        /// <summary>B-566: the fare that a traveler names shows in the window of the talk with them.</summary>
        [Test]
        public void TheWindowOfATalk_ShowsTheOffersOfThatPersonAlone()
        {
            OpenWithCrew();
            _coord.Hud.ShowDetailModal("NADIA OKAFOR-SATO", "Yes?", npcName: "Nadia Okafor-Sato");
            Offer("accept_fare", "hire_crew:#803");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(1, _coord.Hud.VisibleModalOfferCount);
            CollectionAssert.AreEqual(new[] { FareWhole + "Accept +300 cr" }, _coord.Hud.ModalOfferTextsForTests);
            AfterTheRowsCame();
            Assert.IsTrue(_coord.Hud.TriggerModalOfferButtonForTests(0));
            CollectionAssert.AreEqual(new[] { Fare }, _sent);
            // One desk knows of both places.
            CollectionAssert.AreEqual(new[] { FareWhole + "Sent", RookRow }, OfferTexts);
            Assert.IsFalse(_coord.Hud.ClickChatOfferForTests(0));
        }
    }
}
