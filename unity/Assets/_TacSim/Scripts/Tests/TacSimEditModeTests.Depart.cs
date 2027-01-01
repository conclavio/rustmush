using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;

namespace TacSim.Tests
{
    /// <summary>The departures of the two charts.</summary>
    public sealed partial class TacSimEditModeTests
    {
        [Test]
        public void SolarSystemOrrery_DecodesSkyChartComputesLogScaleLagRings3DProjectionBridgeHoloAndEscClose()
        {
            const string skyChartJson = @"{
                ""schema"": { ""id"": ""sky.chart"", ""version"": 1, ""shape"": ""grid"" },
                ""chart"": {
                    ""date"": ""2351-05-13"",
                    ""ic_now"": 74152540800,
                    ""model"": ""ephemeris"",
                    ""rate_permille"": 1000,
                    ""vantage"": { ""port"": ""ceres"", ""body"": ""ceres"", ""hull"": ""dray"", ""payload_kg"": 42000, ""load"": ""aboard"" },
                    ""scale"": { ""kind"": ""log"", ""au_max"": 10.0, ""r0_au"": 0.3 },
                    ""bodies"": [
                        { ""id"": ""earth"", ""label"": ""Earth"", ""glyph"": ""E"", ""parent"": null, ""r_au"": 1.010, ""lon_deg"": 232.0, ""lat_deg"": 0.0, ""x_au"": -0.62, ""y_au"": -0.80, ""z_au"": 0.0, ""period_days"": 365.25, ""here"": false, ""from_here_au"": 2.412, ""lag_s"": 1203.0 },
                        { ""id"": ""luna"", ""label"": ""Luna"", ""glyph"": ""l"", ""parent"": ""earth"", ""r_au"": 1.012, ""lon_deg"": 232.2, ""lat_deg"": 0.1, ""x_au"": -0.62, ""y_au"": -0.80, ""z_au"": 0.0, ""period_days"": 365.25, ""here"": false, ""from_here_au"": 2.414, ""lag_s"": 1204.0 },
                        { ""id"": ""mars"", ""label"": ""Mars"", ""glyph"": ""M"", ""parent"": null, ""r_au"": 1.524, ""lon_deg"": 120.0, ""lat_deg"": 1.8, ""x_au"": -0.76, ""y_au"": 1.32, ""z_au"": 0.05, ""period_days"": 687.0, ""here"": false, ""from_here_au"": 1.482, ""lag_s"": 739.0 },
                        { ""id"": ""ceres"", ""label"": ""Ceres"", ""glyph"": ""C"", ""parent"": null, ""r_au"": 2.768, ""lon_deg"": 45.0, ""lat_deg"": 9.4, ""x_au"": 1.95, ""y_au"": 1.95, ""z_au"": 0.45, ""period_days"": 1680.0, ""here"": true, ""from_here_au"": null, ""lag_s"": null }
                    ],
                    ""routes"": [
                        {
                            ""to"": ""stickney"",
                            ""venue"": ""stickney"",
                            ""body"": ""mars"",
                            ""legs"": [ { ""from"": ""ceres"", ""to"": ""mars"" } ],
                            ""loaded"": { ""total_s"": 194400, ""burn_t"": 18.4, ""crew_days"": 4.5 },
                            ""full"": { ""total_s"": 151200, ""burn_t"": 12.1, ""crew_days"": 3.5 },
                            ""direct"": { ""km"": 221704044, ""total_s"": 180000, ""burn_t"": 17.0 }
                        }
                    ],
                    ""window"": [
                        {
                            ""to"": ""stickney"",
                            ""now"": { ""total_s"": 194400, ""burn_t"": 18.4, ""crew_days"": 4.5 },
                            ""fastest"": { ""offset_days"": 42, ""total_s"": 158400, ""burn_t"": 14.2 },
                            ""cheapest"": { ""offset_days"": 48, ""total_s"": 162000, ""burn_t"": 13.8 },
                            ""worst"": { ""offset_days"": 210, ""total_s"": 312000, ""burn_t"": 31.5 }
                        }
                    ]
                }
            }";

            var frame = TacSim.Space.TacSimSolarChartFrame.FromJson(TacSim.Core.JsonNode.Parse(skyChartJson));
            Assert.IsNotNull(frame);
            Assert.AreEqual("2351-05-13", frame.Date);
            Assert.AreEqual(4, frame.Bodies.Count);
            Assert.AreEqual(1, frame.Routes.Count);
            Assert.AreEqual(1, frame.Windows.Count);
            Assert.AreEqual("ceres", frame.FindHereBody()?.Id);

