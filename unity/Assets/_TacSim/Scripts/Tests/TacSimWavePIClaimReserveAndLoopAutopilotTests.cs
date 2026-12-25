using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave PI: Mining Claim Work-Floor & Renewal Cash-Reserve Planner + Multi-Leg Loop Autopilot Sequencer.
    /// </summary>
    public sealed class TacSimWavePIClaimReserveAndLoopAutopilotTests
    {
        private static TacSimTradeAndShipState BuildWavePITradeFixture(long creditsMinor = 2000000L)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""port_name"": ""Ceres"",
                ""credits_minor"": {creditsMinor},
                ""balance_text"": ""{creditsMinor / 100.0:0.00}cr"",
                ""listings"": [
                    {{ ""id"": 1, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metals"", ""available_qty"": 30, ""unit_price_minor"": 15000, ""price_text"": ""150.00cr"", ""vendor_name"": ""Ceres House"", ""funded"": true }},
                    {{ ""id"": 2, ""side"": ""bid"", ""good"": ""volatiles"", ""good_label"": ""Volatiles"", ""available_qty"": 30, ""unit_price_minor"": 14000, ""price_text"": ""140.00cr"", ""vendor_name"": ""Ceres House"", ""funded"": true }}
                ],
                ""market_bulletins"": {{
                    ""published_ic_day"": 14,
                    ""cadence"": ""daily"",
                    ""by_good"": {{
                        ""metals"": [
                            {{ ""port_id"": ""ceres"", ""port_name"": ""Ceres"", ""best_ask_minor"": 15000, ""best_ask_qty"": 30, ""best_bid_minor"": 14000, ""best_bid_qty"": 30, ""is_current_port"": true }},
                            {{ ""port_id"": ""stickney"", ""port_name"": ""Stickney"", ""best_ask_minor"": 28000, ""best_ask_qty"": 30, ""best_bid_minor"": 25000, ""best_bid_qty"": 30, ""is_current_port"": false }}
                        ],
                        ""volatiles"": [
                            {{ ""port_id"": ""ceres"", ""port_name"": ""Ceres"", ""best_ask_minor"": 15000, ""best_ask_qty"": 30, ""best_bid_minor"": 14000, ""best_bid_qty"": 30, ""is_current_port"": true }},
                            {{ ""port_id"": ""stickney"", ""port_name"": ""Stickney"", ""best_ask_minor"": 9000, ""best_ask_qty"": 30, ""best_bid_minor"": 8000, ""best_bid_qty"": 30, ""is_current_port"": false }}
                        ]
                    }}
                }},
                ""ship"": {{
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""unit_id"": ""tacsim.unit.dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {{
                        ""cargo_kg"": 0,
                        ""cargo_limit_kg"": 60000,
                        ""cargo_l"": 0,
                        ""cargo_limit_l"": 80000,
                        ""tank_kg"": 60000,
                        ""tank_limit_kg"": 80000,
                        ""stores_days"": 60,
                        ""stores_limit_days"": 120,
                        ""items"": []
                    }}
                }}
            }}"));
            return trade;
        }

        private static JsonNode[] Claims => new[] { ClaimsFeed.Own("ahuna", "Ahuna Flank", "A", 52, 50), ClaimsFeed.Own("occator", "Occator Rim", "C", 40, 100) };

        [Test]
        public void BuildClaimWorkFloorReserveAdvisor_CalculatesProspectorTripsPaperedFloorAndCashReserve()
        {
            var trade = BuildWavePITradeFixture(250000L); // 2,500cr
            var plan = TacSimEconomyParsers.BuildClaimWorkFloorReserveAdvisor(ClaimsFeed.Facts(Claims), trade);

            Assert.AreEqual(2, plan.ClaimsCount);
            Assert.AreEqual(1, plan.ReadyToRenewCount);
            Assert.AreEqual(1, plan.NeedsWorkCount);
            Assert.AreEqual(400000L, plan.TotalRenewalReserveMinor);
            Assert.AreEqual(150000L, plan.ReserveCashGapMinor);
            Assert.AreEqual(60, plan.TotalRemainingTonnes);
            Assert.AreEqual(5, plan.TotalProspectorTripsRemaining, "ceil(60t / 12t) = 5 Prospector trips.");
            Assert.AreEqual("renew_ready", plan.Status);
            Assert.AreEqual("A", plan.Claims[0].Block);
            Assert.IsTrue(plan.Claims[0].CanRenew);
            Assert.AreEqual("C", plan.Claims[1].Block);
            Assert.IsTrue(plan.Claims[1].IsPaperedFloor);
            Assert.AreEqual("+claim/renew ahuna_port A go", plan.TopAct.Command);
            Assert.AreEqual(string.Empty, plan.TopActionCommand);

            var unread = TacSimEconomyParsers.BuildClaimWorkFloorReserveAdvisor(null, trade);
            Assert.AreEqual(("unread", "Claims Not Read"), (unread.Status, unread.StatusLabel), "unknown claims are not none");
            var none = TacSimEconomyParsers.BuildClaimWorkFloorReserveAdvisor(ClaimsFeed.Facts(), trade);
            Assert.AreEqual(("no_claims", (int?)2), (none.Status, none.OpenClaimSlots));
            var dark = TacSimEconomyParsers.BuildClaimWorkFloorReserveAdvisor(ClaimsFeed.Facts(JsonNode.Parse(@"{ ""block"":""D"", ""record_unreadable"":true, ""claim"":null }")), trade);
            Assert.AreEqual(("unread", "Claims Not Read", (int?)null), (dark.Status, dark.StatusLabel, dark.OpenClaimSlots), "the server does not know how many are held");
            StringAssert.StartsWith("It is unknown how many of at most 2 claims you hold ", dark.AdvisoryNote);
            Assert.AreEqual((0, 0L), (dark.ClaimsCount, dark.TotalRenewalReserveMinor), "a block that nobody can read wants no reserve");
            StringAssert.Contains("Prospect a ground site first. 1 block(s) cannot be read and may be yours.", dark.AdvisoryNote);
            var toWork = TacSimEconomyParsers.BuildClaimWorkFloorReserveAdvisor(ClaimsFeed.Facts(Claims[1]), BuildWavePITradeFixture(2000000L).Charted());
            Assert.AreEqual(("work_floor_needed", "+ship/plan occator"), (toWork.Status, toWork.TopActionCommand));
        }

        [Test]
        public void BuildLoopAutopilotSequencer_CompilesProtectedRoundTripOrdersAndGuardsHeldPlan()
        {
            var trade = BuildWavePITradeFixture(2000000L);
            var circuits = TacSimEconomyParsers.BuildRoundTripCircuitPlan(trade);
            Assert.Greater(circuits.Count, 0);

            var emptyPlan = TacSimSailingPlan.Read(HullsFeed.With());
            var ready = TacSimEconomyParsers.BuildLoopAutopilotSequencer(trade, emptyPlan, circuits, null, true);

            Assert.AreEqual("round_trip", ready.SourceKind);
            Assert.AreEqual("ready_to_queue", ready.Status);
            Assert.IsTrue(ready.CanQueueAll);
            Assert.AreEqual(8, ready.OrderCount);
            StringAssert.Contains("+ship/order buy metals", ready.Commands[0]);
            StringAssert.Contains("short=hold", ready.Commands[0]);
            CollectionAssert.Contains(ready.Commands, "+ship/order buy propellant fill short=partial");
            CollectionAssert.Contains(ready.Commands, "+ship/order depart stickney");
            CollectionAssert.Contains(ready.Commands, "+ship/order depart ceres");

            var heldPlan = HullsFeed.Read("held", HullsFeed.Step(1, "buy metals, 10 t", HullsFeed.Buy("metals", 10), "ceres", "held"));
            var held = TacSimEconomyParsers.BuildLoopAutopilotSequencer(trade, heldPlan, circuits, null, true);
            Assert.AreEqual("plan_held", held.Status);
            StringAssert.Contains("(held: The hold is full.)", held.AdvisoryNote);
            Assert.IsFalse(held.CanQueueAll);
            Assert.AreEqual("+ship/order resume", held.ResumePlanCommand);
        }

        [Test]
        public void EconomyPanels_WavePIClaimRenewAndLoopQueueAskFirst()
        {
            var root = new GameObject("WavePIRoot");
            try
            {
                var trade = BuildWavePITradeFixture(2000000L);

                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                TacSimSecondPressTests.ReadEmptyPlan(hud);
                panels.SetProfitAdvisorOpen(true);
                BookFeed.Give(panels, TradeTerminalTab.Industry, ("claims", ClaimsFeed.With(Claims)));
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestClaimWorkFloorReserve);
                Assert.AreEqual("renew_ready", panels.LatestClaimWorkFloorReserve.Status);
                Assert.IsNotNull(panels.LatestLoopAutopilotSequence);
                Assert.AreEqual("ready_to_queue", panels.LatestLoopAutopilotSequence.Status);

                // 2-click confirm guard on committing claim renewal
                int beforeRenew = emitted.Count;
                const string renew = "+claim/renew ahuna_port A go";
                panels.BayActForTests(renew).onClick.Invoke();
                Assert.AreEqual(beforeRenew, emitted.Count, "First click on RENEW must arm confirm only.");
                panels.BayActForTests(renew).onClick.Invoke();
                Assert.AreEqual(renew, emitted[emitted.Count - 1]);

                // The loop goes to the sailing desk, where it is checked and filed whole
                int beforeQueue = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("loop_autopilot_queue", string.Empty));
                Assert.AreEqual(beforeQueue + 1, emitted.Count);
                Assert.AreEqual(8, PassageFeed.Checked(emitted).Count);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
