using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZN (PR 305 Milestone): Housing Boot Quarantine &amp; Automatic Rent Suspension + Propagation Relay Routing Bounds.
    /// </summary>
    public sealed class TacSimWaveZNHousingQuarantineAndRelayRoutingTests
    {
        private static TacSimTradeAndShipState BuildWaveZNTradeFixture(string venue = "ceres")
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
                    ""name"": ""MV Horizon"",
                    ""status"": ""docked"",
                    ""location"": ""{venue}"",
                    ""cargo_used_kg"": 0,
                    ""cargo_cap_kg"": 10000
                }}
            }}"));
            return trade;
        }

        [Test]
        public void BuildHousingQuarantineRulesAdvisor_ExposesInvariantsSyncRentSuspendAndRepairOnlyLift()
        {
            var plan = TacSimEconomyParsers.BuildHousingQuarantineRulesAdvisor(null);
            Assert.AreEqual("housing_quarantine_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.ContainerInvariantsCount);
            Assert.AreEqual(16, plan.MaxQuarantinePages);
            Assert.AreEqual("housing.corrupt:", plan.QuarantineKeyPrefix);
            Assert.IsTrue(plan.RecomputedInMemoryNeverPersisted);
            Assert.IsTrue(plan.RentSynchronouslySuspendedDuringQuarantine);
            Assert.IsTrue(plan.NoReleaseVerbOnlyInvariantRepairLiftsQuarantine);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+passage", plan.CheckPassageCommand);
        }

        [Test]
        public void BuildPropagationRelayRoutingRulesAdvisor_ExposesRouteQueueLegAndUnitSerializationCaps()
        {
            var plan = TacSimEconomyParsers.BuildPropagationRelayRoutingRulesAdvisor(null);
            Assert.AreEqual("propagation_relay_routing_rules_ready", plan.Status);
            Assert.AreEqual("relay_transport", plan.StateKey);
            Assert.AreEqual(128, plan.MaxPendingRoutes);
            Assert.AreEqual(64, plan.MaxLinkQueue);
            Assert.AreEqual(4, plan.MaxForwardings);
            Assert.AreEqual(8, plan.MaxPhysicalLegs);
            Assert.AreEqual(128, plan.BytesPerUnit);
            Assert.AreEqual(8, plan.MaxSerializationUnits);
            Assert.IsTrue(plan.UnknownStrategicLagNeverAssumesZeroLag);
            Assert.IsTrue(plan.MovingCarrierRemainsOneEndpointAcrossInteriorRooms);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+relaypair", plan.CheckRelayPairCommand);
            Assert.AreEqual("+relayfleet", plan.CheckRelayFleetCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WaveZNCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZNPanelsTest");
            try
            {
                var trade = BuildWaveZNTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHousingQuarantineRules);
                Assert.AreEqual("housing_quarantine_rules_ready", panels.LatestHousingQuarantineRules.Status);
                Assert.IsNotNull(panels.LatestPropagationRelayRoutingRules);
                Assert.AreEqual("propagation_relay_routing_rules_ready", panels.LatestPropagationRelayRoutingRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_qrn_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_qrn_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_qrn_passage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_rtg_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_rtg_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_rtg_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+coop",
                        "+passage",
                        "+relaypair",
                        "+relayfleet",
                        "+ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHousingQuarantineRules);
                Assert.IsNull(panels.LatestPropagationRelayRoutingRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("hsg_qrn_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prp_rtg_pair", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