            // Logarithmic radial scale matches web/src/lib/chart.ts formula exactly
            double fCeres = TacSim.Space.TacSimSolarChartFrame.RadialFraction(2.768, 10.0, 0.3);
            double expected = System.Math.Log(1.0 + 2.768 / 0.3) / System.Math.Log(1.0 + 10.0 / 0.3);
            Assert.AreEqual(expected, fCeres, 1e-6);

            // Light-lag ring sampling & 3D tilt elevation stems
            var lag12 = frame.ComputeLagRingUv(12, 1.0f, UnityEngine.Vector2.zero, tiltDeg: 38f, yawDeg: 0f, steps: 48);
            Assert.AreEqual(49, lag12.Count);

            var ceres = frame.FindBody("ceres");
            var uvTilted = frame.ProjectBodyToUv(ceres, 1.0f, UnityEngine.Vector2.zero, tiltDeg: 38f, yawDeg: 0f, out var footTilted);
            Assert.Greater(uvTilted.y, footTilted.y, "Inclined Ceres (+9.4 deg lat) must lift above ecliptic plane in 3D tilt mode");

            // The least fuel is on another day than the fastest one
            var window = frame.FindWindowForPort("stickney");
            Assert.IsFalse(window.IsTheSameEveryDay);
            Assert.AreEqual((42, 48, 210), (window.Fastest.OffsetDays, window.Cheapest.OffsetDays, window.Worst.OffsetDays));
            Assert.AreEqual(17.0, frame.Routes[0].Direct.BurnTonnes);

            // HUD SolarMap modal integration + Bridge 3D Holo-Tank solar system projection
            var rootGo = new UnityEngine.GameObject("SolarOrreryHudTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                Assert.IsNotNull(hud.SolarMap); ChartRig.AtCeres(hud);

                var cmds = ChartRig.AddedBy(hud.SolarMap);
                hud.SolarMap.ApplyChartFrame(frame); hud.SolarMap.SelectBody("mars"); // The chart picks nothing by itself.
                Assert.AreEqual("stickney", hud.SolarMap.SelectedPortId);

                hud.SolarMap.SetOpen(true);
                Assert.IsTrue(hud.SolarMap.IsOpen);
                hud.SolarMap.SelectBody(hud.SolarMap.SelectedBodyId);
                ChartRig.Depart(hud.SolarMap);
                CollectionAssert.AreEqual(new[] { "+ship/order depart stickney" }, cmds);

                Assert.IsTrue(hud.TryCloseTopmostModal(), "ESC must close Solar System Orrery");
                Assert.IsFalse(hud.SolarMap.IsOpen);

                // Bridge 3D Holo-Tank projects solar system when docked
                var shipGo = new UnityEngine.GameObject("BridgeHoloSolarTest");
                shipGo.transform.SetParent(rootGo.transform, false);
                var ship = shipGo.AddComponent<TacSim.World.ShipInteriorController>();
                ship.BuildInterior(null);
                ship.ApplySolarChartFrame(frame);
                Assert.IsTrue(ship.IsHoloShowingSolarSystem, "Docked Bridge Holo-Tank must display live Solar System projection");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void GroundChartModalAndMultiRigQuarryOps_DecodesBodyGroundSwitchesRigsAndDispatchesPlans()
        {
            // 1. Equirectangular lat/lon projection & wash palette
            var uvEq = TacSim.UI.GroundChartFrame.ProjectLatLonToUv(latMdeg: 0, lonMdeg: 180000);
            Assert.AreEqual(0.5f, uvEq.x, 0.001f);
            Assert.AreEqual(0.5f, uvEq.y, 0.001f);
            Assert.AreEqual(218, TacSim.UI.TacSimGroundChartModal.WashColorForGlyph('*').r);

            var rootGo = new UnityEngine.GameObject("Wave4PR1_GroundChartTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                Assert.IsNotNull(hud.GroundChart, "BuildHud must wire [G] Planetary Ground Survey modal");

                string lastCmd = null, added = null;
                string lastRefreshFam = null;
                string lastSailingVenue = null;
                hud.GroundChart.OnCommandRequested += c => lastCmd = c;
                hud.GroundChart.OnAddToPlanRequested += (order, venue) => added = $"{order} for {venue}";
                hud.GroundChart.OnRefreshGroundChartRequested += f => lastRefreshFam = f;
                hud.GroundChart.OnOpenSailingPlanRequested += v => lastSailingVenue = v;

                // 2. Decode live `body.ground` frame with RLE rows, ports & sites
                hud.GroundChart.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""width"": 8, ""height"": 4, ""title"": ""Ceres — Volatiles Wash"",
                    ""rows"": [ ""8."", ""4-4+"", ""2+4*2."", ""8."" ],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"",
                        ""family"": ""volatiles"", ""family_word"": ""volatiles"",
                        ""families"": [ ""volatiles"", ""metals"", ""strategic"" ],
                        ""footer"": ""Registry R0 survey — Ceres"",
                        ""ports"": [
                            { ""glyph"": ""P"", ""port"": ""Ceres Freeport"", ""lat_mdeg"": 12000, ""lon_mdeg"": 90000, ""drawn"": true }
                        ],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Occator Rim"", ""venue"": ""occator"", ""lat_mdeg"": 19800, ""lon_mdeg"": 239300, ""survey"": ""rich volatiles"", ""tenure"": ""open"", ""passage"": ""1h 20m / 0.8 t"", ""here"": true, ""dark"": false, ""best_line"": ""Best: rich brines at rim"", ""best_family"": ""volatiles"", ""best_grade"": ""rich"", ""best_grade_low"": ""rich"", ""open_block_count"": 16, ""commons_block_count"": 0, ""passage_burn_t"": 1, ""passage_ic_secs"": 4800 },
                            { ""letter"": ""B"", ""site"": ""Juling Shadow"", ""venue"": ""juling"", ""lat_mdeg"": -35900, ""lon_mdeg"": 168200, ""survey"": ""fair ice"", ""tenure"": ""claimed"", ""passage"": ""2h 10m / 1.3 t"", ""here"": false, ""dark"": true, ""best_line"": ""Best: dark permanent ice"", ""best_family"": ""volatiles"", ""best_grade"": ""fair"", ""best_grade_low"": ""fair"", ""open_block_count"": 0, ""commons_block_count"": 0, ""passage_burn_t"": 2, ""passage_ic_secs"": 7800 }
                        ],
                        ""lines"": [ ""A Occator Rim — rich volatiles"" ]
                    }
                }"));

