using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WD (PR 217): Strategic Relay Radio Metric + Luna Star Relay Content Pack.
    /// </summary>
    public sealed class TacSimWaveWDRelayMetricAndLunaStarContentTests
    {
        private static TacSimTradeAndShipState BuildWaveWDTradeFixture(string venue = "ceres")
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
        public void StrategicRelayRadioMetricRulesAdvisor_ExposesBoundsFrozenLegAndCapitalSocketRule()
        {
            var plan = TacSimEconomyParsers.BuildStrategicRelayRadioMetricRulesAdvisor(BuildWaveWDTradeFixture());

            Assert.AreEqual("strategic_relay_radio_metric_rules_ready", plan.Status);
            Assert.AreEqual(32, plan.MaxStrategicPorts);
            Assert.AreEqual(64, plan.MaxStrategicHulls);
            Assert.IsTrue(plan.ReadOnlySnapshotCreatesNoShipCoordinate);
            Assert.IsTrue(plan.OversizedMapsRefuseCleanlyWithoutSilentDrop);
            Assert.IsTrue(plan.MobileCoverageRequiresCommissionedCapitalSocket);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+relaypair", plan.CheckRelayPairCommand);
            Assert.AreEqual("+relayfleet", plan.CheckRelayFleetCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void LunaStarRelayContentRulesAdvisor_ExposesGeographyPacksBoundsAndMigrationRules()
        {
            var plan = TacSimEconomyParsers.BuildLunaStarRelayContentRulesAdvisor(BuildWaveWDTradeFixture());

            Assert.AreEqual("luna_star_relay_content_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.RegionPacksCount);
            Assert.AreEqual(4, plan.StationNeighborhoodPacksCount);
            Assert.AreEqual(6, plan.GeographyPacksCount);
            Assert.AreEqual(80, plan.MaxOperatorNameBytes);
            Assert.AreEqual(128, plan.MaxNodeLabelBytes);
            Assert.AreEqual(1000000, plan.MaxPairCapacityPerIcSecond);
            Assert.IsTrue(plan.NarrowV1MigrationPreservesPrivateExtrasAndLoss);
            Assert.IsTrue(plan.IndependentSanctionsSurviveArrearsCure);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+relaypair", plan.CheckRelayPairCommand);
            Assert.AreEqual("+relaypair/stock", plan.CheckRelayStockCommand);
            Assert.AreEqual("+relayfleet", plan.CheckRelayFleetCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWDButtonsAndResetsState()
        {
            var root = new GameObject("WaveWDRoot");
            try
            {
                var trade = BuildWaveWDTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestStrategicRelayRadioMetricRules);
                Assert.AreEqual("strategic_relay_radio_metric_rules_ready", panels.LatestStrategicRelayRadioMetricRules.Status);
                Assert.IsNotNull(panels.LatestLunaStarRelayContentRules);
                Assert.AreEqual("luna_star_relay_content_rules_ready", panels.LatestLunaStarRelayContentRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_met_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_met_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_met_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_cnt_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_cnt_stock", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_cnt_fleet", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+relaypair",
                        "+relayfleet",
                        "+chart",
                        "+relaypair",
                        "+relaypair/stock",
                        "+relayfleet",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestStrategicRelayRadioMetricRules);
                Assert.IsNull(panels.LatestLunaStarRelayContentRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
