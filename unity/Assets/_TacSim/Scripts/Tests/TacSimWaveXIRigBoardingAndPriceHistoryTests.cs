using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XI (PR 248): Physical Rig Bay Boarding &amp; Control Release + 24-Week Market Price History.
    /// </summary>
    public sealed class TacSimWaveXIRigBoardingAndPriceHistoryTests
    {
        private static TacSimTradeAndShipState BuildWaveXITradeFixture(string venue = "ceres")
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
        public void RigBayBoardingRulesAdvisor_ExposesBaySlotOneHelmFlightGuardAndSimPlacement()
        {
            var plan = TacSimEconomyParsers.BuildRigBayBoardingRulesAdvisor(BuildWaveXITradeFixture());

            Assert.AreEqual("port_rig_bay_boarding_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.RequiredHelmConsolesCount);
            Assert.IsTrue(plan.RequiresUnitInCarrierVehicleBayUnquarantined);
            Assert.IsTrue(plan.BlocksLeaveWhileFlightOpenAndRequestsControlRelease);
            Assert.IsTrue(plan.SanctionedInteriorPlacementRejectsExitlessMove);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void MarketPriceHistoryRulesAdvisor_Exposes24Weeks1024SeriesAndFactorMemory()
        {
            var plan = TacSimEconomyParsers.BuildMarketPriceHistoryRulesAdvisor(BuildWaveXITradeFixture());

            Assert.AreEqual("market_price_history_series_rules_ready", plan.Status);
            Assert.AreEqual(604800, plan.PeriodIcSeconds);
            Assert.AreEqual(24, plan.HistoryPeriodsWindow);
            Assert.AreEqual(1024, plan.MaxPriceSeries);
            Assert.AreEqual(500, plan.FactorFloorPermille);
            Assert.AreEqual(2000, plan.FactorCeilingPermille);
            Assert.IsTrue(plan.RepostedListingsResumeFromLastFactor);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", plan.CheckVendorsCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXIButtonsAndResetsState()
        {
            var root = new GameObject("WaveXIRoot");
            try
            {
                var trade = BuildWaveXITradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRigBayBoardingRules);
                Assert.AreEqual("port_rig_bay_boarding_rules_ready", panels.LatestRigBayBoardingRules.Status);
                Assert.IsNotNull(panels.LatestMarketPriceHistoryRules);
                Assert.AreEqual("market_price_history_series_rules_ready", panels.LatestMarketPriceHistoryRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_brd_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_brd_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_brd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_hst_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_hst_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_hst_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+tv",
                        "+sortie/plans",
                        "+market",
                        "+market/vendors",
                        "+chart"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRigBayBoardingRules);
                Assert.IsNull(panels.LatestMarketPriceHistoryRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prt_brd_ship", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mkt_hst_market", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