                Assert.IsNotNull(hud.GroundChart.CurrentFrame);
                Assert.AreEqual(2, hud.GroundChart.CurrentFrame.Sites.Count);
                Assert.AreEqual("occator", hud.GroundChart.SelectedSiteVenue, "Default selection should highlight active `here` landing site");

                // Selecting site B & dispatching verified commands
                hud.GroundChart.SelectSite("juling", "B");
                hud.GroundChart.DispatchPlanPassage();
                Assert.AreEqual("+ship/plan juling", lastCmd);
                hud.GroundChart.DispatchQueueDepart();
                Assert.AreEqual(("+ship/order depart juling for juling", "+ship/plan juling"), (added, lastCmd), "it goes under To file, and nothing is sent");
                hud.GroundChart.DispatchChartWindow();
                Assert.AreEqual("+chart juling", lastCmd);

                hud.GroundChart.SelectFamily("metals");
                Assert.AreEqual("metals", hud.GroundChart.ActiveFamily);
                Assert.AreEqual("metals", lastRefreshFam);

                hud.GroundChart.SetOpen(true);
                Assert.IsTrue(hud.IsModalOpen);
                hud.GroundChart.DispatchOpenSailingPlan();
                Assert.IsFalse(hud.GroundChart.IsOpen);
                Assert.AreEqual("juling", lastSailingVenue);

                // Esc closes GroundChart cleanly
                hud.GroundChart.SetOpen(true);
                Assert.IsTrue(hud.TryCloseTopmostModal());
                Assert.IsFalse(hud.GroundChart.IsOpen);

                // 3. Multi-Rig Quarry Operations (`site.map` with 2 rigs, run, plan, queued & presence_line)
                var catalog = TacSimAssetCatalog.LoadOrDefault();
                var surfGo = new UnityEngine.GameObject("Wave4PR1_MultiRigSurface");
                surfGo.transform.SetParent(rootGo.transform);
                var surf = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surf.BuildSurfaceStage(catalog, "occator_rim");

                int selectedSlotEvent = 0;
                surf.OnRigSlotSelected += s => selectedSlotEvent = s;

