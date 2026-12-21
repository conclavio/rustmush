using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XC (PR 242): Six Isolated Author Picture Checks + Center Compute Pool Admission.
    /// </summary>
    public sealed class TacSimWaveXCAuthorChecksAndComputePoolTests
    {
        private static TacSimTradeAndShipState BuildWaveXCTradeFixture(string venue = "ceres")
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
        public void MindAuthorChecksRulesAdvisor_ExposesSixPicturesExecutorBoundsAndDisposableSandbox()
        {
            var plan = TacSimEconomyParsers.BuildMindAuthorChecksRulesAdvisor(BuildWaveXCTradeFixture());

            Assert.AreEqual("mind_author_picture_checks_rules_ready", plan.Status);
            Assert.AreEqual(6, plan.IsolatedPicturesCount);
            Assert.AreEqual(2, plan.WorkshopWorkerCount);
            Assert.AreEqual(8, plan.MaxConcurrentJobs);
            Assert.AreEqual(120, plan.ResultTtlSeconds);
            Assert.IsTrue(plan.DisposableSandboxAndProbeArenaPerPicture);
            Assert.IsTrue(plan.ChecksOperatorMaxClassAndBTreeFirstProfile);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
        }

        [Test]
        public void CenterComputePoolRulesAdvisor_ExposesPoolFormulaHalfSplitAnd12v12Class3Fit()
        {
            var plan = TacSimEconomyParsers.BuildCenterComputePoolRulesAdvisor(BuildWaveXCTradeFixture());

            Assert.AreEqual("center_compute_pool_admission_rules_ready", plan.Status);
            Assert.AreEqual(500000, plan.StockPoolBaseOpsPerSecond);
            Assert.AreEqual(1000, plan.StockPoolPerUnitOpsPerSecond);
            Assert.AreEqual(120000, plan.StockPoolFloorOpsPerSecond);
            Assert.AreEqual(12, plan.MaxSlotsPerSide);
            Assert.AreEqual(216000, plan.Stock12v12Class3SideLoadOps);
            Assert.IsTrue(plan.CountsClassCeilingsNeverMeasuredUse);
            Assert.IsTrue(plan.CheckedAtChoiceAndLastCheckoutGate);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXCButtonsAndResetsState()
        {
            var root = new GameObject("WaveXCRoot");
            try
            {
                var trade = BuildWaveXCTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindAuthorChecksRules);
                Assert.AreEqual("mind_author_picture_checks_rules_ready", panels.LatestMindAuthorChecksRules.Status);
                Assert.IsNotNull(panels.LatestCenterComputePoolRules);
                Assert.AreEqual("center_compute_pool_admission_rules_ready", panels.LatestCenterComputePoolRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_chk_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_chk_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_chk_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_pol_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_pol_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_pol_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+core",
                        "+minds",
                        "+core",
                        "+tv"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindAuthorChecksRules);
                Assert.IsNull(panels.LatestCenterComputePoolRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_chk_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mch_pol_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
