using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XN (PR 253): Personal Seller Escrow &amp; Standing Acceptance + Ore Deposit Custody Seam.
    /// </summary>
    public sealed class TacSimWaveXNPersonalSellerAndDepositCustodyTests
    {
        private static TacSimTradeAndShipState BuildWaveXNTradeFixture(string venue = "ceres")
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
        public void MarketPersonalSellerRulesAdvisor_ExposesSellerCapTtlBidEscrowAndStandingAcceptance()
        {
            var plan = TacSimEconomyParsers.BuildMarketPersonalSellerRulesAdvisor(BuildWaveXNTradeFixture());

            Assert.AreEqual("market_personal_seller_escrow_rules_ready", plan.Status);
            Assert.AreEqual(32, plan.MaxListingsPerSeller);
            Assert.AreEqual(1024, plan.MaxStoreListings);
            Assert.AreEqual(100000, plan.MaxListingQuantity);
            Assert.AreEqual(1209600, plan.DefaultListingTtlRealSecs);
            Assert.AreEqual(336, plan.DefaultListingTtlIcDays);
            Assert.IsTrue(plan.BidEscrowsFullTotalAtPostingAndReceivesIntoVaultOnly);
            Assert.IsTrue(plan.StandingAcceptanceTradesWhileAbsentAndRevokesOnWithdraw);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", plan.CheckVendorsCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void IndustryDepositCustodyRulesAdvisor_ExposesRegisteredVaultQuantityOnlyAndStatelessBoot()
        {
            var plan = TacSimEconomyParsers.BuildIndustryDepositCustodyRulesAdvisor(BuildWaveXNTradeFixture());

            Assert.AreEqual("industry_ore_deposit_custody_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.VaultsPerOreDeposit);
            Assert.IsFalse(plan.ClaimsAnyWorldObject);
            Assert.IsTrue(plan.RefusesPhysicalObjectMovesIntoAndOutOfSeam);
            Assert.IsTrue(plan.StatelessBackingValidPreventsBootOrderDrift);
            Assert.IsTrue(plan.ContentsAlwaysEmptySomeNeverNone);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+survey", plan.CheckSurveyCommand);
            Assert.AreEqual("+chart/ground", plan.CheckChartCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXNButtonsAndResetsState()
        {
            var root = new GameObject("WaveXNRoot");
            try
            {
                var trade = BuildWaveXNTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMarketPersonalSellerRules);
                Assert.AreEqual("market_personal_seller_escrow_rules_ready", panels.LatestMarketPersonalSellerRules.Status);
                Assert.IsNotNull(panels.LatestIndustryDepositCustodyRules);
                Assert.AreEqual("industry_ore_deposit_custody_rules_ready", panels.LatestIndustryDepositCustodyRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_slr_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_slr_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_slr_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_cus_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_cus_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_cus_works", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/vendors",
                        "+ship",
                        "+survey",
                        "+chart/ground",
                        "+works"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMarketPersonalSellerRules);
                Assert.IsNull(panels.LatestIndustryDepositCustodyRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mkt_slr_market", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ind_cus_survey", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
