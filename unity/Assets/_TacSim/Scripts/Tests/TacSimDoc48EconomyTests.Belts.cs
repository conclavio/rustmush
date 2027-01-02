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
        /// <summary>The time that a player needs before the next press, after something has moved.</summary>
        private static void Wait() => Time.unscaledTime += 0.6f;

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
                        ""hull_id"": ""#995"", ""hull_name"": ""Belt Prospector"", ""unit"": ""tacsim.unit.dray_p"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000, ""cargo_l"": 24000, ""cargo_limit_l"": 120000,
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

                // 1. By the distance of the body near them, and not by what they bring.
                var rows = hud.SolarMap.OrbitalClustersSummarySnapshot.Split('\n');
                Assert.AreEqual("Ceres Halo | near Ceres, here | Core | Patrolled Commons | C, S, C | carbon ore | 65 cr at Ceres Freeport", rows[0]);
                Assert.AreEqual("Kirkwood 3:1 Gap | near Ceres, here | Frontier | Open Claims | S, M, C | strategic ore | 820 cr at Stickney Yards", rows[1]);

                // 2. The card of the picked one has what its ore brings. At a berth its act undocks.
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                StringAssert.Contains("Kirkwood 3:1 Gap", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("Strategic ore: 820 cr a tonne at Stickney Yards, which takes 200 t.", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("Your free hold would bring about 65,600 cr\nfor 80 t of strategic ore\n", hud.SolarMap.DossierSnapshot);
                Assert.IsTrue(hud.SolarMap.IsClusterAutopilotVisible && hud.SolarMap.IsClusterAutopilotInteractable);
                Assert.AreEqual("Undock for Kirkwood 3:1 Gap", hud.SolarMap.ClusterAutopilotButtonLabelSnapshot);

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
                Assert.AreEqual("Autopilot to Kirkwood 3:1 Gap", hud.SolarMap.ClusterAutopilotButtonLabelSnapshot);
                Wait();
                Assert.IsFalse(hud.SolarMap.TriggerSelectedClusterAutopilot(), "the first press asks");
                Assert.IsTrue(hud.SolarMap.TriggerSelectedClusterAutopilot());
                CollectionAssert.Contains(emitted, "+helm/autopilot kirkwood_gap_3_1");

                // 4. Wrecked hull disables Cluster Autopilot
                Time.unscaledTime += TacSimKitDesk.SentSeconds + 0.1f;
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                Assert.IsFalse(hud.SolarMap.IsClusterAutopilotInteractable);
                Assert.AreEqual("Hull wrecked", hud.SolarMap.ClusterAutopilotButtonLabelSnapshot);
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
                StringAssert.Contains("Prospecting license not read yet", hud.SolarMap.DossierSnapshot);
                Assert.IsFalse(hud.Overlays.IsSpaceLicenseButtonVisible);
                StringAssert.Contains("License: not read yet", hud.Overlays.OrbitalCollarSnapshot);

                Read(@"{""status"":""unlicensed"",""authorized"":false,""remaining_ic_secs"":null}");
                string pays = $"pays {trade.Charter.License.Data.Str("fee_text")} for 7 days (168 game days) of the prospecting license.";
                Assert.AreEqual("Buy license 2,500 cr", hud.SolarMap.ClusterLicenseButtonLabelSnapshot);
                Wait();
                Assert.IsFalse(hud.SolarMap.TriggerClusterLicenseAction());
                Assert.IsTrue(hud.SolarMap.IsClusterLicenseArmed);
                Assert.AreEqual("Confirm 2,500 cr", hud.SolarMap.ClusterLicenseButtonLabelSnapshot);
                Read(null);
                StringAssert.Contains("Press again to send: pays 2,500 cr for 7 days (168 game days) of the prospecting license.", hud.SolarMap.ClusterLicenseStatusSnapshot);
                Assert.IsEmpty(mapCmds);
                Assert.IsTrue(hud.SolarMap.TriggerClusterLicenseAction());
                CollectionAssert.AreEqual(new[] { "+license/buy go" }, mapCmds);
                Assert.IsFalse(hud.SolarMap.TriggerClusterLicenseAction(), "it goes out once");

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
                Assert.IsFalse(hud.SolarMap.TriggerClusterLicenseAction());
                StringAssert.Contains("The Registry has suspended it.", hud.SolarMap.ClusterLicenseStatusSnapshot);
                Assert.IsFalse(hud.Overlays.IsSpaceLicenseButtonInteractable);
                Assert.IsFalse(hud.Overlays.TriggerSpaceLicenseForTests());

                // One that is in force can be extended on the chart, and needs no button at the rock.
                Read("{}");
                StringAssert.StartsWith("Extend license", hud.SolarMap.ClusterLicenseButtonLabelSnapshot);
                StringAssert.Contains("Prospecting license in force ", hud.SolarMap.DossierSnapshot);
                Assert.IsFalse(hud.Overlays.IsSpaceLicenseButtonVisible);
                StringAssert.Contains("License: in force, ", hud.Overlays.OrbitalCollarSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNP_SolarMapBeltZoneFilter_AndNoBeltIsNamedAsTheBest()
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
                        ""hull_id"": ""#42"", ""hull_name"": ""Slack Water"", ""unit"": ""tacsim.unit.dray_p"", ""docked"": false, ""port"": """",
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

                Assert.AreEqual(4, hud.SolarMap.VisibleClusterCountSnapshot);
                Assert.AreEqual("All", hud.SolarMap.ClusterZoneButtonLabelSnapshot);
                hud.BindOpenSpaceStage(rootGo);

                // The filter picks no belt, and without a pick there is no act.
                Assert.AreEqual(TacSimSolarSystemMap.OrbitalClusterZoneFilter.Core, hud.SolarMap.CycleClusterZoneFilter());
                Assert.AreEqual(1, hud.SolarMap.VisibleClusterCountSnapshot);
                Assert.AreEqual("Core", hud.SolarMap.ClusterZoneButtonLabelSnapshot);
                Assert.IsFalse(hud.SolarMap.IsClusterAutopilotVisible);
                Assert.IsFalse(hud.SolarMap.TriggerSelectedClusterAutopilot());

                Assert.AreEqual(TacSimSolarSystemMap.OrbitalClusterZoneFilter.Frontier, hud.SolarMap.CycleClusterZoneFilter());
                Assert.AreEqual(3, hud.SolarMap.VisibleClusterCountSnapshot);
                hud.SolarMap.SelectOrbitalCluster("pallas_inclined_belt");
                StringAssert.Contains("The Syndicate holds rocks A and B of this belt.", hud.SolarMap.DossierSnapshot);
                StringAssert.Contains("about 49,200 cr\nfor 60 t of strategic ore\n", hud.SolarMap.DossierSnapshot);
                Wait();
                hud.SolarMap.TriggerSelectedClusterAutopilot();
                CollectionAssert.IsEmpty(emitted);
                Assert.IsTrue(hud.SolarMap.TriggerSelectedClusterAutopilot());
                CollectionAssert.AreEqual(new[] { "+helm/autopilot pallas_inclined_belt" }, emitted);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
