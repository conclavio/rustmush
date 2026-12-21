using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UN (PR 175): Field 3-Step Recovery Exit + Field Unit Posture Sync & Hold.
    /// </summary>
    public sealed class TacSimWaveUNFieldRecoveryExitStepsAndFieldPostureSyncTests
    {
        private static TacSimTradeAndShipState BuildWaveUNTradeFixture(string venue = "ceres")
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
        public void FieldRecoveryExitStepsAdvisor_ReportsThreeStepsOneCellRampEightContinuationsAndCrashSafeExits()
        {
            var ext = TacSimEconomyParsers.BuildFieldRecoveryExitStepsRulesAdvisor(BuildWaveUNTradeFixture());
            Assert.AreEqual("field_recovery_exit_steps_rules_ready", ext.Status);
            Assert.AreEqual(3, ext.ExitPipelineStepsCount);
            Assert.AreEqual(1, ext.RampProximityMaxCells);
            Assert.AreEqual(8, ext.ContinuationVariantsCount);
            Assert.IsTrue(ext.OwedExitsDurableAcrossRestart);
            Assert.IsTrue(ext.CarrierLostBlocksRampExitAndPadNeverExits);
            Assert.AreEqual(3, ext.Rules.Count);
            Assert.AreEqual("+tv", ext.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", ext.CheckPlansCommand);
            Assert.AreEqual("+ship", ext.CheckShipCommand);
        }

        [Test]
        public void FieldPostureSyncAdvisor_ReportsTenSecondRefreshCarrierPadHoldAndRecordResumeAuthority()
        {
            var pst = TacSimEconomyParsers.BuildFieldPostureSyncRulesAdvisor(BuildWaveUNTradeFixture());
            Assert.AreEqual("field_posture_sync_rules_ready", pst.Status);
            Assert.AreEqual(10, pst.NonDefaultRefreshWallSeconds);
            Assert.IsTrue(pst.CarrierOnPadAlwaysToldHold);
            Assert.IsTrue(pst.RecordOverridesSnapshotAtResume);
            Assert.IsTrue(pst.HiredNpcCrewCarriesNoPlayerTag);
            Assert.IsTrue(pst.DemotionLeavesUnitPostureRecordIntact);
            Assert.AreEqual(3, pst.Rules.Count);
            Assert.AreEqual("+tv", pst.CheckTvCommand);
            Assert.AreEqual("+ship", pst.CheckShipCommand);
            Assert.AreEqual("+sortie/plans", pst.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUNButtonsAndResetsState()
        {
            var root = new GameObject("WaveUNRoot");
            try
            {
                var trade = BuildWaveUNTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFieldRecoveryExitStepsRules);
                Assert.AreEqual("field_recovery_exit_steps_rules_ready", panels.LatestFieldRecoveryExitStepsRules.Status);
                Assert.IsNotNull(panels.LatestFieldPostureSyncRules);
                Assert.AreEqual("field_posture_sync_rules_ready", panels.LatestFieldPostureSyncRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_ext_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_ext_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_ext_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_pst_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_pst_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_pst_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+sortie/plans",
                        "+ship",
                        "+tv",
                        "+ship",
                        "+sortie/plans",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestFieldRecoveryExitStepsRules);
                Assert.IsNull(panels.LatestFieldPostureSyncRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
