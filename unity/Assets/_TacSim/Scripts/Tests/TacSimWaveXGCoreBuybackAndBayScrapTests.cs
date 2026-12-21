using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XG (PR 246): Stored Core Fitting-Shop Buy-Back + Bay Hull Scrap Ceiling &amp; Bale Return.
    /// </summary>
    public sealed class TacSimWaveXGCoreBuybackAndBayScrapTests
    {
        private static TacSimTradeAndShipState BuildWaveXGTradeFixture(string venue = "ceres")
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
        public void CoreBuybackSaleRulesAdvisor_Exposes500PermilleCodesUnionAndTitleGuards()
        {
            var plan = TacSimEconomyParsers.BuildCoreBuybackSaleRulesAdvisor(BuildWaveXGTradeFixture());

            Assert.AreEqual("hardware_stored_core_buyback_rules_ready", plan.Status);
            Assert.AreEqual(500, plan.DefaultBuyBackPermille);
            Assert.AreEqual(3, plan.GovernedCoreCatalogCodesCount);
            Assert.AreEqual(2, plan.CoordinatorUnionLegsCount);
            Assert.IsTrue(plan.MarketSellRefusesManagedCore);
            Assert.IsTrue(plan.RefusesFittedDestroyedImpoundedOrOffCounter);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void BayScrapCeilingRulesAdvisor_Exposes750Intact400WornFifthCapAndBoardSettlement()
        {
            var plan = TacSimEconomyParsers.BuildBayScrapCeilingRulesAdvisor(BuildWaveXGTradeFixture());

            Assert.AreEqual("bay_hull_scrap_ceiling_bale_rules_ready", plan.Status);
            Assert.AreEqual(750, plan.UsedIntactPermille);
            Assert.AreEqual(400, plan.UsedWornPermille);
            Assert.AreEqual(5, plan.StructuralCeilingDivisor);
            Assert.IsTrue(plan.WholeTonnesMintToUncappedScrapVaultSubTonneToShop);
            Assert.IsTrue(plan.PaidStrictlyViaEscrowedPrivateDeskBidsOnBoard);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", plan.CheckBayQuoteCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXGButtonsAndResetsState()
        {
            var root = new GameObject("WaveXGRoot");
            try
            {
                var trade = BuildWaveXGTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCoreBuybackSaleRules);
                Assert.AreEqual("hardware_stored_core_buyback_rules_ready", panels.LatestCoreBuybackSaleRules.Status);
                Assert.IsNotNull(panels.LatestBayScrapCeilingRules);
                Assert.AreEqual("bay_hull_scrap_ceiling_bale_rules_ready", panels.LatestBayScrapCeilingRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hrd_sal_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hrd_sal_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hrd_sal_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_scp_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_scp_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_scp_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+core",
                        "+bay ship",
                        "+market",
                        "+bay ship",
                        "+bay/quote ship",
                        "+market"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCoreBuybackSaleRules);
                Assert.IsNull(panels.LatestBayScrapCeilingRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("hrd_sal_core", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("bay_scp_bay", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