                surf.ApplySiteMapFrame(JsonNode.Parse(@"{
                    ""width"": 4, ""height"": 4, ""title"": ""Occator Rim"",
                    ""rows"": [ ""4,"", ""4,"", ""4,"", ""4,"" ],
                    ""you"": [ 1, 1 ],
                    ""site"": {
                        ""site"": ""Occator Rim"", ""family_word"": ""volatiles"", ""addressed"": 1,
                        ""grid"": { ""x0"": 120, ""y0"": 120, ""span"": 1, ""cell_cm"": 1000 },
                        ""hold"": { ""room_t"": 74 },
                        ""presence_line"": ""Presence: 1 other flight in basin."",
                        ""rigs"": [
                            {
                                ""slot"": 1, ""mark"": ""@"", ""cell"": [121, 121], ""charge_pct"": 82, ""hopper_kg"": 3000, ""hopper_capacity_kg"": 6000,
                                ""line"": ""Rig 1 (82%, 3/6 t)"",
                                ""run"": { ""text"": ""Drilling pocket A (2/4 cycles)"" },
                                ""plan"": { ""text"": ""Plan #3 live: step 2/5"" },
                                ""queued"": ""Unload queued at pad""
                            },
                            {
                                ""slot"": 2, ""mark"": ""2"", ""cell"": [122, 122], ""charge_pct"": 95, ""hopper_kg"": 0, ""hopper_capacity_kg"": 6000,
                                ""line"": ""Rig 2 (95%, 0/6 t)""
                            }
                        ]
                    }
                }"));

                Assert.AreEqual(2, surf.OwnedRigs.Count, "All owned rigs from site.rigs[] must be retained for multi-rig switching");
                Assert.AreEqual("Drilling pocket A (2/4 cycles)", surf.ActiveRunSummary);
                Assert.AreEqual("Plan #3 live: step 2/5", surf.ActivePlanSummary);
                Assert.AreEqual("Unload queued at pad", surf.ActiveQueuedSummary);
                Assert.AreEqual("Presence: 1 other flight in basin.", surf.PresenceLine);

                surf.SelectRigSlot(2);
                Assert.AreEqual(2, surf.AddressedRigSlot);
                Assert.AreEqual(2, selectedSlotEvent);

                hud.ResetSessionState();
                Assert.IsNull(hud.GroundChart.CurrentFrame);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJW_SolarChartAndHelmBarGuardDepartureWhenWreckedDockingOrUnderWay()
        {
            var rootGo = new UnityEngine.GameObject("WaveJW_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var hud = coord.Hud;
                var space = coord.SpaceStage;
                var trade = coord.TradeState;

                var solarCmds = new List<string>();
                hud.SolarMap.OnCommandRequested += solarCmds.Add;
                hud.SolarMap.OnAddToPlanRequested += (order, _) => solarCmds.Add(order);

                var chartFrame = TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""date"": ""2351-05-13"", ""ic_now"": 74152540800, ""model"": ""ephemeris"", ""rate_permille"": 1000,
                        ""vantage"": { ""port"": ""ceres"", ""body"": ""ceres"", ""hull"": ""dray"", ""payload_kg"": 10000, ""occupants"": 1 },
                        ""scale"": { ""kind"": ""log"", ""au_max"": 10.0, ""r0_au"": 0.3 },
                        ""bodies"": [
                            { ""id"": ""mars"", ""label"": ""Mars"", ""glyph"": ""M"", ""parent"": null, ""r_au"": 1.524, ""lon_deg"": 120.0, ""lat_deg"": 1.8, ""x_au"": -0.76, ""y_au"": 1.32, ""z_au"": 0.05, ""period_days"": 687.0, ""here"": false, ""from_here_au"": 1.482, ""lag_s"": 739.0 },
                            { ""id"": ""ceres"", ""label"": ""Ceres"", ""glyph"": ""C"", ""parent"": null, ""r_au"": 2.768, ""lon_deg"": 45.0, ""lat_deg"": 9.4, ""x_au"": 1.95, ""y_au"": 1.95, ""z_au"": 0.45, ""period_days"": 1680.0, ""here"": true, ""from_here_au"": null, ""lag_s"": null }
                        ],
                        ""routes"": [
                            { ""to"": ""stickney"", ""venue"": ""stickney"", ""body"": ""mars"", ""legs"": [{ ""from"": ""ceres"", ""to"": ""mars"" }], ""loaded"": { ""total_s"": 194400, ""burn_t"": 18.4, ""crew_days"": 4.5 } }
                        ],
                        ""window"": []
                    }
                }"));
                hud.SolarMap.ApplyChartFrame(chartFrame);
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);

                // 1. Wrecked hull disables SolarMap QUEUE DEPART and Helm Flight Bar DEPART
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0, ""delta_v_mps"": 0 }"));
                hud.SolarMap.RefreshQuestGuidance();
                Assert.IsFalse(hud.SolarMap.IsDepartButtonInteractable);
                Assert.AreEqual("Hull wrecked", hud.SolarMap.DepartButtonLabelSnapshot);
                hud.SolarMap.DispatchQueueDepart();
                Assert.AreEqual(0, solarCmds.Count, "Wrecked hull must block SolarMap DispatchQueueDepart");

