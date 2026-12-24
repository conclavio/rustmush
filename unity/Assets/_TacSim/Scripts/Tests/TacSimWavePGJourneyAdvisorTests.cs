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
    /// Wave PG: Carrier Journey Departure Readiness Advisor.
    /// </summary>
    public sealed class TacSimWavePGJourneyAdvisorTests
    {
        private static TacSimTradeAndShipState BuildDrydockReadyTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 1000000,
                ""balance_text"": ""10,000.00cr"",
                ""listings"": [
                    { ""id"": 1901, ""side"": ""bid"", ""good"": ""strategic_ore"", ""good_label"": ""Strategic Ore"", ""available_qty"": 200, ""unit_price_minor"": 30000, ""price_text"": ""300.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""unit_id"": ""tacsim.unit.dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 0,
                        ""cargo_limit_kg"": 100000,
                        ""cargo_l"": 0,
                        ""cargo_limit_l"": 120000,
                        ""tank_kg"": 80000,
                        ""tank_limit_kg"": 80000,
                        ""stores_days"": 0,
                        ""stores_limit_days"": 120,
                        ""items"": []
                    }
                }
            }"));
            return trade.Charted();
        }

        private static readonly string[] PlannedJourneyLines =
        {
            "Planned journey #44 for Phoenix on route `ceres_stickney` — planned, leg 0/2.",
            "leg 1 -> Kirkwood (1800s, IC 10000)",
            "leg 2 -> Stickney (2400s, IC 12400)",
            "Nothing was written. @journey/depart #44=ceres_stickney commits it."
        };

        [Test]
        public void BuildCarrierJourneyAdvisor_ComputesRemainingTransitAndNeverClearsADeparture()
        {
            var desk = TacSimEconomyParsers.ParseJourneyLines(PlannedJourneyLines);
            var plan = TacSimEconomyParsers.BuildCarrierJourneyAdvisor(desk);

            Assert.IsTrue(plan.HasPlannedJourney);
            Assert.AreEqual(2, plan.RemainingLegs);
            Assert.AreEqual(4200, plan.RemainingTransitSeconds);
            Assert.AreEqual("@journey/depart #44=ceres_stickney", plan.CommitDepartCommand);
            // B-027: the client cannot clear a departure, so a planned journey never reads as ready.
            Assert.AreEqual("planned_unchecked", plan.Status);
            StringAssert.Contains("+ship/plan", plan.AdvisoryNote);
        }

        [Test]
        public void EconomyPanels_WavePGAdvisorEmitsJourneyCommitWithATwoClickGuard()
        {
            var root = new GameObject("WavePGRoot");
            try
            {
                var trade = BuildDrydockReadyTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, PlannedJourneyLines);
                BookFeed.Give(panels, TradeTerminalTab.Industry, ("bay", BookFeed.List(TacSimBayRows.Row())));
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCarrierJourneyAdvisor);
                Assert.IsTrue(panels.LatestCarrierJourneyAdvisor.HasPlannedJourney);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("journey_adv_refresh", string.Empty));
                Assert.AreEqual("@journey", emitted[emitted.Count - 1]);

                // 2-click confirmation guard on committing planned carrier departure:
                int beforeDepart = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("journey_adv_commit", string.Empty));
                Assert.AreEqual(beforeDepart, emitted.Count, "First click on DEPART must arm confirm only.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("journey_adv_commit", string.Empty));
                Assert.AreEqual("@journey/depart #44=ceres_stickney", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
