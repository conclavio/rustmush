using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZV (PR 313): Compiled-Owner Declare-and-Activate Operation Bond + Housing Obj.home 1:1 Tenancy Invariant &amp; Dispersal.
    /// </summary>
    public sealed class TacSimWaveZVCampaignCompiledDeclareAndHousingHomeInvariantTests
    {
        private static TacSimTradeAndShipState BuildWaveZVTradeFixture(string venue = "ceres")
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
        public void BuildCampaignCompiledDeclareRulesAdvisor_ExposesCapsNoticeBandAndBondFirst()
        {
            var plan = TacSimEconomyParsers.BuildCampaignCompiledDeclareRulesAdvisor(null);
            Assert.AreEqual("campaign_compiled_declare_rules_ready", plan.Status);
            Assert.AreEqual(32, plan.MaxOperationsPerIssuer);
            Assert.AreEqual(512, plan.MaxWorldOperations);
            Assert.AreEqual(28, plan.NoticeMinDaysIc);
            Assert.AreEqual(84, plan.NoticeMaxDaysIc);
            Assert.AreEqual(1, plan.MinWindowSecs);
            Assert.IsTrue(plan.BornActivatedOnlyAfterBondPlaced);
            Assert.IsTrue(plan.AllocatorPersistedAndNeverReissuedOnRefusal);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void BuildHousingHomeInvariantRulesAdvisor_ExposesTenantsOnlyAndCycleFailClosed()
        {
            var plan = TacSimEconomyParsers.BuildHousingHomeInvariantRulesAdvisor(null);
            Assert.AreEqual("housing_home_invariant_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.EnclosingRoomOutcomesCount);
            Assert.IsTrue(plan.GuestsNeverHomedOnActivate);
            Assert.IsTrue(plan.OutsideHomeCarveOutPreservesSecondLease);
            Assert.IsTrue(plan.CycleOrDepthOverflowFailsClosedToAnchorForClear);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WaveZVCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZVPanelsTest");
            try
            {
                var trade = BuildWaveZVTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCampaignCompiledDeclareRules);
                Assert.AreEqual("campaign_compiled_declare_rules_ready", panels.LatestCampaignCompiledDeclareRules.Status);
                Assert.IsNotNull(panels.LatestHousingHomeInvariantRules);
                Assert.AreEqual("housing_home_invariant_rules_ready", panels.LatestHousingHomeInvariantRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_dcl_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_dcl_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_dcl_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_hom_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_hom_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_hom_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+coop",
                        "+credit",
                        "+coop",
                        "+credit",
                        "+ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCampaignCompiledDeclareRules);
                Assert.IsNull(panels.LatestHousingHomeInvariantRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("cmp_dcl_plans", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("hsg_hom_coop", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
