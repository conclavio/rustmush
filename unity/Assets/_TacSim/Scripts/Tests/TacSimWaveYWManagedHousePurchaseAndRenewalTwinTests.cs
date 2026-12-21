using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YW (PR 288): Organization-Issued House Purchase Rules + Shared Mind License Renewal Twin Rules.
    /// </summary>
    public sealed class TacSimWaveYWManagedHousePurchaseAndRenewalTwinTests
    {
        private static TacSimTradeAndShipState BuildWaveYWTradeFixture(string venue = "ceres")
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
        public void BuildEconomyManagedHousePurchaseRulesAdvisor_ExposesHousePurchasePayoutAndWrapperRules()
        {
            var plan = TacSimEconomyParsers.BuildEconomyManagedHousePurchaseRulesAdvisor(null);
            Assert.AreEqual("economy_managed_house_purchase_rules_ready", plan.Status);
            Assert.AreEqual("market.mind.house.v1", plan.Namespace);
            Assert.AreEqual(3, plan.MaxPayouts);
            Assert.IsTrue(plan.RequestsCarryFactsNotAuthority);
            Assert.IsTrue(plan.PrivateHouseOutputWrappersPreventSubstitution);
            Assert.IsTrue(plan.RegistersNoActionAndPublishesNoEntitlement);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void BuildEconomyMindRenewalTwinRulesAdvisor_ExposesRenewalTwinCapsAndOfferWindow()
        {
            var plan = TacSimEconomyParsers.BuildEconomyMindRenewalTwinRulesAdvisor(null);
            Assert.AreEqual("economy_mind_renewal_twin_rules_ready", plan.Status);
            Assert.AreEqual("market.mind.renewal.v1", plan.PersonalNamespace);
            Assert.AreEqual(2, plan.IssuerFamiliesCount);
            Assert.AreEqual(6, plan.ActionsPerIssuerCount);
            Assert.AreEqual(4, plan.AttemptKindsCount);
            Assert.AreEqual(2419200, plan.DefaultRenewalOfferIcSeconds);
            Assert.AreEqual(2419200, plan.MaxRenewalOfferIcSeconds);
            Assert.AreEqual(8192, plan.MaxRenewalOfferBytes);
            Assert.AreEqual(1024, plan.MaxRenewalReceiptBytes);
            Assert.IsTrue(plan.RetryPreservesOriginalOfferLineage);
            Assert.IsTrue(plan.DefaultCompositionGrantsNoRenewalAction);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveYWCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveYWPanelsTest");
            try
            {
                var trade = BuildWaveYWTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyManagedHousePurchaseRules);
                Assert.AreEqual("economy_managed_house_purchase_rules_ready", panels.LatestEconomyManagedHousePurchaseRules.Status);
                Assert.IsNotNull(panels.LatestEconomyMindRenewalTwinRules);
                Assert.AreEqual("economy_mind_renewal_twin_rules_ready", panels.LatestEconomyMindRenewalTwinRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mhp_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mhp_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mhp_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mrn_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mrn_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mrn_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+market",
                        "+coop",
                        "+minds",
                        "+market",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyManagedHousePurchaseRules);
                Assert.IsNull(panels.LatestEconomyMindRenewalTwinRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_mhp_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_mrn_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
