using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using static TacSim.Tests.TalkPress;

namespace TacSim.Tests
{
    /// <summary>The older screen of a rig on the ground.</summary>
    public sealed partial class TacSimEditModeTests
    {
        [Test]
        public void CombatSpaceSurfaceVfxAndCallouts_TacticalGridRoverSplineArenaLockBeamAndPopups()
        {
            var rootGo = new UnityEngine.GameObject("CombatVfxAndCalloutsTest");
            try
            {
                // 1. SpaceFlightController 3D Homeworld/EVE tactical reference plane, drop-lines & lock tether
                var spaceGo = new UnityEngine.GameObject("SpaceVfxTest");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                Assert.IsTrue(space.IsTacticalGridVisible, "Orbital tactical reference plane must build active");
                Assert.AreEqual(0, space.ActiveDropLineCount);

                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""own"": { ""id"": ""own1"", ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                    ""contacts"": [{ ""id"": ""C1"", ""label"": ""Corsair"", ""x_km"": 18, ""y_km"": -6, ""z_km"": 4, ""iff"": ""hostile"", ""locked"": true }],
                    ""rocks"": [{ ""id"": ""A"", ""x_km"": 5, ""y_km"": 7, ""z_km"": -2 }],
                    ""torpedoes"": [{ ""id"": ""T1"", ""x_km"": 6, ""y_km"": 3, ""z_km"": 5, ""target_x_km"": 0, ""target_y_km"": 0, ""target_z_km"": 0, ""tti_s"": 8 }]
                }"));
                Assert.GreaterOrEqual(space.ActiveDropLineCount, 3, "Perceived orbital contacts, rocks & torpedoes must draw vertical drop-lines to tactical plane");
                Assert.AreEqual(1, space.ActiveTorpedoDropLineCount, "Live torpedoes must also project ecliptic altitude drop-stems");
                Assert.IsTrue(space.HasActiveLockTether, "Locked contact must render 3D trajectory lock tether");

                space.SetTacticalGridVisible(false);
                Assert.IsFalse(space.IsTacticalGridVisible);

                // 2. OrbitalTacticalHigh camera mode configuration
                var camGo = new UnityEngine.GameObject("CamRigTest", typeof(UnityEngine.Camera));
                camGo.transform.SetParent(rootGo.transform, false);
                var rig = camGo.AddComponent<TacSim.Character.TacSimCameraRig>();
                rig.ControlledCamera = camGo.GetComponent<UnityEngine.Camera>();
                rig.SetMode(TacSim.Character.CameraRigMode.OrbitalTacticalHigh);
                Assert.AreEqual(TacSim.Character.CameraRigMode.OrbitalTacticalHigh, rig.Mode);
                Assert.AreEqual(8000f, rig.ControlledCamera.farClipPlane, 1f);

                // 3. SurfaceMiningController 3D rover route spline over live site.map leg
                var surfGo = new UnityEngine.GameObject("SurfaceSplineTest");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surf = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surf.BuildSurfaceStage(null, "occator_rim");
                surf.EnterSurfaceMode();
                surf.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 8,
                    ""height"": 8,
                    ""site"": {
                        ""site"": ""Occator Rim"",
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 1, ""cell_cm"": 1000 },
                        ""rigs"": [{
                            ""slot"": 1,
                            ""cell"": [1, 1],
                            ""leg"": {
                                ""started_ic"": 100,
                                ""waypoints"": [{""x_cm"": 1500, ""y_cm"": 1500, ""at_s"": 0}, {""x_cm"": 6500, ""y_cm"": 6500, ""at_s"": 10}]
                            }
                        }]
                    },
                    ""rows"": [""........"",""........"",""........"",""........"",""........"",""........"",""........"",""........""],
                    ""you"": [1, 1]
                }"));
                Assert.IsTrue(surf.IsRouteSplineVisible, "Active rover drive leg must render terrain-hugging 3D route spline");
                Assert.GreaterOrEqual(surf.RouteSplinePointCount, 2);

