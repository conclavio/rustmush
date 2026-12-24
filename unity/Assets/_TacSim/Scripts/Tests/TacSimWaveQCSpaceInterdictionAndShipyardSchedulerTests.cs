using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QC: Space Interdiction Encounter & Kirkwood Route Threat Advisor + Shipyard Light vs Heavy Hull Commission & Lead-Time Scheduler.
    /// </summary>
    public sealed class TacSimWaveQCSpaceInterdictionAndShipyardSchedulerTests
    {
        private static TacSimTradeAndShipState BuildWaveQCTradeFixture(
            string venue = "ceres",
            long creditsMinor = 300000L,
            string itemsJson = "")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": {creditsMinor},
                ""balance_text"": ""{creditsMinor / 100}.00cr"",
                ""listings"": [
                    {{ ""id"": 1, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 500, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }},
                    {{ ""id"": 2, ""side"": ""ask"", ""good"": ""industrial_parts"", ""available_qty"": 200, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}"",
                    ""stowage"": {{
                        ""cargo_kg"": 12000,
                        ""cargo_limit_kg"": 100000,
                        ""cargo_l"": 14000,
                        ""cargo_limit_l"": 120000,
                        ""items"": [{itemsJson}]
                    }}
                }}
            }}"));
            return trade.Charted();
        }

        [Test]
        public void SpaceInterdictionThreatAdvisor_FlagsKirkwoodExposureAndModelsEncounterCast()
        {
            var highRisk = TacSimEconomyParsers.BuildSpaceInterdictionThreatAdvisor(
                BuildWaveQCTradeFixture("ceres", 500000L, @"{ ""good"": ""instrument_boards"", ""qty"": 12 }"));

            Assert.AreEqual("kirkwood_exposure", highRisk.Status);
            Assert.AreEqual(1080000L, highRisk.StowedCargoValueMinor);
            Assert.AreEqual(145, highRisk.DirectTimeSavedHoursTenths);
            Assert.AreEqual(3, highRisk.EncounterCast.Count);
            Assert.AreEqual("Kaelen Vane", highRisk.EncounterCast[0].Commander);
            Assert.AreEqual(12, highRisk.EncounterCast[0].SpinalMuzzleKps);
            Assert.AreEqual(45, highRisk.EncounterCast[1].LaserMaxDamage);
            Assert.AreEqual(18, highRisk.EncounterCast[2].SpawnRangeKm);
            Assert.AreEqual("+chart", highRisk.CheckChartCommand);
            Assert.AreEqual("+ship", highRisk.CheckShipCommand);
            Assert.AreEqual("+ship/plan stickney", highRisk.PlanDirectCommand);

            var fromStickney = TacSimEconomyParsers.BuildSpaceInterdictionThreatAdvisor(
                BuildWaveQCTradeFixture("stickney", 500000L, string.Empty));
            Assert.AreEqual("direct_recommended", fromStickney.Status);
            Assert.AreEqual("+ship/plan ceres", fromStickney.PlanDirectCommand);
        }

        [Test]
        public void SpaceInterdictionThreatAdvisor_QuotesNoKirkwoodDuty()
        {
            // No feed says who holds the approach (53a B-108).
            const string stores = @"{ ""good"": ""propellant"", ""qty"": 20 }, { ""good"": ""provisions"", ""qty"": 30 }";
            const string laden = @"{ ""good"": ""carbon_feedstock"", ""qty"": 80 }";
            foreach (string venue in new[] { "ceres", "stickney", "kirkwood", "luna" })
            {
                foreach (string hold in new[] { string.Empty, stores, laden })
                {
                    var plan = TacSimEconomyParsers.BuildSpaceInterdictionThreatAdvisor(BuildWaveQCTradeFixture(venue, 500000L, hold));
                    string said = $"{plan.StatusLabel} {plan.AdvisoryNote}";
                    StringAssert.Contains("+ship/plan names any transit duty before you file (help law).", said);
                    StringAssert.DoesNotMatch("(?i)duty|2%|50cr", said.Replace("any transit duty", string.Empty));
                }
            }
            // The cargo at risk is valued at the catalog price: 80 t at 250 cr.
            Assert.AreEqual(2000000L, TacSimEconomyParsers.BuildSpaceInterdictionThreatAdvisor(
                BuildWaveQCTradeFixture("ceres", 500000L, laden)).StowedCargoValueMinor);
            var viaKirkwood = TacSimEconomyParsers.BuildInterplanetaryCorridorMatrixPlanner(null).Rows.Find(r => r.RouteId == "ceres_stickney");
            StringAssert.DoesNotContain("2%", viaKirkwood.Note);
        }

        [Test]
        public void ShipyardHullCommissionScheduler_DistinguishesLightVsHeavyYardAndComputesBoms()
        {
            var ceresYard = TacSimEconomyParsers.BuildShipyardHullCommissionScheduler(
                BuildWaveQCTradeFixture(
                    "ceres",
                    300000L,
                    @"{ ""good"": ""structural_alloys"", ""qty"": 5 }, { ""good"": ""industrial_parts"", ""qty"": 2 }"));

            Assert.AreEqual("light", ceresYard.LocalYardCapability);
            Assert.AreEqual("light_yard_only", ceresYard.Status);
            Assert.AreEqual(6, ceresYard.LightHullCount);
            Assert.AreEqual(8, ceresYard.HeavyHullCount);
            Assert.AreEqual(6, ceresYard.EligibleHereCount);
            Assert.AreEqual("tv_prospector", ceresYard.RecommendedHullId);
            Assert.AreEqual("+yard/quote tv_prospector", ceresYard.QuoteBestHullCommand);
            Assert.AreEqual("+ship/plan stickney", ceresYard.PlanHeavyYardCommand);

            var prospector = ceresYard.Rows.Find(r => r.HullId == "tv_prospector");
            Assert.IsNotNull(prospector);
            Assert.IsTrue(prospector.HoldCanSupply);
            Assert.AreEqual(20, prospector.LeadTimeDaysTenths);

            var dray = ceresYard.Rows.Find(r => r.HullId == "dray");
            Assert.IsNotNull(dray);
            Assert.AreEqual(8720000L, dray.BomCostMinor);
            Assert.AreEqual(120, dray.LeadTimeDaysTenths);

            var stickneyYard = TacSimEconomyParsers.BuildShipyardHullCommissionScheduler(
                BuildWaveQCTradeFixture("stickney", 30000000L, string.Empty));
            Assert.AreEqual("heavy", stickneyYard.LocalYardCapability);
            Assert.AreEqual("heavy_yard_ready", stickneyYard.Status);
            Assert.AreEqual(14, stickneyYard.EligibleHereCount);
            Assert.AreEqual("tv_escort", stickneyYard.RecommendedHullId);
            var lifter = stickneyYard.Rows.Find(r => r.HullId == "tycho_lifter");
            Assert.IsNotNull(lifter);
            Assert.AreEqual(23520000L, lifter.BomCostMinor);
            Assert.AreEqual(300, lifter.LeadTimeDaysTenths);
        }

        [Test]
        public void EconomyPanels_WiresWaveQCButtonsAndResetsState()
        {
            var root = new GameObject("WaveQCRoot");
            try
            {
                var trade = BuildWaveQCTradeFixture("ceres", 300000L, @"{ ""good"": ""instrument_boards"", ""qty"": 12 }");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSpaceInterdictionThreat);
                Assert.AreEqual("kirkwood_exposure", panels.LatestSpaceInterdictionThreat.Status);
                Assert.IsNotNull(panels.LatestShipyardHullCommission);
                Assert.AreEqual("light_yard_only", panels.LatestShipyardHullCommission.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_threat_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_threat_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_threat_plan", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("yard_sched_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("yard_sched_alloys", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("yard_sched_plan", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart",
                        "+ship",
                        "+ship/plan stickney",
                        "+yard/quote tv_escort",
                        "+market/depth tacsim:structural_alloys",
                        "+ship/plan stickney"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSpaceInterdictionThreat);
                Assert.IsNull(panels.LatestShipyardHullCommission);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
