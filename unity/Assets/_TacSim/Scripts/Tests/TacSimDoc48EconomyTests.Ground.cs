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
    /// <summary>The older screen of a rig on the ground.</summary>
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

                // 2. Activate excursion with site.map containing rig at (128,128), lean pocket at (128,129), and rich pocket at (130,130)
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 16,
                    ""height"": 16,
                    ""rows"": [
                        ""................"",""................"",""................"",""................"",
                        ""................"",""................"",""................"",""................"",
                        ""................"",""................"",""................"",""................"",
                        ""................"",""................"",""................"",""................""
                    ],
                    ""site"": {
                        ""site"": ""Ahuna Flank"",
                        ""family"": ""carbon"",
                        ""grid"": { ""x0"": 120, ""y0"": 120, ""span"": 1 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""1"", ""cell"": [128, 128], ""charge_pct"": 20, ""hopper_kg"": 6000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1: on ground"" }
                        ],
                        ""readings"": [
                            { ""cell"": [128, 129], ""family"": ""carbon"", ""grade"": ""lean"", ""grade_low"": ""lean"", ""text"": ""lean carbon_ore trace"" },
                            { ""cell"": [130, 130], ""family"": ""carbon"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""text"": ""rich carbon_ore vein"" }
                        ],
                        ""hold"": { ""room_t"": 96 }
                    }
                }"));
                surface.ApplyTvStatusFrame(JsonNode.Parse(@"{ ""slot"": 1, ""hopper_kg"": 6000, ""hopper_capacity_kg"": 6000, ""charge_pct"": 20 }"));
                hud.Overlays.RefreshSurfaceHud();

                // Hopper Full + Low Battery alerts surface clearly
                StringAssert.Contains("[HOPPER FULL · LOW BATTERY]", hud.Overlays.SurfaceGaugesTextForTests);
                StringAssert.Contains("[HOPPER FULL — UNLOAD/RECOVER]", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("[LOW BATTERY — RETURN TO PAD]", hud.Overlays.SurfaceReadingsTextForTests);

                // Nearest Rich Pocket ranks rich beacon (130,130) ahead of closer lean beacon (128,129) and dispatches drive
                Assert.IsTrue(hud.Overlays.IsSurfaceDriveNearestVisible);
                StringAssert.Contains("DRIVE RICH POCKET (28m NE)", hud.Overlays.SurfaceDriveNearestLabelForTests);
                int drivenX = -1, drivenY = -1;
                surface.OnTerrainCellDriveClicked += (x, y) => { drivenX = x; drivenY = y; };
                Assert.IsTrue(hud.Overlays.TriggerSurfaceDriveNearestForTests());
                Assert.AreEqual(130, drivenX);
                Assert.AreEqual(130, drivenY);

                // 3. After recovering rig (hopper=0t, charge=100%) -> Surface HUD recommends highest-paying port (Titan / Ligeia Terminal)
                surface.ApplyTvStatusFrame(JsonNode.Parse(@"{ ""slot"": 1, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000, ""charge_pct"": 100 }"));
                hud.Overlays.RefreshSurfaceHud();
                StringAssert.Contains("Est. ~480cr at Ligeia Terminal", hud.Overlays.SurfaceReadingsTextForTests);
                Assert.IsTrue(hud.Overlays.IsSurfaceReturnPortButtonVisible);
                string sentCmd = null;
                hud.Overlays.OnCommandRequested += c => sentCmd = c;
                Assert.IsTrue(hud.Overlays.TriggerSurfaceReturnPortForTests());
                Assert.AreEqual("+ship/plan titan", sentCmd);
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

                // 1. Multi-rig surface excursion: Rig 1 healthy (80%, 2/6t) selected, Rig 2 full + low battery (18%, 6/6t)
                var surfaceGo = new GameObject("WaveMCSurfaceStage");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Ahuna Flank"", ""family"": ""carbon"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 80, ""hopper_kg"": 2000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1"", ""run"": { ""text"": ""Drilling C4 carbon_ore (2/4)"" } },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 18, ""hopper_kg"": 6000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 2"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                // Rig switcher buttons display hopper + FULL/LOW tags, and inactive Rig 2 surfaces an alert + Rig 1 active run
                Assert.AreEqual(1, hud.Overlays.InactiveRigAlertCountForTests);
                StringAssert.Contains("RIG 1 (80% · 2/6t)", hud.Overlays.SurfaceRigButtonLabelsSnapshot);
                StringAssert.Contains("RIG 2 (18% · 6/6t FULL/LOW)", hud.Overlays.SurfaceRigButtonLabelsSnapshot);
                StringAssert.Contains("[RIG 2 ALERT: HOPPER FULL · LOW BATTERY]", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("ACTIVE RUN:", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("Drilling C4 carbon_ore (2/4)", hud.Overlays.SurfaceReadingsTextForTests);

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

                var surfaceGo = new GameObject("WaveMISurfaceStage");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 76 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 90, ""hopper_kg"": 4000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                // 1. Surface HUD displays live Strategic Ore 820cr/t @ Stickney Yards, 4t Hopper (~3280cr), and 76t Free Hold (~62320cr)
                StringAssert.Contains("SITE ORE MARKET: Strategic Ore 820cr/t @ Stickney Yards", hud.Overlays.SurfaceOreMarketSnapshot);
                StringAssert.Contains("Hopper (4t): ~3280cr", hud.Overlays.SurfaceOreMarketSnapshot);
                StringAssert.Contains("Free Hold (76t): ~62320cr", hud.Overlays.SurfaceOreMarketSnapshot);
                StringAssert.Contains("SITE ORE MARKET:", hud.Overlays.SurfaceReadingsTextForTests);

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

                var surfaceGo = new GameObject("WaveMSSurfaceStage");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                // 1. Multi-rig fleet: Rig 1 healthy (80%, 2/6t) addressed, Rig 2 full (18%, 6/6t) -> Fleet Hoppers 8/12t (~6400cr) · ~12 loads to fill 80t hold; Drill enabled
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 80, ""hopper_kg"": 2000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1"" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 18, ""hopper_kg"": 6000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 2"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                StringAssert.Contains("FLEET HOPPERS: 8/12t (~6400cr) · ~12 loads to fill 80t hold", hud.Overlays.SurfaceFleetExtractionSnapshot);
                StringAssert.Contains("Hopper (2t): ~1600cr", hud.Overlays.SurfaceOreMarketSnapshot);

                // B-041: a bid for 1 t pays for no more, in the hopper of one rig and in those of the fleet.
                var full = trade.BulletinByGood["strategic_ore"][0].BidQuantity;
                trade.BulletinByGood["strategic_ore"][0].BidQuantity = 1;
                hud.Overlays.RefreshSurfaceHud();
                StringAssert.Contains("FLEET HOPPERS: 8/12t (~800cr)", hud.Overlays.SurfaceFleetExtractionSnapshot);
                StringAssert.Contains("Hopper (2t): ~800cr", hud.Overlays.SurfaceOreMarketSnapshot);
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [ { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 80, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1"" } ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();
                StringAssert.Contains("Full 6t Hopper: ~800cr", hud.Overlays.SurfaceOreMarketSnapshot);
                trade.BulletinByGood["strategic_ore"][0].BidQuantity = full;
                Assert.IsTrue(hud.Overlays.IsSurfaceDrillInteractable);

                // 2. Switching to Rig 2 (hopper full + low battery) disables CORE / DRILL button
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 2,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 80, ""hopper_kg"": 2000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1"" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 18, ""hopper_kg"": 6000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 2"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();
                Assert.IsFalse(hud.Overlays.IsSurfaceDrillInteractable);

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

        [Test]
        public void WaveMU_GroundMiningAutoFillPlanClearPlanAndStopRunControls()
        {
            var rootGo = new GameObject("WaveMURoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var surfGo = new GameObject("WaveMUSurface");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surface = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                // 1. Healthy rig with sounded pockets (rich B + fair A) -> AUTO-FILL (B,A) enabled -> resolves +tv/1 plan B,A family=strategic go
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""family_word"": ""strategic elements"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 85, ""hopper_kg"": 1000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1"" }
                        ],
                        ""readings"": [
                            { ""target"": ""A"", ""cell"": [3, 3], ""m"": 50, ""dir"": ""NE"", ""family"": ""strategic"", ""grade"": ""fair"", ""grade_low"": ""fair"", ""line"": ""A 50m NE strategic_ore fair pocket"" },
                            { ""target"": ""B"", ""cell"": [4, 4], ""m"": 30, ""dir"": ""E"", ""family"": ""strategic"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""line"": ""B 30m E strategic_ore rich pocket"" }
                        ]
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.IsTrue(hud.Overlays.IsSurfaceAutoPlanVisible);
                Assert.IsTrue(hud.Overlays.IsSurfaceAutoPlanInteractable);
                Assert.AreEqual("AUTO-FILL (B,A)", hud.Overlays.SurfaceAutoPlanLabelSnapshot);
                Assert.IsFalse(hud.Overlays.IsSurfaceStopRunVisible);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceAutoPlanForTests());
                Assert.AreEqual("surface:plan:B,A:strategic", emitted[emitted.Count - 1]);
                Assert.AreEqual("+tv/1 plan B,A family=strategic go", TacSimGameCoordinator.ResolveSurfaceCommand(emitted[emitted.Count - 1], 1));

                // 2. Active run (2/5) + live fill plan (3/9) -> CLEAR PLAN (3/9) & STOP RUN (2/5) both enabled
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            {
                                ""slot"": 1, ""mark"": ""#1"", ""cell"": [4, 4], ""charge_pct"": 70, ""hopper_kg"": 3000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1"",
                                ""run"": { ""addr"": ""B"", ""ore"": ""strategic_ore"", ""k"": 2, ""cycles"": 5, ""due_ic"": 100, ""stop"": false, ""blind"": false, ""text"": ""Drilling B (2/5)"" },
                                ""plan"": { ""no"": 1, ""state"": ""live"", ""step"": 3, ""steps"": 9, ""next"": [""mine"", ""recover""], ""deadline_ic"": 500, ""end"": null, ""text"": ""Plan #1 live (3/9)"" }
                            }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.AreEqual("CLEAR PLAN (3/9)", hud.Overlays.SurfaceAutoPlanLabelSnapshot);
                Assert.IsTrue(hud.Overlays.IsSurfaceAutoPlanInteractable);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceAutoPlanForTests());
                Assert.AreEqual("+tv/1 plan clear", TacSimGameCoordinator.ResolveSurfaceCommand(emitted[emitted.Count - 1], 1));

                Assert.IsTrue(hud.Overlays.IsSurfaceStopRunVisible);
                Assert.IsTrue(hud.Overlays.IsSurfaceStopRunInteractable);
                Assert.AreEqual("STOP RUN (2/5)", hud.Overlays.SurfaceStopRunLabelSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceStopRunForTests());
                Assert.AreEqual("+tv/1 mine stop", TacSimGameCoordinator.ResolveSurfaceCommand(emitted[emitted.Count - 1], 1));
                StringAssert.Contains("PLAN LIVE (3/9)", hud.Overlays.SurfaceAutomationStatusSnapshot);
                StringAssert.Contains("RUN ACTIVE (2/5)", hud.Overlays.SurfaceAutomationStatusSnapshot);

                // 3. Review B-144: Stopping run disables STOP RUN; 15% low battery keeps AUTO-FILL interactable with caution label (server has no 25% floor)
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            {
                                ""slot"": 1, ""mark"": ""#1"", ""cell"": [4, 4], ""charge_pct"": 15, ""hopper_kg"": 3000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1"",
                                ""run"": { ""addr"": ""B"", ""ore"": ""strategic_ore"", ""k"": 2, ""cycles"": 5, ""due_ic"": 100, ""stop"": true, ""blind"": false, ""text"": ""Stopping B (2/5)"" }
                            }
                        ],
                        ""readings"": [
                            { ""target"": ""B"", ""cell"": [4, 4], ""m"": 30, ""dir"": ""E"", ""family"": ""strategic"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""line"": ""B 30m E strategic_ore rich pocket"" }
                        ]
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.IsTrue(hud.Overlays.IsSurfaceStopRunVisible);
                Assert.IsFalse(hud.Overlays.IsSurfaceStopRunInteractable);
                Assert.AreEqual("STOPPING... (2/5)", hud.Overlays.SurfaceStopRunLabelSnapshot);
                Assert.IsTrue(hud.Overlays.IsSurfaceAutoPlanVisible);
                Assert.IsTrue(hud.Overlays.IsSurfaceAutoPlanInteractable);
                Assert.AreEqual("LOW BAT (15%) — PLAN", hud.Overlays.SurfaceAutoPlanLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMW_GroundMiningBayLaunchAndTwoClickSpoilDumpControls()
        {
            var rootGo = new GameObject("WaveMWRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var surfGo = new GameObject("WaveMWSurface");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surface = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                // 1. Rig cradled in Vehicle Bay (cell: null) -> shows LAUNCH RIG 1, disables CORE/DRILL, hides AUTO-FILL & DUMP
                ClaimsFeed.Place(surface, ("#1", "bay"));
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": null, ""charge_pct"": 100, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1 in bay"" }
                        ],
                        ""readings"": [
                            { ""target"": ""A"", ""cell"": [3, 3], ""m"": 30, ""dir"": ""NE"", ""family"": ""strategic"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""line"": ""A 30m NE strategic_ore rich pocket"" }
                        ]
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.AreEqual("IN BAY — LAUNCH RIG 1", hud.Overlays.SurfaceBayStatusSnapshot);
                Assert.IsTrue(hud.Overlays.IsSurfaceLaunchVisible);
                Assert.IsTrue(hud.Overlays.IsSurfaceLaunchInteractable);
                Assert.AreEqual("LAUNCH RIG 1", hud.Overlays.SurfaceLaunchLabelSnapshot);
                Assert.IsFalse(hud.Overlays.IsSurfaceDrillInteractable);
                Assert.IsFalse(hud.Overlays.IsSurfaceAutoPlanVisible);
                Assert.IsFalse(hud.Overlays.IsSurfaceDumpVisible);

                Assert.IsTrue(hud.Overlays.TriggerSurfaceLaunchForTests());
                Assert.AreEqual("surface:launch", emitted[emitted.Count - 1]);
                Assert.AreEqual("+tv/1 launch go", TacSimGameCoordinator.ResolveSurfaceCommand(emitted[emitted.Count - 1], 1));

                // 2. Rig deployed on ground with 4/6t hopper -> hides LAUNCH, enables DRILL, shows 2-click DUMP SPOIL (4t)
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [3, 3], ""charge_pct"": 80, ""hopper_kg"": 4000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1 on ground"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.AreEqual("ON GROUND", hud.Overlays.SurfaceBayStatusSnapshot);
                Assert.IsFalse(hud.Overlays.IsSurfaceLaunchVisible);
                Assert.IsTrue(hud.Overlays.IsSurfaceDrillInteractable);
                Assert.IsTrue(hud.Overlays.IsSurfaceDumpVisible);
                Assert.AreEqual("DUMP SPOIL (4t)", hud.Overlays.SurfaceDumpLabelSnapshot);
                Assert.IsFalse(hud.Overlays.IsSurfaceDumpArmed);

                // First click arms confirmation without emitting
                int countBefore = emitted.Count;
                Assert.IsTrue(hud.Overlays.TriggerSurfaceDumpForTests());
                Assert.AreEqual(countBefore, emitted.Count);
                Assert.IsTrue(hud.Overlays.IsSurfaceDumpArmed);
                Assert.AreEqual("CONFIRM DUMP (4t)", hud.Overlays.SurfaceDumpLabelSnapshot);

                // Second click emits surface:dump -> +tv/1 dump go and disarms
                Assert.IsTrue(hud.Overlays.TriggerSurfaceDumpForTests());
                Assert.AreEqual(countBefore + 1, emitted.Count);
                Assert.AreEqual("surface:dump", emitted[emitted.Count - 1]);
                Assert.AreEqual("+tv/1 dump go", TacSimGameCoordinator.ResolveSurfaceCommand(emitted[emitted.Count - 1], 1));
                Assert.IsFalse(hud.Overlays.IsSurfaceDumpArmed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNC_GroundMiningMultiRigFleetTriagePostureAndPriorityAction()
        {
            var rootGo = new GameObject("WaveNCFleetTriageTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => emitted.Add(cmd);

                var surfGo = new GameObject("WaveNCSurface");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surface = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                // 1. 3-rig fleet: Rig 1 drilling healthy, Rig 2 full hopper (6/6t), Rig 3 low battery (15%), Rig 4 in bay
                // Priority 1: Low Battery Recover beats Full Hopper Unload & Bay Launch
                ClaimsFeed.Place(surface, ("#3", "bay"), ("#4", "bay"));
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 85, ""hopper_kg"": 2000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1 drilling"", ""run"": { ""k"": 1, ""cycles"": 4, ""stop"": false, ""text"": ""Drilling A (1/4)"" } },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 60, ""hopper_kg"": 6000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 2 full"" },
                            { ""slot"": 3, ""mark"": ""#3"", ""cell"": [6, 6], ""charge_pct"": 15, ""hopper_kg"": 1000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 3 low bat"" },
                            { ""slot"": 4, ""mark"": ""#4"", ""cell"": null, ""charge_pct"": 100, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 4 in bay"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                StringAssert.Contains("FLEET (4): 3 ON GROUND · 1 IN BAY · 1 DRILLING · 1 FULL · 1 LOW BAT", hud.Overlays.SurfaceFleetTriageSnapshot);
                Assert.IsTrue(hud.Overlays.IsSurfaceFleetTriageVisible);
                Assert.AreEqual("RECOVER RIG #3 (15%)", hud.Overlays.SurfaceFleetTriageLabelSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceFleetTriageForTests());
                Assert.AreEqual("+tv/3 recover go", emitted[emitted.Count - 1]);

                // 2. Review B-95: Once Rig 3 is recovered (in bay), Priority 2 surfaces Recover Rig #2 (6t)
                // (full rigs on the ground cannot run `+tv/2 unload go` due to `UNLOAD_OUT`).
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 85, ""hopper_kg"": 2000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1 ok"" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 60, ""hopper_kg"": 6000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 2 full"" },
                            { ""slot"": 3, ""mark"": ""#3"", ""cell"": null, ""charge_pct"": 100, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 3 in bay"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.AreEqual("RECOVER RIG #2 (6t)", hud.Overlays.SurfaceFleetTriageLabelSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceFleetTriageForTests());
                Assert.AreEqual("+tv/2 recover go", emitted[emitted.Count - 1]);

                // 2b. Rig in bay with ore in hopper surfaces Unload Rig #3 (4t) -> +tv/3 unload go
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 85, ""hopper_kg"": 2000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1 ok"" },
                            { ""slot"": 3, ""mark"": ""#3"", ""cell"": null, ""charge_pct"": 100, ""hopper_kg"": 4000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 3 bay full"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.AreEqual("UNLOAD RIG #3 (4t)", hud.Overlays.SurfaceFleetTriageLabelSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceFleetTriageForTests());
                Assert.AreEqual("+tv/3 unload go", emitted[emitted.Count - 1]);

                // 3. Once Rig 2 is unloaded, Priority 3 surfaces Launch Rig #3 (BAY)
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 85, ""hopper_kg"": 2000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1 ok"" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 60, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 2 ok"" },
                            { ""slot"": 3, ""mark"": ""#3"", ""cell"": null, ""charge_pct"": 100, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 3 in bay"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                Assert.AreEqual("LAUNCH RIG #3 (BAY)", hud.Overlays.SurfaceFleetTriageLabelSnapshot);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceFleetTriageForTests());
                Assert.AreEqual("+tv/3 launch go", emitted[emitted.Count - 1]);

                // 4. All rigs deployed and healthy -> ALL CLEAR and triage button hidden
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 85, ""hopper_kg"": 2000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1 ok"" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 70, ""hopper_kg"": 1000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 2 ok"" }
                        ],
                        ""readings"": []
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                StringAssert.Contains("ALL CLEAR", hud.Overlays.SurfaceFleetTriageSnapshot);
                Assert.IsFalse(hud.Overlays.IsSurfaceFleetTriageVisible);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveNH_GroundMiningPocketPortfolioYieldFilterAndAutoFill()
        {
            var rootGo = new GameObject("WaveNHPocketPortfolioTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var surface = rootGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                // Deliberately put Trace & Lean first in server order, with Rich pockets C (80m NE) and D (140m E) later
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Occator Basin"", ""family"": ""strategic"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 90, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1"" }
                        ],
                        ""readings"": [
                            { ""target"": ""A"", ""cell"": [1, 1], ""m"": 380, ""dir"": ""SW"", ""family"": ""strategic"", ""grade"": null, ""grade_low"": null, ""line"": ""A 380m SW strategic_ore trace"" },
                            { ""target"": ""B"", ""cell"": [2, 3], ""m"": 190, ""dir"": ""N"", ""family"": ""strategic"", ""grade"": ""lean"", ""grade_low"": ""lean"", ""line"": ""B 190m N strategic_ore lean"" },
                            { ""target"": ""E"", ""cell"": [3, 4], ""m"": 110, ""dir"": ""NW"", ""family"": ""strategic"", ""grade"": ""fair"", ""grade_low"": ""fair"", ""line"": ""E 110m NW strategic_ore fair"" },
                            { ""target"": ""D"", ""cell"": [5, 5], ""m"": 140, ""dir"": ""E"", ""family"": ""strategic"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""line"": ""D 140m E strategic_ore rich"" },
                            { ""target"": ""C"", ""cell"": [4, 4], ""m"": 80, ""dir"": ""NE"", ""family"": ""strategic"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""line"": ""C 80m NE strategic_ore rich"" }
                        ]
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();

                // 1. Portfolio summary shows exact counts by grade and picks nearest Rich pocket C (80m NE)
                Assert.AreEqual(5, surface.ReadingPortfolio.TotalCount);
                Assert.AreEqual(2, surface.ReadingPortfolio.RichCount);
                Assert.AreEqual(1, surface.ReadingPortfolio.FairCount);
                Assert.AreEqual(1, surface.ReadingPortfolio.LeanCount);
                Assert.AreEqual(1, surface.ReadingPortfolio.UnknownCount);
                StringAssert.Contains("POCKETS (5): 2 Rich · 1 Fair · 1 Lean · 1 Unknown · Top: C", hud.Overlays.SurfaceReadingPortfolioSnapshot);
                StringAssert.Contains("POCKETS (5): 2 Rich", hud.Overlays.SurfaceReadingsTextForTests);

                // 2. All mode ranks Auto-Fill Plan Rich > Fair > Lean > Trace (C,D,E,B — dropping Trace A)
                Assert.IsTrue(hud.Overlays.IsSurfaceReadingFilterVisible);
                Assert.AreEqual("ALL POCKETS (5)", hud.Overlays.SurfaceReadingFilterLabelSnapshot);
                Assert.AreEqual("AUTO-FILL (C,D,E,B)", hud.Overlays.SurfaceAutoPlanLabelSnapshot);

                // 3. Cycle filter -> Rich+ (3/5) narrows Auto-Fill Plan to C,D,E
                Assert.IsTrue(hud.Overlays.CycleSurfaceReadingFilterForTests());
                Assert.AreEqual("RICH+ (3/5)", hud.Overlays.SurfaceReadingFilterLabelSnapshot);
                StringAssert.Contains("[FILTER: RICH+ 3/5]", hud.Overlays.SurfaceReadingPortfolioSnapshot);
                Assert.AreEqual("AUTO-FILL (C,D,E)", hud.Overlays.SurfaceAutoPlanLabelSnapshot);

                // 4. Cycle filter -> Rich Only (2/5) narrows Auto-Fill Plan to ONLY rich veins C,D
                Assert.IsTrue(hud.Overlays.CycleSurfaceReadingFilterForTests());
                Assert.AreEqual("RICH (2/5)", hud.Overlays.SurfaceReadingFilterLabelSnapshot);
                StringAssert.Contains("[FILTER: RICH 2/5]", hud.Overlays.SurfaceReadingPortfolioSnapshot);
                Assert.AreEqual("AUTO-FILL (C,D)", hud.Overlays.SurfaceAutoPlanLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ReviewPR3_ServerAuthentic_OfTheRig_B62_B95()
        {
            var rootGo = new GameObject("ReviewPR3RigRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var surface = coord.SurfaceStage;
                var overlays = coord.Hud.Overlays;

                // B-62: Real site_map with BOTH scanned field (`C-NW`, `B-SE-NE`) and pocket (`A1`) readings.
                // Auto-fill must exclude field targets so `+tv/N plan` never fails with PlanRefusal::Usage.
                Assert.IsFalse(TacSim.Surface.SurfaceMiningController.IsValidSurfacePlanAddress("C-NW"));
                Assert.IsFalse(TacSim.Surface.SurfaceMiningController.IsValidSurfacePlanAddress("B-SE-NE"));
                Assert.IsTrue(TacSim.Surface.SurfaceMiningController.IsValidSurfacePlanAddress("A1"));
                Assert.IsTrue(TacSim.Surface.SurfaceMiningController.IsValidSurfacePlanAddress("P"));

                surface.EnterSurfaceMode();
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Kerwan Floor"", ""family"": ""metals"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 90, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1 ok"" }
                        ],
                        ""readings"": [
                            { ""target"": ""C-NW"", ""m"": 120, ""dir"": ""NW"", ""family"": ""metals"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""line"": ""Rich metals scan field"" },
                            { ""target"": ""B-SE-NE"", ""m"": 180, ""dir"": ""SE"", ""family"": ""metals"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""line"": ""Rich metals field"" }
                        ]
                    }
                }"));
                Assert.AreEqual(0, surface.SoundedPocketTargets.Count, "Field-only readings must not populate auto-fill plan targets");

                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Kerwan Floor"", ""family"": ""metals"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 90, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1 ok"" }
                        ],
                        ""readings"": [
                            { ""target"": ""C-NW"", ""m"": 120, ""dir"": ""NW"", ""family"": ""metals"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""line"": ""Rich metals scan field"" },
                            { ""target"": ""A1"", ""m"": 340, ""dir"": ""N"", ""family"": ""metals"", ""grade"": ""fair"", ""grade_low"": ""fair"", ""line"": ""Fair metals pocket"" },
                            { ""target"": ""D4"", ""m"": 210, ""dir"": ""E"", ""family"": ""metals"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""line"": ""Rich metals pocket"" }
                        ]
                    }
                }"));
                CollectionAssert.AreEqual(new[] { "D4", "A1" }, surface.SoundedPocketTargets);

                // B-95: Multi-rig triage skips busy low-battery/full rigs (`RIG_BUSY`)
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Kerwan Floor"", ""family"": ""metals"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 15, ""hopper_kg"": 6000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1 busy"", ""run"": { ""k"": 1, ""cycles"": 3, ""stop"": false, ""text"": ""Drilling"" } },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": [4, 4], ""charge_pct"": 75, ""hopper_kg"": 6000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 2 idle full"" }
                        ],
                        ""readings"": []
                    }
                }"));
                overlays.RefreshSurfaceHud();
                Assert.AreEqual("RECOVER RIG #2 (6t)", overlays.SurfaceFleetTriageLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ReviewPR4_ServerAuthentic_OfTheRig_B142a_B144()
        {
            var rootGo = new GameObject("ReviewPR4RigRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var surface = coord.SurfaceStage;
                var overlays = coord.Hud.Overlays;

                // B-144a + B-144b + B-142a: 15% charge stays drillable, "empty" hopper stays in fleet capacity (2/12t), Away rig is labeled AWAY and skipped by triage
                surface.EnterSurfaceMode();
                ClaimsFeed.Place(surface, ("#2", "away"));
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
                    ""site"": {
                        ""site"": ""Kerwan Floor"", ""family"": ""metals"", ""addressed"": 1,
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 80 },
                        ""rigs"": [
                            { ""slot"": 1, ""mark"": ""#1"", ""cell"": [2, 2], ""charge_pct"": 15, ""hopper_kg"": 2000, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 1: (2, 2), charge 15 %, hopper 2 of 6 t."" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": null, ""charge_pct"": 95, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000, ""line"": ""Rig 2: away, charge 95 %, hopper empty."" }
                        ],
                        ""readings"": [
                            { ""target"": ""A1"", ""m"": 90, ""dir"": ""N"", ""family"": ""metals"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""line"": ""Rich metals pocket"" }
                        ]
                    }
                }"));
                overlays.RefreshSurfaceHud();

                Assert.IsTrue(overlays.IsSurfaceDrillInteractable, "15% battery must not disable Core/Drill (server has no 25% floor)");
                Assert.IsTrue(overlays.IsSurfaceAutoPlanInteractable, "15% battery must not disable Auto-Fill Plan");
                StringAssert.Contains("2/12t", overlays.SurfaceFleetExtractionSnapshot, "Empty hopper rig must remain counted in fleet total");
                StringAssert.Contains("AWAY", overlays.SurfaceRigButtonLabelsSnapshot, "Away rig must be tagged AWAY, not BAY");
                StringAssert.DoesNotContain("BAY", overlays.SurfaceRigButtonLabelsSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
