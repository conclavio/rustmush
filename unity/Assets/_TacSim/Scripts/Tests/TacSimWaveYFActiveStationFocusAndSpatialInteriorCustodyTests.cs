using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YF (PR 271): Ephemeral Active-Station Focus &amp; ReachProof + Spatial Interior Vault Custody Backend.
    /// </summary>
    public sealed class TacSimWaveYFActiveStationFocusAndSpatialInteriorCustodyTests
    {
        private static TacSimTradeAndShipState BuildWaveYFTradeFixture(string venue = "ceres")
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
        public void SimActiveStationFocusRulesAdvisor_Exposes64Billets2ReachProofsAndDriverBoundProxy()
        {
            var plan = TacSimEconomyParsers.BuildSimActiveStationFocusRulesAdvisor(BuildWaveYFTradeFixture());

            Assert.AreEqual("sim_active_station_focus_rules_ready", plan.Status);
            Assert.AreEqual(64, plan.MaxBilletsListed);
            Assert.AreEqual(2, plan.ReachProofVariantsCount);
            Assert.IsTrue(plan.EphemeralWorldMemoryNeverPersistedAcrossBoot);
            Assert.IsTrue(plan.UnwiredAccountOracleFailsClosedOnNone);
            Assert.IsTrue(plan.ProxySeatBoundToClaimingDriverNotAccountStable);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void SimSpatialInteriorCustodyRulesAdvisor_Exposes1024ScanDepth8AndExactDuals()
        {
            var plan = TacSimEconomyParsers.BuildSimSpatialInteriorCustodyRulesAdvisor(BuildWaveYFTradeFixture());

            Assert.AreEqual("sim_spatial_interior_custody_rules_ready", plan.Status);
            Assert.AreEqual(1024, plan.MaxDepositSubtreeScan);
            Assert.AreEqual(8, plan.MaxSpatialDepth);
            Assert.IsTrue(plan.RefusesActorsNestedVaultsMultiRoomAndCycles);
            Assert.IsTrue(plan.RequiresSimParticipantBehaviorNeverAutoAttached);
            Assert.IsTrue(plan.HoldsAndContentsExactMathematicalDuals);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYFButtonsAndResetsState()
        {
            var root = new GameObject("WaveYFRoot");
            try
            {
                var trade = BuildWaveYFTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSimActiveStationFocusRules);
                Assert.AreEqual("sim_active_station_focus_rules_ready", panels.LatestSimActiveStationFocusRules.Status);
                Assert.IsNotNull(panels.LatestSimSpatialInteriorCustodyRules);
                Assert.AreEqual("sim_spatial_interior_custody_rules_ready", panels.LatestSimSpatialInteriorCustodyRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_foc_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_foc_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_foc_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_cst_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_cst_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_cst_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+sortie/crew",
                        "+tv",
                        "+bay ship",
                        "+ship",
                        "+market"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSimActiveStationFocusRules);
                Assert.IsNull(panels.LatestSimSpatialInteriorCustodyRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_foc_ship", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_cst_bay", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
