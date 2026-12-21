using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WI (PR 222): Balanced Squad Dealing + Deliberation Unit-Minute CostGuard.
    /// </summary>
    public sealed class TacSimWaveWIDeliberationSquadAndCostGuardTests
    {
        private static TacSimTradeAndShipState BuildWaveWITradeFixture(string venue = "ceres")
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
        public void DeliberationSquadDealingRulesAdvisor_ExposesBoundsEvenDealingAndDecapitationRule()
        {
            var plan = TacSimEconomyParsers.BuildDeliberationSquadDealingRulesAdvisor(BuildWaveWITradeFixture());

            Assert.AreEqual("deliberation_squad_dealing_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.DefaultSquadSize);
            Assert.AreEqual(16, plan.MaxSquadSize);
            Assert.AreEqual(32, plan.MaxSquadsPerSide);
            Assert.IsTrue(plan.DealtEvenlyNotChunked);
            Assert.IsTrue(plan.LowestUnitIdCommanderNoHandoverOnWreck);
            Assert.IsTrue(plan.SeatedPlayerUnitsExcludedFromSquads);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
        }

        [Test]
        public void DeliberationCostGuardRulesAdvisor_ExposesRouteColumnsScopesAndWorstCallCap()
        {
            var plan = TacSimEconomyParsers.BuildDeliberationCostGuardRulesAdvisor(BuildWaveWITradeFixture());

            Assert.AreEqual("deliberation_cost_guard_rules_ready", plan.Status);
            Assert.AreEqual("tacsim_deliberate", plan.RouteKey);
            Assert.AreEqual(12, plan.TableColumnsCount);
            Assert.AreEqual(4, plan.BudgetLedgerScopesCount);
            Assert.IsTrue(plan.NormalizesPerUnitMinute);
            Assert.IsTrue(plan.PreCallGuardUsesWorstSeenCost);
            Assert.IsTrue(plan.LedgerTokensNeverEvictOnAuditWrap);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWIButtonsAndResetsState()
        {
            var root = new GameObject("WaveWIRoot");
            try
            {
                var trade = BuildWaveWITradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestDeliberationSquadDealingRules);
                Assert.AreEqual("deliberation_squad_dealing_rules_ready", panels.LatestDeliberationSquadDealingRules.Status);
                Assert.IsNotNull(panels.LatestDeliberationCostGuardRules);
                Assert.AreEqual("deliberation_cost_guard_rules_ready", panels.LatestDeliberationCostGuardRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dlb_sqd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dlb_sqd_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dlb_sqd_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dlb_cst_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dlb_cst_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dlb_cst_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+sortie/crew",
                        "+minds",
                        "+sortie/plans",
                        "+minds",
                        "+credit",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestDeliberationSquadDealingRules);
                Assert.IsNull(panels.LatestDeliberationCostGuardRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
