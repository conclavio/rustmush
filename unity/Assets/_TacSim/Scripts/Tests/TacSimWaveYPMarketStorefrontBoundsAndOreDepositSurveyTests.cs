using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YP (PR 281): Market Storefront, Catalog &amp; Trade-Tape Ceilings + Ore Deposit Reserves, Survey Bands &amp; Claim Tenure Caps.
    /// </summary>
    public sealed class TacSimWaveYPMarketStorefrontBoundsAndOreDepositSurveyTests
    {
        private static TacSimTradeAndShipState BuildWaveYPTradeFixture(string venue = "ceres")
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
        public void BuildMarketStorefrontTapeBoundsRulesAdvisor_ExposesStorefrontAndTapeCaps()
        {
            var plan = TacSimEconomyParsers.BuildMarketStorefrontTapeBoundsRulesAdvisor(null);
            Assert.AreEqual("market_storefront_tape_bounds_rules_ready", plan.Status);
            Assert.AreEqual(512, plan.MaxCatalogEntriesPerPack);
            Assert.AreEqual(4096, plan.MaxCatalogEntries);
            Assert.AreEqual(64, plan.MaxListingsPerVendor);
            Assert.AreEqual(1024, plan.MaxListings);
            Assert.AreEqual(32, plan.MaxListingsPerSeller);
            Assert.AreEqual(2048, plan.MaxQuotes);
            Assert.AreEqual(1024, plan.MaxTradeRows);
            Assert.AreEqual(8, plan.MaxOpenQuotesPerBuyer);
            Assert.AreEqual(64, plan.MaxVendors);
            Assert.AreEqual(32, plan.MaxSources);
            Assert.AreEqual(100000, plan.MaxQuantity);
            Assert.AreEqual(5, plan.RepresentationVariantsCount);
            Assert.IsTrue(plan.TradeTapeNeverStarvesNewQuotes);
            Assert.IsTrue(plan.CorruptMarketDocsSkipWithoutFailingBoot);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", plan.CheckVendorsCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void BuildIndustryOreDepositSurveyRulesAdvisor_ExposesOreReserveAndClaimCaps()
        {
            var plan = TacSimEconomyParsers.BuildIndustryOreDepositSurveyRulesAdvisor(null);
            Assert.AreEqual("industry_ore_deposit_survey_rules_ready", plan.Status);
            Assert.AreEqual(8, plan.MaxOreDepositsPerPlace);
            Assert.AreEqual(8, plan.MaxSurveyBands);
            Assert.AreEqual(8, plan.MaxClaimsPerSubject);
            Assert.AreEqual(16, plan.MaxCurvePoints);
            Assert.AreEqual(100, plan.MaxAccessibility);
            Assert.AreEqual(1000000000, plan.MaxOreReserve);
            Assert.AreEqual(1000000, plan.MaxCycleYield);
            Assert.AreEqual(1000000, plan.MaxExtractionCycles);
            Assert.AreEqual(1000, plan.MaxClaimPriority);
            Assert.AreEqual(315360000, plan.MaxClaimTermSecs);
            Assert.AreEqual(31536000000L, plan.MaxStaffClaimTermSecs);
            Assert.AreEqual(240, plan.MaxReasonBytes);
            Assert.AreEqual(128, plan.MaxListPages);
            Assert.AreEqual(64, plan.MaxListRows);
            Assert.AreEqual(4096, plan.MaxAppliedMarkers);
            Assert.IsTrue(plan.UnextractedReservesLiveInInventoryPoolsOnly);
            Assert.IsTrue(plan.RepeatedSurveysNeverNarrowRecordedBands);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+survey", plan.CheckSurveyCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WaveYPCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveYPPanelsTest");
            try
            {
                var trade = BuildWaveYPTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMarketStorefrontTapeBoundsRules);
                Assert.AreEqual("market_storefront_tape_bounds_rules_ready", panels.LatestMarketStorefrontTapeBoundsRules.Status);
                Assert.IsNotNull(panels.LatestIndustryOreDepositSurveyRules);
                Assert.AreEqual("industry_ore_deposit_survey_rules_ready", panels.LatestIndustryOreDepositSurveyRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_rec_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_rec_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_rec_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_rec_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_rec_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_rec_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/vendors",
                        "+credit",
                        "+survey",
                        "+works",
                        "+chart"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMarketStorefrontTapeBoundsRules);
                Assert.IsNull(panels.LatestIndustryOreDepositSurveyRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mkt_rec_market", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ind_rec_survey", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
