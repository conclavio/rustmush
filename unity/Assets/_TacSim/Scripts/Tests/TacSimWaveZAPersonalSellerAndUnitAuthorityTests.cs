using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZA (PR 292 — Z-Series Launch): Personal Seller Standing Orders &amp; Private Offers + Live Journal-Backed Unit Authority Rules.
    /// </summary>
    public sealed class TacSimWaveZAPersonalSellerAndUnitAuthorityTests
    {
        private static TacSimTradeAndShipState BuildWaveZATradeFixture(string venue = "ceres")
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
        public void BuildMarketPersonalSellerStandingRulesAdvisor_ExposesStandingOrderAndPrivateOfferRules()
        {
            var plan = TacSimEconomyParsers.BuildMarketPersonalSellerStandingRulesAdvisor(null);
            Assert.AreEqual("market_personal_seller_standing_rules_ready", plan.Status);
            Assert.AreEqual(1209600, plan.PersonalListingTtlSecs);
            Assert.AreEqual(32, plan.MaxListingsPerSeller);
            Assert.AreEqual(1024, plan.MaxStoreListings);
            Assert.AreEqual(100000, plan.MaxQuantity);
            Assert.AreEqual(3, plan.PersonalListingModesCount);
            Assert.IsTrue(plan.TradesWhileSellerAwayViaStandingAcceptance);
            Assert.IsTrue(plan.BulkBidsReceiveIntoVaultNeverHold);
            Assert.IsTrue(plan.PrivateOffersRefusedToNonCounterparty);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void BuildEconomyUnitAuthorityFactsRulesAdvisor_ExposesLiveJournalAuthorityAndBayStandingRules()
        {
            var plan = TacSimEconomyParsers.BuildEconomyUnitAuthorityFactsRulesAdvisor(null);
            Assert.AreEqual("economy_unit_authority_facts_rules_ready", plan.Status);
            Assert.AreEqual("unit.maintain_refit", plan.BayGrantCapability);
            Assert.AreEqual(4, plan.IndependentAxesCount);
            Assert.IsTrue(plan.ZeroAuthorityFactsCachedBetweenEvaluations);
            Assert.IsTrue(plan.BayHullTitleMustBeActiveUnfrozenUnstolenUnencumbered);
            Assert.IsTrue(plan.EquipmentLeaseRecomputesConsentHashAndEncumbrance);
            Assert.IsTrue(plan.SystemIssuerDeniedAsOperationalActor);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WaveZACards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZAPanelsTest");
            try
            {
                var trade = BuildWaveZATradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMarketPersonalSellerStandingRules);
                Assert.AreEqual("market_personal_seller_standing_rules_ready", panels.LatestMarketPersonalSellerStandingRules.Status);
                Assert.IsNotNull(panels.LatestEconomyUnitAuthorityFactsRules);
                Assert.AreEqual("economy_unit_authority_facts_rules_ready", panels.LatestEconomyUnitAuthorityFactsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_sel_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_sel_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_sel_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_uau_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_uau_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_uau_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+credit",
                        "+ship",
                        "+ship",
                        "+bay ship",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMarketPersonalSellerStandingRules);
                Assert.IsNull(panels.LatestEconomyUnitAuthorityFactsRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mkt_sel_market", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_uau_ship", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
