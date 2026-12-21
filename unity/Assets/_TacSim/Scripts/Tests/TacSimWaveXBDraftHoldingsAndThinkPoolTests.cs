using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XB (PR 241): Saved Draft Mind Holdings + Process-Wide FIFO Mind Think Pool.
    /// </summary>
    public sealed class TacSimWaveXBDraftHoldingsAndThinkPoolTests
    {
        private static TacSimTradeAndShipState BuildWaveXBTradeFixture(string venue = "ceres")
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
        public void DraftHoldingsRulesAdvisor_ExposesFollowPinClassFloorOriginalAccessAndCheckout()
        {
            var plan = TacSimEconomyParsers.BuildDraftHoldingsRulesAdvisor(BuildWaveXBTradeFixture());

            Assert.AreEqual("draft_mind_holdings_checkout_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.SelectionModesCount);
            Assert.AreEqual(1, plan.MinimumAuthoredCoreClass);
            Assert.IsTrue(plan.ExcludesMarkedDerivativesViaOriginalAccess);
            Assert.IsTrue(plan.CheckoutRevalidatesExactSavedPinUnderOwner);
            Assert.IsTrue(plan.DiagnosticAccessCheckedSeparatelyFromFrozenSeal);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
        }

        [Test]
        public void MindThinkPoolRulesAdvisor_ExposesWorkersFifoOrderDeterminismAndPanicVoid()
        {
            var plan = TacSimEconomyParsers.BuildMindThinkPoolRulesAdvisor(BuildWaveXBTradeFixture());

            Assert.AreEqual("mind_think_pool_fifo_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.DefaultWorkerThreadsCount);
            Assert.IsTrue(plan.FifoBatchAndJobOrderPreserved);
            Assert.IsTrue(plan.SaturationDelaysWakeNeverChangesResult);
            Assert.IsTrue(plan.EscapedWorkerPanicVoidsMatchWholeBatch);
            Assert.IsTrue(plan.ArenaLibraryIsolatedFromPoolModule);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXBButtonsAndResetsState()
        {
            var root = new GameObject("WaveXBRoot");
            try
            {
                var trade = BuildWaveXBTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestDraftHoldingsRules);
                Assert.AreEqual("draft_mind_holdings_checkout_rules_ready", panels.LatestDraftHoldingsRules.Status);
                Assert.IsNotNull(panels.LatestMindThinkPoolRules);
                Assert.AreEqual("mind_think_pool_fifo_rules_ready", panels.LatestMindThinkPoolRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_drf_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_drf_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_drf_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_pl_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_pl_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_pl_tv", string.Empty));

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
                Assert.IsNull(panels.LatestDraftHoldingsRules);
                Assert.IsNull(panels.LatestMindThinkPoolRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mch_drf_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_pl_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
