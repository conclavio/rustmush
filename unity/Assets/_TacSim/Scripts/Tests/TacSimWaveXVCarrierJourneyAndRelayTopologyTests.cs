using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XV (PR 261): Carrier Journeys &amp; Coarse Tick Budgets + Relay Registry Topology &amp; Permanent NodeLoss.
    /// </summary>
    public sealed class TacSimWaveXVCarrierJourneyAndRelayTopologyTests
    {
        private static TacSimTradeAndShipState BuildWaveXVTradeFixture(string venue = "ceres")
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
        public void SimCarrierJourneyRulesAdvisor_Exposes512Journeys256SubtreeTickBudgetsAndPromotedPause()
        {
            var plan = TacSimEconomyParsers.BuildSimCarrierJourneyRulesAdvisor(BuildWaveXVTradeFixture());

            Assert.AreEqual("sim_carrier_journey_tick_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.TickCadenceSecs);
            Assert.AreEqual(256, plan.MaxCarrierSubtreeRecords);
            Assert.AreEqual(64, plan.MaxJourneysVisitedPerFire);
            Assert.AreEqual(16, plan.MaxJourneysWorkedPerFire);
            Assert.AreEqual(240, plan.MaxJourneyAnomalyBytes);
            Assert.AreEqual(512, plan.MaxCarrierJourneysPerWorld);
            Assert.AreEqual(6, plan.JourneyStatesCount);
            Assert.IsTrue(plan.PromotedPausesLegTimerAndShiftsScheduleOnResume);
            Assert.IsTrue(plan.LegCursorIsIdempotencyKeyForCrashHealing);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
            Assert.AreEqual("+passage", plan.CheckPassageCommand);
        }

        [Test]
        public void SimRelayTopologyRulesAdvisor_Exposes32Nodes64PairsDerivedLinkStateAndPermanentNodeLoss()
        {
            var plan = TacSimEconomyParsers.BuildSimRelayTopologyRulesAdvisor(BuildWaveXVTradeFixture());

            Assert.AreEqual("sim_relay_topology_loss_rules_ready", plan.Status);
            Assert.AreEqual(32, plan.MaxRelayNodes);
            Assert.AreEqual(64, plan.MaxRelayPairs);
            Assert.AreEqual(64, plan.MaxRelayCoverage);
            Assert.AreEqual(131072, plan.MaxRelayRegistryBytes);
            Assert.AreEqual(2, plan.HalvesPerRelayPair);
            Assert.AreEqual(3, plan.LinkStatesCount);
            Assert.IsTrue(plan.NodeLossPermanentNeverRemovedByRepair);
            Assert.IsTrue(plan.ResponsibleNodeLossIrrevocablyVoidsCover);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+relaypair", plan.CheckPairCommand);
            Assert.AreEqual("+relaypair/stock", plan.CheckStockCommand);
            Assert.AreEqual("+relayfleet", plan.CheckFleetCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXVButtonsAndResetsState()
        {
            var root = new GameObject("WaveXVRoot");
            try
            {
                var trade = BuildWaveXVTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSimCarrierJourneyRules);
                Assert.AreEqual("sim_carrier_journey_tick_rules_ready", panels.LatestSimCarrierJourneyRules.Status);
                Assert.IsNotNull(panels.LatestSimRelayTopologyRules);
                Assert.AreEqual("sim_relay_topology_loss_rules_ready", panels.LatestSimRelayTopologyRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_jrn_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_jrn_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_jrn_passage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_rly_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_rly_stock", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_rly_fleet", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+chart",
                        "+passage",
                        "+relaypair",
                        "+relaypair/stock",
                        "+relayfleet"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSimCarrierJourneyRules);
                Assert.IsNull(panels.LatestSimRelayTopologyRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_jrn_ship", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_rly_pair", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
