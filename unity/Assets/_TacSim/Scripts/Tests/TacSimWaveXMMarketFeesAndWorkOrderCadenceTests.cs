using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XM (PR 252): Exchange Fees (Listing/Cut/Levy) + Authoritative Work-Order Cadence.
    /// </summary>
    public sealed class TacSimWaveXMMarketFeesAndWorkOrderCadenceTests
    {
        private static TacSimTradeAndShipState BuildWaveXMTradeFixture(string venue = "ceres")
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
        public void MarketExchangeFeesRulesAdvisor_ExposesListingCutLevyAndHouseExemption()
        {
            var plan = TacSimEconomyParsers.BuildMarketExchangeFeesRulesAdvisor(BuildWaveXMTradeFixture());

            Assert.AreEqual("market_exchange_fees_rules_ready", plan.Status);
            Assert.AreEqual(10, plan.ListingFeePermille);
            Assert.AreEqual(30, plan.SaleCutPermille);
            Assert.AreEqual(10, plan.LevyPermille);
            Assert.AreEqual(40, plan.TotalSaleDeductionPermille);
            Assert.IsTrue(plan.ChargedOncePerListingWithIdempotencyKey);
            Assert.IsTrue(plan.LotHoldRenewalNotANewListing);
            Assert.IsTrue(plan.HouseAndVendorListingsExempt);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", plan.CheckVendorsCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void IndustryWorkOrderCadenceRulesAdvisor_ExposesCapsHourlyCadenceAnd256CatchUp()
        {
            var plan = TacSimEconomyParsers.BuildIndustryWorkOrderCadenceRulesAdvisor(BuildWaveXMTradeFixture());

            Assert.AreEqual("industry_work_order_cadence_rules_ready", plan.Status);
            Assert.AreEqual(10, plan.MaxWorkOrderInputs);
            Assert.AreEqual(16, plan.MaxWorkOrderOutputs);
            Assert.AreEqual(12, plan.MaxReservationsPerOrder);
            Assert.AreEqual(16, plan.MaxWorkOrderRequires);
            Assert.AreEqual(16, plan.MaxActiveWorkOrdersPerRequester);
            Assert.AreEqual(1000000, plan.MaxWorkOrderQuantity);
            Assert.AreEqual(1000000000, plan.MaxRecipeWorkUnits);
            Assert.AreEqual(3600, plan.ProductionCadenceSecs);
            Assert.AreEqual(1, plan.ProductionUnitsPerOccurrence);
            Assert.AreEqual(256, plan.ProductionMaxCatchUp);
            Assert.IsTrue(plan.CausalOrderIdAndDeterministicHolderKey);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+yard", plan.CheckYardCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXMButtonsAndResetsState()
        {
            var root = new GameObject("WaveXMRoot");
            try
            {
                var trade = BuildWaveXMTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMarketExchangeFeesRules);
                Assert.AreEqual("market_exchange_fees_rules_ready", panels.LatestMarketExchangeFeesRules.Status);
                Assert.IsNotNull(panels.LatestIndustryWorkOrderCadenceRules);
                Assert.AreEqual("industry_work_order_cadence_rules_ready", panels.LatestIndustryWorkOrderCadenceRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_fee_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_fee_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_fee_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_wko_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_wko_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_wko_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/vendors",
                        "+chart",
                        "+works",
                        "+yard",
                        "+bay ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMarketExchangeFeesRules);
                Assert.IsNull(panels.LatestIndustryWorkOrderCadenceRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mkt_fee_market", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ind_wko_works", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
