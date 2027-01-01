using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>What stands under "To file": how orders go in, and what becomes of them. Nothing may be filed twice, and nothing may be lost.</summary>
    public sealed class TacSimPlanModelTests
    {
        /// <summary>2026-12-31, 12:00:00 UTC.</summary>
        private const long Noon = 1_798_718_400L;
        private const long Hour = 3_600L, Day = 86_400L;

        private List<string> _sent;
        private float _now;
        private string _stops;
        private TacSimPlanDraft _draft;

        [SetUp]
        public void SetUp()
        {
            TacSimOwnTime.NowForTests = Noon;
            (_sent, _now, _stops) = (new List<string>(), 0f, null);
            _draft = new TacSimPlanDraft(_sent.Add, () => _now, () => { }, () => _stops);
        }

        private void Add(params string[] orders) => Assert.IsTrue(_draft.Add("New", orders.Select(order => "+ship/order " + order).ToList()));
        private JsonNode Answer(long rev = 4, string ship = null, int refused = -1) => TacSimPlanDraftTests.AnswerTo(_sent.Last(), rev: rev, ship: ship, refused: refused);
        private void CheckedAt(long rev)
        {
            _draft.Check();
            _draft.Observe(Answer(rev));
        }
        private string[] Texts => _draft.Orders.Select(order => order.Typed).ToArray();
        private TacSimPlanDraft.Stage State => _draft.State;
        private void NoAnswer()
        {
            _now += TacSimPlanDraft.AnswerSecs;
            _draft.Tick();
        }

        // ---- The orders ---------------------------------------------------------------------------------------------

        [Test]
        public void OrdersGoBehindThoseThatAreThere_AndNothingGoesOut()
        {
            Add("buy metals 20 max=210");
            Assert.AreEqual("New", _draft.Label);
            Add("depart stickney", "sell metals all");
            _draft.Insert(1, new[] { TacSimDraftOrder.Of("+ship/order buy propellant fill") });
            CollectionAssert.AreEqual(new[] { "buy metals 20 max=210", "buy propellant fill", "depart stickney", "sell metals all" }, Texts);
            _draft.Move(3, -1);
            _draft.Move(0, -1);
            _draft.Move(3, 1);
            CollectionAssert.AreEqual(new[] { "buy metals 20 max=210", "buy propellant fill", "sell metals all", "depart stickney" }, Texts);
            _draft.Remove(0);
            _draft.Remove(7);
            CollectionAssert.AreEqual(new[] { "buy propellant fill", "sell metals all", "depart stickney" }, Texts);
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual(("Nothing is filed yet.", false), (_draft.Words, _draft.CanFile));
        }

        [Test]
        public void TheSameListTwice_IsTwoOrders()
        {
            var way = new[] { TacSimDraftOrder.Of("+ship/order buy metals 20") };
            _draft.Add("Way back", way);
            CheckedAt(4);
            _draft.File();
            var late = Answer(5);
            NoAnswer();
            _draft.Add("Way back", way);
            _draft.SetLimit(1, "90");
            _draft.Observe(late);
            CollectionAssert.AreEqual(new[] { "buy metals 20 max=90" }, Texts);
        }

        [Test]
        public void AnyChangeDropsTheAnswer_AndACheckThatIsOutAnswersNothing()
        {
            foreach (var change in new Action[] { () => Add("stop"), () => _draft.Remove(0), () => _draft.Move(0, 1), () => _draft.SetLimit(0, _draft.Orders[0].Limit == "7" ? "8" : "7"), () => _draft.Insert(0, new[] { TacSimDraftOrder.Of("+ship/order stop") }) })
            {
                SetUp();
                Add("buy metals 20 max=210", "depart stickney");
                CheckedAt(4);
                Assert.IsTrue(_draft.CanFile);
                change();
                Assert.AreEqual((TacSimPlanDraft.Stage.Draft, false, (TacSimPlanAnswer)null), (State, _draft.CanFile, _draft.Answer));

                _draft.Check();
                var late = Answer();
                change();
                _draft.Observe(late);
                Assert.AreEqual(TacSimPlanDraft.Stage.Draft, State, "the answer is to other orders");
                Assert.IsFalse(_sent.Exists(line => line.Contains(" file ")));
            }
        }

        [Test]
        public void WhileAFilingIsOut_NothingChanges()
        {
            Add("buy metals 20 max=210", "depart stickney");
            CheckedAt(4);
            _draft.File();
            Assert.AreEqual((TacSimPlanDraft.Stage.Filing, true), (State, _draft.IsOut));
            Assert.IsFalse(_draft.Add("Late", new[] { "+ship/order stop" }));
            _draft.Insert(0, new[] { TacSimDraftOrder.Of("+ship/order stop") });
            _draft.Remove(0);
            _draft.Move(0, 1);
            _draft.SetLimit(0, "1");
            _draft.Close();
            _draft.File();
            _draft.Check();
            CollectionAssert.AreEqual(new[] { "buy metals 20 max=210", "depart stickney" }, Texts);
            Assert.AreEqual(2, _sent.Count);
        }

        [Test]
        public void WhatIsFiled_StandsHereNoLonger_AndTheNextOrderBeginsAnew()
        {
            Add("depart stickney", "stop");
            CheckedAt(4);
            _draft.File();
            var filed = Answer(5);
            filed["orders"].AsArray()[0]["id"] = JsonNode.FromLong(3);
            filed["orders"].AsArray()[1]["id"] = JsonNode.FromLong(4);
            _draft.Observe(filed);
            Assert.AreEqual((TacSimPlanDraft.Stage.Filed, 0), (State, _draft.Orders.Count));
            CollectionAssert.AreEqual(new[] { 3, 4 }, _draft.Answer.Ids);
            _draft.File();
            _draft.Check();
            Assert.AreEqual(2, _sent.Count);
            Add("stop");
            Assert.AreEqual((TacSimPlanDraft.Stage.Draft, 1, (TacSimPlanAnswer)null), (State, _draft.Orders.Count, _draft.Answer));
            _draft.CloseVerdict();
            Assert.AreEqual(1, _draft.Orders.Count, "only the word that something was filed goes with the window");
        }

        [Test]
        public void TheFiledOrdersAreOnTheirWay_UntilThePlanWasReadWithThem()
        {
            Add("depart stickney");
            CheckedAt(4);
            _draft.File();
            _draft.Observe(Answer(5));
            Assert.IsTrue(_draft.IsOut, "the plan that was read last ends at the old port");
            _draft.SeenRevision(null);
            _draft.SeenRevision(4);
            Assert.IsTrue(_draft.IsOut);
            _draft.SeenRevision(5);
            Assert.IsFalse(_draft.IsOut);
            _draft.SeenRevision(4);
            _now += 10f;
            Assert.IsFalse(_draft.IsOut, "a plan that nobody can read shuts no button for ever");
        }

        [Test]
        public void ARefusedFilingKeepsEachOrder()
        {
            Add("buy metals 20 max=210", "depart stickney");
            CheckedAt(4);
            _draft.File();
            var no = Answer(7);
            no["filed"] = JsonNode.FromBool(false);
            no["orders"] = JsonNode.NewArray();
            no["refused_text"] = JsonNode.FromString("The sailing plan is at revision 7.");
            _draft.Observe(no);
            Assert.AreEqual((TacSimPlanDraft.Stage.Checked, 2, "The sailing plan is at revision 7.", false, true), (State, _draft.Orders.Count, _draft.Words, _draft.CanFile, _draft.CanCheck));
            Assert.IsFalse(_draft.MayBeLost, "an answer came");
        }

        // ---- A late answer ------------------------------------------------------------------------------------------

        [Test]
        public void ALateAnswerTakesTheFiledOrdersOut_AndLeavesThoseThatCameSince()
        {
            Add("buy metals 20 max=210", "depart stickney");
            CheckedAt(4);
            _draft.File();
            var late = Answer(5);
            NoAnswer();
            Assert.IsTrue(_draft.MayBeLost);
            // The same order as one that was sent, and it is another one.
            Add("depart stickney", "stop");
            _draft.SetLimit(0, "180");
            _draft.Move(1, 1);
            _draft.Check();
            _draft.Observe(late);
            CollectionAssert.AreEqual(new[] { "depart stickney", "stop" }, Texts);
            Assert.AreEqual((TacSimPlanDraft.Stage.Draft, false, false), (State, _draft.MayBeLost, _draft.CanFile));
            _draft.Observe(late);
            CollectionAssert.AreEqual(new[] { "depart stickney", "stop" }, Texts, "it counts once");
        }

        [TestCase("no answer")]
        [TestCase("dropped")]
        [TestCase("checked")]
        public void ALateAnswerCountsInEveryState(string when)
        {
            Add("depart stickney");
            CheckedAt(4);
            _draft.File();
            var late = Answer(5);
            NoAnswer();
            if (when == "dropped") _draft.Close();
            if (when == "checked")
            {
                _draft.Check();
                _draft.Observe(Answer(5));
                StringAssert.StartsWith(TacSimPlanDraft.MayBeFiled, _draft.Words);
            }
            _draft.Observe(late);
            Assert.AreEqual((TacSimPlanDraft.Stage.Filed, 0, "Filed on the sailing plan."), (State, _draft.Orders.Count, _draft.Words));
        }

        [Test]
        public void ALateRefusalEndsTheDoubt_AndTakesNothing()
        {
            Add("depart stickney");
            CheckedAt(4);
            _draft.File();
            var late = Answer(5, refused: 0);
            late["filed"] = JsonNode.FromBool(false);
            NoAnswer();
            Add("stop");
            Assert.AreEqual("The game did not answer. The log has what it said.", _draft.Words, "nobody knows that nothing is filed");
            _draft.Observe(late);
            Assert.AreEqual((2, false, "Nothing is filed yet."), (_draft.Orders.Count, _draft.MayBeLost, _draft.Words));
        }

        [Test]
        public void AnAnswerToAnotherFilingIsNotTaken()
        {
            Add("depart stickney");
            CheckedAt(4);
            _draft.Observe(TacSimPlanDraftTests.AnswerTo("+ship/order file depart stickney", rev: 9));
            Assert.AreEqual((TacSimPlanDraft.Stage.Checked, 1), (State, _draft.Orders.Count), "the player typed it, and nothing of the draft was sent");
            _draft.File();
            _draft.Observe(TacSimPlanDraftTests.AnswerTo("+ship/order file stop", rev: 9));
            Assert.AreEqual(TacSimPlanDraft.Stage.Filing, State);
        }

        // ---- The connection, the revision, the room -----------------------------------------------------------------

        [Test]
        public void ALostConnectionDeletesNoOrder()
        {
            Add("buy metals 20 max=210", "depart stickney");
            _draft.Stopped();
            Assert.AreEqual((TacSimPlanDraft.Stage.Draft, 2), (State, _draft.Orders.Count));
            _draft.Check();
            _draft.Stopped();
            Assert.AreEqual((TacSimPlanDraft.Stage.Draft, 2), (State, _draft.Orders.Count));
            CheckedAt(4);
            _draft.Stopped();
            Assert.AreEqual((TacSimPlanDraft.Stage.Draft, 2), (State, _draft.Orders.Count));
            CheckedAt(4);
            _draft.File();
            var late = Answer(5);
            _draft.Stopped();
            Assert.AreEqual((TacSimPlanDraft.Stage.NoAnswer, 2, true), (State, _draft.Orders.Count, _draft.MayBeLost));
            CheckedAt(5);
            Assert.IsTrue(_draft.CanFile);
            StringAssert.StartsWith(TacSimPlanDraft.MayBeFiled, _draft.Words);
            _draft.Observe(late);
            Assert.AreEqual(TacSimPlanDraft.Stage.Filed, State);
        }

        [Test]
        public void ANewerRevisionVoidsTheCheck_AndAnOlderFrameDoesNot()
        {
            Add("depart stickney");
            CheckedAt(4);
            _draft.SeenRevision(3);
            _draft.SeenRevision(4);
            _draft.SeenRevision(null);
            Assert.IsTrue(_draft.CanFile);
            _draft.SeenRevision(5);
            Assert.AreEqual((TacSimPlanDraft.Stage.Draft, false, TacSimPlanDraft.HasChanged, 1), (State, _draft.CanFile, _draft.Words, _draft.Orders.Count));
            // The answer was on its way when the plan changed.
            CheckedAt(4);
            Assert.AreEqual((TacSimPlanDraft.Stage.Draft, TacSimPlanDraft.HasChanged), (State, _draft.Words));
            CheckedAt(5);
            Assert.IsTrue(_draft.CanFile);
            _draft.SeenRevision(6);
            Add("stop");
            Assert.AreEqual("Nothing is filed yet.", _draft.Words);
        }

        [Test]
        public void NothingGoesOutWhileSomethingStopsIt()
        {
            Add("depart stickney");
            _stops = "Not connected. Nothing can be sent now.";
            _draft.Check();
            CollectionAssert.IsEmpty(_sent);
            _stops = null;
            CheckedAt(4);
            _stops = "The sailing plan has room for 0 more, and this needs 1.";
            _draft.File();
            Assert.AreEqual((1, false, false), (_sent.Count, _draft.CanFile, _draft.CanCheck));
        }

        // ---- The ship and the character -----------------------------------------------------------------------------

        [Test]
        public void TheOrdersBelongToTheirShip_AndComeBackWithIt()
        {
            _draft.OfShip("#1");
            Add("depart stickney");
            CheckedAt(4);
            _draft.OfShip(null);
            _draft.OfShip("#1");
            Assert.IsTrue(_draft.CanFile, "the same ship, or nobody knows which");
            _draft.OfShip("#2");
            Assert.AreEqual((TacSimPlanDraft.Stage.Draft, 0, string.Empty), (State, _draft.Orders.Count, _draft.Label));
            Add("stop");
            _draft.OfShip("#1");
            Assert.AreEqual((TacSimPlanDraft.Stage.Draft, false, "New"), (State, _draft.CanFile, _draft.Label));
            CollectionAssert.AreEqual(new[] { "depart stickney" }, Texts);
            _draft.OfShip("#2");
            CollectionAssert.AreEqual(new[] { "stop" }, Texts);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AnAnswerForAShipThatWasPutAside_IsForItsOrders(bool isFiled)
        {
            _draft.OfShip("#1");
            Add("depart stickney");
            CheckedAt(4);
            _draft.File();
            var late = Answer(5, "#1");
            late["filed"] = JsonNode.FromBool(isFiled);
            _draft.OfShip("#2");
            Add("depart stickney");
            _draft.Observe(late);
            CollectionAssert.AreEqual(new[] { "depart stickney" }, Texts, "the order of this ship was not sent");
            _draft.OfShip("#1");
            Assert.AreEqual((isFiled ? 0 : 1, false), (_draft.Orders.Count, _draft.MayBeLost));
        }

        [Test]
        public void TheDoubtComesBackWithTheShip_AndTheRevisionOfAnotherShipSaysNothing()
        {
            _draft.OfShip("#1");
            Add("depart stickney");
            CheckedAt(4);
            _draft.File();
            _draft.OfShip("#2");
            _draft.SeenRevision(40);
            Add("stop");
            CheckedAt(40);
            Assert.AreEqual("The buys spend 1000.00cr at most.", _draft.Words);
            _draft.OfShip("#1");
            Assert.IsTrue(_draft.MayBeLost);
            CheckedAt(5);
            Assert.AreEqual(TacSimPlanDraft.Stage.Checked, State);
            StringAssert.StartsWith(TacSimPlanDraft.MayBeFiled, _draft.Words);
        }

        [Test]
        public void AnotherCharacterFindsNothing()
        {
            _draft.OfShip("#1");
            Add("depart stickney");
            CheckedAt(4);
            _draft.File();
            _draft.OfShip("#2");
            Add("stop");
            _draft.Forget();
            Assert.AreEqual((TacSimPlanDraft.Stage.Draft, 0, false), (State, _draft.Orders.Count, _draft.MayBeLost));
            _draft.OfShip("#1");
            Assert.AreEqual((0, false), (_draft.Orders.Count, _draft.MayBeLost));
            _draft.OfShip("#2");
            _draft.OfShip("#1");
            Assert.AreEqual(0, _draft.Orders.Count, "nor does a ship bring them back");
            Add("stop");
            CheckedAt(1);
            _draft.File();
            _draft.Forget();
            Assert.AreEqual(0, _draft.Orders.Count, "also while a filing is out");
        }

        // ---- The moments --------------------------------------------------------------------------------------------

        private static TacSimDraftOrder Leaves(long utc, string more = "") => new TacSimDraftOrder { Text = $"depart ceres{more}", LeavesUtc = utc };

        [TestCase(22 * 3_600 + 59 * 60, "at=10:59")]
        [TestCase(23 * 3_600 + 60, "at=+1381m")]
        [TestCase(23 * 3_600 + 59 * 60, "at=+1439m")]
        [TestCase(86_400, "at=+1440m")]
        [TestCase(3 * 86_400, "at=+4320m")]
        [TestCase(7 * 86_400, "at=+10080m")]
        public void AnHourIsSaidAsItsMinute_AndOneOfALaterDayAsASpan(long ahead, string word) =>
            Assert.AreEqual($"depart ceres {word} via=kirkwood_depot", Leaves(Noon + ahead, " via=kirkwood_depot").TypedAt(Noon));

        [Test]
        public void ASpanIsRoundedUp_SoThatTheServerPrintsTheMinuteThatWasPicked()
        {
            StringAssert.Contains("at=+2880m", Leaves(Noon + 2 * Day).TypedAt(Noon + 1L));
            StringAssert.Contains("at=+2880m", Leaves(Noon + 2 * Day).TypedAt(Noon + 59L));
            StringAssert.Contains("at=+2879m", Leaves(Noon + 2 * Day).TypedAt(Noon + 60L));
        }

        /// <summary>The moment that the server makes of it, by the clock of the server.</summary>
        private static long ReadAt(string typed, string key, long serverUtc)
        {
            string word = typed.Split(' ').Single(one => one.StartsWith(key)).Substring(key.Length);
            if (word.StartsWith("+")) return serverUtc + long.Parse(word.Trim('+', 'm')) * 60L;
            long moment = serverUtc - serverUtc % Day + long.Parse(word.Substring(0, 2)) * Hour + long.Parse(word.Substring(3)) * 60L;
            return moment < serverUtc ? moment + Day : moment;
        }

        [Test]
        public void TheCheckAndTheFilingMeanTheSameMinute_AlsoWithAClockThatIsSomeSecondsOff()
        {
            foreach (long ahead in new[] { 3 * 60L, Hour, 22 * Hour + 59 * 60L, 23 * Hour, 23 * Hour + 60L, Day - 60L, Day, Day + 60L, 3 * Day, 6 * Day })
                foreach (long off in new[] { -45L, 0L, 45L })
                    foreach (long later in new[] { 0L, 7L, 59L, 240L })
                    {
                        var order = Leaves(Noon + ahead);
                        long pc = Noon + later;
                        if (order.IsPast(pc)) continue;
                        long read = ReadAt(order.TypedAt(pc), "at=", pc + off);
                        Assert.LessOrEqual(Math.Abs(read - order.LeavesUtc.Value), 150L, $"{ahead} s ahead, the server {off} s off, sent {later} s later: {order.TypedAt(pc)}");
                    }
        }

        [Test]
        public void TheLineNamesTheMoment_FourMinutesLaterToo()
        {
            _draft.Add("Later", new[] { Leaves(Noon + 2 * Day), Leaves(Noon + 5 * Hour) });
            _draft.Check();
            StringAssert.EndsWith("check depart ceres at=+2880m; depart ceres at=17:00", _sent.Last());
            _draft.Observe(Answer());
            TacSimOwnTime.NowForTests = Noon + 240;
            _draft.File();
            StringAssert.EndsWith("depart ceres at=+2876m; depart ceres at=17:00", _sent.Last());
            _draft.Observe(Answer(5));
            Assert.AreEqual(TacSimPlanDraft.Stage.Filed, State, "the answer names the orders as they were sent the second time");
        }

        [Test]
        public void AnHourInACommandIsTheNextOne_AndKeepsItsDay()
        {
            var order = TacSimDraftOrder.Of("+ship/order depart ceres at=11:59 via=kirkwood_depot arrive=05:10 fuel=30", Noon);
            Assert.AreEqual(("depart ceres via=kirkwood_depot fuel=30", (long?)(Noon + Day - 60L), (long?)(Noon + 41 * Hour + 10 * 60L)), (order.Text, order.LeavesUtc, order.ArrivesUtc));
            Assert.AreEqual("depart ceres at=11:59 via=kirkwood_depot arrive=05:10 fuel=30", order.TypedAt(Noon + 2 * Hour));
            var span = TacSimDraftOrder.Of("+ship/order depart ceres at=+15m arrive=+8h", Noon);
            Assert.AreEqual(("depart ceres at=+15m arrive=+8h", (long?)null, (long?)null), (span.Text, span.LeavesUtc, span.ArrivesUtc));
            var daily = TacSimDraftOrder.Of("+ship/order depart ceres at=daily 19:30 arrive=+8h", Noon);
            Assert.AreEqual(("depart ceres at=daily 19:30 arrive=+8h", (long?)null, true), (daily.Text, daily.LeavesUtc, daily.HasHour));
            Assert.AreEqual(Noon, TacSimDraftOrder.Of("+ship/order depart ceres at=12:00", Noon).LeavesUtc, "the minute of now counts for a departure");
            Assert.AreEqual(Noon + Day, TacSimDraftOrder.Of("+ship/order depart ceres arrive=12:00", Noon).ArrivesUtc, "and not for an arrival");
        }

        [Test]
        public void AnArrivalWithoutAnHourOfDeparture_IsOverWhenItsHourPasses()
        {
            Add("depart ceres arrive=14:10");
            Assert.AreEqual(Noon + 130 * 60L, _draft.Orders[0].ArrivesUtc);
            CheckedAt(4);
            Assert.IsTrue(_draft.CanFile);
            TacSimOwnTime.NowForTests = Noon + 129 * 60L;
            Assert.AreEqual((false, false, true, "The hour of arrival has passed. Remove it and add it again."), (_draft.CanFile, _draft.CanCheck, _draft.HasPast, _draft.WhyNot(0)));
            _draft.File();
            Assert.AreEqual(1, _sent.Count, "the server would take the same hour of tomorrow");
            // Of a departure that leaves a quarter of an hour after the filing it is over so much sooner.
            var later = TacSimDraftOrder.Of("+ship/order depart ceres at=+15m arrive=14:10", Noon);
            Assert.AreEqual((false, true), (later.IsPast(Noon + 112 * 60L), later.IsPast(Noon + 114 * 60L)));
        }

        [Test]
        public void ADepartureIsOverTwoMinutesBeforeItsHour()
        {
            var order = Leaves(Noon + Hour);
            Assert.AreEqual((false, true, true), (order.IsPast(Noon + Hour - 120L), order.IsPast(Noon + Hour - 119L), order.IsPast(Noon + Hour + 1L)));
            _draft.Add("Later", new[] { order });
            TacSimOwnTime.NowForTests = Noon + Hour;
            _draft.Check();
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual("The hour of this departure has passed. Remove it and add it again.", _draft.WhyNot(0));
        }

        [Test]
        public void TheFiguresOfADepartureAtAnHour_AskForTheTimeBetweenTheTwo()
        {
            var order = TacSimDraftOrder.Of("+ship/order depart ceres at=20:00 throttle=800 arrive=05:10 fuel=30", Noon);
            var voyage = order.Voyage(Noon);
            Assert.AreEqual(("ceres", "+550m", true, 800, (int?)30), (voyage.To, voyage.Arrive, voyage.HasHour, voyage.Throttle, voyage.FuelT));
            Assert.AreEqual(("14:10", false), (TacSimDraftOrder.Of("+ship/order depart ceres arrive=14:10", Noon).Voyage(Noon).Arrive, TacSimDraftOrder.Of("+ship/order depart ceres arrive=14:10", Noon).Voyage(Noon).HasHour));
            Assert.AreEqual(("+8h", true), (Leaves(Noon + Day, " arrive=+8h").Voyage(Noon).Arrive, Leaves(Noon + Day).Voyage(Noon).HasHour));
            Assert.IsNull(TacSimDraftOrder.Of("+ship/order stop", Noon).Voyage(Noon));
        }

        [TestCase(0, 0, true)]
        [TestCase(60, 0, true)]
        [TestCase(-86_400, 0, false)]
        [TestCase(105, 0, true)]
        [TestCase(300, 0, false)]
        [TestCase(0, 86_400, false)]
        public void ACheckThatReadsAnotherMoment_IsNoGoodCheck(long offLeaves, long offArrives, bool isGood)
        {
            _draft.Add("Later", new[] { new TacSimDraftOrder { Text = "depart ceres", LeavesUtc = Noon + 30 * Hour, ArrivesUtc = Noon + 40 * Hour } });
            _draft.Check();
            var answer = Answer();
            answer["orders"].AsArray()[0]["what"] = JsonNode.Parse($@"{{""kind"":""depart"",""when"":""at"",""not_before_utc"":{Noon + 30 * Hour + offLeaves},""arrive_utc"":{Noon + 40 * Hour + offArrives},""to"":{{""venue"":""ceres"",""port_name"":""Ceres Freeport""}}}}");
            _draft.Observe(answer);
            Assert.AreEqual((isGood, isGood ? null : TacSimPlanDraft.AnotherHour), (_draft.CanFile, _draft.WhyNot(0)));
            _draft.File();
            Assert.AreEqual(isGood ? 2 : 1, _sent.Count);
        }

        // ---- The limits, and where the supplies go in ---------------------------------------------------------------

        [TestCase("1000000", null)]
        [TestCase("1000001", "A price limit is at most 1,000,000 credits.")]
        [TestCase("99999999999", "A price limit is at most 1,000,000 credits.")]
        [TestCase("012", "A price limit is a whole number of credits, or nothing.")]
        [TestCase("7.5", "A price limit is a whole number of credits, or nothing.")]
        public void ALimitIsWholeCredits_UpToWhatTheServerTakes(string limit, string why)
        {
            Add("buy metals 20");
            _draft.SetLimit(0, limit);
            Assert.AreEqual((why, why ?? "Nothing is filed yet.", why == null), (TacSimDraftOrder.WhyBadLimit(limit), _draft.Words, _draft.CanCheck));
        }

        [Test]
        public void TheSuppliesGoInBeforeTheFirstDepartureWithoutThem()
        {
            Assert.IsNull(_draft.DepartureWithoutFill(new string[0]));
            Add("buy metals 20", "depart stickney", "sell metals all", "depart ceres");
            void Puts(int at, string[] lacks, params string[] filed)
            {
                var it = _draft.DepartureWithoutFill(filed).Value;
                Assert.AreEqual(at, it.At);
                CollectionAssert.AreEqual(lacks, it.Lacks);
            }
            Puts(1, new[] { "propellant", "provisions" });
            // What the filed plan fills up at its end is for the first new departure.
            Puts(3, new[] { "propellant", "provisions" }, "propellant", "provisions");
            Puts(1, new[] { "provisions" }, "propellant");
            _draft.Insert(1, new[] { TacSimDraftOrder.Of("+ship/order buy propellant fill"), TacSimDraftOrder.Of("+ship/order buy provisions fill") });
            CollectionAssert.AreEqual(new[] { "buy", "buy", "buy", "depart", "sell", "depart" }, _draft.Orders.Select(order => order.Kind));
            Puts(5, new[] { "propellant", "provisions" });
            _draft.Insert(5, new[] { TacSimDraftOrder.Of("+ship/order buy propellant fill"), TacSimDraftOrder.Of("+ship/order buy provisions fill") });
            Assert.IsNull(_draft.DepartureWithoutFill(new string[0]));
        }

        [TestCase("+ship/order buy metals 2", true)]
        [TestCase("  +SHIP/ORDER  Depart ceres", true)]
        [TestCase("+ship/order await tv all", true)]
        [TestCase("+ship/order stop", true)]
        [TestCase("+ship/order sell metals all", true)]
        [TestCase("+ship/order", false)]
        [TestCase("+ship/order check buy metals 2", false)]
        [TestCase("+ship/order file stop", false)]
        [TestCase("+ship/order move 3=1", false)]
        [TestCase("+ship/orders", false)]
        [TestCase("+market/buy metals", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void ANewOrderIsKnownByItsWords(string line, bool isNew) => Assert.AreEqual(isNew, TacSimPlanDraft.IsNewOrder(line));

        // ---- The player's own hours ---------------------------------------------------------------------------------

        /// <summary>Eight hours behind UTC, and seven from 2026-03-08 to 2026-11-01, each at two in the morning.</summary>
        private static readonly TimeZoneInfo Pacific = TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(-8), "Test", "Test", "Test summer", new[]
        {
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 8), TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1))
        });

        private static long Utc(int month, int day, int hour, int minute = 0) => new DateTimeOffset(2026, month, day, hour, minute, 0, TimeSpan.Zero).ToUnixTimeSeconds();

        [Test]
        public void AnHourOfADay_GoesByTheClockOfThatDay()
        {
            TacSimOwnTime.ZoneMinutesForTests = null;
            TacSimOwnTime.ZoneForTests = Pacific;
            // 31 October, 20:00. The clock goes back in the night to 1 November.
            long now = Utc(11, 1, 3);
            Assert.AreEqual(Utc(11, 1, 6, 30), TacSimOwnTime.MomentOf("23:30", 0, now));
            Assert.AreEqual(Utc(11, 1, 15, 10), TacSimOwnTime.MomentOf("07:10", 1, now), "eight hours then, and seven now");
            Assert.AreEqual(Utc(11, 1, 8, 30), TacSimOwnTime.MomentOf("01:30", 1, now), "the first of the two");
            Assert.AreEqual(Utc(11, 1, 9, 30), TacSimOwnTime.MomentOf("01:30", 0, Utc(11, 1, 9)), "the first is over, and the second is ahead");
            Assert.AreEqual(Utc(11, 2, 15, 10), TacSimOwnTime.MomentOf("07:10", 2, now));
            Assert.AreEqual("15:10", TacSimOwnTime.TypedAsUtc("07:10", now));
            // 7 March, 20:00. The clock goes forward at two in the morning of the 8th.
            now = Utc(3, 8, 4);
            Assert.AreEqual(Utc(3, 8, 14, 10), TacSimOwnTime.MomentOf("07:10", 1, now));
            Assert.AreEqual("03:30 (10:30 UTC)", TacSimOwnTime.Clock(TacSimOwnTime.MomentOf("02:30", 1, now).Value), "there is no half past two");
            Assert.AreEqual("14:10", TacSimOwnTime.TypedAsUtc("07:10", now));
            foreach (string none in new[] { "24:00", "7", "", null, "07:60" }) Assert.IsNull(TacSimOwnTime.MomentOf(none, 0, now));
        }

        [TestCase(-420)]
        [TestCase(345)]
        [TestCase(0)]
        [TestCase(840)]
        public void AnHourOnEitherSideOfMidnight_IsOnTheDayThatWasPicked(int zone)
        {
            TacSimOwnTime.ZoneMinutesForTests = zone;
            for (long now = Noon; now < Noon + Day; now += 1_799L)
                foreach (int days in new[] { 0, 1, 6 })
                    foreach (string hour in new[] { "00:00", "00:01", "12:30", "23:59" })
                    {
                        long moment = TacSimOwnTime.MomentOf(hour, days, now).Value;
                        StringAssert.StartsWith(hour, TacSimOwnTime.Clock(moment));
                        long own = now + zone * 60L;
                        Assert.AreEqual(own - own % Day + days * Day, moment + zone * 60L - (moment + zone * 60L) % Day);
                    }
        }

        // ---- The lines that the desks make --------------------------------------------------------------------------

        [Test]
        public void AnOrderTakesAWeekAhead_AThrottleAndAMostOfFuel()
        {
            string Depart(string at, int throttle = 1000, int? fuel = null, string arrive = null) => TacSimEconomyParsers.FormatSailingOrderLegCommand("depart", destPortId: "ceres", departAt: at, via: "kirkwood_depot", throttle: throttle, arrive: arrive, fuelT: fuel);
            Assert.AreEqual("+ship/order depart ceres at=+168h via=kirkwood_depot throttle=800 arrive=+8h fuel=30", Depart("+168h", 800, 30, "+8h"));
            Assert.AreEqual("+ship/order depart ceres at=+10080m via=kirkwood_depot", Depart("+10080m"));
            foreach (string far in new[] { "+169h", "+10081m", "+0m" }) Assert.AreEqual(string.Empty, Depart(far));
            Assert.AreEqual((string.Empty, string.Empty), (Depart(null, 249), Depart(null, fuel: 0)));
            string Buy(int amount, int limit) => TacSimEconomyParsers.FormatSailingOrderLegCommand("buy", "metals", amount, priceLimitMajor: limit);
            Assert.AreEqual("+ship/order buy metals 100000 max=1000000 short=partial", Buy(100_000, 1_000_000));
            Assert.AreEqual((string.Empty, string.Empty), (Buy(100_001, 1), Buy(1, 1_000_001)));
        }

        [TestCase("1", 1)]
        [TestCase("100000", 100_000)]
        [TestCase("100001", null)]
        [TestCase("0", null)]
        [TestCase("07", null)]
        [TestCase("+5", null)]
        [TestCase(" 5", null)]
        [TestCase("5.0", null)]
        [TestCase("99999999999999", null)]
        [TestCase("", null)]
        [TestCase(null, null)]
        public void AnAmountIsStrictDigits(string typed, int? number) => Assert.AreEqual(number, TacSimEconomyParsers.WholeOf(typed, TacSimEconomyParsers.MaxOrderAmount));
    }
}