                hud.UpdateVoyageTransitBar(trade, isOrbitalCamera: false, unscaledTimeS: 5f, space: space);
                Assert.IsFalse(hud.IsHelmDepartPrimaryInteractable);
                Assert.AreEqual("HULL WRECKED", hud.HelmDepartPrimaryLabelSnapshot);
                StringAssert.Contains("HULL WRECKED", hud.HelmPrimarySummarySnapshot);

                // 2. Restored hull + active 6-DOF docking disables departure across SolarMap and Helm Bar
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 95, ""delta_v_mps"": 300 }"));
                space.StartDockingWithOrders(JsonNode.Parse(@"{
                    ""active"": true, ""session_id"": ""dock.jw.1"", ""target_label"": ""Ceres Bay 2"",
                    ""start_pose"": { ""dx_mm"": 0, ""dy_mm"": 0, ""dz_mm"": 4000, ""vz_mmps"": 0 }
                }"));
                hud.SolarMap.RefreshQuestGuidance();
                Assert.IsFalse(hud.SolarMap.IsDepartButtonInteractable);
                Assert.AreEqual("Docking", hud.SolarMap.DepartButtonLabelSnapshot);
                hud.UpdateVoyageTransitBar(trade, isOrbitalCamera: false, unscaledTimeS: 6f, space: space);
                Assert.IsFalse(hud.IsHelmDepartPrimaryInteractable);
                Assert.AreEqual("DOCKING ACTIVE", hud.HelmDepartPrimaryLabelSnapshot);
                space.StopDockingSession();

                // 3. Under way disables SolarMap QUEUE DEPART
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""ship"": { ""hull_id"": ""#77"", ""hull_name"": ""phoenix"", ""docked"": false, ""berth_state"": ""under_way"",
                    ""voyage"": { ""status"": ""under_way"", ""destination"": ""Stickney Yards"", ""leg"": 1, ""legs"": 2, ""eta_ic_days"": ""11.4"" } } }"));
                hud.SolarMap.RefreshQuestGuidance();
                Assert.IsFalse(hud.SolarMap.IsDepartButtonInteractable);
                Assert.AreEqual("Under way", hud.SolarMap.DepartButtonLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJZ_GroundChartGuardsUndockAndQueueDepartWhenWreckedDockingOrUnderWay()
        {
            var rootGo = new UnityEngine.GameObject("WaveJZ_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var gc = coord.Hud.GroundChart;
                var space = coord.SpaceStage;
                var trade = coord.TradeState;

                var cmds = new List<string>();
                gc.OnCommandRequested += cmds.Add;

                gc.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""width"": 12, ""height"": 6, ""title"": ""Ceres Ground"",
                    ""rows"": [""............"", ""............"", ""............"", ""............"", ""............"", ""............""],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"", ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [""volatiles"", ""carbon""],
                        ""ports"": [],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Ahuna Flank"", ""venue"": ""ahuna"", ""lat_mdeg"": 0, ""lon_mdeg"": 0, ""passage"": ""passage 6 h 0 min, burn 12 t"", ""here"": false }
                        ],
                        ""lines"": []
                    }
                }"));
                gc.SelectSite("ahuna", "A");
                Assert.IsTrue(gc.IsUndockSiteButtonInteractable);
                Assert.IsTrue(gc.IsQueueDepartButtonInteractable);

                // 1. Wrecked hull disables Undock to Site and Add to the plan & blocks dispatch
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0, ""delta_v_mps"": 0 }"));
                gc.SelectSite("ahuna", "A");
                Assert.IsFalse(gc.IsUndockSiteButtonInteractable);
                Assert.AreEqual("Hull Wrecked", gc.UndockSiteLabelSnapshot);
                Assert.IsFalse(gc.IsQueueDepartButtonInteractable);
                Assert.AreEqual("Hull Wrecked", gc.QueueDepartButtonLabelSnapshot);
                gc.DispatchUndockToSite();
                gc.DispatchQueueDepart();
                Assert.AreEqual(0, cmds.Count);

                // 2. Restored hull + active 6-DOF docking disables Undock & Add to the plan
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 95, ""delta_v_mps"": 300 }"));
                space.StartDockingWithOrders(JsonNode.Parse(@"{
                    ""active"": true, ""session_id"": ""dock.jz.1"", ""target_label"": ""Ceres Bay 2"",
                    ""start_pose"": { ""dx_mm"": 0, ""dy_mm"": 0, ""dz_mm"": 4000, ""vz_mmps"": 0 }
                }"));
                gc.SelectSite("ahuna", "A");
                Assert.IsFalse(gc.IsUndockSiteButtonInteractable);
                Assert.AreEqual("Docking Active", gc.UndockSiteLabelSnapshot);
                Assert.IsFalse(gc.IsQueueDepartButtonInteractable);
                space.StopDockingSession();

                // 3. Under way disables Undock & Add to the plan
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""ship"": { ""hull_id"": ""#77"", ""hull_name"": ""phoenix"", ""docked"": false, ""berth_state"": ""under_way"",
                    ""voyage"": { ""status"": ""under_way"", ""destination"": ""Stickney Yards"", ""leg"": 1, ""legs"": 2, ""eta_ic_days"": ""11.4"" } } }"));
                gc.SelectSite("ahuna", "A");
                Assert.IsFalse(gc.IsUndockSiteButtonInteractable);
                Assert.AreEqual("Under Way", gc.UndockSiteLabelSnapshot);
                Assert.IsFalse(gc.IsQueueDepartButtonInteractable);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveKX_SolarSystemMapGuardsPlotCourseArrivedBannerAshoreRestockAndDepartingVoyage()
        {
            var rootGo = new UnityEngine.GameObject("WaveKX_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var solar = coord.Hud.SolarMap;
                var space = coord.SpaceStage;
                var trade = coord.TradeState;
                var quests = coord.Hud.QuestJournal;

                var sent = new System.Collections.Generic.List<string>();
                solar.OnCommandRequested += sent.Add;
                solar.OnAddToPlanRequested += (order, _) => sent.Add(order);

                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": { ""hull_id"": ""#99"", ""stowage"": { ""cargo_kg"": 0, ""tank_kg"": 2000, ""stores_days"": 0, ""items"": [] } }
                }"));
                quests.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_first_cargo_run"",
                        ""title"": ""First Cargo Run"",
                        ""next_room_entry"": ""room.p11_service"",
                        ""checkpoints"": [{
                            ""id"": ""deliver_ice"", ""title"": ""Deliver Water Ice to Stickney Yards"",
                            ""instructions"": ""Sail to Stickney (+ship/plan stickney)."", ""checked"": false, ""live_ready"": false
                        }]
                    }],
                    ""available"": [], ""completed"": []
                }")));

                var chartCeres = TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""Ceres Freeport"" },
                        ""bodies"": [{ ""id"": ""ceres"", ""label"": ""Ceres"", ""radius_au"": 2.77, ""angle_deg"": 0, ""here"": true },
                                     { ""id"": ""phobos"", ""label"": ""Phobos"", ""radius_au"": 1.52, ""angle_deg"": 90, ""here"": false }],
                        ""routes"": [{ ""to"": ""stickney"", ""venue"": ""stickney"", ""body"": ""phobos"", ""loaded"": { ""total_s"": 72000, ""burn_t"": 10, ""crew_days"": 2 } }]
                    }
                }"));
                var chartStickney = TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""chart"": {
                        ""vantage"": { ""body"": ""phobos"", ""port"": ""Stickney Yards"" },
                        ""bodies"": [{ ""id"": ""phobos"", ""label"": ""Phobos"", ""radius_au"": 1.52, ""angle_deg"": 90, ""here"": true }],
                        ""routes"": [{ ""to"": ""ceres"", ""venue"": ""ceres"", ""body"": ""ceres"", ""loaded"": { ""total_s"": 72000, ""burn_t"": 10, ""crew_days"": 2 } }]
                    }
                }"));

                // 1. Healthy docked at Ceres: a departure can be filed, and the way to the provisions leads ashore
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90 }"));
                solar.ApplyChartFrame(chartCeres); solar.SelectBody("phobos");
                Assert.IsTrue(solar.IsDepartButtonInteractable);
                Assert.AreEqual("Step ashore to restock", solar.InlineFixButtonLabelSnapshot);

                // 2. A wrecked hull files nothing and offers no way to restock, and nothing says that the quest has arrived
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                solar.RefreshQuestGuidance();
                Assert.IsFalse(solar.IsDepartButtonInteractable, "Wrecked hull must disable Add to the plan");
                ChartRig.Depart(solar);
                Assert.AreEqual(0, sent.Count, "Add to the plan must send nothing when hull is wrecked");
                Assert.IsFalse(solar.HasInlineTurnaroundFix);
                StringAssert.Contains("Hull wrecked", solar.DossierSnapshot);

                solar.ApplyChartFrame(chartStickney);
                Assert.IsFalse(solar.IsArrivedAtQuestDestination, "Wrecked hull must not report arrived at quest destination");

                // 3. The same while the ship docks
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90 }"));
                space.StartDockingWithOrders(JsonNode.Parse(@"{
                    ""active"": true, ""session_id"": ""dock.kx.1"", ""target_label"": ""Stickney Cradle"",
                    ""start_pose"": { ""dx_mm"": 0, ""dy_mm"": 0, ""dz_mm"": 4000, ""vz_mmps"": 0 }
                }"));
                solar.RefreshQuestGuidance();
                Assert.AreEqual("Docking", solar.DepartButtonLabelSnapshot);
                Assert.IsFalse(solar.IsArrivedAtQuestDestination, "Active docking must not report arrived at quest destination");

                // 4. Departing voyage (status='departing') blocks departure, inline turnaround, and [QUEST ARRIVED]
                space.StopDockingSession();
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""voyage"": { ""status"": ""departing"", ""origin"": ""ceres"", ""destination"": ""stickney"" },
                        ""stowage"": { ""cargo_kg"": 0, ""tank_kg"": 2000, ""stores_days"": 0, ""items"": [] }
                    }
                }"));
                solar.ApplyChartFrame(chartStickney);
                Assert.IsFalse(solar.IsDepartButtonInteractable, "Departing voyage must disable Add to the plan");
                Assert.AreEqual("Cleared to leave", solar.DepartButtonLabelSnapshot);
                Assert.IsFalse(solar.IsArrivedAtQuestDestination, "Departing voyage must suppress arrived banner");
                Assert.IsFalse(solar.HasInlineTurnaroundFix, "Departing voyage must hide inline turnaround fix");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveKY_GroundChartGuardsPlanPassageQuestReturnAshoreRestockAndDepartingVoyage()
        {
            var rootGo = new UnityEngine.GameObject("WaveKY_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var ground = coord.Hud.GroundChart;
                var space = coord.SpaceStage;
                var trade = coord.TradeState;
                var quests = coord.Hud.QuestJournal;

                var sent = new System.Collections.Generic.List<string>();
                ground.OnCommandRequested += sent.Add;
                ground.OnAddToPlanRequested += (order, _) => sent.Add(order);

                ground.ApplyGroundFrame(JsonNode.Parse(@"{
                    ""width"": 8, ""height"": 4, ""title"": ""Ceres — Carbon Wash"",
                    ""rows"": [ ""8."", ""4-4+"", ""2+4*2."", ""8."" ],
                    ""ground"": {
                        ""body"": ""ceres"", ""name"": ""Ceres"",
                        ""family"": ""carbon"", ""family_word"": ""carbon"",
                        ""families"": [ ""volatiles"", ""metals"", ""strategic"", ""carbon"" ],
                        ""footer"": ""Registry R0 survey — Ceres"",
                        ""ports"": [{ ""glyph"": ""P"", ""port"": ""Ceres Freeport"", ""lat_mdeg"": 12000, ""lon_mdeg"": 90000, ""drawn"": true }],
                        ""sites"": [
                            { ""letter"": ""A"", ""site"": ""Ahuna Flank"", ""venue"": ""ahuna"", ""lat_mdeg"": -10000, ""lon_mdeg"": 120000, ""survey"": ""rich carbon"", ""tenure"": ""open"", ""passage"": ""passage 6 h 0 min at this load, burn 12 t"", ""here"": false, ""dark"": false, ""best_line"": ""Best: rich carbon_ore seam"", ""best_family"": ""carbon"", ""best_grade"": ""rich"", ""best_grade_low"": ""rich"", ""open_block_count"": 16, ""commons_block_count"": 0, ""passage_burn_t"": 12, ""passage_ic_secs"": 21600 }
                        ],
                        ""lines"": [ ""A Ahuna Flank — rich carbon"" ]
                    }
                }"));
                ground.SelectSite("ahuna", "A");

                // 1. Pre-mining expedition quest with low stores + departing voyage blocks departure & restock
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""voyage"": { ""status"": ""departing"", ""origin"": ""ceres"", ""destination"": ""ahuna"" },
                        ""stowage"": { ""cargo_kg"": 0, ""tank_kg"": 2000, ""stores_days"": 0, ""items"": [] }
                    }
                }"));
                quests.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Surface Prospecting"",
                        ""next_room_entry"": ""room.p11_service"",
                        ""checkpoints"": [
                            { ""id"": ""scan"", ""title"": ""Scan Site"", ""instructions"": ""+tv/1 scan go"", ""checked"": false, ""live_ready"": false },
                            { ""id"": ""sound"", ""title"": ""Sound Pocket"", ""instructions"": ""+tv/1 sound go"", ""checked"": false, ""live_ready"": false },
                            { ""id"": ""mine"", ""title"": ""Mine carbon_ore"", ""instructions"": ""+tv/1 mine go"", ""checked"": false, ""live_ready"": false }
                        ]
                    }],
                    ""available"": [], ""completed"": []
                }")));
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90 }"));
                ground.BindSpaceStage(space);
                Assert.IsFalse(ground.IsUndockSiteButtonInteractable, "Departing voyage must disable Undock to Site");
                Assert.IsFalse(ground.IsQueueDepartButtonInteractable, "Departing voyage must disable Add to the plan");
                Assert.AreEqual("Under Way", ground.UndockSiteLabelSnapshot);
                StringAssert.DoesNotContain("+ship/leave", ground.QuestMiningBannerText);
                StringAssert.DoesNotContain("+market/list", ground.QuestMiningBannerText);
                Assert.IsTrue(ground.IsPlanSiteButtonInteractable, "Healthy ship may still inspect +ship/plan while departing");

                // 2. Wrecked hull disables Plan (+ship/plan), blocks DispatchPlanPassage & TriggerPlotClaim, and strips +ship/plan hints
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                ground.BindSpaceStage(space);
                Assert.IsFalse(ground.IsPlanSiteButtonInteractable, "Wrecked hull must disable Plan (+ship/plan)");
                Assert.AreEqual("Hull Wrecked", ground.PlanSiteButtonLabelSnapshot);
                StringAssert.DoesNotContain("+ship/plan", ground.QuestMiningBannerText);
                StringAssert.DoesNotContain("+ship/plan", ground.DossierTextSnapshot);
                sent.Clear();
                ground.DispatchPlanPassage();
                Assert.AreEqual(0, sent.Count, "DispatchPlanPassage must not fire when hull is wrecked");

                // 3. Mined & stowed ore ready for return: wrecked hull & active docking block quest Return banner action
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ahuna"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": { ""cargo_kg"": 2000, ""tank_kg"": 20000, ""stores_days"": 10, ""items"": [{ ""good"": ""carbon_ore"", ""qty"": 2 }] }
                    }
                }"));
                quests.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Surface Prospecting"",
                        ""next_room_entry"": ""room.p11_service"",
                        ""checkpoints"": [
                            { ""id"": ""scan"", ""title"": ""Scan Site"", ""instructions"": ""+tv/1 scan go"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""sound"", ""title"": ""Sound Pocket"", ""instructions"": ""+tv/1 sound go"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""mine"", ""title"": ""Mine carbon_ore"", ""instructions"": ""+tv/1 mine go"", ""checked"": true, ""live_ready"": true }
                        ]
                    }],
                    ""available"": [], ""completed"": []
                }")));
                ground.BindSpaceStage(space);
                Assert.IsFalse(ground.IsQuestBannerButtonInteractable, "Wrecked hull must disable quest Return button");
                Assert.AreEqual("HULL WRECKED", ground.QuestBannerButtonLabelSnapshot);
                StringAssert.DoesNotContain("+ship/plan", ground.QuestMiningBannerText);
                sent.Clear();
                Assert.IsFalse(ground.TriggerQuestBannerAction(), "TriggerQuestBannerAction must refuse +ship/plan when hull is wrecked");
                Assert.AreEqual(0, sent.Count);

                // Active 6-DOF docking also disables Plan & quest Return
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 90 }"));
                space.StartDockingWithOrders(JsonNode.Parse(@"{
                    ""active"": true, ""session_id"": ""dock.ky.1"", ""target_label"": ""Ceres Bay 1"",
                    ""start_pose"": { ""dx_mm"": 0, ""dy_mm"": 0, ""dz_mm"": 4000, ""vz_mmps"": 0 }
                }"));
                ground.BindSpaceStage(space);
                Assert.IsFalse(ground.IsPlanSiteButtonInteractable, "Active docking must disable Plan (+ship/plan)");
                Assert.AreEqual("Docking Active", ground.PlanSiteButtonLabelSnapshot);
                Assert.IsFalse(ground.IsQuestBannerButtonInteractable, "Active docking must disable quest Return button");
                Assert.AreEqual("DOCKING ACTIVE", ground.QuestBannerButtonLabelSnapshot);
                sent.Clear();
                Assert.IsFalse(ground.TriggerQuestBannerAction(), "TriggerQuestBannerAction must refuse +ship/plan during active docking");
                Assert.AreEqual(0, sent.Count);

                // Healthy non-docking restores Plan & quest Return
                space.StopDockingSession();
                ground.BindSpaceStage(space);
                Assert.IsTrue(ground.IsPlanSiteButtonInteractable);
                Assert.IsTrue(ground.IsQuestBannerButtonInteractable);
                StringAssert.StartsWith("RETURN:", ground.QuestBannerButtonLabelSnapshot);
                sent.Clear();
                Assert.IsTrue(ground.TriggerQuestBannerAction());
                Assert.AreEqual(1, sent.Count);
                StringAssert.StartsWith("+ship/plan ", sent[0]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
