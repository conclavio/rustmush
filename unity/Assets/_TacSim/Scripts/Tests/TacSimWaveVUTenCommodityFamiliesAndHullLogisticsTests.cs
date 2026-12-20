using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VU (PR 208): Ten Commodity Families + Hull Logistics &amp; Walkable Interior Bounds.
    /// </summary>
    public sealed class TacSimWaveVUTenCommodityFamiliesAndHullLogisticsTests
    {
        private static TacSimTradeAndShipState BuildWaveVUTradeFixture(string venue = "ceres")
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
        public void TenCommodityFamiliesAdvisor_ReportsRawRefinedOperationalAndNegativePolicyForbid()
        {
            var res = TacSimEconomyParsers.BuildTenCommodityFamiliesRulesAdvisor(BuildWaveVUTradeFixture());
            Assert.AreEqual("ten_commodity_families_rules_ready", res.Status);
            Assert.AreEqual(10, res.FixedCommodityFamiliesCount);
            Assert.AreEqual(4, res.RawFamiliesCount);
            Assert.AreEqual(4, res.RefinedFamiliesCount);
            Assert.AreEqual(2, res.OperationalFamiliesCount);
            Assert.AreEqual(8, res.MaxCodeBytes);
            Assert.AreEqual(4, res.MaxMinorScale);
            Assert.IsTrue(res.NegativePolicyStrictlyForbidden);
            Assert.IsTrue(res.RegisteredCreateOnlyAtBoot);
            Assert.AreEqual(3, res.Rules.Count);
            Assert.AreEqual("+market", res.CheckMarketCommand);
            Assert.AreEqual("+works", res.CheckWorksCommand);
            Assert.AreEqual("+chart/ground", res.CheckGroundChartCommand);
        }

        [Test]
        public void HullLogisticsInteriorBoundsAdvisor_ReportsCompartmentsBerthsRoomsTenderAndTowProfiles()
        {
            var log = TacSimEconomyParsers.BuildHullLogisticsInteriorBoundsRulesAdvisor(BuildWaveVUTradeFixture());
            Assert.AreEqual("hull_logistics_interior_bounds_rules_ready", log.Status);
            Assert.AreEqual(1000000, log.MaxDryMassTonnes);
            Assert.AreEqual(8, log.MaxStowageCompartments);
            Assert.AreEqual(8, log.MaxCompartmentKeys);
            Assert.AreEqual(16, log.MaxBerths);
            Assert.AreEqual(1000, log.MaxOccupantAllowanceKg);
            Assert.AreEqual(299792, log.MaxCoastKms);
            Assert.AreEqual(2, log.MinInteriorRooms);
            Assert.AreEqual(16, log.MaxInteriorRooms);
            Assert.AreEqual(32, log.MaxInteriorExits);
            Assert.AreEqual(32, log.MaxInteriorDetailsPerRoom);
            Assert.AreEqual(10000, log.MaxTenderReachCm);
            Assert.AreEqual(3, log.RecoveryProfilesCount);
            Assert.AreEqual(3, log.Rules.Count);
            Assert.AreEqual("+ship", log.CheckShipCommand);
            Assert.AreEqual("+bay ship", log.CheckBayShipCommand);
            Assert.AreEqual("+tv", log.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVUButtonsAndResetsState()
        {
            var root = new GameObject("WaveVURoot");
            try
            {
                var trade = BuildWaveVUTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTenCommodityFamiliesRules);
                Assert.AreEqual("ten_commodity_families_rules_ready", panels.LatestTenCommodityFamiliesRules.Status);
                Assert.IsNotNull(panels.LatestHullLogisticsInteriorBoundsRules);
                Assert.AreEqual("hull_logistics_interior_bounds_rules_ready", panels.LatestHullLogisticsInteriorBoundsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_res_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_res_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_res_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_log_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_log_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_log_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+works",
                        "+chart/ground",
                        "+ship",
                        "+bay ship",
                        "+tv",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTenCommodityFamiliesRules);
                Assert.IsNull(panels.LatestHullLogisticsInteriorBoundsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
