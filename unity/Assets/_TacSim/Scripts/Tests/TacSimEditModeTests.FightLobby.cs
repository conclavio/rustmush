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
    /// <summary>The window of the simulator, its drills and replays.</summary>
    public sealed partial class TacSimEditModeTests
    {
        [Test]
        public void ArenaReplayAndObserverTheater_DecodesInterpolatesSpawns3DRigsAndWiresHudControls()
        {
            // 1. Decode pushed grid trigger from `SIM REPLAY <match>`
            var gridPayload = JsonNode.Parse(@"{
                ""schema"": { ""shape"": ""grid"" },
                ""match"": 42,
                ""keyframe"": { ""index"": 1 }
            }");
            Assert.IsTrue(TacSim.Arena.TacSimArenaReplayModel.TryDecodeReplayGridTrigger(gridPayload, out ulong trigMatch, out int trigKf));
            Assert.AreEqual(42UL, trigMatch);
            Assert.AreEqual(1, trigKf);

            // 2. Decode full `arena.replay` document & test smooth interpolation + shortest-arc heading turn
            var docPayload = JsonNode.Parse(@"{
                ""schema"": { ""shape"": ""replay"" },
                ""match"": 42,
                ""arena"": ""proving_ground"",
                ""cell_cm"": 1000,
                ""width"": 64,
                ""height"": 64,
                ""summary_ms"": 5000,
                ""end_ms"": 12000,
                ""outcome"": ""red"",
                ""reason"": ""elimination"",
                ""mode"": ""hold"",
                ""roster"": [
                    { ""callsign"": ""R1"", ""team"": ""red"" },
                    { ""callsign"": ""B1"", ""team"": ""blue"" }
                ],
                ""keyframes"": [
                    [0, [[10, 10, 350], [40, 40, 180]]],
                    [5000, [[20, 10, 10], [30, 40, 180]]],
                    [10000, [[24, 14, 45], [30, 40, 180]]]
                ],
                ""shots"": [
                    [4500, 0, 1, ""hit""],
                    [8000, 0, 1, ""hit""]
                ],
                ""destroyed"": [
                    [8000, 1]
                ]
            }");
            Assert.IsTrue(TacSim.Arena.TacSimArenaReplayModel.TryDecodeReplayDocument(docPayload, out var doc));
            Assert.AreEqual(42UL, doc.MatchId);
            Assert.AreEqual(2, doc.Roster.Count);
            Assert.AreEqual(3, doc.Keyframes.Count);
            Assert.AreEqual(2, doc.Shots.Count);
            Assert.AreEqual(1, doc.Destroyed.Count);

            // Halfway between t=0 (350 deg) and t=5000 (10 deg) -> x=15, heading=0 deg (shortest arc through north!)
            var mid = TacSim.Arena.TacSimArenaReplayModel.SampleInterpolatedFrame(doc, 2500f);
            Assert.IsTrue(mid.BetweenKeyframes);
            Assert.IsFalse(mid.Held);
            Assert.AreEqual(15f, mid.Units[0].Value.CellX, 0.01f);
            Assert.AreEqual(0f, mid.Units[0].Value.HeadingDeg, 0.1f);
            Assert.AreEqual(1, mid.RedAliveCount);
            Assert.AreEqual(1, mid.BlueAliveCount);
            StringAssert.Contains("Between keyframes 1 and 2", TacSim.Arena.TacSimArenaReplayModel.FormatFrameSourceLabel(doc, mid));

            // After wreck at 8000 ms, B1 is marked wrecked and BlueAliveCount drops to 0
            var afterWreck = TacSim.Arena.TacSimArenaReplayModel.SampleInterpolatedFrame(doc, 10000f);
            Assert.IsFalse(afterWreck.BetweenKeyframes);
            Assert.IsTrue(afterWreck.IsWrecked[1]);
            Assert.AreEqual(1, afterWreck.RedAliveCount);
            Assert.AreEqual(0, afterWreck.BlueAliveCount);

            // 3. OocArenaController + TacSimReplayControlsHud integration (Replay -> Keyframe Step -> Live Observer -> Clear)
            var rootGo = new UnityEngine.GameObject("ArenaReplayTheaterTest");
            try
            {
                var arenaGo = new UnityEngine.GameObject("ArenaReplayCtrl");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(null, null);

                int docSubRequests = 0;
                arena.OnRequestReplayDocumentSubscribe += () => docSubRequests++;

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                Assert.IsNotNull(hud.ReplayHud, "BuildHud must wire TacSimReplayControlsHud");
                hud.ReplayHud.BindArena(arena);

                // Pushed grid trigger enters replay mode & asks for full replay doc once
                arena.HandleReplayPanelFrame(gridPayload);
                Assert.IsTrue(arena.IsReplayModeActive);
                Assert.IsTrue(arena.IsStageVisible);
                Assert.AreEqual(1, docSubRequests);

                // Full replay document spawns 3D rigs for both teams and jumps to triggered keyframe index 1 (5000 ms)
                arena.HandleReplayPanelFrame(docPayload);
                Assert.AreEqual(5000f, arena.ReplayCursorMs, 0.1f);
                Assert.AreEqual(2, arena.ActiveReplayRigCount);
                Assert.IsNotNull(arena.SpectatorFocusTransform);

                hud.ReplayHud.RefreshView();
                Assert.IsTrue(hud.ReplayHud.IsVisible);
                Assert.AreEqual(2, hud.ReplayHud.VisibleRosterRowCount);
                StringAssert.Contains("MATCH #42", hud.ReplayHud.HeaderBannerText);
                StringAssert.Contains("[HOLD]", hud.ReplayHud.HeaderBannerText);

                // Step forward keyframe to 10000 ms & cycle focused unit to B1
                arena.StepReplayKeyframe(+1);
                Assert.AreEqual(10000f, arena.ReplayCursorMs, 0.1f);
                arena.CycleReplayFocusUnit(+1);
                Assert.AreEqual(1, arena.ReplayFocusUnitIndex);

                // Live staff `arena.observer` snapshot seamlessly replaces replay mode
                var obsPayload = JsonNode.Parse(@"{
                    ""match"": 77,
                    ""now_ms"": 18000,
                    ""tempo"": ""Brisk"",
                    ""floor_ms"": 1000,
                    ""cell_cm"": 1000,
                    ""width"": 64,
                    ""height"": 64,
                    ""in_flight"": 2,
                    ""units"": [
                        [""R1"", ""R"", 12, 14, 90, 501, ""p""],
                        [""B1"", ""B"", 38, 22, 270, 502, ""pmw""]
                    ]
                }");
                arena.HandleObserverPanelFrame(obsPayload);
                Assert.IsTrue(arena.IsLiveObserverActive);
                Assert.IsFalse(arena.IsReplayModeActive);
                Assert.AreEqual(77UL, arena.ActiveSpectatorMatchId);
                Assert.AreEqual(2, arena.ActiveReplayRigCount);
                hud.ReplayHud.RefreshView();
                StringAssert.Contains("[LIVE OBSERVER]", hud.ReplayHud.HeaderBannerText);
                StringAssert.Contains("IN FLIGHT: 2", hud.ReplayHud.HeaderBannerText);

                // `watching: false` clears live observer cleanly
                arena.HandleObserverPanelFrame(JsonNode.Parse(@"{ ""watching"": false }"));
                Assert.IsFalse(arena.IsLiveObserverActive);
                Assert.IsFalse(arena.IsStageVisible);
                hud.ReplayHud.RefreshView();
                Assert.IsFalse(hud.ReplayHud.IsVisible);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaReplayTheaterMarkersSpectatorMinimapAndOverviewScanSort_JumpsEventsFocusesBlipsAndAvoidsMinimapOverlap()
        {
            var rootGo = new UnityEngine.GameObject("Wave8PR1_ReplayAndOverviewTest");
            try
            {
                var catalog = TacSimAssetCatalog.LoadOrDefault();
                var arenaGo = new UnityEngine.GameObject("Arena");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);
                hud.ReplayHud.BindArena(arena);
                hud.Minimap.BindWorldSources(null, null, null, arena);
                hud.TacticalOverview.BindControllers(null, arena);

                // 1. Arena Tactical Overview: non-overlap shifting, ODDS sorting, and secondary SCAN action
                var scanned = new List<string>();
                var locked = new List<string>();
                hud.TacticalOverview.OnArenaContactLockClicked += locked.Add;
                hud.TacticalOverview.OnArenaContactScanClicked += scanned.Add;

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 120, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 10,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [110, 100], ""range_m"": 100, ""bearing_deg"": 90, ""facing"": ""front"", ""aspect"": ""front"", ""band"": ""close"", ""health"": ""intact"", ""odds"": [{ ""weapon"": ""main_gun"", ""percent"": 38 }] },
                        { ""designator"": ""B2"", ""class"": ""biped_mk1"", ""party"": ""B"", ""friendly"": false, ""cell"": [128, 100], ""range_m"": 280, ""bearing_deg"": 90, ""facing"": ""rear"", ""aspect"": ""rear"", ""band"": ""medium"", ""moving"": true, ""health"": ""scarred"", ""odds"": [{ ""weapon"": ""main_gun"", ""percent"": 88 }] }
                    ]
                }"));

                hud.TacticalOverview.SetAvoidMidLeftMinimap(true);
                Assert.IsTrue(hud.TacticalOverview.IsAvoidingMidLeftMinimap);
                hud.TacticalOverview.SyncOverview(TacSimActiveStage.SimulatorArena, hideForOverlay: false, forceImmediate: true);
                Assert.AreEqual("B1", hud.TacticalOverview.FirstRowId, "Default DIST sort puts nearer B1 (100m) first");

                // Toggle to ODDS sort -> B2 (88%) rises above B1 (38%)!
                hud.TacticalOverview.ToggleSortMode();
                Assert.IsTrue(hud.TacticalOverview.SortArenaByOdds);
                Assert.AreEqual("B2", hud.TacticalOverview.FirstRowId, "ODDS sort must rank higher-odds B2 (88%) first");

                // Primary row click emits LOCK; secondary row click emits SCAN!
                Assert.IsTrue(hud.TacticalOverview.ClickRowByIndex(0));
                Assert.IsTrue(hud.TacticalOverview.ClickRowSecondaryByIndex(0));
                CollectionAssert.AreEqual(new[] { "B2" }, locked);
                CollectionAssert.AreEqual(new[] { "B2" }, scanned);

                // 2. Exit live cockpit -> load 3D Replay Document with hits & wrecks
                arena.ExitArena();
                arena.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 77, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 20000, ""outcome"": ""red"", ""reason"": ""elimination"", ""mode"": ""skirmish"",
                    ""roster"": [
                        { ""callsign"": ""R1"", ""team"": ""red"" },
                        { ""callsign"": ""B1"", ""team"": ""blue"" }
                    ],
                    ""keyframes"": [
                        [0, [[16, 16, 90], [48, 48, 270]]],
                        [10000, [[24, 24, 90], [44, 44, 270]]],
                        [20000, [[32, 32, 90], [44, 44, 270]]]
                    ],
                    ""shots"": [
                        [5000, 0, 1, ""miss""],
                        [9000, 0, 1, ""hit""],
                        [14000, 0, 1, ""hit""]
                    ],
                    ""destroyed"": [
                        [15000, 1]
                    ]
                }"));
                hud.ReplayHud.RefreshView();

                Assert.IsTrue(arena.IsReplayModeActive);
                Assert.IsTrue(hud.ReplayHud.IsVisible);
                Assert.GreaterOrEqual(hud.ReplayHud.VisibleTimelineMarkerCount, 3, "Scrubber track must plot markers for hit shots and wrecks");
                Assert.IsTrue(arena.IsLockedTargetGroundRingVisible, "3D ground focus ring must highlight the followed spectator unit");

                // StepReplayToEvent jumps cleanly from 0ms -> 9000ms (first hit) -> 14000ms (second hit) -> 15000ms (wreck)!
                arena.SeekReplayMs(0f);
                hud.ReplayHud.ClickNextEventForTests();
                Assert.AreEqual(9000f, arena.ReplayCursorMs, 1f);
                hud.ReplayHud.ClickNextEventForTests();
                Assert.AreEqual(14000f, arena.ReplayCursorMs, 1f);
                hud.ReplayHud.ClickNextEventForTests();
                Assert.AreEqual(15000f, arena.ReplayCursorMs, 1f);

                // 3. Spectator Minimap renders both replay units and supports click-to-focus-camera!
                int clickedUnitIdx = -1;
                hud.Minimap.OnReplayMinimapUnitClicked += idx =>
                {
                    clickedUnitIdx = idx;
                    arena.SelectReplayFocusUnit(idx);
                };
                hud.Minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);
                Assert.AreEqual(2, hud.Minimap.LastReplayMinimapUnitCount, "Spectator minimap must plot all visible replay roster units");

                // Click B1's position on the terrain grid (44.5/W, 44.5/H) -> focuses unit index 1!
                float gridW = arena.TerrainGrid.Width * System.Math.Max(1, arena.TerrainGrid.SpanCells);
                float gridH = arena.TerrainGrid.Height * System.Math.Max(1, arena.TerrainGrid.SpanCells);
                Assert.IsTrue(hud.Minimap.HandleClickAtUv(new UnityEngine.Vector2(
                    (44.5f - arena.TerrainGrid.OriginCellX) / gridW,
                    (44.5f - arena.TerrainGrid.OriginCellY) / gridH)));
                Assert.AreEqual(1, clickedUnitIdx);
                Assert.AreEqual(1, arena.ReplayFocusUnitIndex);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaLobbyChassisSpecsQuickReplaysAndReplayTheaterControls_ParseDispatchAndStepEvents()
        {
            var rootGo = new UnityEngine.GameObject("Wave11PR2_LobbySpecsAndReplayTheaterTest");
            try
            {
                var catalog = TacSimAssetCatalog.LoadOrDefault();
                var arenaGo = new UnityEngine.GameObject("ArenaLobbyReplay");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);
                hud.ReplayHud.BindArena(arena);

                // 1. Chassis tactical spec dossier updates cleanly for all 6 official chassis
                string[] chassis = { "line_tank", "line_tank_laser", "heavy_mk1", "biped_mk1", "biped_mk2", "scout_mk1" };
                foreach (string c in chassis)
                {
                    arena.SelectedLobbyUnit = c;
                    hud.Overlays.RefreshLobbySelectionHighlights();
                    Assert.IsFalse(string.IsNullOrEmpty(hud.Overlays.LobbyChassisSpecSnapshot), $"Spec missing for {c}");
                }
                arena.SelectedLobbyUnit = "heavy_mk1";
                hud.Overlays.RefreshLobbySelectionHighlights();
                StringAssert.Contains("700", hud.Overlays.LobbyChassisSpecSnapshot);
                StringAssert.Contains("Missiles", hud.Overlays.LobbyChassisSpecSnapshot);

                arena.SelectedLobbyUnit = "biped_mk2";
                hud.Overlays.RefreshLobbySelectionHighlights();
                StringAssert.Contains("Thermal", hud.Overlays.LobbyChassisSpecSnapshot);

                // 2. Replay Theater << EVENT / EVENT >> stepping, [Q] optics button sync, and hotkeys
                arena.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 42, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 10000, ""outcome"": ""red"", ""reason"": ""elimination"", ""mode"": ""skirmish"",
                    ""roster"": [
                        { ""callsign"": ""R1"", ""team"": ""red"" },
                        { ""callsign"": ""B1"", ""team"": ""blue"" }
                    ],
                    ""keyframes"": [
                        [0, [[16, 16, 90], [48, 16, 270]]],
                        [5000, [[24, 16, 90], [40, 16, 270]]],
                        [10000, [[30, 16, 90], [38, 16, 270]]]
                    ],
                    ""shots"": [
                        [1500, 0, 1, ""hit""],
                        [6500, 1, 0, ""hit""]
                    ],
                    ""destroyed"": [
                        [8500, 1]
                    ]
                }"));
                hud.ReplayHud.RefreshView();

                // Step forward across events 1500 -> 6500 -> 8500, then backward via << EVENT to 6500 -> 1500
                arena.SeekReplayMs(0f);
                hud.ReplayHud.ClickNextEventForTests();
                Assert.AreEqual(1500f, arena.ReplayCursorMs, 1f);
                hud.ReplayHud.ClickNextEventForTests();
                Assert.AreEqual(6500f, arena.ReplayCursorMs, 1f);
                hud.ReplayHud.ClickNextEventForTests();
                Assert.AreEqual(8500f, arena.ReplayCursorMs, 1f);
                hud.ReplayHud.ClickPrevEventForTests();
                Assert.AreEqual(6500f, arena.ReplayCursorMs, 1f);

                // Hotkeys: [[] steps prev event, [Q] requests optics zoom, [Tab] cycles focused unit
                int opticsRequested = 0;
                arena.OnCycleOpticsZoomRequested += () => opticsRequested++;
                Assert.IsTrue(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.LeftBracket));
                Assert.AreEqual(1500f, arena.ReplayCursorMs, 1f);
                Assert.IsTrue(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.Q));
                Assert.AreEqual(1, opticsRequested);
                Assert.IsTrue(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.Tab));
                Assert.AreEqual(1, arena.ReplayFocusUnitIndex);

                hud.ReplayHud.UpdateOpticsButton(2);
                StringAssert.Contains("4x", hud.ReplayHud.ReplayOpticsButtonSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaReplayRosterCombatStatsHotkeysAnd3DSpectatorBrackets_TrackAndFocusUnits()
        {
            var rootGo = new UnityEngine.GameObject("Wave14PR2_ReplayRosterStatsAnd3DBracketsTest");
            try
            {
                var camGo = new UnityEngine.GameObject("ReplayCam", typeof(UnityEngine.Camera));
                camGo.transform.SetParent(rootGo.transform, false);
                var cam = camGo.GetComponent<UnityEngine.Camera>();

                var arenaGo = new UnityEngine.GameObject("ArenaReplayStats");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.ReplayHud.BindArena(arena);
                hud.TacticalBrackets.BindControllers(null, arena);

                arena.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 210, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 10000, ""outcome"": ""red"", ""reason"": ""elimination"", ""mode"": ""skirmish"",
                    ""roster"": [
                        { ""callsign"": ""R1"", ""team"": ""red"" },
                        { ""callsign"": ""B1"", ""team"": ""blue"" },
                        { ""callsign"": ""R2"", ""team"": ""red"" }
                    ],
                    ""keyframes"": [
                        [0, [[16, 16, 90], [48, 16, 270], [16, 32, 90]]],
                        [5000, [[24, 16, 90], [40, 16, 270], [24, 32, 90]]],
                        [10000, [[30, 16, 90], [38, 16, 270], [30, 32, 90]]]
                    ],
                    ""shots"": [
                        [1500, 0, 1, ""hit""],
                        [3000, 0, 1, ""miss""],
                        [6000, 0, 1, ""hit""]
                    ],
                    ""best_unit"": 0, ""score_text"": { ""units"": [""2/3 shots hit (66%), 1 kill"", ""no shots"", ""no shots""], ""red"": ""Red: r"", ""blue"": ""Blue: b"", ""best"": ""Top Gun: R1, 2/3 shots hit (66%), 1 kill"", ""report"": ""Match 210: red won (blue eliminated)."" },
                    ""destroyed"": [
                        [6000, 1]
                    ]
                }"));

                // 1. The score is the server's and the whole match's, wherever the playback stands
                foreach (float at in new[] { 0f, 7000f })
                {
                    arena.SeekReplayMs(at);
                    hud.ReplayHud.RefreshView();
                    StringAssert.Contains("2/3 shots hit (66%), 1 kill", hud.ReplayHud.GetRosterRowSnapshotForTests(0));
                    Assert.AreEqual("Top Gun: R1, 2/3 shots hit (66%), 1 kill", hud.ReplayHud.TopGunSummarySnapshot);
                    StringAssert.Contains("Top Gun: R1", hud.ReplayHud.ReplayStatsSnapshot);
                    Assert.AreEqual("FOCUS: R1 · 2/3 shots hit (66%), 1 kill", hud.ReplayHud.FocusUnitSummarySnapshot);
                }
                StringAssert.Contains("FOCUS: R1", hud.ReplayHud.ReplayStatsSnapshot);
                // Wave CF: 1-click Copy AAR formats shareable match after-action report
                Assert.IsTrue(hud.ReplayHud.ClickCopyAarForTests());
                Assert.AreEqual("Match 210: red won (blue eliminated).", hud.ReplayHud.LastCopiedAarSummary);

                // 2. [2] jumps camera directly to roster index 1 (B1); [R] rewinds replay to 0ms and resumes playing
                Assert.IsTrue(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.Alpha2));
                Assert.AreEqual(1, arena.ReplayFocusUnitIndex);
                arena.ReplayPlaying = false;
                Assert.IsTrue(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.R));
                Assert.AreEqual(0f, arena.ReplayCursorMs, 0.5f);
                Assert.IsTrue(arena.ReplayPlaying, "[R] hotkey must restart replay playback from 0:00");

                // 3. 3D Spectator Brackets hide live cockpit widgets and project clickable [CAM] + unit brackets
                arena.SelectReplayFocusUnit(0);
                hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam, hideForOverlay: false);
                Assert.IsFalse(hud.TacticalBrackets.IsArenaArmorSchematicVisible, "Live armor schematic must hide during Replay Theater");
                Assert.IsFalse(hud.TacticalBrackets.IsArenaCompassVisible, "Live compass tape must hide during Replay Theater");
                Assert.AreEqual(3, hud.TacticalBrackets.ActiveBracketCount, "All 3 active replay rigs must project clickable 3D brackets");
                StringAssert.Contains("[CAM]", hud.TacticalBrackets.GetActiveBracketTagSnapshot(0));
                StringAssert.Contains("R1", hud.TacticalBrackets.GetActiveBracketTagSnapshot(0));

                int clickedRosterIdx = -1;
                hud.TacticalBrackets.OnReplayBracketClicked += idx => clickedRosterIdx = idx;
                Assert.IsTrue(hud.TacticalBrackets.ClickBracketForTests(2));
                Assert.AreEqual(2, clickedRosterIdx, "Clicking 3D replay bracket for R2 must emit roster index 2");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaLobbyQuickMatchPresetsAndCombatAudioPreview_EmitVerbsAndSynthesize()
        {
            var rootGo = new UnityEngine.GameObject("Wave19PR1_LobbyPresetsAndCombatAudioPreviewTest");
            try
            {
                var arenaGo = new UnityEngine.GameObject("ArenaLobbyPresetsCtrl");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var audio = rootGo.AddComponent<TacSimAudioSynthesizer>();
                audio.InitializeAudioGraph();

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);
                hud.DisplayOptions.BindSubsystems(audio, null);

                // 1. A lobby preset sends the mode and then the AI fill (B-318), and updates the checklist
                var cmds = new List<string>();
                hud.Overlays.OnCommandRequested += cmds.Add;
                hud.Overlays.ShowArenaLobbyModal(true);

                hud.Overlays.ApplyLobbyQuickPreset(1, "skirmish");
                Assert.AreEqual(1, arena.SelectedLobbyAiCount);
                Assert.AreEqual("skirmish", arena.SelectedLobbyMode);
                StringAssert.Contains("1v1", hud.Overlays.LobbySummarySnapshot);
                StringAssert.Contains("CHECKLIST:", hud.Overlays.LobbySummarySnapshot);

                hud.Overlays.ApplyLobbyQuickPreset(4, "skirmish");
                Assert.AreEqual(4, arena.SelectedLobbyAiCount);

                hud.Overlays.ApplyLobbyQuickPreset(6, "hold");
                Assert.AreEqual(6, arena.SelectedLobbyAiCount);
                Assert.AreEqual("hold", arena.SelectedLobbyMode);
                StringAssert.Contains("6v6", hud.Overlays.LobbySummarySnapshot);
                StringAssert.Contains("HOLD", hud.Overlays.LobbySummarySnapshot);

                CollectionAssert.AreEqual(
                    new[] { "sim mode skirmish", "sim ai 1", "sim mode skirmish", "sim ai 4", "sim mode hold", "sim ai 6" },
                    cmds);

                // 2. [Esc] Audio Mixer `TEST HIT/KILL` preview alternates hit-confirm tick and kill-confirm chord cleanly
                Assert.AreEqual(11, audio.AllocatedClipCount, "Audio graph starts with 11 baseline clips before combat preview");
                Assert.AreEqual("hit_tick", hud.DisplayOptions.TriggerCombatSfxPreview());
                Assert.AreEqual("hit_tick", hud.DisplayOptions.LastAudioPreviewKind);
                Assert.AreEqual(12, audio.AllocatedClipCount, "First combat preview must lazy-allocate HitConfirmTick");

                Assert.AreEqual("kill_chord", hud.DisplayOptions.TriggerCombatSfxPreview());
                Assert.AreEqual("kill_chord", hud.DisplayOptions.LastAudioPreviewKind);
                Assert.AreEqual(13, audio.AllocatedClipCount, "Second combat preview must lazy-allocate KillConfirmChord");

                audio.DisposeClips();
                Assert.AreEqual(0, audio.AllocatedClipCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaReplayTeamRosterFilterAndClickableEventFeedSeek_FilterAndJump()
        {
            var rootGo = new UnityEngine.GameObject("Wave19PR2_ReplayTeamFilterAndSeekFeedTest");
            try
            {
                var arenaGo = new UnityEngine.GameObject("ArenaReplayFilterCtrl");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.ReplayHud.BindArena(arena);

                arena.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 509, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 12000, ""outcome"": ""red"", ""reason"": ""elimination"", ""mode"": ""skirmish"",
                    ""roster"": [
                        { ""callsign"": ""R1"", ""team"": ""red"" },
                        { ""callsign"": ""R2"", ""team"": ""red"" },
                        { ""callsign"": ""B1"", ""team"": ""blue"" },
                        { ""callsign"": ""B2"", ""team"": ""blue"" }
                    ],
                    ""keyframes"": [
                        [0, [[10, 10, 90], [10, 14, 90], [42, 10, 270], [42, 14, 270]]],
                        [12000, [[18, 10, 90], [18, 14, 90], [36, 10, 270], [36, 14, 270]]]
                    ],
                    ""shots"": [
                        [2500, 0, 2, ""hit""],
                        [5000, 2, 0, ""miss""],
                        [8000, 1, 3, ""hit""]
                    ],
                    ""best_unit"": 1, ""score_text"": { ""units"": [], ""red"": ""Red: r"", ""blue"": ""Blue: b"", ""best"": ""Top Gun: R2, x"", ""report"": ""The report."" },
                    ""destroyed"": [
                        [9500, 3]
                    ]
                }"));
                arena.SeekReplayMs(11000f);
                hud.ReplayHud.RefreshView();

                // 1. Roster team filter toggles cleanly between ALL (4), RED (2), and BLUE (2)
                Assert.AreEqual(TacSim.UI.ReplayRosterTeamFilter.All, hud.ReplayHud.ActiveRosterTeamFilter);
                Assert.AreEqual(4, hud.ReplayHud.VisibleRosterRowCount);
                // Wave CW: Team filter buttons surface live unit counts
                Assert.AreEqual("ALL (4)", hud.ReplayHud.GetTeamFilterButtonLabelForTests(0));
                Assert.AreEqual("RED (2)", hud.ReplayHud.GetTeamFilterButtonLabelForTests(1));
                Assert.AreEqual("BLUE (2)", hud.ReplayHud.GetTeamFilterButtonLabelForTests(2));

                hud.ReplayHud.SetRosterTeamFilter(TacSim.UI.ReplayRosterTeamFilter.Red);
                Assert.AreEqual(2, hud.ReplayHud.VisibleRosterRowCount);
                StringAssert.Contains("R1", hud.ReplayHud.GetRosterRowSnapshotForTests(0));
                StringAssert.Contains("R2", hud.ReplayHud.GetRosterRowSnapshotForTests(1));

                hud.ReplayHud.SetRosterTeamFilter(TacSim.UI.ReplayRosterTeamFilter.Blue);
                Assert.AreEqual(2, hud.ReplayHud.VisibleRosterRowCount);
                StringAssert.Contains("B1", hud.ReplayHud.GetRosterRowSnapshotForTests(0));
                StringAssert.Contains("B2", hud.ReplayHud.GetRosterRowSnapshotForTests(1));

                hud.ReplayHud.SetRosterTeamFilter(TacSim.UI.ReplayRosterTeamFilter.All);
                Assert.AreEqual(4, hud.ReplayHud.VisibleRosterRowCount);

                // 2. Clickable timeline event feed lists recent wreck + shots newest-first and seeks cursor directly on click
                Assert.AreEqual(4, hud.ReplayHud.VisibleClickableEventRowCount, "Expected 1 wreck + 3 shots as clickable rows");
                Assert.AreEqual("EV: ALL (4)", hud.ReplayHud.EventFilterButtonSnapshot, "Wave CL: event filter button must surface matching event count");
                // Wave CS: 1-click Follow Top Gun button shows MVP callsign and snaps focus to Top Gun unit
                Assert.AreEqual("MVP: R2", hud.ReplayHud.TopGunButtonSnapshot);
                arena.SelectReplayFocusUnit(2);
                Assert.IsTrue(hud.ReplayHud.ClickFocusTopGunForTests());
                Assert.AreEqual(1, arena.ReplayFocusUnitIndex, "Clicking TOP GUN must focus MVP unit R2 (index 1)");
                arena.SelectReplayFocusUnit(0);
                hud.ReplayHud.RefreshView();
                StringAssert.Contains("B2", hud.ReplayHud.GetClickableEventRowLabelForTests(0));
                StringAssert.Contains("WRECKED", hud.ReplayHud.GetClickableEventRowLabelForTests(0));
                StringAssert.Contains("R1", hud.ReplayHud.GetClickableEventRowLabelForTests(3));

                // Click oldest shot row (index 3 -> 2500ms) jumps cursor straight to 2500ms and pauses
                arena.ReplayPlaying = true;
                Assert.IsTrue(hud.ReplayHud.ClickEventFeedRowForTests(3));
                Assert.AreEqual(2500f, arena.ReplayCursorMs, 1f, "Clicking event row must jump ReplayCursorMs directly to event timestamp");
                Assert.IsFalse(arena.ReplayPlaying, "Direct click-to-seek on event feed should pause for inspection");
                Assert.AreEqual(1, hud.ReplayHud.VisibleClickableEventRowCount, "At 2500ms only the first shot is in the visible feed");
                // Wave CR: Replay clock readout includes live completion percentage
                StringAssert.Contains("%)", hud.ReplayHud.ClockText, "Replay clock readout must include completion percentage");
                // Wave DC: 1-click WRECK >> button & W hotkey jump directly to next wreck timestamp
                arena.SeekReplayMs(0f);
                arena.ReplayPlaying = true;
                Assert.IsTrue(hud.ReplayHud.ClickNextWreckForTests());
                Assert.IsFalse(arena.ReplayPlaying);
                Assert.AreEqual(9500f, arena.ReplayCursorMs, 1f);
                arena.SeekReplayMs(0f);
                Assert.IsTrue(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.W));
                Assert.AreEqual(9500f, arena.ReplayCursorMs, 1f);

                // Wave CZ: 1-click END jump pauses playback and seeks straight to match end (100%)
                arena.ReplayPlaying = true;
                Assert.IsTrue(hud.ReplayHud.ClickJumpToEndForTests());
                Assert.IsFalse(arena.ReplayPlaying);
                Assert.AreEqual(12000f, arena.ReplayCursorMs, 1f);
                StringAssert.Contains("(100%)", hud.ReplayHud.ClockText);
                // Wave DI: 1-click << WRECK jumps backwards from match end directly to previous wreck (9500ms)
                Assert.IsTrue(hud.ReplayHud.ClickPrevWreckForTests());
                Assert.AreEqual(9500f, arena.ReplayCursorMs, 1f);
                // Wave DM: Replay clock readout includes active keyframe counter (`KF X/N`)
                StringAssert.Contains("KF ", hud.ReplayHud.ClockText);
                // Wave DN: Replay focus summary appends [WRECKED] when focused unit is destroyed at current cursor
                arena.SelectReplayFocusUnit(arena.ActiveReplayDoc.Destroyed[0].RosterIndex);
                hud.ReplayHud.RefreshView();
                StringAssert.Contains("[WRECKED]", hud.ReplayHud.FocusUnitSummarySnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave196_OnboardEngineeringSimulatorBayAndAsyncTournaments()
        {
            var rootGo = new UnityEngine.GameObject("Wave196ShipSimTestRoot");
            try
            {
                // 1. ShipInteriorController builds 2 Engineering Combat Sim Pods + interactive Tactical Sim Console
                var shipGo = new UnityEngine.GameObject("ShipInteriorWave196");
                shipGo.transform.SetParent(rootGo.transform, false);
                var ship = shipGo.AddComponent<TacSim.World.ShipInteriorController>();
                ship.BuildInterior(null, "tacsim.unit.dray");

                int simPodCount = 0;
                bool foundSimConsole = false;
                int shipSimInteractables = 0;
                foreach (var tr in shipGo.GetComponentsInChildren<UnityEngine.Transform>(true))
                {
                    if (tr.name.StartsWith("ShipSimPod_", System.StringComparison.Ordinal)) simPodCount++;
                    if (tr.name == "ShipSimBayConsole") foundSimConsole = true;
                }
                foreach (var wi in shipGo.GetComponentsInChildren<TacSim.World.WorldInteractable>(true))
                {
                    if (wi.commandOrKey == "desk:ship_sim") shipSimInteractables++;
                }
                Assert.AreEqual(2, simPodCount, "Engineering must contain two 3D combat simulator pods");
                Assert.IsTrue(foundSimConsole, "Engineering must contain the interactive ShipSimBayConsole");
                Assert.AreEqual(3, shipSimInteractables, "Both sim pods and the bay console must emit desk:ship_sim");

                // 2. MushRoomView parses Engineering ship-sim ambient fields
                var roomJson = JsonNode.Parse(
                    "{\"id\":\"#42\",\"name\":\"Engineering\",\"desc\":\"Drive room\",\"ambient\":{\"tacsim\":{" +
                    "\"mode\":\"interior\",\"hull_id\":\"#10\",\"hull_name\":\"Phoenix\",\"mark\":\"FPC-D-0401\"," +
                    "\"unit\":\"tacsim.unit.dray\",\"class\":\"Dray\",\"room\":\"engineering\",\"docked\":false," +
                    "\"has_ship_sim\":true,\"rig_name\":\"Stickney Commercial Defense Rig\",\"max_pods\":2,\"relay_delay_s\":222}}}");
                var rv = MushProtocol.ParseRoomView(roomJson);
                Assert.IsNotNull(rv?.TacSim);
                Assert.IsTrue(rv.TacSim.HasShipSim);
                Assert.AreEqual("Stickney Commercial Defense Rig", rv.TacSim.ShipSimRigName);
                Assert.AreEqual(2, rv.TacSim.ShipSimMaxPods);
                Assert.AreEqual(222, rv.TacSim.ShipSimRelayDelaySeconds);

                // 3. Engineering context action bar exposes Combat Sim Bay + Drill + Leaderboard
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var arenaGo = new UnityEngine.GameObject("ArenaStageWave196");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                hud.Overlays.BindControllers(null, arena, null);

                hud.RefreshContextualQuickActions("interior:engineering", false);
                Assert.AreEqual("Ship Deck", hud.ActiveActionBarContext);

                // 4. Onboard Ship Sim Modal displays hull rig header, light-delay relay banner, leaderboard & dispatches drills
                arena.IsShipSimBay = true;
                arena.ShipSimRigName = "Stickney Commercial Defense Rig";
                arena.ShipSimHullName = "Phoenix";
                arena.ShipSimMaxPods = 2;
                arena.ShipSimMaxAi = 3;
                arena.ShipSimRelayDelaySeconds = 222;
                arena.ShipSimRelaySummary = "Under way — ~222 IC s one-way light delay to relay; pods run hull-isolated, tournament scores sync async";
                arena.TournamentDrills.Add(new TacSim.Net.TacSimTournamentDrill
                {
                    Id = "gunnery",
                    Title = "Belt Gunnery Qualification",
                    MyBestScore = 9850,
                    MyBestRank = 1,
                    Leaderboard = new System.Collections.Generic.List<TacSim.Net.TacSimTournamentRow>
                    {
                        new TacSim.Net.TacSimTournamentRow { Rank = 1, PilotName = "Ada", Score = 9850, HullName = "Phoenix" }
                    }
                });

                hud.Overlays.ShowArenaLobbyModal(true);
                Assert.IsTrue(hud.Overlays.IsArenaLobbyModalOpen);
                StringAssert.Contains("STICKNEY COMMERCIAL DEFENSE RIG", hud.Overlays.LobbyTitleSnapshot);
                StringAssert.Contains("222 IC s", hud.Overlays.LobbyRelaySnapshot);
                StringAssert.Contains("GUNNERY", hud.Overlays.LobbyTournamentSnapshot);
                StringAssert.Contains("9850", hud.Overlays.LobbyTournamentSnapshot);

                string sentCmd = null;
                hud.Overlays.OnCommandRequested += c => sentCmd = c;
                hud.Overlays.LaunchTournamentDrillForTests("gunnery");
                Assert.AreEqual("sim drill gunnery", sentCmd, "Clicking a tournament drill must dispatch `sim drill <id>`");
                Assert.IsFalse(hud.Overlays.IsArenaLobbyModalOpen, "Launching a tournament drill must close the lobby modal");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave197_OnboardSimCockpitDrillBannerAndLeaderboardTabs_ParseTelemetryAndFilterDrills()
        {
            var rootGo = new UnityEngine.GameObject("Wave197_OnboardSimTelemetryAndLeaderboardTest");
            try
            {
                var arenaGo = new UnityEngine.GameObject("ArenaWave197");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);

                // 1. Live `arena.cockpit` frame carrying `ship_sim` activates Onboard Drill & Transit Telemetry Banner
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 281474976710657, ""seated"": true, ""t_ms"": 72000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 12,
                    ""ship_sim"": {
                        ""rig_name"": ""Stickney Commercial Defense Rig"",
                        ""hull_name"": ""Phoenix"",
                        ""active_drill"": ""gunnery"",
                        ""drill_title"": ""Belt Gunnery Qualification"",
                        ""target_s"": 180,
                        ""my_best_score"": 10400,
                        ""my_best_rank"": 1,
                        ""relay_delay_s"": 222,
                        ""docked"": false, ""berth_state"": ""under_way"",
                        ""voyage_dest"": ""Stickney Yards"",
                        ""voyage_eta_s"": 750,
                        ""voyage_pct"": 64
                    }
                }"));
                hud.Overlays.RefreshArenaHud();

                Assert.IsTrue(arena.State.IsShipSimPod, "ship_sim payload must mark cockpit as onboard ship sim pod");
                Assert.AreEqual("gunnery", arena.State.ActiveDrillId);
                Assert.AreEqual(64, arena.State.ShipSimVoyageProgressPct);
                Assert.IsTrue(hud.Overlays.IsShipSimDrillBannerVisible, "Onboard Drill & Transit banner must show during ship sim pod session");
                StringAssert.Contains("Belt Gunnery Qualification", hud.Overlays.ShipSimDrillBannerSnapshot);
                StringAssert.Contains("3:00", hud.Overlays.ShipSimDrillBannerSnapshot);
                StringAssert.Contains("Stickney Yards", hud.Overlays.ShipSimDrillBannerSnapshot);
                StringAssert.Contains("64%", hud.Overlays.ShipSimDrillBannerSnapshot);
                StringAssert.Contains("+222s lag", hud.Overlays.ShipSimDrillBannerSnapshot);
                StringAssert.Contains("PB #1 (10400)", hud.Overlays.ShipSimDrillBannerSnapshot);

                // 2. Non-ship-sim cockpit frame hides the Onboard Drill & Transit banner cleanly
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 42, ""seated"": true, ""t_ms"": 15000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 0
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(arena.State.IsShipSimPod);
                Assert.IsFalse(hud.Overlays.IsShipSimDrillBannerVisible, "OOC/field cockpit frame must hide ship sim drill banner");

                // 3. Filterable Async Tournament Leaderboard tabs switch between ALL summary and specific drill rankings
                arena.TournamentDrills.Clear();
                arena.TournamentDrills.Add(new TacSim.Net.TacSimTournamentDrill
                {
                    Id = "gunnery",
                    Title = "Belt Gunnery Qualification",
                    TargetSeconds = 180,
                    MyBestScore = 10400,
                    MyBestRank = 1,
                    Leaderboard = new System.Collections.Generic.List<TacSim.Net.TacSimTournamentRow>
                    {
                        new TacSim.Net.TacSimTournamentRow { Rank = 1, PilotName = "Ada", HullName = "Phoenix", Score = 10400, ElapsedMs = 68000, Digest = "abcdef012345", RelayDelaySeconds = 222 },
                        new TacSim.Net.TacSimTournamentRow { Rank = 2, PilotName = "Bo", HullName = "Vanguard", Score = 9600, ElapsedMs = 82000, Digest = "998877665544", RelayDelaySeconds = 0 }
                    }
                });
                arena.TournamentDrills.Add(new TacSim.Net.TacSimTournamentDrill
                {
                    Id = "gauntlet",
                    Title = "Scout Screen Skirmish",
                    TargetSeconds = 240
                });

                hud.Overlays.SelectTournamentLeaderboardFilter(string.Empty);
                StringAssert.Contains("GUNNERY", hud.Overlays.TournamentLeaderboardSnapshot);
                StringAssert.Contains("GAUNTLET", hud.Overlays.TournamentLeaderboardSnapshot);

                hud.Overlays.SelectTournamentLeaderboardFilter("gunnery");
                Assert.AreEqual("gunnery", hud.Overlays.SelectedTournamentFilter);
                StringAssert.Contains("BELT GUNNERY QUALIFICATION", hud.Overlays.TournamentLeaderboardSnapshot);
                StringAssert.Contains("#1", hud.Overlays.TournamentLeaderboardSnapshot);
                StringAssert.Contains("Ada", hud.Overlays.TournamentLeaderboardSnapshot);
                StringAssert.Contains("#2", hud.Overlays.TournamentLeaderboardSnapshot);
                StringAssert.Contains("Bo", hud.Overlays.TournamentLeaderboardSnapshot);
                StringAssert.Contains("abcdef012345", hud.Overlays.TournamentLeaderboardSnapshot);
                StringAssert.Contains("+222s lag", hud.Overlays.TournamentLeaderboardSnapshot);
                StringAssert.Contains("port LAN", hud.Overlays.TournamentLeaderboardSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave200_ShipSimDebriefCardPersonalBestAndRematchNextDrill_RenderAndDispatchCleanly()
        {
            var rootGo = new UnityEngine.GameObject("Wave200_SimDebriefTest");
            try
            {
                var arenaGo = new UnityEngine.GameObject("ArenaCtrlWave200");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.IsShipSimBay = true;

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);

                var sent = new System.Collections.Generic.List<string>();
                hud.Overlays.OnCommandRequested += c => sent.Add(c);

                // 1. Parse `last_debrief` wire payload into TacSimShipSimDebrief
                var parsed = TacSim.Net.TacSimShipSimDebrief.TryParse(JsonNode.Parse(@"{
                    ""match_id"": 9001,
                    ""drill_id"": ""gunnery"",
                    ""drill_title"": ""Belt Gunnery Qualification"",
                    ""outcome"": ""win"",
                    ""score"": 10950,
                    ""elapsed_ms"": 62000,
                    ""kills"": 3,
                    ""hits"": 9,
                    ""shots"": 10,
                    ""integrity_pct"": 96,
                    ""rank"": 1,
                    ""is_new_pb"": true,
                    ""previous_best_score"": 10400,
                    ""digest"": ""abcdef012345"",
                    ""relay_delay_s"": 222,
                    ""next_drill_id"": ""gauntlet"",
                    ""next_drill_title"": ""Scout Screen Skirmish"",
                    ""finished_at_s"": 1700000000
                }"));
                Assert.IsNotNull(parsed);
                Assert.AreEqual(9001UL, parsed.MatchId);
                Assert.AreEqual(90, parsed.AccuracyPct);
                Assert.IsTrue(parsed.IsNewPb);

                arena.LastShipSimDebrief = parsed;
                hud.Overlays.ShowArenaLobbyModal(true);

                Assert.IsTrue(hud.Overlays.IsShipSimDebriefVisible, "Onboard ship sim bay must show Wave 200 debrief card");
                StringAssert.Contains("NEW PERSONAL BEST #1 (+550 pts)", hud.Overlays.ShipSimDebriefSnapshot);
                StringAssert.Contains("10950 pts", hud.Overlays.ShipSimDebriefSnapshot);
                StringAssert.Contains("9/10 hits (90%)", hud.Overlays.ShipSimDebriefSnapshot);
                StringAssert.Contains("96% hull", hud.Overlays.ShipSimDebriefSnapshot);
                StringAssert.Contains("abcdef012345", hud.Overlays.ShipSimDebriefSnapshot);
                StringAssert.Contains("+222s lag", hud.Overlays.ShipSimDebriefSnapshot);

                // 2. 1-click Re-fly and Next Drill buttons dispatch exact drill slugs and close modal
                hud.Overlays.ClickDebriefReflyForTests();
                Assert.IsTrue(sent.Contains("sim drill gunnery"));
                Assert.IsFalse(hud.Overlays.IsArenaLobbyModalOpen);

                hud.Overlays.ShowArenaLobbyModal(true);
                hud.Overlays.ClickDebriefNextDrillForTests();
                Assert.IsTrue(sent.Contains("sim drill gauntlet"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave204_ShipSimDrillMedalsAndLiveGhostPaceTelemetry_DecodeAndRenderCleanly()
        {
            var rootGo = new UnityEngine.GameObject("Wave204_SimMedalsAndGhostPaceTest");
            try
            {
                var arenaGo = new UnityEngine.GameObject("ArenaWave204");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);

                // 1. Live cockpit frame decodes #1 Ghost pace target & medal badge
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 501,
                    ""seated"": true,
                    ""t_ms"": 44000,
                    ""unit_type"": ""tacsim.unit.line_tank"",
                    ""mode"": ""skirmish"",
                    ""callsign"": ""R1"",
                    ""party"": ""R"",
                    ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 12,
                    ""ship_sim"": {
                        ""rig_name"": ""Stickney Commercial Defense Rig"",
                        ""hull_name"": ""Phoenix"",
                        ""active_drill"": ""gunnery"",
                        ""drill_title"": ""Belt Gunnery Qualification"",
                        ""target_s"": 180,
                        ""my_best_score"": 9400,
                        ""my_best_rank"": 2,
                        ""my_best_medal"": ""Gold"",
                        ""leader_pilot"": ""Vega"",
                        ""leader_score"": 11100,
                        ""leader_elapsed_s"": 58,
                        ""pace_target_label"": ""#1 Ghost"",
                        ""pace_target_score"": 11100,
                        ""pace_target_s"": 58,
                        ""relay_delay_s"": 222,
                        ""docked"": false, ""berth_state"": ""under_way"",
                        ""voyage_dest"": ""Stickney Yards"",
                        ""voyage_pct"": 42
                    }
                }"));
                Assert.AreEqual("Gold", arena.State.DrillMyBestMedal);
                Assert.AreEqual("#1 Ghost", arena.State.DrillPaceTargetLabel);
                Assert.AreEqual(58, arena.State.DrillPaceTargetSeconds);

                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("[Gold]", hud.Overlays.ShipSimDrillBannerSnapshot);
                StringAssert.Contains("Pace +14s vs #1 Ghost 0:58", hud.Overlays.ShipSimDrillBannerSnapshot);

                // 2. Post-drill debrief decodes Medal + NextMedal gap and renders in LobbyShipSimDebriefBox
                arena.LastShipSimDebrief = TacSimShipSimDebrief.TryParse(JsonNode.Parse(@"{
                    ""match_id"": 501,
                    ""drill_id"": ""gunnery"",
                    ""drill_title"": ""Belt Gunnery Qualification"",
                    ""outcome"": ""win"",
                    ""score"": 9850,
                    ""medal"": ""Gold"",
                    ""next_medal"": ""Ace"",
                    ""next_medal_score"": 10500,
                    ""elapsed_ms"": 64000,
                    ""kills"": 3,
                    ""hits"": 9,
                    ""shots"": 10,
                    ""integrity_pct"": 94,
                    ""rank"": 2,
                    ""is_new_pb"": true,
                    ""previous_best_score"": 9400,
                    ""digest"": ""aa11bb22cc33"",
                    ""relay_delay_s"": 222,
                    ""next_drill_id"": ""gauntlet"",
                    ""next_drill_title"": ""Scout Screen Skirmish""
                }"));
                arena.IsShipSimBay = true;
                arena.ShipSimHullName = "Phoenix";
                hud.Overlays.ShowArenaLobbyModal(true);
                Assert.IsTrue(hud.Overlays.IsShipSimDebriefVisible);
                StringAssert.Contains("[Gold]", hud.Overlays.ShipSimDebriefSnapshot);
                StringAssert.Contains("+650 to Ace", hud.Overlays.ShipSimDebriefSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave205_ShipSimCareerMedalCabinet_PicksUnclearedThenLowestMedal_LaunchesRecommendedAndSurfacesInPilotDossier()
        {
            var rootGo = new UnityEngine.GameObject("Wave205_SimCareerCabinetTest");
            try
            {
                var arenaGo = new UnityEngine.GameObject("ArenaWave205");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);

                var dispatched = new System.Collections.Generic.List<string>();
                hud.Overlays.OnCommandRequested += cmd => dispatched.Add(cmd);

                // 1. Mixed progress: 1 Ace, 1 Gold, 1 Uncleared -> recommends first uncleared drill
                arena.IsShipSimBay = true;
                arena.ShipSimHullName = "Phoenix";
                arena.TournamentDrills.Clear();
                arena.TournamentDrills.Add(new TacSimTournamentDrill { Id = "gunnery", Title = "Belt Gunnery Qualification", MyBestScore = 10850, MyBestRank = 1, MyBestMedal = "Ace" });
                arena.TournamentDrills.Add(new TacSimTournamentDrill { Id = "gauntlet", Title = "Scout Screen Skirmish", MyBestScore = 9400, MyBestRank = 2, MyBestMedal = "Gold" });
                arena.TournamentDrills.Add(new TacSimTournamentDrill { Id = "ford_hold", Title = "Hold the Crossing", MyBestScore = 0, MyBestRank = 0, MyBestMedal = "None" });

                hud.Overlays.ShowArenaLobbyModal(true);
                Assert.IsTrue(hud.Overlays.IsLobbyCareerBarVisible);
                StringAssert.Contains("2/3 Cleared", hud.Overlays.LobbyCareerSnapshot);
                StringAssert.Contains("1 Ace", hud.Overlays.LobbyCareerSnapshot);
                StringAssert.Contains("1 Gold", hud.Overlays.LobbyCareerSnapshot);
                StringAssert.Contains("20250 pts", hud.Overlays.LobbyCareerSnapshot);
                Assert.AreEqual("Launch Next: Hold the Crossing", hud.Overlays.LobbyRecommendedDrillLabel);

                hud.Overlays.ClickRecommendedDrillForTests();
                Assert.AreEqual(1, dispatched.Count);
                Assert.AreEqual("sim drill ford_hold", dispatched[0]);

                // 2. All drills cleared, ford_hold at Silver -> recommends Chase Gold: Hold the Crossing
                arena.TournamentDrills[2].MyBestScore = 8100;
                arena.TournamentDrills[2].MyBestRank = 4;
                arena.TournamentDrills[2].MyBestMedal = "Silver";
                hud.Overlays.ShowArenaLobbyModal(true);
                StringAssert.Contains("3/3 Cleared", hud.Overlays.LobbyCareerSnapshot);
                StringAssert.Contains("1 Silver", hud.Overlays.LobbyCareerSnapshot);
                Assert.AreEqual("Chase Gold: Hold the Crossing", hud.Overlays.LobbyRecommendedDrillLabel);

                // 3. Pilot Character Sheet surfaces SIMULATOR HONORS with career tally + next recommendation
                hud.CharacterSheet.BindSources(null, null, null, arena);
                hud.CharacterSheet.SetOpen(true);
                StringAssert.Contains("SIMULATOR HONORS:", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.Contains("3/3 Cleared", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.Contains("Chase Gold: Hold the Crossing", hud.CharacterSheet.PilotSummarySnapshot);
                // The simulator center refuses drills, so the sheet names none there (B-471).
                arena.IsShipSimBay = false;
                hud.CharacterSheet.SetOpen(false);
                hud.CharacterSheet.SetOpen(true);
                StringAssert.Contains("3/3 Cleared", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.DoesNotContain("Chase Gold", hud.CharacterSheet.PilotSummarySnapshot);
                arena.IsShipSimBay = true;

                // 4. All Ace -> switches to Defend Ace on lowest-score Ace drill
                arena.TournamentDrills[1].MyBestScore = 10600;
                arena.TournamentDrills[1].MyBestMedal = "Ace";
                arena.TournamentDrills[2].MyBestScore = 10700;
                arena.TournamentDrills[2].MyBestMedal = "Ace";
                var allAce = TacSim.UI.TacSimMissionOverlays.ComputeShipSimCareerSummary(arena.TournamentDrills);
                Assert.IsTrue(allAce.AllAce);
                Assert.AreEqual("gauntlet", allAce.RecommendedDrillId);
                Assert.AreEqual("Defend Ace: Scout Screen Skirmish", allAce.RecommendedActionLabel);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave212_ShipSimDebriefReceiptFormatting_CopyAndSharePrefill()
        {
            var rootGo = new UnityEngine.GameObject("Wave212_SimReceiptTest");
            try
            {
                var arena = rootGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.IsShipSimBay = true;
                arena.LastShipSimDebrief = TacSim.Net.TacSimShipSimDebrief.TryParse(JsonNode.Parse(@"{
                    ""match_id"": 9002,
                    ""drill_id"": ""gunnery"",
                    ""drill_title"": ""Belt Gunnery Qualification"",
                    ""outcome"": ""win"",
                    ""score"": 10900,
                    ""medal"": ""Ace"",
                    ""elapsed_ms"": 54000,
                    ""kills"": 3,
                    ""hits"": 11,
                    ""shots"": 12,
                    ""integrity_pct"": 94,
                    ""rank"": 1,
                    ""is_new_pb"": true,
                    ""digest"": ""abcdef012345"",
                    ""relay_delay_s"": 222,
                    ""next_drill_id"": ""gauntlet""
                }"));
                Assert.IsNotNull(arena.LastShipSimDebrief);

                string receipt = TacSim.UI.TacSimMissionOverlays.FormatShipSimRunReceipt(arena.LastShipSimDebrief);
                StringAssert.Contains("[SIM] Belt Gunnery Qualification", receipt);
                StringAssert.Contains("10900 pts (Ace)", receipt);
                StringAssert.Contains("00:54", receipt);
                StringAssert.Contains("3K", receipt);
                StringAssert.Contains("92% acc", receipt);
                StringAssert.Contains("94% hull", receipt);
                StringAssert.Contains("#1", receipt);
                StringAssert.Contains("digest:abcdef012345", receipt);
                StringAssert.Contains("+222s lag", receipt);

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);
                hud.Overlays.ShowArenaLobbyModal(true);

                string copied = string.Empty;
                string prefill = string.Empty;
                hud.Overlays.OnSimReceiptCopied += r => copied = r;
                hud.Overlays.OnPrefillChatRequested += p => prefill = p;

                hud.Overlays.ClickCopySimReceiptForTests();
                Assert.AreEqual(receipt, copied);
                Assert.AreEqual(receipt, UnityEngine.GUIUtility.systemCopyBuffer);
                Assert.AreEqual("COPIED!", hud.Overlays.CopySimReceiptButtonLabelForTests);

                hud.Overlays.ClickShareSimReceiptForTests();
                Assert.AreEqual($"say {receipt}", prefill);
                Assert.IsFalse(hud.Overlays.IsArenaLobbyModalOpen);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave216_SimTournamentScopeFilterSplitPaceDeltaAndReplayHighlights()
        {
            // 1. Split-pace delta vs PAR & #1 point gap helpers
            Assert.AreEqual("-12.5s vs PAR", TacSim.UI.TacSimMissionOverlays.FormatSimSplitPaceDelta(167_500L, 180));
            Assert.AreEqual("+4.2s vs PAR", TacSim.UI.TacSimMissionOverlays.FormatSimSplitPaceDelta(184_200L, 180));
            Assert.AreEqual("ON PAR", TacSim.UI.TacSimMissionOverlays.FormatSimSplitPaceDelta(180_010L, 180));
            Assert.AreEqual("-650 to #1", TacSim.UI.TacSimMissionOverlays.FormatSimLeaderGap(9_750, 10_400));
            Assert.AreEqual("Tied #1", TacSim.UI.TacSimMissionOverlays.FormatSimLeaderGap(10_400, 10_400));
            Assert.AreEqual("Leads #1", TacSim.UI.TacSimMissionOverlays.FormatSimLeaderGap(10_800, 10_400));

            // 2. Scope filtering (All / ThisHull / MyBest)
            var rows = new List<TacSimTournamentRow>
            {
                new TacSimTournamentRow { Rank = 1, PilotName = "Ada", HullName = "Vanguard", Score = 10_400, ElapsedMs = 68_000, Digest = "aaa111" },
                new TacSimTournamentRow { Rank = 2, PilotName = "Nick", HullName = "Phoenix", Score = 9_750, ElapsedMs = 82_000, Digest = "bbb222" },
                new TacSimTournamentRow { Rank = 3, PilotName = "Bo", HullName = "Phoenix", Score = 8_900, ElapsedMs = 95_000, Digest = "ccc333" },
            };
            var allRows = TacSim.UI.TacSimMissionOverlays.FilterTournamentRows(rows, TacSim.UI.TacSimMissionOverlays.TournamentBoardScope.All, "Phoenix", 2, 9_750);
            Assert.AreEqual(3, allRows.Count);
            var hullRows = TacSim.UI.TacSimMissionOverlays.FilterTournamentRows(rows, TacSim.UI.TacSimMissionOverlays.TournamentBoardScope.ThisHull, "Phoenix", 2, 9_750);
            Assert.AreEqual(2, hullRows.Count);
            Assert.AreEqual("Nick", hullRows[0].PilotName);
            var pbRows = TacSim.UI.TacSimMissionOverlays.FilterTournamentRows(rows, TacSim.UI.TacSimMissionOverlays.TournamentBoardScope.MyBest, "Phoenix", 2, 9_750);
            Assert.AreEqual(1, pbRows.Count);
            Assert.AreEqual("Nick", pbRows[0].PilotName);

            // 3. Live modal scope cycling + debrief split-pace telemetry
            var root = new UnityEngine.GameObject("Wave216OverlaysTest");
            try
            {
                var canvas = root.AddComponent<UnityEngine.Canvas>();
                var arenaGo = new UnityEngine.GameObject("Wave216Arena");
                arenaGo.transform.SetParent(root.transform);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.IsShipSimBay = true;
                arena.ShipSimHullName = "Phoenix";
                arena.TournamentDrills.Add(new TacSimTournamentDrill
                {
                    Id = "gunnery",
                    Title = "Belt Gunnery Qualification",
                    TargetSeconds = 100,
                    MyBestScore = 9_750,
                    MyBestRank = 2,
                    MyBestMedal = "Gold",
                    Leaderboard = rows
                });
                arena.LastShipSimDebrief = new TacSimShipSimDebrief
                {
                    DrillId = "gunnery",
                    DrillTitle = "Belt Gunnery Qualification",
                    Outcome = "win",
                    Score = 9_750,
                    Medal = "Gold",
                    ElapsedMs = 82_000,
                    Kills = 3,
                    Hits = 8,
                    Shots = 10,
                    IntegrityPct = 91,
                    Rank = 2,
                    Digest = "bbb222",
                    RelayDelaySeconds = 222
                };

                var hud = root.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var overlays = hud.Overlays;
                overlays.BindControllers(null, arena, null);
                overlays.ShowArenaLobbyModal(true);
                overlays.SelectTournamentLeaderboardFilter("gunnery");

                StringAssert.Contains("-18.0s vs PAR", overlays.ShipSimDebriefSnapshot);
                StringAssert.Contains("-650 to #1", overlays.TournamentLeaderboardSnapshot);
                StringAssert.Contains("Ada", overlays.TournamentLeaderboardSnapshot);

                overlays.ClickTournamentScopeForTests();
                Assert.AreEqual(TacSim.UI.TacSimMissionOverlays.TournamentBoardScope.ThisHull, overlays.SelectedTournamentScope);
                Assert.AreEqual("SCOPE: This Hull", overlays.TournamentScopeButtonLabelForTests);
                StringAssert.DoesNotContain("Ada", overlays.TournamentLeaderboardSnapshot);
                StringAssert.Contains("Nick", overlays.TournamentLeaderboardSnapshot);
                StringAssert.Contains("-18.0s vs PAR", overlays.TournamentLeaderboardSnapshot);

                overlays.ClickTournamentScopeForTests();
                Assert.AreEqual(TacSim.UI.TacSimMissionOverlays.TournamentBoardScope.MyBest, overlays.SelectedTournamentScope);
                StringAssert.Contains("Nick", overlays.TournamentLeaderboardSnapshot);
                StringAssert.DoesNotContain("Bo", overlays.TournamentLeaderboardSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            // 4. Replay combat-highlight key-moment jump helper
            var replayDoc = new TacSim.Arena.ArenaReplayDocument { EndMs = 60_000 };
            replayDoc.Shots.Add(new TacSim.Arena.ArenaReplayShot { TimeMs = 12_000, ShooterIndex = 0, TargetIndex = 1, Outcome = "miss" });
            replayDoc.Shots.Add(new TacSim.Arena.ArenaReplayShot { TimeMs = 18_000, ShooterIndex = 0, TargetIndex = 1, Outcome = "hit" });
            replayDoc.Shots.Add(new TacSim.Arena.ArenaReplayShot { TimeMs = 24_000, ShooterIndex = 1, TargetIndex = 0, Outcome = "hit" });
            replayDoc.Destroyed.Add(new TacSim.Arena.ArenaReplayWreck(24_000, 1));
            replayDoc.Destroyed.Add(new TacSim.Arena.ArenaReplayWreck(41_000, 0));

            var highlights = new List<long>();
            TacSim.Arena.TacSimArenaReplayModel.CollectCombatHighlightTimesMs(replayDoc, highlights);
            CollectionAssert.AreEqual(new long[] { 18_000, 24_000, 41_000 }, highlights);
            Assert.AreEqual(18_000L, TacSim.Arena.TacSimArenaReplayModel.FindAdjacentCombatHighlightMs(replayDoc, 0f, +1));
            Assert.AreEqual(24_000L, TacSim.Arena.TacSimArenaReplayModel.FindAdjacentCombatHighlightMs(replayDoc, 18_000f, +1));
            Assert.AreEqual(41_000L, TacSim.Arena.TacSimArenaReplayModel.FindAdjacentCombatHighlightMs(replayDoc, 24_000f, +1));
            Assert.IsNull(TacSim.Arena.TacSimArenaReplayModel.FindAdjacentCombatHighlightMs(replayDoc, 41_000f, +1));
            Assert.AreEqual(24_000L, TacSim.Arena.TacSimArenaReplayModel.FindAdjacentCombatHighlightMs(replayDoc, 41_000f, -1));
            Assert.IsNull(TacSim.Arena.TacSimArenaReplayModel.FindAdjacentCombatHighlightMs(replayDoc, 18_000f, -1));
        }

        [Test]
        public void WaveGQ_SpectatorBracketsOverviewVisibilityFocusUnitFrameAndSpaceSalvoAutoClamp()
        {
            var rootGo = new UnityEngine.GameObject("WaveGQTestRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                coord.Hud.TacticalBrackets.ScreenProjectionOverrideForTests = _ => new UnityEngine.Vector3(960f, 540f, 10f);

                // 1. Spectator Replay Theater keeps 3D brackets + Tactical Overview visible during SyncMmorpgHudFramesForTests
                //    and surfaces focused combatant in the Target Unit Frame with PREV / NEXT / CLOSE actions
                coord.ArenaStage.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 96, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 30000, ""outcome"": ""red"", ""reason"": ""elimination"", ""mode"": ""skirmish"",
                    ""roster"": [ { ""callsign"": ""R1"", ""team"": ""red"" }, { ""callsign"": ""B1"", ""team"": ""blue"" } ],
                    ""keyframes"": [ [0, [[10, 10, 90], [42, 10, 270]]], [30000, [[20, 10, 90], [32, 10, 270]]] ],
                    ""shots"": [ [5000, 0, 1, ""hit""] ],
                    ""destroyed"": [ [15000, 1] ]
                }"));
                coord.ArenaStage.SeekReplayMs(20000f);
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);

                Assert.GreaterOrEqual(coord.Hud.TacticalBrackets.ActiveBracketCount, 2, "Replay brackets must NOT be hidden during spectator mode");
                Assert.AreEqual(2, coord.Hud.TacticalOverview.VisibleRowCount, "Spectator Tactical Overview must NOT be hidden during spectator mode");
                Assert.IsTrue(coord.Hud.UnitFrames.IsTargetVisible);
                Assert.AreEqual("RED", coord.Hud.UnitFrames.TargetCrestText);
                Assert.AreEqual("R1", coord.Hud.UnitFrames.TargetTitleText);
                StringAssert.Contains("1H/1S", coord.Hud.UnitFrames.TargetSubtitleText);
                Assert.AreEqual("NEXT", coord.Hud.UnitFrames.TargetAction2Label);
                coord.Hud.UnitFrames.TriggerTargetAction(1);
                Assert.AreEqual(1, coord.ArenaStage.ReplayFocusUnitIndex, "Target Frame NEXT must cycle spectator focus to B1");

                // 2. Ground Combat Player Unit Frame surfaces [IMMOB] tag when immobile
                coord.ArenaStage.CloseReplayOrObserver();
                coord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 97, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""wreck"": false, ""immobile"": true, ""heading_deg"": 90, ""speed_kph"": 0, ""max_speed_kph"": 60
                }"));
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);
                StringAssert.Contains("[IMMOB]", coord.Hud.UnitFrames.PlayerTitleText);

                // 3. Space Mount zero-round guard disables fire even when state == ready, and salvo auto-clamps when rounds drop
                coord.ArenaStage.ExitArena();
                coord.Hud.Overlays.SetHelmSeatedVisible(true);
                coord.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 100, ""emcon"": ""combat"",
                    ""fire"": {
                        ""lock"": { ""id"": ""raider_gq"", ""label"": ""Corsair"", ""range_m"": 15000, ""facet"": ""front"" },
                        ""mounts"": [
                            { ""id"": ""tube_gq"", ""family"": ""tubes"", ""state"": ""ready"", ""rounds"": 4, ""rounds_max"": 4 },
                            { ""id"": ""rail_gq"", ""family"": ""spinal"", ""state"": ""ready"", ""rounds"": 0, ""rounds_max"": 8 }
                        ]
                    }
                }"));
                coord.Hud.Overlays.RefreshSpaceFireCard();
                Assert.IsFalse(coord.Hud.Overlays.IsSpaceMountPrimaryInteractableForTests(1), "Zero-round mount must disable even when state reports ready");
                coord.Hud.Overlays.CycleSpaceSalvoForTests(); // 1 -> 2
                coord.Hud.Overlays.CycleSpaceSalvoForTests(); // 2 -> 4
                Assert.AreEqual(4, coord.Hud.Overlays.SpaceTorpedoSalvoCount);
                coord.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 90, ""delta_v_mps"": 100, ""emcon"": ""combat"",
                    ""fire"": {
                        ""lock"": { ""id"": ""raider_gq"", ""label"": ""Corsair"", ""range_m"": 15000, ""facet"": ""front"" },
                        ""mounts"": [
                            { ""id"": ""tube_gq"", ""family"": ""tubes"", ""state"": ""ready"", ""rounds"": 1, ""rounds_max"": 4 }
                        ]
                    }
                }"));
                coord.Hud.Overlays.RefreshSpaceFireCard();
                Assert.AreEqual(1, coord.Hud.Overlays.SpaceTorpedoSalvoCount, "Torpedo salvo size must auto-clamp down when remaining rounds drop below selected salvo");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHZ_SimLobbyBayAiCapOwnMindAndHistoryReplayParity()
        {
            var rootGo = new UnityEngine.GameObject("WaveHZ_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                var cmds = new System.Collections.Generic.List<string>();
                overlays.OnCommandRequested += c => cmds.Add(c);

                // 1. Ship Sim Bay (max 3v3 AI): disables 4v4 & 6v6 buttons and clamps quick presets to sim ai 3
                arena.IsShipSimBay = true;
                arena.ShipSimMaxAi = 3;
                overlays.ShowArenaLobbyModal(true);

                Assert.IsTrue(overlays.IsLobbyAiFillInteractableForTests(0));
                Assert.IsTrue(overlays.IsLobbyAiFillInteractableForTests(1));
                Assert.IsFalse(overlays.IsLobbyAiFillInteractableForTests(2), "4v4 AI button must be disabled on 3v3 ship sim bay");
                Assert.IsFalse(overlays.IsLobbyAiFillInteractableForTests(3), "6v6 AI button must be disabled on 3v3 ship sim bay");

                cmds.Clear();
                overlays.ApplyLobbyQuickPreset(6, "hold");
                CollectionAssert.AreEqual(new[] { "sim mode hold", "sim ai 3" }, cmds);

                // 2. Own-slot MY MIND cycler emits sim mind Standard profile <Profile> and wraps back to sim mind none
                Assert.AreEqual("MY MIND: DEFAULT", overlays.LobbyOwnMindLabelSnapshot);
                cmds.Clear();
                overlays.ClickLobbyOwnMindCycleForTests();
                Assert.AreEqual("MY MIND: LINE", overlays.LobbyOwnMindLabelSnapshot);
                CollectionAssert.AreEqual(new[] { "sim mind Standard profile Line" }, cmds);
                for (int step = 0; step < TacSim.Arena.TacSimGroundCombatTactics.SimDoctrineProfiles.Length - 1; step++)
                    overlays.ClickLobbyOwnMindCycleForTests();
                cmds.Clear();
                overlays.ClickLobbyOwnMindCycleForTests();
                Assert.AreEqual("MY MIND: DEFAULT", overlays.LobbyOwnMindLabelSnapshot);
                CollectionAssert.AreEqual(new[] { "sim mind none" }, cmds);

                // 3. OOC Simulator Center re-enables 4v4/6v6 and renders US spelling CENTER:
                arena.IsShipSimBay = false;
                overlays.ShowArenaLobbyModal(true);
                Assert.IsTrue(overlays.IsLobbyAiFillInteractableForTests(2));
                Assert.IsTrue(overlays.IsLobbyAiFillInteractableForTests(3));
                StringAssert.Contains("CENTER:", overlays.LobbySummarySnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIG_ReplayZeroDurationHotkeysMinimapPowerGuardAndHolotankIffParity()
        {
            var rootGo = new UnityEngine.GameObject("WaveIG_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var minimap = coord.Hud.Minimap;
                var overview = coord.Hud.TacticalOverview;
                var ship = coord.ShipInterior;

                // 1. Arena Minimap click-to-drive blocked when reactor is offline/starting, while hostile click-to-lock still works
                var catalog = arena.Catalog ?? UnityEngine.ScriptableObject.CreateInstance<TacSimAssetCatalog>();
                arena.BuildArenaTerrain(catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                int driveClicks = 0;
                minimap.OnArenaMinimapCellClicked += (_, __) => driveClicks++;
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 215, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""offline"",
                    ""immobile"": false, ""wreck"": false,
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 0,
                    ""contacts"": [
                        { ""designator"": ""R3"", ""cell"": [112, 100], ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""ally"", ""range_m"": 120, ""reads_dead"": false },
                        { ""designator"": ""B1"", ""cell"": [125, 100], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 250, ""reads_dead"": false }
                    ]
                }"));
                minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);
                Assert.IsFalse(minimap.HandleClickAtUv(new UnityEngine.Vector2(0.15f, 0.15f)),
                    "Arena minimap click-to-drive must be blocked while reactor power is offline");
                Assert.AreEqual(0, driveClicks);

                // Ground Tactical Overview filter counts recognize relation:"ally" under ALLY (1) and FOES (1)
                overview.SyncOverview(TacSimActiveStage.SimulatorArena);
                StringAssert.Contains("FOES (1)", overview.GetFilterTabLabelForTests(1));
                StringAssert.Contains("ALLY (1)", overview.GetFilterTabLabelForTests(2));

                // 2. Zero-duration replay rejects timeline transport hotkeys (Space/Arrows/Brackets/W/R/0)
                arena.ResetSessionState();
                arena.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 216, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 0, ""outcome"": ""red"", ""reason"": ""time"", ""mode"": ""skirmish"",
                    ""roster"": [{ ""callsign"": ""R1"", ""team"": ""red"" }],
                    ""keyframes"": [[0, [[10, 10, 90]]]],
                    ""shots"": [], ""destroyed"": []
                }"));
                Assert.IsFalse(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.Space), "Space must be ignored on zero-duration replay");
                Assert.IsFalse(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.RightArrow));
                Assert.IsFalse(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.LeftArrow));
                Assert.IsFalse(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.RightBracket));
                Assert.IsFalse(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.W));
                Assert.IsFalse(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.R));
                Assert.IsFalse(arena.HandleReplayTheaterHotkey(UnityEngine.KeyCode.Alpha0));
                Assert.IsFalse(arena.ReplayPlaying);

                // 3. ShipInterior Bridge Holo-Tank recognizes friendly:true torpedoes (no RedAlert) and iff:"enemy" / friendly:true ships
                ship.BuildInterior(null, "dray_p");
                ship.PopulateHoloBlips(JsonNode.Parse(@"{
                    ""range_km"": 100, ""lock"": ""wing_ig"",
                    ""contacts"": [
                        { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""wing_ig"", ""label"": ""Wingman"", ""kind"": ""ship"", ""friendly"": true, ""locked"": true, ""x_km"": 10, ""y_km"": 0, ""z_km"": 0 }
                    ],
                    ""torpedoes"": [
                        { ""id"": ""tp_ig"", ""friendly"": true, ""x_km"": 4, ""y_km"": 0, ""z_km"": 0, ""tti_s"": 9 }
                    ]
                }"));
                Assert.AreEqual("friendly", ship.HoloLockTetherState, "Bridge Holo-Tank must treat friendly:true ship as friendly");
                Assert.AreEqual(0, ship.HoloInboundTorpedoCount, "Bridge Holo-Tank must treat friendly:true torpedo as outbound");
                Assert.AreEqual(ShipAlertLevel.Normal, ship.ActiveAlertLevel, "Friendly-only holotank must stay Normal alert");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJH_3DBracketsNeutralPdcUnlockedAllyNeutAndReplayTrackingTags()
        {
            var rootGo = new UnityEngine.GameObject("WaveJH_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var brackets = coord.Hud.TacticalBrackets;
                brackets.ScreenProjectionOverrideForTests = _ => new UnityEngine.Vector3(960f, 540f, 40f);
                var space = coord.SpaceStage;
                var arena = coord.ArenaStage;

                // 1. Space 3D brackets: neutral inside PDC range must NOT show [IN PDC], hostile DOES, unlocked friendly shows [ALLY]
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""range_km"": 100, ""pdc_range_km"": 15,
                    ""contacts"": [
                        { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""neut_jh"", ""label"": ""Hauler"", ""kind"": ""ship"", ""relation"": ""neutral"", ""x_km"": 6, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""ally_jh"", ""label"": ""Escort"", ""kind"": ""ship"", ""relation"": ""friendly"", ""x_km"": 8, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""foe_jh"", ""label"": ""Corsair"", ""kind"": ""ship"", ""relation"": ""hostile"", ""x_km"": 10, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.ShipHelmSeated, null);
                Assert.AreEqual(3, brackets.ActiveBracketCount);
                bool sawNeutClean = false;
                bool sawAllyTag = false;
                bool sawFoePdc = false;
                for (int i = 0; i < brackets.ActiveBracketCount; i++)
                {
                    string tag = brackets.GetActiveBracketTagSnapshot(i);
                    string sub = brackets.GetActiveBracketSubSnapshot(i);
                    if (tag.Contains("Hauler"))
                    {
                        StringAssert.DoesNotContain("[IN PDC]", sub, "Neutral ship inside PDC ring must not show [IN PDC]");
                        sawNeutClean = true;
                    }
                    if (tag.Contains("[ALLY] Escort"))
                    {
                        StringAssert.DoesNotContain("[IN PDC]", sub);
                        sawAllyTag = true;
                    }
                    if (tag.Contains("Corsair"))
                    {
                        StringAssert.Contains("[IN PDC]", sub);
                        sawFoePdc = true;
                    }
                }
                Assert.IsTrue(sawNeutClean && sawAllyTag && sawFoePdc);

                // 2. Ground 3D brackets: unlocked friendly & neutral contacts show ALLY / NEUT tags
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 175, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false,
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [12, 10], ""relation"": ""friend"", ""friendly"": true, ""class"": ""line_tank"", ""range_m"": 80, ""bearing_deg"": 45 },
                        { ""designator"": ""N1"", ""cell"": [14, 10], ""relation"": ""neutral"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 110, ""bearing_deg"": 90 }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                bool sawGroundAlly = false;
                bool sawGroundNeut = false;
                for (int i = 0; i < brackets.ActiveBracketCount; i++)
                {
                    string tag = brackets.GetActiveBracketTagSnapshot(i);
                    if (tag.Contains("[R2] ALLY")) sawGroundAlly = true;
                    if (tag.Contains("[N1] NEUT")) sawGroundNeut = true;
                }
                Assert.IsTrue(sawGroundAlly, "Unlocked friendly ground bracket must display ALLY tag");
                Assert.IsTrue(sawGroundNeut, "Unlocked neutral ground bracket must display NEUT tag");

                // 3. Replay spectator 3D brackets: focused unit shows TRACKING instead of CLICK CAM
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{ ""seated"": false }"));
                arena.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 320, ""mode"": ""skirmish"", ""arena"": ""proving_ground"",
                    ""cell_cm"": 1000, ""width"": 40, ""height"": 40, ""end_ms"": 10000,
                    ""outcome"": ""red"", ""reason"": ""eliminated"",
                    ""roster"": [
                        { ""callsign"": ""RA"", ""team"": ""red"" },
                        { ""callsign"": ""BA"", ""team"": ""blue"" }
                    ],
                    ""keyframes"": [
                        [0, [[10, 10, 90], [20, 10, 270]]],
                        [10000, [[12, 10, 90], [18, 10, 270]]]
                    ]
                }"));
                arena.SelectReplayFocusUnit(0);
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                bool sawTracking = false;
                bool sawClickCam = false;
                for (int i = 0; i < brackets.ActiveBracketCount; i++)
                {
                    string tag = brackets.GetActiveBracketTagSnapshot(i);
                    string sub = brackets.GetActiveBracketSubSnapshot(i);
                    if (tag.Contains("[CAM] RA") && sub.Contains("RED · TRACKING")) sawTracking = true;
                    if (tag.Contains("[BA]") && sub.Contains("BLUE · CLICK CAM")) sawClickCam = true;
                }
                Assert.IsTrue(sawTracking, "Focused replay bracket must display TRACKING instead of CLICK CAM");
                Assert.IsTrue(sawClickCam, "Unfocused replay bracket must retain CLICK CAM");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJK_ArenaVfxIffCleanupAndBridgeHolotankTorpedoDedupe()
        {
            var rootGo = new UnityEngine.GameObject("WaveJK_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                // 1. Incoming damage tracer while locked onto friendly R2 must originate from hostile B1, never friendly R2
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 190, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 0,
                    ""lock_designator"": ""R2"",
                    ""sections"": [
                        { ""id"": ""hull"", ""condition"": ""intact"", ""internals"": 100, ""internals_max"": 100,
                          ""facets"": [
                            { ""id"": ""front"", ""armor"": 100, ""armor_max"": 100 },
                            { ""id"": ""left"", ""armor"": 100, ""armor_max"": 100 },
                            { ""id"": ""right"", ""armor"": 100, ""armor_max"": 100 },
                            { ""id"": ""rear"", ""armor"": 100, ""armor_max"": 100 }
                          ] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [10, 20], ""relation"": ""friendly"", ""friendly"": true, ""class"": ""line_tank"", ""range_m"": 100, ""bearing_deg"": 0 },
                        { ""designator"": ""B1"", ""cell"": [30, 10], ""relation"": ""hostile"", ""friendly"": false, ""class"": ""line_tank"", ""range_m"": 200, ""bearing_deg"": 90 }
                    ]
                }"));

                Assert.IsTrue(arena.TryGetContactWorldPosition("R2", out UnityEngine.Vector3 allyPos));
                Assert.IsTrue(arena.TryGetContactWorldPosition("B1", out UnityEngine.Vector3 foePos));

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 190, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 0,
                    ""lock_designator"": ""R2"",
                    ""sections"": [
                        { ""id"": ""hull"", ""condition"": ""damaged"", ""internals"": 100, ""internals_max"": 100,
                          ""facets"": [
                            { ""id"": ""front"", ""armor"": 75, ""armor_max"": 100 },
                            { ""id"": ""left"", ""armor"": 100, ""armor_max"": 100 },
                            { ""id"": ""right"", ""armor"": 100, ""armor_max"": 100 },
                            { ""id"": ""rear"", ""armor"": 100, ""armor_max"": 100 }
                          ] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [10, 20], ""relation"": ""friendly"", ""friendly"": true, ""class"": ""line_tank"", ""range_m"": 100, ""bearing_deg"": 0 },
                        { ""designator"": ""B1"", ""cell"": [30, 10], ""relation"": ""hostile"", ""friendly"": false, ""class"": ""line_tank"", ""range_m"": 200, ""bearing_deg"": 90 }
                    ]
                }"));
                Assert.Greater(arena.ActiveShotTracerCount, 0);
                float distToFoe = UnityEngine.Vector3.Distance(arena.LastShotTracerStartWorldForTests, foePos);
                float distToAlly = UnityEngine.Vector3.Distance(arena.LastShotTracerStartWorldForTests, allyPos);
                Assert.Less(distToFoe, distToAlly, "Incoming hit tracer must come from hostile B1, not locked friendly R2");

                // 2. ExitArena clears active tracers, pooled impacts, and tactical overlays
                arena.SpawnImpactBurst(foePos, TacSim.Arena.ArenaImpactKind.Hit);
                Assert.Greater(arena.ActiveImpactBurstCount, 0);
                arena.ExitArena();
                Assert.AreEqual(0, arena.ActiveShotTracerCount, "ExitArena must destroy active shot tracers");
                Assert.AreEqual(0, arena.ActiveImpactBurstCount, "ExitArena must deactivate pooled impact bursts");
                Assert.IsFalse(arena.IsArenaLockBeamActive, "ExitArena must disable 3D lock beam");
                Assert.IsFalse(arena.IsArenaRangeRingVisible, "ExitArena must disable 3D sensor range ring");

                // 3. Zero-duration replay ignores StepReplaySpeed(+1), and SeekReplayMs clears stale replay impacts
                arena.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 191, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 0, ""outcome"": ""red"", ""reason"": ""time"", ""mode"": ""skirmish"",
                    ""roster"": [{ ""callsign"": ""R1"", ""team"": ""red"" }],
                    ""keyframes"": [[0, [[10, 10, 90]]]],
                    ""shots"": [], ""destroyed"": []
                }"));
                float speedBefore = arena.ReplayPlaybackSpeed;
                arena.StepReplaySpeed(+1);
                Assert.AreEqual(speedBefore, arena.ReplayPlaybackSpeed, 0.001f, "Zero-duration replay must ignore StepReplaySpeed");
                arena.SpawnImpactBurst(foePos, TacSim.Arena.ArenaImpactKind.Kill);
                Assert.Greater(arena.ActiveImpactBurstCount, 0);
                arena.SeekReplayMs(0f);
                Assert.AreEqual(0, arena.ActiveImpactBurstCount, "SeekReplayMs must clear stale impact bursts");
                arena.CloseReplayOrObserver();

                // 4. Bridge Holo-Tank deduplicates inline vs torpedoes[] IDs and draws trajectory for inline inbound torpedoes
                var ship = coord.ShipInterior;
                ship.BuildInterior(null, "dray_p");
                ship.PopulateHoloBlips(JsonNode.Parse(@"{
                    ""range_km"": 100, ""pdc_range_km"": 15,
                    ""contacts"": [
                        { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""t_dup"", ""kind"": ""missile"", ""torpedo"": true, ""relation"": ""hostile"", ""x_km"": 10, ""y_km"": 0, ""z_km"": 0, ""tti_s"": 9 }
                    ],
                    ""torpedoes"": [
                        { ""id"": ""t_dup"", ""relation"": ""hostile"", ""x_km"": 10, ""y_km"": 0, ""z_km"": 0, ""tti_s"": 9 }
                    ]
                }"));
                Assert.AreEqual(1, ship.HoloInboundTorpedoCount, "Duplicate torpedo ID in contacts[] and torpedoes[] must only count once");
                Assert.AreEqual(9, ship.HoloMinInboundTorpedoTtiSeconds);
                Assert.AreEqual(1, ship.HoloTorpedoTrajectoryCount, "Inline inbound torpedo must render holotank trajectory vector");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
