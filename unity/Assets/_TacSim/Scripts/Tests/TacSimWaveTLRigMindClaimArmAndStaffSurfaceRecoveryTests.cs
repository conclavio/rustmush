using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TL (PR 147): Surface Rig Mind-Claim Arm &amp; Stale-Open Release + Staff Surface Recovery Fence.
    /// </summary>
    public sealed class TacSimWaveTLRigMindClaimArmAndStaffSurfaceRecoveryTests
    {
        private static TacSimTradeAndShipState BuildWaveTLTradeFixture(string venue = "ceres")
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
        public void RigMindClaimArmAdvisor_ReportsPerClaimTicketsStaleOpenReleaseAndEphemeralArm()
        {
            var clm = TacSimEconomyParsers.BuildRigMindClaimArmRulesAdvisor(BuildWaveTLTradeFixture());
            Assert.AreEqual("rig_mind_claim_arm_rules_ready", clm.Status);
            Assert.IsTrue(clm.OneActPerPrincipalPerFire);
            Assert.IsTrue(clm.TicketsRamOnlyRebootReOwesFromRecord);
            Assert.IsTrue(clm.OpenTicketKeyedByEpochInstantNotRig);
            Assert.IsTrue(clm.CloseTicketKeyedByOpenCommitToken);
            Assert.IsTrue(clm.ReleaseStaleRunsAtEveryFireStart);
            Assert.AreEqual(3, clm.Rules.Count);
            Assert.AreEqual("+tv", clm.CheckTvCommand);
            Assert.AreEqual("+minds", clm.CheckMindsCommand);
            Assert.AreEqual("+chart/ground", clm.CheckGroundChartCommand);
        }

        [Test]
        public void StaffSurfaceRecoveryAdvisor_ReportsThreeOpsFourCapOrdinalFenceAndZeroLeaseMutation()
        {
            var rec = TacSimEconomyParsers.BuildStaffSurfaceRecoveryRulesAdvisor(BuildWaveTLTradeFixture());
            Assert.AreEqual("staff_surface_recovery_rules_ready", rec.Status);
            Assert.AreEqual(3, rec.OperationKindsCount);
            Assert.AreEqual(4, rec.MaxRecoveriesPerSurfaceFire);
            Assert.IsTrue(rec.NeverRewritesLeaseOrMintsOre);
            Assert.IsTrue(rec.ForcedHomeTwoStepOrdinalFenced);
            Assert.IsTrue(rec.SecondCarrierRecoveryKeepsLeaseIntact);
            Assert.AreEqual(3, rec.Rules.Count);
            Assert.AreEqual("+tv", rec.CheckTvCommand);
            Assert.AreEqual("+bay ship", rec.CheckBayCommand);
            Assert.AreEqual("+salvage", rec.CheckSalvageCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTLButtonsAndResetsState()
        {
            var root = new GameObject("WaveTLRoot");
            try
            {
                var trade = BuildWaveTLTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRigMindClaimArmRules);
                Assert.AreEqual("rig_mind_claim_arm_rules_ready", panels.LatestRigMindClaimArmRules.Status);
                Assert.IsNotNull(panels.LatestStaffSurfaceRecoveryRules);
                Assert.AreEqual("staff_surface_recovery_rules_ready", panels.LatestStaffSurfaceRecoveryRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_clm_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_clm_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_clm_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stf_rec_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stf_rec_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stf_rec_salvage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+minds",
                        "+chart/ground",
                        "+tv",
                        "+bay ship",
                        "+salvage"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRigMindClaimArmRules);
                Assert.IsNull(panels.LatestStaffSurfaceRecoveryRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
