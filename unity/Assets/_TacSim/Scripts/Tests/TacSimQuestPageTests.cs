using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Character;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The page of one quest: what it says in each state, the acts of its steps, and what follows a press.</summary>
    [TestFixture]
    internal sealed class TacSimQuestPageTests
    {
        private const string Tour = QuestFrames.Tour, FitOut = QuestFrames.FitOut, Exchange = "room.c07_exchange", Chandlery = "room.c08_chandlery", Registry = "room.c05_registry";
        private const string Rosalind = "#326", Ma = "#325", Readings = "quest.qureshi_first_readings";
        private readonly List<string> _sent = new List<string>();
        private readonly List<string> _ways = new List<string>();
        private GameObject _root;
        private TacSimQuestJournal _journal;
        private string _whyNot;

        private TacSimSidePanel Page => _journal.QuestPanel;
        private static string Key(string entry, string pack = Tour) => QuestFrames.KeyOf(pack, entry);

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Hud", typeof(RectTransform));
            ((RectTransform)_root.transform).sizeDelta = new Vector2(1600f, 900f);
            _journal = _root.AddComponent<TacSimQuestJournal>();
            _whyNot = null;
            _journal.BuildUi(_root.transform, null, null, () => _whyNot);
            _sent.Clear();
            _ways.Clear();
            _journal.OnCommandRequested += _sent.Add;
            _journal.OnWayfinderRoomRequested += (to, _) => _ways.Add(to);
            _journal.ObserveRoom("#110", Exchange);
            _journal.WayTo = entry => entry == Exchange ? TacSimWay.Here : entry.StartsWith("room.p", StringComparison.Ordinal) ? TacSimWay.At("Stickney Yards") : TacSimWay.Away(entry == Chandlery ? 1 : 2);
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
        }

        private MushQuestsPanel Show(JsonNode[] active = null, JsonNode[] available = null, JsonNode[] completed = null, string room = "#110")
        {
            var panel = MushProtocol.ParseQuestsPanel(QuestFrames.Frame(active, available, completed, room));
            _journal.ApplyQuestsPanel(panel);
            return panel;
        }

        private MushActiveQuest InHand(string entry, int recorded, int ready = 0, bool here = false, params string[] alsoMet) =>
            Show(new[] { QuestFrames.InHand(Tour, entry, recorded, ready, here, alsoMet) }).Active[0];

        private static JsonNode[] One(JsonNode row) => new[] { row };

        /// <summary>The client has recorded by itself what is met. Its own command is over, and none counts here.</summary>
        private void OpenRested(string npc)
        {
            QuestPageRig.Later(6f);
            _sent.Clear();
            Assert.IsTrue(_journal.OpenNpcQuestDialog(npc));
            _journal.FollowQuestPage();
            QuestPageRig.Later();
        }

        private bool Press(string label)
        {
            QuestPageRig.Later();
            return Page.Press(label);
        }

        private void Hears(string words) => Page.Page.Hear(TacSimLogLine.OfServer("error", words, words));
        private void Leaves(string command) => Page.Page.Sent(command);

        // ---- The states ---------------------------------------------------------------------------------------

        [Test]
        public void AnOfferSaysWhatItIs_AndHasNoDeclineForAStepOfTheTour()
        {
            Show(available: One(QuestFrames.Offer(Tour, FitOut)));
            _journal.OpenNpcQuestDialog(Rosalind);
            var head = Page.Page.Head;
            Assert.AreEqual((TacSimPanelAccent.Amber, TacSimMark.Offer, "Quest offered · guided tour, step 3 of 8", (3, 8, false)), (head.Accent, head.Mark, head.Kicker, head.Ticks.Value));
            Assert.AreEqual("Offered by Rosalind Qureshi-Mbeki · Turn in here", head.Line);
            Assert.AreEqual("Accept quest", _journal.DialogPrimaryLabelSnapshot);
            Assert.IsNotNull(Page.ButtonOf("Not now"));
            Assert.IsNull(Page.ButtonOf("Decline"));
            StringAssert.Contains("Optional. You can abandon and restart it at any time.", Page.Words);
            Assert.IsTrue(Page.Page.EndsWithRoom);
            Assert.AreEqual(Rosalind, Page.Page.PersonId);
            // None of its steps is the next one yet, and nobody pays before the quest is taken.
            Assert.IsNull(Page.ButtonOf("Buy license"));
            Assert.AreEqual(TacSimPanelFeeds.None, Page.Page.Feeds);

            Show(available: One(QuestFrames.Offer(Tour, QuestFrames.Metals)));
            _journal.OpenNpcQuestDialog("#318");
            Assert.AreEqual("Offered by Ilse Oduya-Brandt · Turn in to: Jonas Achterberg-Nkemelu", Page.Page.Head.Line);
        }

        // recorded, ready, the taker is here
        [TestCase(0, 0, true, "Amber", "InHand", "In hand · guided tour, step 3 of 8 · 0 of 4 recorded", "")]
        [TestCase(1, 1, true, "Amber", "InHand", "In hand · guided tour, step 3 of 8 · 1 of 4 recorded", "Verify and turn in")]
        [TestCase(1, 1, false, "Amber", "InHand", "In hand · guided tour, step 3 of 8 · 1 of 4 recorded", "Verify objective")]
        [TestCase(2, 2, true, "Green", "TurnIn", "Ready to turn in · guided tour, step 3 of 8", "Verify and turn in")]
        [TestCase(4, 0, true, "Green", "TurnIn", "Ready to turn in · guided tour, step 3 of 8", "Complete quest")]
        [TestCase(4, 0, false, "Green", "TurnIn", "Ready to turn in · guided tour, step 3 of 8", "")]
        public void AQuestInHandSaysHowFarItIs(int recorded, int ready, bool here, string accent, string mark, string kicker, string act)
        {
            var quest = InHand(FitOut, recorded, ready, here);
            _journal.OpenQuestDialogByKey(quest.Key);
            var head = Page.Page.Head;
            Assert.AreEqual((accent, mark, kicker), (head.Accent.ToString(), head.Mark.ToString(), head.Kicker));
            var primary = _journal.PrimaryAct(quest, null);
            Assert.AreEqual(act, primary?.Label ?? string.Empty);
            if (primary != null) Assert.AreEqual(accent == "Green" ? TacSimKitKind.Ready : TacSimKitKind.Normal, primary.Kind, "green only when all is met");
            Assert.IsFalse(Page.Page.EndsWithRoom, "a quest in hand goes with the player");
            Assert.AreEqual(here ? "From Rosalind Qureshi-Mbeki · Turn in here" : "From Rosalind Qureshi-Mbeki · Turn in to the same person", head.Line);
        }

        [Test]
        public void PaymentsThatAreNotReadYetMakeNothingReady()
        {
            var row = QuestFrames.InHand(Tour, FitOut, 4);
            row["ready_to_finish"] = JsonNode.FromBool(false);
            row["next_instructions"] = JsonNode.FromString("The payments are still read.");
            Show(One(row));
            _journal.OpenQuestDialogByKey(Key(FitOut));
            Assert.AreEqual((TacSimPanelAccent.Amber, "In hand · guided tour, step 3 of 8 · 4 of 4 recorded"), (Page.Page.Head.Accent, Page.Page.Head.Kicker));
            StringAssert.Contains("The payments are still read.", Page.Words);
        }

        [Test]
        public void ReadyWithTheTakerElsewhereSaysWhere()
        {
            var row = QuestFrames.InHand(Tour, QuestFrames.Metals, 2);
            row["next_room_entry"] = JsonNode.FromString("room.p07_receiving");
            row["next_room_name"] = JsonNode.FromString("Receiving Counter");
            Show(One(row));
            _journal.OpenQuestDialogByKey(Key(QuestFrames.Metals));
            StringAssert.Contains("Every step is recorded. Jonas Achterberg-Nkemelu takes this quest in: Receiving Counter, Stickney Yards.", Page.Words);
            Assert.IsNull(Page.ButtonOf("Show route"), "no walk leads to another port");
        }

        [Test]
        public void EveryQuestOfThePacksStandsWhole()
        {
            var faces = TacSimFonts.Files.Select(name => new FontFile(name)).ToArray();
            Page.LinesOf = (words, face, size, width) => words.Split('\n').Sum(paragraph =>
            {
                int lines = 1;
                float x = 0f, space = faces[(int)face].Width(" ", size);
                foreach (string word in paragraph.Split(' '))
                {
                    float wide = faces[(int)face].Width(word, size);
                    if (x > 0f && x + space + wide > width) (lines, x) = (lines + 1, wide);
                    else x += (x > 0f ? space : 0f) + wide;
                }
                return lines;
            });
            var all = QuestFrames.All.ToList();
            Assert.AreEqual(19, all.Count);
            foreach (var (pack, entry) in all)
            {
                var offer = Show(available: One(QuestFrames.Offer(pack, entry))).Available[0];
                _journal.OpenQuestDialogByKey(offer.Key);
                IsWhole(offer.Title, new[] { offer.Introduction, offer.RewardSummary }, offer.Checkpoints);
                var quest = Show(One(QuestFrames.InHand(pack, entry, 0))).Active[0];
                Press("What this is about");
                IsWhole(quest.Title, new[] { quest.Introduction, quest.RewardSummary }, quest.Checkpoints);
                var done = Show(completed: One(QuestFrames.Done(pack, entry))).Completed[0];
                Assert.AreEqual("Quest complete", Page.Page.Head.Kicker.Split('·')[0].Trim());
                IsWhole(done.Title, new[] { done.Completion, done.RewardSummary }, new List<MushQuestCheckpoint>());
            }
        }

        private void IsWhole(string title, string[] texts, List<MushQuestCheckpoint> steps)
        {
            foreach (var step in steps)
                if (!Page.Words.Contains(step.Instructions)) Assert.IsTrue(Press(step.Title), step.Title);
            Assert.AreEqual(title, Page.TitleText.text);
            foreach (string words in texts.Concat(steps.SelectMany(step => new[] { step.Title, step.Instructions }))) StringAssert.Contains(words, Page.Words);
            Assert.AreEqual(Page.FootPane.Height, Page.FootPane.Room, $"{title}: the foot stands");
            Assert.AreEqual(Page.Height, Page.FootPane.Top + Page.FootPane.Room);
            Assert.GreaterOrEqual(Page.Body.Room, 300f, title);
            float end = 0f;
            foreach (var row in Rows)
            {
                Assert.AreEqual(end, -row.anchoredPosition.y, 0.01f, "a row stands under the one before it");
                end += row.sizeDelta.y;
                foreach (var text in row.GetComponentsInChildren<Text>().Where(text => text.text.Length > 0 && text.transform.parent == row))
                    Assert.LessOrEqual(-text.rectTransform.offsetMin.y, row.sizeDelta.y + 0.01f, $"{title}: {text.text}");
            }
        }

        private IEnumerable<RectTransform> Rows => Page.Root.GetComponentsInChildren<RectTransform>().Where(part => part.parent != null && part.parent.name == "QuestSteps" && part.name.StartsWith("Step", StringComparison.Ordinal));

        // ---- The steps ----------------------------------------------------------------------------------------

        [Test]
        public void TheNextStepIsOpen_AndWhatThePlayerPicksStays()
        {
            var quest = InHand(FitOut, 0);
            _journal.OpenQuestDialogByKey(quest.Key);
            bool IsOpen(int step) => Page.Words.Contains(quest.Checkpoints[step].Instructions);
            Assert.AreEqual((true, false, false), (IsOpen(0), IsOpen(1), Page.Words.Contains(quest.Introduction)));
            Assert.IsTrue(Press("Lease a rig into your bay"));
            Assert.IsTrue(Press("What this is about"));
            Assert.IsTrue(Press("Get a prospecting license"));
            Assert.AreEqual((false, true, true), (IsOpen(0), IsOpen(1), Page.Words.Contains(quest.Introduction)));
            quest = InHand(FitOut, 0, alsoMet: "buy_propellant");
            Assert.AreEqual((false, true, true), (IsOpen(0), IsOpen(1), Page.Words.Contains(quest.Introduction)), "another frame came");
            InHand(FitOut, 2);
            Assert.IsTrue(IsOpen(2), "it is the next one now");
        }

        [Test]
        public void AStepHasOneWordForWhatIsDone()
        {
            var quest = InHand(FitOut, 1, alsoMet: "buy_propellant");
            QuestPageRig.Later(6f);
            CollectionAssert.AreEqual(new[] { TacSimStepState.Recorded, TacSimStepState.Next, TacSimStepState.Open, TacSimStepState.Ready }, _journal.RowsOf(quest).Select(row => row.State));
            _journal.OpenQuestDialogByKey(quest.Key);
            CollectionAssert.AreEqual(new[] { "Recorded", "Ready" }, Page.Words.Split('\n').Where(line => line is "Recorded" or "Ready" or "Done" or "Met"));
        }

        // The kind, the room of the step, where the player stands, and the act.
        [TestCase("coop_enrolment", Registry, Registry, "Enroll a ship")]
        [TestCase("coop_enrolment", Registry, Exchange, "Show route")]
        [TestCase("ship_refit", Registry, Registry, "Open yard")]
        [TestCase("market_purchase", Chandlery, Chandlery, "Open shop")]
        [TestCase("market_purchase", Chandlery, Exchange, "Show route")]
        [TestCase("market_sale", Exchange, Exchange, "Sell here")]
        [TestCase("works_order", Chandlery, Chandlery, "Open works")]
        [TestCase("rig_aboard", Registry, Exchange, "Show route")]
        [TestCase("contact", Exchange, Exchange, null)]
        [TestCase("passenger", Exchange, Exchange, null)]
        [TestCase("paid_passage", Chandlery, Exchange, "Show route")]
        [TestCase("survey_commission", Exchange, Exchange, null)]
        [TestCase("survey", Exchange, Exchange, null)]
        [TestCase("a_kind_of_a_later_server", Chandlery, Exchange, "Show route")]
        [TestCase("market_sale", "room.p08_exchange", Exchange, null)]
        public void TheActOfAStepGoesByItsKind(string kind, string room, string stands, string label)
        {
            _journal.ObserveRoom("#1", stands);
            _journal.WayTo = entry => entry == stands ? TacSimWay.Here : entry.StartsWith("room.p", StringComparison.Ordinal) ? TacSimWay.At("Stickney Yards") : TacSimWay.Away(1);
            var quest = Show(One(JsonNode.Parse($@"{{""key"":""q"",""title"":""Buy and sell the license"",""next_room_entry"":""{room}"",""checkpoints"":[{{""id"":""do"",""title"":""Buy a license, sell the ore, open the yard"",
                ""instructions"":""+coop/enroll +market/sell +license/buy"",""room_entry"":""{room}"",""room_name"":""A room"",""objective"":{{""kind"":""{kind}"",""commodity"":""metals"",""quantity"":5}}}}]}}"))).Active[0];
            var act = _journal.RowsOf(quest).Single().Act;
            Assert.AreEqual(label, act?.Label);
            if (act != null) Assert.AreEqual(TacSimKitKind.Quest, act.Kind, "it is the next step");
        }

        [Test]
        public void OnlyOneActOfThePageIsAmber()
        {
            foreach (var (pack, entry) in QuestFrames.All)
                for (int recorded = 0; ; recorded++)
                {
                    var row = QuestFrames.InHand(pack, entry, recorded, isTakerHere: true);
                    int steps = row["checkpoints"].Count;
                    var quest = Show(One(row)).Active[0];
                    int amber = _journal.RowsOf(quest).Count(step => step.Act?.Kind == TacSimKitKind.Quest) + (_journal.PrimaryAct(quest, null)?.Kind == TacSimKitKind.Quest ? 1 : 0);
                    Assert.LessOrEqual(amber, 1, $"{entry} {recorded}");
                    if (recorded == steps) break;
                }
        }

        [Test]
        public void ThePlaceOfAStepShowsTheWay_AndTheQuestIsTracked()
        {
            Show(new[] { QuestFrames.InHand(Tour, QuestFrames.Metals, 0), QuestFrames.InHand(QuestFrames.First, QuestFrames.Table, 0) });
            _journal.TrackQuest(Key(QuestFrames.Metals));
            _journal.OpenQuestDialogByKey(Key(QuestFrames.Table, QuestFrames.First));
            StringAssert.Contains("The Slack Line\n· 2 rooms away", Page.Words);
            Assert.IsTrue(Press("The Slack Line"));
            Assert.AreEqual(("room.c10_slack_line", Key(QuestFrames.Table, QuestFrames.First), false), (_ways.Single(), _journal.TrackedQuestKey, _journal.IsQuestDialogOpen));

            _journal.OpenQuestDialogByKey(Key(QuestFrames.Metals));
            StringAssert.Contains("Kasei Receiving Office, Stickney Yards", Page.Words);
            Assert.IsFalse(Press("Kasei Receiving Office, Stickney Yards"), "no walk leads there");
            StringAssert.Contains("Exchange Hall\n· you are here", Page.Words);
        }

        [Test]
        public void ARoomThatIsPressedIsMeantItself_AndShowRouteIsTheWayOfTheTrackedQuest()
        {
            var asked = new List<(string, bool)>();
            _journal.OnWayfinderRoomRequested += (room, isNext) => asked.Add((room, isNext));
            _journal.ObserveRoom("#1", Registry);
            _journal.WayTo = _ => TacSimWay.Away(2);
            // The tracked quest and a step of the offer name the Exchange. For the tracked one the way begins with a flight.
            Show(new[] { QuestFrames.InHand(Tour, QuestFrames.Mining, 0), QuestFrames.InHand(QuestFrames.First, QuestFrames.Table, 0) }, One(QuestFrames.Offer(QuestFrames.Port, QuestFrames.Movers)));
            Assert.AreEqual(Key(QuestFrames.Mining), _journal.TrackedQuestKey);
            _journal.OpenQuestDialogByKey(Key(QuestFrames.Movers, QuestFrames.Port));
            Assert.IsTrue(Press("Exchange Hall"));
            Assert.AreEqual((Exchange, false), asked.Single());
            _journal.OpenQuestDialogByKey(Key(QuestFrames.Table, QuestFrames.First));
            Assert.IsTrue(Press("Show route"));
            Assert.AreEqual(("room.c10_slack_line", true), asked.Last());
            _journal.TriggerTrackerWayfinder();
            Assert.AreEqual(("room.c10_slack_line", true), asked.Last());
            _journal.TriggerWayfinderToRoom(Chandlery);
            Assert.AreEqual((Chandlery, false), asked.Last());
            // The room of a step of the tracked quest is meant itself too.
            Show(One(QuestFrames.InHand(QuestFrames.Port, QuestFrames.Movers, 0)));
            _journal.OpenQuestDialogByKey(Key(QuestFrames.Movers, QuestFrames.Port));
            Assert.IsTrue(Press("Exchange Hall"));
            Assert.AreEqual((Exchange, false), asked.Last());
        }

        [Test]
        public void AStepThatIsRecordedMovesTheNextButton_AndASecondClickGoesToNothing()
        {
            var room = new List<string>();
            JsonNode Row(int recorded) => QuestFrames.InHand(QuestFrames.Port, QuestFrames.Movers, recorded);
            _journal.ObserveRoom("#1", "room.c03_arrivals");
            _journal.WayTo = _ => TacSimWay.Away(1);
            _journal.OnWayfinderRoomRequested += (to, _) => room.Add(to);
            Show(One(Row(0)));
            _journal.OpenQuestDialogByKey(Key(QuestFrames.Movers, QuestFrames.Port));
            QuestPageRig.Later();
            Page.Redraw();
            Assert.IsFalse(Page.Desk.IsHeld);
            Show(One(Row(1)));
            Assert.IsTrue(Page.Desk.IsHeld, "the act of the second step lies where the first one was, or near it");
            Page.Press("Show route");
            CollectionAssert.IsEmpty(room);
        }

        // ---- To take it, to turn it down, to give it up ---------------------------------------------------------

        [Test]
        public void AcceptKeepsThePageUntilTheServerHasTheQuest()
        {
            Show(available: One(QuestFrames.Offer(Tour, FitOut)));
            _journal.OpenNpcQuestDialog(Rosalind);
            Page.Press("Accept quest");
            CollectionAssert.IsEmpty(_sent, "the click that opened it does not accept");
            Assert.IsTrue(Press("Accept quest"));
            CollectionAssert.AreEqual(new[] { $"+quest/accept {Rosalind}=1.{FitOut}" }, _sent);
            Assert.AreEqual((true, "Sent"), (_journal.IsQuestDialogOpen, _journal.DialogPrimaryLabelSnapshot));
            Press("Accept quest");
            Assert.AreEqual(1, _sent.Count);
            Show(available: One(QuestFrames.Offer(Tour, FitOut)));
            Assert.IsTrue(_journal.IsQuestDialogOpen, "a frame for another reason is no answer");
            InHand(FitOut, 0);
            Assert.IsFalse(_journal.IsQuestDialogOpen);
            Assert.IsTrue(_journal.IsOnHud(Key(FitOut)));
        }

        [Test]
        public void ARefusalStandsOverTheButton_AndSilenceSaysSo()
        {
            const string words = "This offer expired or its terms changed. Ask for a fresh +quest/offer.";
            Show(available: One(QuestFrames.Offer(Tour, FitOut)));
            _journal.OpenNpcQuestDialog(Rosalind);
            Press("Accept quest");
            Leaves(_sent.Single());
            Hears(words);
            StringAssert.Contains(words, Page.Words);
            Assert.Less(Page.Words.IndexOf(words, StringComparison.Ordinal), Page.Words.LastIndexOf("Accept quest", StringComparison.Ordinal));
            Assert.AreEqual("Accept quest", _journal.DialogPrimaryLabelSnapshot);

            Press("Accept quest");
            StringAssert.DoesNotContain(words, Page.Words);
            Assert.AreEqual(2, _sent.Count);
            QuestPageRig.Later(5.1f);
            _journal.FollowQuestPage();
            StringAssert.Contains("No answer from the game.", Page.Words);
            Assert.AreEqual("Try again", _journal.DialogPrimaryLabelSnapshot);
            Assert.IsTrue(Press("Try again"));
            Assert.AreEqual(3, _sent.Count);
            InHand(FitOut, 0);
            Assert.IsFalse(_journal.IsQuestDialogOpen);
        }

        [TestCase(true, "You can take it again at any time.")]
        [TestCase(false, "This is for good.")]
        public void ToGiveAQuestUpSaysWhetherItIsForGood(bool again, string words)
        {
            var row = QuestFrames.InHand(Tour, FitOut, 0);
            row["allow_restart"] = JsonNode.FromBool(again);
            Show(One(row));
            _journal.OpenQuestDialogByKey(Key(FitOut));
            Assert.AreEqual(again, Page.Words.Contains("Optional. You can abandon and restart it at any time."));
            Assert.IsTrue(Press("Abandon quest"));
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual("Confirm abandon", _journal.DialogAbandonLabelSnapshot);
            StringAssert.Contains($"Press again to send: abandons Fit Out for the Surface. {words}", Page.Words);

            // A count that changes is not another quest.
            row["checkpoints"][3]["live_ready"] = JsonNode.FromBool(true);
            Show(One(row));
            Assert.AreEqual("Confirm abandon", _journal.DialogAbandonLabelSnapshot);
            Press("Abandon quest");
            CollectionAssert.AreEqual(new[] { $"+quest/abandon {Rosalind}={Key(FitOut)}" }, _sent);
            Assert.IsTrue(_journal.IsQuestDialogOpen);
            Show();
            Assert.IsFalse(_journal.IsQuestDialogOpen);
        }

        [Test]
        public void DeclineIsForGood_AndIsThereOnlyThen()
        {
            Show(available: One(QuestFrames.Offer(QuestFrames.First, QuestFrames.Table)));
            _journal.OpenNpcQuestDialog(Ma);
            Press("Decline");
            StringAssert.Contains("Press again to send: declines Someone at the next table. This is for good.", Page.Words);
            // The offer has another token by now, and that is another act.
            var again = QuestFrames.Offer(QuestFrames.First, QuestFrames.Table);
            again["decline_cmd"] = JsonNode.FromString("+quest/decline #325=2.table");
            Show(available: One(again));
            Assert.AreEqual("Decline", _journal.DialogAbandonLabelSnapshot);
            Press("Decline");
            Press("Decline");
            CollectionAssert.AreEqual(new[] { "+quest/decline #325=2.table" }, _sent);
            Show();
            Assert.IsFalse(_journal.IsQuestDialogOpen);
        }

        // ---- To have it checked, and what follows ---------------------------------------------------------------

        [Test]
        public void OnePressChecksAllSteps_AndHandsTheQuestIn_AndTheNextOneOpensWithTheClosingWords()
        {
            InHand(FitOut, 2, 1, true);
            OpenRested(Rosalind);
            Assert.IsTrue(Press("Verify and turn in"));
            string check = $"+quest/check {Rosalind}={Key(FitOut)}", finish = $"+quest/finish {Rosalind}={Key(FitOut)}";
            CollectionAssert.AreEqual(new[] { check }, _sent);
            Assert.AreEqual("Checking with Rosalind Qureshi-Mbeki, step 3 of 4...", _journal.DialogPrimaryLabelSnapshot);
            Assert.AreEqual(TacSimStepState.Checking, _journal.RowsOf(_journal.LatestPanel.Active[0])[2].State);
            StringAssert.Contains("Checking...", Page.Words);

            InHand(FitOut, 2, 1, true);
            Assert.AreEqual(1, _sent.Count, "no step more is recorded, so nobody has answered");
            InHand(FitOut, 3, 1, true);
            InHand(FitOut, 4, 0, true);
            CollectionAssert.AreEqual(new[] { check, check, finish }, _sent);
            Assert.AreEqual((true, "Turning in..."), (_journal.IsQuestDialogOpen, _journal.DialogPrimaryLabelSnapshot));

            Show(available: One(QuestFrames.Offer(Tour, QuestFrames.Mining)), completed: One(QuestFrames.Done(Tour, FitOut)));
            Assert.AreEqual((Key(QuestFrames.Mining), "Accept quest"), (_journal.DialogQuestKey, _journal.DialogPrimaryLabelSnapshot));
            string closing = _journal.LatestPanel.Completed[0].Completion;
            StringAssert.Contains(closing, Page.Words);
            Page.Press("Accept quest");
            Assert.AreEqual(3, _sent.Count, "a double click on the act before accepts nothing");

            _journal.CloseQuestDialog();
            _journal.OpenNpcQuestDialog(Rosalind);
            StringAssert.DoesNotContain(closing, Page.Words);
        }

        [Test]
        public void WhatTheClientAsksByItselfIsNotAskedTwice()
        {
            InHand(FitOut, 2, 1, true);
            Assert.AreEqual(1, _sent.Count, "it records what is met by itself");
            _journal.OpenNpcQuestDialog(Rosalind);
            StringAssert.Contains("Checking...", Page.Words);
            Assert.IsTrue(Press("Verify and turn in"));
            Assert.AreEqual(1, _sent.Count);
            Hears("You are deployed. Record this step when you are back.");
            StringAssert.Contains("You are deployed. Record this step when you are back.", Page.Words);
            StringAssert.DoesNotContain("Checking...", Page.Words);
            Assert.IsTrue(Press("Verify and turn in"));
            Assert.AreEqual(2, _sent.Count);
        }

        [Test]
        public void ARefusedCheckHandsNothingInLater()
        {
            InHand(FitOut, 2, 2, true);
            OpenRested(Rosalind);
            Press("Verify and turn in");
            Leaves(_sent.Single());
            Hears("The original payments are unavailable or were reversed.");
            InHand(FitOut, 4, 0, true);
            Assert.AreEqual(1, _sent.Count);
            Assert.AreEqual("Complete quest", _journal.DialogPrimaryLabelSnapshot);
        }

        [Test]
        public void ToCloseThePageEndsWhatWouldFollow()
        {
            InHand(FitOut, 3, 1, true);
            OpenRested(Rosalind);
            Press("Verify and turn in");
            _journal.CloseQuestDialog();
            InHand(FitOut, 4, 0, true);
            Assert.AreEqual(1, _sent.Count);
            Assert.AreEqual(string.Empty, _journal.PendingAutoFinishQuestKey);
        }

        [Test]
        public void ALostConnectionEndsIt()
        {
            InHand(FitOut, 3, 1, true);
            OpenRested(Rosalind);
            Press("Verify and turn in");
            _whyNot = "Reconnecting. Nothing can be sent now.";
            _journal.FollowQuestPage();
            StringAssert.Contains(_whyNot, Page.Words);
            StringAssert.DoesNotContain("Checking", Page.Words);
            Assert.IsFalse(Page.ButtonOf("Verify and turn in").interactable);
            _whyNot = null;
            InHand(FitOut, 4, 0, true);
            Assert.AreEqual(1, _sent.Count);
            Assert.IsTrue(_journal.IsQuestDialogOpen);
        }

        [Test]
        public void WithoutANextQuestTheClosingWordsHaveACardOfTheirOwn()
        {
            var row = QuestFrames.InHand(Tour, QuestFrames.Return, 1, isTakerHere: true);
            Show(One(row), completed: QuestFrames.TourUpTo(7));
            OpenRested("#318");
            Assert.IsTrue(Press("Complete quest"));
            Show(completed: QuestFrames.TourUpTo(8));
            var head = Page.Page.Head;
            Assert.AreEqual((TacSimPanelAccent.Green, true, "Quest complete · guided tour, 8 of 8", (8, 8, true), "Taken in by Ilse Oduya-Brandt"), (head.Accent, head.IsDone, head.Kicker, head.Ticks.Value, head.Line));
            StringAssert.Contains(_journal.LatestPanel.Completed[0].Completion, Page.Words);
            _sent.Clear();
            Assert.IsTrue(Press("Jobs board"));
            CollectionAssert.AreEqual(new[] { "+market/jobs" }, _sent);
        }

        [Test]
        public void ACommandThatIsTypedBringsTheClosingWordsToo_ButNotOverTheJournal([Values] bool journal)
        {
            InHand(FitOut, 4, 0, true);
            if (journal) _journal.SetOpen(true);
            _journal.NoteSent($"+quest/finish {Rosalind}={Key(FitOut)}");
            Show(available: One(QuestFrames.Offer(Tour, QuestFrames.Mining)), completed: One(QuestFrames.Done(Tour, FitOut)));
            Assert.AreEqual(!journal, _journal.IsQuestDialogOpen);
            // The words are kept for the next page of this person.
            _journal.OpenNpcQuestDialog(Rosalind);
            StringAssert.Contains(_journal.LatestPanel.Completed[0].Completion, Page.Words);
        }

        [Test]
        public void TheOfferComesWithTheClosingWords_AndNotAnotherQuestThatIsReadyToo()
        {
            // The page of the offer says them, and the quest that is ready stands behind it.
            JsonNode side = QuestFrames.InHand(QuestFrames.First, Readings, 2, isTakerHere: true);
            Show(new[] { QuestFrames.InHand(Tour, QuestFrames.Refit, 1, isTakerHere: true), side });
            string finish = _journal.LatestPanel.Active[0].FinishCmd;
            Assert.IsTrue(_journal.OpenNpcQuestDialog(Rosalind, Key(QuestFrames.Refit)));
            Assert.IsTrue(Press("Complete quest"));
            CollectionAssert.AreEqual(new[] { finish }, _sent);
            Show(One(side), One(QuestFrames.Offer(Tour, FitOut)), One(QuestFrames.Done(Tour, QuestFrames.Refit)));
            string closing = _journal.LatestPanel.Completed[0].Completion;
            Assert.AreEqual((Key(FitOut), "Quest 2 of 2"), (_journal.DialogQuestKey, _journal.DialogCycleLabelSnapshot));
            StringAssert.Contains(closing, Page.Words);
            Assert.IsTrue(Press("Quest 2 of 2"));
            Assert.AreEqual((Key(Readings, QuestFrames.First), "Complete quest"), (_journal.DialogQuestKey, _journal.DialogPrimaryLabelSnapshot));
            StringAssert.DoesNotContain(closing, Page.Words, "they stand there once");
        }

        [Test]
        public void TheNextPageOfThePersonSaysTheClosingWords_AlsoWhenItIsOfAQuestInHand()
        {
            JsonNode side = QuestFrames.InHand(QuestFrames.First, Readings, 2, isTakerHere: true);
            Show(new[] { QuestFrames.InHand(Tour, QuestFrames.Refit, 1, isTakerHere: true), side });
            _journal.SetOpen(true);
            _journal.NoteSent(_journal.LatestPanel.Active[0].FinishCmd);
            Show(One(side), One(QuestFrames.Offer(Tour, FitOut)), One(QuestFrames.Done(Tour, QuestFrames.Refit)));
            Assert.IsFalse(_journal.IsQuestDialogOpen, "the Journal is open");
            string closing = _journal.LatestPanel.Completed[0].Completion;
            _journal.OpenNpcQuestDialog(Ma, Key(Readings, QuestFrames.First));
            StringAssert.DoesNotContain(closing, Page.Words, "somebody else said them");
            _journal.OpenNpcQuestDialog(Rosalind);
            Assert.AreEqual(Key(Readings, QuestFrames.First), _journal.DialogQuestKey, "what is ready comes first when the player asks");
            StringAssert.StartsWith(closing, Page.Words.Substring(Page.Words.IndexOf(closing, StringComparison.Ordinal)));
            Assert.Less(Page.Words.IndexOf(closing, StringComparison.Ordinal), Page.Words.IndexOf(_journal.LatestPanel.Active[0].Checkpoints[0].Title, StringComparison.Ordinal));
        }

        [TestCase(1, "1 more quest")]
        [TestCase(2, "2 more quests")]
        public void ThePageOfAQuestThatIsOverLeadsToTheOthersOfThePerson(int others, string label)
        {
            var left = new[] { QuestFrames.InHand(QuestFrames.Port, QuestFrames.Movers, 2, isTakerHere: true), QuestFrames.InHand(Tour, FitOut, 0) }.Take(others).ToArray();
            foreach (var row in left) row["turn_in_id"] = JsonNode.FromString(Ma);
            Show(left.Prepend(QuestFrames.InHand(QuestFrames.First, QuestFrames.Table, 1, isTakerHere: true)).ToArray());
            _journal.NoteSent(_journal.LatestPanel.Active[0].FinishCmd);
            Show(left, completed: One(QuestFrames.Done(QuestFrames.First, QuestFrames.Table)));
            Assert.AreEqual(("Quest complete", label, false), (Page.Page.Head.Kicker, _journal.DialogCycleLabelSnapshot, _journal.IsPageOfOpenQuest));
            Assert.IsTrue(Press(label));
            Assert.AreEqual((Key(QuestFrames.Movers, QuestFrames.Port), true), (_journal.DialogQuestKey, _journal.IsPageOfOpenQuest));
        }

        // ---- Which quest, and from where ------------------------------------------------------------------------

        [Test]
        public void AQuestThatIsGoneSaysSo()
        {
            Assert.IsFalse(_journal.OpenQuestDialogByKey("any"), "there is no feed yet");
            var quest = InHand(FitOut, 0);
            _journal.OpenQuestDialogByKey(quest.Key);
            Show();
            StringAssert.Contains("This quest is no longer open.", Page.Words);
            Assert.AreEqual((quest.Title, string.Empty), (Page.TitleText.text, _journal.DialogPrimaryLabelSnapshot));
            StringAssert.DoesNotContain(quest.Checkpoints[0].Title, Page.Words);
            Assert.IsTrue(Press("Close this page"));
            Assert.IsFalse(_journal.IsQuestDialogOpen);

            // An offer is not gone because the player walked out of its room.
            Show(available: One(QuestFrames.Offer(Tour, FitOut)));
            _journal.OpenNpcQuestDialog(Rosalind);
            Show(room: "#111");
            Assert.IsFalse(_journal.IsQuestDialogOpen);
        }

        [Test]
        public void ThePillGoesRoundTheQuestsOfThePerson()
        {
            Show(available: new[] { QuestFrames.Offer(QuestFrames.First, QuestFrames.Table), QuestFrames.Offer(QuestFrames.Port, QuestFrames.Movers) });
            _journal.OpenNpcQuestDialog(Ma);
            Assert.AreEqual("Quest 1 of 2", _journal.DialogCycleLabelSnapshot);
            Assert.IsTrue(Press("Quest 1 of 2"));
            Assert.AreEqual(("Quest 2 of 2", Key(QuestFrames.Movers, QuestFrames.Port)), (_journal.DialogCycleLabelSnapshot, _journal.DialogQuestKey));
            Page.Press("Accept quest");
            CollectionAssert.IsEmpty(_sent, "the button lies where the one of the other quest was");
        }

        [Test]
        public void ThePageLeadsBackToTheJournalThatOpenedIt()
        {
            InHand(FitOut, 0);
            _journal.SetOpen(true);
            Assert.IsTrue(_journal.OpenQuestFromJournal(Key(FitOut)));
            Assert.AreEqual((false, true), (_journal.IsOpen, _journal.IsQuestDialogOpen));
            Assert.IsTrue(Press("Journal"));
            Assert.AreEqual((true, false), (_journal.IsOpen, _journal.IsQuestDialogOpen));
            _journal.OpenQuestDialogByKey(Key(FitOut));
            Assert.IsNull(Page.Page.Head.BackTo);
        }

        [Test]
        public void TheShopsStandThereWhileTheirKeeperIsHere()
        {
            var opened = new List<string>();
            _journal.OnOpenShopRequested += shop => opened.Add(shop.Name);
            _journal.ShopsOfKeeper = npc => npc != Rosalind ? new List<TacSimShop>() : new[] { "Ice and fuel", "Rounds and decoys", "Registry & Co-op Desk" }.Select(name => new TacSimShop { Id = name, Name = name }).ToList();
            InHand(FitOut, 0);
            _journal.OpenNpcQuestDialog(Rosalind);
            var foot = new List<string>();
            Page.FootPane.Column.Say(foot);
            CollectionAssert.IsSubsetOf(new[] { "Open shop: Ice and fuel", "Open shop: Rounds and decoys" }, foot);
            CollectionAssert.DoesNotContain(foot, "Open shop: Registry & Co-op Desk");
            StringAssert.Contains("Open shop: Registry & Co-op Desk", Page.Words, "the third one stands at the end of the page");

            _journal.ObserveRoom("#108", Chandlery);
            _journal.FollowQuestPage();
            Assert.IsTrue(_journal.IsQuestDialogOpen);
            StringAssert.DoesNotContain("Open shop: Ice", Page.Words);
            _journal.ObserveRoom("#110", Exchange);
            _journal.FollowQuestPage();
            Assert.IsTrue(Press("Open shop: Ice and fuel"));
            Assert.AreEqual((false, "Ice and fuel"), (_journal.IsQuestDialogOpen, opened.Single()));
        }

        [Test]
        public void NothingOfThePageStaysForAnotherCharacter()
        {
            var quest = InHand(FitOut, 4, 0, true);
            OpenRested(Rosalind);
            Press("What this is about");
            Press("Complete quest");
            _journal.ResetSessionState();
            Assert.IsFalse(_journal.IsQuestDialogOpen);
            Show(available: One(QuestFrames.Offer(Tour, QuestFrames.Mining)), completed: One(QuestFrames.Done(Tour, FitOut)));
            Assert.IsFalse(_journal.IsQuestDialogOpen, "nothing follows the press of the other one");
            _journal.OpenNpcQuestDialog(Rosalind);
            StringAssert.DoesNotContain(_journal.LatestPanel.Completed[0].Completion, Page.Words);
            InHand(FitOut, 0);
            _journal.OpenQuestDialogByKey(Key(FitOut));
            StringAssert.DoesNotContain(quest.Introduction, Page.Words);
        }

        [Test]
        public void MissingWordsLeaveNoHoles()
        {
            Show(One(JsonNode.Parse(@"{""key"":""q"",""checkpoints"":[{""id"":""a"",""room_entry"":""room.c08_chandlery""},{""id"":""b""}]}")), One(JsonNode.Parse(@"{""key"":""o""}")));
            _journal.OpenQuestDialogByKey("q");
            Assert.AreEqual(("In hand · 0 of 2 recorded", ""), (Page.Page.Head.Kicker, Page.Page.Head.Line));
            Assert.IsNull(Page.ButtonOf("Abandon quest"));
            _journal.OpenQuestDialogByKey("o");
            Assert.IsFalse(Page.ButtonOf("Accept quest").interactable);
            StringAssert.Contains("The server did not say which one it is.", Page.Words);
        }

        // ---- In the client --------------------------------------------------------------------------------------

        private static void With(string id, Action<ScreenStage, TacSimSidePanel> check)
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
            check(stage, stage.Hud.QuestJournal.QuestPanel);
        }

        [Test]
        public void TheLicenseIsBoughtFromItsStep_OnceUntilItsSectionIsRead() => With("quests-in-hand", (stage, page) =>
        {
            StringAssert.Contains("2,500 cr", page.Words);
            StringAssert.Contains("1,400 cr\n+ 5,000 cr deposit", page.Words);
            StringAssert.Contains("In all, 5,000 cr of it a deposit that you get back 9,000 cr", page.Words);
            StringAssert.Contains("Your balance 25,000 cr", page.Words);
            int Bought() => stage.Server.Commands.Count(command => command == "+license/buy go");
            Assert.IsTrue(page.Press("Buy license"));
            StringAssert.Contains("Press again to send: pays 2,500 cr for 7 days (168 game days) of the prospecting license", page.Words);
            stage.Pass(10);
            Assert.AreEqual(0, Bought());
            stage.Server.Silent = true;
            ScreenStage.AMoment();
            Assert.IsTrue(page.Press("Buy license"));
            stage.Pass(100);
            Assert.AreEqual(1, Bought());
            for (int i = 0; i < 8; i++) ScreenStage.AMoment();
            stage.Pass(100);
            stage.Hud.QuestJournal.FollowQuestPage();
            Assert.IsFalse(page.ButtonOf("Buy license").interactable, "a server that is slow is not paid twice");

            stage.Tell("sys", QuestFrames.Refusal("The Registry is closed."));
            stage.Pass(10);
        });

        [Test]
        public void ARefusedPurchaseSaysSoInItsRow() => With("quests-in-hand", (stage, page) =>
        {
            page.Press("Lease rig");
            ScreenStage.AMoment();
            page.Press("Lease rig");
            stage.Server.Silent = true;
            stage.Pass(100);
            CollectionAssert.Contains(stage.Server.Commands, "+tv/lease go");
            stage.Tell("sys", QuestFrames.Refusal("Occator has no rig for you today."));
            stage.Pass(10);
            StringAssert.Contains("Occator has no rig for you today.", page.Words);
            Assert.IsTrue(page.ButtonOf("Lease rig").interactable);
        });

        [Test]
        public void TheRigThatComesBackIsTheAnswer() => With("quests-recover-rig", (stage, page) =>
        {
            Assert.AreEqual((TacSimPanelAccent.Red, "Recover rig first · guided tour, step 4 of 8"), (page.Page.Head.Accent, page.Page.Head.Kicker));
            StringAssert.Contains("Recover rig first. The ore is still in the rig's hopper: carbon ore 0 of 1 t in the hold.", page.Words);
            StringAssert.DoesNotContain("Exchange Hall", string.Join("\n", page.Words.Split('\n').Where(line => line.Length < 40)), "the feed does not say at which site");
            Assert.IsTrue(page.Press("Recover rig"));
            stage.Pass(10);
            CollectionAssert.Contains(stage.Server.Commands, "+tv/1 recover go");
            stage.Push("tv.status", RecordedPortServer.RigProgressStatus(1, "out", @"{""kind"":""recover"",""started_ic"":10560,""due_ic"":11040}", hull: 200));
            stage.Pass(10);
            page.Redraw();
            Assert.IsFalse(page.ButtonOf("Recover rig").interactable);
            StringAssert.Contains("Coming back to the bay", page.Words);
        });

        [TestCase("nothing", true)]
        [TestCase("a window", false)]
        [TestCase("a hidden HUD", false)]
        [TestCase("at the helm", false)]
        public void TheNextQuestOpensByItselfOnlyWhileThePlayerWalksWithNothingOpen(string over, bool opens) => With("main-log", (stage, page) =>
        {
            stage.Push("tacsim.quests", QuestFrames.Frame(new[] { QuestFrames.InHand(Tour, FitOut, 4, isTakerHere: true) }));
            stage.Pass(10);
            if (over == "a window") stage.Hud.CommandPalette.SetOpen(true);
            if (over == "a hidden HUD") stage.Hud.DisplayOptions.ToggleCinematicHudMode();
            stage.Game.ExecutePlayerCommand($"+quest/finish {Rosalind}={Key(FitOut)}");
            if (over == "at the helm") stage.Hud.Stage = TacSimActiveStage.ShipHelmSeated;
            stage.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(QuestFrames.Frame(null, new[] { QuestFrames.Offer(Tour, QuestFrames.Mining) }, new[] { QuestFrames.Done(Tour, FitOut) })));
            Assert.AreEqual(opens, page.IsOpen);
            if (over == "a hidden HUD") stage.Hud.DisplayOptions.ToggleCinematicHudMode();
        });

        /// <summary>Nothing has to be bought for the flight.</summary>
        private static void Stock(ScreenStage stage, string venue = "ceres") => stage.Game.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":""" + venue + @""",""aboard_docked_port"":""ceres"",""listings"":[],
            ""ship"":{""hull_id"":""#411"",""unit"":""tacsim.unit.dray_p"",""docked"":true,""port"":""ceres"",
            ""stowage"":{""cargo_kg"":0,""cargo_limit_kg"":86000,""tank_kg"":75000,""tank_limit_kg"":80000,""stores_days"":90,""stores_limit_days"":120,""items"":[]}}}"));

        /// <summary>The prompt gives way in the first frame, and stands in its new place in the next.</summary>
        private static void Frame(TacSimHudController hud)
        {
            for (int i = 0; i < 2; i++) typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(hud, null);
        }

        private static void Quests(ScreenStage stage, JsonNode[] active = null, JsonNode[] available = null, JsonNode[] completed = null)
        {
            stage.Push("tacsim.quests", QuestFrames.Frame(active, available, completed));
            stage.Pass(100);
            ScreenStage.AMoment();
        }

        [Test]
        public void TheRoomOfAStepLeadsThere_AlsoWhileTheTrackedQuestWaitsForAFlight() => With("main-log", (stage, page) =>
        {
            var journal = stage.Hud.QuestJournal;
            var mining = QuestFrames.InHand(Tour, QuestFrames.Mining, 0);
            Stock(stage);
            Quests(stage, One(mining), One(QuestFrames.Offer(QuestFrames.Port, QuestFrames.Movers)));
            Assert.IsTrue(journal.NeedsSurfaceExpeditionBoarding());
            Assert.IsTrue(journal.OpenNpcQuestDialog(Ma));
            ScreenStage.AMoment();
            Assert.IsTrue(page.Press("Co-op Chandlery"));
            Assert.AreEqual((Chandlery, false), (stage.Game.Wayfinder.TargetId, page.IsOpen));
            // The tracked quest itself still begins with the way to the ship.
            Assert.IsTrue(journal.TriggerTrackerWayfinder());
            Assert.AreEqual("room.c01_berth_gallery", stage.Game.Wayfinder.TargetId);
        });

        [Test]
        public void TheJournalAndTheFinishedPageLeadToTheNextPersonOfTheTour_AlsoWhileASurveyIsTracked() => With("main-log", (stage, page) =>
        {
            var journal = stage.Hud.QuestJournal;
            Stock(stage);
            Quests(stage, One(QuestFrames.InHand(QuestFrames.First, Readings, 0)), completed: One(QuestFrames.Done(Tour, QuestFrames.Papers)));
            journal.TrackQuest(Key(Readings, QuestFrames.First));
            Assert.IsTrue(journal.NeedsSurfaceExpeditionBoarding());
            journal.SetOpen(true);
            ScreenStage.AMoment();
            Assert.IsTrue(stage.Hud.Panels.Shown.Press("Show route"));
            Assert.AreEqual(Registry, stage.Game.Wayfinder.TargetId);
            Assert.IsTrue(journal.TriggerTrackerWayfinder());
            Assert.AreEqual("room.c01_berth_gallery", stage.Game.Wayfinder.TargetId);
            Assert.IsTrue(journal.OpenQuestDialogByKey(Key(QuestFrames.Papers)));
            ScreenStage.AMoment();
            Assert.IsTrue(page.Press("Show route"));
            Assert.AreEqual(Registry, stage.Game.Wayfinder.TargetId);
        });

        [Test]
        public void AboardTheRoomOfAStepLeadsToTheAirlock() => With("main-bridge", (stage, page) =>
        {
            var journal = stage.Hud.QuestJournal;
            Stock(stage, venue: string.Empty);
            Quests(stage, One(QuestFrames.InHand(Tour, QuestFrames.Mining, 0)), One(QuestFrames.Offer(QuestFrames.Port, QuestFrames.Movers)));
            Assert.IsTrue(journal.OpenNpcQuestDialog(Ma));
            ScreenStage.AMoment();
            Assert.IsTrue(page.Press("Co-op Chandlery"));
            Assert.AreEqual("airlock", stage.Game.Wayfinder.TargetId);
            // There the trail is at its end, and a press is not without a word.
            typeof(ShipInteriorController).GetProperty(nameof(ShipInteriorController.ActiveCompartmentId)).SetValue(stage.Game.ShipInterior, "airlock");
            Assert.IsTrue(journal.OpenNpcQuestDialog(Ma));
            ScreenStage.AMoment();
            Assert.IsTrue(page.Press("Co-op Chandlery"));
            stage.Pass(100);
            StringAssert.Contains("You are at the airlock. Step ashore, and the way goes on from there.", stage.Words);
        });

        [Test]
        public void AfterATurnInTheOtherQuestThatIsReadyThereOpens([Values("E", "1 more quest")] string by) => With("main-log", (stage, page) =>
        {
            var (hud, journal) = (stage.Hud, stage.Hud.QuestJournal);
            var who = stage.Game.StationWorld.GetActiveRoomTargetables().First(one => one.kind == InteractableKind.NpcActor && one.actorId == Ma);
            JsonNode table = QuestFrames.InHand(QuestFrames.First, QuestFrames.Table, 1, isTakerHere: true), movers = QuestFrames.InHand(QuestFrames.Port, QuestFrames.Movers, 2, isTakerHere: true);
            var mark = JsonNode.NewArray();
            mark.Add(QuestFrames.Mark("turn_in", QuestFrames.Port, QuestFrames.Movers));
            stage.Push("tacsim.marks", RecordedPortServer.Object(("room_id", JsonNode.FromString("#110")), ("marks", mark)));
            Quests(stage, new[] { table, movers });
            // The player stands before her all the time.
            typeof(ThirdPersonPlayerController).GetProperty(nameof(ThirdPersonPlayerController.FocusedInteractable)).SetValue(stage.Game.Player, who);
            hud.SetFocusedInteractable(who);
            stage.Game.TriggerWorldInteractableForTests(who);
            Assert.AreEqual((Key(QuestFrames.Table, QuestFrames.First), Ma), (journal.DialogQuestKey, page.Page?.PersonId));
            Frame(hud);
            Assert.AreNotEqual("E", hud.Prompt.First?.Key, "it is open already");

            journal.NoteSent(journal.LatestPanel.Active[0].FinishCmd);
            journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(QuestFrames.Frame(One(movers), completed: One(QuestFrames.Done(QuestFrames.First, QuestFrames.Table)))));
            Assert.AreEqual("Quest complete", page.Page.Head.Kicker);
            Frame(hud);
            Assert.AreEqual((true, "E"), (hud.Prompt.IsShown, hud.Prompt.First?.Key));
            if (by == "E") stage.Game.TriggerWorldInteractableForTests(who);
            else
            {
                ScreenStage.AMoment();
                Assert.IsTrue(page.Press(by));
            }
            Assert.AreEqual((Key(QuestFrames.Movers, QuestFrames.Port), "Complete quest"), (journal.DialogQuestKey, journal.DialogPrimaryLabelSnapshot));
            Frame(hud);
            Assert.AreNotEqual("E", hud.Prompt.First?.Key);
        });

        [Test]
        public void OnFootTheWorldGoesOnBesideThePage() => With("quests-in-hand", (stage, page) =>
        {
            Assert.IsFalse(stage.Hud.HoldsControls);
            Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
            Assert.IsFalse(page.IsOpen);
        });
    }
}
