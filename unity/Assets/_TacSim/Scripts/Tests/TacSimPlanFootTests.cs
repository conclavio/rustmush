using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>What stands under the orders, in each state: one sentence or two, and which of its three buttons are on.</summary>
    internal sealed class TacSimPlanFootTests
    {
        private const TacSimKitLine.Tone Gray = TacSimKitLine.Tone.Reason, Red = TacSimKitLine.Tone.Refused, White = TacSimKitLine.Tone.Deed;
        private static readonly string[] Run = { "+ship/order buy metals 20 max=210 short=hold", "+ship/order depart stickney", "+ship/order sell metals all" };
        private List<string> _sent;
        private float _now;
        private string _offline;
        private TacSimSailingPlan _plan;
        private TacSimPlanDraft _draft;

        [SetUp]
        public void Begin()
        {
            (_sent, _now, _offline) = (new List<string>(), 0f, null);
            _plan = TacSimSailingPlan.Read(HullsFeed.With());
            _draft = new TacSimPlanDraft(_sent.Add, () => _now, () => { }, () => _offline ?? _plan.WhyNotFiled(_draft.Orders.Count));
        }

        private TacSimPlanFoot Foot => TacSimPlanFoot.Of(_draft, _plan, new TacSimPlanAhead(_plan, _draft));
        private void Add(params string[] orders) => _draft.Add("New", orders);

        private void Checked(params string[] orders)
        {
            Add(orders);
            Answer();
        }

        private void Answer(string kind = "spending", System.Action<JsonNode> with = null)
        {
            _draft.Check();
            var frame = TacSimPlanDraftTests.AnswerTo(_sent.Last(), kind);
            with?.Invoke(frame);
            _draft.Observe(frame);
        }

        /// <summary>The sentences with their colors, and Check, File and Drop: on, off, or on their way.</summary>
        private void Is(string says, TacSimKitLine.Tone tone, string check, string file, string drop)
        {
            var foot = Foot;
            string Of(TacSimAct act) => act.IsOut ? $"{act.OutWords} (out)" : act.IsOn ? act.Label : $"{act.Label} (off)";
            Assert.AreEqual((says, tone, check, file, drop), (foot.Lines.Single().Words, foot.Lines.Single().Tone, Of(foot.Check), Of(foot.File), Of(foot.Drop)));
            StringAssert.DoesNotMatch(@"\b(she|her|herself)\b", says.ToLowerInvariant());
        }

        [Test]
        public void ItSaysHowTheOrdersStand_AndOnlyAGoodCheckLetsThemBeFiled()
        {
            Add(Run);
            Is("Nothing is filed yet.", Gray, "Check", "File all 3 (off)", "Drop");
            _draft.Check();
            Is("The game was asked what it would do.", Gray, "Check (out)", "File all 3 (off)", "Drop");
            _now = 60f;
            _draft.Tick();
            Is("The game did not answer. The log has what it said.", Red, "Check", "File all 3 (off)", "Drop");
            Answer();
            Is("The buys spend 1000.00cr at most. The ship leaves for Stickney Yards by itself when it is due, also while you are logged off.", White, "Check", "File all 3", "Drop");
            Foot.File.Local();
            Is("It was sent.", Gray, "Check (off)", "Sent (out)", "Drop (off)");
            StringAssert.StartsWith("+ship/order file ", _sent.Last());
            var filed = TacSimPlanDraftTests.AnswerTo(_sent.Last(), rev: 5);
            for (int i = 0; i < 3; i++) filed["orders"].AsArray()[i]["id"] = JsonNode.FromLong(i + 3);
            _draft.Observe(filed);
            Assert.AreEqual(("Filed: orders 3 to 5 are on the plan.", 0, (TacSimAct)null), (Foot.Verdict, Foot.Lines.Count, Foot.File));
        }

        [TestCase("7", "Filed: order 7 is on the plan.")]
        [TestCase("7,8", "Filed: orders 7 and 8 are on the plan.")]
        [TestCase("7,9,10", "Filed: orders 7, 9 and 10 are on the plan.")]
        [TestCase("", "Filed on the sailing plan.")]
        public void TheVerdictHasTheNumbersOfTheServer(string ids, string says)
        {
            var numbers = ids.Length == 0 ? new int[0] : ids.Split(',').Select(int.Parse).ToArray();
            Checked(Enumerable.Repeat("+ship/order stop", System.Math.Max(1, numbers.Length)).ToArray());
            _draft.File();
            var frame = TacSimPlanDraftTests.AnswerTo(_sent.Last(), rev: 5);
            for (int i = 0; i < numbers.Length; i++) frame["orders"].AsArray()[i]["id"] = JsonNode.FromLong(numbers[i]);
            _draft.Observe(frame);
            Assert.AreEqual(says, Foot.Verdict);
        }

        [Test]
        public void ARefusedSetSaysHowManyAndNoneIsFiled()
        {
            Add(Run);
            Answer(with: frame =>
            {
                frame["refused_count"] = JsonNode.FromLong(2);
                foreach (int at in new[] { 0, 2 }) frame["orders"].AsArray()[at]["refused_text"] = JsonNode.FromString("No.");
            });
            Is("2 of 3 orders are refused, so none is filed.", Red, "Check", "File all 3 (off)", "Drop");
        }

        [Test]
        public void ABadLimitStandsUnderItsRow_AndNothingCanBeChecked()
        {
            Add("+ship/order buy metals 20 max=210.5");
            Is("Nothing is filed yet.", Gray, "Check (off)", "File 1 order (off)", "Drop");
            Assert.AreEqual("A price limit is a whole number of credits, or nothing.", _draft.WhyNot(0));
        }

        [Test]
        public void AMomentThatHasPassedTakesCheckAndFile()
        {
            TacSimOwnTime.NowForTests = 1_000_000L;
            _draft.Add("New", new[] { new TacSimDraftOrder { Text = "depart stickney", LeavesUtc = 1_000_600L } });
            Answer("ending", frame => frame["orders"].AsArray()[0]["what"] = JsonNode.Parse(@"{""kind"":""depart"",""not_before_utc"":1000600}"));
            Assert.IsTrue(Foot.File.IsOn);
            TacSimOwnTime.NowForTests = 1_000_500L;
            Assert.AreEqual((false, false, true), (Foot.Check.IsOn, Foot.File.IsOn, Foot.Drop.IsOn));
            StringAssert.StartsWith("The hour of this departure has passed.", _draft.WhyNot(0));
        }

        [Test]
        public void OrdersThatMayBeFiledAlreadySaySoFirst_AndCanBeFiledAllTheSame()
        {
            Checked(Run);
            _draft.File();
            _now = 60f;
            _draft.Tick();
            Answer(with: frame => frame["rev"] = JsonNode.FromLong(9));
            var foot = Foot;
            CollectionAssert.AreEqual(new[] { (TacSimPlanDraft.MayBeFiled, Red), ("The buys spend 1000.00cr at most. The ship leaves for Stickney Yards by itself when it is due, also while you are logged off.", White) }, foot.Lines);
            Assert.IsTrue(foot.File.IsOn);
        }

        [Test]
        public void WhatStopsTheWholePlanStandsThereOnce_AndOnlyDropStaysOn()
        {
            Add(Run);
            _offline = "No connection.";
            Is("No connection.", Gray, "Check (off)", "File all 3 (off)", "Drop");
            _offline = null;
            _plan = new TacSimSailingPlan();
            Is("The sailing plan was not read yet.", Gray, "Check (off)", "File all 3 (off)", "Drop");
            _plan = HullsFeed.Read("running", Enumerable.Range(1, 14).Select(id => HullsFeed.Step(id, "stop", HullsFeed.Stop)).ToArray());
            Is("The sailing plan has room for 2 more, and this needs 3.", Red, "Check (off)", "File all 3 (off)", "Drop");
            _plan = TacSimSailingPlan.Read(HullsFeed.Sampled("port_fleet_held"));
            const string Reach = "You file the Salt Moth's sailing plan aboard her, or in the port where she is docked.";
            Assert.AreEqual((Reach, Gray), Foot.Lines.Single(), "the line of the server, whole");
            _draft.Close();
            Assert.AreEqual((Reach, (TacSimAct)null), (Foot.Lines.Single().Words, Foot.Check), "it is why the acts of the filed orders are off, too");
        }

        [Test]
        public void AfterAChangeOfThePlanItHasToBeCheckedAgain()
        {
            Checked(Run);
            _draft.SeenRevision(9);
            Is("The filed plan has changed since the check.", Gray, "Check", "File all 3 (off)", "Drop");
        }

        // ---- When they run --------------------------------------------------------------------------------------------

        private static JsonNode[] Steps(params string[] what) => what.Select((one, at) => HullsFeed.Step(at + 1, "", one)).ToArray();

        [Test]
        public void TheOneThingThatDecidesWhenTheyRunIsSaid()
        {
            Checked(Run);
            string Runs() => Foot.Lines.Single().Words.Replace("The buys spend 1000.00cr at most. ", string.Empty);
            _plan = HullsFeed.Read("running", Steps(HullsFeed.Depart("luna"), HullsFeed.Stop));
            Assert.AreEqual("Order 2 is a stop. The plan pauses there, and these orders run only after you press Resume.", Runs());
            _plan = HullsFeed.Read("held", Steps(HullsFeed.Depart("luna")));
            Assert.AreEqual("Order 1 is held, and these orders run only after you press Resume.", Runs());
            _plan = HullsFeed.Read("paused", Steps(HullsFeed.Depart("luna")));
            Assert.AreEqual("The plan is paused, and these orders run only after you press Resume.", Runs());
            Assert.IsTrue(Foot.File.IsOn, "they can be filed all the same");
            _plan = TacSimSailingPlan.Read(HullsFeed.With());
            _draft.Insert(1, new[] { TacSimDraftOrder.Of("+ship/order stop") });
            Answer();
            Assert.AreEqual("The plan pauses at the stop, and what follows it runs only after you press Resume.", Runs());
        }

        [Test]
        public void TheForecastsComeLater_AndASaleAloneSaysThatItIsTaken()
        {
            Add("+ship/order sell metals all");
            Answer("plain", frame => frame["forecasts_from_utc"] = JsonNode.FromLong(frame.Long("now_utc", 0) + 9));
            Is("The forecasts come again in a moment.", White, "Check", "File 1 order", "Drop");
            _draft.SetLimit(0, "5");
            Answer("plain");
            Is("The game takes these orders as they are.", White, "Check", "File 1 order", "Drop");
        }

        [Test]
        public void HowManyMoreFitCountsTheNewOnes()
        {
            Assert.AreEqual("The sailing plan has room for 16 more.", Foot.Room);
            Add(Run);
            Assert.AreEqual("The sailing plan has room for 13 more.", Foot.Room);
            _plan = new TacSimSailingPlan();
            Assert.AreEqual(string.Empty, Foot.Room);
        }
    }
}
