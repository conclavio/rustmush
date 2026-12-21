using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YX (PR 289): Industry Core Integration Money &amp; Title Leg + Paid Core Refit Money &amp; Shop-Adjacency Rules.
    /// </summary>
    public sealed class TacSimWaveYXCoreIntegrationAndCoreRefitMoneyTests
    {
        private static TacSimTradeAndShipState BuildWaveYXTradeFixture(string venue = "ceres")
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
        public void BuildEconomyCoreIntegrationMoneyRulesAdvisor_ExposesHoldPurposeAndOpaqueCompletionRules()
        {
            var plan = TacSimEconomyParsers.BuildEconomyCoreIntegrationMoneyRulesAdvisor(null);
            Assert.AreEqual("economy_core_integration_money_rules_ready", plan.Status);
            Assert.AreEqual("industry.core_integration.v1", plan.Namespace);
            Assert.AreEqual("industry.core_integration", plan.HoldPurpose);
            Assert.AreEqual(3, plan.IntegrationActionsCount);
            Assert.AreEqual(5, plan.ErrorVariantsCount);
            Assert.AreEqual(8192, plan.MaxOrders);
            Assert.AreEqual(8192, plan.SubjectBytesLimit);
            Assert.AreEqual(16384, plan.HistoryBytesLimit);
            Assert.IsTrue(plan.CompletionRequiresOpaqueReservedCoreOutput);
            Assert.IsTrue(plan.CancellationTargetsImmutableAdmissionNotLiveConfig);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void BuildEconomyCoreRefitMoneyRulesAdvisor_ExposesFittingFeeReservationAndAtShopRules()
        {
            var plan = TacSimEconomyParsers.BuildEconomyCoreRefitMoneyRulesAdvisor(null);
            Assert.AreEqual("economy_core_refit_money_rules_ready", plan.Status);
            Assert.AreEqual("industry.core_refit.v1", plan.Namespace);
            Assert.AreEqual("industry.core_refit", plan.HoldPurpose);
            Assert.AreEqual(4, plan.RefitActionsCount);
            Assert.AreEqual(10000, plan.FittingFeeMinor);
            Assert.AreEqual(2419200, plan.ReservationSeconds);
            Assert.AreEqual(8192, plan.MaxOrders);
            Assert.AreEqual(8192, plan.SubjectBytesLimit);
            Assert.AreEqual(16384, plan.HistoryBytesLimit);
            Assert.AreEqual(5, plan.ErrorVariantsCount);
            Assert.IsTrue(plan.UnifiedAtShopPredicateSharedWithIndustry);
            Assert.IsTrue(plan.CatalogLabelsConferNoAuthority);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveYXCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveYXPanelsTest");
            try
            {
                var trade = BuildWaveYXTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyCoreIntegrationMoneyRules);
                Assert.AreEqual("economy_core_integration_money_rules_ready", panels.LatestEconomyCoreIntegrationMoneyRules.Status);
                Assert.IsNotNull(panels.LatestEconomyCoreRefitMoneyRules);
                Assert.AreEqual("economy_core_refit_money_rules_ready", panels.LatestEconomyCoreRefitMoneyRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_cin_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_cin_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_cin_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_crf_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_crf_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_crf_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+core",
                        "+works",
                        "+credit",
                        "+bay ship",
                        "+core",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyCoreIntegrationMoneyRules);
                Assert.IsNull(panels.LatestEconomyCoreRefitMoneyRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_cin_core", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_crf_bay", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
