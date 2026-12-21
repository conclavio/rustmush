using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YQ (PR 282): Industry Bay Refit Protocol &amp; Hull Lock Head + Delegated Market Lot Settlement &amp; Paid Legs.
    /// </summary>
    public sealed class TacSimWaveYQIndustryBayRefitAndDelegatedMarketLotTests
    {
        private static TacSimTradeAndShipState BuildWaveYQTradeFixture(string venue = "ceres")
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
        public void BuildIndustryBayRefitProviderRulesAdvisor_ExposesBayRefitAndHullLockRules()
        {
            var plan = TacSimEconomyParsers.BuildIndustryBayRefitProviderRulesAdvisor(null);
            Assert.AreEqual("industry_bay_refit_provider_rules_ready", plan.Status);
            Assert.AreEqual(6, plan.ActionsCount);
            Assert.AreEqual(4, plan.KernelPinnedPaidActionsCount);
            Assert.AreEqual(3600, plan.CadenceSecs);
            Assert.AreEqual(167, plan.MaxWorkUnits);
            Assert.AreEqual(300, plan.OfferSeconds);
            Assert.AreEqual(64, plan.MaxBaysPerPolicy);
            Assert.AreEqual("bay.refit", plan.ClockPolicy);
            Assert.IsTrue(plan.HullLockHeadBlocksLaunchAndSecondBay);
            Assert.IsTrue(plan.CancelReleasesAllFourHoldsCleanly);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", plan.CheckBayQuoteCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
        }

        [Test]
        public void BuildMarketDelegatedLotSettlementRulesAdvisor_ExposesFiveLotOpsAndReplayGuards()
        {
            var plan = TacSimEconomyParsers.BuildMarketDelegatedLotSettlementRulesAdvisor(null);
            Assert.AreEqual("market_delegated_lot_settlement_rules_ready", plan.Status);
            Assert.AreEqual(5, plan.LotOpsCount);
            Assert.AreEqual(3, plan.PaidLotOpsCount);
            Assert.AreEqual(2, plan.CustodianLotOpsCount);
            Assert.AreEqual(64, plan.MaxLotEndpointChoices);
            Assert.AreEqual(1000000000, plan.MaxLotQuantity);
            Assert.AreEqual(100, plan.MaxGrade);
            Assert.IsTrue(plan.StrictZeroMintMatterConservation);
            Assert.IsTrue(plan.PaidLegsBoundToContractWithDurableReceipts);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", plan.CheckVendorsCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveYQCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveYQPanelsTest");
            try
            {
                var trade = BuildWaveYQTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestIndustryBayRefitProviderRules);
                Assert.AreEqual("industry_bay_refit_provider_rules_ready", panels.LatestIndustryBayRefitProviderRules.Status);
                Assert.IsNotNull(panels.LatestMarketDelegatedLotSettlementRules);
                Assert.AreEqual("market_delegated_lot_settlement_rules_ready", panels.LatestMarketDelegatedLotSettlementRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_bay_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_bay_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_bay_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_lot_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_lot_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_lot_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+bay/quote ship",
                        "+works",
                        "+market",
                        "+market/vendors",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestIndustryBayRefitProviderRules);
                Assert.IsNull(panels.LatestMarketDelegatedLotSettlementRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ind_bay_bay", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mkt_lot_market", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
