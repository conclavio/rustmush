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
    /// <summary>The sailing desk: what a trip takes, and what its cargo brings.</summary>
    public sealed partial class TacSimDoc48EconomyTests
    {
        [Test]
        public void Track6_Doc48_EscortHullDbref_DecoupledHaulGood_AndCanonicalPortsDock()
        {
            using var ws = new MushWsClient();
            var rootGo = new GameObject("TestDoc48JobsAndPorts");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.BindWsClient(ws);
                hud.ShowLoginOverlay(false);

                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);

                var emitted = new List<string>();
                hud.OnCommandSubmitted += emitted.Add;

                // 1. The ports on the strip are those that the server clears her for, by their venue words (`48d H-40`).
                var portButtons = FindPath(rootGo.transform, "TacSimCanvas/GameplayHud/TradeAndSailingTerminal/SailingTabBody/SailingPage/SailingOldDeparture/CorridorPortBar/CorridorPortButtons");
                Assert.IsNotNull(portButtons);
                hud.OpenTradeAndSailingModal("SAILING PLAN", openSailingTab: true);
                Assert.AreEqual(-1, hud.SailingPortIndex("aitken"));

                var lunaBtn = FindButton(portButtons, "Aitken Highport");
                Assert.IsNotNull(lunaBtn);
                lunaBtn.onClick.Invoke();
                Assert.AreEqual("luna", tradeState.SelectedDestinationPort);

                // Dynamic 6-DOF Dock button emits `+helm/dock luna` instead of hardcoded `+helm/dock ceres` (`48d H-40`).
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                emitted.Clear();
                var dockBtn = FindButton(rootGo.transform, "6-DOF Dock");
                Assert.IsNotNull(dockBtn);
                dockBtn.onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "+helm/dock luna" }, emitted);

                // 2. Without active `#<dbref>`, `Post Escort` MUST NOT send hardcoded `"ship"` (`48d C-21`).
                hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
                emitted.Clear();
                var postEscortBtn = FindButton(hud.EconomyPanels.JobsTabBody.transform, "Post Escort");
                Assert.IsNotNull(postEscortBtn);
                postEscortBtn.onClick.Invoke();
                postEscortBtn.onClick.Invoke();
                Assert.AreEqual(0, emitted.Count, "Post Escort must never emit `+escort/post ship ...` without a #<dbref>");

                // Hydrate `port.trade` with real `ship.hull_id = "#42"` -> two-click confirm previews then emits `+escort/post #42 ... go` (`48d C-21`, `U-M15`).
                hud.SetActiveHullRef("#42");
                Assert.AreEqual("#42", hud.ActiveHullRef);

                emitted.Clear();
                postEscortBtn.onClick.Invoke(); // Click 1: preview without `go`
                Assert.AreEqual(1, emitted.Count);
                Assert.AreEqual("+escort/post #42 to=luna fee=250", emitted[0]);
                postEscortBtn.onClick.Invoke(); // Click 2: commit with `go`
                Assert.AreEqual(2, emitted.Count);
                Assert.AreEqual("+escort/post #42 to=luna fee=250 go", emitted[1]);

                // 3. `Post Haul` is decoupled from History tab's `SelectedHistoryGood` (`U-M15`).
                hud.SwitchTradeTerminalTab(TradeTerminalTab.History, autoQuery: false);
                var metalsHistoryBtn = FindButton(hud.EconomyPanels.HistoryTabBody.transform, "Metals");
                metalsHistoryBtn.onClick.Invoke();
                Assert.AreEqual("metals", hud.EconomyPanels.SelectedHistoryGood);
                Assert.AreEqual("volatiles", hud.EconomyPanels.SelectedHaulGood, "History selection must not silently mutate Jobs haul good");

                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
                emitted.Clear();
                var postHaulBtn = FindButton(hud.EconomyPanels.JobsTabBody.transform, "Post Haul");
                postHaulBtn.onClick.Invoke();
                postHaulBtn.onClick.Invoke();
                Assert.AreEqual("+haul/post 10 volatiles to=luna fee=250 go", emitted[1]);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMB_SailingPlanBurnAdjustedTripMarginRoundTripReserveAndEmptyHoldTip()
        {
            PassageFeed.Need("stickney", 50, 5, 356_451);
            var rootGo = new GameObject("WaveMBSailingMarginTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                // Seed 10t Metals purchased @ 200cr -> Stickney bid 300cr (+1000cr net)
                // Fuel ask @ 10cr/t (50t = 500cr), Stores ask @ 20cr/d (5d = 100cr) -> Burn 600cr -> Net Trip +400cr!
                // Tank has 60t vs 50t one-way (100t round-trip) -> Round trip short (+40t at destination)
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 100000, ""balance_text"": ""1000.00cr"",
                    ""listings"": [
                        { ""id"": 901, ""side"": ""ask"", ""good"": ""propellant"", ""good_label"": ""Reaction Mass"", ""available_qty"": 200, ""unit_price_minor"": 1000, ""price_text"": ""10.00cr"", ""vendor_name"": ""Occator Tank"", ""funded"": true },
                        { ""id"": 902, ""side"": ""ask"", ""good"": ""provisions"", ""good_label"": ""Crew Provisions"", ""available_qty"": 100, ""unit_price_minor"": 2000, ""price_text"": ""20.00cr"", ""vendor_name"": ""Freeport Stores"", ""funded"": true },
                        { ""id"": 903, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metal Concentrate"", ""available_qty"": 20, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Occator Foundry"", ""funded"": true }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 28, ""published_ic_secs"": 2419200, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#905"", ""hull_name"": ""Margin Swift"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 4000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 60000, ""tank_limit_kg"": 120000,
                            ""stores_days"": 20, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metal Concentrate"", ""qty"": 10, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""total_mass_kg"": 10000, ""avg_cost_minor"": 20000, ""total_cost_minor"": 200000, ""cost_source"": ""purchased"" }
                            ]
                        }
                    }
                }"));

                hud.SolarMap.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""Ceres Freeport"" },
                        ""bodies"": [
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true },
                            { ""id"": ""mars"", ""label"": ""Mars"", ""r_au"": 1.52 },
                            { ""id"": ""phobos"", ""label"": ""Phobos"", ""parent"": ""mars"", ""r_au"": 1.52 }
                        ],
                        ""routes"": [
                            { ""to"": ""stickney"", ""venue"": ""stickney"", ""body"": ""phobos"", ""loaded"": { ""total_s"": 356451, ""burn_t"": 50, ""crew_days"": 5 } }
                        ]
                    }
                }")));

                trade.SelectedDestinationPort = "stickney";
                hud.OpenTradeAndSailingModal("FREEPORT EXCHANGE", openSailingTab: true);

                // 1. The voyage alone: Cargo Net +1000cr, Burn ~600cr -> Net Trip +400cr
                StringAssert.Contains("+1000cr over cost, before fuel", hud.SailingOutputSnapshot);
                StringAssert.Contains("Burn ~600cr (50t fuel + 5d stores)", hud.SailingOutputSnapshot);
                StringAssert.Contains("Net Trip +400cr", hud.SailingOutputSnapshot);

                // 2. An empty hold surfaces EMPTY HOLD TIP for Metal Concentrate
                trade.CargoLots.Clear();
                trade.ApplyStowageAmbient(new TacSimStowageAmbient { CargoKg = 0, CargoLimitKg = 100000, CargoL = 0, CargoLimitL = 120000, TankKg = 100000, TankLimitKg = 120000, StoresDays = 20, StoresLimitDays = 120 });
                hud.RefreshTradeTerminal();
                StringAssert.Contains("[READY TO LEAVE] Fuel 100/50 t", hud.SailingOutputSnapshot);
                StringAssert.Contains("EMPTY HOLD TIP:", hud.SailingOutputSnapshot);
                StringAssert.Contains("Metal Concentrate @ 200cr", hud.SailingOutputSnapshot);
                StringAssert.Contains("+100cr/t, est. +500cr for 5t, before fuel", hud.SailingOutputSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
