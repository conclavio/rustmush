using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XH (PR 247): Port Facility Asset Sale + Customs Seized Goods 75% Discount Re-Offer.
    /// </summary>
    public sealed class TacSimWaveXHFacilitySaleAndSeizedGoodsTests
    {
        private static TacSimTradeAndShipState BuildWaveXHTradeFixture(string venue = "ceres")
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
        public void PortFacilitySaleRulesAdvisor_ExposesThreeKindsIdleDebtGuardAndPublicYard()
        {
            var plan = TacSimEconomyParsers.BuildPortFacilitySaleRulesAdvisor(BuildWaveXHTradeFixture());

            Assert.AreEqual("port_facility_asset_sale_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.SellableFacilityKindsCount);
            Assert.IsTrue(plan.RequiresIdleEmptyStoresZeroDebtAndOwnPort);
            Assert.IsTrue(plan.SoldYardStaysPublicAndRehomesStoresAndPayee);
            Assert.IsTrue(plan.StateDigestInvalidatesQuotesOnRetermOrDebt);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+yard", plan.CheckYardCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void PortSeizedGoodsRulesAdvisor_Exposes750PermilleMassTransferAndAutoVendor()
        {
            var plan = TacSimEconomyParsers.BuildPortSeizedGoodsRulesAdvisor(BuildWaveXHTradeFixture());

            Assert.AreEqual("port_seized_goods_reoffer_rules_ready", plan.Status);
            Assert.AreEqual(750, plan.SeizedOfferPricePermille);
            Assert.IsTrue(plan.SeizureIsMassConservingTransferNeverSink);
            Assert.IsTrue(plan.FollowsPolityControlFlipToEnforcingPayee);
            Assert.IsTrue(plan.AutoRegistersAuthorityVaultAndVendorOnFirstUse);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", plan.CheckVendorsCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXHButtonsAndResetsState()
        {
            var root = new GameObject("WaveXHRoot");
            try
            {
                var trade = BuildWaveXHTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPortFacilitySaleRules);
                Assert.AreEqual("port_facility_asset_sale_rules_ready", panels.LatestPortFacilitySaleRules.Status);
                Assert.IsNotNull(panels.LatestPortSeizedGoodsRules);
                Assert.AreEqual("port_seized_goods_reoffer_rules_ready", panels.LatestPortSeizedGoodsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_fac_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_fac_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_fac_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_szd_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_szd_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_szd_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+works",
                        "+yard",
                        "+market",
                        "+market",
                        "+market/vendors",
                        "+chart"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPortFacilitySaleRules);
                Assert.IsNull(panels.LatestPortSeizedGoodsRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prt_fac_works", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prt_szd_market", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
