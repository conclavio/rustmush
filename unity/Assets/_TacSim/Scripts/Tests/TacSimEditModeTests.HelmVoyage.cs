using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Character;
using TacSim.Core;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The helm of a ship under way.</summary>
    public sealed partial class TacSimEditModeTests
    {
        [Test]
        public void BridgeHoloTableAndDockingCorridor_InteractiveHoloClickToggle3DGatesAnd6DofHudReticle()
        {
            // 1. Pure-math 6-DOF Docking Alignment HUD Reticle offsets
            TacSim.UI.TacSimTacticalBrackets.ComputeDockingReticleOffsets(
                dxMm: 150, dyMm: -150, yawMdeg: 3000, pitchMdeg: -3000, rollMdeg: 2500, vzMmps: 500,
                out UnityEngine.Vector2 latPx, out UnityEngine.Vector2 attPx, out float rollDeg, out float closureNorm);
            Assert.AreEqual(26f, latPx.x, 0.1f);
            Assert.AreEqual(-26f, latPx.y, 0.1f);
            Assert.AreEqual(24f, attPx.x, 0.1f);
            Assert.AreEqual(24f, attPx.y, 0.1f);
            Assert.AreEqual(-2.5f, rollDeg, 0.05f);
            Assert.AreEqual(0.5f, closureNorm, 0.01f);

            var rootGo = new UnityEngine.GameObject("BridgeHoloAndDockingTest");
            try
            {
                // 2. Interactive 3D Bridge Holo-Table: clickable blips, clickable planets & mode switching
                var shipGo = new UnityEngine.GameObject("ShipHoloTest");
                shipGo.transform.SetParent(rootGo.transform, false);
                var ship = shipGo.AddComponent<TacSim.World.ShipInteriorController>();
                ship.BuildInterior(null, "dray");

                var chart = TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""vantage"": ""ceres"",
                    ""scale"": { ""r0_au"": 2.0, ""au_max"": 10.0 },
                    ""bodies"": [
                        { ""id"": ""ceres"", ""name"": ""Ceres"", ""x_au"": 2.7, ""y_au"": 0.1, ""z_au"": 0.0, ""here"": true },
                        { ""id"": ""mars"", ""name"": ""Mars"", ""x_au"": 1.5, ""y_au"": 0.2, ""z_au"": 0.0 }
                    ],
                    ""routes"": [
                        { ""to"": ""stickney"", ""label"": ""Stickney Yards"", ""body"": ""mars"", ""legs"": [{ ""from"": ""ceres"", ""to"": ""mars"" }] }
                    ]
                }"));
                ship.ApplySolarChartFrame(chart);
                Assert.IsTrue(ship.IsHoloShowingSolarSystem);
                Assert.GreaterOrEqual(ship.ClickableHoloNodeCount, 2, "Solar bodies on Bridge Holo-Table must expose clickable BridgeHoloMarkers");

                string clickedPlanet = null;
                ship.OnHoloPlanetClicked += p => clickedPlanet = p;
                var planetMarkers = ship.GetComponentsInChildren<TacSim.World.BridgeHoloMarker>(true);
                Assert.GreaterOrEqual(planetMarkers.Length, 2);
                Assert.IsTrue(ship.TryHandleHoloMarkerClick(planetMarkers[1]));
                Assert.AreEqual("stickney", clickedPlanet, "Clicking Mars/Stickney holo body must emit its corridor port slug");

                // Switch to live tactical contacts and verify mode toggling between Local Bubble and Solar System
                ship.PopulateHoloBlips(JsonNode.Parse(@"{
                    ""range_km"": 100,
                    ""contacts"": [
                        { ""id"": ""own"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""C1"", ""x_km"": 20, ""y_km"": 5, ""z_km"": 3, ""relation"": ""hostile"" }
                    ]
                }"));
                Assert.IsFalse(ship.IsHoloShowingSolarSystem);
                string clickedContact = null;
                bool clickedIsRock = true;
                ship.OnHoloContactClicked += (id, rock) => { clickedContact = id; clickedIsRock = rock; };
                var tacMarkers = ship.GetComponentsInChildren<TacSim.World.BridgeHoloMarker>(true);
                Assert.AreEqual(1, tacMarkers.Length);
                Assert.IsTrue(ship.TryHandleHoloMarkerClick(tacMarkers[0]));
                Assert.AreEqual("C1", clickedContact);
                Assert.IsFalse(clickedIsRock);

                ship.SetHoloDisplayMode(TacSim.World.BridgeHoloMode.SolarSystem);
                Assert.IsTrue(ship.IsHoloShowingSolarSystem, "Forcing SolarSystem mode must project the solar orrery even while contacts exist");
                ship.SetHoloDisplayMode(TacSim.World.BridgeHoloMode.LocalBubble);
                Assert.IsFalse(ship.IsHoloShowingSolarSystem, "Forcing LocalBubble mode must return to local tactical contacts");

                // 3. 3D Illuminated Bow Docking Corridor + 6-DOF Alignment HUD Crosshair
                var spaceGo = new UnityEngine.GameObject("SpaceDockCorridorTest");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                Assert.AreEqual(5, space.DockingCorridorGateCount, "Bow docking corridor must build 5 open 4-rail alignment gates");
                Assert.AreEqual(4, space.DockingCorridorRailCount, "Bow docking corridor must build 4 longitudinal guide rails");
                Assert.IsTrue(space.HasDockingGhostSight, "Bow docking collar must build 3D lateral alignment ghost sight");

                space.StartDockingWithOrders(JsonNode.Parse(@"{
                    ""session_id"": ""dock.hud8"",
                    ""target_label"": ""Ceres Bay 4"",
                    ""start_pose"": { ""dx_mm"": 120, ""dy_mm"": -80, ""dz_mm"": 1800, ""vz_mmps"": 400, ""roll_mdeg"": 1500 }
                }"));
                Assert.IsTrue(space.IsDockingActive);

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.TacticalBrackets.BindControllers(space, null, null);
                var camGo = new UnityEngine.GameObject("DockHudCam", typeof(UnityEngine.Camera));
                camGo.transform.SetParent(rootGo.transform, false);
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.ShipHelmSeated, camGo.GetComponent<UnityEngine.Camera>());

                Assert.IsTrue(hud.TacticalBrackets.IsDockingReticleVisible, "Active 6-DOF docking must activate center HUD alignment reticle");
                Assert.AreEqual(0, hud.TacticalBrackets.ActiveBracketCount, "Normal space brackets must hide cleanly during 6-DOF docking");
                Assert.AreEqual(-1.5f, hud.TacticalBrackets.DockingRollBarAngleDeg, 0.05f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave169_FlipBurnTelemetryHullTurnoverAndHudMidpointMarker()
        {
            // 1. Pure brachistochrone flip-and-burn telemetry across all 5 flight phases
            SpaceFlightController.ComputeFlipBurnTelemetry(true, 0.05f, out var depPhase, out float depYaw, out _);
            Assert.AreEqual(OrbitalBurnPhase.Departing, depPhase);
            Assert.AreEqual(0f, depYaw, 0.01f);

            SpaceFlightController.ComputeFlipBurnTelemetry(false, 0.25f, out var accPhase, out float accYaw, out _);
            Assert.AreEqual(OrbitalBurnPhase.AccelBurn, accPhase);
            Assert.AreEqual(0f, accYaw, 0.01f);

            SpaceFlightController.ComputeFlipBurnTelemetry(false, 0.50f, out var flipPhase, out float flipYaw, out float flipPlume);
            Assert.AreEqual(OrbitalBurnPhase.FlipTurnover, flipPhase);
            Assert.AreEqual(90f, flipYaw, 0.2f);
            Assert.Less(flipPlume, 0.35f, "Torch plume must throttle down at exact 50% midpoint flip");

            SpaceFlightController.ComputeFlipBurnTelemetry(false, 0.72f, out var brakePhase, out float brakeYaw, out _);
            Assert.AreEqual(OrbitalBurnPhase.BrakingBurn, brakePhase);
            Assert.AreEqual(180f, brakeYaw, 0.01f);

            SpaceFlightController.ComputeFlipBurnTelemetry(false, 0.94f, out var appPhase, out float appYaw, out _);
            Assert.AreEqual(OrbitalBurnPhase.FinalApproach, appPhase);
            Assert.AreEqual(180f, appYaw, 0.01f);

            var rootGo = new UnityEngine.GameObject("Wave169Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                // 2. SpaceFlightController rotates PlayerShipTransform 0 -> 90 -> 180 deg across accel -> flip -> brake
                coord.SpaceStage.SetOrbitalTransitCruise(true, "Stickney Yards", 0.25f);
                Assert.AreEqual(OrbitalBurnPhase.AccelBurn, coord.SpaceStage.CurrentOrbitalBurnPhase);
                Assert.AreEqual(0f, coord.SpaceStage.CurrentOrbitalShipYawDeg, 0.1f);

                coord.SpaceStage.SetOrbitalTransitCruise(true, "Stickney Yards", 0.50f);
                Assert.AreEqual(OrbitalBurnPhase.FlipTurnover, coord.SpaceStage.CurrentOrbitalBurnPhase);
                Assert.AreEqual(90f, coord.SpaceStage.CurrentOrbitalShipYawDeg, 0.2f);

                coord.SpaceStage.SetOrbitalTransitCruise(true, "Stickney Yards", 0.72f);
                Assert.AreEqual(OrbitalBurnPhase.BrakingBurn, coord.SpaceStage.CurrentOrbitalBurnPhase);
                Assert.AreEqual(180f, coord.SpaceStage.CurrentOrbitalShipYawDeg, 0.1f);
                if (coord.SpaceStage.PlayerShipTransform != null)
                    Assert.Less(
                        UnityEngine.Quaternion.Angle(
                            coord.SpaceStage.PlayerShipTransform.rotation,
                            UnityEngine.Quaternion.Euler(0f, 180f, 0f)),
                        1.0f);

                // 3. TacSimHudController transit bar exposes 50% FlipMidpointTick and live flip-burn phase tag
                Assert.IsTrue(coord.Hud.HasHelmTransitFlipMarker);
                coord.Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""ship"": {
                        ""hull_id"": ""#77"", ""docked"": false, ""berth_state"": ""under_way"",
                        ""voyage"": {
                            ""status"": ""under_way"",
                            ""destination"": ""Stickney Yards"",
                            ""leg"": 1, ""legs"": 1,
                            ""eta_ic_days"": ""1.4"",
                            ""eta_real_seconds"": 5040,
                            ""progress_permille"": 500,
                            ""summary"": ""Under way to Stickney Yards""
                        }
                    }
                }"));
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: true, unscaledTimeS: 0f);
                StringAssert.Contains("FLIP TURNOVER", coord.Hud.HelmPrimarySummarySnapshot);
                // At the controls the panel of the helm takes its place.
                coord.SpaceStage.ApplyCockpitFeed(JsonNode.Parse(@"{ ""mode"": ""passage"", ""thrust_permille"": 1000 }"));
                coord.SyncMmorpgHudFramesForTests(TacSim.Core.TacSimActiveStage.ShipHelmSeated);
                coord.Hud.FollowHelm();
                coord.Hud.Helm.Draw();
                StringAssert.StartsWith("Under way\nTo Stickney Yards\nArrives in\n1 h 2", coord.Hud.Helm.Words);

                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""ship"": {
                        ""hull_id"": ""#77"", ""docked"": false, ""berth_state"": ""under_way"",
                        ""voyage"": {
                            ""status"": ""under_way"",
                            ""destination"": ""Stickney Yards"",
                            ""leg"": 1, ""legs"": 1,
                            ""eta_ic_days"": ""0.8"",
                            ""eta_real_seconds"": 2880,
                            ""progress_permille"": 720,
                            ""summary"": ""Under way to Stickney Yards""
                        }
                    }
                }"));
                coord.Hud.Helm.Draw();
                StringAssert.StartsWith("Under way\nTo Stickney Yards\nArrives in\n48:00\n", coord.Hud.Helm.Words);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave179_OrbitalTransitHudDisplaysHaulingCargoManifestAndFuel()
        {
            var rootGo = new UnityEngine.GameObject("Wave179Root");
            TacSim.Core.TacSimGameCoordinator coord = null;
            try
            {
                coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""ship"": {
                        ""hull_id"": ""#99"", ""docked"": false, ""berth_state"": ""under_way"",
                        ""voyage"": {
                            ""status"": ""under_way"",
                            ""destination"": ""Stickney Yards"",
                            ""leg"": 1, ""legs"": 1,
                            ""eta_ic_days"": ""2.1"",
                            ""eta_real_seconds"": 7500,
                            ""progress_permille"": 500
                        },
                        ""stowage"": {
                            ""cargo_kg"": 40000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 38000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 9, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""metal concentrate"", ""qty"": 30 },
                                { ""good"": ""volatiles"", ""label"": ""water ice"", ""qty"": 10 }
                            ]
                        }
                    }
                }"));
                coord.Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: true, unscaledTimeS: 5f);

                StringAssert.Contains("FLIP TURNOVER", coord.Hud.HelmPrimarySummarySnapshot);
                coord.Hud.CharacterSheet.SelectTab(TacSim.UI.CharacterSheetTab.ShipCargo);
                coord.Hud.CharacterSheet.SetOpen(true);
                StringAssert.Contains("Hauling 30t Metals + 10t Water Ice (~10400cr)", coord.Hud.CharacterSheet.ShipOrdersSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave201_BridgeHoloZoomControlsAndFlipBurnMidpointMarker_UpdateCameraAndTransitArcCleanly()
        {
            var rootGo = new UnityEngine.GameObject("Wave201_BridgeHoloZoomTest");
            try
            {
                // 1. ShipInteriorController spawns glowing Flip-Burn Midpoint marker on active transit arc
                var shipGo = new UnityEngine.GameObject("ShipInteriorWave201");
                shipGo.transform.SetParent(rootGo.transform, false);
                var ship = shipGo.AddComponent<TacSim.World.ShipInteriorController>();
                ship.BuildInterior(null, "Dray");
                ship.ApplyVoyageTransitToHolotank(underWay: true, originPort: "Ceres", destinationPort: "Stickney Yards", progress01: 0.28f);

                Assert.IsTrue(ship.IsHoloShowingTransitArc, "Underway ship holotank must render corridor transit arc");
                Assert.IsTrue(ship.HasHoloFlipMidpointMarker, "Transit arc must spawn Flip-Burn Midpoint marker at 50% apex");
                Assert.AreEqual("Accel Burn", TacSim.World.ShipInteriorController.ClassifyTransitBurnPhase(0.28f));
                Assert.AreEqual("Flip & Turnover", TacSim.World.ShipInteriorController.ClassifyTransitBurnPhase(0.50f));
                Assert.AreEqual("Decel Burn", TacSim.World.ShipInteriorController.ClassifyTransitBurnPhase(0.75f));

                // 2. CameraRig Bridge Holo zoom steps closer down to 0.65m and resets cleanly
                var camGo = new UnityEngine.GameObject("CamWave201", typeof(UnityEngine.Camera));
                camGo.transform.SetParent(rootGo.transform, false);
                var rig = camGo.AddComponent<TacSim.Character.TacSimCameraRig>();
                rig.ControlledCamera = camGo.GetComponent<UnityEngine.Camera>();
                rig.SetMode(TacSim.Character.CameraRigMode.ShipBridgeHolo);
                float initialZoom = rig.BridgeHoloZoomFactor;
                float zoomedIn = rig.StepBridgeHoloZoom(+1);
                Assert.Greater(zoomedIn, initialZoom, "StepBridgeHoloZoom(+1) must increase magnification");
                float zoomedOut = rig.StepBridgeHoloZoom(-1);
                Assert.AreEqual(initialZoom, zoomedOut, 0.05f);
                rig.StepBridgeHoloZoom(+1);
                rig.StepBridgeHoloZoom(+1);
                rig.ResetBridgeHoloView();
                Assert.AreEqual(2.55f, rig.bridgeHoloDistance, 0.01f);

                // 3. Bridge Holo Controls Strip displays magnification + flip-burn phase and dispatches ui:holo_* controls
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var sent = new System.Collections.Generic.List<string>();
                hud.OnCommandSubmitted += c => sent.Add(c);

                var trade = new TacSim.World.TacSimTradeAndShipState();
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""ship"": {
                        ""hull_name"": ""Phoenix"",
                        ""docked"": false, ""berth_state"": ""under_way"",
                        ""voyage"": {
                            ""status"": ""under_way"",
                            ""origin"": ""Ceres"",
                            ""destination"": ""Stickney Yards"",
                            ""leg"": 1, ""legs"": 1,
                            ""eta_ic_days"": ""2.1d"",
                            ""progress_permille"": 280
                        }
                    }
                }"));

                hud.UpdateBridgeHoloControlsStrip(visible: true, zoomFactor: 2.4f, modeLabel: "Holo: Solar", trade: trade);
                Assert.IsTrue(hud.IsBridgeHoloControlsVisible);
                StringAssert.Contains("2.4x", hud.BridgeHoloReadoutSnapshot);
                StringAssert.Contains("Accel Burn", hud.BridgeHoloReadoutSnapshot);
                StringAssert.Contains("Flip @ 50%", hud.BridgeHoloReadoutSnapshot);

                hud.ClickBridgeHoloZoomInForTests();
                hud.ClickBridgeHoloZoomOutForTests();
                hud.ClickBridgeHoloResetForTests();
                Assert.IsTrue(sent.Contains("ui:holo_zoom_in"));
                Assert.IsTrue(sent.Contains("ui:holo_zoom_out"));
                Assert.IsTrue(sent.Contains("ui:holo_reset"));

                hud.UpdateBridgeHoloControlsStrip(visible: false, zoomFactor: 1.0f, modeLabel: "Holo: Auto", trade: trade);
                Assert.IsFalse(hud.IsBridgeHoloControlsVisible);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave210_BridgeHoloZoomPresetsAndFlipBurnCountdown_ComputeAndRenderAccurately()
        {
            var rootGo = new UnityEngine.GameObject("Wave210_HoloZoomFlipCountdownTest");
            try
            {
                // 1. Brachistochrone time-to-flip calculation & formatting across all phases
                Assert.AreEqual(500L, TacSim.World.TacSimTradeAndShipState.ComputeSecondsToFlip(0.0f, 1000L));
                Assert.AreEqual(250L, TacSim.World.TacSimTradeAndShipState.ComputeSecondsToFlip(0.25f, 750L));
                Assert.AreEqual(-1L, TacSim.World.TacSimTradeAndShipState.ComputeSecondsToFlip(0.50f, 500L));

                var trade = new TacSim.World.TacSimTradeAndShipState();
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""ship"": {
                        ""hull_name"": ""Phoenix"",
                        ""docked"": false, ""berth_state"": ""under_way"",
                        ""voyage"": {
                            ""status"": ""under_way"",
                            ""origin"": ""Ceres"",
                            ""destination"": ""Stickney Yards"",
                            ""leg"": 1,
                            ""legs"": 1,
                            ""eta_ic_days"": ""2.1"",
                            ""eta_real_seconds"": 5400,
                            ""progress_permille"": 250
                        }
                    }
                }"));
                // At 25% progress with 5400s remaining -> (0.25/0.75)*5400 = 1800s = 30:00
                Assert.AreEqual("turns to brake in 30:00", trade.FormatFlipBurnCountdown(-1f));

                // 2. CameraRig [Z] quick-zoom presets cycle 1.6x -> 2.8x -> 4.8x -> wrap back to 1.6x
                var camGo = new UnityEngine.GameObject("CamWave210");
                camGo.transform.SetParent(rootGo.transform, false);
                var rig = camGo.AddComponent<TacSim.Character.TacSimCameraRig>();
                rig.ResetBridgeHoloView();
                float z0 = rig.BridgeHoloZoomFactor;
                float z1 = rig.CycleBridgeHoloZoomPreset();
                float z2 = rig.CycleBridgeHoloZoomPreset();
                float z3 = rig.CycleBridgeHoloZoomPreset();
                Assert.Greater(z1, z0);
                Assert.Greater(z2, z1);
                Assert.AreEqual(z0, z3, 0.05f);

                // 3. Bridge Holo-Tank controls strip displays [Z] tag + Flip @ 50% + live countdown to the turn
                var hudGo = new UnityEngine.GameObject("HudWave210");
                hudGo.transform.SetParent(rootGo.transform, false);
                var hud = hudGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.UpdateBridgeHoloControlsStrip(true, z1, "Holo: Auto", trade);
                StringAssert.Contains("[Z]", hud.BridgeHoloReadoutSnapshot);
                StringAssert.Contains("Flip @ 50%", hud.BridgeHoloReadoutSnapshot);
                StringAssert.Contains("turns to brake in 30:00", hud.BridgeHoloReadoutSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJV_SpaceUnitFramesDockingReticleAndTransitBarGuardWreckedHull()
        {
            var rootGo = new UnityEngine.GameObject("WaveJV_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var space = coord.SpaceStage;
                var frames = coord.Hud.UnitFrames;
                var brackets = coord.Hud.TacticalBrackets;
                var hud = coord.Hud;
                var trade = coord.TradeState;

                // 1. Intact underway transit bar with locked derelict labels HULK (not LOCK) & keeps BRIDGE VIEW
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""ship"": { ""hull_id"": ""#77"", ""hull_name"": ""phoenix"", ""docked"": false, ""berth_state"": ""under_way"",
                    ""voyage"": { ""status"": ""under_way"", ""destination"": ""Stickney Yards"", ""leg"": 1, ""legs"": 2, ""eta_ic_days"": ""11.4"" } } }"));
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 100, ""pdc_range_km"": 15, ""lock"": ""hulk_jv"",
                    ""contacts"": [
                        { ""id"": ""self"", ""you"": true, ""kind"": ""ship"", ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""hulk_jv"", ""label"": ""Drifter"", ""kind"": ""derelict"", ""locked"": true, ""x_km"": 5, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 300, ""thrust_permille"": 500,
                    ""fire"": { ""lock_id"": ""hulk_jv"", ""lock"": { ""id"": ""hulk_jv"", ""label"": ""Drifter"", ""range_m"": 5000, ""facet"": ""front"" } }
                }"));
                hud.UpdateVoyageTransitBar(trade, isOrbitalCamera: true, unscaledTimeS: 10f, space: space);
                StringAssert.Contains("HULK: Drifter", hud.HelmPrimarySummarySnapshot);
                StringAssert.DoesNotContain("LOCK: Drifter", hud.HelmPrimarySummarySnapshot);
                Assert.AreEqual("BRIDGE VIEW", hud.HelmCameraToggleLabelSnapshot);

                // 2. Wrecked hull underway with incoming torpedo & hostile lock:
                //    Transit bar shows HULL WRECKED & keeps BRIDGE VIEW (never BATTLE STATIONS);
                //    Player UnitFrame switches to WRECK / DRIVE OFFLINE; Lock Target UnitFrame suppresses [IN PDC] & shows HULL WRECKED
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 100, ""pdc_range_km"": 15, ""lock"": ""raider_jv"",
                    ""contacts"": [
                        { ""id"": ""self"", ""you"": true, ""kind"": ""ship"", ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""raider_jv"", ""label"": ""Corsair"", ""kind"": ""ship"", ""relation"": ""hostile"", ""locked"": true, ""x_km"": 5, ""y_km"": 0, ""z_km"": 0 }
                    ],
                    ""torpedoes"": [
                        { ""id"": ""torp_jv"", ""x_km"": 4, ""y_km"": 0, ""z_km"": 0, ""vx_kms"": -1, ""vy_kms"": 0, ""vz_kms"": 0, ""tti_s"": 6 }
                    ]
                }"));
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 0, ""delta_v_mps"": 300, ""thrust_permille"": 800,
                    ""fire"": { ""lock_id"": ""raider_jv"", ""lock"": { ""id"": ""raider_jv"", ""label"": ""Corsair"", ""range_m"": 5000, ""facet"": ""bow"" } }
                }"));
                Assert.IsTrue(space.IsHullWrecked);
                hud.UpdateVoyageTransitBar(trade, isOrbitalCamera: true, unscaledTimeS: 12f, space: space);
                StringAssert.Contains("HULL WRECKED", hud.HelmPrimarySummarySnapshot);
                Assert.AreEqual("BRIDGE VIEW", hud.HelmCameraToggleLabelSnapshot, "Wrecked ship must not prompt BATTLE STATIONS");

                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.ShipHelmSeated);
                Assert.AreEqual("WRECK", frames.PlayerCrestText);
                StringAssert.Contains("[WRECK]", frames.PlayerTitleText);
                Assert.AreEqual("HULL WRECKED | SYSTEMS OFFLINE", frames.PlayerSubtitleText);
                Assert.AreEqual("DRIVE OFFLINE", frames.PlayerBar1Text);
                Assert.AreEqual("HULL WRECKED | SENSORS OFFLINE", frames.PlayerFooterText);
                StringAssert.DoesNotContain("[IN PDC]", frames.TargetSubtitleText);
                Assert.AreEqual("HULL WRECKED", frames.TargetBarText);
                Assert.IsFalse(frames.TargetAction1Interactable);
                Assert.IsFalse(frames.TargetAction2Interactable);
                Assert.IsFalse(frames.TargetAction3Interactable);

                // 3. Wrecked ship during active 6-DOF docking: disables RCS buttons/hotkeys/inputs while keeping ABORT usable
                space.StartDockingWithOrders(JsonNode.Parse(@"{
                    ""active"": true, ""session_id"": ""dock.jv.unity"", ""target_label"": ""Ceres Bay 2"",
                    ""start_pose"": { ""dx_mm"": 0, ""dy_mm"": 0, ""dz_mm"": 800, ""vz_mmps"": 950, ""pitch_mdeg"": 0, ""yaw_mdeg"": 0, ""roll_mdeg"": 0 }
                }"));
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.ShipHelmSeated);
                Assert.AreEqual("HULL WRECKED · RCS OFFLINE", frames.TargetBarText);
                Assert.IsFalse(frames.TargetAction1Interactable, "Dock BRAKE must disable when wrecked");
                Assert.IsFalse(frames.TargetAction2Interactable, "Dock DAMP must disable when wrecked");
                Assert.IsFalse(frames.TargetAction3Interactable, "The server takes no abort from a wreck");

                brackets.SyncBrackets(TacSimActiveStage.ShipHelmSeated, null);
                Assert.IsFalse(brackets.DockingReticleAllGreen);
                Assert.IsFalse(brackets.IsDockingBrakeButtonVisible);
                Assert.IsFalse(brackets.IsDockingDampButtonInteractable);
                Assert.IsFalse(brackets.IsDockingAssistButtonInteractable);
                StringAssert.Contains("HULL WRECKED", brackets.DockingStatusTextSnapshot);

                Assert.IsFalse(space.TriggerDockingBrakePulse());
                Assert.IsFalse(space.TriggerDockingDampenerToggle());
                Assert.IsFalse(space.TriggerDockingAssistToggle());
                Assert.IsFalse(brackets.ClickDockingBrakeForTests());
                var sanitized = space.SanitizePilotDockingInput(new DockingControlInput
                {
                    TransX = 1, TransY = -1, PitchTrim = 1, YawTrim = -1, RollTrim = 1, ClosurePulse = -1
                });
                Assert.AreEqual(0, sanitized.TransX);
                Assert.AreEqual(0, sanitized.TransY);
                Assert.AreEqual(0, sanitized.ClosurePulse);
                Assert.IsTrue(space.ProcessDockingHotkeys(keyXDown: true, keyBackspaceDown: false));
                Assert.AreEqual(SpaceOrderFrames.Wrecked, coord.Hud.FloatingCallouts.LastShownText);
                Assert.IsTrue(space.ProcessDockingHotkeys(keyXDown: false, keyBackspaceDown: true));
                space.StopDockingSession();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
