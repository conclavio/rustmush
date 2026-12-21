using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XD (PR 243): Immutable Authoring Save Boundary + Stock Tank Idle &amp; Boot Reset.
    /// </summary>
    public sealed class TacSimWaveXDAuthoringBoundaryAndTankResetTests
    {
        private static TacSimTradeAndShipState BuildWaveXDTradeFixture(string venue = "ceres")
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
        public void MindAuthoringBoundaryRulesAdvisor_ExposesValidationSandboxLruCacheAndAuditSeparation()
        {
            var plan = TacSimEconomyParsers.BuildMindAuthoringBoundaryRulesAdvisor(BuildWaveXDTradeFixture());

            Assert.AreEqual("mind_authoring_save_boundary_rules_ready", plan.Status);
            Assert.AreEqual(256, plan.MaxRetainedCacheEntries);
            Assert.AreEqual(256, plan.MaxCachedErrBytes);
            Assert.IsTrue(plan.DedicatedValidationSandboxIsolatedFromLiveCache);
            Assert.IsTrue(plan.WorkingTextMayBeInvalidSaveRequiresCurrentAbi);
            Assert.IsTrue(plan.RetainedAuditGrantsNoCertificateOrAuthority);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
        }

        [Test]
        public void StockTankResetRulesAdvisor_ExposesCheckinEvidenceFiveOpPlanAndRosterScope()
        {
            var plan = TacSimEconomyParsers.BuildStockTankResetRulesAdvisor(BuildWaveXDTradeFixture());

            Assert.AreEqual("stock_tank_idle_boot_reset_rules_ready", plan.Status);
            Assert.AreEqual(5, plan.MutationOpKindsCount);
            Assert.IsTrue(plan.CheckinPreservesFinalWreckAsMatchEvidence);
            Assert.IsTrue(plan.CompareFirstIdempotentZeroWriteWhenClean);
            Assert.IsTrue(plan.SkipsDeployedAndResumedTanksNeverTouchesStaffUnits);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXDButtonsAndResetsState()
        {
            var root = new GameObject("WaveXDRoot");
            try
            {
                var trade = BuildWaveXDTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindAuthoringBoundaryRules);
                Assert.AreEqual("mind_authoring_save_boundary_rules_ready", panels.LatestMindAuthoringBoundaryRules.Status);
                Assert.IsNotNull(panels.LatestStockTankResetRules);
                Assert.AreEqual("stock_tank_idle_boot_reset_rules_ready", panels.LatestStockTankResetRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_ath_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_ath_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_ath_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_rst_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_rst_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_rst_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+core",
                        "+tv",
                        "+sortie/plans",
                        "+bay ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindAuthoringBoundaryRules);
                Assert.IsNull(panels.LatestStockTankResetRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_ath_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mch_rst_tv", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
