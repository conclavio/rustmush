using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave PS: NPC Hauler Competition Radar + Facility Ownership Upkeep & Mothball Reserve Calculator.
    /// </summary>
    public sealed class TacSimWavePSNpcHaulerAndFacilityUpkeepTests
    {
        private static TacSimTradeAndShipState BuildWavePSTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 120000,
                ""balance_text"": ""1,200.00cr"",
                ""listings"": [
                    { ""id"": 1, ""side"": ""ask"", ""good"": ""volatiles"", ""available_qty"": 100, ""unit_price_minor"": 10000, ""price_text"": ""100.00cr"", ""funded"": true },
                    { ""id"": 2, ""side"": ""ask"", ""good"": ""metals"", ""available_qty"": 100, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""funded"": true }
                ],
                ""market_bulletins"": {
                    ""by_good"": {
                        ""volatiles"": [
                            { ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 10000, ""best_ask_qty"": 100 },
                            { ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 12500, ""best_bid_qty"": 80 }
                        ],
                        ""metals"": [
                            { ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 20000, ""best_ask_qty"": 100 },
                            { ""port_id"": ""luna"", ""port_name"": ""Luna Port"", ""best_bid_minor"": 24000, ""best_bid_qty"": 60 }
                        ]
                    }
                }
            }"));
            return trade.Charted();
        }

        [Test]
        public void BuildNpcHaulerCompetitionAdvisor_DistinguishesVestaContestedLanesFromPlayerNiches()
        {
            var trade = BuildWavePSTradeFixture();
            var radar = TacSimEconomyParsers.BuildNpcHaulerCompetitionAdvisor(trade);

            Assert.AreEqual(2, radar.Rows.Count);
            Assert.AreEqual("npc_front_run_alert", radar.Status);
            Assert.AreEqual(1, radar.NpcContestedCount);
            Assert.AreEqual(1, radar.PlayerUncontestedCount);
            Assert.IsNotNull(radar.TopContestedRow);
            Assert.AreEqual("volatiles", radar.TopContestedRow.GoodSlug);
            Assert.AreEqual(250, radar.TopContestedRow.GrossMarginPermille);
            Assert.AreEqual(100000L, radar.TopContestedRow.LotProfitMinor);
            Assert.IsNotNull(radar.TopUncontestedRow);
            Assert.AreEqual("metals", radar.TopUncontestedRow.GoodSlug);
            Assert.AreEqual(160000L, radar.TopUncontestedRow.LotProfitMinor);
            Assert.AreEqual("+ship/plan luna", radar.TopPlanCommand);
        }

        [Test]
        public void BuildFacilityUpkeepOwnershipAdvisor_MatchesExactRustDailyCostAndSevenDayReserve()
        {
            var trade = BuildWavePSTradeFixture();
            var upkeep = TacSimEconomyParsers.BuildFacilityUpkeepOwnershipAdvisor(trade);

            Assert.AreEqual(5, upkeep.Rows.Count);
            Assert.AreEqual("reserve_funded", upkeep.Status);
            Assert.IsNotNull(upkeep.LowestUpkeepFacility);
            Assert.AreEqual("workshop", upkeep.LowestUpkeepFacility.FacilityId);
            Assert.AreEqual(122877L, upkeep.LowestUpkeepFacility.DailyCostMinor);
            Assert.AreEqual(12287L, upkeep.LowestUpkeepFacility.IdleDailyCostMinor);
            Assert.AreEqual(86009L, upkeep.LowestUpkeepFacility.ReopenReserve7dMinor);
            Assert.AreEqual(3, upkeep.CashCoversReopenCount);
            Assert.AreEqual("@facility/list", upkeep.ListFacilitiesCommand);
            Assert.AreEqual("@wo/list", upkeep.ListWorkOrdersCommand);
            Assert.AreEqual("@account/list", upkeep.ListAccountsCommand);
        }

        [Test]
        public void EconomyPanels_WavePSHaulerRadarAndFacilityUpkeepButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePSRoot");
            try
            {
                var trade = BuildWavePSTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestNpcHaulerCompetition);
                Assert.AreEqual("npc_front_run_alert", panels.LatestNpcHaulerCompetition.Status);
                Assert.IsNotNull(panels.LatestFacilityUpkeepOwnership);
                Assert.AreEqual("reserve_funded", panels.LatestFacilityUpkeepOwnership.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hauler_radar_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hauler_radar_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hauler_radar_plan", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fac_upkeep_list", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fac_upkeep_orders", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fac_upkeep_accounts", string.Empty));

                Assert.Contains("+market", emitted);
                Assert.Contains("+chart", emitted);
                Assert.Contains("+ship/plan luna", emitted);
                Assert.Contains("@facility/list", emitted);
                Assert.Contains("@wo/list", emitted);
                Assert.Contains("@account/list", emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestNpcHaulerCompetition);
                Assert.IsNull(panels.LatestFacilityUpkeepOwnership);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
