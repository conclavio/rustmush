using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WP (PR 229): Observer-Pure Native Stock Mind Oracle + Immutable Filed Executable Holdings.
    /// </summary>
    public sealed class TacSimWaveWPNativeStockMindAndFiledExecutableTests
    {
        private static TacSimTradeAndShipState BuildWaveWPTradeFixture(string venue = "ceres")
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
        public void ArenaNativeStockMindRulesAdvisor_ExposesKeysStagesIntentsAndObserverPurity()
        {
            var plan = TacSimEconomyParsers.BuildArenaNativeStockMindRulesAdvisor(BuildWaveWPTradeFixture());

            Assert.AreEqual("arena_native_stock_mind_rules_ready", plan.Status);
            Assert.AreEqual(15, plan.CanonicalMemoryKeysCount);
            Assert.AreEqual(7, plan.EmissionOrderStagesCount);
            Assert.AreEqual(4, plan.BaseIntentsPlusSlotsOverhead);
            Assert.IsTrue(plan.ObserverPureTotalOrderNoRngOrClock);
            Assert.IsTrue(plan.EmitsGoalOnlyWhenChanged);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void MatchFiledExecutableRulesAdvisor_ExposesClassesCertifiedMinRollCheckoutAndSourceAcl()
        {
            var plan = TacSimEconomyParsers.BuildMatchFiledExecutableRulesAdvisor(BuildWaveWPTradeFixture());

            Assert.AreEqual("match_filed_executable_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.RatingClassesCount);
            Assert.IsTrue(plan.SeparatesDeclaredAndCertifiedMinimum);
            Assert.IsTrue(plan.ReResolvesThroughRollAtCheckout);
            Assert.IsTrue(plan.SourceNeverEntersPublicListingOrAcl);
            Assert.IsTrue(plan.RequiresHardwareAndCapAtLeastMinimum);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWPButtonsAndResetsState()
        {
            var root = new GameObject("WaveWPRoot");
            try
            {
                var trade = BuildWaveWPTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestArenaNativeStockMindRules);
                Assert.AreEqual("arena_native_stock_mind_rules_ready", panels.LatestArenaNativeStockMindRules.Status);
                Assert.IsNotNull(panels.LatestMatchFiledExecutableRules);
                Assert.AreEqual("match_filed_executable_rules_ready", panels.LatestMatchFiledExecutableRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_stk_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_stk_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_stk_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_fld_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_fld_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_fld_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+tv",
                        "+minds",
                        "+core",
                        "+market"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestArenaNativeStockMindRules);
                Assert.IsNull(panels.LatestMatchFiledExecutableRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("arn_stk_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mtc_fld_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
