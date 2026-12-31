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
    // The tests of the belts of the solar chart: rows, license, filter and autopilot.
    public sealed partial class TacSimDoc48EconomyTests
    {
        [Test]
        public void WaveMR_SolarMapOrbitalMiningClustersDossierOreEconomicsAndAutopilot()
        {
            var rootGo = new GameObject("WaveMRSolarClustersTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.SolarMap.OnCommandRequested += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 41, ""published_ic_secs"": 3542400, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 6500, ""best_bid_text"": ""65.00cr"", ""best_bid_qty"": 300, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#995"", ""hull_name"": ""Belt Prospector"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                hud.SolarMap.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""Ceres Freeport"" },
                        ""bodies"": [
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true },
                            { ""id"": ""pallas"", ""label"": ""Pallas"", ""r_au"": 2.77 },
                            { ""id"": ""titan"", ""label"": ""Titan"", ""r_au"": 9.5 }
                        ],
                        ""routes"": []
                    }
                }")));

                // 1. Ranks Kirkwood 3:1 Gap first (Open Claims M-TYPE Strategic Ore 820cr/t, 80t free = ~65600cr hold)
                StringAssert.StartsWith("[BELT] Kirkwood 3:1 Gap (Frontier · S / M / C · Strategic Ore 820cr/t · ~65600cr hold)", hud.SolarMap.OrbitalClustersSummarySnapshot);
                StringAssert.Contains("[BELT] Ceres Halo (Core · C / S / C", hud.SolarMap.OrbitalClustersSummarySnapshot);

                // 2. Selecting Kirkwood populates cluster dossier; while docked at berth, Autopilot disables with BELT: UNDOCK FIRST
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                StringAssert.Contains("[ORBITAL CLUSTER] KIRKWOOD 3:1 GAP", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("Strategic Ore", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("820cr/t", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("Full Hold (80t): ~<b>65600cr</b>", hud.SolarMap.DossierSnapshot);
                Assert.IsTrue(hud.SolarMap.IsClusterAutopilotVisible);
                Assert.IsFalse(hud.SolarMap.IsClusterAutopilotInteractable);
                Assert.AreEqual("BELT: UNDOCK FIRST", hud.SolarMap.ClusterAutopilotButtonLabelSnapshot);

                // 3. Undocked in space enables Autopilot and emits +helm/autopilot kirkwood_gap_3_1
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""ship"": {
                        ""hull_id"": ""#995"", ""hull_name"": ""Belt Prospector"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                var space = hud.BindOpenSpaceStage(rootGo);
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                Assert.IsTrue(hud.SolarMap.IsClusterAutopilotInteractable);
                Assert.AreEqual("AUTOPILOT: KIRKWOOD 3:1 GAP", hud.SolarMap.ClusterAutopilotButtonLabelSnapshot);
                Assert.IsTrue(hud.SolarMap.TriggerClusterAutopilotForTests());
                CollectionAssert.Contains(emitted, "+helm/autopilot kirkwood_gap_3_1");

                // 4. Wrecked hull disables Cluster Autopilot
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                Assert.IsFalse(hud.SolarMap.IsClusterAutopilotInteractable);
                Assert.AreEqual("BELT: HULL WRECKED", hud.SolarMap.ClusterAutopilotButtonLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNA_SpaceMiningProspectingLicenseReadinessOnSolarMapAndOrbitalCollar()
        {
            var rootGo = new GameObject("WaveNALicenseTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var mapCmds = new List<string>();
                var overlayCmds = new List<string>();
                hud.SolarMap.OnCommandRequested += cmd => mapCmds.Add(cmd);
                hud.Overlays.OnCommandRequested += cmd => overlayCmds.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 500000, ""credits_text"": ""5000.00cr"",
                    ""ship"": {
                        ""hull_id"": ""#996"", ""hull_name"": ""Belt Skiff"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 40, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                hud.SolarMap.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""Ceres Freeport"" },
                        ""bodies"": [
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true }
                        ],
                        ""routes"": []
                    }
                }")));
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");

                var spaceGo = new GameObject("WaveNASpace");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.Overlays.BindControllers(null, null, space);
                hud.Overlays.SetHelmSeatedVisible(true);
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 50,
                    ""contacts"": [
                        { ""id"": ""ship.996"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""A"", ""kind"": ""rock"", ""label"": ""ROCK A (M-TYPE)"", ""spectral"": ""M-TYPE"", ""x_km"": 0.5, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 100, ""delta_v_mps"": 500,
                    ""mining"": { ""matched_rock"": ""A"", ""active_drones"": 0 }
                }"));
                hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 500.0, 0.1);

                // The license comes from the feed (CL.39), and its price is the server's.
                void Read(string license)
                {
                    if (license != null) CharterFeed.Give(trade, license: license);
                    hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                    hud.Overlays.UpdateOrbitalTargetReadout("A", null, "A", null, null, 500.0, 0.1);
                }
                Read(null);
                Assert.IsFalse(hud.SolarMap.IsClusterLicenseButtonVisible);
                StringAssert.Contains("License: not read yet", hud.SolarMap.DossierSnapshot);
                Assert.IsFalse(hud.Overlays.IsSpaceLicenseButtonVisible);
                StringAssert.Contains("License: not read yet", hud.Overlays.OrbitalCollarSnapshot);

                Read(@"{""status"":""unlicensed"",""authorized"":false,""remaining_ic_secs"":null}");
                string pays = $"pays {trade.Charter.License.Data.Str("fee_text")} for 7 days (168 game days) of the prospecting license";
                Assert.AreEqual("BUY LICENSE", hud.SolarMap.ClusterLicenseButtonLabelSnapshot);
                Assert.IsFalse(hud.SolarMap.TriggerClusterLicenseForTests());
                Assert.IsTrue(hud.SolarMap.IsClusterLicenseArmed);
                Assert.AreEqual("CONFIRM BUY LICENSE", hud.SolarMap.ClusterLicenseButtonLabelSnapshot);
                Read(null);
                StringAssert.Contains($"Press again to send: {pays}", hud.SolarMap.ClusterLicenseStatusSnapshot);
                Assert.IsEmpty(mapCmds);
                Assert.IsTrue(hud.SolarMap.TriggerClusterLicenseForTests());
                CollectionAssert.AreEqual(new[] { "+license/buy go" }, mapCmds);
                Assert.IsFalse(hud.SolarMap.TriggerClusterLicenseForTests(), "it goes out once");

                Assert.AreEqual("BUY LICENSE", hud.Overlays.SpaceLicenseButtonLabelSnapshot);
                Assert.IsFalse(hud.Overlays.TriggerSpaceLicenseForTests());
                Assert.IsTrue(hud.Overlays.IsSpaceLicenseArmed);
                StringAssert.Contains($"Press again to send: {pays}", hud.Overlays.OrbitalLicenseStatusSnapshot);
                Assert.IsEmpty(overlayCmds);
                Assert.IsTrue(hud.Overlays.TriggerSpaceLicenseForTests());
                CollectionAssert.AreEqual(new[] { "+license/buy go" }, overlayCmds);

                // A gate that is shut gives its reason.
                Read(@"{""status"":""suspended"",""authorized"":false,""can_buy"":false,""buy_blocked_text"":""The Registry has suspended it.""}");
                Assert.IsTrue(hud.SolarMap.IsClusterLicenseButtonVisible);
                Assert.IsFalse(hud.SolarMap.IsClusterLicenseButtonInteractable);
                Assert.IsFalse(hud.SolarMap.TriggerClusterLicenseForTests());
                StringAssert.Contains("BUY LICENSE: The Registry has suspended it.", hud.SolarMap.ClusterLicenseStatusSnapshot);
                Assert.IsFalse(hud.Overlays.IsSpaceLicenseButtonInteractable);
                Assert.IsFalse(hud.Overlays.TriggerSpaceLicenseForTests());

                // One that is in force needs no button here.
                Read("{}");
                Assert.IsFalse(hud.SolarMap.IsClusterLicenseButtonVisible);
                StringAssert.Contains("License: in force, ", hud.SolarMap.DossierSnapshot);
                Assert.IsFalse(hud.Overlays.IsSpaceLicenseButtonVisible);
                StringAssert.Contains("License: in force, ", hud.Overlays.OrbitalCollarSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNP_SolarMapBeltZoneFilterSyndicateRiskAndBestBeltRecommender()
        {
            var rootGo = new GameObject("WaveNPSolarMapBeltFilterTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                var emitted = new List<string>();
                hud.SolarMap.OnCommandRequested += cmd => emitted.Add(cmd);

                // Undocked in free-flight with 60t free hold (40/100t used) and live Stickney Strategic Ore 820cr/t + Ceres Ice Ore 220cr/t bids
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 45, ""published_ic_secs"": 3888000, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 200, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false }
                            ],
                            ""ice_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 22000, ""best_bid_text"": ""220.00cr"", ""best_bid_qty"": 150, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#42"", ""hull_name"": ""Slack Water"", ""docked"": false, ""port"": """",
                        ""stowage"": { ""cargo_kg"": 40000, ""cargo_limit_kg"": 100000, ""cargo_l"": 48000, ""cargo_limit_l"": 120000 }
                    }
                }"));
                hud.SolarMap.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": """" },
                        ""bodies"": [
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true },
                            { ""id"": ""pallas"", ""label"": ""Pallas"", ""r_au"": 2.77 },
                            { ""id"": ""titan"", ""label"": ""Titan"", ""r_au"": 9.5 }
                        ],
                        ""routes"": []
                    }
                }")));

                // 1. Default All filter shows all 4 clusters, flags Pallas Inclined Belt with [SYNDICATE RISK], and recommends Kirkwood 3:1 Gap (60t free = ~49200cr)
                Assert.AreEqual(4, hud.SolarMap.VisibleClusterCountSnapshot);
                Assert.AreEqual("BELTS: ALL (4)", hud.SolarMap.ClusterZoneButtonLabelSnapshot);
                Assert.AreEqual("kirkwood_gap_3_1", hud.SolarMap.BestBeltClusterIdSnapshot);
                StringAssert.Contains("BEST BELT: Kirkwood 3:1 Gap", hud.SolarMap.BestBeltRecommendationSnapshot);
                StringAssert.Contains("~49200cr / 60t free", hud.SolarMap.BestBeltRecommendationSnapshot);
                StringAssert.Contains("[SYNDICATE RISK]", hud.SolarMap.OrbitalClustersSummarySnapshot);

                hud.BindOpenSpaceStage(rootGo);
                // 2. Cycling to Core filter shows only Ceres Halo (Safe Commons) and Best Belt Autopilot emits +helm/autopilot ceres_halo
                Assert.AreEqual(TacSimSolarSystemMap.OrbitalClusterZoneFilter.Core, hud.SolarMap.CycleClusterZoneFilter());
                Assert.AreEqual(1, hud.SolarMap.VisibleClusterCountSnapshot);
                Assert.AreEqual("BELTS: CORE (1)", hud.SolarMap.ClusterZoneButtonLabelSnapshot);
                Assert.AreEqual("ceres_halo", hud.SolarMap.BestBeltClusterIdSnapshot);
                StringAssert.Contains("[SAFE COMMONS]", hud.SolarMap.BestBeltRecommendationSnapshot);
                Assert.IsTrue(hud.SolarMap.TriggerBestBeltAutopilotForTests());
                Assert.AreEqual("+helm/autopilot ceres_halo", emitted[emitted.Count - 1]);

                // 3. Cycling to Frontier filter shows 3 Frontier clusters and Best Belt Autopilot emits +helm/autopilot kirkwood_gap_3_1
                Assert.AreEqual(TacSimSolarSystemMap.OrbitalClusterZoneFilter.Frontier, hud.SolarMap.CycleClusterZoneFilter());
                Assert.AreEqual(3, hud.SolarMap.VisibleClusterCountSnapshot);
                Assert.AreEqual("BELTS: FRONTIER (3)", hud.SolarMap.ClusterZoneButtonLabelSnapshot);
                Assert.AreEqual("kirkwood_gap_3_1", hud.SolarMap.BestBeltClusterIdSnapshot);
                Assert.IsTrue(hud.SolarMap.TriggerBestBeltAutopilotForTests());
                Assert.AreEqual("+helm/autopilot kirkwood_gap_3_1", emitted[emitted.Count - 1]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
