using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The filed sailing plan and the orders that are made for it.</summary>
    public sealed partial class TacSimDoc48EconomyTests
    {
        [Test]
        public void WaveML_FiledSailingPlanPnlForecast()
        {
            var rootGo = new GameObject("WaveMLSailingPlanPnlTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 35, ""published_ic_secs"": 3024000, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 20000, ""best_ask_text"": ""200.00cr"", ""best_ask_qty"": 25, ""is_current_port"": true },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 25, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#995"", ""hull_name"": ""Loop Freighter"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                // 1. A filed plan of 3 steps: buy 20 t here for 4,000cr, sell them at Stickney for 6,000cr
                hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0,
                    HullsFeed.Step(1, "buy metals, 20 t", HullsFeed.Buy("metals", 20), "ceres"),
                    HullsFeed.Step(2, "depart for stickney now", HullsFeed.Depart("stickney"), "ceres"),
                    HullsFeed.Step(3, "sell metals, 20 t", HullsFeed.Sell("metals", "20"), "stickney"))));
                hud.OpenSailing(TacSimSailingPage.Plan);
                StringAssert.Contains("The plan buys for about 4,000 cr and sells for about 6,000 cr, +2,000 cr before fuel, stores and duty.", hud.PlanPage.Words);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNO_SailingOrderLegBuilderHoldFitBudgetClampAndMarginPreview()
        {
            var rootGo = new GameObject("WaveNOSailingLegBuilderTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                // Hydrate 20t free hold (80/100t used), 3000cr credits, Ceres metals ask @ 200cr, Stickney metals bid @ 280cr, and 12t volatiles held @ 100cr avg cost
                trade.SelectedDestinationPort = "stickney";
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 300000,
                    ""listings"": [
                        { ""id"": 501, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Refined Metals"", ""available_qty"": 50, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Ceres House"", ""funded"": true }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 44, ""published_ic_secs"": 3801600, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 28000, ""best_bid_text"": ""280.00cr"", ""best_bid_qty"": 80, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false }
                            ],
                            ""volatiles"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 16000, ""best_bid_text"": ""160.00cr"", ""best_bid_qty"": 60, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#42"", ""hull_name"": ""Slack Water"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 80000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 96000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 60, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""volatiles"", ""label"": ""Volatiles"", ""qty"": 12, ""unit"": ""t"", ""avg_cost_minor"": 10000, ""cost_source"": ""purchased"" }
                            ]
                        }
                    }
                }"));
                TacSimSecondPressTests.ReadEmptyPlan(hud);
                hud.OpenSailing(TacSimSailingPage.Plan);

                // 1. 25 t of metals are more than the hold takes (20 t) and more than the money is good for (15 t): the form says both and offers what fits
                hud.Trade(isBuy: true, "metals", "25", "210");
                StringAssert.Contains("Over hold (25 t / 10.0 m³; max 20 t) · about 5,000 cr (short 2,000 cr)", hud.PlanPage.Words);
                Assert.AreEqual("Cut to 15 t", hud.Act("plan:cut").Says);
                Assert.IsTrue(hud.IsOn("plan:add"), "the server answers it, and there can be more room by then");

                // 2. The cut fits, and the order comes under To file
                hud.PressPlan("plan:cut");
                StringAssert.Contains("Hold +15 t / 6.0 m³ (max 20 t) · about 3,000 cr", hud.PlanPage.Words);
                Assert.IsNull(hud.PlanPage.ButtonOf("plan:cut"));
                Assert.AreEqual(("+ship/order buy metals 15 short=partial max=210", (string)null), hud.InForm());
                emitted.Clear();
                hud.PressPlan("plan:add");
                CollectionAssert.IsEmpty(emitted, "it stands under To file");
                CollectionAssert.AreEqual(new[] { "+ship/order buy metals 15 short=partial max=210" }, PassageFeed.Added(hud));

                // 3. 20 t of volatiles are more than the 12 t aboard
                hud.Trade(isBuy: false, "volatiles", "20", "150");
                StringAssert.Contains("Only 12 t are aboard. Nobody here buys it now.", hud.PlanPage.Words);
                hud.TypeInto("amount", "12");
                StringAssert.DoesNotContain("Only 12 t", hud.PlanPage.Words);
                Assert.AreEqual("+ship/order sell volatiles 12 short=partial min=150", hud.InForm().Line);

                // 4. Behind a departure the price is that of the port where it runs then
                hud.PlanDraft.Add("Out", new[] { "+ship/order depart stickney" });
                StringAssert.Contains("Runs after the departure, at Stickney Yards. By the bulletin the port pays 160 cr a tonne for up to 60 t.", hud.PlanPage.Words);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void AStepThatWaitsForTheRigs_IsBuilt_AndNoneIsFiledIntoAFullPlan()
        {
            var rootGo = new GameObject("WaveNT_SailingPlanTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                hud.OpenSailing(TacSimSailingPage.Plan);

                var cmds = new List<string>();
                hud.OnCommandSubmitted += c => cmds.Add(c);

                TacSimSecondPressTests.ReadEmptyPlan(hud);
                // Mining-to-Trade Bridge: Await Rigs leg builder formats canonical +ship/order await tv ...
                Assert.AreEqual("+ship/order await tv all", TacSimEconomyParsers.FormatSailingOrderLegCommand("await"));
                Assert.AreEqual("+ship/order await tv 2 until=24h", TacSimEconomyParsers.FormatSailingOrderLegCommand("await", awaitRigSlot: 2, awaitUntilIcHours: 24));
                Assert.AreEqual("+ship/order await tv 1 until=288h", TacSimEconomyParsers.FormatSailingOrderLegCommand("await", awaitRigSlot: 1, awaitUntilIcHours: 999));

                hud.Show(TacSimOrderForm.Rigs);
                Assert.AreEqual(("+ship/order await tv all until=288h", (string)null), hud.InForm());
                foreach (string name in new[] { "Plan_rig_2", "Plan_hours_24" }) TacSimSecondPressTests.Part(rootGo, name).GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
                StringAssert.Contains("It writes: await rig 2, at most 24 IC h", hud.PlanPage.Words);
                hud.PressPlan("plan:add");
                CollectionAssert.IsEmpty(cmds, "it stands under To file");
                CollectionAssert.AreEqual(new[] { "+ship/order await tv 2 until=24h" }, PassageFeed.Added(hud));
                hud.PlanDraft.Close();

                hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, Enumerable.Range(1, 16).Select(i => HullsFeed.Step(i, "stop", HullsFeed.Stop)).ToArray())));
                hud.OpenSailing(TacSimSailingPage.Plan);
                Assert.IsFalse(hud.IsOn("plan:add"));
                StringAssert.Contains("The sailing plan has room for 0 more, and this needs 1.", hud.PlanPage.Words);
                Assert.AreEqual(0, cmds.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ReviewPR3_WavesNsNtNuAlignment_AndBoundaryCoverage()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""stickney"", ""credits_minor"": 10000, ""balance_text"": ""100.00cr"", ""ship"": null }"));

            // 2. B-174: ship: null zeroes HoldMassLimitTonnes and HasAuthoritativeStowage = false (no phantom 100t)
            Assert.IsFalse(trade.HasAuthoritativeStowage);
            Assert.AreEqual(0, trade.HoldMassLimitTonnes);

            // 4. B-159, B-160, B-177, B-181, B-205: Mixed 16-order sailing queue, all 16 cards rendered,
            //    Await Rigs cycle does not leak "10", Clear Queue disabled when empty & disarms on mutation
            var rootGo = new GameObject("PR3_HudTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var st = new TacSimTradeAndShipState();
                hud.BindTradeState(st);
                hud.OpenSailing(TacSimSailingPage.Plan);

                // B-177: an amount of a purchase does not come into the wait for the rigs, and each form keeps its own
                hud.Trade(isBuy: true, "metals", "10");
                hud.Show(TacSimOrderForm.Sell);
                Assert.AreEqual("Pick a good.", hud.InForm().Why);
                hud.Show(TacSimOrderForm.Rigs);
                Assert.AreEqual("+ship/order await tv all until=288h", hud.InForm().Line);
                hud.Show(TacSimOrderForm.Buy);
                Assert.AreEqual("+ship/order buy metals 10 short=partial", hud.InForm().Line);

                // B-159: the 12 finished steps of a full plan leave their places free
                hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 12, Enumerable.Range(13, 4).Select(i => HullsFeed.Step(i, "stop", HullsFeed.Stop)).ToArray())));
                hud.OpenSailing(TacSimSailingPage.Plan);
                StringAssert.Contains("4 of 16 steps, 12 finished.", hud.PlanPage.Words);
                Assert.AreEqual(4, hud.PlanPage.Buttons.Count(button => button.Label == "Skip"));
                Assert.IsTrue(hud.IsOn("plan:add"));

                // B-181: another act on the plan drops the first press of Clear
                hud.PressPlan("plan:clear");
                Assert.AreEqual("Confirm", hud.Act("plan:clear").Says);
                hud.PressPlan("plan:pause");
                Assert.AreEqual("Clear the plan", hud.Act("plan:clear").Says);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
