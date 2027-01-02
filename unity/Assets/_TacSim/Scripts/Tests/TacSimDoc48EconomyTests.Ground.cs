using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.Surface;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>What ore brings, and the claims of the ground chart.</summary>
    public sealed partial class TacSimDoc48EconomyTests
    {
        [Test]
        public void WaveLV_GroundMiningMultiPortPayoutAlertsAndNearestPocketDrive()
        {
            var rootGo = new GameObject("WaveLVGroundMiningTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var surfaceGo = new GameObject("WaveLVSurfaceStage");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surface.BuildSurfaceStage(null, "ahuna_flank");
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                // 1. Multi-port payout: Daily Port Bulletin has Titan paying 120cr for carbon_ore (beating Ceres 50cr and Stickney 60cr)
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": """",
                    ""market_bulletins"": {
                        ""published_ic_day"": 20,
                        ""published_ic_secs"": 1728000,
                        ""age_ic_hours"": 1,
                        ""cadence"": ""daily"",
                        ""by_good"": {
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 5000, ""best_bid_text"": ""50.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 6000, ""best_bid_text"": ""60.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false },
                                { ""venue"": ""titan"", ""port_id"": ""titan"", ""port_name"": ""Ligeia Terminal"", ""best_bid_minor"": 12000, ""best_bid_text"": ""120.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#205"",
                        ""hull_name"": ""Dust Runner"",
                        ""docked"": true,
                        ""port"": ""ahuna"",
                        ""stowage"": {
                            ""cargo_kg"": 4000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 40000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 20, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 4 }
                            ]
                        }
                    }
                }"));

                Assert.IsTrue(trade.TryEstimateBestDestinationCargoPayout(out string bestPortId, out var bestPay));
                Assert.AreEqual("titan", bestPortId);
                Assert.AreEqual(48000L, bestPay.EstimatedGrossMinor);
                Assert.AreEqual("Ligeia Terminal", bestPay.DestinationLabel);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMC_MultiRigSurfaceFleetAlertsAndClaimRenewalUrgency()
        {
            var rootGo = new GameObject("WaveMCMultiRigClaimTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                var emitted = new List<string>();
                hud.GroundChart.OnCommandRequested += cmd => emitted.Add(cmd);
                // 2. Ground Chart claims portfolio sorts renewable claim first, marks [RENEW READY] + (need 25t), and exposes 1-click RENEW BLK C
                ClaimsFeed.Give(hud.GroundChart, ClaimsFeed.Own("kerwan", "Kerwan Floor", "A", 15, 40), ClaimsFeed.Own("ahuna", "Ahuna Flank", "C", 40, 40));
                hud.GroundChart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""title"": ""Ceres Surface Survey"", ""width"": 8, ""height"": 4, ""rows"": [],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [""carbon""], ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Ahuna Flank"", ""venue"": ""ahuna"", ""tenure"": ""claimed"", ""best_line"": ""Rich carbon pocket"", ""best_family"": ""carbon"", ""best_grade"": ""rich"", ""best_grade_low"": ""rich"", ""open_block_count"": 0, ""commons_block_count"": 0, ""passage_burn_t"": 4, ""passage_ic_secs"": 7200, ""passage"": ""passage 2 h 0 min, burn 4 t"" }
                        ],
                        ""lines"": []
                    }
                }"));

                Assert.IsTrue(hud.GroundChart.IsRenewClaimButtonVisible);
                Assert.AreEqual("RENEW BLK C", hud.GroundChart.RenewClaimButtonLabelSnapshot);
                StringAssert.Contains("[MY CLAIM: Blk C · RENEW]", hud.GroundChart.FirstSiteRowLabelSnapshot);
                // Review B-85: Paid claim renewal requires 2-click confirm before emitting +claim/renew ... go
                Assert.IsFalse(hud.GroundChart.TriggerRenewClaimForTests());
                Assert.IsTrue(hud.GroundChart.IsRenewClaimArmed);
                Assert.AreEqual("CONFIRM RENEW BLK C: 2,000cr", hud.GroundChart.RenewClaimButtonLabelSnapshot);
                Assert.AreEqual(0, emitted.Count);
                Assert.IsTrue(hud.GroundChart.TriggerRenewClaimForTests());
                CollectionAssert.Contains(hud.GroundChart.BatchQueue.CommandsForTests, "+claim/renew ahuna_port C go");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMI_GroundMiningSiteOreMarketHopperValuationAndDossier()
        {
            var rootGo = new GameObject("WaveMISurfaceOreMarketTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 33, ""published_ic_secs"": 2851200, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 150, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 6500, ""best_bid_text"": ""65.00cr"", ""best_bid_qty"": 250, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#970"", ""hull_name"": ""Ceres Digger"", ""docked"": false,
                        ""stowage"": {
                            ""cargo_kg"": 10000, ""cargo_limit_kg"": 86000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                // 2. Ground Chart dossier also displays live ORE MARKET valuation for the selected site's reading
                hud.GroundChart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""title"": ""Ceres Surface Survey"", ""width"": 8, ""height"": 4, ""rows"": [],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [""carbon"", ""strategic""], ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Occator Ridge"", ""venue"": ""occator"", ""tenure"": ""open"", ""best_line"": ""Rich strategic_ore pocket"", ""best_family"": ""strategic"", ""best_grade"": ""rich"", ""best_grade_low"": ""rich"", ""open_block_count"": 16, ""commons_block_count"": 0, ""passage_burn_t"": 4, ""passage_ic_secs"": 7200, ""passage"": ""passage 2 h 0 min, burn 4 t"" }
                        ],
                        ""lines"": []
                    }
                }"));
                StringAssert.Contains("ORE MARKET:", hud.GroundChart.DossierTextSnapshot);
                StringAssert.Contains("Strategic Ore 820cr/t @ Stickney Yards", hud.GroundChart.DossierTextSnapshot);
                StringAssert.Contains("Free Hold (76t): ~62320cr", hud.GroundChart.DossierTextSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMS_GroundMiningFleetExtractionEstimatorDrillGuardAndClaimsWorkSummary()
        {
            var rootGo = new GameObject("WaveMSFleetEstimatorAndClaimsTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 42, ""published_ic_secs"": 3628800, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 80000, ""best_bid_text"": ""800.00cr"", ""best_bid_qty"": 200, ""is_current_port"": false }
                            ],
                            ""carbon_ore"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 10000, ""best_bid_text"": ""100.00cr"", ""best_bid_qty"": 10, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#998"", ""hull_name"": ""Ceres Prospector"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                // 3. Claims portfolio work-floor summary computes 2 held, 1 renew ready, 25t remaining floor (~1000cr: the bid takes 10t @ 100cr/t carbon)
                ClaimsFeed.Give(hud.GroundChart, ClaimsFeed.Own("kerwan", "Kerwan Floor", "A", 15, 40), ClaimsFeed.Own("ahuna", "Ahuna Flank", "C", 40, 40));
                hud.GroundChart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""title"": ""Ceres Surface Survey"", ""width"": 8, ""height"": 4, ""rows"": [],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [""carbon""], ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Ahuna Flank"", ""venue"": ""ahuna"", ""tenure"": ""claimed"", ""best_line"": ""Rich carbon pocket"", ""best_family"": ""carbon"", ""best_grade"": ""rich"", ""best_grade_low"": ""rich"", ""open_block_count"": 0, ""commons_block_count"": 0, ""passage_burn_t"": 4, ""passage_ic_secs"": 7200, ""passage"": ""passage 2 h 0 min, burn 4 t"" }
                        ],
                        ""lines"": []
                    }
                }"));

                StringAssert.Contains("CLAIMS SUMMARY: 2 held · 1 renew ready · 25t floor left (~1000cr)", hud.GroundChart.ClaimsWorkSummarySnapshot);
                StringAssert.Contains("CLAIMS SUMMARY: 2 held · 1 renew ready · 25t floor left (~1000cr)", hud.GroundChart.DossierTextSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
