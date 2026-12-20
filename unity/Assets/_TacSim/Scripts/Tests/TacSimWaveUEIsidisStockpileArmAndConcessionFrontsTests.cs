using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UE (PR 166): Isidis Propellant Stockpile Arm + Isidis Concession Front Clocks.
    /// </summary>
    public sealed class TacSimWaveUEIsidisStockpileArmAndConcessionFrontsTests
    {
        private static TacSimTradeAndShipState BuildWaveUETradeFixture(string venue = "ceres")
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
        public void IsidisStockpileArmAdvisor_ReportsThresholdHaulSizeFeesMonthlyCapAndFourteenDayFallback()
        {
            var stk = TacSimEconomyParsers.BuildIsidisStockpileArmRulesAdvisor(BuildWaveUETradeFixture());
            Assert.AreEqual("isidis_stockpile_arm_rules_ready", stk.Status);
            Assert.AreEqual(2905, stk.StockpileThresholdTonnes);
            Assert.AreEqual(30, stk.ArmHaulTonnes);
            Assert.AreEqual(600, stk.ArmHaulFeeCredits);
            Assert.AreEqual(400, stk.ArmEscortFeeCredits);
            Assert.AreEqual(20000, stk.ArmMonthlyCapCredits);
            Assert.AreEqual(14, stk.FallbackIcDays);
            Assert.AreEqual(3, stk.Rules.Count);
            Assert.AreEqual("+market", stk.CheckMarketCommand);
            Assert.AreEqual("+chart", stk.CheckChartCommand);
            Assert.AreEqual("+ship", stk.CheckShipCommand);
        }

        [Test]
        public void IsidisConcessionFrontsAdvisor_ReportsSixSegmentsStartTwoMonthlyVoteTickAndFlaggedSeizure()
        {
            var cnc = TacSimEconomyParsers.BuildIsidisConcessionFrontsRulesAdvisor(BuildWaveUETradeFixture());
            Assert.AreEqual("isidis_concession_fronts_rules_ready", cnc.Status);
            Assert.AreEqual(6, cnc.ConcessionSegments);
            Assert.AreEqual(2, cnc.ConcessionStartsAt);
            Assert.AreEqual(30, cnc.IcMonthDays);
            Assert.AreEqual(60, cnc.AssemblyTickSeconds);
            Assert.IsTrue(cnc.FreeportFlaggedSeizureAdvancesReview);
            Assert.AreEqual(3, cnc.Rules.Count);
            Assert.AreEqual("+chart", cnc.CheckChartCommand);
            Assert.AreEqual("+market", cnc.CheckMarketCommand);
            Assert.AreEqual("+coop", cnc.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUEButtonsAndResetsState()
        {
            var root = new GameObject("WaveUERoot");
            try
            {
                var trade = BuildWaveUETradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestIsidisStockpileArmRules);
                Assert.AreEqual("isidis_stockpile_arm_rules_ready", panels.LatestIsidisStockpileArmRules.Status);
                Assert.IsNotNull(panels.LatestIsidisConcessionFrontsRules);
                Assert.AreEqual("isidis_concession_fronts_rules_ready", panels.LatestIsidisConcessionFrontsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stk_arm_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stk_arm_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stk_arm_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cnc_frt_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cnc_frt_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cnc_frt_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+chart",
                        "+ship",
                        "+chart",
                        "+market",
                        "+coop",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestIsidisStockpileArmRules);
                Assert.IsNull(panels.LatestIsidisConcessionFrontsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
