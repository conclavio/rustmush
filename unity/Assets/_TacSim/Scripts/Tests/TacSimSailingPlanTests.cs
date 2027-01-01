using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The filed sailing plan (doc 53c unit CL.33). The web and the terminal read the same file of cases and words.
    /// </summary>
    public sealed class TacSimSailingPlanTests
    {
        private static List<JsonNode> Cases()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "web", "src"))) dir = dir.Parent;
            Assert.IsNotNull(dir);
            string path = Path.Combine(dir.FullName, "web", "src", "lib", "fixtures", "sailing_plan.json");
            return JsonNode.Parse(File.ReadAllText(path))["cases"].AsArray().ToList();
        }

        private static IEnumerable<string> On(IEnumerable<TacSimAct> acts) => acts.Where(act => act.IsOn).Select(act => $"{act.Label}: {act.Command}");
        /// <summary>Why acts of the plan are off: each reason once, behind the names of its acts.</summary>
        private static List<string> WhyOff(TacSimSailingPlan plan)
        {
            var all = new TacSimActCard(string.Empty, plan.Acts.ToArray());
            all.Elsewhere.AddRange(plan.Steps.SelectMany(step => step.Acts));
            return all.WhyOff();
        }

        private static List<string> Words(JsonNode list) => list.AsArray().Select(word => word.IsNull ? null : word.AsString()).ToList();

        [Test]
        public void EveryCase_HasTheWordsOfAllThreeClients()
        {
            var cases = Cases();
            Assert.Greater(cases.Count, 15);
            foreach (var one in cases)
            {
                string name = one.Str("name");
                var says = one["says"];
                var plan = TacSimSailingPlan.Read(HullsFeed.Sampled(one.Str("sample"), one["set"], one["drop"]));
                Assert.AreEqual((says.Str("title"), says.Str("next_due")), (plan.Title, plan.NextDue), name);
                CollectionAssert.AreEqual(Words(says["acts"]), On(plan.Acts), name);
                CollectionAssert.AreEqual(Words(says["off"]), WhyOff(plan), name);
                CollectionAssert.AreEqual(Words(says["not_filed"]), new[] { plan.WhyNotFiled(1), plan.WhyNotFiled(14) }, name);
                var steps = says["steps"].AsArray();
                Assert.AreEqual(steps.Count, plan.Steps.Count, name);
                for (int i = 0; i < steps.Count; i++)
                {
                    var step = plan.Steps[i];
                    CollectionAssert.AreEqual(Words(steps[i]), new[] { step.Head, step.State, step.Where, step.Why, step.Forecast }.Concat(On(step.Acts)), $"{name}, step {i}");
                }
            }
        }

        private static TacSimTradeAndShipState Trade()
        {
            string Quote(string venue, string ask, string bid) =>
                $@"{{ ""venue"": ""{venue}"", ""port_id"": ""{venue}"", ""port_name"": ""{venue}"", ""best_ask_minor"": {ask}, ""best_ask_qty"": 50, ""best_bid_minor"": {bid}, ""best_bid_qty"": 50 }}";
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{ ""enabled"": true, ""venue"": ""ceres"",
                ""market_bulletins"": {{ ""by_good"": {{ ""metals"": [{Quote("ceres", "20000", "null")}, {Quote("stickney", "null", "30000")}] }} }} }}"));
            return trade;
        }

        private static (long spent, long earned, string text) Profit(string words, string max, string min = "null", string forecast = "null")
        {
            var buy = HullsFeed.Step(1, words, HullsFeed.Buy("metals", 20, max), "ceres");
            buy["forecast"] = JsonNode.Parse(forecast);
            var plan = HullsFeed.Read("running", buy, HullsFeed.Step(2, words, HullsFeed.Depart("stickney"), "ceres"), HullsFeed.Step(3, words, HullsFeed.Sell("metals", limit: min), "stickney"));
            Trade().TryPlanProfit(plan.Steps, out long spent, out long earned, out string text);
            return (spent, earned, text);
        }

        [Test]
        public void TheProfit_IsOfWhatEachStepIs_WhateverItsWordsAre()
        {
            const string Text = "The plan buys for about 4000cr and sells for about 6000cr, +2000cr before fuel, stores and duty.";
            Assert.AreEqual((400_000L, 600_000L, Text), Profit(string.Empty, "21000"));
            Assert.AreEqual((400_000L, 600_000L, Text), Profit("sell volatiles, 900 t", "21000"));
        }

        [Test]
        public void TheProfit_TakesTheServersForecast_AndKeepsToTheLimitsOfAStep()
        {
            string told = Profit(string.Empty, "21000", forecast: @"{ ""units"": 5, ""unit_price_minor"": 19000 }").text;
            Assert.AreEqual("The plan buys for about 950cr and sells for about 1500cr, +550cr before fuel, stores and duty.", told);
            // Nothing is bought, so there is nothing to sell.
            Assert.AreEqual((0L, 0L, string.Empty), Profit(string.Empty, "21000", forecast: @"{ ""units"": 0, ""unit_price_minor"": null }"));
            Assert.AreEqual((0L, 0L, string.Empty), Profit(string.Empty, "19000"));
            Assert.AreEqual((400_000L, 0L, "The plan buys for about 4000cr."), Profit(string.Empty, "21000", min: "31000"));
        }
    }

    /// <summary>The Sailing tab, the character sheet and the directory, in a whole client with the recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string Hulls = @"port.fleet {""sections"":[""hulls""]}";
        private string PlanPageWords => _coord.Hud.PlanPage.Words;
        /// <param name="act">The id of an act, or what the test of the departures calls it.</param>
        private void PressPlan(string act) => _coord.Hud.PressPlan(act == "Check" ? TacSimPlanFoot.CheckId : act == "Confirm Departure" ? TacSimPlanFoot.FileId : act);

        /// <summary>For the test of the departures, which reads the plan too.</summary>
        private (string Shown, int Lines) PlanRows => (PlanPageWords, PlanPageWords.Split('\n').Length);

        /// <summary>The server has this sample of a plan from now on.</summary>
        private void Files(string file, string set = "{}")
        {
            var frame = HullsFeed.Sampled(file, JsonNode.Parse(set)).Frame;
            frame["params"] = RecordedPortServer.Sections("hulls", "crew_status");
            frame["crew_status"] = Sample("port_fleet.json")["crew_status"];
            _server.Frames["port.fleet"] = frame;
        }

        [Test]
        public void ThePlan_ShowsWhereEachStepRunsAndWhyItWaits_AndActsByTheGates()
        {
            Files("port_fleet_plan");
            OpenTrade(TacSimSailingPage.Plan);
            StringAssert.Contains("Sailing plan of the Passenger Moth, revision 3: running. 3 of 16 steps.", PlanPageWords);
            StringAssert.Contains("at Stickney Yards · runs on the next tick", PlanPageWords);
            StringAssert.Contains("at Stickney Yards · waits for order 2, and for its hour of departure", PlanPageWords);
            StringAssert.Contains("As things stand, it would buy 2 at 450.00cr each from Kasei Metals.", PlanPageWords);
            Assert.AreEqual((false, string.Empty), (_coord.Hud.IsOn("1:up"), _coord.Hud.Act("1:up").Line), "it leads nowhere, and needs no reason");

            PressPlan("1:down");
            _server.Pass(AnsweredMs);
            PressPlan("2:skip");
            CollectionAssert.AreEqual(new[] { "+ship/order move 1=2" }, _sent);
            PressPlan("2:skip");
            PressPlan("3:strike");
            CollectionAssert.AreEqual(new[] { "+ship/order move 1=2", "+ship/order skip 2" }, _sent);
            StringAssert.Contains("strikes \"depart for Ceres Freeport", PlanPageWords);
            PressPlan("3:strike");
            _server.Pass(AnsweredMs);
            Assert.AreEqual("+ship/order del 3", _sent.Last());
            CollectionAssert.AreEqual(new[] { Hulls, Hulls }, _server.Asked, "the plan is read after each act");
        }

        [Test]
        public void AMoveThatPutsADepartureFirst_Asks_AndNoOtherOneDoes()
        {
            string Names(int step, string label, params string[] kinds)
            {
                var steps = kinds.Select((what, at) => HullsFeed.Step(at + 1, "depart for Ceres", what, "ceres")).ToArray();
                return HullsFeed.Read("running", steps).Steps[step].Acts.Single(act => act.Label == label).Names;
            }
            const string Puts = "puts \"depart for Ceres\" first, and the ship leaves when it is due";
            string stop = HullsFeed.Stop, leaves = HullsFeed.Depart("ceres");
            Assert.AreEqual(Puts, Names(1, "Up", stop, leaves));
            Assert.AreEqual(Puts, Names(0, "Down", stop, leaves));
            Assert.IsNull(Names(2, "Up", stop, stop, leaves));
            Assert.IsNull(Names(1, "Down", stop, stop, leaves));
            Assert.IsNull(Names(1, "Up", leaves, stop));
            Assert.IsNull(Names(0, "Down", leaves, stop));
        }

        private const string QuestToStickney = @"{ ""schema"": 1, ""available"": [], ""completed"": [], ""active"": [{
            ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_deliver_metals"", ""title"": ""Deliver Metals to Stickney"", ""category"": ""guided"",
            ""next_step"": ""Plot passage to Stickney Yards (+ship/plan stickney)"",
            ""checkpoints"": [{ ""id"": ""sail_stickney"", ""title"": ""Deliver 5 metals to Stickney Yards"", ""instructions"": ""Run +ship/plan stickney and +ship/order depart stickney."", ""checked"": false }] }] }";

        [TestCase(3, false)]
        [TestCase(3, true)]
        [TestCase(16, false)]
        [TestCase(16, true)]
        public void ALongPlan_ScrollsInsideItsWindow(int steps, bool quest)
        {
            Files("port_fleet_stopped");
            OpenTrade(TacSimSailingPage.Plan);
            var hud = _coord.Hud;
            if (quest) hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(QuestToStickney)));
            hud.RefreshTradeTerminal();
            Files("port_fleet_plan");
            if (steps > 3)
                _server.Frames["port.fleet"]["hulls"] = HullsFeed.With(HullsFeed.Plan("running", 0, Enumerable.Range(1, steps).Select(id => HullsFeed.Step(id, "stop", HullsFeed.Stop, "ceres")).ToArray())).Data;
            hud.AskAgainFor(TacSimSailingPage.Plan);
            _server.Pass(AnsweredMs);
            var page = hud.PlanPage;
            Assert.AreEqual(steps, page.Buttons.Count(button => button.Label == "Strike"));
            Assert.AreEqual(617f, hud.Sailing.Size.y);

            // The list takes all that the card and the foot leave, and what it has no room for scrolls in it.
            var orders = (RectTransform)page.Root.Find("PlanOrders");
            float top = -orders.offsetMax.y, room = orders.sizeDelta.y;
            Assert.AreEqual(page.Card.sizeDelta.y + 10f, top);
            Assert.Greater(top + room, 560f);
            Assert.AreEqual(steps == 16, page.List.Needs > room);
        }

        [Test]
        public void APlanOutOfReach_TurnsEveryButtonOff_WithTheServersReasonOnce()
        {
            Files("port_fleet_held");
            OpenTrade(TacSimSailingPage.Plan);
            const string Reason = "You file the Salt Moth's sailing plan aboard her, or in the port where she is docked.";
            var hud = _coord.Hud;
            Assert.AreEqual(1, Times(Reason), PlanPageWords);
            StringAssert.Contains("The hold is full.", PlanPageWords);
            StringAssert.Contains("· held", hud.RowOf("order1"));
            Assert.IsTrue(hud.PlanPage.Buttons.All(button => !button.Button.interactable), "every act that is there is off");
            // An order that could be made waits for the same, and the form says so over its own button.
            hud.Show(TacSimOrderForm.Rigs);
            Assert.AreEqual(Reason, hud.InForm().Why);
            Assert.AreEqual(2, Times(Reason), PlanPageWords);
            CollectionAssert.IsEmpty(_sent);
        }

        private int Times(string words) => _coord.Hud.PlanWords().Split(new[] { words }, System.StringSplitOptions.None).Length - 1;

        [Test]
        public void NothingIsFiled_BeforeThePlanWasRead()
        {
            _server.Silent = true;
            OpenTrade(TacSimSailingPage.Plan);
            var hud = _coord.Hud;
            StringAssert.Contains("Loading...", PlanPageWords);
            // A single order comes in all the same, and waits there for the plan.
            hud.Trade(isBuy: true, "propellant", "fill");
            hud.PressPlan("plan:add");
            StringAssert.Contains(TacSimSailingPlan.NotRead, PlanPageWords);
            StringAssert.Contains("buy reaction mass, fill", hud.RowOf("new0"));
            Assert.IsFalse(hud.IsOn("plan:check") || hud.IsOn("plan:file"));
            hud.PressPlan("plan:drop");
            Follow(GatherMs + 2 * AnswerMs);
            StringAssert.Contains("No answer from the game.", PlanPageWords);
            _server.Silent = false;
            Files("port_fleet_plan");
            hud.AskAgainFor(TacSimSailingPage.Plan);
            _server.Pass(AnsweredMs);
            hud.Trade(isBuy: true, "propellant", "fill");
            hud.PressPlan("plan:add");
            CollectionAssert.IsEmpty(_sent, "it stands under To file");
            CollectionAssert.AreEqual(new[] { "+ship/order buy propellant fill short=partial" }, PassageFeed.Added(hud));
            Assert.IsTrue(hud.IsOn("plan:check"));
        }

        [Test]
        public void TheForecasts_AreReadOnceMore_WhenTheServerSaysFromWhen()
        {
            long now = Sample("port_fleet_plan.json")["now_utc"].AsStrictLong();
            Files("port_fleet_plan", $@"{{ ""/hulls/rows/0/orders_plan/forecasts_from_utc"": {now + 2} }}");
            OpenTrade(TacSimSailingPage.Plan);
            Time.unscaledTime += 1.9f;
            Follow();
            CollectionAssert.IsEmpty(_server.Asked);
            Files("port_fleet_plan");
            Time.unscaledTime += 0.2f;
            Follow();
            CollectionAssert.AreEqual(new[] { Hulls }, _server.Asked);
            Time.unscaledTime += 60f;
            Follow();
            CollectionAssert.AreEqual(new[] { Hulls }, _server.Asked);
        }

        [Test]
        public void TheSheetAndTheDirectory_ShowThePlanOfTheFeed_AndSendNoCommandForIt()
        {
            Files("port_fleet_plan");
            OpenClient();
            Follow();
            CollectionAssert.DoesNotContain(_server.Asked, Hulls);
            _coord.Hud.CharacterSheet.SetOpen(true);
            _sent.Clear();
            Follow();
            Assert.AreEqual(1, _server.Asked.Count(asked => asked.StartsWith("port.fleet") && asked.Contains(@"""hulls""")));
            var step = Sample("port_fleet_plan.json")["hulls"]["rows"][0]["orders_plan"]["steps"]["rows"][2];
            string Step = $"• 3. {step.Str("summary")} [pending] at Stickney Yards";
            int Shown() => _coord.Hud.GetComponentsInChildren<UnityEngine.UI.Text>(true).Count(text => text.text.Contains(Step));
            Assert.AreEqual(1, Shown());
            _coord.Hud.OpsDirectory.SetOpen(true);
            _coord.Hud.OpsDirectory.SelectTab(OpsDirectoryTab.ActiveOps);
            Assert.AreEqual(2, Shown());
            CollectionAssert.IsEmpty(_sent.Where(line => line.StartsWith("+ship")));
        }
    }
}
