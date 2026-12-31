using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    // The tests of the ports and sites of the solar chart: what a trip needs, and what the cargo brings there.
    public sealed partial class TacSimDoc48EconomyTests
    {
        [Test]
        public void WaveC_ShipDossierHoldCrateBar_DockedTurnaround_AndSolarMapPreflightDrawer()
        {
            PassageFeed.Need("stickney", 50, 5, 356_451);
            var rootGo = new UnityEngine.GameObject("WaveCShipDossierAndMapPreflightTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                var turnaroundCmds = new List<string>();
                hud.InventoryModal.OnTurnaroundCommandsRequested += cmds => turnaroundCmds.AddRange(cmds);
                string openedSystem = null;
                hud.InventoryModal.OnOpenShipSystemRequested += s => openedSystem = s;

                var mapTurnaroundCmds = new List<string>();
                hud.SolarMap.OnTurnaroundCommandsRequested += cmds => mapTurnaroundCmds.AddRange(cmds);

                // Hydrate ship with 2 cargo lots, partial fuel (20/80t), partial stores (2/120d), local fuel/stores asks, and live daily bulletin
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""credits_minor"": 500000,
                    ""credits_text"": ""5000.00cr"",
                    ""listings"": [
                        { ""id"": 501, ""side"": ""ask"", ""good"": ""propellant"", ""good_label"": ""Reaction Mass"", ""available_qty"": 100, ""unit_price_minor"": 1200, ""price_text"": ""12.00cr"", ""vendor_name"": ""Occator Tankage"" },
                        { ""id"": 502, ""side"": ""ask"", ""good"": ""provisions"", ""good_label"": ""Voyage Provisions"", ""available_qty"": 100, ""unit_price_minor"": 1500, ""price_text"": ""15.00cr"", ""vendor_name"": ""Co-op Chandlery"" }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 21,
                        ""age_ic_hours"": 2,
                        ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 31000, ""best_bid_text"": ""310.00cr"", ""best_bid_qty"": 50, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""hull_name"": ""Salt Moth"",
                        ""docked"": true,
                        ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 15000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 7000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 20000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 2, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""qty"": 10, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 10000, ""total_volume_l"": 4000 },
                                { ""good"": ""carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 5, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 5000, ""total_volume_l"": 3000 }
                            ]
                        }
                    }
                }"));

                // 1. Visual Hold Bay Crate Bar shows 2 clickable crates and selects Carbon Ore on click
                hud.InventoryModal.SetOpen(true);
                Assert.AreEqual(2, hud.InventoryModal.HoldCrateSegmentCount);
                StringAssert.Contains("15.0/100t", hud.InventoryModal.HoldCrateBarSnapshot);
                Assert.IsTrue(hud.InventoryModal.ClickHoldCrateSegment(1));
                Assert.AreEqual("carbon_ore", hud.InventoryModal.SelectedGoodId);

                // 2. 1-Click Docked Turnaround computes fuel (+60t to 80t) & stores (+28d to 30d) atomic buys
                StringAssert.Contains("TURNAROUND:", hud.InventoryModal.TurnaroundStatusSnapshot);
                Assert.IsTrue(hud.InventoryModal.TriggerTurnaroundAll());
                Assert.AreEqual(0, turnaroundCmds.Count, "the first press shows the total");
                Assert.IsNotNull(FindButton(rootGo.transform, "CONFIRM (1140.00cr)"));
                Assert.IsTrue(hud.InventoryModal.TriggerTurnaroundAll());
                Assert.AreEqual(2, turnaroundCmds.Count);
                Assert.AreEqual("+market/buy #501=60 go max=72000", turnaroundCmds[0]);
                Assert.AreEqual("+market/buy #502=28 go max=42000", turnaroundCmds[1]);

                // 3. Bulletin-aware destination payout uses live Stickney bulletin bid (310cr/t * 10t = 3100cr; Review B-139: unquoted carbon_ore is not fabricated from static fallback when live bulletins exist)
                Assert.IsTrue(trade.TryEstimateDestinationCargoPayout("stickney", out var payout));
                Assert.AreEqual(310000L, payout.EstimatedGrossMinor);

                // 4. Solar Map 3-icon Preflight Drawer shows shortfall for Stickney route (50t fuel, 5d stores) & inline turnaround buys exact route deficit (+30t fuel, +3d stores)
                hud.SolarMap.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""Ceres Freeport"" },
                        ""bodies"": [
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true },
                            { ""id"": ""mars"", ""label"": ""Mars"", ""r_au"": 1.52 },
                            { ""id"": ""phobos"", ""label"": ""Phobos"", ""parent"": ""mars"", ""r_au"": 1.52 }
                        ],
                        ""routes"": [
                            {
                                ""to"": ""stickney"",
                                ""venue"": ""stickney"",
                                ""body"": ""phobos"",
                                ""loaded"": { ""total_s"": 356451, ""burn_t"": 50, ""crew_days"": 5 }
                            }
                        ]
                    }
                }")));
                hud.SolarMap.SelectBody("phobos", "stickney");
                Assert.IsFalse(hud.SolarMap.PreflightFuelReady);
                Assert.IsFalse(hud.SolarMap.PreflightStoresReady);
                StringAssert.Contains("✗ FUEL 20/50t (+30t)", hud.SolarMap.PreflightDrawerSnapshot);
                StringAssert.Contains("✗ STORES 2/5d (+3d)", hud.SolarMap.PreflightDrawerSnapshot);
                StringAssert.Contains("CARGO ~3100cr", hud.SolarMap.PreflightDrawerSnapshot);
                Assert.IsTrue(hud.SolarMap.HasInlineTurnaroundFix);
                Assert.IsTrue(hud.SolarMap.TriggerInlineTurnaroundFix());
                Assert.AreEqual(0, mapTurnaroundCmds.Count);
                Assert.AreEqual("CONFIRM (405.00cr)", hud.SolarMap.InlineFixButtonLabelSnapshot);
                Assert.IsTrue(hud.SolarMap.TriggerInlineTurnaroundFix());
                Assert.AreEqual(2, mapTurnaroundCmds.Count);
                Assert.AreEqual("+market/buy #501=30 go max=36000", mapTurnaroundCmds[0]);
                Assert.AreEqual("+market/buy #502=3 go max=4500", mapTurnaroundCmds[1]);

                // 5. Ship systems quick link raises OnOpenShipSystemRequested
                var worksQuickBtn = FindButton(rootGo.transform, "WORKS / YARD");
                Assert.IsNotNull(worksQuickBtn);
                worksQuickBtn.onClick.Invoke();
                Assert.AreEqual("industry", openedSystem);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLZ_SolarMapNetCargoProfitBestSellAndOutboundArbitrage()
        {
            var rootGo = new GameObject("WaveLZSolarMapTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                // Seed 10t Metals purchased @ 200cr + 5t mined Carbon Ore, plus local asks and Stickney vs Luna bulletins
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 100000, ""balance_text"": ""1000.00cr"",
                    ""listings"": [
                        { ""id"": 701, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metal Concentrate"", ""available_qty"": 20, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Occator Foundry"", ""funded"": true },
                        { ""id"": 702, ""side"": ""ask"", ""good"": ""volatiles"", ""good_label"": ""Water Ice"", ""available_qty"": 15, ""unit_price_minor"": 12000, ""price_text"": ""120.00cr"", ""vendor_name"": ""Freeport Ice"", ""funded"": true }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 25, ""published_ic_secs"": 2160000, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false },
                                { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Aitken Basin"", ""best_bid_minor"": 23000, ""best_bid_text"": ""230.00cr"", ""best_bid_qty"": 100, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 8000, ""best_bid_text"": ""80.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#701"", ""hull_name"": ""Corridor Lark"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 15000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 8000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 60000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 20, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""qty"": 10, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 10000, ""avg_cost_minor"": 20000, ""total_cost_minor"": 200000, ""cost_source"": ""purchased"" },
                                { ""good"": ""carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 5, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 5000, ""avg_cost_minor"": 0, ""total_cost_minor"": 0, ""cost_source"": ""mined"" }
                            ]
                        }
                    }
                }"));

                var chartFrame = TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""Ceres Freeport"" },
                        ""bodies"": [
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true },
                            { ""id"": ""earth"", ""label"": ""Earth"", ""r_au"": 1.00 },
                            { ""id"": ""luna"", ""label"": ""Luna"", ""parent"": ""earth"", ""r_au"": 1.00 },
                            { ""id"": ""mars"", ""label"": ""Mars"", ""r_au"": 1.52 },
                            { ""id"": ""phobos"", ""label"": ""Phobos"", ""parent"": ""mars"", ""r_au"": 1.52 }
                        ],
                        ""routes"": [
                            { ""to"": ""luna"", ""venue"": ""luna"", ""body"": ""luna"", ""loaded"": { ""total_s"": 500000, ""burn_t"": 55, ""crew_days"": 8 } },
                            { ""to"": ""stickney"", ""venue"": ""stickney"", ""body"": ""phobos"", ""loaded"": { ""total_s"": 356451, ""burn_t"": 50, ""crew_days"": 5 } }
                        ]
                    }
                }"));
                hud.SolarMap.ApplyChartFrame(chartFrame);
                hud.SolarMap.SelectBody("phobos", "stickney");

                // 1. Stickney pays 3000 + 400 = 3400cr for what cost 2000cr, and Luna 2300cr. No port is called the best.
                StringAssert.Contains("[~3400cr +1400cr over cost, before fuel]", hud.SolarMap.SidebarRoutesSummarySnapshot);
                StringAssert.Contains("[~2300cr +300cr over cost, before fuel]", hud.SolarMap.SidebarRoutesSummarySnapshot);
                StringAssert.Contains("Est. ~3400cr", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("+1400cr over cost, before fuel", hud.SolarMap.DossierSnapshot);
                StringAssert.DoesNotContain("BEST SELL", hud.SolarMap.SidebarRoutesSummarySnapshot + hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("CARGO ~3400cr (+1400cr over cost, before fuel)", hud.SolarMap.PreflightDrawerSnapshot);

                // 2. Outbound bulletin arbitrage surfaces Metal Concentrate (+100cr/t, 5t affordable with 1000cr -> est. +500cr)
                Assert.IsTrue(trade.TryFindBestOutboundArbitrageForPort("stickney", out var arb));
                Assert.AreEqual("metals", arb.GoodSlug);
                Assert.AreEqual(10000L, arb.UnitSpreadMinor);
                Assert.AreEqual(5, arb.LoadableQty);
                Assert.AreEqual(50000L, arb.EstTotalProfitMinor);
                Assert.AreEqual("+market/buy #701=5 go max=100000", arb.AtomicBuyCommand);
                StringAssert.Contains("Outbound trade:", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("+100cr/t, est. +500cr for 5t, before fuel", hud.SolarMap.DossierSnapshot);

                // 3. Empty hold falls back to showing top outbound trade margin on preflight hold pill & sidebar route
                trade.CargoLots.Clear();
                trade.ApplyStowageAmbient(new TacSimStowageAmbient { CargoKg = 0, CargoLimitKg = 100000, CargoL = 0, CargoLimitL = 120000, TankKg = 60000, TankLimitKg = 80000, StoresDays = 20, StoresLimitDays = 120 });
                hud.SolarMap.SelectBody("phobos", "stickney");
                StringAssert.Contains("TRADE Metal Concentrate +100cr/t", hud.SolarMap.PreflightDrawerSnapshot);
                StringAssert.Contains("[+100cr/t Metal Concentrate]", hud.SolarMap.SidebarRoutesSummarySnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
