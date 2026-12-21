using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XA (PR 240 — X-Series Launch Milestone): Rhai Runner ROM Fallback + Think Context Lattice.
    /// </summary>
    public sealed class TacSimWaveXARhaiRunnerAndThinkContextTests
    {
        private static TacSimTradeAndShipState BuildWaveXATradeFixture(string venue = "ceres")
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
        public void MindRhaiRunnerRulesAdvisor_ExposesRomStandInFaultTiersRollbackAndClockIsolation()
        {
            var plan = TacSimEconomyParsers.BuildMindRhaiRunnerRulesAdvisor(BuildWaveXATradeFixture());

            Assert.AreEqual("mind_rhai_runner_rom_fallback_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.FaultPrecedenceTiersCount);
            Assert.AreEqual(8, plan.MaxTraceLinesPerThink);
            Assert.IsTrue(plan.DroppedUsesNativeRomStandIn);
            Assert.IsTrue(plan.FaultReturnsZeroIntentsAndPriorMemory);
            Assert.IsTrue(plan.RecordingClockIsolatedFromArena);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void MindThinkContextRulesAdvisor_Exposes16Calls4Refusals16TerrainReadsAndArcSharing()
        {
            var plan = TacSimEconomyParsers.BuildMindThinkContextRulesAdvisor(BuildWaveXATradeFixture());

            Assert.AreEqual("mind_think_context_lattice_rules_ready", plan.Status);
            Assert.AreEqual(16, plan.ZeroFeeContextFunctionsCount);
            Assert.AreEqual(4, plan.RefusalCauseWordsCount);
            Assert.AreEqual(16, plan.MaxTerrainCallsPerThink);
            Assert.IsTrue(plan.OneThinkPerThreadArcSharedViewAndMap);
            Assert.IsTrue(plan.FirstRefusalLatchedUncatchableByTry);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXAButtonsAndResetsState()
        {
            var root = new GameObject("WaveXARoot");
            try
            {
                var trade = BuildWaveXATradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindRhaiRunnerRules);
                Assert.AreEqual("mind_rhai_runner_rom_fallback_rules_ready", panels.LatestMindRhaiRunnerRules.Status);
                Assert.IsNotNull(panels.LatestMindThinkContextRules);
                Assert.AreEqual("mind_think_context_lattice_rules_ready", panels.LatestMindThinkContextRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_run_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_run_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_run_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_ctx_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_ctx_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_ctx_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+sortie/plans",
                        "+minds",
                        "+sortie/plans",
                        "+tv"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindRhaiRunnerRules);
                Assert.IsNull(panels.LatestMindThinkContextRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_run_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_ctx_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
