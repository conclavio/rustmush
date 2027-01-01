using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The page "Filed plan": the filed orders, the new ones behind them, and what each button sends.</summary>
    internal sealed class TacSimPlanPageTests
    {
        private const string Fuel = @"""kind"": ""buy"", ""good"": ""propellant"", ""qty"": ""fill"", ""max_unit_price_minor"": null";

        private static void With(Action<TradeCallStage> check)
        {
            using var stage = new TradeCallStage();
            Time.unscaledTime = 100f;
            try
            {
                stage.Feed();
                Plan(stage);
                stage.Hud.OpenSailing(TacSimSailingPage.Plan);
                check(stage);
            }
            finally { Time.unscaledTime = 0f; }
        }

        private static void Plan(TradeCallStage stage, JsonNode plan = null, Action<JsonNode> with = null)
        {
            var view = HullsFeed.With(plan);
            with?.Invoke(view.Data["rows"].AsArray()[0]);
            stage.Hud.ReadHulls(view);
            // As the client does when a feed has come.
            stage.Hud.RefreshTradeTerminal();
        }

        private static JsonNode Steps(string state, params JsonNode[] steps)
        {
            var plan = HullsFeed.Plan(state, 0, steps);
            plan["next_step_id"] = JsonNode.FromLong(steps.Max(step => step.Long("id")) + 1);
            return plan;
        }

        private static JsonNode Step(int id, string summary, string what, string venue = "ceres", string state = "pending") => HullsFeed.Step(id, summary, what, venue, state);

        private static void Add(TradeCallStage stage, params string[] orders)
        {
            Assert.IsTrue(stage.Hud.AddToPlan("New", orders.Select(order => "+ship/order " + order).ToList()));
            Time.unscaledTime += 1f;
        }

        private static void Checks(TradeCallStage stage, Action<JsonNode> with = null)
        {
            stage.Hud.PressPlan("plan:check");
            var frame = TacSimPlanDraftTests.AnswerTo(stage.Sent.Last(), rev: 3, ship: "#99");
            with?.Invoke(frame);
            stage.Hud.PlanDraft.Observe(frame);
        }

        private static void IsPlain(string words, string where)
        {
            Assert.IsFalse(Regex.IsMatch(words, @"\b(she|her|hers|herself|best|weapon)\b", RegexOptions.IgnoreCase), $"{where}: {words}");
            Assert.IsFalse(Regex.IsMatch(words, @"_|<|\[|tacsim"), $"{where}: {words}");
        }

        // ---- The filed orders ----------------------------------------------------------------------------------------

        [Test]
        public void EachActOfAFiledOrderSendsItsOwnLine_AndOnlyWhatCannotBeUndoneAsksFirst() => With(stage =>
        {
            var hud = stage.Hud;
            Plan(stage, Steps("running", Step(4, "buy reaction mass, fill", Fuel), Step(7, "stop", HullsFeed.Stop), Step(9, "depart for Ceres Freeport now", HullsFeed.Depart("ceres"))));
            void Sends(string id, string line, string asks)
            {
                stage.Sent.Clear();
                hud.PressPlan(id);
                if (asks != null)
                {
                    CollectionAssert.IsEmpty(stage.Sent, id);
                    Assert.AreEqual($"Press again to send: {asks}", hud.Act(id).Line);
                    hud.PressPlan(id);
                }
                Assert.AreEqual(line, stage.Sent.Single(), id);
                // The plan is read again, and the button with it.
                hud.PlanActs.WasRead();
            }
            Sends("4:down", "+ship/order move 4=2", null);
            Sends("9:up", "+ship/order move 9=2", null);
            Sends("7:skip", "+ship/order skip 7", "passes over the step for good, and the one after it runs");
            Sends("7:strike", "+ship/order del 7", "strikes \"stop\"");
            Sends("plan:pause", "+ship/order pause", null);
            Sends("plan:clear", "+ship/order clear", "strikes the whole sailing plan (3 of 16 steps, revision 3)");
            Assert.IsFalse(hud.IsOn("4:up") || hud.IsOn("9:down"));
            Plan(stage, Steps("running", Step(7, "stop", HullsFeed.Stop), Step(9, "depart for Ceres Freeport now", HullsFeed.Depart("ceres"))));
            Sends("9:up", "+ship/order move 9=1", "puts \"depart for Ceres Freeport now\" first, and the ship leaves when it is due");
            Sends("7:down", "+ship/order move 7=2", "puts \"depart for Ceres Freeport now\" first, and the ship leaves when it is due");
        });

        [Test]
        public void AHeldPlanSaysOfEachActThatItRunsAgain() => With(stage =>
        {
            var hud = stage.Hud;
            Plan(stage, Steps("held", Step(1, "buy reaction mass, fill", Fuel, state: "held"), Step(2, "stop", HullsFeed.Stop), Step(3, "stop", HullsFeed.Stop)));
            string Asks(string id)
            {
                hud.PressPlan(id);
                return hud.Act(id).Line.Replace("Press again to send: ", string.Empty);
            }
            Assert.AreEqual("passes over the step for good, and the one after it runs. The plan runs again.", Asks("1:skip"));
            Assert.AreEqual("strikes \"buy reaction mass, fill\". The plan runs again.", Asks("1:strike"));
            Assert.AreEqual("puts \"stop\" first, and the plan runs again", Asks("1:down"));
            Assert.AreEqual("puts \"stop\" first, and the plan runs again", Asks("2:up"));
            Assert.AreEqual("passes over the step for good, and the one after it runs", Asks("2:skip"), "the plan stays held by the first one");
            Assert.AreEqual("sets the sailing plan going again, and a departure on it leaves by itself", Asks("plan:resume"));
            CollectionAssert.IsEmpty(stage.Sent);
            hud.PressPlan("3:up");
            CollectionAssert.AreEqual(new[] { "+ship/order move 3=2" }, stage.Sent, "the held one stays in front");
            StringAssert.Contains("The hold is full.", hud.PlanPage.Words);
            StringAssert.Contains("| at ceres · held | held |", hud.RowOf("order1"));
        });

        [Test]
        public void NothingBesideAnOrderMovesWhileItsStateChanges() => With(stage =>
        {
            var hud = stage.Hud;
            List<(float, float)> Places() => new[] { "1:up", "1:down", "1:skip", "1:strike" }.Select(id => (hud.Act(id).Root.anchoredPosition.x, hud.Act(id).Root.sizeDelta.x)).ToList();
            List<(float, float)> first = null;
            foreach (var (plan, step) in new[] { ("running", "pending"), ("held", "held"), ("paused", "pending"), ("running", "inflight") })
            {
                Plan(stage, Steps(plan, Step(1, "sell metal concentrate, all", HullsFeed.Sell("metals"), state: step)));
                first ??= Places();
                CollectionAssert.AreEqual(first, Places(), $"{plan}, {step}");
            }
            Plan(stage, Steps("running", Step(1, "sell metal concentrate, all", HullsFeed.Sell("metals"))));
            hud.PressPlan("1:strike");
            Assert.AreEqual("Confirm", hud.Act("1:strike").Says);
            CollectionAssert.AreEqual(first, Places(), "while it waits");
        });

        [Test]
        public void AnOrderAtTheCounterHasItsReasonOnce_AndAllItsActsAreOff() => With(stage =>
        {
            Plan(stage, Steps("running", Step(1, "stop", HullsFeed.Stop), Step(2, "stop", HullsFeed.Stop)));
            StringAssert.Contains("waits for Resume after the stop", stage.Hud.RowOf("order2"));
            const string Reason = "Order 1 is being carried out at the counter; it cannot be changed now.";
            var step = Step(1, "stop", HullsFeed.Stop, state: "inflight");
            foreach (string gate in new[] { "move", "skip", "strike" }) (step[$"can_{gate}"], step[$"{gate}_blocked_text"]) = (JsonNode.FromBool(false), JsonNode.FromString(Reason));
            var plan = Steps("running", step);
            plan["next_due"]["state"] = JsonNode.FromString("inflight");
            Plan(stage, plan);
            string row = stage.Hud.RowOf("order1");
            StringAssert.Contains("is being carried out | at the counter", row);
            Assert.AreEqual(2, row.Split(new[] { Reason }, StringSplitOptions.None).Length, row);
            Assert.IsFalse(new[] { "1:up", "1:down", "1:skip", "1:strike" }.Any(stage.Hud.IsOn));
        });

        // ---- To file -------------------------------------------------------------------------------------------------

        [Test]
        public void NewOrdersStandBehindTheFiledOnesWithTheirNumbersAndWhereTheyRun() => With(stage =>
        {
            var hud = stage.Hud;
            StringAssert.Contains(TacSimPlanRows.NoneYet, hud.PlanPage.Words);
            Add(stage, "buy metals 20 max=210 short=hold", "depart stickney", "sell metals all");
            StringAssert.StartsWith("buy metal concentrate, 20 t, not over 210.00cr/t, if short hold | at Ceres Freeport · runs as soon as it is filed | not checked", hud.RowOf("new0"), "without a plan nobody knows the numbers");
            StringAssert.Contains("at Ceres Freeport · waits for the order before", hud.RowOf("new1"));
            StringAssert.Contains("at Stickney Yards · waits for the order before", hud.RowOf("new2"));
            Plan(stage, Steps("running", Step(6, "stop", HullsFeed.Stop)));
            StringAssert.StartsWith("7 | buy metal concentrate", hud.RowOf("new0"));
            StringAssert.Contains("waits for Resume after the stop", hud.RowOf("new0"));
            StringAssert.StartsWith("9 | sell metal concentrate, all", hud.RowOf("new2"));
            StringAssert.Contains("3 orders", hud.RowOf(TacSimPlanRows.ToFile));
            StringAssert.StartsWith(TacSimPlanRows.NewRule, hud.RowOf(TacSimPlanRows.Rule));
            CollectionAssert.IsEmpty(stage.Sent);
        });

        [Test]
        public void ACheckPutsAPillOnEachRow_AndOnePressFiles() => With(stage =>
        {
            var hud = stage.Hud;
            Add(stage, "buy metals 20", "depart titan");
            Checks(stage, frame =>
            {
                frame["refused_count"] = JsonNode.FromLong(1);
                frame["orders"].AsArray()[0]["summary"] = JsonNode.FromString("buy metal concentrate, 20 t of the server");
                frame["orders"].AsArray()[1]["refused_text"] = JsonNode.FromString("No passage leaves for that port.");
            });
            StringAssert.StartsWith("buy metal concentrate, 20 t of the server | at Ceres Freeport · runs as soon as it is filed | checked", hud.RowOf("new0"));
            StringAssert.StartsWith("depart for Ligeia Terminal now |", hud.RowOf("new1"), "a refused one keeps the sentence of the client");
            StringAssert.Contains("| refused |", hud.RowOf("new1"));
            StringAssert.EndsWith("No passage leaves for that port.", hud.RowOf("new1"));
            Assert.IsFalse(hud.IsOn("plan:file"));
            hud.PressPlan("new1:remove");
            StringAssert.Contains("| not checked", hud.RowOf("new0"), "any change makes the answer one to other orders");
            Checks(stage);
            stage.Sent.Clear();
            hud.PressPlan("plan:file");
            CollectionAssert.AreEqual(new[] { "+ship/order file rev=3 from=stickney buy metals 20" }, stage.Sent);
            Assert.AreEqual("Sent", hud.Act("plan:file").Says);
            Assert.IsFalse(hud.IsOn("new0:remove") || hud.IsOn("plan:drop"));
        });

        [Test]
        public void TheRowsOfNewOrdersMoveWithoutASecondPress_AndAQuickHandMovesNoOther() => With(stage =>
        {
            var hud = stage.Hud;
            Add(stage, "buy metals 1", "buy metals 2", "buy metals 3");
            string Amounts() => string.Join(",", hud.PlanDraft.Orders.Select(order => order.Text.Split(' ')[2]));
            Assert.IsFalse(hud.IsOn("new0:up") || hud.IsOn("new2:down"));
            hud.PressPlan("new2:up");
            Assert.AreEqual("1,3,2", Amounts());
            hud.PressPlan("new0:remove");
            Assert.AreEqual("3,2", Amounts());
            hud.Act("new0:remove").Button.onClick.Invoke();
            Assert.AreEqual("3,2", Amounts(), "the second press of a double click falls on another order");
            hud.PressPlan("new0:down");
            Assert.AreEqual("2,3", Amounts());
            hud.PressPlan("plan:drop");
            Assert.AreEqual(0, hud.PlanDraft.Orders.Count);
            CollectionAssert.IsEmpty(stage.Sent);
        });

        [Test]
        public void ALimitThatIsTypedStaysInItsField_AndABadOneTakesEveryPill() => With(stage =>
        {
            var hud = stage.Hud;
            Add(stage, "buy metals 20 max=210", "stop");
            UnityEngine.UI.InputField Field() => ((TacSimKitFieldPart)hud.PlanPage.List.Table.PartOf("new0")).Input;
            var field = Field();
            field.text = "19";
            hud.Sailing.Draw();
            Assert.AreEqual((field, "19", "19"), (Field(), field.text, hud.PlanDraft.Orders[0].Limit));
            StringAssert.Contains("not over 19.00cr/t", hud.RowOf("new0"));
            field.text = "19.5";
            StringAssert.Contains("A price limit is a whole number of credits, or nothing.", hud.RowOf("new0"));
            StringAssert.DoesNotContain("not checked", hud.RowOf("new0") + hud.RowOf("new1"));
            Assert.IsFalse(hud.IsOn("plan:check"));
            field.text = "2000000";
            StringAssert.Contains("A price limit is at most 1,000,000 credits.", hud.RowOf("new0"));
            field.text = string.Empty;
            Assert.IsTrue(hud.IsOn("plan:check"));
        });

        [Test]
        public void TheNextDepartureHasItsFigures_AndAnotherOneHasNone() => With(stage =>
        {
            PassageFeed.Need("stickney", 56, 6, 462_240);
            Add(stage, "depart stickney", "depart ceres");
            string row = stage.Hud.RowOf("new0");
            StringAssert.Contains("At the load now: 5 h 21 min (5.4 game days). Takes 56 of 40 t of fuel and 6 of 60 crew-days of provisions. 16 t of fuel short.", row);
            StringAssert.DoesNotContain("At the load now", stage.Hud.RowOf("new1"));
            Plan(stage, Steps("running", Step(1, "stop", HullsFeed.Stop)));
            StringAssert.DoesNotContain("At the load now", stage.Hud.RowOf("new0"), "nobody knows the load after the stop");
        });

        [Test]
        public void ADepartureWithPicksOfItsOwnIsAskedForAsItWillLeave() => With(stage =>
        {
            PassageFeed.Need("stickney", 56, 6, 462_240);
            Add(stage, "depart stickney arrive=+10h fuel=90");
            StringAssert.Contains("At the load now: 10 h 00 min (10.0 game days).", stage.Hud.RowOf("new0"));
            stage.Hud.PressPlan("plan:drop");
            Add(stage, "depart stickney arrive=+8h");
            StringAssert.Contains("At the load now: 8 h 00 min (8.0 game days).", stage.Hud.RowOf("new0"));
        });

        [Test]
        public void FuelAndProvisionsGoInFrontOfTheDepartureThatHasNone() => With(stage =>
        {
            var hud = stage.Hud;
            void IsOff(string why) => Assert.AreEqual((false, why), (hud.IsOn("plan:fills"), hud.Act("plan:fills").Line));
            IsOff("Add a departure first.");
            Add(stage, "sell metals all", "depart stickney", "depart ceres");
            hud.PressPlan("plan:fills");
            string[] Orders() => hud.PlanDraft.Orders.Select(order => order.Text).ToArray();
            CollectionAssert.AreEqual(new[] { "sell metals all", "buy propellant fill", "buy provisions fill", "depart stickney", "depart ceres" }, Orders());
            hud.PressPlan("plan:fills");
            CollectionAssert.AreEqual(new[] { "buy propellant fill", "buy provisions fill", "depart ceres" }, Orders().Skip(4));
            IsOff("Each departure has them.");
            hud.PressPlan("plan:drop");
            Plan(stage, Steps("running", Enumerable.Range(1, 14).Select(id => Step(id, "stop", HullsFeed.Stop)).ToArray()));
            Add(stage, "depart stickney");
            IsOff("The sailing plan has room for 1 more, and this needs 2.");
            hud.PressPlan("plan:drop");
            Plan(stage, Steps("running", Step(1, "out", HullsFeed.Depart("ahuna"))));
            Add(stage, "depart ceres");
            IsOff("A pad has no market.");
            CollectionAssert.IsEmpty(stage.Sent);
        });

        [Test]
        public void TheWayBackIsThereOnlyWithAGoodThatGains() => With(stage =>
        {
            var rows = new[] { new TacSimWayBackRow { Good = "industrial_parts", Name = "yard fittings", Orders = new[] { "a", "b", "c", "d" } } };
            int opened = 0;
            TacSimAct Act() => TacSimPlanActs.WayBack(stage.Hud, rows, () => opened++);
            Assert.IsNull(TacSimPlanActs.WayBack(stage.Hud, new List<TacSimWayBackRow>(), () => { }));
            Act().Local();
            Assert.AreEqual((1, "Load for the way back"), (opened, Act().Label));
            Plan(stage, Steps("running", Enumerable.Range(1, 14).Select(id => Step(id, "stop", HullsFeed.Stop)).ToArray()));
            Assert.AreEqual(("The sailing plan has room for 2 more, and this needs 4.", false), (Act().Reason, Act().IsOn));
        });

        // ---- The page ------------------------------------------------------------------------------------------------

        [Test]
        public void ThePlanSaysWhatItBuysAndSells_ButNotWhileAnOrderIsAtTheCounter() => With(stage =>
        {
            stage.Bulletin = @"{""by_good"":{""metals"":[{""venue"":""ceres"",""port_id"":""ceres"",""port_name"":""Ceres Freeport"",""best_ask_minor"":20000,""best_ask_qty"":50,""is_current_port"":true},
                {""venue"":""stickney"",""port_id"":""stickney"",""port_name"":""Stickney Yards"",""best_bid_minor"":25050,""best_bid_qty"":50}]}}";
            stage.Feed();
            JsonNode[] Run(string state) => new[] { Step(1, "buy", HullsFeed.Buy("metals", 20), state: state), Step(2, "out", HullsFeed.Depart("stickney")), Step(3, "sell", HullsFeed.Sell("metals"), "stickney") };
            Plan(stage, Steps("running", Run("pending")));
            StringAssert.Contains("The plan buys for about 4,000 cr and sells for about 5,010 cr, +1,010 cr before fuel, stores and duty.", stage.Hud.PlanPage.Words);
            Plan(stage, Steps("running", Run("inflight")));
            StringAssert.DoesNotContain("The plan buys", stage.Hud.PlanPage.Words);
        });

        [Test]
        public void TheOrdersTakeWhatTheCardAndTheFootLeave_AtBothHeights() => With(stage =>
        {
            var hud = stage.Hud;
            Plan(stage, Steps("held", Step(1, "buy reaction mass, fill", Fuel, state: "held")));
            Add(stage, "depart stickney");
            foreach (float high in new[] { 617f, 563f })
            {
                hud.PlanPage.Draw(new Vector2(1066f, high));
                var orders = (RectTransform)hud.PlanPage.Root.Find("PlanOrders");
                float top = -orders.offsetMax.y, foot = top + orders.sizeDelta.y;
                Assert.AreEqual((712f, hud.PlanPage.Card.sizeDelta.y + 10f), (orders.sizeDelta.x, top));
                // Under it stand a line, a sentence of one line and the buttons.
                float check = -hud.Act("plan:check").Root.anchoredPosition.y;
                Assert.AreEqual(high - 40f, check);
                Assert.That(foot, Is.InRange(check - 80f, check - 30f));
                Assert.AreEqual(high - 44f, -hud.Act("plan:add").Root.anchoredPosition.y, "the button of the form ends with the page");
            }
        });

        [Test]
        public void OnlyTheOtherShipsStandUnderTheOrders() => With(stage =>
        {
            const string Legs = @"{""stopped_text"":null,""pending"":null,""departed"":null,""legs"":[{""to_name"":""Kirkwood"",""is_done"":true,""due_ic"":1},{""to_name"":""Ceres Freeport"",""is_done"":false,""due_ic"":null}]}";
            var hulls = HullsFeed.With();
            var mine = hulls.Data["rows"].AsArray()[0];
            mine["voyage"] = JsonNode.Parse(Legs);
            hulls.Data["rows"].Add(JsonNode.Parse($@"{{""hull_id"":""#7"",""hull_name"":""Wren"",""is_commanded"":false,""voyage"":{Legs}}}"));
            hulls.Data["rows"].Add(JsonNode.Parse(@"{""hull_id"":""#8"",""hull_name"":""Finch"",""is_commanded"":false,""voyage"":{""stopped_text"":null,""legs"":[]}}"));
            stage.Hud.ReadHulls(hulls);
            stage.Hud.Sailing.Draw();
            Assert.AreEqual("Wren | Leg 1 to Kirkwood: passed Leg 2 to Ceres Freeport: arrival time unknown | under way", stage.Hud.RowOf("ship#7"));
            foreach (string key in new[] { "ship#99", "ship#8" }) Assert.IsNull(stage.Hud.RowOf(key), key);
        });

        [Test]
        public void WithoutAConnectionTheOrdersStay_AndThePageSaysWhyOnce()
        {
            var picture = ScreenPictures.All.Single(one => one.Id == "sailing-draft-new");
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            stage.Hud.BindWsClient(stage.Server.Client);
            Assert.IsTrue(stage.Hud.IsOn("plan:check"));
            stage.SetConnection(MushWsConnectionState.Reconnecting, 8.0);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Sailing.Draw();
            string why = stage.Hud.WhyNothingGoes, words = stage.Hud.PlanWords();
            Assert.IsNotNull(why);
            Assert.AreEqual(2, words.Split(new[] { why }, StringSplitOptions.None).Length, words);
            Assert.AreEqual((3, false, false, true), (stage.Hud.PlanDraft.Orders.Count, stage.Hud.IsOn("plan:check"), stage.Hud.IsOn("plan:file"), stage.Hud.IsOn("plan:drop")));
        }

        [Test]
        public void EscClosesTheListOfTheFormBeforeTheWindow() => With(stage =>
        {
            var hud = stage.Hud;
            Time.unscaledTime += 1f;
            hud.PlanPage.Form.Part<TacSimKitBox>("good").Button.onClick.Invoke();
            Assert.IsTrue(hud.PlanPage.Form.Goods.IsOpen);
            hud.LeaveTradeTerminal();
            Assert.AreEqual((false, true), (hud.PlanPage.Form.Goods.IsOpen, hud.IsTradePanelOpen));
            hud.LeaveTradeTerminal();
            Assert.IsFalse(hud.IsTradePanelOpen);
        });

        [Test]
        public void NoStateOfThePageCallsTheShipAPerson_OrShowsACode() => With(stage =>
        {
            var hud = stage.Hud;
            TacSimOwnTime.NowForTests = 1_000_000L;
            foreach (string state in new[] { "running", "held", "paused" })
                foreach (string due in new[] { "next_tick", "scheduled", "parking", "docking", "inflight" })
                {
                    var plan = Steps(state, Step(1, "buy reaction mass, fill", Fuel), Step(2, "depart for Ceres Freeport now", HullsFeed.Depart("ceres")), Step(3, "stop", HullsFeed.Stop));
                    if (state == "running")
                    {
                        plan["next_due"]["state"] = JsonNode.FromString(due == "parking" || due == "docking" ? "waiting" : due);
                        plan["next_due"]["waits_for"] = due == "parking" || due == "docking" ? JsonNode.FromString(due) : JsonNode.Null;
                    }
                    Plan(stage, plan);
                    IsPlain(hud.PlanPage.Words.Replace("at ceres", string.Empty), $"{state}, {due}");
                }
            Add(stage, "buy metals 20 max=210 short=skip", "await tv all until=24h", "depart stickney at=+15m until=+1h via=kirkwood_depot arrive=+8h fuel=30");
            foreach (TacSimOrderForm kind in Enum.GetValues(typeof(TacSimOrderForm)))
            {
                hud.Show(kind);
                IsPlain(hud.PlanPage.Words.Replace("at ceres", string.Empty), kind.ToString());
            }
        });

        /// <summary>The server stops before it looks at the orders, when the plan is another one or has no room.</summary>
        [Test]
        public void ASetThatIsRefusedAsAWholeHasNoCheckedOrder() => With(stage =>
        {
            Add(stage, "buy metals 20", "depart stickney");
            Checks(stage, frame => frame["refused_text"] = JsonNode.FromString("The sailing plan is at revision 5, and this was for revision 3."));
            foreach (string row in new[] { "new0", "new1" }) StringAssert.Contains("| not checked", stage.Hud.RowOf(row));
            StringAssert.Contains("The sailing plan is at revision 5", stage.Hud.PlanPage.Words);
            Checks(stage);
            foreach (string row in new[] { "new0", "new1" }) StringAssert.Contains("| checked", stage.Hud.RowOf(row));
        });

        [Test]
        public void ThatTheyAreFiledIsSaidOnlyUntilThePlanIsChangedAgain() => With(stage =>
        {
            var hud = stage.Hud;
            void Files()
            {
                Add(stage, "buy metals 20", "depart stickney");
                Checks(stage);
                hud.PressPlan("plan:file");
                var filed = TacSimPlanDraftTests.AnswerTo(stage.Sent.Last(), rev: 4, ship: "#99");
                for (int i = 0; i < 2; i++) filed["orders"].AsArray()[i]["id"] = JsonNode.FromLong(i + 2);
                hud.PlanDraft.Observe(filed);
            }
            void Reads(int rev, params JsonNode[] steps)
            {
                var plan = HullsFeed.Plan("running", 1, steps);
                plan["rev"] = JsonNode.FromLong(rev);
                Plan(stage, plan);
            }
            const string Said = "Filed: orders 2 and 3 are on the plan.";
            Files();
            Reads(3, Step(1, "stop", HullsFeed.Stop));
            StringAssert.Contains(Said, hud.PlanPage.Words, "an older answer");
            Reads(4, Step(3, "out", HullsFeed.Depart("stickney")));
            StringAssert.Contains(Said, hud.PlanPage.Words, "an order has run, and nobody has changed the plan");
            Reads(5);
            StringAssert.DoesNotContain("Filed: orders", hud.PlanPage.Words);
            hud.Sailing.Show(TacSimSailingPage.Departure);
            hud.Sailing.Show(TacSimSailingPage.Plan);
            StringAssert.DoesNotContain("Filed: orders", hud.PlanPage.Words);
        });

        /// <summary>In the head both buttons can have a reason, and the one beside can be on.</summary>
        [Test]
        public void AReasonInTheHeadEndsWithItsOwnButton() => With(stage =>
        {
            var table = stage.Hud.PlanPage.List.Table;
            TacSimAct Act(string id, string why) => new TacSimAct { Id = id, Label = id == "left" ? "Fuel and provisions for the departure" : "Load for the way back", Reason = why, Local = why == null ? () => { } : (Action)null };
            float End(string left, string right, string says)
            {
                table.Draw(new[] { new TacSimKitTableRow { Key = "head", Group = "To file", Acts = new[] { Act("left", left), Act("right", right) } } }, 712f, false);
                var line = table.ButtonOf("head").Root.parent.GetComponentsInChildren<UnityEngine.UI.Text>().Single(text => text.text == says);
                var box = (RectTransform)line.transform.parent;
                return box.anchoredPosition.x + box.sizeDelta.x;
            }
            float EndOf(int act) => table.ButtonOf("head", act).Root.anchoredPosition.x + table.ButtonOf("head", act).Root.sizeDelta.x;
            Assert.AreEqual(End("Add one.", null, "Add one."), EndOf(0), 2f);
            Assert.AreEqual(End(null, "Under way", "Under way"), EndOf(1), 2f);
            Assert.AreEqual(End("No room.", "No room.", "No room."), EndOf(1), 2f, "for both");
        });

        [Test]
        public void WhatTheSecondPressDoesIsAlwaysInSight_AndTheButtonStays()
        {
            var picture = ScreenPictures.All.Single(one => one.Id == "sailing-plan-armed");
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            var page = stage.Hud.PlanPage;
            const string Says = "Press again to send: strikes \"stop\"";
            var box = (RectTransform)page.Root.Find("PlanOrders");
            int inFoot = 0, inList = 0;
            for (float high = 700f; high >= 300f; high -= 7f)
            {
                page.Draw(new Vector2(1066f, high));
                Assert.AreEqual(("Confirm", 0f), (stage.Hud.Act("7:strike").Says, page.List.Down), "nothing scrolls");
                bool isInFoot = page.Root.GetComponentsInChildren<UnityEngine.UI.Text>().Count(text => text.text == Says) == 2;
                var deed = page.List.Deed.Value;
                Assert.AreEqual(Says, deed.Says);
                if (!isInFoot) Assert.LessOrEqual(deed.Needs, box.sizeDelta.y, $"{high}");
                if (isInFoot) inFoot++;
                else inList++;
                float under = -box.anchoredPosition.y + box.sizeDelta.y;
                Assert.LessOrEqual(under, high - 20f, "the foot has its room");
            }
            Assert.IsTrue(inFoot > 5 && inList > 5, $"{inFoot}, {inList}");
            // It is over: the foot has its own words again.
            page.Draw(new Vector2(1066f, 400f));
            TacSimSecondPress.DropWaiting();
            page.Draw(new Vector2(1066f, 400f));
            StringAssert.DoesNotContain(Says, page.Words);
            StringAssert.Contains("The sailing plan has room for 9 more.", page.Words);
        }
    }
}
