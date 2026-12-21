using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YZ (PR 291 — Y-Series Finale): Facility Bay Refit Fee Leg + Closed Original Mind Purchase Preparation Rules.
    /// </summary>
    public sealed class TacSimWaveYZBayRefitFeeAndManagedPurchaseTests
    {
        private static TacSimTradeAndShipState BuildWaveYZTradeFixture(string venue = "ceres")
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
        public void BuildEconomyBayRefitFeeRulesAdvisor_ExposesBayCapabilityAndReservationRules()
        {
            var plan = TacSimEconomyParsers.BuildEconomyBayRefitFeeRulesAdvisor(null);
            Assert.AreEqual("economy_bay_refit_fee_rules_ready", plan.Status);
            Assert.AreEqual("industry.bay_refit.v1", plan.Namespace);
            Assert.AreEqual("industry.bay_refit", plan.HoldPurpose);
            Assert.AreEqual("industry.bay.refit", plan.OperatorCapability);
            Assert.AreEqual(4, plan.BayRefitActionsCount);
            Assert.AreEqual(2419200, plan.ReservationSeconds);
            Assert.AreEqual(8192, plan.MaxOrders);
            Assert.AreEqual(8192, plan.SubjectBytesLimit);
            Assert.AreEqual(16384, plan.HistoryBytesLimit);
            Assert.AreEqual(5, plan.ErrorVariantsCount);
            Assert.IsTrue(plan.NeverTouchesHullTitleOrCustody);
            Assert.IsTrue(plan.CatalogLabelsConferNoAuthority);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", plan.CheckBayQuoteCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void BuildEconomyManagedOriginalPurchaseRulesAdvisor_ExposesClosedNamespacesAndQuoteTtl()
        {
            var plan = TacSimEconomyParsers.BuildEconomyManagedOriginalPurchaseRulesAdvisor(null);
            Assert.AreEqual("economy_managed_original_purchase_rules_ready", plan.Status);
            Assert.AreEqual("market.mind.purchase.v1", plan.Namespace);
            Assert.AreEqual(3, plan.ClosedPurchaseNamespacesCount);
            Assert.AreEqual(3, plan.MaxPayouts);
            Assert.AreEqual(600, plan.MaxQuoteLifetimeSecs);
            Assert.AreEqual(2, plan.AdmittedActionVersionsCount);
            Assert.IsTrue(plan.StrictlyAscendingPayoutAccountsExcludingPayer);
            Assert.IsTrue(plan.NonDeserializableSourceFreeRequest);
            Assert.IsTrue(plan.PayoutSumMustMatchExactPriceIncludingSeller);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveYZCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveYZPanelsTest");
            try
            {
                var trade = BuildWaveYZTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyBayRefitFeeRules);
                Assert.AreEqual("economy_bay_refit_fee_rules_ready", panels.LatestEconomyBayRefitFeeRules.Status);
                Assert.IsNotNull(panels.LatestEconomyManagedOriginalPurchaseRules);
                Assert.AreEqual("economy_managed_original_purchase_rules_ready", panels.LatestEconomyManagedOriginalPurchaseRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_bay_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_bay_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_bay_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mpu_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mpu_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mpu_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+bay/quote ship",
                        "+credit",
                        "+minds",
                        "+market",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyBayRefitFeeRules);
                Assert.IsNull(panels.LatestEconomyManagedOriginalPurchaseRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_bay_bay", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_mpu_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
