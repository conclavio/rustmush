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
    /// Wave PG: Dray <-> Prospector Variant Refit Economics & Carrier Journey Departure Readiness Advisor.
    /// </summary>
    public sealed class TacSimWavePGHullVariantRefitAndJourneyAdvisorTests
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
            return trade;
        }

        private static readonly string[] PlannedJourneyLines =
        {
            "Planned journey #44 for Phoenix on route `ceres_stickney` — planned, leg 0/2.",
            "leg 1 -> Kirkwood (1800s, IC 10000)",
            "leg 2 -> Stickney (2400s, IC 12400)",
            "Nothing was written. @journey/depart #44=ceres_stickney commits it."
        };

        [Test]
        public void BuildHullVariantRefitAdvisor_EvaluatesDrydockGatesAndRecommendsProspectorOnHighMiningYield()
        {
            var trade = BuildDrydockReadyTradeFixture();
            var drydock = TacSimEconomyParsers.EvaluateCoopDrydockReadiness(trade, null);
            var mining = TacSimEconomyParsers.BuildMiningYieldAdvisor(trade);

            var plan = TacSimEconomyParsers.BuildHullVariantRefitAdvisor(drydock, mining, new List<RoundTripCircuitRow>(), "#77");
            Assert.AreEqual("standard", plan.CurrentVariant);
            Assert.IsTrue(plan.AllDrydockChecksGreen);
            Assert.AreEqual("prospector", plan.RecommendedVariant);
            Assert.IsTrue(plan.CanRefitProspector);
            Assert.AreEqual("+coop/refit prospector", plan.RefitProspectorCommand);
            Assert.AreEqual(string.Empty, plan.RefitStandardCommand);

            // With freight not priced there is nothing to compare, so the permanent refit is not recommended.
            var uncompared = TacSimEconomyParsers.BuildHullVariantRefitAdvisor(drydock, mining, null, "#77");
            Assert.AreEqual("keep", uncompared.RecommendedVariant);
            Assert.AreEqual("Not Compared", uncompared.RecommendationLabel);
            Assert.IsNull(uncompared.BestFreightLoopNetMinor);
        }

        [Test]
        public void BuildCarrierJourneyAdvisor_ComputesRemainingTransitAndNeverClearsADeparture()
        {
            var desk = TacSimEconomyParsers.ParseJourneyAndMindWorkshopLines(PlannedJourneyLines);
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
        public void EconomyPanels_WavePGAdvisorEmitsRefitAndJourneyCommitWithTwoClickGuards()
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
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHullVariantRefit);
                Assert.IsTrue(panels.LatestHullVariantRefit.CanRefitProspector);
                Assert.IsNotNull(panels.LatestCarrierJourneyAdvisor);
                Assert.IsTrue(panels.LatestCarrierJourneyAdvisor.HasPlannedJourney);

                // 2-click confirmation guard on permanent Prospector drydock refit:
                int beforeRefit = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("variant_refit_prospector", string.Empty));
                Assert.AreEqual(beforeRefit, emitted.Count, "First click on PROSPECTOR refit must arm confirm only.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("variant_refit_prospector", string.Empty));
                Assert.AreEqual("+coop/refit prospector", emitted[emitted.Count - 1]);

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
