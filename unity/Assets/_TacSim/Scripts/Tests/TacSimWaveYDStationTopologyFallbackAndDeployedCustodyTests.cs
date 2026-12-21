using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YD (PR 269): Station Control-Lease Topology &amp; Immediate Fallback + Simulation Custody Index &amp; World-Side Exclusion.
    /// </summary>
    public sealed class TacSimWaveYDStationTopologyFallbackAndDeployedCustodyTests
    {
        private static TacSimTradeAndShipState BuildWaveYDTradeFixture(string venue = "ceres")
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
        public void SimStationTopologyRulesAdvisor_Exposes64Seats32ChannelsAndImmediateFallback()
        {
            var plan = TacSimEconomyParsers.BuildSimStationTopologyRulesAdvisor(BuildWaveYDTradeFixture());

            Assert.AreEqual("sim_station_topology_fallback_rules_ready", plan.Status);
            Assert.AreEqual(64, plan.MaxSeatsPerUnit);
            Assert.AreEqual(32, plan.MaxGrantedChannels);
            Assert.AreEqual(1, plan.MinGrantedChannels);
            Assert.IsTrue(plan.DeclareStationIdempotentNoEpochBumpWhenUnchanged);
            Assert.IsTrue(plan.CleanFocusSwitchFiresImmediateDeterministicFallback);
            Assert.IsTrue(plan.UnknownUnitAndUnheldStationRefusalByteIdentical);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void SimDeployedCustodyRulesAdvisor_Exposes2OwnersBootRebuiltIndexAndSilentExclusion()
        {
            var plan = TacSimEconomyParsers.BuildSimDeployedCustodyRulesAdvisor(BuildWaveYDTradeFixture());

            Assert.AreEqual("sim_deployed_custody_exclusion_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.CustodyOwnersCount);
            Assert.AreEqual(0, plan.IcFieldMatchIdSentinel);
            Assert.IsTrue(plan.RamProjectionRebuiltAtBootFromUnitRecords);
            Assert.IsTrue(plan.ListingExclusionSilentNeverLeaksOmittedUnits);
            Assert.IsTrue(plan.IcFieldsNeverVoidedToCheckoutSnapshot);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYDButtonsAndResetsState()
        {
            var root = new GameObject("WaveYDRoot");
            try
            {
                var trade = BuildWaveYDTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSimStationTopologyRules);
                Assert.AreEqual("sim_station_topology_fallback_rules_ready", panels.LatestSimStationTopologyRules.Status);
                Assert.IsNotNull(panels.LatestSimDeployedCustodyRules);
                Assert.AreEqual("sim_deployed_custody_exclusion_rules_ready", panels.LatestSimDeployedCustodyRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_stn_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_stn_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_stn_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_dep_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_dep_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_dep_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+sortie/crew",
                        "+tv",
                        "+tv",
                        "+sortie/plans",
                        "+ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSimStationTopologyRules);
                Assert.IsNull(panels.LatestSimDeployedCustodyRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_stn_ship", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_dep_tv", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
