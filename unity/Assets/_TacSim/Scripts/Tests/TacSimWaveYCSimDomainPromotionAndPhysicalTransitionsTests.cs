using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YC (PR 268): Tactical Domain Promotion &amp; Demotion Cadence + Closed Structural Physical Transitions &amp; Resident Bounds.
    /// </summary>
    public sealed class TacSimWaveYCSimDomainPromotionAndPhysicalTransitionsTests
    {
        private static TacSimTradeAndShipState BuildWaveYCTradeFixture(string venue = "ceres")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""corvette"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void SimDomainPromotionRulesAdvisor_ExposesMax8Domains4TriggersAnd10sQuietBoundary()
        {
            var plan = TacSimEconomyParsers.BuildSimDomainPromotionRulesAdvisor(BuildWaveYCTradeFixture());

            Assert.AreEqual("sim_domain_promotion_cadence_rules_ready", plan.Status);
            Assert.AreEqual(8, plan.MaxActiveDomains);
            Assert.AreEqual(10, plan.QuietBoundaryIcSecs);
            Assert.AreEqual(4, plan.PromotionTriggersCount);
            Assert.IsTrue(plan.SummaryWrittenBeforeDemotionClearsActivation);
            Assert.IsTrue(plan.DemotionChangesCadenceNeverStateByteIdentical);
            Assert.IsTrue(plan.WorkflowRecordsStampedStrictlyOnWorldIcClock);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void SimPhysicalTransitionsRulesAdvisor_Exposes64Pending16KiBAnd4MiBResidentBounds()
        {
            var plan = TacSimEconomyParsers.BuildSimPhysicalTransitionsRulesAdvisor(BuildWaveYCTradeFixture());

            Assert.AreEqual("sim_physical_transition_bounds_rules_ready", plan.Status);
            Assert.AreEqual(64, plan.MaxPendingIntents);
            Assert.AreEqual(60, plan.PendingWindowSecs);
            Assert.AreEqual(16384, plan.MaxRequestBytes);
            Assert.AreEqual(512, plan.MaxReadDependencies);
            Assert.AreEqual(512, plan.MaxRoomContents);
            Assert.AreEqual(2097152, plan.MaxFactBytes);
            Assert.AreEqual(4096, plan.MaxResidentRecords);
            Assert.AreEqual(4194304, plan.MaxResidentBytes);
            Assert.IsTrue(plan.RefusesOversizedWorldsWithoutTruncatingTopology);
            Assert.IsTrue(plan.AcceptsTransitionRequestsNeverCallerBuiltPlans);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYCButtonsAndResetsState()
        {
            var root = new GameObject("WaveYCRoot");
            try
            {
                var trade = BuildWaveYCTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSimDomainPromotionRules);
                Assert.AreEqual("sim_domain_promotion_cadence_rules_ready", panels.LatestSimDomainPromotionRules.Status);
                Assert.IsNotNull(panels.LatestSimPhysicalTransitionsRules);
                Assert.AreEqual("sim_physical_transition_bounds_rules_ready", panels.LatestSimPhysicalTransitionsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_dom_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_dom_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_dom_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_phy_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_phy_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_phy_crew", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+ship",
                        "+chart",
                        "+ship",
                        "+tv",
                        "+sortie/crew"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSimDomainPromotionRules);
                Assert.IsNull(panels.LatestSimPhysicalTransitionsRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_dom_tv", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_phy_ship", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
