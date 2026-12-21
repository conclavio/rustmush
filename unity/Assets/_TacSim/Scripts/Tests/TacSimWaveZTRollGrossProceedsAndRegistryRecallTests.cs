using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZT (PR 311): Gross-Based Proceeds Split &amp; Ancestor Royalty Caps + Filed-Revision Registry Recall &amp; Fence Recheck.
    /// </summary>
    public sealed class TacSimWaveZTRollGrossProceedsAndRegistryRecallTests
    {
        private static TacSimTradeAndShipState BuildWaveZTTradeFixture(string venue = "ceres")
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
                    ""name"": ""MV Horizon"",
                    ""status"": ""docked"",
                    ""location"": ""{venue}"",
                    ""cargo_used_kg"": 0,
                    ""cargo_cap_kg"": 10000
                }}
            }}"));
            return trade;
        }

        [Test]
        public void BuildRollGrossProceedsSplitRulesAdvisor_ExposesAncestorRoyaltyAndPayeeBounds()
        {
            var plan = TacSimEconomyParsers.BuildRollGrossProceedsSplitRulesAdvisor(null);
            Assert.AreEqual("roll_gross_proceeds_split_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.MaxParentCuts);
            Assert.AreEqual(300, plan.MaxParentPermille);
            Assert.AreEqual(6, plan.MaxExactPayees);
            Assert.AreEqual(1000, plan.PermilleDenominator);
            Assert.IsTrue(plan.EachCutFlooredIndependentlyBeforeMerge);
            Assert.IsTrue(plan.ZeroGrossStillValidatesRateAndLineageLimits);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
        }

        [Test]
        public void BuildRollRegistryRecallFenceRulesAdvisor_ExposesCapabilityAndFenceRecheck()
        {
            var plan = TacSimEconomyParsers.BuildRollRegistryRecallFenceRulesAdvisor(null);
            Assert.AreEqual("roll_registry_recall_fence_rules_ready", plan.Status);
            Assert.AreEqual("roll.registry.recall", plan.RecallCapability);
            Assert.AreEqual("RegistryReview", plan.RequiredReason);
            Assert.IsTrue(plan.SharedRatingAndCapturedSealsStayImmutable);
            Assert.IsTrue(plan.DeclaringCapabilityDoesNotGrantIt);
            Assert.IsTrue(plan.FenceRechecksLiveOrgAuthorityAtPrepare);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WaveZTCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZTPanelsTest");
            try
            {
                var trade = BuildWaveZTTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRollGrossProceedsSplitRules);
                Assert.AreEqual("roll_gross_proceeds_split_rules_ready", panels.LatestRollGrossProceedsSplitRules.Status);
                Assert.IsNotNull(panels.LatestRollRegistryRecallFenceRules);
                Assert.AreEqual("roll_registry_recall_fence_rules_ready", panels.LatestRollRegistryRecallFenceRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_prc_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_prc_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_prc_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_rcl_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_rcl_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_rcl_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+credit",
                        "+minds",
                        "+minds",
                        "+coop",
                        "+market"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRollGrossProceedsSplitRules);
                Assert.IsNull(panels.LatestRollRegistryRecallFenceRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_prc_market", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_rcl_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
