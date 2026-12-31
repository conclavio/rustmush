using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>What the rows of the Journal say, and in which order they stand, without a window.</summary>
    [TestFixture]
    internal sealed class TacSimJournalRowsTests
    {
        private const string Tour = "tacsim.quests.guided_onboarding/quest.";

        [SetUp]
        public void SetUp() => TacSimOwnTime.ZoneMinutesForTests = 0;

        [TearDown]
        public void TearDown() => TacSimOwnTime.ZoneMinutesForTests = null;

        // ---- Quests -------------------------------------------------------------------------------------------

        private static readonly TacSimJournalPlace Hall = TacSimJournalPlace.Of("Exchange Hall", TacSimWay.Here, "Ceres Freeport");
        private static readonly TacSimJournalPlace Shop = TacSimJournalPlace.Of("Co-op Chandlery", TacSimWay.Away(1), "Ceres Freeport");
        private static readonly TacSimJournalPlace Yard = TacSimJournalPlace.Of("Receiving Counter", TacSimWay.At("Stickney Yards"), "Stickney Yards");

        private static TacSimJournalQuest Quest(string key, TacSimJournalPlace place, string category = "optional", bool ready = false, bool onHud = false, string rig = null, params TacSimStepState[] steps) => new TacSimJournalQuest
        {
            Key = key, Title = key, NextStep = "Do it", TurnInName = "Ilse Oduya-Brandt", Place = place, Category = category, IsReady = ready, IsOnHud = onHud, RigFirst = rig, Steps = steps,
        };

        private static List<TacSimJournalRow> Rows(params TacSimJournalQuest[] quests) => TacSimJournalRows.InProgress(quests, null, "Exchange Hall", "Ceres Freeport");

        [Test]
        public void WhatIsHereComesFirst_ThenThisPort_ThenOthers()
        {
            var rows = Rows(Quest("far", Yard), Quest("near", Shop), Quest("here", Hall), Quest("site", new TacSimJournalPlace(TacSimJournalPlace.Kind.Away, null, null)));
            CollectionAssert.AreEqual(new[] { "here", "near", "far", "site" }, rows.Select(row => row.Key));
            CollectionAssert.AreEqual(new[] { "Here in the Exchange Hall", "Elsewhere on Ceres Freeport", "Away from Ceres Freeport", "Away from Ceres Freeport" }, rows.Select(row => row.Group));
            CollectionAssert.AreEqual(new[] { "Exchange Hall, here", "Co-op Chandlery, 1 room away", "Receiving Counter, Stickney Yards", string.Empty }, rows.Select(row => row.Where));
        }

        [Test]
        public void InAPlaceTheQuestOnTheHudComesFirst_ThenWhatCanBeHandedIn_ThenTheTour()
        {
            var rows = Rows(Quest("other", Hall), Quest("tour", Hall, category: "guided"), Quest("ready", Hall, ready: true), Quest("hud", Hall, onHud: true));
            CollectionAssert.AreEqual(new[] { "hud", "ready", "tour", "other" }, rows.Select(row => row.Key));
            Assert.IsTrue(rows[0].IsOnHud);
        }

        [Test]
        public void TheKickerSaysTheState()
        {
            var ready = Rows(Quest("a", Hall, ready: true)).Single();
            Assert.AreEqual(("Ready to hand in", TacSimMark.TurnIn, "Turn in to Ilse Oduya-Brandt", TacSimJournalTone.Ready), (ready.Kicker, ready.Mark, ready.Line, ready.Tone));
            // What the quest needs first goes before what it is ready for.
            var rig = Rows(Quest("a", Hall, ready: true, rig: "Carbon ore 0 of 1 t in the hold")).Single();
            Assert.AreEqual(("Recover rig first", TacSimMark.None, "Carbon ore 0 of 1 t in the hold", TacSimJournalTone.Trouble), (rig.Kicker, rig.Mark, rig.Line, rig.Tone));
            Assert.AreEqual("Guided tour · step 3 of 8", Rows(Quest($"{Tour}guide_08_preflight", Hall)).Single().Kicker);
            Assert.AreEqual("Guided tour", Rows(Quest("a", Hall, category: "guided")).Single().Kicker, "a step that this client does not know yet");
            Assert.AreEqual(("Optional", "Next: Do it"), (Rows(Quest("a", Hall)).Single().Kicker, Rows(Quest("a", Hall)).Single().Line));
        }

        [Test]
        public void TheBarCountsWhatIsMet_AndTheWordSaysWhetherItIsRecorded()
        {
            TacSimJournalRow Of(params TacSimStepState[] steps) => Rows(Quest("a", Hall, steps: steps)).Single();
            var one = Of(TacSimStepState.Next, TacSimStepState.Open, TacSimStepState.Open, TacSimStepState.Ready);
            Assert.AreEqual("1 of 4 ready", one.Figure);
            CollectionAssert.AreEqual(new[] { false, false, false, true }, one.Parts, "it stands where the step stands");
            Assert.AreEqual("1 of 2 recorded", Of(TacSimStepState.Recorded, TacSimStepState.Blocked).Figure);
            Assert.AreEqual(((string)null, (IReadOnlyList<bool>)null), (Of().Figure, Of().Parts));
        }

        [Test]
        public void ThePlaceIsSaidAsFarAsItIsKnown()
        {
            Assert.AreEqual("here", TacSimJournalPlace.Of(null, TacSimWay.Here, null).Words);
            var unknown = TacSimJournalPlace.Of("Slip Two", TacSimWay.Unknown, null);
            Assert.AreEqual((TacSimJournalPlace.Kind.Elsewhere, "Slip Two"), (unknown.Is, unknown.Words));
            List<TacSimJournalRow> At(string room, string port, params TacSimJournalPlace[] places) => TacSimJournalRows.InProgress(places.Select((place, at) => Quest($"q{at}", place)), null, room, port);
            // On a voyage there is no port, and a frame can come without the name of the room.
            CollectionAssert.AreEqual(new[] { "Here", "Elsewhere", "At another port" }, At("", "", Hall, unknown, Yard).Select(row => row.Group));
            Assert.AreEqual("Here in The Slack Line", At("The Slack Line", "", Hall).Single().Group);
            Assert.AreEqual("Here in Salt Moth — Bridge", At("Salt Moth — Bridge", "", Hall).Single().Group);
            Assert.AreEqual("Here in Dockmaster's Office", At("Dockmaster's Office", "", Hall).Single().Group);
        }

        // ---- The filed plan -----------------------------------------------------------------------------------

        private static TacSimJournalRow Plan(string file) => TacSimJournalRows.Of(TacSimSailingPlan.Read(HullsFeed.Sampled(file)));

        [Test]
        public void ThePlanSaysItsStateAndWhereItGoes()
        {
            var held = Plan("port_fleet_held");
            Assert.AreEqual(("Sailing plan · held", "To Stickney Yards", "Next due: nothing while order 1 is held.", "The hold is full.", "0 of 7 orders", 7),
                (held.Kicker, held.Title, held.Line, held.Where, held.Figure, held.Parts.Count));
            var plan = Plan("port_fleet_plan");
            Assert.AreEqual(("Sailing plan · running", "To Ceres Freeport", "Next due: order 1 on the next tick.", "", "0 of 3 orders"), (plan.Kicker, plan.Title, plan.Line, plan.Where, plan.Figure));
            Assert.AreEqual(TacSimJournalRows.PlanAndCharter, plan.Group);
        }

        [TestCase("port_fleet_under_way", TestName = "NothingIsLeftOfThePlan")]
        [TestCase("port_fleet_stopped", TestName = "NoPlanIsFiled")]
        public void ThereIsNoRow(string file) => Assert.IsNull(Plan(file));

        [Test]
        public void WhatIsDoneOfThePlanIsOnItsBar_AndAPlanWithoutADepartureHasItsNextOrder()
        {
            var step = HullsFeed.Step(3, "buy water ice, 10 t at 07:30 UTC today", HullsFeed.Buy("volatiles", 10), "ceres");
            var row = TacSimJournalRows.Of(TacSimSailingPlan.Read(HullsFeed.With(HullsFeed.Plan("paused", 2, step))));
            Assert.AreEqual(("Sailing plan · paused", "Buy water ice, 10 t at 07:30 UTC today", "2 of 3 orders"), (row.Kicker, row.Title, row.Figure));
            CollectionAssert.AreEqual(new[] { true, true, false }, row.Parts);
            var plan = HullsFeed.Plan("running", 0, step);
            plan["unfinished_step_count"] = JsonNode.Null;
            var unknown = TacSimJournalRows.Of(TacSimSailingPlan.Read(HullsFeed.With(plan)));
            Assert.AreEqual(((string)null, (IReadOnlyList<bool>)null), (unknown.Figure, unknown.Parts), "a number that nobody said is not made up");
        }

        [Test]
        public void ThePlanIsUnreadOnlyWhereNobodyCanSay()
        {
            Assert.IsFalse(TacSimSailingPlan.Read(HullsFeed.With()).IsUnread);
            Assert.IsTrue(TacSimSailingPlan.Read(HullsFeed.With(JsonNode.Parse(@"{""record_unreadable"":true}"))).IsUnread);
            Assert.IsFalse(TacSimSailingPlan.Read(PortSectionView.Loading).IsUnread);
        }

        // ---- The charter --------------------------------------------------------------------------------------

        private const long Leased = 1_797_900_000;

        private static PortSectionView View(JsonNode data) => new PortSectionView(PortSectionState.Data, data, JsonNode.NewObject());

        private static TacSimCharterView Charter(string changes = "{}", string seq = "0", bool offered = true)
        {
            var frame = RecordedPortServer.Sample("port_finance.json");
            var coop = frame["coop"].Clone();
            coop["leased_utc"] = JsonNode.FromLong(Leased);
            foreach (var change in JsonNode.Parse(changes).AsObject()) coop[change.Key] = change.Value;
            var hulls = seq == null ? PortSectionView.Loading : View(JsonNode.Parse($@"{{""rows"":[{{""hull_id"":""#1"",""voyage"":{{""last_seq"":0}}}},{{""hull_id"":""#449"",""voyage"":{{""last_seq"":{seq}}}}}]}}"));
            return TacSimCharterView.Read(View(coop), offered ? View(frame["coop_offer"]) : PortSectionView.Loading, hulls);
        }

        [Test]
        public void BeforeTheFirstDepartureTheCharterCountsTheTime()
        {
            var row = TacSimJournalRows.Of(Charter(), Leased + 10 * 3_600);
            Assert.AreEqual(("Co-op charter · FPC-D-0403", "Passenger Moth charter", TacSimJournalRows.PlanAndCharter), (row.Kicker, row.Title, row.Group));
            Assert.AreEqual(("Depart by Tue 29 Dec, 00:40", "buyout 66,507 cr short", "6 d 14 h left", true), (row.Line, row.Where, row.Figure, row.IsTime));
            CollectionAssert.AreEqual(new[] { true, true, true, true, true, true, false }, row.Parts);

            TacSimJournalRow After(double secs) => TacSimJournalRows.Of(Charter(), Leased + 604_800 - secs);
            Assert.AreEqual("1 h 05 min left", After(3_900).Figure);
            Assert.AreEqual(1, After(3_900).Parts.Count(part => part), "there is some time left");
            Assert.AreEqual("under 1 min left", After(20).Figure);
            var over = After(0);
            StringAssert.StartsWith("The time for a first departure ended ", over.Line);
            Assert.AreEqual(((string)null, 0), (over.Figure, over.Parts.Count(part => part)));
            // While nobody has said the time, the hour is known and what is left of it is not.
            var unknown = TacSimJournalRows.Of(Charter(), null);
            StringAssert.StartsWith("Depart by ", unknown.Line);
            Assert.AreEqual(((string)null, (IReadOnlyList<bool>)null), (unknown.Figure, unknown.Parts));
        }

        [TestCase("1", TestName = "SheHasDeparted")]
        [TestCase("null", TestName = "TheRecordCannotBeRead")]
        [TestCase(null, TestName = "TheShipsWereNotReadYet")]
        public void OtherwiseThereIsTheRuleAndNoCountdown(string seq)
        {
            var row = TacSimJournalRows.Of(Charter(seq: seq), Leased + 10);
            Assert.AreEqual(("Ends after 7 real days without a departure", (string)null, (IReadOnlyList<bool>)null), (row.Line, row.Figure, row.Parts));
        }

        [Test]
        public void NothingIsSaidThatWasNotRead()
        {
            var row = TacSimJournalRows.Of(Charter(offered: false), Leased + 10);
            Assert.AreEqual(("Buyout 66,507 cr short", string.Empty, (string)null), (row.Line, row.Where, row.Figure));
            Assert.AreEqual("you have enough for the buyout", TacSimJournalRows.Of(Charter(@"{""buyout_gap_minor"":0}"), Leased).Where);
            Assert.AreEqual(string.Empty, TacSimJournalRows.Of(Charter(@"{""buyout_gap_minor"":null}"), Leased).Where);
        }

        [Test]
        public void EachStateOfTheCharterHasItsPlace()
        {
            var pending = TacSimJournalRows.Of(Charter(@"{""status"":""buyout_pending""}"), Leased);
            Assert.AreEqual(("The buyout is being entered", (string)null), (pending.Line, pending.Figure));
            Assert.AreEqual("Not in force", TacSimJournalRows.Of(Charter(@"{""in_force"":false}"), Leased).Line);
            Assert.IsNull(TacSimJournalRows.Of(Charter(@"{""status"":""revoked""}"), Leased));
            Assert.IsNull(TacSimJournalRows.Of(TacSimCharterView.Read(PortSectionView.NotHere, PortSectionView.Loading, PortSectionView.Loading), Leased));
            Assert.IsNull(TacSimJournalRows.Of(TacSimCharterView.Read(null, null, null), Leased));
            Assert.AreEqual("Your charter cannot be read.", TacSimCharterView.Read(View(JsonNode.Parse(@"{""record_unreadable"":true}")), null, null).Trouble);

            var bought = Charter(@"{""status"":""graduated"",""title_is_own"":true,""ended_utc"":150}");
            Assert.IsNull(TacSimJournalRows.Of(bought, Leased));
            var panel = new MushQuestsPanel { Completed = { new MushCompletedQuest { Key = "new", CompletedAtUtc = 200 }, new MushCompletedQuest { Key = "old", CompletedAtUtc = 100 } } };
            var done = TacSimJournalRows.Completed(panel, bought);
            CollectionAssert.AreEqual(new[] { "new", TacSimJournalRows.CharterKey, "old" }, done.Select(row => row.Key), "by its day");
            Assert.AreEqual(("Bought out, and the ship is yours", true), (done[1].Line, done[1].IsDone));
        }

        // ---- The other tabs -----------------------------------------------------------------------------------

        [Test]
        public void AnOfferNamesItsGiver_AndWhatIsDoneKeepsEveryWord()
        {
            string words = string.Join(" ", Enumerable.Repeat("The corridor is yours to chart.", 12));
            var panel = new MushQuestsPanel
            {
                Available = { new MushAvailableQuest { Key = "side", Title = "Side", GiverName = "Yusra \"Ma\" Petrossian" }, new MushAvailableQuest { Key = $"{Tour}guide_01_coop_enroll", Title = "First" } },
                Completed = { new MushCompletedQuest { Key = $"{Tour}guide_04_return_haul", Title = "Last", Completion = words, RewardSummary = "+10 trust" }, new MushCompletedQuest { Key = "side" } },
            };
            var here = TacSimJournalRows.Here(panel);
            CollectionAssert.AreEqual(new[] { "Quest offered · step 1 of 8", "Quest offered · optional" }, here.Select(row => row.Kicker));
            Assert.AreEqual("From Yusra \"Ma\" Petrossian", here[1].Line);
            var done = TacSimJournalRows.Completed(panel, null);
            Assert.AreEqual(("Guided tour · step 8 of 8", words, "Reward: +10 trust"), (done[0].Kicker, done[0].Line, done[0].Reward));
            Assert.AreEqual(("Optional", (string)null), (done[1].Kicker, done[1].Reward));
        }
    }
}
