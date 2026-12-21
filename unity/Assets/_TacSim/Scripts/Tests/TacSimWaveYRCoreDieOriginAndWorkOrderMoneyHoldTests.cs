using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YR (PR 283): Certified Core Die Origin &amp; Uncertified Heirloom/Gray Die Rules + Work-Order Budget Holds &amp; Bounded Sweep.
    /// </summary>
    public sealed class TacSimWaveYRCoreDieOriginAndWorkOrderMoneyHoldTests
    {
        private static TacSimTradeAndShipState BuildWaveYRTradeFixture(string venue = "ceres")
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
        public void BuildIndustryCoreDieOriginRulesAdvisor_ExposesOriginPolicyAndUncertifiedDieRules()
        {
            var plan = TacSimEconomyParsers.BuildIndustryCoreDieOriginRulesAdvisor(null);
            Assert.AreEqual("industry_core_die_origin_rules_ready", plan.Status);
            Assert.AreEqual(8192, plan.MaxCertificates);
            Assert.AreEqual(8192, plan.RecordBytesLimit);
            Assert.AreEqual(4, plan.MaxChainLines);
            Assert.AreEqual(1000, plan.MaxChainUnits);
            Assert.AreEqual(8, plan.MaxOpeningLines);
            Assert.AreEqual(100000, plan.MaxOpeningUnits);
            Assert.AreEqual(1024, plan.MaxMonthlyQuota);
            Assert.AreEqual(2, plan.OriginAgentsCount);
            Assert.AreEqual(3, plan.DieClassesCount);
            Assert.IsTrue(plan.CommodityQualityAloneIsNotCertification);
            Assert.IsTrue(plan.HeirloomAndGrayDiesBypassQuotaAndVendorSale);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
        }

        [Test]
        public void BuildIndustryWorkOrderMoneyHoldRulesAdvisor_ExposesBudgetHoldAndSweepCaps()
        {
            var plan = TacSimEconomyParsers.BuildIndustryWorkOrderMoneyHoldRulesAdvisor(null);
            Assert.AreEqual("industry_workorder_money_hold_rules_ready", plan.Status);
            Assert.AreEqual("industry.workorder", plan.WorkOrderPurpose);
            Assert.AreEqual(8, plan.MaxWoSettlePerFire);
            Assert.AreEqual(64, plan.MaxWoVisitedPerFire);
            Assert.AreEqual(256, plan.MaxSettlePending);
            Assert.AreEqual(1024, plan.MaxAttemptScan);
            Assert.AreEqual(64, plan.MaxAttemptProbes);
            Assert.IsTrue(plan.EngineOwnedReservationBlocksPlayerRelease);
            Assert.IsTrue(plan.AttemptScopedKeysPreventBrickingAfterRelease);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WaveYRCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveYRPanelsTest");
            try
            {
                var trade = BuildWaveYRTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestIndustryCoreDieOriginRules);
                Assert.AreEqual("industry_core_die_origin_rules_ready", panels.LatestIndustryCoreDieOriginRules.Status);
                Assert.IsNotNull(panels.LatestIndustryWorkOrderMoneyHoldRules);
                Assert.AreEqual("industry_workorder_money_hold_rules_ready", panels.LatestIndustryWorkOrderMoneyHoldRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_cpr_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_cpr_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_cpr_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_mon_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_mon_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_mon_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+core",
                        "+works",
                        "+minds",
                        "+works",
                        "+credit",
                        "+bay ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestIndustryCoreDieOriginRules);
                Assert.IsNull(panels.LatestIndustryWorkOrderMoneyHoldRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ind_cpr_core", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ind_mon_works", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
