using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TT (PR 155 MILESTONE): Workshop Scrap Ceiling & Buy-Back + Component Strip & Hot-Part Fence.
    /// </summary>
    public sealed class TacSimWaveTTWorkshopScrapBuybackAndStripHotPartTests
    {
        private static TacSimTradeAndShipState BuildWaveTTTradeFixture(string venue = "ceres")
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
        public void WorkshopScrapBuybackAdvisor_ReportsFifthCeilingUsedPermillesFullBaleAndBoardSettlement()
        {
            var scr = TacSimEconomyParsers.BuildWorkshopScrapBuybackRulesAdvisor(BuildWaveTTTradeFixture());
            Assert.AreEqual("workshop_scrap_buyback_rules_ready", scr.Status);
            Assert.AreEqual(750, scr.UsedIntactPermille);
            Assert.AreEqual(400, scr.UsedWornPermille);
            Assert.AreEqual(5, scr.StructuralCeilingDivisor);
            Assert.IsTrue(scr.BaleExemptFromFifthCeiling);
            Assert.IsTrue(scr.WholeTonneBoardBuybackOnly);
            Assert.AreEqual(3, scr.Rules.Count);
            Assert.AreEqual("+bay ship", scr.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", scr.CheckBayQuoteCommand);
            Assert.AreEqual("+market", scr.CheckMarketCommand);
        }

        [Test]
        public void WorkshopStripHotPartAdvisor_ReportsThousandKgGradeFiftyMintFirstSaleBlockAndHotPartFence()
        {
            var str = TacSimEconomyParsers.BuildWorkshopStripHotPartRulesAdvisor(BuildWaveTTTradeFixture());
            Assert.AreEqual("workshop_strip_hot_part_rules_ready", str.Status);
            Assert.AreEqual(1000, str.ScrapKgPerTonne);
            Assert.AreEqual(50, str.ScrapGrade);
            Assert.IsTrue(str.HullMutatesOnlyAfterMintLands);
            Assert.IsTrue(str.BaitAndStripBlockedUnderSale);
            Assert.IsTrue(str.VacatedClaimFlagsPartHotRefusingFit);
            Assert.AreEqual(3, str.Rules.Count);
            Assert.AreEqual("+bay ship", str.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", str.CheckBayQuoteCommand);
            Assert.AreEqual("+salvage", str.CheckSalvageCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTTButtonsAndResetsState()
        {
            var root = new GameObject("WaveTTRoot");
            try
            {
                var trade = BuildWaveTTTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestWorkshopScrapBuybackRules);
                Assert.AreEqual("workshop_scrap_buyback_rules_ready", panels.LatestWorkshopScrapBuybackRules.Status);
                Assert.IsNotNull(panels.LatestWorkshopStripHotPartRules);
                Assert.AreEqual("workshop_strip_hot_part_rules_ready", panels.LatestWorkshopStripHotPartRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("scr_buy_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("scr_buy_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("scr_buy_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("str_hot_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("str_hot_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("str_hot_salvage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+bay/quote ship",
                        "+market",
                        "+bay ship",
                        "+bay/quote ship",
                        "+salvage",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestWorkshopScrapBuybackRules);
                Assert.IsNull(panels.LatestWorkshopStripHotPartRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
