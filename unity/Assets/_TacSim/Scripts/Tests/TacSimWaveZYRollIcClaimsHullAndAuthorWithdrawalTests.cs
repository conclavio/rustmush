using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZY (PR 316): IC Mind Claims History &amp; Three-Arm Hull Authority + Personal Author Metadata Withdrawal &amp; Title Fence.
    /// </summary>
    public sealed class TacSimWaveZYRollIcClaimsHullAndAuthorWithdrawalTests
    {
        private static TacSimTradeAndShipState BuildWaveZYTradeFixture(string venue = "ceres")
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
        public void BuildRollIcClaimsHullAuthorityRulesAdvisor_ExposesCapsAndThreeArmOrder()
        {
            var plan = TacSimEconomyParsers.BuildRollIcClaimsHullAuthorityRulesAdvisor(null);
            Assert.AreEqual("roll_ic_claims_hull_authority_rules_ready", plan.Status);
            Assert.AreEqual(1024, plan.MaxOpenIcClaims);
            Assert.AreEqual(8192, plan.MaxIcClaimHistory);
            Assert.AreEqual(3, plan.HullAuthorityArmsCount);
            Assert.AreEqual(3, plan.HullRefusalArmsCount);
            Assert.IsTrue(plan.StaffAndAssignmentNeverSubstituteForHullAuthority);
            Assert.IsTrue(plan.CloseReadsNoAuthorityAndKeepsOpenClaimsIntact);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void BuildRollAuthorWithdrawalFenceRulesAdvisor_ExposesZeroRecallAndPersonalTitleFence()
        {
            var plan = TacSimEconomyParsers.BuildRollAuthorWithdrawalFenceRulesAdvisor(null);
            Assert.AreEqual("roll_author_withdrawal_fence_rules_ready", plan.Status);
            Assert.AreEqual("withdraw_authored_mind", plan.ActionId);
            Assert.AreEqual("authored_mind_withdrawn", plan.OutcomeId);
            Assert.AreEqual("personal_author_withdrawal_v1", plan.ProtocolId);
            Assert.IsTrue(plan.HasZeroRecallOrSourcePower);
            Assert.IsTrue(plan.ExcludesHousesAndNonAuthorCharterHolders);
            Assert.IsTrue(plan.WithdrawalFenceRechecksEconomyReadinessAndTitleRevision);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveZYCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZYPanelsTest");
            try
            {
                var trade = BuildWaveZYTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRollIcClaimsHullAuthorityRules);
                Assert.AreEqual("roll_ic_claims_hull_authority_rules_ready", panels.LatestRollIcClaimsHullAuthorityRules.Status);
                Assert.IsNotNull(panels.LatestRollAuthorWithdrawalFenceRules);
                Assert.AreEqual("roll_author_withdrawal_fence_rules_ready", panels.LatestRollAuthorWithdrawalFenceRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_icc_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_icc_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_icc_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_wdr_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_wdr_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_wdr_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+minds",
                        "+coop",
                        "+minds",
                        "+market",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRollIcClaimsHullAuthorityRules);
                Assert.IsNull(panels.LatestRollAuthorWithdrawalFenceRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_icc_ship", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_wdr_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
