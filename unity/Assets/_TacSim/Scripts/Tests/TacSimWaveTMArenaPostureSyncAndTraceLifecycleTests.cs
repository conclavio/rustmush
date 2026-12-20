using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TM (PR 148): Arena Unit Posture Sync &amp; Absent-Mind Orders + Diagnostic Mind Trace Lifecycle.
    /// </summary>
    public sealed class TacSimWaveTMArenaPostureSyncAndTraceLifecycleTests
    {
        private static TacSimTradeAndShipState BuildWaveTMTradeFixture(string venue = "ceres")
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
        public void ArenaPostureSyncAdvisor_ReportsThreePosturesOmittedDefaultAndAbsentMindOrders()
        {
            var pst = TacSimEconomyParsers.BuildArenaPostureSyncRulesAdvisor(BuildWaveTMTradeFixture());
            Assert.AreEqual("arena_posture_sync_rules_ready", pst.Status);
            Assert.AreEqual(3, pst.PostureKindsCount);
            Assert.IsTrue(pst.DefaultPostureOmitsSnapshotKey);
            Assert.IsTrue(pst.AbsentMindChangeLaysStandingOrderImmediately);
            Assert.IsTrue(pst.PostureChangeAloneTriggersImmediateFrame);
            Assert.IsTrue(pst.PlayerFlownPostureIsFrameWordOnly);
            Assert.AreEqual(3, pst.Rules.Count);
            Assert.AreEqual("+sortie/plans", pst.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", pst.CheckMindsCommand);
            Assert.AreEqual("+tv", pst.CheckTvCommand);
        }

        [Test]
        public void MindTraceLifecycleAdvisor_ReportsFiveCancelReasonsOneHzFlushAndReadOnlyJoins()
        {
            var trc = TacSimEconomyParsers.BuildMindTraceLifecycleRulesAdvisor(BuildWaveTMTradeFixture());
            Assert.AreEqual("mind_trace_lifecycle_rules_ready", trc.Status);
            Assert.AreEqual(5, trc.CancellationReasonsCount);
            Assert.AreEqual(1, trc.UpdatesPerSimSecond);
            Assert.AreEqual(4, trc.MaxRulePredicatesPerTraceReadback);
            Assert.IsTrue(trc.LateCancelRetainsCoarseFaultWithoutInventingDetail);
            Assert.IsTrue(trc.DiagnosticJoinsNeverAlterExecutionOrState);
            Assert.AreEqual(3, trc.Rules.Count);
            Assert.AreEqual("+minds", trc.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", trc.CheckSortiePlansCommand);
            Assert.AreEqual("+core", trc.CheckCoreCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTMButtonsAndResetsState()
        {
            var root = new GameObject("WaveTMRoot");
            try
            {
                var trade = BuildWaveTMTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestArenaPostureSyncRules);
                Assert.AreEqual("arena_posture_sync_rules_ready", panels.LatestArenaPostureSyncRules.Status);
                Assert.IsNotNull(panels.LatestMindTraceLifecycleRules);
                Assert.AreEqual("mind_trace_lifecycle_rules_ready", panels.LatestMindTraceLifecycleRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pst_snc_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pst_snc_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pst_snc_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("trc_run_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("trc_run_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("trc_run_core", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+minds",
                        "+tv",
                        "+minds",
                        "+sortie/plans",
                        "+core"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestArenaPostureSyncRules);
                Assert.IsNull(panels.LatestMindTraceLifecycleRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
