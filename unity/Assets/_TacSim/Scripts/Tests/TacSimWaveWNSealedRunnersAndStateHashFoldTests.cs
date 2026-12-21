using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WN (PR 227): Sealed Mind Runner Installation + Deterministic State Hash v2 Fold.
    /// </summary>
    public sealed class TacSimWaveWNSealedRunnersAndStateHashFoldTests
    {
        private static TacSimTradeAndShipState BuildWaveWNTradeFixture(string venue = "ceres")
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
        public void MindSealedRunnerInstallRulesAdvisor_ExposesEnginesSharedCompileAndAllOrNothing()
        {
            var plan = TacSimEconomyParsers.BuildMindSealedRunnerInstallRulesAdvisor(BuildWaveWNTradeFixture());

            Assert.AreEqual("mind_sealed_runner_install_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.SealEnginesCount);
            Assert.AreEqual(2, plan.InstallErrorKindsCount);
            Assert.IsTrue(plan.SharedCompilationBySourceSha256);
            Assert.IsTrue(plan.AllOrNothingNeverSwapsMind);
            Assert.IsTrue(plan.SingleHullInstallPreservesPeers);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
        }

        [Test]
        public void ArenaStateHashFoldRulesAdvisor_ExposesHashV2WordFoldCrossTempoAndFnv1aPin()
        {
            var plan = TacSimEconomyParsers.BuildArenaStateHashFoldRulesAdvisor(BuildWaveWNTradeFixture());

            Assert.AreEqual("arena_state_hash_fold_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.HashVersion);
            Assert.AreEqual(8, plan.FoldWordBytes);
            Assert.AreEqual(3, plan.CrossTempoTestRatesCount);
            Assert.IsTrue(plan.QuantizedIntegersOnlyNoFloatOrWallTime);
            Assert.IsTrue(plan.FieldWalkReplacesJsonForNoticesAndIntents);
            Assert.IsTrue(plan.Fnv1aPreservedForRngAndDesignators);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWNButtonsAndResetsState()
        {
            var root = new GameObject("WaveWNRoot");
            try
            {
                var trade = BuildWaveWNTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindSealedRunnerInstallRules);
                Assert.AreEqual("mind_sealed_runner_install_rules_ready", panels.LatestMindSealedRunnerInstallRules.Status);
                Assert.IsNotNull(panels.LatestArenaStateHashFoldRules);
                Assert.AreEqual("arena_state_hash_fold_rules_ready", panels.LatestArenaStateHashFoldRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_sld_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_sld_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_sld_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_hsh_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_hsh_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_hsh_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+core",
                        "+sortie/plans",
                        "+tv",
                        "+minds"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindSealedRunnerInstallRules);
                Assert.IsNull(panels.LatestArenaStateHashFoldRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_sld_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("arn_hsh_plans", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
