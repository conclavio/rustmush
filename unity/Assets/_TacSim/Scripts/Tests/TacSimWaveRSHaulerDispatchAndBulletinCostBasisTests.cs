using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RS (PR 102): Hauling House Dispatch, Fuel Buffer & Interdiction + Daily Market Bulletin, Cost Basis & Jobs Board.
    /// </summary>
    public sealed class TacSimWaveRSHaulerDispatchAndBulletinCostBasisTests
    {
        private static TacSimTradeAndShipState BuildWaveRSTradeFixture(string venue = "ceres")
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
        public void HaulerHouseDispatchAdvisor_ReportsBuffersInterdictionAndPermanentLoss()
        {
            var hauler = TacSimEconomyParsers.BuildHaulerHouseDispatchRulesAdvisor(BuildWaveRSTradeFixture());
            Assert.AreEqual("hauler_house_dispatch_ready", hauler.Status);
            Assert.AreEqual(1250, hauler.FuelMarginPermille);
            Assert.AreEqual(1200, hauler.PurseFundPermille);
            Assert.AreEqual(480, hauler.MaxWaitNoteBytes);
            Assert.IsTrue(hauler.InterdictableUnderWay);
            Assert.IsTrue(hauler.LostHullNeverReSeeded);
            Assert.IsTrue(hauler.CarriesUntakenHouseHauls);
            Assert.AreEqual(3, hauler.Rules.Count);
            Assert.AreEqual("+market", hauler.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", hauler.CheckVendorsCommand);
            Assert.AreEqual("+chart", hauler.CheckChartCommand);
        }

        [Test]
        public void BulletinCostBasisAndJobsAdvisor_ReportsDailyCapWeightedAverageAndSixJobFamilies()
        {
            var bull = TacSimEconomyParsers.BuildBulletinCostBasisAndJobsAdvisor(BuildWaveRSTradeFixture());
            Assert.AreEqual("bulletin_cost_basis_ready", bull.Status);
            Assert.AreEqual(512, bull.MaxBulletinEntries);
            Assert.AreEqual(2048, bull.MaxCostBasisEntries);
            Assert.AreEqual(6, bull.PortJobFeedFamilies);
            Assert.IsTrue(bull.ExcludesPrivateHiddenAndForbidden);
            Assert.IsTrue(bull.CostBasisUsesWeightedAverage);
            Assert.IsTrue(bull.BulletinPublishedOncePerIcDay);
            Assert.AreEqual(3, bull.Rules.Count);
            Assert.AreEqual("+market", bull.CheckMarketCommand);
            Assert.AreEqual("+ship", bull.CheckShipCommand);
            Assert.AreEqual("+passage", bull.CheckPassageCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRSButtonsAndResetsState()
        {
            var root = new GameObject("WaveRSRoot");
            try
            {
                var trade = BuildWaveRSTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHaulerHouseDispatchRules);
                Assert.AreEqual("hauler_house_dispatch_ready", panels.LatestHaulerHouseDispatchRules.Status);
                Assert.IsNotNull(panels.LatestBulletinCostBasisAndJobs);
                Assert.AreEqual("bulletin_cost_basis_ready", panels.LatestBulletinCostBasisAndJobs.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hauler_house_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hauler_house_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hauler_house_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bulletin_cost_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bulletin_cost_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bulletin_cost_passage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/vendors",
                        "+chart",
                        "+market",
                        "+ship",
                        "+passage"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHaulerHouseDispatchRules);
                Assert.IsNull(panels.LatestBulletinCostBasisAndJobs);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
