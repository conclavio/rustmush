using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WM (PR 226): Compact Standard Mind Starter + Metered stock::* Combat Helpers.
    /// </summary>
    public sealed class TacSimWaveWMMindStarterAndStockHelpersTests
    {
        private static TacSimTradeAndShipState BuildWaveWMTradeFixture(string venue = "ceres")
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
        public void MindStandardStarterRulesAdvisor_ExposesSizeLimitFieldsClassAndNoClamping()
        {
            var plan = TacSimEconomyParsers.BuildMindStandardStarterRulesAdvisor(BuildWaveWMTradeFixture());

            Assert.AreEqual("mind_standard_starter_rules_ready", plan.Status);
            Assert.AreEqual(1024, plan.MaxStarterSourceBytes);
            Assert.AreEqual(24, plan.LineProfileFieldCount);
            Assert.AreEqual("I", plan.DeclaredCoreClass);
            Assert.IsTrue(plan.DefaultsCapturedWithoutClamping);
            Assert.IsTrue(plan.NoPrivilegedNativeFallback);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
        }

        [Test]
        public void MindMeteredStockHelpersRulesAdvisor_ExposesHelpersPrivateKernelsCapAndBudget()
        {
            var plan = TacSimEconomyParsers.BuildMindMeteredStockHelpersRulesAdvisor(BuildWaveWMTradeFixture());

            Assert.AreEqual("mind_metered_stock_helpers_rules_ready", plan.Status);
            Assert.AreEqual(7, plan.PublicHelpersCount);
            Assert.AreEqual(31, plan.PrivateReferenceFunctionsCount);
            Assert.AreEqual(40, plan.TemporaryCompileFunctionCap);
            Assert.IsTrue(plan.ExplicitMemoryPassingNoImplicitState);
            Assert.IsTrue(plan.NonemptyRulesOverrideAutoArming);
            Assert.IsTrue(plan.SingleCallerBudgetFailClosed);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWMButtonsAndResetsState()
        {
            var root = new GameObject("WaveWMRoot");
            try
            {
                var trade = BuildWaveWMTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindStandardStarterRules);
                Assert.AreEqual("mind_standard_starter_rules_ready", panels.LatestMindStandardStarterRules.Status);
                Assert.IsNotNull(panels.LatestMindMeteredStockHelpersRules);
                Assert.AreEqual("mind_metered_stock_helpers_rules_ready", panels.LatestMindMeteredStockHelpersRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_str_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_str_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_str_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_stk_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_stk_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_stk_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+core",
                        "+minds",
                        "+core",
                        "+sortie/plans"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindStandardStarterRules);
                Assert.IsNull(panels.LatestMindMeteredStockHelpersRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_str_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_stk_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
