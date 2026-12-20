using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RE: Customs Transit Duty & 75% Seized-Goods Auction Rules + Crew Wage Scale & Synodic Reach Premium Pricing.
    /// </summary>
    public sealed class TacSimWaveRECustomsSeizedAndCrewReachTests
    {
        private static TacSimTradeAndShipState BuildWaveRETradeFixture(string venue = "ceres")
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
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void CustomsTransitAndSeizedAuctionAdvisor_ReportsPinnedDutyAndSeventyFivePercentAuction()
        {
            var cust = TacSimEconomyParsers.BuildCustomsTransitAndSeizedAuctionAdvisor(BuildWaveRETradeFixture());
            Assert.AreEqual("customs_seized_ready", cust.Status);
            Assert.AreEqual(20, cust.RepublicTransitDutyPermille);
            Assert.AreEqual(50, cust.RepublicTransitFloorCr);
            Assert.AreEqual(28, cust.DutyGraceIcDays);
            Assert.AreEqual(750, cust.SeizedResalePermille);
            Assert.AreEqual(3, cust.CustomsRetryAfterTicks);
            Assert.AreEqual(3, cust.CustomsMaxAttempts);
            Assert.AreEqual(16, cust.MaxCustomsRulingHistory);
            Assert.AreEqual(32, cust.MaxPendingCustomsRulings);
            Assert.IsFalse(cust.EmptyHoldPaysDuty);
            Assert.IsFalse(cust.LawfulCargoSeizedForDuty);
            Assert.IsTrue(cust.DutyPinnedAtFiling);
            Assert.AreEqual(4, cust.Rules.Count);
            Assert.AreEqual("+market", cust.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", cust.CheckVendorsCommand);
            Assert.AreEqual("+ship", cust.CheckShipCommand);
        }

        [Test]
        public void CrewWagesAndSynodicReachAdvisor_ReportsWageScaleAndFiftyPercentReachCap()
        {
            var wage = TacSimEconomyParsers.BuildCrewWagesAndSynodicReachAdvisor(BuildWaveRETradeFixture());
            Assert.AreEqual("crew_wage_reach_ready", wage.Status);
            Assert.AreEqual(10, wage.RatingCrPerIcDay);
            Assert.AreEqual(20, wage.OfficerCrPerIcDay);
            Assert.AreEqual(240, wage.RatingCrPerRealDay);
            Assert.AreEqual(480, wage.OfficerCrPerRealDay);
            Assert.AreEqual(28, wage.WageGraceIcDays);
            Assert.AreEqual(300, wage.ReachSlopeKPermille);
            Assert.AreEqual(500, wage.ReachCapPermille);
            Assert.AreEqual(2000, wage.MaxSynodicScanDays);
            Assert.AreEqual(400, wage.MaxSynodicScanSamples);
            Assert.IsTrue(wage.UnpaidWagesBlockNewHires);
            Assert.IsFalse(wage.ReachPremiumMintsCredits);
            Assert.AreEqual(4, wage.Rules.Count);
            Assert.AreEqual("+sortie/crew", wage.CheckCrewCommand);
            Assert.AreEqual("+market", wage.CheckMarketCommand);
            Assert.AreEqual("+chart", wage.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveREButtonsAndResetsState()
        {
            var root = new GameObject("WaveRERoot");
            try
            {
                var trade = BuildWaveRETradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCustomsSeizedAuction);
                Assert.AreEqual("customs_seized_ready", panels.LatestCustomsSeizedAuction.Status);
                Assert.IsNotNull(panels.LatestCrewWagesReach);
                Assert.AreEqual("crew_wage_reach_ready", panels.LatestCrewWagesReach.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("customs_seize_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("customs_seize_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("customs_seize_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crew_reach_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crew_reach_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crew_reach_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/vendors",
                        "+ship",
                        "+sortie/crew",
                        "+market",
                        "+chart"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCustomsSeizedAuction);
                Assert.IsNull(panels.LatestCrewWagesReach);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
