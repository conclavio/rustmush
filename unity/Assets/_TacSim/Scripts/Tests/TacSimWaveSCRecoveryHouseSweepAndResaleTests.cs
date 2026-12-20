using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SC (PR 112): Recovery House Abandoned-Wreck Sweep + Restored-Hull Resale & Anti-Spoof Rules.
    /// </summary>
    public sealed class TacSimWaveSCRecoveryHouseSweepAndResaleTests
    {
        private static TacSimTradeAndShipState BuildWaveSCTradeFixture(string venue = "ceres")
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
        public void RecoveryHouseSweepAdvisor_ReportsFiftySixDayBarConsentAndResaleMargin()
        {
            var sweep = TacSimEconomyParsers.BuildRecoveryHouseSweepRulesAdvisor(BuildWaveSCTradeFixture());
            Assert.AreEqual("house_sweep_rules_ready", sweep.Status);
            Assert.AreEqual(56, sweep.SweepDelayIcDays);
            Assert.AreEqual(28, sweep.ClaimConsentSilenceIcDays);
            Assert.AreEqual(28, sweep.ClaimRefusalCooldownIcDays);
            Assert.AreEqual(200, sweep.ResaleMarginPermille);
            Assert.IsTrue(sweep.OwnerlessWreckTitledBeforeTow);
            Assert.AreEqual(3, sweep.Rules.Count);
            Assert.AreEqual("+salvage", sweep.CheckSalvageCommand);
            Assert.AreEqual("+chart/ground", sweep.CheckGroundChartCommand);
            Assert.AreEqual("+bay ship", sweep.CheckBayCommand);
        }

        [Test]
        public void RecoveryHouseResaleAdvisor_ReportsExpiryWindowNoSelfBuyAndShapeMatching()
        {
            var sale = TacSimEconomyParsers.BuildRecoveryHouseResaleRulesAdvisor(BuildWaveSCTradeFixture());
            Assert.AreEqual("house_resale_rules_ready", sale.Status);
            Assert.AreEqual(3600, sale.SaleWindowSecs);
            Assert.IsTrue(sale.PricedAtDesignReference);
            Assert.IsTrue(sale.HouseOfficersBlockedFromSelfBuy);
            Assert.IsTrue(sale.PendingMatchedByContractShapeNotName);
            Assert.IsTrue(sale.StaysBerthedUntilStowed);
            Assert.AreEqual(3, sale.Rules.Count);
            Assert.AreEqual("+salvage", sale.CheckSalvageCommand);
            Assert.AreEqual("+bay ship", sale.CheckBayCommand);
            Assert.AreEqual("+market", sale.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSCButtonsAndResetsState()
        {
            var root = new GameObject("WaveSCRoot");
            try
            {
                var trade = BuildWaveSCTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRecoveryHouseSweepRules);
                Assert.AreEqual("house_sweep_rules_ready", panels.LatestRecoveryHouseSweepRules.Status);
                Assert.IsNotNull(panels.LatestRecoveryHouseResaleRules);
                Assert.AreEqual("house_resale_rules_ready", panels.LatestRecoveryHouseResaleRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("house_sweep_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("house_sweep_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("house_sweep_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("house_sale_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("house_sale_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("house_sale_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+salvage",
                        "+chart/ground",
                        "+bay ship",
                        "+salvage",
                        "+bay ship",
                        "+market"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRecoveryHouseSweepRules);
                Assert.IsNull(panels.LatestRecoveryHouseResaleRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
