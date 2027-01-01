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
                StringAssert.Contains("The plan buys for about 4000cr and sells for about 6000cr, +2000cr before fuel, stores and duty.", hud.SailingPlanRowsForTests.Shown);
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

                // 1. Buy 25t metals exceeds 20t hold AND 15t credit budget (3000cr / 200cr = 15t) -> warns & offers CLAMP 15
                hud.SetSailingLegDraftForTests(isBuy: true, goodSlug: "metals", qty: 25, qtyMode: "count", priceLimitMajor: 210);
                Assert.IsTrue(hud.IsSailingLegPreviewVisible);
                StringAssert.Contains("[LEG CHECK]", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Over Hold", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Short 2000.00cr", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Stickney Yards Bid 280.00cr (+80.00cr/t · Est +2000.00cr)", hud.SailingLegPreviewSummarySnapshot);
                Assert.IsTrue(hud.IsSailingLegClampVisible);
                Assert.AreEqual(15, hud.SailingLegClampQtySnapshot);
                Assert.AreEqual("CLAMP 15", hud.SailingLegClampLabelSnapshot);

                // 2. Clicking CLAMP 15 clamps quantity to 15t -> flips to [LEG FIT] and queues +ship/order buy metals 15 max=210 short=partial
                Assert.IsTrue(hud.TriggerClampSailingLegQtyForTests());
                StringAssert.Contains("[LEG FIT]", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Est 3000.00cr", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Est +1200.00cr", hud.SailingLegPreviewSummarySnapshot);
                Assert.IsFalse(hud.IsSailingLegClampVisible);
                Assert.AreEqual("+ship/order buy metals 15 max=210 short=partial", hud.SailingLegPreviewCommandSnapshot);
                emitted.Clear();
                Assert.IsTrue(hud.TriggerQueueCustomSailingLegForTests());
                CollectionAssert.IsEmpty(emitted, "it stands under To file");
                CollectionAssert.AreEqual(new[] { "+ship/order buy metals 15 short=partial max=210" }, PassageFeed.Added(hud));

                // 3. Sell 20t volatiles exceeds 12t held -> offers CLAMP 12; clamping shows Stickney proceeds 1920.00cr (Net +720.00cr)
                hud.SetSailingLegDraftForTests(isBuy: false, goodSlug: "volatiles", qty: 20, qtyMode: "count", priceLimitMajor: 150);
                StringAssert.Contains("[LEG CHECK]", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Exceeds Hold (20/12t held)", hud.SailingLegPreviewSummarySnapshot);
                Assert.AreEqual(12, hud.SailingLegClampQtySnapshot);
                Assert.IsTrue(hud.TriggerClampSailingLegQtyForTests());
                StringAssert.Contains("[LEG FIT]", hud.SailingLegPreviewSummarySnapshot);
                StringAssert.Contains("Est 1920.00cr @ Stickney Yards (Net +720.00cr)", hud.SailingLegPreviewSummarySnapshot);
                Assert.AreEqual("+ship/order sell volatiles 12 min=150 short=partial", hud.SailingLegPreviewCommandSnapshot);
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

                hud.SetSailingAwaitLegForTests(rigSlot: 2, untilIcHours: 24);
                Assert.AreEqual("+ship/order await tv 2 until=24h", hud.SailingLegPreviewCommandSnapshot);
                StringAssert.Contains("Await Rig #2 parked in bay (cap 24 IC h)", hud.SailingLegPreviewSummarySnapshot);
                Assert.IsTrue(hud.IsSailingLegQueueInteractable);
                Assert.IsTrue(hud.TriggerQueueCustomSailingLegForTests());
                CollectionAssert.IsEmpty(cmds, "it stands under To file");
                CollectionAssert.AreEqual(new[] { "+ship/order await tv 2 until=24h" }, PassageFeed.Added(hud));
                hud.PlanDraft.Close();

                hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, Enumerable.Range(1, 16).Select(i => HullsFeed.Step(i, "stop", HullsFeed.Stop)).ToArray())));
                hud.OpenSailing(TacSimSailingPage.Plan);
                Assert.IsFalse(hud.IsSailingLegQueueInteractable);
                StringAssert.Contains("[NOT NOW]</b></color> The sailing plan has room for 0 more, and this needs 1.", hud.SailingLegPreviewSummarySnapshot);
                Assert.IsFalse(hud.TriggerQueueCustomSailingLegForTests());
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

                // B-177: Cycling Buy -> Sell -> Await TV must NOT leak default "10" into until=10h, and back restores "10"
                hud.SailingLegActionButtonForTests.onClick.Invoke(); // buy -> sell
                hud.SailingLegActionButtonForTests.onClick.Invoke(); // sell -> await
                Assert.AreEqual("+ship/order await tv all", hud.SailingLegPreviewCommandSnapshot,
                    "B-177: Cycling to AWAIT TV must not leak default qty '10' into until=10h");
                hud.SailingLegActionButtonForTests.onClick.Invoke(); // await -> buy
                StringAssert.Contains("buy metals 10", hud.SailingLegPreviewCommandSnapshot,
                    "B-177: Cycling back from AWAIT TV must restore buy qty '10'");

                // B-159: the 12 finished steps of a full plan leave their places free
                hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 12, Enumerable.Range(13, 4).Select(i => HullsFeed.Step(i, "stop", HullsFeed.Stop)).ToArray())));
                hud.OpenSailing(TacSimSailingPage.Plan);
                StringAssert.Contains("4 of 16 steps, 12 finished.", hud.SailingPlanRowsForTests.Shown);
                Assert.AreEqual(4, hud.SailingPlanRowsForTests.Buttons("Skip").Count);
                Assert.IsTrue(hud.IsSailingLegQueueInteractable);

                // B-181: another act on the plan drops the first press of Clear
                hud.SailingPlanRowsForTests.Buttons("Clear").Single().onClick.Invoke();
                Assert.AreEqual(1, hud.SailingPlanRowsForTests.Buttons("CONFIRM Clear").Count);
                hud.SailingPlanRowsForTests.Buttons("Pause").Single().onClick.Invoke();
                Assert.AreEqual(1, hud.SailingPlanRowsForTests.Buttons("Clear").Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
