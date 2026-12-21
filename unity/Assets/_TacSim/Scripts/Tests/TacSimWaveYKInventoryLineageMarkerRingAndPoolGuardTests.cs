using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YK (PR 276): Inventory Pool, Lot Lineage &amp; Marker-Ring Bounds + Atomic Pool Pair, Causal IDs &amp; 2-Lookup Guard.
    /// </summary>
    public sealed class TacSimWaveYKInventoryLineageMarkerRingAndPoolGuardTests
    {
        private static TacSimTradeAndShipState BuildWaveYKTradeFixture(string venue = "ceres")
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
        public void InventoryRecordLineageRulesAdvisor_Exposes256Pools512LotsDepth32And128MarkerRing()
        {
            var plan = TacSimEconomyParsers.BuildInventoryRecordLineageRulesAdvisor(BuildWaveYKTradeFixture());

            Assert.AreEqual("inventory_record_lineage_marker_ring_rules_ready", plan.Status);
            Assert.AreEqual(256, plan.MaxPoolsPerEndpoint);
            Assert.AreEqual(512, plan.MaxLotsPerEndpoint);
            Assert.AreEqual(16, plan.MaxLotParents);
            Assert.AreEqual(32, plan.MaxLineageDepth);
            Assert.AreEqual(7, plan.ReservationTtlIcDays);
            Assert.AreEqual(1000000000000L, plan.MaxPoolQuantity);
            Assert.AreEqual(1000000000, plan.MaxLotQuantity);
            Assert.AreEqual(256, plan.MaxTrancheAbsorbed);
            Assert.AreEqual(64, plan.MaxTrancheInherited);
            Assert.AreEqual(64, plan.MaxTrancheGenerations);
            Assert.AreEqual(32, plan.MaxRetainedTerminalReservations);
            Assert.AreEqual(100, plan.MaxGrade);
            Assert.AreEqual(32, plan.MaxRetainedMarkersPerEndpoint);
            Assert.AreEqual(86400, plan.MarkerRetentionRealSecs);
            Assert.AreEqual(128, plan.MaxMarkerRing);
            Assert.AreEqual(8, plan.MaxRingEvictionsPerPush);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
        }

        [Test]
        public void InventoryPoolGuardRulesAdvisor_Exposes11Families80HexMarkersAnd2LookupGuard()
        {
            var plan = TacSimEconomyParsers.BuildInventoryPoolGuardRulesAdvisor(BuildWaveYKTradeFixture());

            Assert.AreEqual("inventory_pool_guard_causal_rules_ready", plan.Status);
            Assert.AreEqual(11, plan.TypedInventoryFamiliesCount);
            Assert.AreEqual(512, plan.MarkerCausalMaxBytes);
            Assert.AreEqual(80, plan.DerivedMarkerIdHexLen);
            Assert.AreEqual(2, plan.ReservationGuardPointLookups);
            Assert.IsTrue(plan.CausalDerivationEnsuresIdenticalReplayPostImage);
            Assert.IsTrue(plan.GuardRejectsForeignProviderMissingOrTerminalReservation);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYKButtonsAndResetsState()
        {
            var root = new GameObject("WaveYKRoot");
            try
            {
                var trade = BuildWaveYKTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestInventoryRecordLineageRules);
                Assert.AreEqual("inventory_record_lineage_marker_ring_rules_ready", panels.LatestInventoryRecordLineageRules.Status);
                Assert.IsNotNull(panels.LatestInventoryPoolGuardRules);
                Assert.AreEqual("inventory_pool_guard_causal_rules_ready", panels.LatestInventoryPoolGuardRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_rec_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_rec_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_rec_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_pol_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_pol_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_pol_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+bay ship",
                        "+works",
                        "+market",
                        "+works",
                        "+bay ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestInventoryRecordLineageRules);
                Assert.IsNull(panels.LatestInventoryPoolGuardRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("inv_rec_market", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("inv_pol_market", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