                // 4. OocArenaController 3D weapon range ring & target lock laser beam
                var arenaGo = new UnityEngine.GameObject("ArenaVfxTest");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(null, null);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 42, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.line_tank"",
                    ""x_cm"": 12000, ""y_cm"": 12000, ""lock_designator"": ""B1"", ""lock_range_m"": 260, ""lock_percent"": 78,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""contacts"": [{ ""designator"": ""B1"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [18, 18], ""range_m"": 260 }]
                }"));
                arena.SyncArenaTacticalVisuals();
                Assert.IsTrue(arena.IsArenaRangeRingVisible, "Live arena player rig must render 3D tactical range ring");
                Assert.IsTrue(arena.IsArenaLockBeamActive, "Locked arena contact must render 3D target lock laser line");

                // 5. Pooled Floating Combat & Telemetry Callouts lifecycle
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                Assert.IsNotNull(hud.FloatingCallouts);
                hud.FloatingCallouts.ShowCallout("TORPEDO SALVO AWAY", UnityEngine.Color.yellow, durationSec: 1.0f);
                Assert.AreEqual(1, hud.FloatingCallouts.ActivePopupCount);
                Assert.AreEqual("TORPEDO SALVO AWAY", hud.FloatingCallouts.LastShownText);
                hud.FloatingCallouts.StepAnimation(0.5f);
                Assert.AreEqual(1, hud.FloatingCallouts.ActivePopupCount);
                hud.FloatingCallouts.StepAnimation(0.6f);
                Assert.AreEqual(0, hud.FloatingCallouts.ActivePopupCount, "Expired callouts must cleanly deactivate into pool");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void TacticalOverviewAndSurfaceScanner_RangeSortedContactsOreDriveToAndHoverHalo()
        {
            var rootGo = new UnityEngine.GameObject("TacticalOverviewAndSurfaceTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                Assert.IsNotNull(hud.TacticalOverview, "BuildHud must wire [T] Tactical Overview drawer");

                var spaceGo = new UnityEngine.GameObject("SpaceOvTest");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""own"": { ""id"": ""own"", ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                    ""contacts"": [
                        { ""id"": ""FAR"", ""label"": ""Far Freighter"", ""x_km"": 80, ""y_km"": 0, ""z_km"": 0, ""iff"": ""neutral"" },
                        { ""id"": ""NEAR"", ""label"": ""Near Raider"", ""x_km"": 12, ""y_km"": 0, ""z_km"": 0, ""iff"": ""hostile"", ""locked"": true }
                    ],
                    ""rocks"": [{ ""id"": ""A"", ""x_km"": 5, ""y_km"": 0, ""z_km"": 0 }]
                }"));

                var surfGo = new UnityEngine.GameObject("SurfOvTest");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surf = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surf.BuildSurfaceStage(null, "occator_rim");
                surf.EnterSurfaceMode();
                Assert.IsTrue(surf.HasHoverDriveCursor, "Surface stage must create 3D terrain hover drive cursor ring");
                surf.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 8, ""height"": 8,
                    ""site"": {
                        ""site"": ""Occator Rim"",
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 1, ""cell_cm"": 1000 },
                        ""rigs"": [{ ""slot"": 1, ""cell"": [1, 1] }],
                        ""readings"": [
                            { ""cell"": [6, 6], ""family"": null, ""grade"": null, ""grade_low"": null, ""text"": ""Trace silicates"" },
                            { ""cell"": [2, 2], ""family"": ""volatiles"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""text"": ""Rich volatiles vein"" }
                        ]
                    },
                    ""rows"": [""........"",""........"",""........"",""........"",""........"",""........"",""........"",""........""],
                    ""you"": [1, 1]
                }"));
                Assert.AreEqual(2, surf.ActiveBeaconHaloCount, "Scanned ore pockets must spawn 3D beacon pillars with ground yield halo rings");

                var arenaGo = new UnityEngine.GameObject("ArenaOvTest");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(null, null);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 7, ""callsign"": ""R1"", ""party"": ""R"",
                    ""contacts"": [
                        { ""designator"": ""B2"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 22], ""range_m"": 420 },
                        { ""designator"": ""B1"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [14, 14], ""range_m"": 180 }
                    ]
                }"));

                hud.TacticalOverview.BindControllers(space, surf, arena);

                // 1. Hidden in Station walk; visible & range-sorted in Space
                hud.TacticalOverview.SyncOverview(TacSim.Core.TacSimActiveStage.StationWalk, forceImmediate: true);
                Assert.IsFalse(hud.TacticalOverview.IsVisible);

                hud.TacticalOverview.SyncOverview(TacSim.Core.TacSimActiveStage.ShipHelmSeated, forceImmediate: true);
                Assert.IsTrue(hud.TacticalOverview.IsVisible);
                Assert.AreEqual(3, hud.TacticalOverview.VisibleRowCount);
                Assert.AreEqual("A", hud.TacticalOverview.FirstRowId, "Nearest rock (5 km) must sort first in All filter");

                hud.TacticalOverview.SetFilter(TacSim.UI.TacticalOverviewFilter.Primary); // Ships only
                Assert.AreEqual(2, hud.TacticalOverview.VisibleRowCount);
                Assert.AreEqual("NEAR", hud.TacticalOverview.FirstRowId, "Nearest ship (12 km) must sort first in Ships filter");

                string clickedSpaceId = null;
                space.AllowOrders();
                hud.TacticalOverview.OnSpaceRowClicked += (id, _) => clickedSpaceId = id;
                Assert.IsTrue(hud.TacticalOverview.ClickRowByIndex(0));
                Assert.AreEqual("NEAR", clickedSpaceId);

                // 2. Surface stage lists scanned ore readings & dispatches rover drive coordinates
                hud.TacticalOverview.SetFilter(TacSim.UI.TacticalOverviewFilter.All);
                hud.TacticalOverview.SyncOverview(TacSim.Core.TacSimActiveStage.PlanetarySurface, forceImmediate: true);
                Assert.IsTrue(hud.TacticalOverview.IsVisible);
                Assert.AreEqual(2, hud.TacticalOverview.VisibleRowCount);
                StringAssert.Contains("ALL (2)", hud.TacticalOverview.GetFilterTabLabelForTests(0));
                StringAssert.Contains("RICH (1)", hud.TacticalOverview.GetFilterTabLabelForTests(1));
                StringAssert.Contains("STD (1)", hud.TacticalOverview.GetFilterTabLabelForTests(2));
                int driveX = -1, driveY = -1;
                hud.TacticalOverview.OnSurfaceBeaconDriveClicked += (x, y) => { driveX = x; driveY = y; };
                Assert.IsTrue(hud.TacticalOverview.ClickRowByIndex(0));
                Assert.AreEqual(2, driveX);
                Assert.AreEqual(2, driveY);

                // 3. Arena stage sorts nearest hostile first & dispatches lock
                hud.TacticalOverview.SyncOverview(TacSim.Core.TacSimActiveStage.SimulatorArena, forceImmediate: true);
                Assert.AreEqual(2, hud.TacticalOverview.VisibleRowCount);
                Assert.AreEqual("B1", hud.TacticalOverview.FirstRowId, "Nearest arena target (180m) must sort first");
                string lockedArena = null;
                hud.TacticalOverview.OnArenaContactLockClicked += d => lockedArena = d;
                Assert.IsTrue(hud.TacticalOverview.ClickRowByIndex(0));
                Assert.AreEqual("B1", lockedArena);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void QuestTradeExchangeGuidance_AndSurfaceMiningChecklist_HighlightObjectivesEndToEnd()
        {
            var rootGo = new UnityEngine.GameObject("QuestTradeAndSurfaceGuidanceTestRoot");
            try
            {
                var tradeState = new TacSimTradeAndShipState();
                var surfaceGo = new UnityEngine.GameObject("SurfaceQuestStage");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surface.BuildSurfaceStage(null, "occator_rim");

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.BindTradeState(tradeState);
                hud.Overlays.BindControllers(surface, null, null);

                // Populate exchange book with live port.trade schema: provisions (ASK), propellant (ASK), and carbon_ore (BID)
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""balance_text"": ""5,000 cr"",
                    ""listings"": [
                        { ""id"": 101, ""side"": ""ask"", ""good"": ""tacsim:provisions"", ""good_label"": ""Provisions"", ""available_qty"": 30, ""unit_price_minor"": 1200, ""price_text"": ""12.00 cr"", ""funded"": true, ""vendor_name"": ""Co-op Chandlery"" },
                        { ""id"": 102, ""side"": ""ask"", ""good"": ""tacsim:propellant"", ""good_label"": ""Propellant"", ""available_qty"": 40, ""unit_price_minor"": 900, ""price_text"": ""9.00 cr"", ""funded"": true, ""vendor_name"": ""Ceres Exchange"" },
                        { ""id"": 103, ""side"": ""bid"", ""good"": ""tacsim:carbon_ore"", ""good_label"": ""Carbon Ore"", ""available_qty"": 20, ""unit_price_minor"": 4500, ""price_text"": ""45.00 cr"", ""funded"": true, ""vendor_name"": ""Kasei Receiving"" }
                    ]
                }"));

                // 1. Activate Step 5 quest (Buy 10 provisions -> Buy 5 propellant)
                var step2Json = JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""room_id"": ""#20"",
                    ""room_name"": ""Co-op Chandlery"",
                    ""available"": [],
                    ""active"": [
                        {
                            ""key"": ""tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel"",
                            ""title"": ""Stock the Locker and Tanks"",
                            ""category"": ""guided"",
                            ""giver_id"": ""#55"", ""giver_name"": ""Ilse"", ""turn_in_id"": ""#55"", ""turn_in_name"": ""Ilse"",
                            ""next_step"": ""Buy at least 10 provisions at Ceres Co-op Chandlery"",
                            ""checkpoints"": [
                                { ""id"": ""buy_provisions"", ""title"": ""Buy at least 10 provisions at Ceres Co-op Chandlery"", ""instructions"": ""Request quote for 10 provisions."", ""checked"": false, ""live_ready"": false },
                                { ""id"": ""buy_propellant"", ""title"": ""Buy at least 5 tonnes of propellant at Ceres Exchange Hall"", ""instructions"": ""Request quote for 5 propellant."", ""checked"": false, ""live_ready"": false }
                            ]
                        }
                    ],
                    ""completed"": []
                }");
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(step2Json));

                Assert.IsTrue(hud.QuestJournal.TryGetActiveTradeNeed(out var tradeNeed));
                Assert.AreEqual("provisions", tradeNeed.CommoditySlug);
                Assert.AreEqual(10, tradeNeed.TargetQuantity);
                Assert.IsTrue(tradeNeed.WantsBuy);

                hud.OpenTradeAndSailingModal("CO-OP CHANDLERY", openSailingTab: false);
                Assert.IsTrue(hud.IsExchangeQuestBannerVisible, "Exchange must display the active Quest Trade Need banner");
                StringAssert.Contains("buy 10 crew-days of voyage provisions · 0 of 10 crew-days aboard", hud.ExchangeQuestBannerText);
                Assert.AreEqual(1, hud.HighlightedQuestListingCount, "Exactly the matching provisions ASK row must be highlighted as [QUEST]");

                // 1-click SET QUEST QTY aligns selected trade lot to 10
                tradeState.SelectedTradeQuantity = 25;
                tradeState.SelectedSellAll = true;
                Assert.IsTrue(hud.ApplyQuestTradeQuantity());
                Assert.IsFalse(tradeState.SelectedSellAll);
                Assert.AreEqual(10, tradeState.SelectedTradeQuantity);

                // 2. Activate Step 4 quest (Sell 1t carbon_ore) -> highlights matching BID row and sets qty = 1
                var step7Json = JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""room_id"": ""#30"",
                    ""room_name"": ""Service Counter"",
                    ""available"": [],
                    ""active"": [
                        {
                            ""key"": ""tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore"",
                            ""title"": ""Deliver Your Mined Ore to Market"",
                            ""category"": ""guided"",
                            ""giver_id"": ""#60"", ""giver_name"": ""Rosalind"", ""turn_in_id"": ""#70"", ""turn_in_name"": ""Wren"",
                            ""next_step"": ""Sell at least 1 tonne of carbon ore at Stickney Yards"",
                            ""checkpoints"": [
                                { ""id"": ""sell_carbon_ore"", ""title"": ""Sell at least 1 tonne of carbon ore at Stickney Yards"", ""instructions"": ""Run +market/sell for carbon_ore."", ""checked"": false, ""live_ready"": false }
                            ]
                        }
                    ],
                    ""completed"": []
                }");
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(step7Json)); hud.Exchange.Pick(TacSim.UI.TacSimTradeView.Wanted);
                Assert.AreEqual(1, hud.HighlightedQuestListingCount, "Carbon ore BID listing must be highlighted for Step 4");
                Assert.IsTrue(hud.ApplyQuestTradeQuantity());
                Assert.AreEqual(1, tradeState.SelectedTradeQuantity);

                // 3. Activate Step 3 surface mining quest (Scan done, Sound pending, Mine carbon_ore pending)
                var step6Json = JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""room_id"": ""#22"",
                    ""room_name"": ""Occator Rim"",
                    ""available"": [],
                    ""active"": [
                        {
                            ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                            ""title"": ""Scan, Sound, and Mine a Landing Site"",
                            ""category"": ""guided"",
                            ""giver_id"": ""#60"", ""giver_name"": ""Rosalind"", ""turn_in_id"": ""#60"", ""turn_in_name"": ""Rosalind"",
                            ""next_step"": ""Sound a detected mineral pocket on the surface"",
                            ""checkpoints"": [
                                { ""id"": ""scan_landing_site"", ""title"": ""Complete a surface scan at a Ceres landing site"", ""instructions"": ""Run +tv/1 scan go."", ""checked"": true, ""live_ready"": true },
                                { ""id"": ""sound_mineral_pocket"", ""title"": ""Sound a detected mineral pocket on the surface"", ""instructions"": ""Run +tv/1 sound go."", ""checked"": false, ""live_ready"": false },
                                { ""id"": ""mine_carbon_ore"", ""title"": ""Mine at least 1 tonne of carbon ore on the surface"", ""instructions"": ""Mine carbon_ore."", ""checked"": false, ""live_ready"": false }
                            ]
                        }
                    ],
                    ""completed"": []
                }");
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(step6Json));

                // Surface mining quest must NOT show a bogus exchange trade banner
                Assert.IsFalse(hud.IsExchangeQuestBannerVisible);

                // Ground Chart modal displays the guided mining checklist banner and 1-click switches to carbon wash
                Assert.IsTrue(hud.GroundChart.HasQuestMiningBanner, "Ground Chart must show the Quest Mining Banner for Step 3");
                StringAssert.Contains("[✓]", hud.GroundChart.QuestMiningBannerText);
                StringAssert.Contains("carbon_ore", hud.GroundChart.QuestMiningBannerText);
                string requestedFamily = null;
                hud.GroundChart.OnRefreshGroundChartRequested += f => requestedFamily = f;
                Assert.IsTrue(hud.GroundChart.ApplyQuestWashFilter());
                Assert.AreEqual("carbon", hud.GroundChart.ActiveFamily);
                Assert.AreEqual("carbon", requestedFamily);

                // Surface Quarry HUD displays the guided mining checklist when excursion is active
                surface.EnterSurfaceMode();
                hud.Overlays.RefreshSurfaceHud();
                Assert.IsTrue(hud.Overlays.HasSurfaceQuestChecklist, "Surface Quarry HUD must display guided mining checklist");
                StringAssert.Contains("Scan, Sound, and Mine", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("carbon_ore", hud.Overlays.SurfaceReadingsTextForTests);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void QuestSurfaceOreBeacon_AndTacticalBrackets_HighlightMatchingPocketInGold()
        {
            var rootGo = new UnityEngine.GameObject("QuestSurfaceOreBeaconTestRoot");
            try
            {
                var surfGo = new UnityEngine.GameObject("SurfaceQuestOreTest");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surf = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surf.BuildSurfaceStage(null, "occator_rim");
                surf.EnterSurfaceMode();

                surf.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 8,
                    ""height"": 8,
                    ""site"": {
                        ""site"": ""Occator Rim"",
                        ""family"": ""volatiles"",
                        ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 1, ""cell_cm"": 1000 },
                        ""rigs"": [{ ""slot"": 1, ""cell"": [1, 1] }],
                        ""readings"": [
                            { ""cell"": [3, 3], ""family"": ""carbon"", ""grade"": ""rich"", ""grade_low"": ""rich"", ""text"": ""B1: rich carbon_ore pocket"" },
                            { ""cell"": [5, 5], ""family"": null, ""grade"": null, ""grade_low"": null, ""text"": ""C2: trace silicates"" }
                        ]
                    },
                    ""rows"": [""........"",""........"",""........"",""........"",""........"",""........"",""........"",""........""],
                    ""you"": [1, 1]
                }"));

                Assert.AreEqual(2, surf.OreBeacons.Count);
                Assert.AreEqual(2, surf.ActiveBeaconHaloCount);
                Assert.AreEqual(0, surf.QuestMatchedBeaconCount);
                Assert.IsFalse(surf.OreBeacons[0].IsQuestTarget);

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.TacticalBrackets.BindControllers(null, surf, null);
                hud.TacticalBrackets.ScreenProjectionOverrideForTests = _ => new UnityEngine.Vector3(960f, 540f, 15f);

                // Activating surface mining quest target highlights matching carbon_ore pocket in gold
                surf.SetQuestMiningTarget("carbon_ore", "carbon");
                Assert.AreEqual(1, surf.QuestMatchedBeaconCount, "Exactly the matching carbon_ore reading must flag as quest beacon");
                Assert.AreEqual(2, surf.ActiveBeaconHaloCount, "Beacon count must remain invariant");
                Assert.IsTrue(surf.OreBeacons[0].IsQuestTarget);
                Assert.IsFalse(surf.OreBeacons[1].IsQuestTarget);

                hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.PlanetarySurface, null, hideForOverlay: false);
                Assert.AreEqual(1, hud.TacticalBrackets.QuestOreBracketCount);
                bool foundQuestOreTag = false;
                for (int bi = 0; bi < hud.TacticalBrackets.ActiveBracketCount; bi++)
                {
                    if (hud.TacticalBrackets.GetActiveBracketTagSnapshot(bi).Contains("[QUEST] ORE", System.StringComparison.Ordinal))
                    {
                        foundQuestOreTag = true;
                        break;
                    }
                }
                Assert.IsTrue(foundQuestOreTag, "Active surface tactical brackets must include a [QUEST] ORE tag");
                StringAssert.Contains("QUEST: CARBON ORE", hud.TacticalBrackets.SurfaceCompassSnapshot);

                // Clearing quest mining target restores standard ore brackets and compass strip
                surf.SetQuestMiningTarget(string.Empty, string.Empty);
                Assert.AreEqual(0, surf.QuestMatchedBeaconCount);
                hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.PlanetarySurface, null, hideForOverlay: false);
                Assert.AreEqual(0, hud.TacticalBrackets.QuestOreBracketCount);
                StringAssert.DoesNotContain("QUEST:", hud.TacticalBrackets.SurfaceCompassSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void QuestRefitEmptyHoldReadiness_AndSurfaceProspectingPrepRecoveryHints()
        {
            var rootGo = new UnityEngine.GameObject("QuestRefitAndMiningPrepTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();

                var tradeState = new TacSimTradeAndShipState();
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 2000,
                            ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 1000,
                            ""cargo_limit_l"": 120000,
                            ""tank_kg"": 12000,
                            ""tank_limit_kg"": 80000,
                            ""stores_days"": 4,
                            ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:metals"", ""label"": ""Metals"", ""qty"": 2 }]
                        }
                    }
                }"));

                // 1. Step 2 Refit Dray-P active with cargo + provisions in hold -> CLEAR HOLD FIRST
                hud.QuestJournal.ObserveRigStatus(RigOut);
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"",
                        ""title"": ""Refit the Dray for Surface Mining"",
                        ""checkpoints"": [{
                            ""id"": ""refit_dray_p"",
                            ""title"": ""Refit your Dray into a Dray-P prospector"",
                            ""instructions"": ""Run +coop/refit prospector at Registry."",
                            ""checked"": false,
                            ""live_ready"": false
                        }]
                    }]
                }")));
                Assert.IsTrue(hud.QuestJournal.TryGetRefitHoldReadiness(tradeState, out var blocked));
                Assert.IsFalse(blocked.Ready);
                Assert.IsFalse(blocked.CargoEmpty);
                Assert.AreEqual(12, blocked.PropellantTonnes);
                string blockedMarkup = TacSimGameCoordinator.FormatRefitHoldCheckMarkup(blocked);
                StringAssert.Contains("[CLEAR HOLD FIRST]", blockedMarkup);
                StringAssert.Contains("Cargo: 2t [CLEAR]", blockedMarkup);
                StringAssert.Contains("Stores: 4d OK", blockedMarkup);

                // 2. Empty cargo & stores with propellant still in tank -> HOLD CLEAR
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0,
                            ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 0,
                            ""cargo_limit_l"": 120000,
                            ""tank_kg"": 12000,
                            ""tank_limit_kg"": 80000,
                            ""stores_days"": 0,
                            ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                Assert.IsTrue(hud.QuestJournal.TryGetRefitHoldReadiness(tradeState, out var ready));
                Assert.IsTrue(ready.Ready);
                string readyMarkup = TacSimGameCoordinator.FormatRefitHoldCheckMarkup(ready);
                StringAssert.Contains("[HOLD CLEAR]", readyMarkup);
                StringAssert.Contains("Tank: 12t", readyMarkup);

                // 3. Step 3 surface prospecting prep hints (pre-scan) & post-mine rig recovery command
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""checkpoints"": [
                            { ""id"": ""scan_landing_site"", ""title"": ""Surface scan"", ""instructions"": ""Run +tv/1 scan go."", ""checked"": false, ""live_ready"": false },
                            { ""id"": ""sound_mineral_pocket"", ""title"": ""Sound pocket"", ""instructions"": ""Run +tv/1 sound go."", ""checked"": false, ""live_ready"": false },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""instructions"": ""Run +tv/1 mine go."", ""checked"": false, ""live_ready"": false }
                        ]
                    }]
                }")));
                Assert.IsTrue(hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var preScan));
                StringAssert.Contains("+license", preScan.FormatPrepHintLine());
                StringAssert.Contains("+tv/lease", preScan.FormatPrepHintLine());
                StringAssert.Contains("+chart/ground", preScan.FormatPrepHintLine());

                // Once mine is complete, FormatPrepHintLine and TryGetSuggestedCommand point to +tv/1 recover go
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""ready_to_finish"": false,
                        ""can_check_now"": false,
                        ""can_finish_now"": false,
                        ""checkpoints"": [
                            { ""id"": ""scan_landing_site"", ""title"": ""Surface scan"", ""instructions"": ""Run +tv/1 scan go."", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""sound_mineral_pocket"", ""title"": ""Sound pocket"", ""instructions"": ""Run +tv/1 sound go."", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""instructions"": ""Run +tv/1 mine go."", ""checked"": true, ""live_ready"": true }
                        ]
                    }]
                }")));
                Assert.IsTrue(hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var postMine));
                StringAssert.Contains("+tv/1 recover go", postMine.FormatPrepHintLine());
                Assert.IsTrue(hud.QuestJournal.TryGetSuggestedCommand(hud.QuestJournal.GetTrackedActiveQuest(), out string sugLbl, out string sugCmd));
                Assert.AreEqual("Recover Rig", sugLbl);
                Assert.AreEqual("+tv/1 recover go", sugCmd);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void SurfaceRoverHud_HighlightsActiveStep6ActionWashFamilyAndPostMineReturnButton()
        {
            var rootGo = new UnityEngine.GameObject("SurfaceRoverHudStep6TestRoot");
            try
            {
                var surfGo = new UnityEngine.GameObject("SurfaceStage");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surface = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(surface, null, null);
                surface.EnterSurfaceMode();

                string emitted = string.Empty;
                hud.Overlays.OnCommandRequested += c => emitted = c;

                // 1. Scan pending -> SCAN highlighted, Return button hidden
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""checkpoints"": [
                            { ""id"": ""scan_landing_site"", ""title"": ""Surface scan"", ""instructions"": ""+tv/1 scan go"", ""checked"": false, ""live_ready"": false },
                            { ""id"": ""sound_mineral_pocket"", ""title"": ""Sound pocket"", ""instructions"": ""+tv/1 sound go"", ""checked"": false, ""live_ready"": false },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""instructions"": ""+tv/1 mine go"", ""checked"": false, ""live_ready"": false }
                        ]
                    }]
                }")));
                Assert.AreEqual("scan", hud.Overlays.HighlightedSurfaceQuestStepForTests);
                Assert.IsFalse(hud.Overlays.IsSurfaceReturnPortButtonVisible);

                // 2. Scan done, Sound pending -> SOUND highlighted
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""checkpoints"": [
                            { ""id"": ""scan_landing_site"", ""title"": ""Surface scan"", ""instructions"": ""+tv/1 scan go"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""sound_mineral_pocket"", ""title"": ""Sound pocket"", ""instructions"": ""+tv/1 sound go"", ""checked"": false, ""live_ready"": false },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""instructions"": ""+tv/1 mine go"", ""checked"": false, ""live_ready"": false }
                        ]
                    }]
                }")));
                Assert.AreEqual("sound", hud.Overlays.HighlightedSurfaceQuestStepForTests);

                // 3. Scan+Sound done, Mine pending -> MINE highlighted
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""checkpoints"": [
                            { ""id"": ""scan_landing_site"", ""title"": ""Surface scan"", ""instructions"": ""+tv/1 scan go"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""sound_mineral_pocket"", ""title"": ""Sound pocket"", ""instructions"": ""+tv/1 sound go"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""instructions"": ""+tv/1 mine go"", ""checked"": false, ""live_ready"": false }
                        ]
                    }]
                }")));
                Assert.AreEqual("mine", hud.Overlays.HighlightedSurfaceQuestStepForTests);

                // 4. Mine done -> RECOVER highlighted & 1-click RETURN: CERES button visible (+ship/plan ceres)
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""ready_to_finish"": true,
                        ""checkpoints"": [
                            { ""id"": ""scan_landing_site"", ""title"": ""Surface scan"", ""instructions"": ""+tv/1 scan go"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""sound_mineral_pocket"", ""title"": ""Sound pocket"", ""instructions"": ""+tv/1 sound go"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""instructions"": ""+tv/1 mine go"", ""checked"": true, ""live_ready"": true }
                        ]
                    }]
                }")));
                Assert.AreEqual("recover", hud.Overlays.HighlightedSurfaceQuestStepForTests);
                Assert.IsTrue(hud.Overlays.IsSurfaceReturnPortButtonVisible);
                Assert.AreEqual("RETURN: CERES", hud.Overlays.SurfaceReturnPortButtonLabel);
                StringAssert.Contains("Ceres Freeport", hud.Overlays.SurfaceReadingsTextForTests);
                Assert.IsTrue(hud.Overlays.TriggerSurfaceReturnPortForTests());
                Assert.AreEqual("+ship/plan ceres", emitted);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Step6VehicleBayAndSurfaceHud_DistinguishRecoverRigFirstVsOreHoldReady()
        {
            // 1. Vehicle Bay banner formatting: 0t hold -> [RECOVER RIG FIRST]; 1t stowed -> [ORE HOLD READY]
            var postMine = new TacSim.UI.QuestSurfaceMiningStatus(
                "Scan, Sound, and Mine a Landing Site",
                "carbon_ore",
                "carbon",
                hasScanStep: true,
                scanDone: true,
                hasSoundStep: true,
                soundDone: true,
                hasMineStep: true,
                mineDone: true,
                nextStepText: "Recover rig and return to Ceres");
            string recoverBanner = TacSimGameCoordinator.FormatVehicleBayQuestBannerMarkup(postMine, holdOreQty: 0, returnPortId: "ceres", returnPortLabel: "Ceres Freeport", guidedStep: 4);
            StringAssert.Contains("#FF7766", recoverBanner);
            StringAssert.Contains("[RECOVER RIG FIRST]", recoverBanner);
            StringAssert.Contains("[Step 4/8]", recoverBanner);
            StringAssert.Contains("#FF9988", recoverBanner);
            StringAssert.Contains("Hold: 0t carbon ore", recoverBanner);
            StringAssert.DoesNotContain("<b>Return:</b>", recoverBanner);

            string readyBanner = TacSimGameCoordinator.FormatVehicleBayQuestBannerMarkup(postMine, holdOreQty: 1, returnPortId: "ceres", returnPortLabel: "Ceres Freeport", guidedStep: 4);
            StringAssert.Contains("#55EE99", readyBanner);
            StringAssert.Contains("[ORE HOLD READY]", readyBanner);
            StringAssert.Contains("#66FFAA", readyBanner);
            StringAssert.Contains("Hold: 1t carbon ore", readyBanner);
            StringAssert.Contains("<b>Return:</b> Ceres Freeport (+ship/plan ceres)", readyBanner);

            // 3. Surface Mining HUD: ore still in rig hopper vs transferred to ship hold
            var rootGo = new UnityEngine.GameObject("Step6SurfaceOreHoldReadyTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var surfGo = new UnityEngine.GameObject("SurfaceStage");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surface = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surface.EnterSurfaceMode();
                hud.Overlays.BindControllers(surface, null, null);
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);

                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""site"": {
                        ""title"": ""Freeport Commons"",
                        ""width"": 12,
                        ""height"": 12,
                        ""family"": ""carbon"",
                        ""grid"": [],
                        ""rigs"": [{ ""slot"": 1, ""x"": 4, ""y"": 4, ""hopper_kg"": 1000, ""hopper_capacity_kg"": 4000, ""battery_pct"": 88, ""on_ground"": true }],
                        ""hold"": { ""unreserved_t"": 90 }
                    }
                }"));
                hud.QuestJournal.ObserveRigStatus(RigOut);
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""checkpoints"": [
                            { ""id"": ""scan_landing_site"", ""title"": ""Scan"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""sound_mineral_pocket"", ""title"": ""Sound"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""checked"": true, ""live_ready"": true }
                        ]
                    }],
                    ""available"": [],
                    ""completed"": []
                }")));

                // Mined ore still in rig hopper (hold 0t, hopper 1t) -> coral #FF7766 [RECOVER RIG FIRST] & recover highlighted, premature RETURN & preflight hidden
                StringAssert.Contains("[RECOVER RIG FIRST]", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("#FF7766", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("Recover: +tv/1 recover go", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.DoesNotContain("<b>Return:</b> Ceres Freeport", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.DoesNotContain("[READY TO LEAVE]", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.DoesNotContain("SHORT]", hud.Overlays.SurfaceReadingsTextForTests);
                Assert.IsFalse(hud.Overlays.IsSurfaceReturnPortButtonVisible);
                Assert.AreEqual("recover", hud.Overlays.HighlightedSurfaceQuestStepForTests);

                // Rig recovered -> hopper 0t, ship hold 1t carbon_ore, depleted stores -> [ORE HOLD READY] + [FUEL AND PROVISIONS SHORT]
                surface.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""site"": {
                        ""title"": ""Freeport Commons"",
                        ""width"": 12,
                        ""height"": 12,
                        ""family"": ""carbon"",
                        ""grid"": [],
                        ""rigs"": [{ ""slot"": 1, ""x"": 4, ""y"": 4, ""hopper_kg"": 0, ""hopper_capacity_kg"": 4000, ""battery_pct"": 88, ""on_ground"": true }],
                        ""hold"": { ""unreserved_t"": 89 }
                    }
                }"));
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""commons"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 1000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 10000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 0, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 1 }]
                        }
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();
                StringAssert.Contains("[ORE HOLD READY]", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("<b>Return:</b> Ceres Freeport", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("[PROVISIONS SHORT]", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.DoesNotContain("Recover: +tv/1 recover go", hud.Overlays.SurfaceReadingsTextForTests);
                Assert.IsTrue(hud.Overlays.IsSurfaceReturnPortButtonVisible);
                Assert.AreEqual("return", hud.Overlays.HighlightedSurfaceQuestStepForTests);

                // Fuel + stores stocked -> flips to [READY TO LEAVE] Fuel 10t | Stores 10d
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""commons"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 1000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 10000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 1 }]
                        }
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();
                StringAssert.Contains("[READY TO LEAVE]", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("Fuel 10/1 t · Provisions 10/1 d", hud.Overlays.SurfaceReadingsTextForTests);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave165_ProspectorPrepAtRosalindCounterAndOneClickSurfaceMiningFlow()
        {
            var rootGo = new UnityEngine.GameObject("Wave165Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var sent = new System.Collections.Generic.List<string>();
                coord.OnCommandDispatched += cmd => sent.Add(cmd);

                // 1. Pure helper checks: Rosalind prep shows for active pre-mine quest OR Dray-P hull
                Assert.IsFalse(TacSimGameCoordinator.ShouldShowRosalindProspectorPrep("Rosalind Qureshi-Mbeki", false, "tacsim.unit.dray"));
                Assert.IsTrue(TacSimGameCoordinator.ShouldShowRosalindProspectorPrep("Rosalind Qureshi-Mbeki", true, "tacsim.unit.dray"));
                Assert.IsTrue(TacSimGameCoordinator.ShouldShowRosalindProspectorPrep("Rosalind Qureshi-Mbeki", false, "tacsim.unit.dray_p"));
                Assert.IsFalse(TacSimGameCoordinator.ShouldShowRosalindProspectorPrep("Margit Søndergaard-Achebe", true, "tacsim.unit.dray_p"));

                // 2. Activate the Surface Mining quest -> Rosalind's NPC modal has the license and +tv/lease go
                coord.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""giver_id"": ""#31"", ""giver_name"": ""Rosalind Qureshi-Mbeki"",
                        ""turn_in_id"": ""#31"", ""turn_in_name"": ""Rosalind Qureshi-Mbeki"",
                        ""checkpoints"": [
                            { ""id"": ""scan_site"", ""title"": ""Scan a landing site"", ""instructions"": ""+tv/1 scan go"", ""checked"": false, ""live_ready"": false },
                            { ""id"": ""sound_pocket"", ""title"": ""Sound a pocket"", ""instructions"": ""+tv/1 sound go"", ""checked"": false, ""live_ready"": false },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine carbon_ore"", ""instructions"": ""+tv/1 mine go"", ""checked"": false, ""live_ready"": false }
                        ]
                    }],
                    ""available"": [], ""completed"": []
                }")));

                var rosGo = new UnityEngine.GameObject("RosalindWave165");
                rosGo.transform.SetParent(rootGo.transform, false);
                var rosWi = rosGo.AddComponent<TacSim.World.WorldInteractable>();
                rosWi.kind = TacSim.World.InteractableKind.NpcActor;
                rosWi.actorId = "#31";
                rosWi.commandOrKey = "Rosalind Qureshi-Mbeki";
                rosWi.promptTitle = "Talk to Rosalind Qureshi-Mbeki";
                var openNpcMethod = typeof(TacSim.Core.TacSimGameCoordinator).GetMethod(
                    "OpenNpcConversationModal",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.IsNotNull(openNpcMethod);
                openNpcMethod.Invoke(coord, new object[] { rosWi });
                // Both can be pressed once they were read (TacSimTalkTests), and nothing asks the server for a price before.
                Assert.IsFalse(PressInTalk(coord.Hud, "Buy a prospecting license"));
                Assert.IsFalse(PressInTalk(coord.Hud, "Lease a surface rig"));
                Assert.IsNotNull(coord.Hud.DetailModalButton("Ground chart"));
                CollectionAssert.IsEmpty(sent);

                // 3. The Exchange Hall has [Q] Buy License & [Q] Lease Rig while the fit-out asks for them
                coord.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_08_preflight"", ""title"": ""Fit Out for the Surface"",
                        ""checkpoints"": [
                            { ""id"": ""get_license"", ""title"": ""Get a prospecting license"", ""objective"": { ""kind"": ""prospecting_license"" } },
                            { ""id"": ""lease_rig"", ""title"": ""Lease a rig into your bay"", ""objective"": { ""kind"": ""rig_aboard"" } }
                        ]
                    }],
                    ""available"": [], ""completed"": []
                }")));
                coord.Hud.ShowLoginOverlay(false);
                var hudSent = new System.Collections.Generic.List<string>();
                coord.Hud.OnCommandSubmitted += c => hudSent.Add(c);
                coord.Hud.RefreshContextualQuickActions("room.c07_exchange", isSeatedAtHelm: false);
                UnityEngine.UI.Button buyLicBtn = null;
                UnityEngine.UI.Button leaseRigBtn = null;
                foreach (var btn in coord.Hud.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                {
                    if (!btn.gameObject.activeInHierarchy) continue;
                    var txt = btn.GetComponentInChildren<UnityEngine.UI.Text>(true)?.text ?? string.Empty;
                    if (txt == "Buy license") buyLicBtn = btn;
                    if (txt == "Lease rig") leaseRigBtn = btn;
                }
                Assert.IsNotNull(buyLicBtn, "Exchange Hall quick bar must surface [Q] Buy License during the fit-out");
                Assert.IsNotNull(leaseRigBtn, "Exchange Hall quick bar must surface [Q] Lease Rig during the fit-out");
                buyLicBtn.onClick.Invoke();
                leaseRigBtn.onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "ui:open_fitout", "ui:open_fitout" }, hudSent, "a number key presses these, so they spend nothing");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave189_MinedOreDestinationPayout_AndSandboxSurfaceRigHudVitalsAndReturnGuard()
        {
            var rootGo = new UnityEngine.GameObject("Wave189SurfaceRigVitalsTestRoot");
            try
            {
                var tradeState = new TacSimTradeAndShipState();
                var surfaceGo = new UnityEngine.GameObject("Wave189SurfaceStage");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surface.BuildSurfaceStage(null, "occator_rim");

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.BindTradeState(tradeState);
                hud.Overlays.BindControllers(surface, null, null);
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                    @"{ ""schema"": 1, ""active"": [], ""available"": [], ""completed"": [] }")));

                // 1. Raw surface-mined ores evaluate canonical Ceres Freeport bid payouts
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""ship"": {
                        ""hull_id"": ""#109"", ""hull_name"": ""Drift Kestrel"", ""docked"": true, ""port"": ""commons"",
                        ""stowage"": {
                            ""cargo_kg"": 6000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 0, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 4 },
                                { ""good"": ""tacsim:metal_ore"", ""label"": ""Metal Ore"", ""qty"": 2 }
                            ]
                        }
                    }
                }"));
                Assert.IsTrue(tradeState.TryEstimateDestinationCargoPayout("ceres", out var orePayout));
                Assert.AreEqual("Ceres Freeport", orePayout.DestinationLabel);
                Assert.AreEqual(34000L, orePayout.EstimatedGrossMinor);
                Assert.AreEqual("4t Carbon Ore + 2t Metal Ore", orePayout.ItemSummary);
                // A mineral is counted in cases, and a find by itself.
                Assert.AreEqual(("108 cases", "1", "30t"), (TacSim.UI.TacSimFeedWords.GoodAmount("soda_streak_ore", 108), TacSim.UI.TacSimFeedWords.GoodAmount("flight_recorder", 1), TacSim.UI.TacSimFeedWords.GoodAmount("ice_ore", 30)));
                var mixed = new TacSimTradeAndShipState();
                mixed.CargoLots.Add(new HoldCargoLot { GoodId = "soda_streak_ore", Label = "soda streak", Unit = "case", Quantity = 108 });
                Assert.IsTrue(mixed.TryEstimateDestinationCargoPayout("ceres", out var cases));
                Assert.AreEqual("108 cases soda streak", cases.ItemSummary);

                // 2. Sandbox prospector with 0t fuel & 2t ore still in rig hopper -> Rig Hopper guard (Return button hidden)
                surface.EnterSurfaceMode();
                surface.ApplyTvStatusFrame(JsonNode.Parse(@"{ ""slot"": 1, ""hopper_kg"": 2000, ""hopper_capacity_kg"": 4000, ""charge_pct"": 82 }"));
                hud.Overlays.RefreshSurfaceHud();
                Assert.IsFalse(hud.Overlays.HasSurfaceQuestChecklist);
                StringAssert.Contains("Fuel 0/80t | Stores 10d | Hold 6/100t", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("Est. ~340cr at Ceres Freeport", hud.Overlays.SurfaceReadingsTextForTests);
                StringAssert.Contains("Rig Hopper:</b> 2t — recover rig (+tv/1 recover go)", hud.Overlays.SurfaceReadingsTextForTests);
                Assert.IsFalse(hud.Overlays.IsSurfaceReturnPortButtonVisible, "Return button must stay hidden while rig hopper still holds unrecovered ore");

                // 3. After recovering rig (hopper=0t) & fueled ship -> Return button emits +ship/plan ceres
                surface.ApplyTvStatusFrame(JsonNode.Parse(@"{ ""slot"": 1, ""hopper_kg"": 0, ""hopper_capacity_kg"": 4000, ""charge_pct"": 100 }"));
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""ship"": {
                        ""hull_id"": ""#109"", ""hull_name"": ""Drift Kestrel"", ""docked"": true, ""port"": ""commons"",
                        ""stowage"": {
                            ""cargo_kg"": 6000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 45000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 12, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 4 },
                                { ""good"": ""tacsim:metal_ore"", ""label"": ""Metal Ore"", ""qty"": 2 }
                            ]
                        }
                    }
                }"));
                hud.Overlays.RefreshSurfaceHud();
                StringAssert.Contains("Fuel 45/80t | Stores 12d | Hold 6/100t", hud.Overlays.SurfaceReadingsTextForTests);
                Assert.IsTrue(hud.Overlays.IsSurfaceReturnPortButtonVisible);
                string sentCmd = null;
                hud.Overlays.OnCommandRequested += c => sentCmd = c;
                Assert.IsTrue(hud.Overlays.TriggerSurfaceReturnPortForTests());
                Assert.AreEqual("+ship/plan ceres", sentCmd);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
