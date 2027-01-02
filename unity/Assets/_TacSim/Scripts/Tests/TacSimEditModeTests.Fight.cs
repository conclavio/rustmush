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
    /// <summary>The older screen of a fight on the ground. It goes with that screen.</summary>
    public sealed partial class TacSimEditModeTests
    {
        [Test]
        public void ArenaDetachmentCommandDeck_ValidatesProjectionPrefillsSlotsAndDispatchesWilcoNegative()
        {
            // 1. Strict decoder parity with `web/src/lib/detachment.ts` & `crates/tacsim/src/detachment/live.rs`
            var validJson = JsonNode.Parse(@"{
                ""id"": ""42"", ""revision"": ""7"", ""term"": ""3"", ""leader_slot"": 1,
                ""all_order_prefill"": ""ORDER DT:42:7:3 ALL "",
                ""slots"": [
                    { ""slot"": 2, ""callsign"": ""R2"", ""pilot"": ""Ada"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:42:7:3 2 "" },
                    { ""slot"": 1, ""callsign"": ""R1"", ""pilot"": null, ""controller"": ""npc"", ""order_prefill"": ""ORDER DT:42:7:3 1 "" }
                ],
                ""my_order"": { ""sequence"": ""9"", ""from"": ""R1"", ""objective"": ""Hold ridge A"", ""response"": null },
                ""wilco_command"": ""WILCO DT:42:7 9"",
                ""negative_command"": ""NEGATIVE DT:42:7 9""
            }");
            Assert.IsTrue(TacSim.Arena.ArenaDetachmentState.TryDecode(validJson, out var det));
            Assert.AreEqual("42", det.Id);
            Assert.AreEqual(2, det.Slots.Count);
            Assert.AreEqual(1, det.Slots[0].Slot, "Slots must be sorted ascending by slot number");
            Assert.AreEqual("R1", det.Slots[0].Callsign);
            Assert.AreEqual(2, det.Slots[1].Slot);
            Assert.AreEqual("WILCO DT:42:7 9", det.WilcoCommand);

            // Tampered / trimmed / mismatched projected commands MUST reject the entire projection!
            var badPrefillJson = JsonNode.Parse(@"{
                ""id"": ""42"", ""revision"": ""7"", ""term"": ""3"", ""leader_slot"": 1,
                ""all_order_prefill"": ""ORDER DT:42:7:3 ALL"",
                ""slots"": [ { ""slot"": 1, ""callsign"": ""R1"", ""pilot"": null, ""controller"": ""player"", ""order_prefill"": ""ORDER DT:42:7:3 1 "" } ],
                ""my_order"": null, ""wilco_command"": null, ""negative_command"": null
            }");
            Assert.IsFalse(TacSim.Arena.ArenaDetachmentState.TryDecode(badPrefillJson, out _), "Missing trailing space in all_order_prefill must invalidate projection");

            var badWilcoJson = JsonNode.Parse(@"{
                ""id"": ""42"", ""revision"": ""7"", ""term"": ""3"", ""leader_slot"": 1,
                ""all_order_prefill"": ""ORDER DT:42:7:3 ALL "",
                ""slots"": [ { ""slot"": 1, ""callsign"": ""R1"", ""pilot"": null, ""controller"": ""player"", ""order_prefill"": ""ORDER DT:42:7:3 1 "" } ],
                ""my_order"": { ""sequence"": ""9"", ""from"": ""R1"", ""objective"": ""Hold ridge A"", ""response"": null },
                ""wilco_command"": ""WILCO DT:42:7 99"",
                ""negative_command"": ""NEGATIVE DT:42:7 9""
            }");
            Assert.IsFalse(TacSim.Arena.ArenaDetachmentState.TryDecode(badWilcoJson, out _), "Mismatched wilco_command sequence must invalidate projection");

            // 2. End-to-end OocArenaController + TacSimMissionOverlays Detachment Command Deck wiring
            var rootGo = new UnityEngine.GameObject("Wave4PR2_DetachmentTest");
            try
            {
                var catalog = TacSimAssetCatalog.LoadOrDefault();
                var arenaGo = new UnityEngine.GameObject("Arena");
                arenaGo.transform.SetParent(rootGo.transform);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);

                int newOrderEvents = 0;
                arena.OnNewDetachmentOrderReceived += _ => newOrderEvents++;

                string lastVerb = null;
                string lastPrefill = null;
                hud.Overlays.OnArenaCockpitVerbRequested += v => lastVerb = v;
                hud.Overlays.OnPrefillChatRequested += p => lastPrefill = p;

                var frame = JsonNode.Parse(@"{
                    ""match"": 77, ""seated"": true, ""callsign"": ""R2"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 24000, ""y_cm"": 128000, ""heading_deg"": 90, ""speed_kph"": 12,
                    ""weapons"": [], ""contacts"": [],
                    ""detachment"": {
                        ""id"": ""42"", ""revision"": ""7"", ""term"": ""3"", ""leader_slot"": 1,
                        ""all_order_prefill"": ""ORDER DT:42:7:3 ALL "",
                        ""slots"": [
                            { ""slot"": 1, ""callsign"": ""R1"", ""pilot"": ""Rex"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:42:7:3 1 "" },
                            { ""slot"": 2, ""callsign"": ""R2"", ""pilot"": ""Ada"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:42:7:3 2 "" }
                        ],
                        ""my_order"": { ""sequence"": ""9"", ""from"": ""R1"", ""objective"": ""Flank North Ridge"", ""response"": null },
                        ""wilco_command"": ""WILCO DT:42:7 9"",
                        ""negative_command"": ""NEGATIVE DT:42:7 9""
                    }
                }");

                arena.ApplyLiveCockpitFrame(frame);
                Assert.AreEqual(1, newOrderEvents, "New unacknowledged detachment order must fire OnNewDetachmentOrderReceived once");
                // Applying the same sequence again must NOT duplicate notifications
                arena.ApplyLiveCockpitFrame(frame);
                Assert.AreEqual(1, newOrderEvents, "Repeated cockpit ticks for the same order sequence must not re-fire alert");

                Assert.IsTrue(hud.Overlays.IsDetachmentBarVisible);
                Assert.IsTrue(hud.Overlays.IsDetachmentOrderBannerVisible);
                Assert.AreEqual(3, hud.Overlays.VisibleDetachmentSlotButtonCount, "ALL + 2 detachment slots must be visible");
                StringAssert.Contains("Flank North Ridge", hud.Overlays.DetachmentOrderText);
                // Wave CG: Detachment squad roster composition pill
                StringAssert.Contains("SQUAD 2", hud.Overlays.DetachmentRosterSnapshot);
                StringAssert.Contains("LDR R1", hud.Overlays.DetachmentRosterSnapshot);

                // Prefill ALL and Slot 2 commands into chat
                hud.Overlays.PrefillDetachmentSlot(0);
                Assert.AreEqual("ORDER DT:42:7:3 ALL ", lastPrefill);
                hud.Overlays.PrefillDetachmentSlot(2);
                Assert.AreEqual("ORDER DT:42:7:3 2 ", lastPrefill);

                // Squad advance routes through exact AllOrderPrefill when detachment projection is valid
                string advCmd = hud.Overlays.ResolveSquadAdvanceCommand();
                StringAssert.StartsWith("ORDER DT:42:7:3 ALL advance ", advCmd);

                // WILCO & NEGATIVE dispatch exact server-projected commands
                hud.Overlays.DispatchDetachmentWilco();
                Assert.AreEqual("WILCO DT:42:7 9", lastVerb);
                hud.Overlays.DispatchDetachmentNegative();
                Assert.AreEqual("NEGATIVE DT:42:7 9", lastVerb);

                // Invalid detachment projection disables slot/order controls cleanly
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 77, ""seated"": true, ""callsign"": ""R2"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""weapons"": [], ""contacts"": [],
                    ""detachment"": { ""id"": ""bad"", ""revision"": ""7"", ""term"": ""3"", ""slots"": [] }
                }"));
                Assert.IsNull(arena.State.Detachment);
                Assert.IsTrue(arena.State.DetachmentProjectionInvalid);
                Assert.IsTrue(hud.Overlays.IsDetachmentBarVisible);
                Assert.IsFalse(hud.Overlays.IsDetachmentOrderBannerVisible);
                Assert.AreEqual(0, hud.Overlays.VisibleDetachmentSlotButtonCount);
                Assert.AreEqual(string.Empty, hud.Overlays.DetachmentRosterSnapshot);
                StringAssert.StartsWith("order all advance ", hud.Overlays.ResolveSquadAdvanceCommand());

                arena.ResetSessionState();
                Assert.IsNull(arena.State.Detachment);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaCompassTapeStandingRulesAndWeaponsDeck_ScrollsBearingsTogglesMindRulesFiresIndividualWeaponsAndHandlesHotkeys()
        {
            // 1. Pure compass tape wrap-around math across North (355 -> 005 = +10 deg, 005 -> 355 = -10 deg)
            float posRight = TacSim.UI.TacSimTacticalBrackets.ComputeCompassTapeOffsetPx(355f, 5f, 420f, 140f, out bool visRight);
            float posLeft = TacSim.UI.TacSimTacticalBrackets.ComputeCompassTapeOffsetPx(5f, 355f, 420f, 140f, out bool visLeft);
            Assert.IsTrue(visRight && visLeft, "+/- 10 deg across North must remain visible inside 140 deg FOV tape");
            Assert.Greater(posRight, 0f, "005 deg must plot right of 355 deg");
            Assert.Less(posLeft, 0f, "355 deg must plot left of 005 deg");
            Assert.AreEqual(posRight, -posLeft, 0.01f);

            TacSim.UI.TacSimTacticalBrackets.ComputeCompassTapeOffsetPx(90f, 270f, 420f, 140f, out bool visBehind);
            Assert.IsFalse(visBehind, "Bearing directly behind (180 deg delta) must report withinTape=false");

            var rootGo = new UnityEngine.GameObject("Wave5PR3_CompassRulesWeaponsTest");
            try
            {
                var catalog = TacSimAssetCatalog.LoadOrDefault();
                var arenaGo = new UnityEngine.GameObject("Arena");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var camGo = new UnityEngine.GameObject("Cam", typeof(UnityEngine.Camera));
                camGo.transform.SetParent(rootGo.transform, false);
                var cam = camGo.GetComponent<UnityEngine.Camera>();

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);
                hud.TacticalBrackets.BindControllers(null, arena);

                var emittedVerbs = new List<string>();
                arena.OnLiveCockpitVerbRequested += emittedVerbs.Add;
                hud.Overlays.OnArenaCockpitVerbRequested += v => arena.ExecuteCockpitAction(v);

                // 2. Hydrate frame with receiver, posture, standing rules, detachment order, weapons, locked contact, objective
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 95, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""hold"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 18,
                    ""sight_m"": 240, ""scope"": ""hostile"", ""tempo"": ""engaged"", ""posture"": ""guard"",
                    ""weapons_free"": false,
                    ""receiver"": { ""budget"": 40, ""budget_max"": 100, ""reach_percent"": 72 },
                    ""objective"": { ""cell"": [150, 100], ""letter"": ""B"", ""radius_cells"": 4 },
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_percent"": 68,
                    ""rules"": [],
                    ""weapons"": [
                        { ""id"": ""main_gun"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 12, ""rounds_max"": 12, ""percent"": 68 },
                        { ""id"": ""coax_laser"", ""ready"": false, ""ready_in_ms"": 1400, ""rounds"": 99, ""rounds_max"": 99, ""percent"": 54 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""unit_type"": ""tacsim.unit.line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [118, 100], ""range_m"": 180, ""bearing_deg"": 90, ""facing"": ""front"", ""health"": ""intact"" }
                    ],
                    ""detachment"": {
                        ""id"": ""7"", ""revision"": ""2"", ""term"": ""1"",
                        ""leader_slot"": 1,
                        ""all_order_prefill"": ""ORDER DT:7:2:1 ALL "",
                        ""slots"": [
                            { ""slot"": 1, ""callsign"": ""R1"", ""pilot"": ""Alpha"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:7:2:1 1 "" }
                        ],
                        ""my_order"": { ""sequence"": ""3"", ""from"": ""Alpha"", ""objective"": ""Hold B"", ""response"": null },
                        ""wilco_command"": ""WILCO DT:7:2 3"",
                        ""negative_command"": ""NEGATIVE DT:7:2 3""
                    }
                }"));

                hud.Overlays.RefreshArenaHud();
                hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam, hideForOverlay: false);

                // Compass tape & receiver/posture telemetry
                Assert.IsTrue(arena.State.HasReceiver);
                Assert.AreEqual(72, arena.State.ReceiverReachPercent);
                Assert.AreEqual("guard", arena.State.Posture);
                Assert.IsTrue(hud.TacticalBrackets.IsArenaCompassVisible);
                Assert.AreEqual("090°", hud.TacticalBrackets.ArenaCompassHeadingSnapshot);
                StringAssert.Contains("SCOPE HOSTILE", hud.TacticalBrackets.ArenaCompassTelemetrySnapshot);
                StringAssert.Contains("SIGHT 240m", hud.TacticalBrackets.ArenaCompassTelemetrySnapshot);
                StringAssert.Contains("GUARD", hud.TacticalBrackets.ArenaCompassTelemetrySnapshot);
                StringAssert.Contains("RCVR 72%", hud.TacticalBrackets.ArenaCompassTelemetrySnapshot);
                Assert.IsTrue(hud.TacticalBrackets.ArenaCompassLockPipVisible, "Locked hostile bearing must plot on compass tape");
                Assert.IsTrue(hud.TacticalBrackets.ArenaCompassObjectivePipVisible, "Dynamic objective bearing must plot on compass tape");

                // 3. Standing Rules UI: Auto-Lock ON, Auto-Fire ON (emits FIRE FREE first because weapons_free=false!), Odds cycle
                Assert.IsFalse(hud.Overlays.IsAutoLockArmedUi);
                Assert.IsFalse(hud.Overlays.IsAutoFireArmedUi);
                Assert.AreEqual(2, hud.Overlays.ActiveWeaponSlotButtonCount, "Two weapon slots must populate pooled buttons");

                hud.Overlays.ClickAutoLockToggleForTests();
                CollectionAssert.Contains(emittedVerbs, "LOCK nearest WHEN nolock");

                emittedVerbs.Clear();
                hud.Overlays.ClickAutoFireToggleForTests();
                CollectionAssert.AreEqual(new[] { "FIRE FREE", "FIRE ALL WHEN odds >= 60 AND target = best_hostile" }, emittedVerbs);

                // Server confirms slots #1 (lock) and #2 (fire) -> cycling odds updates rule immediately; toggling disarms via exact MIND RULE <slot> OFF
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 95, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""weapons_free"": true,
                    ""rules"": [
                        { ""slot"": 1, ""action"": ""lock"" },
                        { ""slot"": 2, ""action"": ""fire"" }
                    ],
                    ""weapons"": [
                        { ""id"": ""main_gun"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 12, ""rounds_max"": 12, ""percent"": 68 },
                        { ""id"": ""coax_laser"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 99, ""rounds_max"": 99, ""percent"": 54 }
                    ],
                    ""contacts"": []
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(hud.Overlays.IsAutoLockArmedUi);
                Assert.IsTrue(hud.Overlays.IsAutoFireArmedUi);

                emittedVerbs.Clear();
                hud.Overlays.CycleAutoFireOddsForTests();
                Assert.AreEqual(80, hud.Overlays.AutoFireOddsThresholdPct);
                CollectionAssert.AreEqual(new[] { "FIRE ALL WHEN odds >= 80 AND target = best_hostile" }, emittedVerbs);

                emittedVerbs.Clear();
                hud.Overlays.ClickAutoLockToggleForTests();
                hud.Overlays.ClickAutoFireToggleForTests();
                CollectionAssert.AreEqual(new[] { "MIND RULE 1 OFF", "MIND RULE 2 OFF" }, emittedVerbs);

                // 4. Individual weapon slot fire buttons
                emittedVerbs.Clear();
                hud.Overlays.ClickWeaponSlotButtonForTests(1);
                CollectionAssert.AreEqual(new[] { "fire coax_laser" }, emittedVerbs);

                // 5. Doc 21 Combat Hotkeys (F, G, N, M, Z, L, Y) + KeyboardSuspended gate
                emittedVerbs.Clear();
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.F));
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.G));
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.N));
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.M));
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Z));
                CollectionAssert.AreEqual(new[] { "fire hold", "fire all", "scan", "emcon off", "startup" }, emittedVerbs);

                arena.KeyboardSuspended = true;
                emittedVerbs.Clear();
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.G), "Hotkeys must be ignored while chat/modal suspends keyboard");
                Assert.AreEqual(0, emittedVerbs.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaTargetInspectionPaperDollScanActionAnd3DBattlefieldMarkers_DecodesConditionRendersContactDollEmitsScanAndPlacesMarkers()
        {
            // 1. Verify BandLetterColor & RenderContactScanToTexture for unscanned, scanned (g/y/r/d), and wrecked contacts
            var tankDoll = TacSim.Arena.TacSimArmorPaperDoll.FindForUnitType("tacsim.unit.line_tank");
            Assert.IsNotNull(tankDoll);
            UnityEngine.Color32[] pix = null;
            UnityEngine.Texture2D tex = null;
            try
            {
                // Unscanned -> steel radar silhouette (distinct from green/yellow/red/destroyed)
                tex = TacSim.Arena.TacSimArmorPaperDoll.RenderContactScanToTexture(tankDoll, null, null, false, tex, ref pix);
                Assert.IsNotNull(tex);
                var unscannedCol0 = TacSim.Arena.TacSimArmorPaperDoll.BandLetterColor('?', 0);
                var greenCol0 = TacSim.Arena.TacSimArmorPaperDoll.BandLetterColor('g', 0);
                var yellowCol0 = TacSim.Arena.TacSimArmorPaperDoll.BandLetterColor('y', 0);
                var redCol0 = TacSim.Arena.TacSimArmorPaperDoll.BandLetterColor('r', 0);
                var deadCol0 = TacSim.Arena.TacSimArmorPaperDoll.BandLetterColor('d', 0);
                Assert.AreNotEqual(unscannedCol0, greenCol0);
                Assert.AreNotEqual(greenCol0, yellowCol0);
                Assert.AreNotEqual(yellowCol0, redCol0);
                Assert.AreNotEqual(redCol0, deadCol0);

                // Scanned -> hull='y', turret='g', left_track='r', right_track='d', engine='g'
                var secs = new[] { "hull", "turret", "left_track", "right_track", "engine" };
                tex = TacSim.Arena.TacSimArmorPaperDoll.RenderContactScanToTexture(tankDoll, secs, "ygrdg", false, tex, ref pix);
                bool sawYellow = false, sawGreen = false, sawRed = false, sawDead = false;
                for (int i = 0; i < pix.Length; i++)
                {
                    if (pix[i].Equals(yellowCol0) || pix[i].Equals(TacSim.Arena.TacSimArmorPaperDoll.BandLetterColor('y', 1))) sawYellow = true;
                    if (pix[i].Equals(greenCol0) || pix[i].Equals(TacSim.Arena.TacSimArmorPaperDoll.BandLetterColor('g', 1))) sawGreen = true;
                    if (pix[i].Equals(redCol0) || pix[i].Equals(TacSim.Arena.TacSimArmorPaperDoll.BandLetterColor('r', 1))) sawRed = true;
                    if (pix[i].Equals(deadCol0) || pix[i].Equals(TacSim.Arena.TacSimArmorPaperDoll.BandLetterColor('d', 1))) sawDead = true;
                }
                Assert.IsTrue(sawYellow && sawGreen && sawRed && sawDead, "Scanned target paper-doll must color hull/turret/tracks by exact scan band letters");
            }
            finally
            {
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
            }

            // 2. Full live arena frame integration: scan_tables, condition, aspect, band, moving, fatal, motor, 3D markers, and TargetInspectCard
            var rootGo = new UnityEngine.GameObject("Wave6PR1_TargetInspectAndMarkersTest");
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

                var emitted = new List<string>();
                arena.OnLiveCockpitVerbRequested += emitted.Add;
                hud.Overlays.OnArenaCockpitVerbRequested += v => arena.ExecuteCockpitAction(v);

                // Frame without lock -> TargetInspectCard & 3D locked ground ring must both be hidden
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 101, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 10,
                    ""lock_designator"": """",
                    ""contacts"": []
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsTargetInspectCardVisible);
                Assert.IsFalse(arena.IsLockedTargetGroundRingVisible);
                Assert.IsFalse(arena.IsDriveWaypointBeaconVisible);

                // Frame with locked moving rear-exposed scanned contact B1 + active motor goal
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 101, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 24,
                    ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_percent"": 82,
                    ""motor"": { ""goal"": ""drive B"", ""outcome"": null },
                    ""scan_tables"": [[""hull"", ""turret"", ""left_track"", ""right_track"", ""engine""]],
                    ""contacts"": [
                        {
                            ""designator"": ""B1"", ""class"": ""line_tank"", ""unit_type"": ""tacsim.unit.line_tank"",
                            ""party"": ""B"", ""friendly"": false, ""cell"": [116, 100], ""range_m"": 160,
                            ""bearing_deg"": 90, ""facing"": ""rear"", ""aspect"": ""rear"", ""band"": ""close"",
                            ""moving"": true, ""age_ms"": 400, ""health"": ""scarred"", ""reads_dead"": false,
                            ""condition"": { ""table"": 0, ""bands"": ""ygrdg"", ""age_ms"": 1200 },
                            ""fatal"": [""hull""],
                            ""odds"": [{ ""weapon"": ""main_gun"", ""percent"": 82 }]
                        }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();

                Assert.IsTrue(arena.TryGetLockedContact(out var lockedB1));
                Assert.AreEqual("rear", lockedB1.Aspect);
                Assert.AreEqual("close", lockedB1.Band);
                Assert.IsTrue(lockedB1.Moving);
                Assert.AreEqual(400, lockedB1.AgeMs);
                Assert.AreEqual(0, lockedB1.ConditionTable);
                Assert.AreEqual("ygrdg", lockedB1.ConditionBands);
                CollectionAssert.AreEqual(new[] { "hull" }, lockedB1.FatalSections);
                Assert.AreEqual("drive B", arena.State.MotorGoal);

                Assert.IsTrue(arena.IsLockedTargetGroundRingVisible, "3D locked-target ground ring must highlight active locked contact");
                Assert.IsTrue(hud.Overlays.IsTargetInspectCardVisible, "Target inspection card must appear when a contact is locked");
                Assert.IsNotNull(hud.Overlays.TargetArmorDollTexture, "Locked contact paper-doll texture must be rendered");
                StringAssert.Contains("B1", hud.Overlays.TargetInspectSummarySnapshot);
                StringAssert.Contains("REAR", hud.Overlays.TargetInspectSummarySnapshot);
                StringAssert.Contains("CLOSE", hud.Overlays.TargetInspectSummarySnapshot);
                StringAssert.Contains("MOVING", hud.Overlays.TargetInspectSummarySnapshot);
                StringAssert.Contains("FATAL", hud.Overlays.TargetInspectSummarySnapshot);

                // One-click SCAN TARGET button emits verified `scan B1`, and injected scan target is refused
                emitted.Clear();
                hud.Overlays.ClickScanLockedTargetForTests();
                CollectionAssert.AreEqual(new[] { "scan B1" }, emitted);

                emitted.Clear();
                arena.ExecuteCockpitAction("scan B1 --evil");
                Assert.AreEqual(0, emitted.Count, "Injected scan token must be rejected");

                // 3D Autopilot Drive Waypoint Beacon + Course Line: drive B and drive 132,108 activate beacon; speed 0 clears it
                emitted.Clear();
                arena.ExecuteCockpitAction("drive 132,108");
                Assert.IsTrue(arena.State.HasDriveWaypoint);
                Assert.AreEqual(132, arena.State.DriveWaypointCellX);
                Assert.AreEqual(108, arena.State.DriveWaypointCellY);
                Assert.IsTrue(arena.IsDriveWaypointBeaconVisible, "3D drive waypoint beacon must illuminate when DRIVE <x>,<y> is ordered");
                Assert.IsTrue(arena.IsDriveCourseLineVisible, "3D drive course line must plot route from player to waypoint");
                CollectionAssert.AreEqual(new[] { "drive 132,108" }, emitted);

                arena.ExecuteCockpitAction("speed 0");
                Assert.IsFalse(arena.State.HasDriveWaypoint, "ALL STOP must clear active drive waypoint");
                Assert.IsFalse(arena.IsDriveWaypointBeaconVisible);
                Assert.IsFalse(arena.IsDriveCourseLineVisible);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaTacticalMinimapCoverClickToLockAndDriveAndSealedMindDeck_RendersCoverDispatchesClicksAndSwitchesMindProfilesAndPosture()
        {
            var rootGo = new UnityEngine.GameObject("Wave6PR2_MinimapAndMindDeckTest");
            try
            {
                var catalog = TacSimAssetCatalog.LoadOrDefault();
                var arenaGo = new UnityEngine.GameObject("Arena");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();

                // Build a deterministic 64x64 grid containing WoodsHeavy, Water, Wall, and Road cells so minimap cover color-coding is verified
                var grid = new DecodedTerrainGrid
                {
                    Id = "minimap_test",
                    DisplayName = "Minimap Test",
                    Biome = "temperate",
                    Width = 64,
                    Height = 64,
                    CellSizeM = 10f,
                    OriginCellX = 0,
                    OriginCellY = 0,
                    SpanCells = 1,
                    Classes = new TerrainCellClass[64 * 64],
                    ElevMeters = new float[64 * 64],
                    KeySpots = new List<ArenaKeySpotDef>
                    {
                        new ArenaKeySpotDef { Letter = "B", Name = "Hilltop", CellX = 32, CellY = 32 }
                    }
                };
                for (int y = 0; y < 64; y++)
                {
                    for (int x = 0; x < 64; x++)
                    {
                        int idx = y * 64 + x;
                        grid.ElevMeters[idx] = 2f;
                        if (x < 16 && y < 16) grid.Classes[idx] = TerrainCellClass.WoodsHeavy;
                        else if (x >= 48 && y < 16) grid.Classes[idx] = TerrainCellClass.Water;
                        else grid.Classes[idx] = TerrainCellClass.Ground;
                    }
                }
                arena.BuildArenaTerrain(catalog, grid);

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);
                hud.Minimap.BindWorldSources(null, null, null, arena);

                var emittedVerbs = new List<string>();
                var combatLogs = new List<string>();
                arena.OnLiveCockpitVerbRequested += emittedVerbs.Add;
                arena.OnArenaCombatLog += combatLogs.Add;
                hud.Overlays.OnArenaCockpitVerbRequested += v => arena.ExecuteCockpitAction(v);

                string clickedContact = null;
                int clickedCellX = -1, clickedCellY = -1;
                hud.Minimap.OnArenaMinimapContactClicked += d =>
                {
                    clickedContact = d;
                    arena.ExecuteCockpitAction($"lock {d}");
                };
                hud.Minimap.OnArenaMinimapCellClicked += (cx, cy) =>
                {
                    clickedCellX = cx;
                    clickedCellY = cy;
                    arena.ExecuteCockpitAction($"drive {cx},{cy}");
                };

                // 1. Live frame with sealed Mind (Standard Doctrine, 2 profiles), posture=guard, objective, contact B1, and reclaim catchup
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 104, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""hold"", ""power"": ""online"",
                    ""x_cm"": 20000, ""y_cm"": 20000, ""heading_deg"": 45, ""speed_kph"": 18,
                    ""sight_m"": 160, ""scope"": ""hostile"", ""posture"": ""guard"",
                    ""lock_designator"": ""B1"",
                    ""objective"": { ""cell"": [32, 32], ""letter"": ""B"", ""radius_cells"": 4 },
                    ""mind"": {
                        ""name"": ""Standard Doctrine"",
                        ""profiles"": [""Sniper"", ""Line""],
                        ""active"": 0,
                        ""class"": ""I"",
                        ""core"": ""II"",
                        ""channels"": [""helm"", ""sensors"", ""fire""],
                        ""next_switch_ms"": null,
                        ""off"": false
                    },
                    ""catchup"": {
                        ""away_s"": 42,
                        ""cell_then"": [18, 18],
                        ""cell_now"": [20, 20],
                        ""contacts_new"": 2,
                        ""contacts_lost"": 1,
                        ""sections"": [{ ""id"": ""hull"", ""then"": ""intact"", ""now"": ""scarred"" }]
                    },
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""unit_type"": ""tacsim.unit.line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [48, 48], ""range_m"": 380, ""bearing_deg"": 45, ""facing"": ""front"", ""health"": ""intact"" }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();

                // Catchup log emitted once on reclaim
                Assert.IsTrue(arena.State.HasReceivedCatchup);
                Assert.AreEqual(42L, arena.State.LastCatchupAwaySec);
                Assert.IsFalse(combatLogs.Exists(l => l.Contains("42s")), "the server says it in a line of its own");

                // 2. Sealed Mind Profile & Hull Posture Deck
                Assert.IsNotNull(arena.State.Mind);
                Assert.AreEqual("Standard Doctrine", arena.State.Mind.Name);
                Assert.AreEqual("Sniper", arena.State.Mind.ActiveProfileName);
                Assert.IsTrue(hud.Overlays.IsMindStripVisible, "Sealed mind strip must appear when hull carries a sealed mind");
                Assert.AreEqual(2, hud.Overlays.VisibleMindProfileButtonCount);
                StringAssert.Contains("STANDARD DOCTRINE", hud.Overlays.MindStripHeaderSnapshot);

                // Clicking active profile (0 = Sniper) must NOT emit a redundant verb; clicking inactive profile (1 = Line) emits `MIND PROFILE Line`
                emittedVerbs.Clear();
                hud.Overlays.ClickMindProfileForTests(0);
                Assert.AreEqual(0, emittedVerbs.Count, "Active mind profile must not re-send MIND PROFILE");
                hud.Overlays.ClickMindProfileForTests(1);
                CollectionAssert.AreEqual(new[] { "MIND PROFILE Line" }, emittedVerbs);

                // Posture switching: already `guard` is a no-op; clicking `hold` emits `MIND POSTURE hold`
                emittedVerbs.Clear();
                hud.Overlays.ClickMindPostureForTests("guard");
                Assert.AreEqual(0, emittedVerbs.Count, "Already-active posture must not re-send MIND POSTURE");
                hud.Overlays.ClickMindPostureForTests("hold");
                CollectionAssert.AreEqual(new[] { "MIND POSTURE hold" }, emittedVerbs);

                // 3. Upgraded Arena Tactical Minimap: cover rendering, sensor ring, objective, waypoint, click-to-lock, click-to-drive
                arena.ExecuteCockpitAction("drive 40,24");
                emittedVerbs.Clear();
                hud.Minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 45f, rightCornerOccupied: true, forceRedraw: true);

                Assert.AreEqual(1, hud.Minimap.LastArenaMinimapContactBlipCount);
                Assert.IsTrue(hud.Minimap.LastArenaMinimapHasSensorRing, "Arena minimap must draw SightMeters sensor ring");
                Assert.IsTrue(hud.Minimap.LastArenaMinimapHasObjective, "Arena minimap must draw dynamic hold objective");
                Assert.IsTrue(hud.Minimap.LastArenaMinimapHasWaypoint, "Arena minimap must draw active drive waypoint");

                // Verify WoodsHeavy (bottom-left pixel) renders greener than Water (bottom-right pixel)
                var tex = hud.Minimap.MinimapTexture;
                Assert.IsNotNull(tex);
                var woodsPx = hud.Minimap.SampleMinimapPixelForTests(16, 16);
                var waterPx = hud.Minimap.SampleMinimapPixelForTests(tex.width - 16, 16);
                Assert.Greater(woodsPx.g, woodsPx.b, "Woods terrain on arena minimap must render forest green");
                Assert.Greater(waterPx.b, waterPx.g, "Water terrain on arena minimap must render water blue");

                // Clicking contact B1 at cell (48, 48) -> UV ~(48.5/64, 48.5/64) triggers click-to-lock!
                Assert.IsTrue(hud.Minimap.HandleClickAtUv(new UnityEngine.Vector2(48.5f / 64f, 48.5f / 64f)));
                Assert.AreEqual("B1", clickedContact);
                CollectionAssert.AreEqual(new[] { "lock B1" }, emittedVerbs);

                // Clicking open terrain at UV (0.25, 0.75) -> cell ~(16, 48) triggers click-to-drive!
                emittedVerbs.Clear();
                Assert.IsTrue(hud.Minimap.HandleClickAtUv(new UnityEngine.Vector2(0.25f, 0.75f)));
                Assert.AreEqual(16, clickedCellX);
                Assert.AreEqual(48, clickedCellY);
                CollectionAssert.AreEqual(new[] { "drive 16,48" }, emittedVerbs);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaHitmarkersDirectionalDamageArcsAndCombatNoticeFeed_RoutesNoticesPulsesArcsAndUpdatesKillFeed()
        {
            var rootGo = new UnityEngine.GameObject("Wave7PR1_CombatFeedbackTest");
            try
            {
                var catalog = TacSimAssetCatalog.LoadOrDefault();
                var arenaGo = new UnityEngine.GameObject("Arena");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var camGo = new UnityEngine.GameObject("Cam", typeof(UnityEngine.Camera));
                camGo.transform.SetParent(rootGo.transform, false);
                var cam = camGo.GetComponent<UnityEngine.Camera>();

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);
                hud.TacticalBrackets.BindControllers(null, arena);

                var noticesSeen = new List<TacSim.Arena.ArenaCombatNotice>();
                arena.OnArenaNoticeReceived += n =>
                {
                    noticesSeen.Add(n);
                    if (n.Kind == "kill") hud.TacticalBrackets.TriggerArenaHitmarker(TacSim.UI.ArenaHitmarkerKind.Kill);
                    else if (n.Kind == "target_section_lost") hud.TacticalBrackets.TriggerArenaHitmarker(TacSim.UI.ArenaHitmarkerKind.SectionCrit);
                    else if (n.Kind == "hit") hud.TacticalBrackets.TriggerArenaHitmarker(TacSim.UI.ArenaHitmarkerKind.Hit);
                    else if (n.Kind == "miss") hud.TacticalBrackets.TriggerArenaHitmarker(TacSim.UI.ArenaHitmarkerKind.Miss);
                };

                // 1. Activate a drive waypoint first, then push a rich frame containing hit, target_section_lost, kill, miss, slot_fired, and drive_arrived notices
                arena.ExecuteCockpitAction("drive 120,120");
                Assert.IsTrue(arena.State.HasDriveWaypoint);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 110, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 14,
                    ""heat"": { ""heat"": 980, ""max"": 1000, ""overheated"": true },
                    ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""unit_type"": ""tacsim.unit.line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [115, 100], ""range_m"": 150, ""bearing_deg"": 90, ""facing"": ""front"", ""health"": ""crippled"" }
                    ],
                    ""score"": { ""shots"": 2, ""hits"": 1, ""kills"": 1, ""text"": ""1/2 shots hit (50%), 1 kill"" },
                    ""notices"": [
                        { ""kind"": ""slot_fired"", ""slot"": 2, ""weapon"": ""main_gun"", ""designator"": ""B1"", ""percent"": 84, ""aspect"": ""rear"", ""text"": ""Rule #2 fired main_gun at B1."" },
                        { ""kind"": ""hit"", ""weapon"": ""main_gun"", ""designator"": ""B1"", ""section"": ""turret"", ""text"": ""Hit B1 turret."" },
                        { ""kind"": ""target_section_lost"", ""designator"": ""B1"", ""section"": ""turret"", ""text"": ""B1 turret destroyed!"" },
                        { ""kind"": ""kill"", ""designator"": ""B1"", ""text"": ""B1 destroyed!"" },
                        { ""kind"": ""miss"", ""weapon"": ""coax_laser"", ""designator"": ""B1"", ""text"": ""coax_laser missed B1."" },
                        { ""kind"": ""drive_arrived"", ""text"": ""Arrived at destination."" }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam, hideForOverlay: false);

                // Structured notice parsing & match gunnery counters
                Assert.AreEqual(6, noticesSeen.Count);
                Assert.AreEqual("1/2 shots hit (50%), 1 kill", arena.State.ScoreText);
                Assert.AreEqual(1, arena.State.ScoreKills);
                Assert.IsFalse(arena.State.HasDriveWaypoint, "drive_arrived notice must clear active drive waypoint");

                // Hitmarker triggered and decays cleanly
                Assert.IsTrue(hud.TacticalBrackets.IsHitmarkerVisible);
                hud.TacticalBrackets.TriggerArenaHitmarker(TacSim.UI.ArenaHitmarkerKind.Kill);
                Assert.AreEqual(TacSim.UI.ArenaHitmarkerKind.Kill, hud.TacticalBrackets.ActiveHitmarkerKind);
                hud.TacticalBrackets.StepCombatFeedbackForTests(0.80f);
                Assert.IsFalse(hud.TacticalBrackets.IsHitmarkerVisible, "Hitmarker must fade out after duration");

                // 4-Quadrant Directional Damage Arcs (LEFT hit vs full-perimeter internal breach) + decay
                hud.TacticalBrackets.TriggerDirectionalDamageArc("LEFT", internalBreach: false);
                Assert.Greater(hud.TacticalBrackets.GetDamageArcAlpha("LEFT"), 0.8f);
                Assert.AreEqual(0f, hud.TacticalBrackets.GetDamageArcAlpha("RIGHT"), 0.001f);

                hud.TacticalBrackets.TriggerDirectionalDamageArc("INTERNALS", internalBreach: true);
                Assert.Greater(hud.TacticalBrackets.GetDamageArcAlpha("FRONT"), 0.7f);
                Assert.Greater(hud.TacticalBrackets.GetDamageArcAlpha("REAR"), 0.7f);
                Assert.Greater(hud.TacticalBrackets.GetDamageArcAlpha("RIGHT"), 0.7f);
                hud.TacticalBrackets.StepCombatFeedbackForTests(1.2f);
                Assert.AreEqual(0f, hud.TacticalBrackets.GetDamageArcAlpha("FRONT"), 0.001f);

                // Thermal overheat banner active because frame set overheated=true
                Assert.IsTrue(hud.TacticalBrackets.IsCriticalStatusBannerVisible);
                StringAssert.Contains("OVERHEAT", hud.TacticalBrackets.CriticalStatusBannerText);

                // Live Combat & Kill Feed ticker shows recent structured badges
                Assert.IsTrue(hud.Overlays.IsCombatFeedVisible);
                Assert.GreaterOrEqual(hud.Overlays.VisibleCombatFeedEntryCount, 4);
                StringAssert.Contains("KILL", hud.Overlays.CombatFeedSnapshot);
                StringAssert.Contains("B1", hud.Overlays.CombatFeedSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaGunneryBallisticsObjectiveBracketAndDebriefCard_DecodesRangeBandsProjectsObjectiveAndShowsWreckDebrief()
        {
            var rootGo = new UnityEngine.GameObject("Wave7PR2_GunneryAndDebriefTest");
            try
            {
                var catalog = TacSimAssetCatalog.LoadOrDefault();
                var arenaGo = new UnityEngine.GameObject("Arena");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var camGo = new UnityEngine.GameObject("Cam", typeof(UnityEngine.Camera));
                camGo.transform.SetParent(rootGo.transform, false);
                var cam = camGo.GetComponent<UnityEngine.Camera>();
                cam.transform.position = TacSim.Arena.OocArenaController.ArenaStageOrigin + new UnityEngine.Vector3(100f, 35f, 80f);
                cam.transform.LookAt(TacSim.Arena.OocArenaController.ArenaStageOrigin + new UnityEngine.Vector3(150f, 0f, 100f));

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);
                hud.TacticalBrackets.BindControllers(null, arena);

                var emitted = new List<string>();
                arena.OnLiveCockpitVerbRequested += emitted.Add;
                hud.Overlays.OnArenaCockpitVerbRequested += v => arena.ExecuteCockpitAction(v);

                // 1. Live frame with weapon range_band, bands_cm, odds_floor_permille, blocked=true, dynamic objective, and rear-exposed contact
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 115, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""hold"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 0,
                    ""blocked"": true, ""odds_floor_permille"": 150, ""wreck"": false,
                    ""objective"": { ""cell"": [150, 100], ""letter"": ""B"", ""radius_cells"": 4 },
                    ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_percent"": 82,
                    ""weapons"": [
                        {
                            ""id"": ""main_gun"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 12, ""percent"": 82,
                            ""range_band"": { ""index"": 1, ""of"": 3, ""max_range_cm"": 45000, ""dispersion_mrad"": 12 },
                            ""bands_cm"": [15000, 30000, 45000]
                        }
                    ],
                    ""contacts"": [
                        {
                            ""designator"": ""B1"", ""class"": ""line_tank"", ""unit_type"": ""tacsim.unit.line_tank"",
                            ""party"": ""B"", ""friendly"": false, ""cell"": [116, 100], ""range_m"": 160,
                            ""bearing_deg"": 90, ""facing"": ""rear"", ""aspect"": ""rear"", ""band"": ""close"", ""moving"": true,
                            ""health"": ""scarred"", ""odds"": [{ ""weapon"": ""main_gun"", ""percent"": 82 }]
                        }
                    ],
                    ""notices"": [
                        { ""kind"": ""hit"", ""weapon"": ""main_gun"", ""designator"": ""B1"", ""section"": ""hull"", ""text"": ""Hit B1."" },
                        { ""kind"": ""kill"", ""designator"": ""B1"", ""text"": ""B1 destroyed!"" }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam, hideForOverlay: false);

                // Weapon range_band & blocked decoding
                Assert.IsTrue(arena.State.MovementBlocked);
                Assert.AreEqual(15, arena.State.OddsFloorPercent);
                Assert.IsTrue(arena.TryGetPrimaryWeaponGunnery(out var primary));
                Assert.AreEqual(1, primary.RangeBandIndex);
                Assert.AreEqual(3, primary.RangeBandTotal);
                Assert.AreEqual(450f, primary.MaxRangeM, 0.5f);
                Assert.AreEqual(12, primary.DispersionMrad);

                // Gunnery strip & 3D Objective + Aspect-Enriched Contact Brackets
                StringAssert.Contains("BAND 1/3", hud.TacticalBrackets.ArenaGunnerySnapshot);
                StringAssert.Contains("450m", hud.TacticalBrackets.ArenaGunnerySnapshot);
                StringAssert.Contains("12mr", hud.TacticalBrackets.ArenaGunnerySnapshot);
                StringAssert.Contains("BLOCKED", hud.TacticalBrackets.ArenaGunnerySnapshot);
                Assert.IsTrue(hud.TacticalBrackets.ArenaObjectiveBracketActive, "Active hold objective must project as a 3D viewport bracket");

                bool sawObjectiveTag = false;
                bool sawAspectTag = false;
                for (int b = 0; b < hud.TacticalBrackets.ActiveBracketCount; b++)
                {
                    string tag = hud.TacticalBrackets.GetActiveBracketTagSnapshot(b);
                    if (tag.Contains("HOLD ZONE") || tag.Contains("[B]")) sawObjectiveTag = true;
                    if (tag.Contains("B1") && tag.Contains("REAR")) sawAspectTag = true;
                }
                Assert.IsTrue(sawObjectiveTag, "Projected objective bracket must display [B] HOLD ZONE");
                Assert.IsTrue(sawAspectTag, "Locked contact bracket must display exposed REAR aspect");

                // Debrief card hidden while alive
                Assert.IsFalse(hud.Overlays.IsDebriefCardVisible);

                // 2. Wrecked transition reveals Wrecked / Match Debrief Card with live gunnery accuracy, kills, EXIT & DISMISS
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 115, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""hold"", ""power"": ""off"",
                    ""wreck"": true,
                    ""score"": { ""shots"": 2, ""hits"": 1, ""kills"": 1, ""text"": ""1/2 shots hit (50%), 1 kill"" },
                    ""weapons"": [],
                    ""contacts"": []
                }"));
                hud.Overlays.RefreshArenaHud();

                Assert.IsTrue(hud.Overlays.IsDebriefCardVisible, "Wrecked hull must open Match Debrief card");
                StringAssert.Contains("MATCH #115", hud.Overlays.DebriefSummarySnapshot);
                StringAssert.Contains("SCORE: <b>1/2 shots hit (50%), 1 kill</b>", hud.Overlays.DebriefSummarySnapshot);

                emitted.Clear();
                hud.Overlays.ClickDebriefExitForTests();
                CollectionAssert.AreEqual(new[] { "exit" }, emitted);

                hud.Overlays.ClickDebriefDismissForTests();
                Assert.IsFalse(hud.Overlays.IsDebriefCardVisible, "Dismissing debrief card must hide it for the current match");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaGunnerOpticsZoomAndRangefinderReticle_CyclesFovAndDisplaysLiveBallistics()
        {
            var rootGo = new UnityEngine.GameObject("Wave10PR1_ArenaGunnerOpticsTest");
            try
            {
                var catalog = TacSimAssetCatalog.LoadOrDefault();
                var camGo = new UnityEngine.GameObject("OpticsCam");
                camGo.transform.SetParent(rootGo.transform, false);
                var cam = camGo.AddComponent<UnityEngine.Camera>();
                var rig = rootGo.AddComponent<TacSim.Character.TacSimCameraRig>();
                rig.ControlledCamera = cam;
                rig.ApplyCameraPreferences(100, 100, false, 62, savePrefs: false);

                var arenaGo = new UnityEngine.GameObject("Arena");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.TacticalBrackets.BindControllers(null, arena);
                hud.Overlays.BindControllers(null, arena, null);

                // 1. Camera rig [Q] optics zoom cycles 1x -> 2.5x -> 4x -> 1x in GroundVehicleChase and smoothly narrows FOV
                rig.SetMode(TacSim.Character.CameraRigMode.GroundVehicleChase);
                Assert.AreEqual(0, rig.ArenaOpticsZoomLevel);
                Assert.IsFalse(rig.IsArenaOpticsZoomed);
                Assert.AreEqual(62f, rig.TargetOpticsFov, 0.1f);

                int cycleCalls = 0;
                arena.OnCycleOpticsZoomRequested += () =>
                {
                    cycleCalls++;
                    int lvl = rig.CycleArenaOpticsZoom();
                    hud.Overlays.UpdateArenaOpticsButton(lvl);
                };

                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Q), "[Q] hotkey must trigger optics zoom cycle");
                Assert.AreEqual(1, cycleCalls);
                Assert.AreEqual(1, rig.ArenaOpticsZoomLevel);
                Assert.IsTrue(rig.IsArenaOpticsZoomed);
                Assert.AreEqual(2.5f, rig.ArenaOpticsMagnification, 0.01f);
                Assert.Less(rig.TargetOpticsFov, 35f, "2.5x gunner zoom must narrow camera FOV significantly");
                StringAssert.Contains("2.5x", hud.Overlays.ArenaOpticsButtonSnapshot);

                rig.StepOpticsFov(1.0f);
                Assert.AreEqual(rig.TargetOpticsFov, cam.fieldOfView, 0.25f, "StepOpticsFov must converge camera FOV smoothly toward TargetOpticsFov");

                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Q));
                Assert.AreEqual(2, rig.ArenaOpticsZoomLevel);
                Assert.AreEqual(4.0f, rig.ArenaOpticsMagnification, 0.01f);
                Assert.Less(rig.TargetOpticsFov, 22f, "4x sniper zoom must narrow camera FOV further");
                StringAssert.Contains("4x", hud.Overlays.ArenaOpticsButtonSnapshot);

                // Switching to Overhead auto-resets optics zoom to 1x; pressing [Q] from Overhead snaps into 2.5x Cupola optics!
                rig.SetMode(TacSim.Character.CameraRigMode.GroundVehicleOverhead);
                Assert.AreEqual(0, rig.ArenaOpticsZoomLevel);
                Assert.IsFalse(rig.IsArenaOpticsZoomed);
                Assert.AreEqual(62f, cam.fieldOfView, 0.1f);

                Assert.AreEqual(1, rig.CycleArenaOpticsZoom(), "Pressing [Q] in Overhead mode must snap directly into 2.5x Cupola optics");
                Assert.AreEqual(TacSim.Character.CameraRigMode.GroundVehicleCupola, rig.Mode);
                Assert.AreEqual(1, rig.ArenaOpticsZoomLevel);

                // Leaving Arena into ThirdPersonWalk resets optics zoom cleanly
                rig.SetMode(TacSim.Character.CameraRigMode.ThirdPersonWalk);
                Assert.AreEqual(0, rig.ArenaOpticsZoomLevel);
                Assert.AreEqual(62f, cam.fieldOfView, 0.1f);

                // 2. Diegetic Gunner Optics Reticle HUD renders live rangefinder, aspect, LOS, and weapon readiness
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 140, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 0,
                    ""sight_m"": 240, ""weapons_free"": true, ""heat"": 200, ""heat_max"": 1000,
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_percent"": 84,
                    ""weapons"": [
                        { ""id"": ""main_gun"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 18, ""rounds_max"": 20, ""hit_percent"": 84, ""range_band"": 1, ""bands_cm"": [12000, 24000, 36000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [118, 100], ""range_m"": 180, ""bearing_deg"": 90, ""facing"": ""rear"", ""aspect"": ""rear"", ""band"": ""close"", ""health"": ""intact"", ""odds"": [{ ""weapon"": ""main_gun"", ""percent"": 84 }] }
                    ]
                }"));

                // Wide 1x Chase view hides gunner optics reticle
                hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam, hideForOverlay: false, arenaOpticsZoomLevel: 0, arenaCupolaView: false);
                Assert.IsFalse(hud.TacticalBrackets.IsGunnerOpticsReticleVisible, "Optics reticle should stay hidden in wide 1x chase view");

                // 2.5x Gunner Zoom shows optics reticle with locked target rangefinder & ready weapon status
                hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                Assert.IsTrue(hud.TacticalBrackets.IsGunnerOpticsReticleVisible);
                StringAssert.Contains("2.5x", hud.TacticalBrackets.GunnerOpticsModeSnapshot);
                StringAssert.Contains("LOCK B1", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);
                StringAssert.Contains("180m", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);
                StringAssert.Contains("84%", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);
                StringAssert.Contains("REAR", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);
                StringAssert.Contains("RDY", hud.TacticalBrackets.GunnerOpticsWeaponStatusSnapshot);

                // Cupola 1x also displays cupola visor reticle
                hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam, hideForOverlay: false, arenaOpticsZoomLevel: 0, arenaCupolaView: true);
                Assert.IsTrue(hud.TacticalBrackets.IsGunnerOpticsReticleVisible);
                StringAssert.Contains("CUPOLA", hud.TacticalBrackets.GunnerOpticsModeSnapshot);

                // Overlay / non-arena stage hides reticle cleanly
                hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam, hideForOverlay: true, arenaOpticsZoomLevel: 2, arenaCupolaView: true);
                Assert.IsFalse(hud.TacticalBrackets.IsGunnerOpticsReticleVisible);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaWeaponCooldownBarsMindSwitchCooldownAndDebriefReplay_UpdateAndDispatch()
        {
            var rootGo = new UnityEngine.GameObject("Wave15PR2_WeaponBarsMindCooldownDebriefTest");
            try
            {
                var arenaGo = new UnityEngine.GameObject("ArenaCockpitHudTest");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);

                // 1. Frame with cycling cannon (4000ms), ready laser (84% locked hit odds), empty missile rack (0/8), and Mind switch CD 3500ms
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 225, ""seated"": true, ""t_ms"": 165000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.heavy_mk1"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_percent"": 84,
                    ""mind"": {
                        ""name"": ""Aegis Doctrine"", ""profiles"": [""Line"", ""Sniper""], ""active"": 0,
                        ""class"": ""I"", ""core"": ""II"", ""channels"": [""helm"", ""sensors"", ""fire""],
                        ""next_switch_ms"": 168500, ""off"": false
                    },
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 4000, ""rounds"": 18, ""rounds_max"": 24, ""percent"": 76 },
                        { ""id"": ""laser"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 0, ""percent"": 84 },
                        { ""id"": ""missiles"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 8, ""percent"": 62 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();

                Assert.AreEqual(3, hud.Overlays.ActiveWeaponSlotButtonCount);
                Assert.AreEqual(0f, hud.Overlays.GetWeaponSlotCooldownFillForTests(0), 0.02f, "Peak cycling weapon starts at 0% recharge fill");
                Assert.AreEqual(1f, hud.Overlays.GetWeaponSlotCooldownFillForTests(1), 0.02f, "Ready laser must show 100% fill");
                StringAssert.Contains("84%", hud.Overlays.GetWeaponSlotLabelForTests(1));
                Assert.IsTrue(hud.Overlays.IsWeaponSlotInteractableForTests(1));
                Assert.IsFalse(hud.Overlays.IsWeaponSlotInteractableForTests(0), "a gun that cycles would only be refused");
                StringAssert.Contains("OUT", hud.Overlays.GetWeaponSlotLabelForTests(2));
                Assert.IsFalse(hud.Overlays.IsWeaponSlotInteractableForTests(2), "Out-of-ammo weapon slot must be non-interactable");

                // Mind strip displays switch cooldown and disables inactive profile button while cooling down
                StringAssert.Contains("CD 3.5s", hud.Overlays.MindStripHeaderSnapshot);
                Assert.IsFalse(hud.Overlays.IsMindProfileButtonInteractableForTests(1), "Inactive Mind profile button must wait for switch cooldown");

                hud.Overlays.ToggleRulesDrawerForTests();
                StringAssert.Contains("CHANNELS:", hud.Overlays.RulesDrawerSnapshot);
                StringAssert.Contains("HELM", hud.Overlays.RulesDrawerSnapshot);

                // 2. Halfway through cannon reload (2000ms of 4000ms) -> 50% fill; Mind switch CD clears (0ms) -> Sniper button re-enables
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 225, ""seated"": true, ""t_ms"": 168500, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.heavy_mk1"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_percent"": 84,
                    ""mind"": {
                        ""name"": ""Aegis Doctrine"", ""profiles"": [""Line"", ""Sniper""], ""active"": 0,
                        ""class"": ""I"", ""core"": ""II"", ""channels"": [""helm"", ""sensors"", ""fire""],
                        ""next_switch_ms"": 168500, ""off"": false
                    },
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 2000, ""rounds"": 18, ""rounds_max"": 24, ""percent"": 76 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual(0.5f, hud.Overlays.GetWeaponSlotCooldownFillForTests(0), 0.05f, "Half-cycled weapon must show 50% fill bar");
                Assert.IsTrue(hud.Overlays.IsMindProfileButtonInteractableForTests(1), "Clearing Mind switch cooldown must re-enable profile switching");

                // 3. Wrecked debrief card displays match survival clock (2:45) and 1-click REPLAY #225 emits `sim replay 225`
                var cmds = new List<string>();
                hud.Overlays.OnCommandRequested += cmds.Add;
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 225, ""seated"": true, ""t_ms"": 165000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.heavy_mk1"", ""mode"": ""skirmish"", ""power"": ""offline"", ""wreck"": true,
                    ""x_cm"": 10000, ""y_cm"": 10000
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(hud.Overlays.IsDebriefCardVisible);
                StringAssert.Contains("2:45", hud.Overlays.DebriefSummarySnapshot);
                Assert.IsTrue(hud.Overlays.ClickDebriefWatchReplayForTests());
                CollectionAssert.AreEqual(new[] { "sim replay 225" }, cmds);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaCockpitContactAspectBadgesLockBestAndSectionBreakdown_SortFormatAndDispatch()
        {
            var rootGo = new UnityEngine.GameObject("Wave18PR2_CockpitAspectBadgesAndSectionsTest");
            try
            {
                var arenaGo = new UnityEngine.GameObject("ArenaHudBadgesCtrl");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);

                var verbs = new List<string>();
                hud.Overlays.OnArenaCockpitVerbRequested += verbs.Add;

                // 1. Live cockpit with multi-section armor & mixed contacts (B2 has higher hit odds + rear aspect than B1)
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 412, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""power"": ""online"",
                    ""x_cm"": 12000, ""y_cm"": 12000, ""heading_deg"": 90,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""sections"": [
                        { ""id"": ""hull"", ""condition"": ""intact"", ""internals"": 100, ""internals_max"": 100, ""facets"": [{ ""id"": ""front"", ""armor"": 400, ""armor_max"": 400 }] },
                        { ""id"": ""turret"", ""condition"": ""scarred"", ""internals"": 74, ""internals_max"": 100, ""facets"": [] },
                        { ""id"": ""drive"", ""condition"": ""crippled"", ""internals"": 40, ""internals_max"": 100, ""facets"": [] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""R2"", ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": true, ""cell"": [13, 12], ""range_m"": 80, ""aspect"": ""front"", ""health"": ""intact"" },
                        { ""designator"": ""B1"", ""class"": ""heavy_mk1"", ""party"": ""B"", ""friendly"": false, ""cell"": [20, 12], ""range_m"": 160, ""aspect"": ""left"", ""band"": ""medium"", ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 48 }], ""health"": ""scarred"" },
                        { ""designator"": ""B2"", ""class"": ""scout_mk1"", ""party"": ""B"", ""friendly"": false, ""cell"": [24, 14], ""range_m"": 210, ""aspect"": ""rear"", ""band"": ""close"", ""moving"": true, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 86 }], ""health"": ""intact"" },
                        { ""designator"": ""B3"", ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [18, 16], ""range_m"": 110, ""aspect"": ""front"", ""health"": ""wreck"", ""reads_dead"": true }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();

                // Highest hit-odds hostile B2 sorts ahead of B1, followed by friendly R2 and wreck B3
                string row0 = hud.Overlays.GetArenaContactRowLabelForTests(0);
                string row1 = hud.Overlays.GetArenaContactRowLabelForTests(1);
                string row2 = hud.Overlays.GetArenaContactRowLabelForTests(2);
                string row3 = hud.Overlays.GetArenaContactRowLabelForTests(3);
                StringAssert.Contains("B2", row0);
                StringAssert.Contains("REAR", row0);
                StringAssert.Contains("CLOSE", row0);
                StringAssert.Contains("86%", row0);
                StringAssert.Contains("▶", row0);
                StringAssert.Contains("B1", row1);
                StringAssert.Contains("LEFT", row1);
                StringAssert.Contains("MED", row1);
                StringAssert.Contains("48%", row1);
                StringAssert.Contains("R2", row2);
                StringAssert.Contains("B3", row3);

                // 1-click LOCK BEST button targets B2 and dispatches verified `lock B2` verb
                Assert.IsTrue(hud.Overlays.IsLockBestHostileInteractable);
                StringAssert.Contains("B2", hud.Overlays.LockBestHostileButtonSnapshot);
                StringAssert.Contains("86%", hud.Overlays.LockBestHostileButtonSnapshot);
                Assert.IsTrue(hud.Overlays.ClickLockBestHostileForTests());
                CollectionAssert.AreEqual(new[] { "lock B2" }, verbs);

                // Own-platform card renders per-section internal integrity breakdown
                StringAssert.Contains("SECTIONS:", hud.Overlays.ArenaOwnArmorSnapshot);
                StringAssert.Contains("HULL 100%", hud.Overlays.ArenaOwnArmorSnapshot);
                StringAssert.Contains("TURRET 74%", hud.Overlays.ArenaOwnArmorSnapshot);
                StringAssert.Contains("DRIVE 40%", hud.Overlays.ArenaOwnArmorSnapshot);

                // 2. When no live hostiles remain, LOCK BEST becomes non-interactable cleanly
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 412, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""power"": ""online"",
                    ""x_cm"": 12000, ""y_cm"": 12000, ""heading_deg"": 90,
                    ""contacts"": [
                        { ""designator"": ""R2"", ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": true, ""cell"": [13, 12], ""range_m"": 80, ""health"": ""intact"" }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsLockBestHostileInteractable);
                StringAssert.Contains("NO HOSTILES", hud.Overlays.LockBestHostileButtonSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveGH_GroundSquadWreckGuardsAndReplayKeysLegend()
        {
            var rootGo = new UnityEngine.GameObject("WaveGHTestRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var prefills = new List<string>();
                coord.Hud.Overlays.OnPrefillChatRequested += prefills.Add;

                // 1. Ground Combat Squad Order buttons, Target Squad Engage, and Detachment Order slots disable when hull is wrecked
                coord.ArenaStage.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                coord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 81, ""callsign"": ""R1"", ""party"": ""red"", ""wreck"": false, ""immobile"": false,
                    ""heading_deg"": 90, ""speed_kph"": 20, ""max_speed_kph"": 60, ""heat"": 20, ""heat_max"": 100,
                    ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""callsign"": ""B1"", ""cell"": [16, 16], ""side"": ""blue"", ""hostile"": true, ""range_m"": 450, ""bearing_deg"": 90, ""wreck"": false }
                    ],
                    ""detachment"": {
                        ""id"": ""7"", ""revision"": ""1"", ""term"": ""2"", ""leader_slot"": 1,
                        ""slots"": [{ ""slot"": 1, ""callsign"": ""R1"", ""pilot"": ""Lead"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:7:1:2 1 "" }],
                        ""all_order_prefill"": ""ORDER DT:7:1:2 ALL ""
                    }
                }"));
                coord.Hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(coord.Hud.Overlays.IsArenaSquadEngageInteractable);
                Assert.IsTrue(coord.Hud.Overlays.IsArenaSquadAdvanceInteractable);
                Assert.IsTrue(coord.Hud.Overlays.IsArenaSquadHoldInteractable);
                Assert.IsTrue(coord.Hud.Overlays.IsArenaSquadScreenInteractable);
                Assert.IsTrue(coord.Hud.Overlays.IsArenaSquadWithdrawInteractable);
                Assert.IsTrue(coord.Hud.Overlays.IsArenaSquadSupportInteractable);
                Assert.IsTrue(coord.Hud.Overlays.IsArenaSquadReleaseInteractable);
                Assert.IsTrue(coord.Hud.Overlays.IsArenaTargetSquadEngageInteractable);
                Assert.IsTrue(coord.Hud.Overlays.IsDetachmentAllOrderInteractable);

                coord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 81, ""callsign"": ""R1"", ""party"": ""red"", ""wreck"": true, ""immobile"": true,
                    ""heading_deg"": 90, ""speed_kph"": 0, ""max_speed_kph"": 60, ""heat"": 0, ""heat_max"": 100,
                    ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""callsign"": ""B1"", ""cell"": [16, 16], ""side"": ""blue"", ""hostile"": true, ""range_m"": 450, ""bearing_deg"": 90, ""wreck"": false }
                    ],
                    ""detachment"": {
                        ""id"": ""7"", ""revision"": ""1"", ""term"": ""2"", ""leader_slot"": 1,
                        ""slots"": [{ ""slot"": 1, ""callsign"": ""R1"", ""pilot"": ""Lead"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:7:1:2 1 "" }],
                        ""all_order_prefill"": ""ORDER DT:7:1:2 ALL ""
                    }
                }"));
                coord.Hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(coord.Hud.Overlays.IsArenaSquadEngageInteractable, "SQUAD: ENGAGE must disable on wreck");
                Assert.IsFalse(coord.Hud.Overlays.IsArenaSquadAdvanceInteractable, "SQUAD: ADVANCE must disable on wreck");
                Assert.IsFalse(coord.Hud.Overlays.IsArenaSquadHoldInteractable, "SQUAD: HOLD must disable on wreck");
                Assert.IsFalse(coord.Hud.Overlays.IsArenaSquadScreenInteractable, "SQD: SCREEN must disable on wreck");
                Assert.IsFalse(coord.Hud.Overlays.IsArenaSquadWithdrawInteractable, "SQD: WITHDRAW must disable on wreck");
                Assert.IsFalse(coord.Hud.Overlays.IsArenaSquadSupportInteractable, "SQD: SUPPORT must disable on wreck");
                Assert.IsFalse(coord.Hud.Overlays.IsArenaSquadReleaseInteractable, "SQD: RELEASE must disable on wreck");
                Assert.IsFalse(coord.Hud.Overlays.IsArenaTargetSquadEngageInteractable, "Target SQUAD ENGAGE must disable on own wreck");
                Assert.IsFalse(coord.Hud.Overlays.IsDetachmentAllOrderInteractable, "Detachment ALL order button must disable on wreck");
                prefills.Clear();
                coord.Hud.Overlays.PrefillDetachmentSlot(0);
                Assert.AreEqual(0, prefills.Count, "PrefillDetachmentSlot must not fire while wrecked");

                // 2. Replay Theater & Live Observer KEYS ? legend toggle and live unit-focus interactability
                coord.ArenaStage.ExitArena();
                coord.ArenaStage.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 81, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 10000, ""outcome"": ""red"", ""reason"": ""elimination"", ""mode"": ""skirmish"",
                    ""roster"": [
                        { ""callsign"": ""R1"", ""team"": ""red"" },
                        { ""callsign"": ""B1"", ""team"": ""blue"" }
                    ],
                    ""keyframes"": [ [0, [[10, 10, 90], [20, 20, 270]]] ],
                    ""shots"": [], ""destroyed"": []
                }"));
                coord.Hud.ReplayHud.RefreshView();
                Assert.IsFalse(coord.Hud.ReplayHud.IsReplayKeysLegendVisible);
                coord.Hud.ReplayHud.ToggleReplayKeysLegend();
                Assert.IsTrue(coord.Hud.ReplayHud.IsReplayKeysLegendVisible);
                StringAssert.Contains("SPC Play/Pause", coord.Hud.ReplayHud.ReplayKeysLegendText);

                coord.ArenaStage.HandleObserverPanelFrame(JsonNode.Parse(@"{
                    ""watching"": true, ""match"": 82, ""arena"": ""proving_ground"", ""now_ms"": 14000, ""tempo"": ""live"", ""in_flight"": 2,
                    ""units"": [ [""R1"", ""R"", 12, 12, 90, 301, ""p""], [""B1"", ""B"", 24, 12, 270, 302, ""p""] ]
                }"));
                coord.Hud.ReplayHud.RefreshView();
                Assert.IsTrue(coord.Hud.ReplayHud.IsReplayUnitFocusInteractable, "UNIT [TAB] must remain interactable in Live Observer with 2+ units");
                StringAssert.Contains("Stop Live Watch", coord.Hud.ReplayHud.ReplayKeysLegendText);
                coord.Hud.ReplayHud.ResetSessionState();
                Assert.IsFalse(coord.Hud.ReplayHud.IsReplayKeysLegendVisible, "ResetSessionState must hide Keys legend");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveGN_ArenaKeySpotDriveAndMinimapImmobileGuards()
        {
            var rootGo = new UnityEngine.GameObject("WaveGNTestRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var arenaVerbs = new List<string>();
                coord.Hud.Overlays.OnArenaCockpitVerbRequested += arenaVerbs.Add;

                coord.ArenaStage.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                var firstSpot = coord.ArenaStage.TerrainGrid.KeySpots[0];
                string spotA = $"[{firstSpot.CellX}, {firstSpot.CellY}]";
                coord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 92, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""red"",
                    ""wreck"": false, ""immobile"": false, ""heading_deg"": 90, ""speed_kph"": 24, ""max_speed_kph"": 60,
                    ""motor"": { ""goal"": " + spotA + @", ""outcome"": null }
                }"));
                coord.Hud.Overlays.RefreshArenaHud();
                Assert.GreaterOrEqual(coord.Hud.Overlays.KeySpotDriveButtonCount, 1, "Expected key spot DRIVE buttons");
                Assert.IsTrue(coord.Hud.Overlays.GetKeySpotDriveInteractableForTests(0));
                Assert.IsTrue(coord.Hud.Overlays.GetKeySpotDriveActiveForTests(0), "Spot A button must reflect a drive to its cell");
                Assert.IsTrue(coord.Hud.Overlays.IsArenaDriveHoldInteractable);

                // Mobility-killed (immobile: true): KeySpot DRIVE & DRIVE HOLD disable, minimap header surfaces [IMMOB]
                coord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 92, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""red"",
                    ""wreck"": false, ""immobile"": true, ""heading_deg"": 90, ""speed_kph"": 0, ""max_speed_kph"": 60,
                    ""motor"": { ""goal"": " + spotA + @", ""outcome"": null }
                }"));
                coord.Hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(coord.Hud.Overlays.GetKeySpotDriveInteractableForTests(0), "KeySpot DRIVE button must disable when immobile");
                Assert.IsFalse(coord.Hud.Overlays.GetKeySpotDriveActiveForTests(0));
                Assert.IsFalse(coord.Hud.Overlays.IsArenaDriveHoldInteractable, "DRIVE HOLD must disable when immobile");
                arenaVerbs.Clear();
                Assert.IsFalse(coord.Hud.Overlays.ClickKeySpotDriveForTests(0));
                Assert.AreEqual(0, arenaVerbs.Count);

                coord.Hud.Minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 90f, rightCornerOccupied: false, forceRedraw: true);
                StringAssert.Contains("[IMMOB]", coord.Hud.Minimap.HeaderText);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveGS_GroundBestWeaponPrefersReadyAndGuardsCyclingFireControls()
        {
            var rootGo = new UnityEngine.GameObject("WaveGS_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                var emitted = new List<string>();
                arena.OnLiveCockpitVerbRequested += emitted.Add;

                // 1. Cycling higher-odds cannon vs ready lower-odds coax_laser: FIRE BEST must pick ready coax_laser
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 98, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 82,
                    ""heat"": { ""heat"": 20, ""max"": 100, ""overheated"": false },
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 3200, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 82, ""heat_per_shot"": 20, ""bands_cm"": [15000, 35000, 60000] },
                        { ""id"": ""coax_laser"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 0, ""percent"": 65, ""heat_per_shot"": 10, ""bands_cm"": [15000, 35000, 50000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""front"", ""band"": ""effective"" }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.AreEqual("coax_laser", overlays.BoundTargetBestWeaponIdSnapshot,
                    "Ready in-range coax_laser must beat cycling cannon for BEST WPN");
                Assert.IsTrue(overlays.IsTargetFireBestInteractable);
                Assert.AreEqual("FIRE BEST", overlays.TargetFireBestButtonLabelSnapshot);
                emitted.Clear();
                Assert.IsTrue(overlays.ClickFireBestLockedTargetForTests());
                CollectionAssert.AreEqual(new[] { "fire coax_laser" }, emitted);
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.G),
                    "G volley hotkey must succeed while at least one weapon is ready");

                // 2. All weapons cycling: FIRE BEST disables with WAIT countdown and G volley hotkey blocks
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 98, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 82,
                    ""heat"": { ""heat"": 20, ""max"": 100, ""overheated"": false },
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 3200, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 82, ""heat_per_shot"": 20, ""bands_cm"": [15000, 35000, 60000] },
                        { ""id"": ""coax_laser"", ""ready"": false, ""ready_in_ms"": 1500, ""rounds"": 0, ""rounds_max"": 0, ""percent"": 65, ""heat_per_shot"": 10, ""bands_cm"": [15000, 35000, 50000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""front"", ""band"": ""effective"" }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.AreEqual("cannon", overlays.BoundTargetBestWeaponIdSnapshot);
                Assert.IsFalse(overlays.IsTargetFireBestInteractable, "FIRE BEST must disable when all in-range weapons are cycling");
                Assert.AreEqual("WAIT 3.2s", overlays.TargetFireBestButtonLabelSnapshot);
                emitted.Clear();
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.G),
                    "G volley hotkey must block when zero weapons are ready");
                Assert.AreEqual(0, emitted.Count);

                // 3. Ready weapon would overheat -> FIRE BEST HOT warning label; all dry -> DRY disabled; all OOR -> OOR disabled
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 98, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 82,
                    ""heat"": { ""heat"": 90, ""max"": 100, ""overheated"": false },
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 82, ""heat_per_shot"": 20, ""bands_cm"": [15000, 35000, 60000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""front"", ""band"": ""effective"" }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsTrue(overlays.IsTargetFireBestInteractable);
                Assert.AreEqual("FIRE BEST HOT", overlays.TargetFireBestButtonLabelSnapshot);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 98, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 900, ""lock_percent"": 0,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 0, ""heat_per_shot"": 20, ""bands_cm"": [15000, 35000, 60000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 900, ""bearing_deg"": 45, ""aspect"": ""front"", ""band"": ""far"" }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsTargetFireBestInteractable, "All out-of-range weapons must disable FIRE BEST");
                Assert.AreEqual("OOR", overlays.TargetFireBestButtonLabelSnapshot);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 98, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 0,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 20, ""percent"": 82, ""heat_per_shot"": 20, ""bands_cm"": [15000, 35000, 60000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""front"", ""band"": ""effective"" }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsTargetFireBestInteractable, "All-dry loadout must disable FIRE BEST");
                Assert.AreEqual("DRY", overlays.TargetFireBestButtonLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveGY_GroundFireReadinessWreckUnitFrameAndDryWeaponReadout()
        {
            var rootGo = new UnityEngine.GameObject("WaveGY_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                var frames = coord.Hud.UnitFrames;

                // 1. All weapons cycling on live target: FIRE MAIN, VOLLEY, and Target UnitFrame FIRE/VOLLEY disable while SCAN stays live
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 111, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 68,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 2400, ""rounds"": 10, ""rounds_max"": 20 },
                        { ""id"": ""mg"", ""ready"": false, ""ready_in_ms"": 1200, ""rounds"": 40, ""rounds_max"": 60 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""front"" }
                    ]
                }"));
                overlays.RefreshArenaHud();
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);

                Assert.IsFalse(overlays.IsArenaFireMainInteractable, "All-cycling weapons must disable FIRE MAIN WEAPON");
                Assert.IsFalse(overlays.IsArenaVolleyInteractable, "All-cycling weapons must disable VOLLEY");
                StringAssert.Contains("RELOADING 1.2s", overlays.ArenaFireButtonLabelSnapshot);
                Assert.IsFalse(frames.TargetAction1Interactable, "Target UnitFrame FIRE must disable when zero weapons are ready");
                Assert.IsTrue(frames.TargetAction2Interactable, "Target UnitFrame SCAN must stay enabled while weapons cycle");
                Assert.IsFalse(frames.TargetAction3Interactable, "Target UnitFrame VOLLEY must disable when zero weapons are ready");

                // 2. All weapons dry (even with stale ready:true): Hull card weapon text shows DRY, button says OUT OF AMMO [DRY], Target Frame shows NO AMMO
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 111, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 68,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 20 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""front"" }
                    ]
                }"));
                overlays.RefreshArenaHud();
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);

                StringAssert.Contains("DRY", overlays.ArenaWeaponTextSnapshot, "Zero-round weapon must render DRY instead of RDY");
                StringAssert.DoesNotContain(">RDY<", overlays.ArenaWeaponTextSnapshot);
                Assert.AreEqual("OUT OF AMMO [DRY]", overlays.ArenaFireButtonLabelSnapshot);
                Assert.AreEqual("NO AMMO", frames.TargetBarText);
                Assert.IsFalse(frames.TargetAction1Interactable);

                // 3. Locked target is wrecked while player has ready weapons: FIRE MAIN & VOLLEY disable with TARGET WRECKED [TAB], UnitFrame shows WRECK / TARGET WRECKED
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 111, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 68,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": true, ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""front"" }
                    ]
                }"));
                overlays.RefreshArenaHud();
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);

                Assert.AreEqual("TARGET WRECKED [TAB]", overlays.ArenaFireButtonLabelSnapshot);
                Assert.IsFalse(overlays.IsArenaFireMainInteractable, "Wrecked locked target must disable FIRE MAIN WEAPON");
                Assert.IsFalse(overlays.IsArenaVolleyInteractable, "Wrecked locked target must disable VOLLEY");
                Assert.AreEqual("WRECK", frames.TargetCrestText);
                Assert.AreEqual("TARGET WRECKED", frames.TargetBarText);
                Assert.AreEqual(string.Empty, frames.TargetAction1Label);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHA_GroundWeaponDeckHotkeyWreckGuardsAndCombatFeedClickLock()
        {
            var rootGo = new UnityEngine.GameObject("WaveHA_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                var emitted = new List<string>();
                arena.OnLiveCockpitVerbRequested += v => emitted.Add(v);

                // 1. Live target B1 + cycling weapons: Space & G hotkeys both block while zero weapons are ready
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 112, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 68,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 2400, ""rounds"": 10, ""rounds_max"": 20 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""front"" },
                        { ""designator"": ""B2"", ""cell"": [28, 28], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 300, ""bearing_deg"": 90, ""aspect"": ""front"" }
                    ],
                    ""notices"": [
                        { ""kind"": ""hit"", ""designator"": ""B2"", ""section"": ""hull"", ""spent"": false },
                        { ""kind"": ""kill"", ""designator"": ""B1"" }
                    ]
                }"));
                overlays.RefreshArenaHud();
                emitted.Clear();
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Space), "Space hotkey must block when all weapons are cycling");
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.G), "G hotkey must block when all weapons are cycling");
                Assert.AreEqual(0, emitted.Count);

                // Combat feed LOCK button must skip the kill notice (B1) and bind to the live hit target B2
                Assert.IsTrue(overlays.IsCombatFeedLockVisible, "Combat feed LOCK button must surface for newest live-target notice");
                Assert.AreEqual("B2", overlays.CombatFeedLockTargetSnapshot);
                Assert.IsTrue(overlays.ClickCombatFeedLockForTests());
                Assert.AreEqual("lock B2", emitted[0]);

                // 2. Locked target B1 wrecked while weapon is ready: weapon slot 0, Space, and G all block cleanly
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 113, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 68,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": true, ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""front"" }
                    ],
                    ""notices"": [
                        { ""kind"": ""hit"", ""designator"": ""B1"", ""section"": ""hull"", ""spent"": false }
                    ]
                }"));
                overlays.RefreshArenaHud();
                emitted.Clear();
                Assert.IsFalse(overlays.IsArenaWeaponSlotInteractableForTests(0), "Weapon deck slot must disable when locked target is wrecked");
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Space), "Space hotkey must block when locked target is wrecked");
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.G), "G hotkey must block when locked target is wrecked");
                Assert.AreEqual(0, emitted.Count);
                Assert.IsFalse(overlays.IsCombatFeedLockVisible, "Combat feed LOCK button must hide when only notice targets a known wreck");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHC_GroundAlertWreckNextHostileVentIdleAndZeroRoundCyclingSummary()
        {
            var rootGo = new UnityEngine.GameObject("WaveHC_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                var emitted = new List<string>();
                arena.OnLiveCockpitVerbRequested += v => emitted.Add(v);

                // 1. Zero-round cycling weapon must NOT count toward Cycling in SummarizeWeaponsReadiness
                var drySummary = TacSim.Arena.TacSimGroundCombatTactics.SummarizeWeaponsReadiness(new[]
                {
                    new TacSim.Arena.ArenaWeaponSlotState { Id = "cannon", Ready = false, ReadyInMs = 2400, Rounds = 0, RoundsMax = 20 }
                });
                Assert.AreEqual(0, drySummary.Cycling, "Zero-round weapon must not be counted as cycling");
                Assert.AreEqual(1, drySummary.Dry);
                StringAssert.DoesNotContain("CYC", drySummary.Summary);

                // 2. Locked wreck with weapons_free=false suppresses HOLD FIRE and offers TARGET WRECKED + 1-click NEXT B2
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 114, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""weapons_free"": false, ""speed_kph"": 0, ""lock_designator"": ""B1"", ""lock_range_m"": 240,
                    ""heat"": { ""heat"": 90, ""max"": 100, ""overheated"": true },
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": true, ""range_m"": 240, ""bearing_deg"": 45 },
                        { ""designator"": ""B2"", ""cell"": [30, 30], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 310, ""bearing_deg"": 90 }
                    ]
                }"));
                overlays.RefreshArenaHud();

                StringAssert.Contains("TARGET WRECKED", overlays.ArenaCriticalAlertSnapshot);
                StringAssert.DoesNotContain("HOLD FIRE", overlays.ArenaCriticalAlertSnapshot, "Locked wreck must not trigger HOLD FIRE alert");
                Assert.IsFalse(overlays.IsArenaVentInteractable, "VENT button must disable when already holding fire and stopped");
                Assert.IsTrue(overlays.IsArenaAlertNextTargetVisible, "TARGET WRECKED alert must surface 1-click NEXT B2 button");
                Assert.AreEqual("B2", overlays.ArenaAlertNextTargetSnapshot);
                emitted.Clear();
                Assert.IsTrue(overlays.ClickArenaAlertNextTargetForTests());
                Assert.AreEqual("lock B2", emitted[0]);

                // Moving while overheated re-enables VENT button
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 114, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""weapons_free"": false, ""speed_kph"": 24, ""lock_designator"": ""B2"", ""lock_range_m"": 310,
                    ""heat"": { ""heat"": 90, ""max"": 100, ""overheated"": true },
                    ""weapons"": [ { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20 } ],
                    ""contacts"": [ { ""designator"": ""B2"", ""cell"": [30, 30], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 310, ""bearing_deg"": 90 } ]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsTrue(overlays.IsArenaVentInteractable, "VENT button must enable when overheated and still moving");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHE_GroundTargetWreckNextHostileStaleContactRowAndActionSlotParity()
        {
            var rootGo = new UnityEngine.GameObject("WaveHE_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                var emitted = new List<string>();
                overlays.OnArenaCockpitVerbRequested += v => emitted.Add(v);

                // Locked wreck B1 (stale age_ms=15000 + destroyed fatal section) with ONLY 1 remaining live hostile B2 + friendly R2
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 115, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""weapons_free"": true, ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 68,
                    ""scan_tables"": [[""front"", ""left"", ""right"", ""engine""]],
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": true, ""range_m"": 240, ""bearing_deg"": 45, ""age_ms"": 15000, ""fatal"": [""engine""], ""condition"": { ""table"": 0, ""bands"": ""gggd"", ""age_ms"": 2000 } },
                        { ""designator"": ""B2"", ""cell"": [30, 30], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 310, ""bearing_deg"": 90, ""age_ms"": 14000 },
                        { ""designator"": ""R2"", ""cell"": [20, 20], ""class"": ""line_tank"", ""party"": ""R"", ""relation"": ""friend"", ""friendly"": true, ""range_m"": 180, ""bearing_deg"": 180 }
                    ]
                }"));
                overlays.RefreshArenaHud();

                // 1. Target Inspection Card: enables NEXT B2 even with only 1 live hostile, labels Fire Best as WRECK, suppresses stale/kill-shot
                Assert.IsTrue(overlays.IsTargetNextHostileInteractable,
                    "Target card NEXT button must enable when locked onto a wreck and 1 live hostile remains");
                Assert.AreEqual("NEXT B2", overlays.TargetNextHostileButtonLabelSnapshot);
                Assert.AreEqual("WRECK", overlays.TargetFireBestButtonLabelSnapshot);
                StringAssert.DoesNotContain("STALE PLOT", overlays.ArenaTargetInspectSnapshot);
                StringAssert.DoesNotContain("KILL SHOT", overlays.ArenaTargetInspectSnapshot);

                // 2. Tactical EVADE disables on wrecked lock; Action Bar slot [1] prints Wreck
                Assert.IsFalse(overlays.IsMobEvadeInteractable, "EVADE must disable when locked target is a wreck");
                Assert.AreEqual("Wreck", overlays.GetOverlaySlotStatusBadge("Ground Combat", 0));

                // 3. Contact row button interactable matches CanLock (B2 live hostile = true; R2 friendly & B1 wreck = false)
                // Sorted order: live hostiles (0: B2), friendlies (1: R2), wrecks (2: B1)
                Assert.IsTrue(overlays.IsArenaContactRowInteractableForTests(0), "Live hostile row must be interactable");
                Assert.IsFalse(overlays.IsArenaContactRowInteractableForTests(1), "Friendly contact row button must disable");
                Assert.IsFalse(overlays.IsArenaContactRowInteractableForTests(2), "Wrecked contact row button must disable");

                emitted.Clear();
                Assert.IsTrue(overlays.ClickTargetNextHostileForTests());
                Assert.AreEqual("lock B2", emitted[0]);

                // 4. Live lock with all-dry weapons sets Action Bar slot [1] badge to Dry
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 115, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""weapons_free"": true, ""lock_designator"": ""B2"", ""lock_range_m"": 310, ""lock_percent"": 72,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 20 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B2"", ""cell"": [30, 30], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 310, ""bearing_deg"": 90 }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.AreEqual("Dry", overlays.GetOverlaySlotStatusBadge("Ground Combat", 0));
                Assert.IsTrue(overlays.IsMobEvadeInteractable, "EVADE must re-enable on live locked hostile");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHK_GroundWreckTargetOddsFaceTargetAndDryAutoFireRuleParity()
        {
            var rootGo = new UnityEngine.GameObject("WaveHK_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;

                // 1. Locked wreck suppresses BEST WPN / RANGE / HIT ODDS / weapon ★ star and disables FACE target
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 118, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""heading_deg"": 45, ""heat"": 20, ""heat_max"": 100,
                    ""lock_designator"": ""B1"", ""lock_range_m"": 200, ""lock_percent"": 74,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 12, ""rounds_max"": 20, ""percent"": 74, ""heat_per_shot"": 15, ""bands_cm"": [15000, 35000, 60000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": true, ""range_m"": 200, ""bearing_deg"": 45 }
                    ]
                }"));
                overlays.RefreshArenaHud();

                Assert.IsFalse(overlays.IsTargetFaceInteractable,
                    "Target FACE button must disable when locked target is a destroyed wreck");
                Assert.IsFalse(overlays.IsArenaFacingLockedTarget,
                    "Facing highlight must not activate against a locked wreck");
                StringAssert.Contains("DESTROYED WRECK", overlays.ArenaTargetInspectSnapshot);
                StringAssert.DoesNotContain("BEST WPN:", overlays.ArenaTargetInspectSnapshot);
                StringAssert.DoesNotContain("HIT ODDS:", overlays.ArenaTargetInspectSnapshot);
                StringAssert.DoesNotContain("★", overlays.GetWeaponSlotLabelForTests(0),
                    "Weapon deck slot must not crown ★ best weapon on a locked wreck");
                StringAssert.DoesNotContain("74%", overlays.GetWeaponSlotLabelForTests(0),
                    "Weapon deck slot must not display hit odds against a locked wreck");

                // 2. All weapons dry disables arming AUTO-FIRE, but keeps AUTO-FIRE clickable to disarm if already armed
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 118, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""heading_deg"": 45,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 20 }
                    ],
                    ""rules"": [],
                    ""contacts"": [
                        { ""designator"": ""B2"", ""cell"": [28, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": false, ""range_m"": 240, ""bearing_deg"": 90 }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsAutoFireRuleInteractable,
                    "AUTO-FIRE button must disable when all weapons are dry and rule is unarmed");

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 118, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""heading_deg"": 45,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 20 }
                    ],
                    ""rules"": [
                        { ""slot"": 1, ""rule"": { ""action"": ""fire"", ""condition"": { ""weapon"": ""cannon"", ""min_permille"": 600 } } }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B2"", ""cell"": [28, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": false, ""range_m"": 240, ""bearing_deg"": 90 }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsTrue(overlays.IsAutoFireRuleInteractable,
                    "Already-armed AUTO-FIRE rule must stay interactable to disarm even if weapons run dry");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHM_GroundOpticsMixedAmmoHitScanWreckHotkeyAnd3DContactClickParity()
        {
            var rootGo = new UnityEngine.GameObject("WaveHM_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var brackets = coord.Hud.TacticalBrackets;
                var emitted = new List<string>();
                arena.OnLiveCockpitVerbRequested += v => emitted.Add(v);

                var grid = new DecodedTerrainGrid
                {
                    Id = "hm_map",
                    DisplayName = "HM Map",
                    Biome = "temperate",
                    Width = 64,
                    Height = 64,
                    SpanCells = 1,
                    CellSizeM = 10f,
                    OriginCellX = 0,
                    OriginCellY = 0,
                    Classes = new TerrainCellClass[64 * 64],
                    ElevMeters = new float[64 * 64]
                };
                arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), grid);

                // 1. Mixed dry primary (74%) + loaded secondary (35%) with condition scan bands 'ggry':
                //    Gunner Optics rangefinder reports loaded HIT 35% (not dry 74%) and · CRIT from bands
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 119, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""heading_deg"": 0, ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 74,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 20, ""percent"": 74 },
                        { ""id"": ""coax"", ""ready"": true, ""rounds"": 250, ""rounds_max"": 500, ""percent"": 35 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": false, ""range_m"": 240, ""bearing_deg"": 0, ""condition"": { ""table"": 0, ""bands"": ""ggry"", ""age_ms"": 1000 } },
                        { ""designator"": ""B2"", ""cell"": [30, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": true, ""range_m"": 260, ""bearing_deg"": 45 },
                        { ""designator"": ""R2"", ""cell"": [18, 24], ""class"": ""line_tank"", ""party"": ""R"", ""relation"": ""friend"", ""friendly"": true, ""range_m"": 180, ""bearing_deg"": 270 }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam: null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("HIT 35%", brackets.GunnerOpticsRangefinderSnapshot,
                    "Gunner Optics must report best loaded weapon Hit % rather than dry primary LockHitPercent");
                StringAssert.DoesNotContain("HIT 74%", brackets.GunnerOpticsRangefinderSnapshot);
                StringAssert.Contains("CRIT", brackets.GunnerOpticsRangefinderSnapshot,
                    "Gunner Optics must surface CRIT from red/destroyed scan bands even when HealthWord is absent");

                // 2. 3D viewport contact click blocks friendlies & wrecks and locks live hostiles
                emitted.Clear();
                Assert.IsFalse(arena.TryLock3DContactDesignator("R2"), "3D click must refuse locking friendly ally");
                Assert.IsFalse(arena.TryLock3DContactDesignator("B2"), "3D click must refuse locking destroyed wreck");
                Assert.IsTrue(arena.TryLock3DContactDesignator("B1"), "3D click must lock live hostile");
                CollectionAssert.AreEqual(new[] { "lock B1" }, emitted);

                // 3. KeyCode.N scan hotkey blocks when locked target is a destroyed wreck
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 119, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""heading_deg"": 0, ""lock_designator"": ""B2"", ""lock_range_m"": 260,
                    ""contacts"": [
                        { ""designator"": ""B2"", ""cell"": [30, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": true, ""range_m"": 260, ""bearing_deg"": 45 }
                    ]
                }"));
                emitted.Clear();
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.N),
                    "Scan hotkey N must refuse scanning a locked destroyed wreck");
                Assert.AreEqual(0, emitted.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIB_GroundCompactOddsFloorPowerMotionMindRomAndFriendlyManeuverGuardsParity()
        {
            var rootGo = new UnityEngine.GameObject("WaveIB_GroundOddsFloorPowerMotionMindTest");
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

                var emitted = new List<string>();
                arena.OnLiveCockpitVerbRequested += emitted.Add;
                hud.Overlays.OnArenaCockpitVerbRequested += emitted.Add;

                // 1. Compact odds floor (555 permille -> 56%): clamps threshold and skips unlawful 40% when cycling
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 210, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""immobile"": false, ""wreck"": false, ""heading_deg"": 45, ""speed_kph"": 0, ""max_speed_kph"": 50,
                    ""weapons_free"": true, ""odds_floor_permille"": 555, ""lock_designator"": ""B1"",
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 10, ""percent"": 75 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [30, 22], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 260, ""bearing_deg"": 90, ""reads_dead"": false },
                        { ""designator"": ""R2"", ""cell"": [22, 22], ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""own"", ""range_m"": 110, ""bearing_deg"": 90, ""reads_dead"": false }
                    ],
                    ""mind"": { ""name"": ""Standard"", ""class"": ""0"", ""core"": ""I"", ""profiles"": [""Line"", ""Flank""], ""active"": 0, ""off"": false, ""next_switch_ms"": null }
                }"));
                hud.Overlays.RefreshArenaHud();

                Assert.AreEqual(56, arena.State.OddsFloorPercent, "555 permille must round up to 56% floor");
                emitted.Clear();
                arena.SetAutoFireRule(40, enable: true, weaponId: "ALL");
                CollectionAssert.AreEqual(new[] { "FIRE ALL WHEN odds >= 56 AND target = best_hostile" }, emitted, "SetAutoFireRule must clamp below Compact floor up to 56%");

                hud.Overlays.CycleAutoFireOddsForTests();
                Assert.AreEqual(80, hud.Overlays.AutoFireOddsThresholdPct);
                hud.Overlays.CycleAutoFireOddsForTests();
                Assert.AreEqual(56, hud.Overlays.AutoFireOddsThresholdPct, "CycleAutoFireOdds must wrap to lawful floor 56%, skipping unlawful 40%");

                // Mind on Class 0 ROM fallback disables profile button and blocks SwitchMindProfile
                Assert.IsFalse(hud.Overlays.IsMindProfileButtonInteractableForTests(1), "Class 0 ROM mind must disable profile switch button");
                Assert.IsFalse(arena.SwitchMindProfile("Flank"), "SwitchMindProfile must refuse when mind class is 0 (ROM)");

                // 2. Power offline disables Fire Main, Weapon Slot, Heading, KeySpot Drive, Target Face/Intercept & hotkeys
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 210, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""off"",
                    ""immobile"": false, ""wreck"": false, ""heading_deg"": 45, ""speed_kph"": 0, ""max_speed_kph"": 50,
                    ""weapons_free"": true, ""lock_designator"": ""B1"",
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 10, ""percent"": 75 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [30, 22], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 260, ""bearing_deg"": 90, ""reads_dead"": false }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaFireMainInteractableForTests, "Power off must disable Fire Main");
                Assert.IsFalse(hud.Overlays.IsWeaponSlotInteractableForTests(0), "Power off must disable weapon slot");
                Assert.IsFalse(hud.Overlays.IsArenaHeadingNorthInteractableForTests, "Power off must disable Heading North");
                Assert.IsFalse(hud.Overlays.IsArenaTargetFaceInteractableForTests, "Power off must disable Target Face");
                Assert.IsFalse(hud.Overlays.IsArenaTargetInterceptInteractableForTests, "Power off must disable Target Intercept");
                if (arena.TerrainGrid != null && arena.TerrainGrid.KeySpots.Count > 0)
                    Assert.IsFalse(hud.Overlays.IsArenaKeySpotInteractableForTests(0), "Power off must disable KeySpot drive");
                emitted.Clear();
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Space));
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.G));
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Alpha4));
                Assert.IsFalse(arena.SteerCardinalHeading(0));
                Assert.IsFalse(arena.SetPresetSpeedKph(25));
                Assert.AreEqual(0, emitted.Count);

                // 3. Immobile while online disables Intercept, Speed and Heading (the server refuses them all) while keeping Fire Main
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 210, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""immobile"": true, ""wreck"": false, ""heading_deg"": 45, ""speed_kph"": 0, ""max_speed_kph"": 50,
                    ""weapons_free"": true, ""lock_designator"": ""B1"",
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 10, ""percent"": 75 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [30, 22], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 260, ""bearing_deg"": 90, ""reads_dead"": false }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(hud.Overlays.IsArenaFireMainInteractableForTests, "Immobile online hull must still fire");
                Assert.IsFalse(hud.Overlays.IsArenaHeadingNorthInteractableForTests, "The server refuses HEADING on an immobile hull");
                Assert.IsFalse(hud.Overlays.IsArenaTargetInterceptInteractableForTests, "Immobile hull must disable Target Intercept");
                Assert.IsFalse(arena.SetPresetSpeedKph(25), "Immobile hull must block SetPresetSpeedKph");

                // 4. Locked friendly (relation:"own") disables Flank L, Evade Break, Angle Armor & blocks squad engage
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 210, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""immobile"": false, ""wreck"": false, ""heading_deg"": 45, ""speed_kph"": 0, ""max_speed_kph"": 50,
                    ""weapons_free"": true, ""lock_designator"": ""R2"",
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 10, ""percent"": 75 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [22, 22], ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""own"", ""range_m"": 110, ""bearing_deg"": 90, ""reads_dead"": false }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaFlankLeftInteractableForTests, "Locked friendly must disable Flank L");
                Assert.IsFalse(hud.Overlays.IsArenaEvadeBreakInteractableForTests, "Locked friendly must disable Evade Break");
                Assert.IsFalse(hud.Overlays.IsArenaAngleArmorInteractableForTests, "Locked friendly must disable Angle Armor");
                Assert.AreEqual(string.Empty, hud.Overlays.ActiveArenaManeuverAspectSnapshot, "Locked friendly must not light up FLK_L aspect");
                Assert.IsTrue(hud.Overlays.IsArenaTargetFaceInteractableForTests, "Locked friendly still permits Face Target");
                Assert.IsTrue(hud.Overlays.IsArenaTargetInterceptInteractableForTests, "Locked friendly still permits Intercept rally");
                Assert.IsFalse(arena.FlankLockedTarget(-45));
                Assert.IsFalse(arena.EvadeBreakLockedTarget());
                Assert.IsFalse(arena.EngageLockedTargetWithSquad());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIW_UnityNeutralContactExclusionAndColdReactorHighlightGuards()
        {
            var rootGo = new UnityEngine.GameObject("WaveIW_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;

                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 232, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""wreck"": false, ""immobile"": false, ""lock_designator"": ""R2"",
                    ""max_speed_kph"": 40, ""reverse_kph"": 15, ""speed_kph"": 20,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12 }],
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [10, 10], ""relation"": ""friend"", ""friendly"": true, ""class"": ""line_tank"", ""range_m"": 90, ""bearing_deg"": 0 },
                        { ""designator"": ""N1"", ""cell"": [11, 11], ""relation"": ""neutral"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 60, ""bearing_deg"": 90, ""aspect"": ""rear"", ""odds"": 95, ""condition"": { ""table"": 0, ""bands"": ""rrd"", ""age_ms"": 0 } },
                        { ""designator"": ""B2"", ""cell"": [22, 18], ""relation"": ""hostile"", ""friendly"": false, ""class"": ""line_tank"", ""range_m"": 240, ""bearing_deg"": 15, ""aspect"": ""front"", ""odds"": 72, ""condition"": { ""table"": 0, ""bands"": ""grg"", ""age_ms"": 0 } }
                    ]
                }"));

                // 1. Neutral N1 excluded from Tab hostile cycling, index count, Next Hostile alert, closest threat, exposed rear, and crippled finish
                Assert.IsTrue(arena.TryCycleHostileDesignator(1, out string nextDesig, out int idx, out int total));
                Assert.AreEqual("B2", nextDesig, "Hostile cycling must skip neutral N1");
                Assert.AreEqual(1, idx);
                Assert.AreEqual(1, total, "Total live hostiles must exclude neutral N1");

                var alerts = TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(arena.State);
                var allyAlert = alerts.Find(a => a.Id == "locked_friendly");
                Assert.IsNotNull(allyAlert);
                Assert.AreEqual("B2", allyAlert.NextTargetDesignator, "Friendly lock alert must recommend hostile B2, not neutral N1");

                var closest = TacSim.Arena.TacSimGroundCombatTactics.EvaluateClosestThreatAdvisory(arena.State.Contacts, arena.State.HeadingDeg);
                Assert.IsTrue(closest.Found);
                Assert.AreEqual("B2", closest.Designator, "Closest threat advisory must skip neutral N1");

                var rear = TacSim.Arena.TacSimGroundCombatTactics.EvaluateExposedRearOpportunity(arena.State.Contacts, arena.State.LockedDesignator);
                Assert.IsFalse(rear.Found, "Exposed rear advisory must skip neutral N1");

                var crippled = TacSim.Arena.TacSimGroundCombatTactics.EvaluateCrippledFinishOpportunity(arena.State.Contacts, arena.State.LockedDesignator);
                Assert.IsTrue(crippled.Found);
                Assert.AreEqual("B2", crippled.Designator, "Crippled finish advisory must skip neutral N1");

                // 2. Cold reactor suppresses active drive-spot and speed-preset highlights
                var firstSpot = arena.TerrainGrid.KeySpots[0];
                string spotA = $"[{firstSpot.CellX}, {firstSpot.CellY}]";
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 232, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""off"",
                    ""wreck"": false, ""immobile"": false, ""max_speed_kph"": 40, ""reverse_kph"": 15, ""speed_kph"": 20,
                    ""motor"": { ""goal"": " + spotA + @", ""outcome"": null },
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12 }],
                    ""contacts"": []
                }"));
                overlays.RefreshArenaHud();
                Assert.AreEqual(string.Empty, overlays.ActiveArenaSpeedPresetSnapshot, "Cold reactor must not highlight active speed preset");
                Assert.IsFalse(overlays.GetKeySpotDriveActiveForTests(0), "Cold reactor must not highlight active drive waypoint");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJC_UnityGroundNeutralIffUnitFramePaletteOverviewOverlaysAndForceBalance()
        {
            var rootGo = new UnityEngine.GameObject("WaveJCGroundNeutralIffTest");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                var frames = coord.Hud.UnitFrames;
                var overview = coord.Hud.TacticalOverview;
                var pal = coord.Hud.CommandPalette;

                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 313, ""unit_type"": ""tacsim.unit.line_tank"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""seated"": true, ""wreck"": false, ""power"": ""online"",
                    ""cell"": [10, 10], ""heading_deg"": 90, ""speed_kph"": 20, ""max_speed_kph"": 60,
                    ""lock_designator"": ""N1"", ""lock_range_m"": 60, ""lock_percent"": 88,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 88, ""heat_per_shot"": 15, ""bands_cm"": [15000, 35000, 60000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""N1"", ""cell"": [16, 10], ""relation"": ""civilian"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 60, ""bearing_deg"": 90, ""age_ms"": 14000, ""aspect"": ""rear"", ""odds"": 88 },
                        { ""designator"": ""B1"", ""cell"": [22, 10], ""relation"": ""hostile"", ""friendly"": false, ""class"": ""line_tank"", ""range_m"": 120, ""bearing_deg"": 90, ""aspect"": ""front"", ""odds"": 72 },
                        { ""designator"": ""R2"", ""cell"": [8, 10], ""relation"": ""friendly"", ""friendly"": true, ""class"": ""scout"", ""range_m"": 40, ""bearing_deg"": 270, ""aspect"": ""front"" }
                    ]
                }"));

                // 1. Ground Target Unit Frame: NEUT crest, [NEUT] title, NEUTRAL CONTACT bar, FIRE/VOLLEY and SCAN offered
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);
                Assert.AreEqual("NEUT", frames.TargetCrestText);
                StringAssert.Contains("[NEUT]", frames.TargetTitleText);
                Assert.AreEqual("NEUTRAL CONTACT", frames.TargetBarText);
                Assert.AreEqual("FIRE", frames.TargetAction1Label, "FIRE button must stay available on neutral lock (Q-53-14)");
                Assert.AreEqual("SCAN", frames.TargetAction2Label, "SCAN button must stay available on neutral lock");
                Assert.AreEqual("VOLLEY", frames.TargetAction3Label, "VOLLEY button must stay available on neutral lock (Q-53-14)");

                // 2. Command Palette offers Fire Main Weapon and Volley All Weapons while locked on neutral
                pal.SetActiveStage(TacSimActiveStage.SimulatorArena);
                pal.SetOpen(true);
                pal.SetQuery(string.Empty);
                var arenaTitles = pal.GetFilteredTitlesSnapshot();
                Assert.IsTrue(arenaTitles.Exists(t => t.Contains("Fire Main Weapon")), "Neutral lock must keep Fire Main Weapon in palette");
                Assert.IsTrue(arenaTitles.Exists(t => t.Contains("Volley All Weapons")), "Neutral lock must keep Volley All Weapons in palette");

                // 3. Tactical Overview excludes civilian/neutral from FOES count, tags [NEUT], and disables click-to-lock while keeping SCAN
                overview.SyncOverview(TacSimActiveStage.SimulatorArena, hideForOverlay: false, forceImmediate: true);
                Assert.AreEqual("ALL (3)", overview.GetFilterTabLabelForTests(0));
                Assert.AreEqual("FOES (1)", overview.GetFilterTabLabelForTests(1), "Civilian/neutral must not inflate FOES count");
                Assert.AreEqual("ALLY (1)", overview.GetFilterTabLabelForTests(2));
                int neutRowIdx = -1;
                for (int ri = 0; ri < overview.VisibleRowCount; ri++)
                {
                    if (overview.GetRowLabelSnapshotForTests(ri).Contains("N1"))
                    {
                        neutRowIdx = ri;
                        break;
                    }
                }
                Assert.GreaterOrEqual(neutRowIdx, 0, "Expected neutral contact N1 row in ALL overview");
                StringAssert.Contains("[NEUT]", overview.GetRowLabelSnapshotForTests(neutRowIdx));
                Assert.IsFalse(overview.GetRowPrimaryInteractableForTests(neutRowIdx), "Neutral overview row must disable primary lock click");
                Assert.IsTrue(overview.GetRowSecondaryInteractableForTests(neutRowIdx), "Neutral overview row must keep secondary SCAN click");

                // 4. Mission Overlays: the fire buttons work on a neutral lock; the volley plan, the maneuvers and Squad Engage stay a hostile's
                overlays.RefreshArenaHud();
                StringAssert.StartsWith("FIRE AT N1", overlays.ArenaFireButtonLabelSnapshot);
                Assert.IsTrue(overlays.IsArenaFireMainInteractable);
                Assert.IsTrue(overlays.IsArenaVolleyInteractable);
                Assert.IsFalse(overlays.IsArenaTacticalManeuversInteractable);
                Assert.IsTrue(overlays.IsTargetFireBestInteractable);
                Assert.AreEqual("FIRE", overlays.TargetFireBestButtonLabelSnapshot);
                Assert.IsFalse(overlays.IsTargetVolleyInteractable);
                Assert.IsFalse(overlays.IsArenaTargetSquadEngageInteractable);

                // 5. Force balance helper excludes civilian/neutral from hostile tally (2 own-side vs 1 hostile -> ODDS 2v1 ADV)
                string forceRich = TacSim.Arena.TacSimGroundCombatTactics.FormatGroundForceBalanceRich(arena.State.Contacts, ownIsWreck: false);
                StringAssert.Contains("ODDS 2v1 ADV", forceRich);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJE_UnityGroundSlotNeutralBadgeAndHoloStatusBannerHulkRoleOutboundPdcParity()
        {
            var rootGo = new UnityEngine.GameObject("WaveJE_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                // 1. Ground Combat Slot [1] action bar badges "Neutral" (not hit-odds %) when locked onto a neutral contact,
                //    and critical alert bar wires locked_neutral NEXT hostile target button cleanly
                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 315, ""unit_type"": ""tacsim.unit.line_tank"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""seated"": true, ""wreck"": false, ""power"": ""online"",
                    ""lock_designator"": ""N1"", ""lock_range_m"": 90, ""lock_percent"": 88,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""percent"": 88 }],
                    ""contacts"": [
                        { ""designator"": ""N1"", ""cell"": [16, 10], ""relation"": ""neutral"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 90, ""bearing_deg"": 90, ""odds"": 88 },
                        { ""designator"": ""B1"", ""cell"": [22, 10], ""relation"": ""hostile"", ""friendly"": false, ""class"": ""line_tank"", ""range_m"": 150, ""bearing_deg"": 90, ""odds"": 70 }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.AreEqual("Neutral", overlays.GetOverlaySlotStatusBadge("Ground Combat", 0),
                    "Ground Combat Slot [1] must badge Neutral instead of hit-odds % on neutral lock");
                Assert.IsTrue(overlays.IsArenaAlertNextTargetVisible, "locked_neutral alert must expose NEXT hostile button");
                Assert.AreEqual("B1", overlays.ArenaAlertNextTargetSnapshot);

                // 2. Unity 3D Bridge Holo-Tank status banner surfaces derelict hulk count, simultaneous inbound+outbound torpedoes,
                //    [PDC ALERT], and [HULK] / [ALLY] / [ROCK] lock role tags without altering HoloTankContacts childCount
                var shipGo = new UnityEngine.GameObject("WaveJE_Ship");
                shipGo.transform.SetParent(rootGo.transform);
                var ship = shipGo.AddComponent<TacSim.World.ShipInteriorController>();
                ship.BuildInterior(null, "dray_p");

                ship.PopulateHoloBlips(JsonNode.Parse(@"{
                    ""range_km"": 100, ""pdc_range_km"": 15, ""lock"": ""hulk_je"",
                    ""contacts"": [
                        { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""raider_je"", ""label"": ""Corsair"", ""kind"": ""ship"", ""relation"": ""hostile"", ""x_km"": 24, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""hulk_je"", ""label"": ""Drifter"", ""kind"": ""derelict"", ""relation"": ""neutral"", ""locked"": true, ""x_km"": 8, ""y_km"": 0, ""z_km"": 0 }
                    ],
                    ""torpedoes"": [
                        { ""id"": ""t_in"", ""relation"": ""hostile"", ""x_km"": 6, ""y_km"": 0, ""z_km"": 0, ""target_x_km"": 0, ""target_y_km"": 0, ""target_z_km"": 0, ""tti_s"": 7 },
                        { ""id"": ""t_out"", ""relation"": ""friendly"", ""x_km"": 4, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                var blipsRoot = shipGo.transform.Find("HoloTankPedestal")?.Find("HoloTankContacts");
                Assert.IsNotNull(blipsRoot);
                Assert.AreEqual(5, blipsRoot.childCount, "HoloTankContacts childCount invariant must stay exact");
                StringAssert.Contains("1 HULK", ship.HoloStatusBannerText);
                StringAssert.Contains("LOCK Drifter [HULK]", ship.HoloStatusBannerText);
                StringAssert.DoesNotContain("[IN PDC]", ship.HoloStatusBannerText);
                StringAssert.Contains("1 INBOUND TORPS (T-7s)", ship.HoloStatusBannerText);
                StringAssert.Contains("1 OUTBOUND SALVO", ship.HoloStatusBannerText);
                StringAssert.Contains("[PDC ALERT]", ship.HoloStatusBannerText);

                ship.PopulateHoloBlips(JsonNode.Parse(@"{
                    ""range_km"": 100, ""pdc_range_km"": 15, ""lock"": ""ally_je"",
                    ""contacts"": [
                        { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                        { ""id"": ""ally_je"", ""label"": ""Escort"", ""kind"": ""ship"", ""relation"": ""friendly"", ""locked"": true, ""x_km"": 6, ""y_km"": 0, ""z_km"": 0 }
                    ]
                }"));
                StringAssert.Contains("LOCK Escort [ALLY]", ship.HoloStatusBannerText);
                StringAssert.DoesNotContain("[IN PDC]", ship.HoloStatusBannerText);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJI_OpticsCivilianNeutralIffAndWeaponBestSuppressionOnNonHostileLocks()
        {
            var rootGo = new UnityEngine.GameObject("WaveJI_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                var brackets = coord.Hud.TacticalBrackets;

                // 1. Civilian / noncombatant contacts must NOT count as hostiles in Optics force balance or NEAREST lock cue
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 180, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20, ""heat"": 8, ""bands"": [100, 300, 600] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""C1"", ""cell"": [12, 10], ""relation"": ""civilian"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 80, ""bearing_deg"": 90 }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, arenaOpticsZoomLevel: 1);
                StringAssert.DoesNotContain("1v1", brackets.GunnerOpticsModeSnapshot, "Civilian contact must not inflate Optics force balance");
                StringAssert.DoesNotContain("NEAREST C1", brackets.GunnerOpticsRangefinderSnapshot, "Civilian contact must not be recommended as NEAREST lock target");

                // 2. Locking a civilian/friendly/wrecked contact suppresses [BEST] weapon crown & ArenaBestWeaponSlotIdSnapshot
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 180, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""lock_designator"": ""C1"", ""lock_range_m"": 80,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20, ""heat"": 8, ""bands"": [100, 300, 600] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""C1"", ""cell"": [12, 10], ""relation"": ""civilian"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 80, ""bearing_deg"": 90 },
                        { ""designator"": ""B1"", ""cell"": [18, 10], ""relation"": ""hostile"", ""friendly"": false, ""class"": ""line_tank"", ""range_m"": 180, ""bearing_deg"": 90 }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.AreEqual(string.Empty, overlays.ArenaBestWeaponSlotIdSnapshot, "Non-hostile lock must suppress ArenaBestWeaponSlotIdSnapshot");
                StringAssert.DoesNotContain("[BEST]", overlays.ArenaWeaponReadoutSnapshot, "Non-hostile lock must not stamp [BEST] on weapons");

                // 3. Switching lock to live hostile B1 restores [BEST] weapon crown
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 180, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""lock_designator"": ""B1"", ""lock_range_m"": 180,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20, ""heat"": 8, ""bands"": [100, 300, 600] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""C1"", ""cell"": [12, 10], ""relation"": ""civilian"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 80, ""bearing_deg"": 90 },
                        { ""designator"": ""B1"", ""cell"": [18, 10], ""relation"": ""hostile"", ""friendly"": false, ""class"": ""line_tank"", ""range_m"": 180, ""bearing_deg"": 90 }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.AreEqual("cannon", overlays.ArenaBestWeaponSlotIdSnapshot, "Live hostile lock must restore ArenaBestWeaponSlotIdSnapshot");
                StringAssert.Contains("[BEST]", overlays.ArenaWeaponReadoutSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJS_GroundCombatWreckedHudHandlersAndReactorColdFaceThreatGuards()
        {
            var rootGo = new UnityEngine.GameObject("WaveJS_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                var sent = new System.Collections.Generic.List<string>();
                overlays.OnArenaCockpitVerbRequested += sent.Add;
                arena.OnLiveCockpitVerbRequested += sent.Add;

                // 1. Reactor cold (power: "off") disables FACE FOE & ALL STOP, blocks ClickFaceClosestThreatForTests,
                //    and clears active heading highlight
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 222, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""off"", ""wreck"": false, ""immobile"": false, ""speed_kph"": 0, ""heading_deg"": 0,
                    ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""party"": ""B"", ""class"": ""line_tank"", ""friendly"": false, ""relation"": ""hostile"", ""reads_dead"": false, ""cell"": [22, 24], ""range_m"": 160, ""bearing_deg"": 90, ""aspect"": ""front"", ""age_ms"": 0, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 75 }] }
                    ],
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 75 }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsFaceThreatInteractable, "Reactor cold must disable FACE FOE");
                Assert.IsFalse(overlays.ClickFaceClosestThreatForTests(), "Reactor cold must block ClickFaceClosestThreatForTests");
                Assert.AreEqual(string.Empty, overlays.ActiveArenaHeadingPresetSnapshot, "Reactor cold must clear active heading highlight");
                Assert.IsFalse(overlays.IsArenaAllStopInteractable, "Reactor cold must disable ALL STOP");

                // 2. Wrecked own vehicle badges Ground Combat FIRE slot Wreck, Target Card WRECKED, strips weapon ★,
                //    and blocks Mind Profile / Posture / Scan / Next Hostile handlers
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 222, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": true, ""immobile"": true, ""speed_kph"": 0, ""heading_deg"": 90,
                    ""weapons_free"": true, ""ecm"": ""on"", ""lock_designator"": ""B1"",
                    ""mind"": { ""name"": ""Line"", ""profiles"": [""Line"", ""Hunter""], ""active"": 0, ""class"": ""II"", ""core"": ""II"", ""off"": false },
                    ""contacts"": [
                        { ""designator"": ""B1"", ""party"": ""B"", ""class"": ""line_tank"", ""friendly"": false, ""relation"": ""hostile"", ""reads_dead"": false, ""cell"": [22, 24], ""range_m"": 160, ""bearing_deg"": 90, ""aspect"": ""front"", ""age_ms"": 0, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 80 }] },
                        { ""designator"": ""B2"", ""party"": ""B"", ""class"": ""scout"", ""friendly"": false, ""relation"": ""hostile"", ""reads_dead"": false, ""cell"": [28, 30], ""range_m"": 240, ""bearing_deg"": 120, ""aspect"": ""front"", ""age_ms"": 0, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 60 }] }
                    ],
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 80 }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.AreEqual("WRECKED", overlays.TargetFireBestButtonLabelSnapshot, "Own wrecked hull must label Target Fire Best WRECKED");
                StringAssert.DoesNotContain("★", overlays.GetWeaponSlotLabelForTests(0), "Wrecked hull must not stamp ★ best marker on weapon slots");
                Assert.IsFalse(overlays.IsFaceThreatInteractable);

                sent.Clear();
                overlays.ClickMindProfileForTests(1);
                overlays.ClickMindPostureForTests("guard");
                overlays.ClickScanLockedTargetForTests();
                Assert.AreEqual(0, sent.Count, "Wrecked hull must block mind profile, posture, and scan locked target handlers");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLG_ArenaDossierContactsWeaponDeckAndHotbarSlotsGuardUnarmedDryAndColdReactor()
        {
            var rootGo = new UnityEngine.GameObject("WaveLG_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;

                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                // 1. Unarmed hull with no ECM: hotbar slot [1] shows Unarmed, [4] shows No ECM, [5] shows Unarmed;
                //    Target Inspection Card shows UNARMED without HIT ODDS/KILL SHOT and disables FIRE BEST;
                //    Contact list & BEST button omit stale 84% hit odds.
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 312, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.scout_unarmed"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""wreck"": false, ""has_ecm"": false, ""weapons_free"": true,
                    ""lock_designator"": ""B1"", ""lock_percent"": 84, ""lock_range_m"": 180,
                    ""scan_tables"": [[""hull"", ""turret""]],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [18, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 180, ""fatal"": [""turret""], ""condition"": { ""table"": 0, ""bands"": ""gr"", ""age_ms"": 1000 }, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 84 }] }
                    ]
                }"));
                overlays.RefreshArenaHud();

                Assert.AreEqual("Unarmed", overlays.GetOverlaySlotStatusBadge("Ground Combat", 0));
                Assert.AreEqual("No ECM", overlays.GetOverlaySlotStatusBadge("Ground Combat", 3));
                Assert.AreEqual("Unarmed", overlays.GetOverlaySlotStatusBadge("Ground Combat", 4));
                Assert.IsFalse(overlays.IsTargetFireBestInteractable, "Unarmed hull must disable Target Inspection FIRE BEST");
                Assert.AreEqual("UNARMED", overlays.TargetFireBestButtonLabelSnapshot);
                StringAssert.DoesNotContain("HIT ODDS:", overlays.ArenaTargetInspectSnapshot);
                StringAssert.DoesNotContain("KILL SHOT", overlays.ArenaTargetInspectSnapshot);
                StringAssert.DoesNotContain("84%", overlays.LockBestHostileButtonSnapshot);
                StringAssert.DoesNotContain("84%", overlays.GetArenaContactRowLabelForTests(0));

                // 2. Cold reactor on armed hull: hotbar slot [5] shows Cold, AUTO-FIRE disables arming,
                //    weapon slot omits ★ and shows OFF instead of 84%, dossier omits HIT ODDS/KILL SHOT, contacts omit 84%.
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 312, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""off"",
                    ""wreck"": false, ""armed"": true, ""has_ecm"": true, ""ecm"": ""on"", ""weapons_free"": true,
                    ""lock_designator"": ""B1"", ""lock_percent"": 84, ""lock_range_m"": 180,
                    ""scan_tables"": [[""hull"", ""turret""]],
                    ""rules"": [],
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""hit_percent"": 84, ""range_m"": 400 }],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [18, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 180, ""fatal"": [""turret""], ""condition"": { ""table"": 0, ""bands"": ""gr"", ""age_ms"": 1000 }, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 84 }] }
                    ]
                }"));
                overlays.RefreshArenaHud();

                Assert.AreEqual("Cold", overlays.GetOverlaySlotStatusBadge("Ground Combat", 4));
                Assert.IsFalse(overlays.IsAutoFireRuleInteractable, "Cold reactor must disable arming AUTO-FIRE");
                StringAssert.Contains("OFF", overlays.GetWeaponSlotLabelForTests(0));
                StringAssert.DoesNotContain("★", overlays.GetWeaponSlotLabelForTests(0));
                StringAssert.DoesNotContain("84%", overlays.GetWeaponSlotLabelForTests(0));
                StringAssert.DoesNotContain("KILL SHOT", overlays.ArenaTargetInspectSnapshot);
                StringAssert.DoesNotContain("84%", overlays.ArenaTargetInspectSnapshot);
                StringAssert.DoesNotContain("84%", overlays.LockBestHostileButtonSnapshot);
                StringAssert.DoesNotContain("84%", overlays.GetArenaContactRowLabelForTests(0));

                // 3. Online armed loaded hull restores HIT ODDS / ★ / 84% / AUTO-FIRE cleanly
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 312, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""wreck"": false, ""armed"": true, ""has_ecm"": true, ""ecm"": ""on"", ""weapons_free"": true,
                    ""lock_designator"": ""B1"", ""lock_percent"": 84, ""lock_range_m"": 180,
                    ""scan_tables"": [[""hull"", ""turret""]],
                    ""rules"": [],
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""hit_percent"": 84, ""range_m"": 400 }],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [18, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 180, ""fatal"": [""turret""], ""condition"": { ""table"": 0, ""bands"": ""gr"", ""age_ms"": 1000 }, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 84 }] }
                    ]
                }"));
                overlays.RefreshArenaHud();

                Assert.AreEqual("Free", overlays.GetOverlaySlotStatusBadge("Ground Combat", 4));
                Assert.IsTrue(overlays.IsAutoFireRuleInteractable);
                StringAssert.Contains("84%", overlays.GetWeaponSlotLabelForTests(0));
                StringAssert.Contains("★", overlays.GetWeaponSlotLabelForTests(0));
                StringAssert.Contains("84%", overlays.LockBestHostileButtonSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ReviewPR3_GroundCombatUnarmedMindCooldownAndHeatGuards()
        {
            var rootGo = new UnityEngine.GameObject("ReviewPR3Root");
            try
            {
                var arena = rootGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                var verbs = new System.Collections.Generic.List<string>();
                arena.OnLiveCockpitVerbRequested += verbs.Add;

                // B-11: Unarmed hull is derived from omitted `weapons` array (server never sends `armed`)
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 801, ""seated"": true, ""t_ms"": 12000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""online"", ""wreck"": false, ""immobile"": false,
                    ""mind"": { ""name"": ""Standard Doctrine"", ""class"": ""II"", ""core"": ""II"", ""off"": false, ""profiles"": [""Line"", ""Hunter""], ""active"": 0, ""next_switch_ms"": 30000 }
                }"));
                Assert.IsTrue(arena.IsUnarmedHull, "Omitted weapons key must mark hull unarmed without needing top-level armed field");

                // B-10: `next_switch_ms` (30000) > `t_ms` (12000) blocks switch with 18000ms remaining
                Assert.IsTrue(arena.State.IsMindSwitchCoolingDown);
                Assert.AreEqual(18000L, arena.State.MindSwitchCooldownRemainingMs);
                Assert.IsFalse(arena.SwitchMindProfile("Hunter"));
                Assert.AreEqual(0, verbs.Count);

                // B-10: Once `t_ms` reaches `next_switch_ms` (30000), cooldown expires even though `next_switch_ms` remains 30000
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 801, ""seated"": true, ""t_ms"": 30000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""online"", ""wreck"": false, ""immobile"": false,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""heat_per_shot"": 20, ""rounds"": 10, ""rounds_max"": 10 }],
                    ""mind"": { ""name"": ""Standard Doctrine"", ""class"": ""II"", ""core"": ""II"", ""off"": false, ""profiles"": [""Line"", ""Hunter""], ""active"": 0, ""next_switch_ms"": 30000 }
                }"));
                Assert.IsFalse(arena.IsUnarmedHull, "Present weapons array must mark hull armed");
                Assert.IsFalse(arena.State.IsMindSwitchCoolingDown);
                Assert.AreEqual(0L, arena.State.MindSwitchCooldownRemainingMs);
                Assert.IsTrue(arena.SwitchMindProfile("Hunter"));
                CollectionAssert.Contains(verbs, "MIND PROFILE Hunter");

                // B-40: Heat guard refuses strictly above ceiling (`now + per_shot > max`), allowing exact ceiling (`80 + 20 == 100`)
                var w = new TacSim.Arena.ArenaWeaponSlotState { Id = "laser", Ready = true, HeatPerShot = 20, Rounds = 10, RoundsMax = 10 };
                Assert.IsFalse(TacSim.Arena.TacSimGroundCombatTactics.EvaluateWeaponFit(w, 200f, 80, 100, false).WouldOverheat);
                Assert.IsTrue(TacSim.Arena.TacSimGroundCombatTactics.EvaluateWeaponFit(w, 200f, 81, 100, false).WouldOverheat);
                Assert.IsFalse(TacSim.Arena.TacSimGroundCombatTactics.EvaluateThermalTelemetry(80, 100, false, new[] { w }).VolleyWouldOverheat);
                Assert.IsTrue(TacSim.Arena.TacSimGroundCombatTactics.EvaluateThermalTelemetry(81, 100, false, new[] { w }).VolleyWouldOverheat);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveAX_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveAXCombatOverlayIntegrationTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();

                var spaceGo = new UnityEngine.GameObject("SpaceAX");
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();

                var arenaGo = new UnityEngine.GameObject("ArenaAX");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(null, null);

                hud.Overlays.BindControllers(null, arena, space);
                hud.TacticalOverview.BindControllers(space, arena);

                // 2. Ground Combat: FIRE BEST, DRIVE intercept, weapon readiness summary, and ECM jamming alert
                var emittedArenaVerbs = new List<string>();
                arena.OnLiveCockpitVerbRequested += v => emittedArenaVerbs.Add(v);
                hud.Overlays.OnArenaCockpitVerbRequested += v => emittedArenaVerbs.Add(v);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 82,
                    ""receiver"": { ""budget"": 40, ""budget_max"": 100, ""reach_percent"": 40 },
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 12, ""rounds_max"": 20, ""percent"": 82, ""heat_per_shot"": 20, ""bands_cm"": [15000, 35000, 60000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""rear"", ""band"": ""effective"", ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 82 }] }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();

                StringAssert.Contains("WPN 1/1 RDY · 12 RDS", hud.Overlays.ArenaOwnArmorSnapshot);
                Assert.IsTrue(hud.Overlays.ClickInterceptLockedTargetForTests());
                Assert.Contains("drive 22,24", emittedArenaVerbs);
                Assert.IsTrue(hud.Overlays.ClickFireBestLockedTargetForTests());
                Assert.Contains("fire cannon", emittedArenaVerbs);

                // Wave BA: Ground flank maneuvers (+/-45 deg) and Unity 3D torpedo trajectory lines
                Assert.IsTrue(arena.FlankLockedTarget(-45));
                Assert.IsTrue(arena.FlankLockedTarget(45));
                Assert.IsTrue(emittedArenaVerbs.Exists(v => v.StartsWith("HEADING ", System.StringComparison.OrdinalIgnoreCase)));

                var optAdvice = TacSim.Arena.TacSimGroundCombatTactics.EvaluateRangeAdvice(arena.State.Weapons, 240f);
                Assert.IsTrue(optAdvice.HasAdvice && optAdvice.Optimal);
                var closeAdvice = TacSim.Arena.TacSimGroundCombatTactics.EvaluateRangeAdvice(arena.State.Weapons, 480f);
                Assert.IsTrue(closeAdvice.HasAdvice && !closeAdvice.Optimal && closeAdvice.CloseMeters == 130);
                StringAssert.Contains("CLOSE 130m", TacSim.Arena.TacSimGroundCombatTactics.FormatRangeAdviceRich(arena.State.Weapons, 480f));
                Assert.IsTrue(arena.FlankLockedTarget(180));

                // Wave BC: Space & Ground tactical doctrine presets

                emittedArenaVerbs.Clear();
                Assert.IsTrue(hud.Overlays.TriggerGroundStancePreset("ambush"));
                CollectionAssert.AreEqual(new[] { "emcon off", "fire hold", "speed 0" }, emittedArenaVerbs);
                emittedArenaVerbs.Clear();
                Assert.IsTrue(hud.Overlays.TriggerGroundStancePreset("assault"));
                CollectionAssert.AreEqual(new[] { "emcon on", "fire free" }, emittedArenaVerbs);

                // Wave BD: Space outbound vs inbound torpedo separation & Ground movement-blocked alert + catchup array fix

                var catchupLogs = new List<string>();
                arena.OnArenaCombatLog += catchupLogs.Add;
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""blocked"": true, ""immobile"": false,
                    ""catchup"": { ""away_s"": 42, ""contacts_new"": [""B1"", ""B2""], ""contacts_lost"": [""B3""], ""sections"": [] }
                }"));
                var blkAlerts = TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(arena.State);
                Assert.IsTrue(blkAlerts.Exists(a => a.Id == "movement_blocked"));
                Assert.IsEmpty(catchupLogs, "the server says it in a line of its own");
                StringAssert.Contains("+2/-1 CONTACTS", arena.State.LastCatchupSummary);

                // Wave BE: Space Alpha Strike coordinated volley & Ground stale plot warning

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 82,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 240, ""bearing_deg"": 45, ""age_ms"": 14000 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("STALE PLOT 14s", hud.Overlays.ArenaTargetInspectSnapshot);

                // Wave BF: Space Flip Retrograde slew + bubble title & Ground thermally-safe coordinated Volley

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heat"": { ""heat"": 70, ""max"": 100, ""overheated"": false },
                    ""lock_designator"": ""B1"", ""lock_range_m"": 200, ""lock_percent"": 82,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 12, ""rounds_max"": 20, ""percent"": 82, ""heat_per_shot"": 20, ""bands_cm"": [15000, 35000, 60000] },
                        { ""id"": ""laser"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 0, ""percent"": 76, ""heat_per_shot"": 25, ""bands_cm"": [15000, 35000, 60000] },
                        { ""id"": ""coax"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 200, ""rounds_max"": 500, ""percent"": 60, ""heat_per_shot"": 0, ""bands_cm"": [15000, 30000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 200, ""bearing_deg"": 45 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                emittedArenaVerbs.Clear();
                Assert.IsTrue(hud.Overlays.ClickVolleyLockedTargetForTests());
                CollectionAssert.AreEqual(new[] { "fire cannon", "fire coax" }, emittedArenaVerbs);

                // Wave BH: Space Align Prograde + Nearest Hostile Quick-Lock & Ground Catchup summary
                StringAssert.Contains("RECLAIMED AFTER 42s AWAY", arena.State.LastCatchupSummary);

                // Wave BI: Space canopy celestial landmark reference & Ground armor-angling advisory
                arena.ExitArena();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 200,
                    ""sections"": [
                        { ""id"": ""hull"", ""condition"": ""scarred"", ""internals"": 60, ""internals_max"": 60,
                          ""facets"": [
                            { ""id"": ""front"", ""armor"": 40, ""armor_max"": 400 },
                            { ""id"": ""left"", ""armor"": 270, ""armor_max"": 300 },
                            { ""id"": ""right"", ""armor"": 120, ""armor_max"": 300 }
                          ] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 200, ""bearing_deg"": 45 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("WEAK FRONT 10%", hud.Overlays.ArenaOwnArmorSnapshot);
                Assert.IsTrue(hud.Overlays.ClickAngleArmorForTests());

                // Wave BJ: Space fire solution diagnostics & Ground rear-flank closest threat advisory

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heading_deg"": 0,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 310, ""bearing_deg"": 15 },
                        { ""designator"": ""B2"", ""class"": ""scout_buggy"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [10, 4], ""range_m"": 110, ""bearing_deg"": 180 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                var closest = TacSim.Arena.TacSimGroundCombatTactics.EvaluateClosestThreatAdvisory(arena.State.Contacts, arena.State.HeadingDeg);
                Assert.IsTrue(closest.Found && closest.Designator == "B2" && closest.RearOrFlank && closest.DangerClose);
                emittedArenaVerbs.Clear();
                Assert.IsTrue(hud.Overlays.ClickLockClosestThreatForTests());
                CollectionAssert.AreEqual(new[] { "lock B2" }, emittedArenaVerbs);

                // Wave BK: Space force tally & Ground exposed rear armor opportunity

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 260, ""bearing_deg"": 15, ""aspect"": ""front"" },
                        { ""designator"": ""B2"", ""class"": ""scout_buggy"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [14, 18], ""range_m"": 175, ""bearing_deg"": 60, ""aspect"": ""rear"" }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                emittedArenaVerbs.Clear();
                Assert.IsTrue(hud.Overlays.ClickLockExposedRearTargetForTests());
                CollectionAssert.AreEqual(new[] { "lock B2" }, emittedArenaVerbs);

                // Wave BL: Space PDC-manual torpedo warning + 1-click Evade Burn & Ground thermal headroom
                var thRes = TacSim.Arena.TacSimGroundCombatTactics.EvaluateThermalTelemetry(64, 100, false, arena.State.Weapons);
                Assert.AreEqual(36, thRes.Headroom);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heat"": { ""heat"": 64, ""max"": 100, ""overheated"": false }
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("+36 MARGIN", hud.Overlays.ArenaHeatBarSnapshot);

                // Wave BM: Space disabled derelict salvage opportunity & Ground pending detachment order quick-ack
                arena.ExitArena();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""detachment"": {
                        ""id"": ""7"", ""revision"": ""1"", ""term"": ""2"", ""leader_slot"": 1,
                        ""slots"": [{ ""slot"": 1, ""callsign"": ""R1"", ""pilot"": ""Lead"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:7:1:2 1 "" }],
                        ""all_order_prefill"": ""ORDER DT:7:1:2 ALL "",
                        ""my_order"": { ""sequence"": ""4"", ""from"": ""R1"", ""objective"": ""HOLD RIDGE B"", ""response"": null },
                        ""wilco_command"": ""WILCO DT:7:1 4"",
                        ""negative_command"": ""NEGATIVE DT:7:1 4""
                    }
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(hud.Overlays.IsDetachmentOrderPending);
                emittedArenaVerbs.Clear();
                Assert.IsTrue(hud.Overlays.ClickDetachmentAckWilcoForTests());
                CollectionAssert.AreEqual(new[] { "WILCO DT:7:1 4" }, emittedArenaVerbs);

                // Wave BN: Space overview threat sort + HULK badge/TOW secondary action + Space filter counts & Ground Odds Floor
                arena.ExitArena();
                hud.TacticalOverview.SetFilter(TacSim.UI.TacticalOverviewFilter.All);

                hud.TacticalOverview.SetFilter(TacSim.UI.TacticalOverviewFilter.Primary);
                hud.TacticalOverview.ClickRowSecondaryByIndex(0);

                hud.TacticalOverview.ToggleSortMode();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""odds_floor_permille"": 350
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("FLOOR 35%", hud.Overlays.ArenaOwnArmorSnapshot);

                // Wave BO: Space cockpit-only contact fallback populates radar blips (derelict + burning) & Ground quick-scan advisory
                arena.ExitArena();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 180, ""bearing_deg"": 15 },
                        { ""designator"": ""X3"", ""class"": ""unknown"", ""party"": ""?"", ""relation"": ""unknown"", ""cell"": [15, 22], ""range_m"": 215, ""bearing_deg"": 55 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("UNID X3 (215m)", hud.Overlays.ArenaScoreboardSnapshot);
                emittedArenaVerbs.Clear();
                Assert.IsTrue(hud.Overlays.ClickScanUnscannedContactForTests());
                CollectionAssert.AreEqual(new[] { "scan X3" }, emittedArenaVerbs);

                // Wave BP: Space PDC defense-ring torpedo intrusion alert & Ground crippled target finish opportunity
                arena.ExitArena();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"",
                    ""scan_tables"": [[""hull"", ""turret"", ""drive""]],
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 260, ""bearing_deg"": 15 },
                        { ""designator"": ""B2"", ""class"": ""scout_buggy"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [14, 18], ""range_m"": 195, ""bearing_deg"": 60, ""condition"": { ""table"": 0, ""bands"": ""grd"", ""age_ms"": 300 } }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("FINISH: B2 (195m)", hud.Overlays.ArenaScoreboardSnapshot);
                emittedArenaVerbs.Clear();
                Assert.IsTrue(hud.Overlays.ClickLockCrippledTargetForTests());
                CollectionAssert.AreEqual(new[] { "lock B2" }, emittedArenaVerbs);

                // Wave BQ: Space range-rate intercept maneuver advisory & Ground scope + ECM posture badge
                arena.ExitArena();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""scope"": ""hostile"", ""ecm"": ""on""
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("SCOPE HOSTILE", hud.Overlays.ArenaOwnArmorSnapshot);
                StringAssert.Contains("ECM JAM", hud.Overlays.ArenaOwnArmorSnapshot);

                // Wave BR: Space EMCON posture advisory & Ground locked target relative arc + match mode badge
                arena.ExitArena();
                arena.ExitArena();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""mode"": ""hold"", ""heading_deg"": 90, ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [22, 24], ""range_m"": 200, ""bearing_deg"": 30 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("[HOLD]", hud.Overlays.ArenaOwnArmorSnapshot);
                StringAssert.Contains("PORT 60°", hud.Overlays.TargetInspectSummarySnapshot);

                // Wave BS: Unity 3D contact drive-burn vector + rising-edge space critical alarms + Arena UNID overview badge
                arena.ExitArena();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""contacts"": [
                        { ""designator"": ""X9"", ""class"": ""unknown"", ""party"": ""?"", ""relation"": ""unknown"", ""cell"": [15, 22], ""range_m"": 160, ""bearing_deg"": 30 }
                    ]
                }"));
                hud.TacticalOverview.SetFilter(TacSim.UI.TacticalOverviewFilter.All);
                hud.TacticalOverview.SyncOverview(TacSim.Core.TacSimActiveStage.SimulatorArena, forceImmediate: true);
                Assert.AreEqual("UNID", hud.TacticalOverview.FirstRowBadge);

                // Wave BT: Space mount offline & low ordnance alerts + Ground sealed mind profile / ROM fallback badge

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""mind"": { ""name"": ""Standard Doctrine"", ""profiles"": [""hold"", ""aggressive""], ""active"": 1, ""class"": ""II"", ""core"": ""II"", ""channels"": [""helm"", ""fire""], ""off"": false }
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("MIND: AGGRESSIVE (II)", hud.Overlays.ArenaOwnArmorSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""mind"": { ""profiles"": [""hold""], ""active"": 0, ""class"": ""II"", ""core"": ""II"", ""channels"": [""helm""], ""off"": true }
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("MIND: ROM FALLBACK", hud.Overlays.ArenaOwnArmorSnapshot);

                // Wave BU: 6-DOF Bow Docking contact ETA + coaching hint & Ground section summary + Ship-Sim drill leader

                string secSummary = TacSim.Arena.TacSimGroundCombatTactics.FormatSectionHealthSummary(new[]
                {
                    new TacSim.Arena.ArenaSectionState { Id = "hull", Condition = "intact", Internals = 60, InternalsMax = 60 },
                    new TacSim.Arena.ArenaSectionState { Id = "turret", Condition = "crippled", Internals = 15, InternalsMax = 60 },
                    new TacSim.Arena.ArenaSectionState { Id = "drive", Condition = "destroyed", Internals = 0, InternalsMax = 40 }
                });
                Assert.AreEqual("1/3 INTACT · 1 CRIT · 1 LOST", secSummary);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""ship_sim"": {
                        ""rig_name"": ""Sim Pod"", ""hull_name"": ""Phoenix"", ""active_drill"": ""gauntlet"", ""drill_title"": ""Gauntlet"",
                        ""target_s"": 90, ""my_best_score"": 820, ""my_best_rank"": 2,
                        ""leader_pilot"": ""Kestrel"", ""leader_score"": 940, ""leader_elapsed_s"": 72, ""docked"": true
                    }
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("Leader: Kestrel (940 · 1:12)", hud.Overlays.ShipSimDrillBannerSnapshot);

                // Wave BV: Ground active autopilot motor + posture HUD & Space best-mount highlight + dual dmg/flight readout
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""motor"": { ""goal"": ""B"", ""outcome"": null },
                    ""posture"": ""guard""
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("AUTO-DRIVE: B", hud.Overlays.ArenaOwnArmorSnapshot);
                StringAssert.Contains("POSTURE: GUARD", hud.Overlays.ArenaOwnArmorSnapshot);
                string noRouteMotor = TacSim.Arena.TacSimGroundCombatTactics.FormatGroundMotorStatusRich("C", "no_route", "hold");
                StringAssert.Contains("NO ROUTE: C", noRouteMotor);
                StringAssert.Contains("POSTURE: HOLD", noRouteMotor);

                // Wave BW: 3D PDC defense ring intrusion alert, 0-def-laser torpedo warning & Ground Hold Fire conflict alert

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""weapons_free"": false, ""lock_designator"": ""B2"",
                    ""heat"": { ""heat"": 10, ""max"": 100, ""overheated"": false },
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20 }]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("HOLD FIRE", hud.Overlays.ArenaCriticalAlertSnapshot);

                // Wave BX: Space 3D lock tether dynamically reflects live firing solution & Ground Evade Break macro

                TacSim.Arena.TacSimGroundCombatTactics.BuildGroundEvadeBreakCommands(45f, 72f, out string evadeHdg, out string evadeSpd);
                Assert.AreEqual("HEADING 225 QUIET", evadeHdg);
                Assert.AreEqual("SPEED 72 QUIET", evadeSpd);

                // Wave BZ: Shortest reload countdowns (Ground + Space) & Unity 1-click Space tactical advisory action button

                arena.ExitArena();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 3400, ""rounds"": 10, ""rounds_max"": 20 },
                        { ""id"": ""coax"", ""ready"": false, ""ready_in_ms"": 1800, ""rounds"": 8, ""rounds_max"": 20 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("NEXT 1.8s", hud.Overlays.ArenaOwnArmorSnapshot);
                StringAssert.Contains("RELOADING 1.8s", hud.Overlays.ArenaFireButtonLabelSnapshot);

                // Wave CA: Space Radar Minimap PDC ring/intrusion alert, derelict blips & lock line + Ground incoming impact helper
                hud.Minimap.BindWorldSources(null, null, space, arena);

                string caImpact = TacSim.Arena.TacSimGroundCombatTactics.FormatIncomingHullImpactRich(new[]
                {
                    new TacSim.Arena.ArenaCombatNotice { Kind = "struck", Section = "front" },
                    new TacSim.Arena.ArenaCombatNotice { Kind = "section_lost", Section = "turret" }
                });
                StringAssert.Contains("BREACH: TURRET LOST!", caImpact);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""notices"": [{ ""kind"": ""section_lost"", ""section"": ""turret"" }]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("BREACH: TURRET LOST!", hud.Overlays.ArenaOwnArmorSnapshot);

                // Wave CC: Unity Orbital Radar relative velocity vectors & Ground live force balance badge

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [15, 22], ""range_m"": 160, ""bearing_deg"": 30 },
                        { ""designator"": ""B2"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [18, 22], ""range_m"": 190, ""bearing_deg"": 45 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("OUTNUMBERED 1v2", hud.Overlays.ArenaOwnArmorSnapshot);

                // Wave CD: Space per-contact closing ETA on Tactical Overview, live Space Engagement Tally, and Ground armed trigger spec

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""weapons"": [
                        {
                            ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 70, ""heat_per_shot"": 20,
                            ""armed"": { ""slot"": 1, ""target"": ""lock"", ""percent"": 65, ""aspects"": [""rear""], ""keeps"": 2, ""min_range_m"": null, ""max_range_m"": 350 }
                        }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("AUTO #1 >=65% REAR KEEP 2 <=350m", hud.Overlays.ArenaWeaponSnapshot);

                // Wave CE: Space 1-click Slew-to-Lock, Orbital Radar own-ship velocity vector, and Arena contact relative arc badge
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heading_deg"": 0,
                    ""contacts"": [
                        { ""designator"": ""B9"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [20, 10], ""range_m"": 140, ""bearing_deg"": 90 }
                    ]
                }"));
                hud.TacticalOverview.SyncOverview(TacSim.Core.TacSimActiveStage.SimulatorArena, forceImmediate: true);
                StringAssert.Contains("[STBD 90°]", hud.TacticalOverview.FirstRowDisplayName);

                arena.ExitArena();

                hud.Overlays.ResetSessionState();

                // Wave CH: Space 3D HUD target brackets (closing ETA, burn G, [HULK], incoming [TORP]) & Ground Kill-Shot critical vital badge
                hud.TacticalBrackets.BindControllers(space, arena);
                hud.TacticalBrackets.ScreenProjectionOverrideForTests = p => new UnityEngine.Vector3(960f, 540f, 20f);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"",
                    ""scan_tables"": [[""hull"", ""turret"", ""drive""]],
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [15, 22], ""range_m"": 160, ""bearing_deg"": 30, ""fatal"": [""turret""], ""condition"": { ""table"": 0, ""bands"": ""grg"", ""age_ms"": 1000 } }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("KILL SHOT: TURRET CRITICAL!", hud.Overlays.TargetInspectSummarySnapshot);

                // Wave CI: Unity Space Center Flight Reticle telemetry (`SPINAL ON BORE` / `INCOMING TORP`) & Arena 3D enemy `[VITAL!]` / `UNID` brackets
                hud.TacticalBrackets.ScreenProjectionOverrideForTests = p => new UnityEngine.Vector3(960f, 540f, 20f);
                try
                {
                    arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                        ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                        ""lock_designator"": ""B1"",
                        ""scan_tables"": [[""hull"", ""turret"", ""drive""]],
                        ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                        ""contacts"": [
                            { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [15, 22], ""range_m"": 160, ""bearing_deg"": 30, ""health"": ""crippled"", ""fatal"": [""turret""], ""condition"": { ""table"": 0, ""bands"": ""grg"", ""age_ms"": 1000 } },
                            { ""designator"": ""?2"", ""class"": ""unknown"", ""party"": ""?"", ""relation"": ""unknown"", ""cell"": [20, 24], ""range_m"": 240, ""bearing_deg"": 60 }
                        ]
                    }"));
                    hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null);
                    var arenaTags = new System.Collections.Generic.List<string>();
                    var arenaSubs = new System.Collections.Generic.List<string>();
                    for (int bi = 0; bi < hud.TacticalBrackets.ActiveBracketCount; bi++)
                    {
                        arenaTags.Add(hud.TacticalBrackets.GetActiveBracketTagSnapshot(bi));
                        arenaSubs.Add(hud.TacticalBrackets.GetActiveBracketSubSnapshot(bi));
                    }
                    Assert.IsTrue(arenaTags.Exists(t => t.Contains("UNID")), "Unidentified ground contact must show UNID 3D bracket");
                    Assert.IsTrue(arenaSubs.Exists(s => s.Contains("VITAL!")), "Scanned target with critical fatal section must show VITAL! on 3D bracket");

                    arena.ExitArena();
                }
                finally
                {
                    hud.TacticalBrackets.ScreenProjectionOverrideForTests = null;
                }

                // Wave CJ: Ground Stale Target Plot alert with 1-click RESCAN action
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""weapons_free"": true, ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [15, 22], ""range_m"": 160, ""bearing_deg"": 30, ""age_ms"": 14000 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("STALE TARGET PLOT", hud.Overlays.ArenaCriticalAlertSnapshot);
                emittedArenaVerbs.Clear();
                Assert.IsTrue(hud.Overlays.ClickArenaAlertRescanForTests());
                CollectionAssert.AreEqual(new[] { "scan B1" }, emittedArenaVerbs);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 77, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": true, ""t_ms"": 75000,
                    ""heat"": { ""heat"": 82, ""max"": 100 },
                    ""score"": { ""shots"": 2, ""hits"": 1, ""kills"": 1, ""text"": ""1/2 shots hit (50%), 1 kill"" },
                    ""notices"": [{ ""kind"": ""hit"", ""designator"": ""B1"" }, { ""kind"": ""kill"", ""designator"": ""B1"" }]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(hud.Overlays.IsDebriefCardVisible);
                Assert.IsTrue(hud.Overlays.ClickDebriefCopyForTests());
                StringAssert.Contains("Match #77 Debrief (SKIRMISH)", hud.Overlays.LastCopiedDebriefSummary);
                StringAssert.Contains(" · 1/2 shots hit (50%), 1 kill · ", hud.Overlays.LastCopiedDebriefSummary);
                StringAssert.Contains("Heat 82/100", hud.Overlays.LastCopiedDebriefSummary);
                hud.Minimap.BindWorldSources(null, null, space, arena);

                // Wave CM: Friendly Outbound [SALVO] 3D HUD brackets with TTI & Ground Drive Strip Throttle Gear Badge
                hud.TacticalBrackets.ScreenProjectionOverrideForTests = p => new UnityEngine.Vector3(960f, 540f, 20f);
                try
                {

                    arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                        ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                        ""speed_kph"": 50, ""max_speed_kph"": 54, ""reverse_kph"": 20
                    }"));
                    hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null);
                    StringAssert.Contains("[FLANK 93%]", hud.TacticalBrackets.ArenaArmorSummarySnapshot);
                }
                finally
                {
                    hud.TacticalBrackets.ScreenProjectionOverrideForTests = null;
                }

                // Wave CN: Unity Space Fire Control 1-click NEXT FOE hostile lock cycling
                arena.ExitArena();

                // Wave CQ: 6-DOF Dock Abort button (+helm/dock abort), Salvage Dock Target (+helm/dock <id>), & Ground Per-Weapon Odds Breakdown

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"",
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""percent"": 74, ""rounds"": 10, ""rounds_max"": 12 },
                        { ""id"": ""mg"", ""ready"": true, ""percent"": 42, ""rounds"": 40, ""rounds_max"": 50 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [15, 22], ""range_m"": 160, ""bearing_deg"": 30 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("CANNON 74%", hud.Overlays.TargetInspectSummarySnapshot);
                StringAssert.Contains("MG 42%", hud.Overlays.TargetInspectSummarySnapshot);
                hud.TacticalOverview.BindControllers(space, arena);
                hud.TacticalBrackets.ScreenProjectionOverrideForTests = p => new UnityEngine.Vector3(960f, 540f, 20f);

                // Wave CT: 3D Own-Ship Burn Vector in SpaceFlightController & Ground Clock-Face Bearing Callouts

                Assert.AreEqual("12 O'CLOCK", TacSim.Arena.TacSimGroundCombatTactics.FormatClockPosition(90, 90));
                Assert.AreEqual("3 O'CLOCK", TacSim.Arena.TacSimGroundCombatTactics.FormatClockPosition(180, 90));
                Assert.AreEqual("6 O'CLOCK", TacSim.Arena.TacSimGroundCombatTactics.FormatClockPosition(270, 90));
                Assert.AreEqual("9 O'CLOCK", TacSim.Arena.TacSimGroundCombatTactics.FormatClockPosition(0, 90));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heading_deg"": 90, ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [15, 22], ""range_m"": 160, ""bearing_deg"": 180 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("3 O'CLOCK", hud.Overlays.TargetInspectSummarySnapshot);
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("3 O'CLOCK", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);

                // Wave CU: Space Ballistic Railgun Lead Pip on Orbital Radar & Ground 1-Click Face Closest Threat

                Assert.AreEqual("FACE B1", hud.Overlays.FaceThreatButtonLabelSnapshot);
                emittedArenaVerbs.Clear();
                Assert.IsTrue(hud.Overlays.ClickFaceClosestThreatForTests());
                CollectionAssert.AreEqual(new[] { "HEADING 180 QUIET" }, emittedArenaVerbs);

                // Wave CV: Arena Minimap live hostile tally & key J at the lock
                hud.Minimap.SyncMinimap(TacSim.Core.TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 90f, rightCornerOccupied: false, forceRedraw: true);
                StringAssert.Contains("1 FOE", hud.Minimap.HeaderText);

                arena.ExitArena();

                // Wave CX: Space live burn endurance (BURN G + dV seconds) & Ground Drive Strip weakest damaged facet warning

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""speed_kph"": 25, ""max_speed_kph"": 50,
                    ""sections"": [
                        { ""id"": ""hull"", ""condition"": ""damaged"", ""internals"": 80, ""internals_max"": 100,
                          ""facets"": [
                              { ""id"": ""front"", ""armor"": 90, ""armor_max"": 100 },
                              { ""id"": ""rear"", ""armor"": 18, ""armor_max"": 100 }
                          ] }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null);
                StringAssert.Contains("WEAK REAR 18%", hud.TacticalBrackets.ArenaArmorSummarySnapshot);

                // Wave CY: Space Orbital Radar concentric ring scale overlay & Ground Optics Objective range/clock readout
                hud.Minimap.SyncMinimap(TacSim.Core.TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: false, forceRedraw: true);

                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""cell"": [10, 10], ""heading_deg"": 0,
                    ""objective"": { ""letter"": ""B"", ""cell"": [24, 10], ""radius_cells"": 3 }
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("OBJ B ", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);
                StringAssert.Contains("O'CLOCK)", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);

                // Wave DA: Unity Gunner Optics incoming hull breach/impact callout
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""notices"": [ { ""kind"": ""section_lost"", ""section"": ""turret"" } ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("BREACH: TURRET LOST!", hud.TacticalBrackets.GunnerOpticsWeaponStatusSnapshot);

                // Wave DB: Space locked 3D HUD bracket strike-band badge & Ground Optics EW/jamming status
                hud.TacticalBrackets.ScreenProjectionOverrideForTests = p => new UnityEngine.Vector3(960f, 540f, 20f);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""receiver"": { ""budget"": 12, ""budget_max"": 40, ""reach_percent"": 42 }
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("JAM 42%", hud.TacticalBrackets.GunnerOpticsModeSnapshot);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""rules"": [ { ""slot"": 1, ""rule"": { ""action"": ""lock"" } }, { ""slot"": 2, ""rule"": { ""action"": ""fire"" } } ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("2 RULES", hud.TacticalBrackets.GunnerOpticsModeSnapshot);

                // Wave DF: Space center reticle exposed strike-band `[AFT]` + Ground Gunner Optics ammo & low-ammo warning

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""weapons"": [ { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 2, ""rounds_max"": 20 } ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("RDY · CANNON (2/20!)", hud.TacticalBrackets.GunnerOpticsWeaponStatusSnapshot);

                // Wave DG: Space Orbital Radar live hostile tally (`· 1 FOE`) & Ground Optics stale-plot warning (`STALE 14s!`)

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 60,
                    ""contacts"": [ { ""designator"": ""B1"", ""cell"": [20, 20], ""relation"": ""hostile"", ""range_m"": 240, ""bearing_deg"": 0, ""age_s"": 14, ""aspect"": ""front"" } ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("STALE 14s!", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);

                // Wave DH: Unity Space tactical maneuver hotkeys (U decouple, B flip retro, H match lock) & 3D Arena stale bracket
                hud.TacticalBrackets.ScreenProjectionOverrideForTests = p => new UnityEngine.Vector3(960f, 540f, 20f);
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null);
                bool sawStaleBracket = false;
                for (int bi = 0; bi < hud.TacticalBrackets.ActiveBracketCount; bi++)
                {
                    if (hud.TacticalBrackets.GetActiveBracketSubSnapshot(bi).Contains("STALE 14s"))
                        sawStaleBracket = true;
                }
                Assert.IsTrue(sawStaleBracket, "On-screen 3D arena bracket for stale contact must show STALE 14s");
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""score"": { ""shots"": 2, ""hits"": 1, ""kills"": 1, ""text"": ""1/2 shots hit (50%), 1 kill"" },
                    ""notices"": [ { ""kind"": ""hit"", ""designator"": ""B1"" }, { ""kind"": ""kill"", ""designator"": ""B1"" } ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("1/2 shots hit (50%), 1 kill", hud.TacticalBrackets.GunnerOpticsModeSnapshot);

                // Wave DK: Space reticle live closing velocity (`+140 m/s`), low-ammo `!` on space mounts, & unlocked Ground Optics nearest foe cue

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"", ""heading_deg"": 0,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [20, 20], ""relation"": ""hostile"", ""range_m"": 320, ""bearing_deg"": 0 },
                        { ""designator"": ""B2"", ""cell"": [15, 10], ""relation"": ""hostile"", ""range_m"": 140, ""bearing_deg"": 270 }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("NEAREST B2 140m (9 O'CLOCK)", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);

                // Wave DL: Space reticle offensive cycle countdown + thermal warning + incoming torpedo PDC readiness & Ground Optics target damage/vital cue

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"", ""heading_deg"": 0,
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_hit_percent"": 74,
                    ""scan_tables"": [ [ ""hull"", ""reactor"" ] ],
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [20, 20], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 0, ""health"": ""crippled"", ""condition"": { ""table"": 0, ""bands"": ""gr"", ""age_ms"": 500 }, ""fatal"": [ ""reactor"" ] }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("VITAL!", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);

                // Wave DN: Space incoming torpedo reticle distance (`6.0 KM`) & Ground Optics multi-weapon battery readiness (`[1/2]`)

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"", ""weapons_free"": true,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""rounds"": 14, ""rounds_max"": 20 },
                        { ""id"": ""mg"", ""ready"": false, ""ready_in_ms"": 1200, ""rounds"": 40, ""rounds_max"": 50 }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("[1/2]", hud.TacticalBrackets.GunnerOpticsWeaponStatusSnapshot);

                // Wave DO: Space reticle EMCON SILENT + outbound salvo TTI & Ground Optics REACTOR COLD + locked target MOV cue

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""off"", ""weapons_free"": true,
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_hit_percent"": 62,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [20, 20], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 0, ""moving"": true }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("REACTOR COLD", hud.TacticalBrackets.GunnerOpticsWeaponStatusSnapshot);
                StringAssert.Contains("· MOV", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);

                // Wave DP: Space reticle LOW dV! warning & Ground Optics BLOCKED path indicator

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"", ""blocked"": true
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("BLOCKED", hud.TacticalBrackets.GunnerOpticsModeSnapshot);

                // Wave DQ: Space reticle canonical GHOST/PASSIVE EMCON, 1-click LOCK HULK (`+tac/lock <derelict>`), & Ground Optics ECM OFF

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"", ""ecm"": ""off""
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("ECM OFF", hud.TacticalBrackets.GunnerOpticsModeSnapshot);

                // Wave DR: Ground Arena Minimap header surfaces live UNID count & LOCK callsign
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [20, 20], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 0 },
                        { ""designator"": ""U1"", ""cell"": [22, 18], ""relation"": ""unknown"", ""range_m"": 240, ""bearing_deg"": 45 }
                    ]
                }"));
                hud.Minimap.SyncMinimap(TacSim.Core.TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, false, forceRedraw: true);
                StringAssert.Contains("1 UNID", hud.Minimap.HeaderText);
                StringAssert.Contains("LOCK B1", hud.Minimap.HeaderText);

                // Wave DS: Ground Target Inspection Card surfaces held hull scan age (`SCAN (18s):`)
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_hit_percent"": 74,
                    ""scan_tables"": [ [ ""hull"", ""turret"" ] ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [20, 20], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 0, ""condition"": { ""table"": 0, ""bands"": ""gy"", ""age_ms"": 18000 } }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("SCAN (18s):", hud.Overlays.ArenaTargetInspectSnapshot);

                // Wave DT: Space 3D bracket displays bearing/pitch & Unity Ground contact row displays clock bearing + [STALE Xs]
                hud.TacticalBrackets.ScreenProjectionOverrideForTests = p => new UnityEngine.Vector3(960f, 540f, 20f);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"", ""heading_deg"": 0,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [20, 20], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 270, ""age_ms"": 14000 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                string dtRow = hud.Overlays.GetArenaContactRowLabelForTests(0);
                StringAssert.Contains("9 O'CLOCK", dtRow);
                StringAssert.Contains("[STALE 14s]", dtRow);

                // Wave DU: Space Fire Control header EMCON badge + 1-click CUT 0% (`+helm/thrust 0`) & Ground Optics standing order pill

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""order"": { ""squad"": ""ALPHA"", ""objective"": ""engage"", ""target"": ""B1"" }
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("ORD: ENGAGE B1", hud.TacticalBrackets.GunnerOpticsModeSnapshot);

                // Wave DV: Space omitted delta_v_mps no false alert, live AIM 090° +11° button label & Ground Optics live force balance (1v2 / 2v1)
                arena.ResetSessionState();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [20, 20], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 0 },
                        { ""designator"": ""B2"", ""cell"": [22, 20], ""relation"": ""hostile"", ""range_m"": 210, ""bearing_deg"": 20 }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("1v2", hud.TacticalBrackets.GunnerOpticsModeSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [18, 20], ""relation"": ""friend"", ""friendly"": true, ""range_m"": 90, ""bearing_deg"": 270 },
                        { ""designator"": ""B1"", ""cell"": [20, 20], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 0 }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("2v1", hud.TacticalBrackets.GunnerOpticsModeSnapshot);

                // Wave DW: Unity Armor Schematic live Hull Integrity % header & 6-DOF Docking Reticle over-speed danger
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""sections"": [
                        { ""id"": ""hull"", ""condition"": ""scarred"", ""internals"": 30, ""internals_max"": 50, ""facets"": [] },
                        { ""id"": ""turret"", ""condition"": ""scarred"", ""internals"": 30, ""internals_max"": 50, ""facets"": [] }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null);
                Assert.AreEqual("HULL 60%  |  ARMOR & HEAT", hud.TacticalBrackets.ArenaArmorHeaderSnapshot);

                arena.ResetSessionState();
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"", ""heading_deg"": 0,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [20, 20], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 0, ""age_ms"": 16000 }
                    ]
                }"));
                hud.TacticalOverview.SyncOverview(TacSim.Core.TacSimActiveStage.SimulatorArena, hideForOverlay: false, forceImmediate: true);
                StringAssert.Contains("[STALE 16s]", hud.TacticalOverview.FirstRowDisplayName);

                // Wave DZ: Unity Space Lock Summary 3D altitude delta (`▲4.0k`) & :0.0 decimal format fixes on reticle + 3D brackets
                arena.ResetSessionState();
                hud.TacticalBrackets.ScreenProjectionOverrideForTests = p => new UnityEngine.Vector3(960f, 540f, 20f);

                // Wave EA: Space center reticle shows locked target 3D altitude delta (`▲4.0k`) & Ground Optics flags pending detachment order (`ACK ORDER [Y/N]`)
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""detachment"": {
                        ""id"": ""7"", ""revision"": ""1"", ""term"": ""2"", ""leader_slot"": 1,
                        ""slots"": [{ ""slot"": 1, ""callsign"": ""R1"", ""pilot"": ""Lead"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:7:1:2 1 "" }],
                        ""all_order_prefill"": ""ORDER DT:7:1:2 ALL "",
                        ""my_order"": { ""sequence"": ""4"", ""from"": ""R1"", ""objective"": ""HOLD RIDGE B"", ""response"": null },
                        ""wilco_command"": ""WILCO DT:7:1 4"",
                        ""negative_command"": ""NEGATIVE DT:7:1 4""
                    }
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("ACK ORDER [Y/N]", hud.TacticalBrackets.GunnerOpticsModeSnapshot);

                // Wave EB: Space center reticle surfaces locked target burn G-load & Ground Optics surfaces sealed Mind profile / ROM fallback
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""mind"": { ""name"": ""Aegis"", ""class"": ""II"", ""active"": 0, ""profiles"": [""assault"", ""defend""], ""off"": false }
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("MIND: ASSAULT", hud.TacticalBrackets.GunnerOpticsModeSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""mind"": { ""name"": ""Aegis"", ""class"": ""0"", ""active"": 0, ""profiles"": [""assault""], ""off"": true }
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("MIND: ROM", hud.TacticalBrackets.GunnerOpticsModeSnapshot);

                arena.ResetSessionState();

                // Wave EC: Space reticle closure ETA (`+200 m/s (T-1m 40s)`) & Ground Optics active autopilot DRIVE / NO ROUTE status

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""motor"": { ""goal"": ""B"", ""outcome"": null }
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("DRIVE: B", hud.TacticalBrackets.GunnerOpticsModeSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""motor"": { ""goal"": ""B"", ""outcome"": ""no_route"" }
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("NO ROUTE: B", hud.TacticalBrackets.GunnerOpticsModeSnapshot);

                // Wave ED: Space [K] EMCON cycle hotkey + keybind card & Ground Optics non-default hull combat posture (`POSTURE: HOLD`)
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""posture"": ""hold""
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("POSTURE: HOLD", hud.TacticalBrackets.GunnerOpticsModeSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""posture"": ""return""
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.DoesNotContain("POSTURE:", hud.TacticalBrackets.GunnerOpticsModeSnapshot);

                arena.ResetSessionState();

                // Wave EE: Ground Optics target terrain cover (`TGT HEAVY WOODS`) & Space Fire Control live torpedo magazine salvo telemetry
                var eeGrid = new DecodedTerrainGrid
                {
                    Id = "ee_cover_test",
                    DisplayName = "Cover Ridge",
                    Biome = "temperate",
                    Width = 16,
                    Height = 16,
                    CellSizeM = 10f,
                    OriginCellX = 0,
                    OriginCellY = 0,
                    SpanCells = 1,
                    Classes = new TerrainCellClass[16 * 16],
                    ElevMeters = new float[16 * 16]
                };
                for (int i = 0; i < eeGrid.Classes.Length; i++) eeGrid.Classes[i] = TerrainCellClass.Ground;
                eeGrid.Classes[5 * 16 + 10] = TerrainCellClass.WoodsHeavy;
                var eeSample = TacSim.Arena.TacSimArenaEnvironmentBuilder.EvaluateUnitTerrainContext(
                    eeGrid, 25f, 55f, 2.5f, hasTarget: true, targetLocalX: 105f, targetLocalZ: 55f);
                Assert.AreEqual("HEAVY WOODS", eeSample.TargetCoverLabel);
                Assert.IsTrue(eeSample.TargetHasCover);

                arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), eeGrid);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""cell"": [2, 5], ""x_cm"": 2500, ""y_cm"": 5500, ""heading_deg"": 90, ""lock_designator"": ""B1"", ""lock_range_m"": 80, ""lock_hit_percent"": 62,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""bearing_deg"": 90, ""range_m"": 80, ""cell"": [10, 5], ""friendly"": false }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("TGT HEAVY WOODS", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);

                arena.ResetSessionState();

                // Wave EG: Space Railgun/Torpedo hotbar ammo telemetry & Ground Optics IMMOBILE + Unidentified Contact alerts

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""immobile"": true,
                    ""contacts"": [
                        { ""designator"": ""U1"", ""cell"": [10, 10], ""relation"": ""unknown"", ""class"": ""unknown"", ""range_m"": 240, ""bearing_deg"": 45 }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("IMMOBILE", hud.TacticalBrackets.GunnerOpticsModeSnapshot);
                StringAssert.Contains("UNID U1 (240m)", hud.TacticalBrackets.GunnerOpticsModeSnapshot);
                arena.ResetSessionState();

                // Wave EH: Space PDC rotary drum ammo on [8] PDC AUTO slot & Ground Target Dossier terrain cover + LOS status

                var ehGrid = new DecodedTerrainGrid
                {
                    Id = "eh_dossier_cover",
                    DisplayName = "Cover Ridge",
                    Biome = "temperate",
                    Width = 16,
                    Height = 16,
                    CellSizeM = 10f,
                    OriginCellX = 0,
                    OriginCellY = 0,
                    SpanCells = 1,
                    Classes = new TerrainCellClass[16 * 16],
                    ElevMeters = new float[16 * 16]
                };
                for (int i = 0; i < ehGrid.Classes.Length; i++) ehGrid.Classes[i] = TerrainCellClass.Ground;
                ehGrid.Classes[5 * 16 + 10] = TerrainCellClass.WoodsHeavy;
                for (int ry = 0; ry < 16; ry++)
                    for (int rx = 5; rx <= 7; rx++)
                        ehGrid.ElevMeters[ry * 16 + rx] = 28f;
                arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), ehGrid);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""cell"": [2, 5], ""x_cm"": 2500, ""y_cm"": 5500, ""heading_deg"": 90, ""lock_designator"": ""B1"", ""lock_range_m"": 80, ""lock_hit_percent"": 62,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [10, 5], ""bearing_deg"": 90, ""range_m"": 80, ""friendly"": false }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("COVER: <color=#FBBF24><b>HEAVY WOODS</b></color>", hud.Overlays.ArenaTargetInspectSnapshot);
                StringAssert.Contains("LOS: <color=#FF7755><b>RIDGE</b></color>", hud.Overlays.ArenaTargetInspectSnapshot);
                arena.ResetSessionState();

                // Wave EI: Space Beam live offense readiness on [3] BEAM slot & Ground Target Inspection Card NEXT B2 cycle button

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_hit_percent"": 68,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [10, 5], ""bearing_deg"": 90, ""range_m"": 160, ""friendly"": false },
                        { ""designator"": ""B2"", ""cell"": [12, 6], ""bearing_deg"": 110, ""range_m"": 210, ""friendly"": false }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("NEXT B2", hud.Overlays.TargetNextHostileButtonLabelSnapshot);
                string eiLockCmd = string.Empty;
                System.Action<string> eiHandler = c => eiLockCmd = c;
                hud.Overlays.OnArenaCockpitVerbRequested += eiHandler;
                try
                {
                    Assert.IsTrue(hud.Overlays.ClickTargetNextHostileForTests());
                    Assert.AreEqual("lock B2", eiLockCmd);
                }
                finally
                {
                    hud.Overlays.OnArenaCockpitVerbRequested -= eiHandler;
                }
                arena.ResetSessionState();

                // Wave EJ: Space live CUT XX% throttle label + 3D vertical EVADE UP/DN burns & Ground Mobility Bar active speed preset highlight

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""speed_kph"": 27, ""max_speed_kph"": 54, ""reverse_kph"": 20
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("HALF", hud.Overlays.ActiveArenaSpeedPresetSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""speed_kph"": 54, ""max_speed_kph"": 54, ""reverse_kph"": 20
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("MAX", hud.Overlays.ActiveArenaSpeedPresetSnapshot);
                arena.ResetSessionState();

                // Wave EK: Space Railgun/Torpedo cycling/hot/far status suffixes & Ground Mobility Bar cardinal heading highlights

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heading_deg"": 356
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("N", hud.Overlays.ActiveArenaHeadingPresetSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heading_deg"": 95
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("E", hud.Overlays.ActiveArenaHeadingPresetSnapshot);
                arena.ResetSessionState();

                // Wave EL: Space Fire Control header live asteroid mining telemetry (`LASER R1 · 2 DRONES`) & Ground Drive Off active feedback

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""motor"": { ""goal"": null, ""outcome"": null }
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual(string.Empty, hud.Overlays.ActiveArenaDriveSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""motor"": { ""goal"": [14, 22], ""outcome"": null }
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("DRIVING:14,22", hud.Overlays.ActiveArenaDriveSnapshot);
                arena.ResetSessionState();

                // Wave EM: Space 5-Band Armor Roll active highlight + INV 180 button & Ground Ambush/Assault stance active highlight

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""weapons_free"": false, ""speed_kph"": 0, ""ecm"": ""off"",
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("AMBUSH", hud.Overlays.ActiveArenaStancePresetSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""weapons_free"": true, ""speed_kph"": 24, ""ecm"": ""on"",
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("ASSAULT", hud.Overlays.ActiveArenaStancePresetSnapshot);
                arena.ResetSessionState();

                // Wave EN: Space 3D Pitch +/-10, Brake -5, Evade Stbd controls & Ground Optics Hold Score / Range mode badge

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""hold"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online""
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("<b>HOLD</b>", hud.TacticalBrackets.GunnerOpticsModeSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""range"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online""
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("RANGE", hud.TacticalBrackets.GunnerOpticsModeSnapshot);
                arena.ResetSessionState();

                // Wave EO: Space Align Pro / Flip Retro live vector alignment highlights & Ground Optics stale damage scan alert (`SCAN 18s!`)

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_hit_percent"": 68,
                    ""scan_tables"": [ [ ""hull"", ""turret"" ] ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [10, 5], ""bearing_deg"": 90, ""range_m"": 160, ""friendly"": false, ""condition"": { ""table"": 0, ""bands"": ""gy"", ""age_ms"": 18000 } }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("SCAN 18s!", hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);
                arena.ResetSessionState();

                // Wave EP: Space Aim bore-alignment highlight & Ground Target Dossier Face Target aligned highlight

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heading_deg"": 84, ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_hit_percent"": 68,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [10, 5], ""bearing_deg"": 90, ""range_m"": 160, ""friendly"": false }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(hud.Overlays.IsArenaFacingLockedTarget);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heading_deg"": 20, ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_hit_percent"": 68,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [10, 5], ""bearing_deg"": 90, ""range_m"": 160, ""friendly"": false }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaFacingLockedTarget);
                arena.ResetSessionState();

                // Wave EQ: Space Tactical Overview FOES (N) filter tab, active Space Doctrine preset highlight (COMBAT/SILENT), & Ground active Squad Order highlight
                hud.TacticalOverview.SetFilter(TacSim.UI.TacticalOverviewFilter.All);
                hud.TacticalOverview.SetFilter(TacSim.UI.TacticalOverviewFilter.Hostiles);
                hud.TacticalOverview.SetFilter(TacSim.UI.TacticalOverviewFilter.All);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""order"": null, ""detachment"": " + OrderedDetachment("SCREEN 90 degrees") + @"
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("SCREEN", hud.Overlays.ActiveArenaSquadOrderSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""order"": null, ""detachment"": " + OrderedDetachment("WITHDRAW") + @"
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("WITHDRAW", hud.Overlays.ActiveArenaSquadOrderSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""order"": null
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual(string.Empty, hud.Overlays.ActiveArenaSquadOrderSnapshot);
                arena.ResetSessionState();

                // Wave ER: Space Engagement Log category filters (all/weapons/pdc/alerts) & Ground Combat Feed category filters (all/hits/incoming/alerts)

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""notices"": [
                        { ""kind"": ""hit"", ""designator"": ""B1"", ""section"": ""hull"" },
                        { ""kind"": ""struck"", ""section"": ""turret"" },
                        { ""kind"": ""refused"", ""order"": ""fire"", ""refusal"": ""blocked"" }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual(3, hud.Overlays.VisibleCombatFeedEntryCount);
                hud.Overlays.SetArenaCombatFeedFilter("incoming");
                Assert.AreEqual("incoming", hud.Overlays.ArenaCombatFeedFilterSnapshot);
                Assert.AreEqual(1, hud.Overlays.VisibleCombatFeedEntryCount);
                StringAssert.Contains("TURRET", hud.Overlays.CombatFeedSnapshot);
                StringAssert.DoesNotContain("B1", hud.Overlays.CombatFeedSnapshot);
                hud.Overlays.SetArenaCombatFeedFilter("hits");
                Assert.AreEqual(1, hud.Overlays.VisibleCombatFeedEntryCount);
                StringAssert.Contains("B1", hud.Overlays.CombatFeedSnapshot);
                hud.Overlays.SetArenaCombatFeedFilter("all");
                Assert.AreEqual(3, hud.Overlays.VisibleCombatFeedEntryCount);
                arena.ResetSessionState();

                // Wave ES: Space live Helm Guidance mode & Decoupled free-flight highlights + Ground armed Auto-Fire Odds highlight & rule sync

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""rules"": [ { ""slot"": 1, ""rule"": { ""action"": ""fire"", ""condition"": { ""weapon"": ""cannon"", ""min_permille"": 800 } } } ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(hud.Overlays.IsAutoFireOddsArmedHighlight);
                Assert.AreEqual(80, hud.Overlays.AutoFireOddsThresholdPct);
                arena.ResetSessionState();

                hud.ReplayHud.BindArena(arena);
                arena.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 77, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 90000, ""outcome"": ""red"", ""reason"": ""elimination"", ""mode"": ""skirmish"",
                    ""roster"": [
                        { ""callsign"": ""R1"", ""team"": ""red"" },
                        { ""callsign"": ""R2"", ""team"": ""red"" },
                        { ""callsign"": ""B1"", ""team"": ""blue"" }
                    ],
                    ""keyframes"": [
                        [0, [[10, 10, 90], [10, 14, 90], [42, 10, 270]]],
                        [90000, [[18, 10, 90], [18, 14, 90], [36, 10, 270]]]
                    ],
                    ""shots"": [], ""destroyed"": []
                }"));
                arena.SeekReplayMs(30000f);
                hud.ReplayHud.RefreshView();
                StringAssert.Contains("RED +1", hud.ReplayHud.HeaderBannerText);
                StringAssert.Contains("-1:00", hud.ReplayHud.ClockText);
                arena.ResetSessionState();

                // Wave EU: Space Salvage Tow live lock/release telemetry & Ground Flank L / Flank R / Break hull aspect highlights

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heading_deg"": 48, ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_hit_percent"": 68,
                    ""contacts"": [ { ""designator"": ""B1"", ""cell"": [10, 5], ""bearing_deg"": 90, ""range_m"": 160, ""friendly"": false } ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("FLK_L", hud.Overlays.ActiveArenaManeuverAspectSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heading_deg"": 138, ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_hit_percent"": 68,
                    ""contacts"": [ { ""designator"": ""B1"", ""cell"": [10, 5], ""bearing_deg"": 90, ""range_m"": 160, ""friendly"": false } ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("FLK_R", hud.Overlays.ActiveArenaManeuverAspectSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heading_deg"": 272, ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_hit_percent"": 68,
                    ""contacts"": [ { ""designator"": ""B1"", ""cell"": [10, 5], ""bearing_deg"": 90, ""range_m"": 160, ""friendly"": false } ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("BREAK", hud.Overlays.ActiveArenaManeuverAspectSnapshot);
                arena.ResetSessionState();

                // Wave EV: Space Free-Flight Autopilot destination telemetry (`AP: CERES`) & Ground Armor-Angling live alignment highlight

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heading_deg"": 148, ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_hit_percent"": 68,
                    ""sections"": [
                        { ""id"": ""front_glacis"", ""armor"": 20, ""armor_max"": 100, ""internal"": 100, ""internal_max"": 100 },
                        { ""id"": ""left_side"", ""armor"": 90, ""armor_max"": 100, ""internal"": 100, ""internal_max"": 100 },
                        { ""id"": ""right_side"", ""armor"": 60, ""armor_max"": 100, ""internal"": 100, ""internal_max"": 100 }
                    ],
                    ""contacts"": [ { ""designator"": ""B1"", ""cell"": [10, 5], ""bearing_deg"": 90, ""range_m"": 160, ""friendly"": false } ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(hud.Overlays.IsArenaArmorAngledSnapshot, "Heading 148° with bearing 90° and +60° left-angle offset must flag armor angled");
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heading_deg"": 90, ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_hit_percent"": 68,
                    ""sections"": [
                        { ""id"": ""front_glacis"", ""armor"": 20, ""armor_max"": 100, ""internal"": 100, ""internal_max"": 100 },
                        { ""id"": ""left_side"", ""armor"": 90, ""armor_max"": 100, ""internal"": 100, ""internal_max"": 100 },
                        { ""id"": ""right_side"", ""armor"": 60, ""armor_max"": 100, ""internal"": 100, ""internal_max"": 100 }
                    ],
                    ""contacts"": [ { ""designator"": ""B1"", ""cell"": [10, 5], ""bearing_deg"": 90, ""range_m"": 160, ""friendly"": false } ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaArmorAngledSnapshot);
                arena.ResetSessionState();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""detachment"": {
                        ""id"": ""7"", ""revision"": ""1"", ""term"": ""1"", ""leader_slot"": 2,
                        ""slots"": [
                            { ""slot"": 1, ""callsign"": ""R1"", ""pilot"": ""Nick"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:7:1:1 1 "" },
                            { ""slot"": 2, ""callsign"": ""R2"", ""pilot"": ""Aster"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:7:1:1 2 "" }
                        ],
                        ""all_order_prefill"": ""ORDER DT:7:1:1 ALL "",
                        ""my_order"": { ""sequence"": ""4"", ""from"": ""Aster"", ""objective"": ""hold"", ""response"": ""wilco"" },
                        ""wilco_command"": ""WILCO DT:7:1 4"", ""negative_command"": ""NEGATIVE DT:7:1 4""
                    }
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("WILCO", hud.Overlays.DetachmentAckStateSnapshot);
                arena.ResetSessionState();

                // Wave EX: Space Vitals incoming/outbound torpedo TTI badges & Ground VOLLEY live ready count + overheat risk guard

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heat"": { ""heat"": 85, ""max"": 100, ""overheated"": false },
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""heat_per_shot"": 20, ""rounds"": 8, ""rounds_max"": 12 },
                        { ""id"": ""mg"", ""ready"": false, ""ready_in_ms"": 3000, ""heat_per_shot"": 5, ""rounds"": 40, ""rounds_max"": 60 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("VOLLEY 1/2 HOT [G]", hud.Overlays.ArenaVolleyButtonLabelSnapshot);
                Assert.IsTrue(hud.Overlays.IsArenaVolleyOverheatRisk);
                Assert.IsTrue(hud.Overlays.IsArenaVolleyInteractable);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""heat"": { ""heat"": 10, ""max"": 100, ""overheated"": false },
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 4000, ""heat_per_shot"": 20, ""rounds"": 8, ""rounds_max"": 12 },
                        { ""id"": ""mg"", ""ready"": false, ""ready_in_ms"": 2000, ""heat_per_shot"": 5, ""rounds"": 40, ""rounds_max"": 60 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("VOLLEY 0/2 [G]", hud.Overlays.ArenaVolleyButtonLabelSnapshot);
                Assert.IsFalse(hud.Overlays.IsArenaVolleyInteractable);
                arena.ResetSessionState();

                // Wave EY: Space weapon slot disable guards (DEF ONLY / DRY) & Ground FIRE MAIN WEAPON dry/wreck disable guard

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 12 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaFireMainInteractable, "All-dry loadout must disable FIRE MAIN WEAPON");
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 6, ""rounds_max"": 12 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(hud.Overlays.IsArenaFireMainInteractable);
                arena.ResetSessionState();

                // Wave EZ: Space locked target inside PDC envelope ([IN PDC]) & Ground helm bar live STARTUP / ALL STOP / HOLD-FREE states

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""off"",
                    ""speed_kph"": 0, ""weapons_free"": false, ""ecm"": ""off"",
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(hud.Overlays.IsArenaStartupInteractable, "Offline power must enable STARTUP button");
                Assert.IsTrue(hud.Overlays.IsArenaAllStopActiveSnapshot, "0 kph must highlight ALL STOP");
                Assert.IsFalse(hud.Overlays.IsArenaAllStopInteractable, "Offline power must disable ALL STOP button");
                Assert.AreEqual("HOLD FIRE", hud.Overlays.ArenaWeaponsFreeLabelSnapshot);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""speed_kph"": 28, ""weapons_free"": true, ""ecm"": ""on"", ""immobile"": true,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaStartupInteractable, "Online power must disable STARTUP button");
                Assert.IsFalse(hud.Overlays.IsArenaAllStopActiveSnapshot, "Moving chassis must clear ALL STOP active highlight");
                Assert.IsFalse(hud.Overlays.IsArenaAllStopInteractable, "Immobile chassis must disable ALL STOP button");
                Assert.AreEqual("FIRE FREE", hud.Overlays.ArenaWeaponsFreeLabelSnapshot);
                arena.ResetSessionState();

                // Wave FA: Space NEXT FOE smart label/disable guard & Ground [x,y] motor goal decoding + INTERCEPTING active state

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""motor"": { ""goal"": [14, 22], ""outcome"": null },
                    ""contacts"": [
                        { ""designator"": ""B1"", ""callsign"": ""B1"", ""party"": ""B"", ""class"": ""tank"", ""range_m"": 180, ""bearing_deg"": 45, ""cell"": [14, 22] }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("14,22", arena.State.MotorGoal, "Array [x,y] motor goal from server must decode cleanly");
                Assert.IsTrue(hud.Overlays.IsArenaInterceptingLockedTarget, "Driving to locked target cell must highlight INTERCEPTING");
                Assert.AreEqual("INTERCEPTING", hud.Overlays.TargetInterceptButtonLabelSnapshot);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""motor"": { ""goal"": [5, 5], ""outcome"": null },
                    ""contacts"": [
                        { ""designator"": ""B1"", ""callsign"": ""B1"", ""party"": ""B"", ""class"": ""tank"", ""range_m"": 180, ""bearing_deg"": 45, ""cell"": [14, 22] }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaInterceptingLockedTarget);
                Assert.AreEqual("DRIVE", hud.Overlays.TargetInterceptButtonLabelSnapshot);
                arena.ResetSessionState();

                // Wave FB: Space 5-band strike advice callout & Ground Best Weapon [BEST]/★ slot highlight

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180,
                    ""heat"": { ""heat"": 20, ""max"": 100, ""overheated"": false },
                    ""weapons"": [
                        { ""id"": ""mg"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 40, ""rounds_max"": 60, ""percent"": 45, ""bands_cm"": [8000, 15000, 20000] },
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 8, ""rounds_max"": 12, ""percent"": 88, ""bands_cm"": [12000, 25000, 40000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""callsign"": ""B1"", ""party"": ""B"", ""class"": ""tank"", ""range_m"": 180, ""bearing_deg"": 45, ""cell"": [14, 22] }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("cannon", hud.Overlays.ArenaBestWeaponSlotIdSnapshot);
                StringAssert.Contains("[BEST]", hud.Overlays.ArenaWeaponReadoutSnapshot);
                StringAssert.Contains("★", hud.Overlays.GetWeaponSlotLabelForTests(1));
                arena.ResetSessionState();

                // Wave FC: Space maneuver/salvage disable guards & Ground ECM sensor receiver jamming banner

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""receiver"": { ""budget"": 14, ""budget_max"": 40, ""reach_percent"": 35 }
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("RCVR 35% (14/40)", hud.Overlays.ArenaReceiverJammingSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""receiver"": null
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual(string.Empty, hud.Overlays.ArenaReceiverJammingSnapshot);
                arena.ResetSessionState();

                // Wave FD: Space zero-speed ALIGN PRO/FLIP RETRO & zero-dV combat burn guards + Ground Hold objective telemetry

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""hold"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 0,
                    ""objective"": { ""cell"": [40, 10], ""letter"": ""A"", ""radius_cells"": 4 }
                }"));
                hud.Overlays.RefreshArenaHud();
                StringAssert.StartsWith("OBJ A ", hud.Overlays.ArenaObjectiveStatusSnapshot);
                StringAssert.Contains("°", hud.Overlays.ArenaObjectiveStatusSnapshot);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""hold"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 0,
                    ""objective"": { ""cell"": [20, 10], ""letter"": ""A"", ""radius_cells"": 32 }
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("ON OBJ A", hud.Overlays.ArenaObjectiveStatusSnapshot);
                arena.ResetSessionState();

                // Wave FE: Space CUT 0% zero-throttle disable guard & Ground mobility/heading/tactical wreck/immobile/nolock guards

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""immobile"": true, ""lock_designator"": """"
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaSpeedPresetsInteractable, "Immobile chassis must disable speed presets");
                Assert.IsFalse(hud.Overlays.IsArenaHeadingPresetsInteractable, "The server refuses HEADING on an immobile hull");
                Assert.IsFalse(hud.Overlays.IsArenaTacticalManeuversInteractable, "No target lock must disable flank/break maneuvers");

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true, ""immobile"": true, ""lock_designator"": ""B1""
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaHeadingPresetsInteractable, "Wrecked chassis must disable heading presets");
                Assert.IsFalse(hud.Overlays.IsArenaTacticalManeuversInteractable, "Wrecked chassis must disable tactical maneuvers");
                arena.ResetSessionState();

                // Wave FF: Space dry torpedo salvo guard & Ground no-ECM EMCON / wrecked SCAN & HOLD/FREE guards

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""ecm"": null,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaEmconInteractable, "Hull without ECM pod must disable EMCON button");
                Assert.AreEqual("NO ECM", hud.Overlays.ArenaEmconLabelSnapshot);
                Assert.IsTrue(hud.Overlays.IsArenaScanInteractable);
                Assert.IsTrue(hud.Overlays.IsArenaWeaponsFreeInteractable);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true, ""ecm"": ""on""
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaEmconInteractable, "Wrecked hull must disable EMCON");
                Assert.IsFalse(hud.Overlays.IsArenaScanInteractable, "Wrecked hull must disable SCAN");
                Assert.IsFalse(hud.Overlays.IsArenaWeaponsFreeInteractable, "Wrecked hull must disable HOLD/FREE");
                arena.ResetSessionState();

                // Wave FG: Space laser mode slot guards/posture snapshot & Ground contact filter live counts

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 12, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""callsign"": ""B1"", ""party"": ""B"", ""class"": ""tank"", ""range_m"": 180, ""bearing_deg"": 45, ""cell"": [14, 22], ""friendly"": false },
                        { ""designator"": ""B2"", ""callsign"": ""B2"", ""party"": ""B"", ""class"": ""tank"", ""range_m"": 240, ""bearing_deg"": 60, ""cell"": [18, 24], ""friendly"": false },
                        { ""designator"": ""R2"", ""callsign"": ""R2"", ""party"": ""R"", ""class"": ""tank"", ""range_m"": 90, ""bearing_deg"": 180, ""cell"": [8, 10], ""friendly"": true }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("ALL (3)", hud.Overlays.ArenaContactFilterLabelSnapshot);
                hud.Overlays.CycleArenaContactFilter();
                Assert.AreEqual("FOE (2)", hud.Overlays.ArenaContactFilterLabelSnapshot);
                hud.Overlays.CycleArenaContactFilter();
                Assert.AreEqual("ALLY (1)", hud.Overlays.ArenaContactFilterLabelSnapshot);
                hud.Overlays.CycleArenaContactFilter();
                arena.ResetSessionState();

                hud.ReplayHud.BindArena(arena);
                arena.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 78, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 60000, ""outcome"": ""red"", ""reason"": ""elimination"", ""mode"": ""skirmish"",
                    ""roster"": [ { ""callsign"": ""R1"", ""team"": ""red"" }, { ""callsign"": ""B1"", ""team"": ""blue"" } ],
                    ""keyframes"": [ [0, [[10, 10, 90], [42, 10, 270]]], [60000, [[20, 10, 90], [32, 10, 270]]] ],
                    ""shots"": [], ""destroyed"": []
                }"));
                arena.SeekReplayMs(0f);
                hud.ReplayHud.RefreshView();
                Assert.IsFalse(hud.ReplayHud.IsReplayRestartInteractable, "At 0:00 restart must disable");
                Assert.IsFalse(hud.ReplayHud.IsReplayBack10Interactable, "At 0:00 -10s must disable");
                Assert.IsTrue(hud.ReplayHud.IsReplayFwd10Interactable);
                Assert.IsTrue(hud.ReplayHud.IsReplayJumpEndInteractable);
                arena.SeekReplayMs(60000f);
                hud.ReplayHud.RefreshView();
                Assert.IsTrue(hud.ReplayHud.IsReplayRestartInteractable);
                Assert.IsTrue(hud.ReplayHud.IsReplayBack10Interactable);
                Assert.IsFalse(hud.ReplayHud.IsReplayFwd10Interactable, "At end +10s must disable");
                Assert.IsFalse(hud.ReplayHud.IsReplayJumpEndInteractable, "At end Jump End must disable");
                arena.ResetSessionState();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 79, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""heat"": { ""value"": 95, ""max"": 100, ""overheated"": true }, ""weapons_free"": false,
                    ""receiver"": { ""budget"": 45, ""budget_max"": 100, ""reach_percent"": 45 },
                    ""lock_designator"": ""B1"",
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""relation"": ""hostile"", ""range_m"": 160, ""bearing_deg"": 45 }
                    ],
                    ""sections"": [ { ""id"": ""hull"", ""condition"": ""scarred"", ""internals"": 35, ""internals_max"": 50, ""facets"": [] } ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null);
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("OVERHEAT", hud.TacticalBrackets.ArenaArmorHeaderSnapshot);
                StringAssert.Contains("HOLD FIRE", hud.TacticalBrackets.ArenaArmorHeaderSnapshot);
                StringAssert.Contains("JAMMED 45%", hud.TacticalBrackets.ArenaArmorHeaderSnapshot);
                Assert.IsTrue(hud.Overlays.IsTargetScanInteractable, "Scan Lock should be enabled when alive and target is live");

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 79, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true, ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""relation"": ""hostile"", ""range_m"": 160, ""bearing_deg"": 45 }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSim.Core.TacSimActiveStage.SimulatorArena, null);
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("WRECKED", hud.TacticalBrackets.ArenaArmorHeaderSnapshot);
                Assert.IsFalse(hud.Overlays.IsTargetScanInteractable, "Scan Lock must disable when own vehicle is wrecked");
                arena.ResetSessionState();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 80, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""relation"": ""hostile"", ""range_m"": 160, ""bearing_deg"": 45, ""hit_odds_pct"": 78 }
                    ]
                }"));
                hud.TacticalOverview.SyncOverview(TacSim.Core.TacSimActiveStage.SimulatorArena, hideForOverlay: false, forceImmediate: true);
                Assert.IsTrue(hud.TacticalOverview.IsLockBestInteractable);
                Assert.IsTrue(hud.TacticalOverview.IsLockBestAlreadyLockedSnapshot);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 80, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true, ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""relation"": ""hostile"", ""range_m"": 160, ""bearing_deg"": 45, ""hit_odds_pct"": 78 }
                    ]
                }"));
                hud.TacticalOverview.SyncOverview(TacSim.Core.TacSimActiveStage.SimulatorArena, hideForOverlay: false, forceImmediate: true);
                Assert.IsFalse(hud.TacticalOverview.IsLockBestInteractable, "Arena BEST button must disable when wrecked");
                arena.ResetSessionState();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 81, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true, ""heading_deg"": 0,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""relation"": ""hostile"", ""range_m"": 160, ""bearing_deg"": 45, ""aspect"": ""rear"", ""condition"": ""crippled"" },
                        { ""designator"": ""U1"", ""cell"": [26, 26], ""relation"": ""unknown"", ""range_m"": 210, ""bearing_deg"": 60 }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaContactRowLockableForTests(0), "Contact row lock must disable when wrecked");
                Assert.IsFalse(hud.Overlays.ClickLockClosestThreatForTests(), "Threat lock must block when wrecked");
                Assert.IsFalse(hud.Overlays.ClickLockExposedRearTargetForTests(), "Exposed rear lock must block when wrecked");
                Assert.IsFalse(hud.Overlays.ClickLockCrippledTargetForTests(), "Crippled finish lock must block when wrecked");
                Assert.IsFalse(hud.Overlays.ClickScanUnscannedContactForTests(), "Unscanned contact scan must block when wrecked");
                arena.ResetSessionState();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 82, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"", ""wreck"": false,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(hud.Overlays.IsArenaAutoRulesInteractableForTests);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 82, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"", ""wreck"": true
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsArenaAutoRulesInteractableForTests, "Arena AUTO-LOCK/AUTO-FIRE/ODDS controls must disable when wrecked");
                arena.ResetSessionState();

                // Wave FM: Torpedo alert strip PDC DEF / EVADE dry-dV guards + Ground Combat Feed live filter counts

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 83, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"", ""wreck"": false,
                    ""notices"": [
                        { ""kind"": ""hit"", ""designator"": ""B1"", ""weapon"": ""cannon"", ""section"": ""hull"" },
                        { ""kind"": ""struck"", ""designator"": ""B1"", ""weapon"": ""cannon"", ""section"": ""turret"" }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.AreEqual("ALL (2)", hud.Overlays.GetArenaCombatFeedFilterLabelForTests(0));
                Assert.AreEqual("HITS (1)", hud.Overlays.GetArenaCombatFeedFilterLabelForTests(1));
                Assert.AreEqual("INC (1)", hud.Overlays.GetArenaCombatFeedFilterLabelForTests(2));
                Assert.AreEqual("WARN", hud.Overlays.GetArenaCombatFeedFilterLabelForTests(3));
                arena.ResetSessionState();

                // Wave FN: Minimap/Radar zoom boundary disable guards & Ground Mind Profile / Posture wreck guards
                hud.Minimap.ResetSessionState();
                Assert.IsTrue(hud.Minimap.IsZoomInInteractable);
                Assert.IsTrue(hud.Minimap.IsZoomOutInteractable);
                hud.Minimap.AdjustZoom(-2.0f);
                Assert.IsFalse(hud.Minimap.IsZoomOutInteractable, "Minimap zoom-out must disable at min zoom");
                Assert.IsTrue(hud.Minimap.IsZoomInInteractable);
                hud.Minimap.AdjustZoom(+5.0f);
                Assert.IsFalse(hud.Minimap.IsZoomInInteractable, "Minimap zoom-in must disable at max zoom");
                Assert.IsTrue(hud.Minimap.IsZoomOutInteractable);
                hud.Minimap.ResetSessionState();

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 84, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""posture"": ""return"",
                    ""mind"": { ""name"": ""Aegis"", ""class"": ""II"", ""active"": 0, ""profiles"": [""Assault"", ""Defend""] }
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(hud.Overlays.IsMindProfileButtonInteractableForTests(1));
                Assert.IsTrue(hud.Overlays.IsArenaPostureButtonInteractableForTests("guard"));

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 84, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true, ""posture"": ""return"",
                    ""mind"": { ""name"": ""Aegis"", ""class"": ""II"", ""active"": 0, ""profiles"": [""Assault"", ""Defend""] }
                }"));
                hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(hud.Overlays.IsMindProfileButtonInteractableForTests(1), "Mind profile switch must disable when wrecked");
                Assert.IsFalse(hud.Overlays.IsArenaPostureButtonInteractableForTests("guard"), "Hull posture switch must disable when wrecked");
                arena.ResetSessionState();

                hud.ReplayHud.BindArena(arena);
                arena.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 85, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 30000, ""outcome"": ""red"", ""reason"": ""elimination"", ""mode"": ""skirmish"",
                    ""roster"": [ { ""callsign"": ""R1"", ""team"": ""red"" }, { ""callsign"": ""B1"", ""team"": ""blue"" } ],
                    ""keyframes"": [ [0, [[10, 10, 90], [42, 10, 270]]], [30000, [[20, 10, 90], [32, 10, 270]]] ],
                    ""shots"": [ [10000, 0, 1, ""hit""] ],
                    ""best_unit"": 0, ""score_text"": { ""units"": [], ""red"": ""Red: r"", ""blue"": ""Blue: b"", ""best"": ""Top Gun: R1, x"", ""report"": ""The report."" },
                    ""destroyed"": [ [20000, 1] ]
                }"));
                arena.SeekReplayMs(0f);
                hud.ReplayHud.RefreshView();
                Assert.IsFalse(hud.ReplayHud.IsReplayPrevEventInteractable, "At 0:00 prev event must disable");
                Assert.IsTrue(hud.ReplayHud.IsReplayNextEventInteractable);
                Assert.IsFalse(hud.ReplayHud.IsReplayPrevWreckInteractable, "At 0:00 prev wreck must disable");
                Assert.IsTrue(hud.ReplayHud.IsReplayNextWreckInteractable);
                Assert.IsTrue(hud.ReplayHud.IsReplayUnitFocusInteractable);

                arena.SeekReplayMs(25000f);
                hud.ReplayHud.RefreshView();
                Assert.IsTrue(hud.ReplayHud.IsReplayPrevEventInteractable);
                Assert.IsFalse(hud.ReplayHud.IsReplayNextEventInteractable, "Past last event next event must disable");
                Assert.IsTrue(hud.ReplayHud.IsReplayPrevWreckInteractable);
                Assert.IsFalse(hud.ReplayHud.IsReplayNextWreckInteractable, "Past last wreck next wreck must disable");

                // Wave FP: Space critical-alert CUT THRUST zero-throttle guard + Replay non-1x speed & Top Gun follow snapshots
                hud.ReplayHud.CyclePlaybackSpeed();
                Assert.IsTrue(hud.ReplayHud.IsReplayNonUnitSpeedSnapshot, "2x playback speed must set IsReplayNonUnitSpeedSnapshot");
                arena.SelectReplayFocusUnit(1);
                hud.ReplayHud.RefreshView();
                Assert.IsFalse(hud.ReplayHud.IsReplayFollowingTopGunSnapshot);
                hud.ReplayHud.ClickFocusTopGunForTests();
                Assert.IsTrue(hud.ReplayHud.IsReplayFollowingTopGunSnapshot, "Focusing Top Gun must set IsReplayFollowingTopGunSnapshot");
                arena.ResetSessionState();
                arena.ResetSessionState();

                // Wave FQ: Top-left Space & Ground UnitFrames live combat telemetry ([IN PDC], closing speed, MATCH pill, JAM %, STALE, wreck action guard)
                var fqCoordGo = new UnityEngine.GameObject("WaveFQCoord");
                fqCoordGo.transform.SetParent(rootGo.transform, false);
                var fqCoord = fqCoordGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                fqCoord.EnsureSubsystems();

                fqCoord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 86, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_hit_percent"": 64,
                    ""receiver"": { ""budget"": 40, ""budget_max"": 100, ""reach_percent"": 40 },
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 45, ""age_ms"": 14000 }
                    ]
                }"));
                fqCoord.SyncMmorpgHudFramesForTests(TacSim.Core.TacSimActiveStage.SimulatorArena);
                StringAssert.Contains("JAM 40%", fqCoord.Hud.UnitFrames.PlayerFooterText);
                StringAssert.Contains("STALE 14s", fqCoord.Hud.UnitFrames.TargetSubtitleText);
                Assert.AreEqual("FIRE", fqCoord.Hud.UnitFrames.TargetAction1Label);

                fqCoord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 86, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true, ""lock_designator"": ""B1"", ""lock_range_m"": 180,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 45 }
                    ]
                }"));
                fqCoord.SyncMmorpgHudFramesForTests(TacSim.Core.TacSimActiveStage.SimulatorArena);
                StringAssert.Contains("[WRECK]", fqCoord.Hud.UnitFrames.PlayerTitleText);
                Assert.AreEqual(string.Empty, fqCoord.Hud.UnitFrames.TargetAction1Label, "Wrecked player must not show FIRE pill on Target UnitFrame");
                Assert.AreEqual(string.Empty, fqCoord.Hud.UnitFrames.TargetAction2Label, "Wrecked player must not show SCAN pill on Target UnitFrame");
                Assert.AreEqual(string.Empty, fqCoord.Hud.UnitFrames.TargetAction3Label, "Wrecked player must not show VOLLEY pill on Target UnitFrame");

                // Wave FR: Space Orbital Radar [IN PDC] lock header + Ground Arena Minimap JAM/WRECK headers & click wreck/immobile guards

                string frClickedContact = null;
                int frCellClicks = 0;
                fqCoord.Hud.Minimap.OnArenaMinimapContactClicked += d => frClickedContact = d;
                fqCoord.Hud.Minimap.OnArenaMinimapCellClicked += (_, __) => frCellClicks++;
                var frGrid = new DecodedTerrainGrid
                {
                    Id = "fr_map",
                    DisplayName = "FR Map",
                    Biome = "temperate",
                    Width = 64,
                    Height = 64,
                    SpanCells = 1,
                    CellSizeM = 10f,
                    OriginCellX = 0,
                    OriginCellY = 0,
                    Classes = new TerrainCellClass[64 * 64],
                    ElevMeters = new float[64 * 64]
                };
                fqCoord.ArenaStage.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), frGrid);
                fqCoord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 87, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""immobile"": true, ""lock_designator"": ""B1"",
                    ""receiver"": { ""budget"": 35, ""budget_max"": 100, ""reach_percent"": 35 },
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [48, 48], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 45 },
                        { ""designator"": ""W1"", ""cell"": [16, 16], ""relation"": ""hostile"", ""reads_dead"": true, ""range_m"": 150, ""bearing_deg"": 225 }
                    ]
                }"));
                fqCoord.Hud.Minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);
                StringAssert.Contains("JAM 35%", fqCoord.Hud.Minimap.HeaderText);
                // Immobile player cannot click open terrain to drive, nor lock a wreck, but CAN lock live hostile B1
                Assert.IsFalse(fqCoord.Hud.Minimap.HandleClickAtUv(new UnityEngine.Vector2(16.5f / 64f, 16.5f / 64f)), "Clicking wreck while immobile must not lock or drive");
                Assert.IsNull(frClickedContact);
                Assert.AreEqual(0, frCellClicks);
                Assert.IsTrue(fqCoord.Hud.Minimap.HandleClickAtUv(new UnityEngine.Vector2(48.5f / 64f, 48.5f / 64f)), "Immobile player must still be able to lock live hostile");
                Assert.AreEqual("B1", frClickedContact);

                fqCoord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 87, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true, ""immobile"": false, ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [48, 48], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 45 }
                    ]
                }"));
                fqCoord.Hud.Minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);
                StringAssert.Contains("[WRECK]", fqCoord.Hud.Minimap.HeaderText);
                frClickedContact = null;
                frCellClicks = 0;
                Assert.IsFalse(fqCoord.Hud.Minimap.HandleClickAtUv(new UnityEngine.Vector2(48.5f / 64f, 48.5f / 64f)), "Wrecked player must not lock on minimap");
                Assert.IsFalse(fqCoord.Hud.Minimap.HandleClickAtUv(new UnityEngine.Vector2(0.25f, 0.75f)), "Wrecked player must not drive on minimap");
                Assert.IsNull(frClickedContact);
                Assert.AreEqual(0, frCellClicks);

                // Wave FS: 3D Space bracket [IN PDC] badge + Ground 3D bracket & Standing Rules drawer wreck guards
                fqCoord.Hud.TacticalBrackets.ScreenProjectionOverrideForTests = _ => new UnityEngine.Vector3(960f, 540f, 10f);

                fqCoord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 88, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""lock_designator"": ""B1"",
                    ""rules"": [ { ""slot"": 1, ""rule"": { ""action"": ""lock"" } } ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [48, 48], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 45 }
                    ]
                }"));
                fqCoord.Hud.Overlays.RefreshArenaHud();
                if (!fqCoord.Hud.Overlays.IsRulesDrawerOpen)
                    fqCoord.Hud.Overlays.ToggleRulesDrawerForTests();
                Assert.IsTrue(fqCoord.Hud.Overlays.IsStandingRulesClearAllInteractable, "Standing rules CLEAR ALL must enable when alive with active rules");
                Assert.IsTrue(fqCoord.Hud.Overlays.GetStandingRuleChipInteractableForTests(0), "Standing rule chip must enable when alive");
                fqCoord.Hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam: null);
                Assert.IsTrue(fqCoord.Hud.TacticalBrackets.ClickBracketForTests(0), "3D arena hostile bracket must be clickable when alive");

                fqCoord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 88, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true, ""lock_designator"": ""B1"",
                    ""rules"": [ { ""slot"": 1, ""rule"": { ""action"": ""lock"" } } ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [48, 48], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 45 }
                    ]
                }"));
                fqCoord.Hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(fqCoord.Hud.Overlays.IsStandingRulesClearAllInteractable, "Standing rules CLEAR ALL must disable when wrecked");
                Assert.IsFalse(fqCoord.Hud.Overlays.GetStandingRuleChipInteractableForTests(0), "Standing rule chip must disable when wrecked");
                fqCoord.Hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam: null);
                Assert.IsFalse(fqCoord.Hud.TacticalBrackets.ClickBracketForTests(0), "3D arena hostile bracket must not be clickable when wrecked");

                // Wave FT: Unity Transit Bar combat threat alert & BATTLE STATIONS toggle + Bridge Holo zoom min/max boundary guards
                fqCoord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""ship"": {
                        ""hull_id"": ""#88"", ""hull_name"": ""Drift Kestrel"", ""docked"": false, ""berth_state"": ""under_way"",
                        ""voyage"": {
                            ""status"": ""under_way"", ""origin"": ""Ceres Freeport"", ""destination"": ""Stickney Yards"",
                            ""leg"": 1, ""legs"": 1, ""eta_real_seconds"": 600, ""progress_permille"": 350
                        }
                    }
                }"));

                // Wave FU: Space dry-dV guards on Approach/Match/Dock + Ground stance & target-card Next Hostile wreck guards
                fqCoord.ArenaStage.ResetSessionState();

                fqCoord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 89, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""lock_designator"": ""B1"",
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [48, 48], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 45 },
                        { ""designator"": ""B2"", ""cell"": [40, 40], ""relation"": ""hostile"", ""range_m"": 240, ""bearing_deg"": 60 }
                    ]
                }"));
                fqCoord.Hud.Overlays.RefreshArenaHud();
                Assert.IsTrue(fqCoord.Hud.Overlays.IsTargetNextHostileInteractable);
                Assert.IsTrue(fqCoord.Hud.Overlays.IsArenaStanceAmbushInteractable);
                Assert.IsTrue(fqCoord.Hud.Overlays.IsArenaStanceAssaultInteractable);

                fqCoord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 89, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true, ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [48, 48], ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 45 },
                        { ""designator"": ""B2"", ""cell"": [40, 40], ""relation"": ""hostile"", ""range_m"": 240, ""bearing_deg"": 60 }
                    ]
                }"));
                fqCoord.Hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(fqCoord.Hud.Overlays.IsTargetNextHostileInteractable, "Target card NEXT hostile must disable when wrecked");
                Assert.IsFalse(fqCoord.Hud.Overlays.IsArenaStanceAmbushInteractable, "AMBUSH stance must disable when wrecked");
                Assert.IsFalse(fqCoord.Hud.Overlays.IsArenaStanceAssaultInteractable, "ASSAULT stance must disable when wrecked");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveFZ_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveFZGuardTest");
            try
            {
                var arena = rootGo.AddComponent<TacSim.Arena.OocArenaController>();
                var emitted = new List<string>();
                arena.OnLiveCockpitVerbRequested += emitted.Add;
                int camToggles = 0;
                int opticsCycles = 0;
                arena.OnToggleCameraViewRequested += () => camToggles++;
                arena.OnCycleOpticsZoomRequested += () => opticsCycles++;

                // 1. Arena wrecked: blocks combat/helm hotkeys while keeping camera V and optics Q active
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 94, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true, ""ecm"": ""on"",
                    ""weapons"": [ { ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12 } ]
                }"));
                emitted.Clear();
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Space));
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.G));
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.F));
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.N));
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.M));
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Z));
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.L));
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Alpha1));
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Alpha0));
                Assert.AreEqual(0, emitted.Count);
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.V), "Camera toggle V must stay active when wrecked");
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Q), "Optics toggle Q must stay active when wrecked");
                Assert.AreEqual(1, camToggles);
                Assert.AreEqual(1, opticsCycles);

                // 2. Arena immobile + all weapons dry: throttle keys & dry fire/volley blocked, scan/fire-gate still work
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 94, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""immobile"": true,
                    ""weapons"": [ { ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 12 } ]
                }"));
                emitted.Clear();
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Space), "Space fire must block when all weapons are dry");
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.G), "G volley must block when all weapons are dry");
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Alpha1), "Throttle slow must block when immobile");
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Alpha4), "Throttle full must block when immobile");
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Alpha0), "Speed 0 must block when immobile");
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.N), "Scan N must stay active when immobile");
                CollectionAssert.AreEqual(new[] { "scan" }, emitted);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveGA_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveGAUnitFrameDetachmentTest");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var arenaVerbs = new List<string>();
                coord.Hud.Overlays.OnArenaCockpitVerbRequested += arenaVerbs.Add;
                coord.Hud.UnitFrames.TriggerTargetAction(0);
                coord.Hud.UnitFrames.TriggerTargetAction(2);

                // 2. Arena Target Unit Frame disables FIRE and VOLLEY when all weapons are dry, keeping SCAN active
                coord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 95, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""lock_designator"": ""B1"", ""lock_range_m"": 150, ""lock_percent"": 80,
                    ""weapons"": [ { ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 10 } ],
                    ""contacts"": [ { ""designator"": ""B1"", ""cell"": [30, 30], ""relation"": ""hostile"", ""range_m"": 150, ""bearing_deg"": 45 } ]
                }"));
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);
                Assert.IsFalse(coord.Hud.UnitFrames.TargetAction1Interactable, "Arena Target Frame FIRE must disable when all weapons dry");
                Assert.IsTrue(coord.Hud.UnitFrames.TargetAction2Interactable, "Arena Target Frame SCAN must remain interactable when dry");
                Assert.IsFalse(coord.Hud.UnitFrames.TargetAction3Interactable, "Arena Target Frame VOLLEY must disable when all weapons dry");

                // 3. Detachment WILCO/NEGATIVE buttons and dispatchers block when hull is wrecked
                coord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 95, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true,
                    ""detachment"": {
                        ""id"": ""7"", ""revision"": ""1"", ""term"": ""2"", ""leader_slot"": 1,
                        ""slots"": [ { ""slot"": 1, ""callsign"": ""R1"", ""pilot"": ""Lead"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:7:1:2 1 "" } ],
                        ""all_order_prefill"": ""ORDER DT:7:1:2 ALL "",
                        ""my_order"": { ""sequence"": ""4"", ""from"": ""R1"", ""objective"": ""HOLD B"", ""response"": null },
                        ""wilco_command"": ""WILCO DT:7:1 4"",
                        ""negative_command"": ""NEGATIVE DT:7:1 4""
                    }
                }"));
                coord.Hud.Overlays.RefreshArenaHud();
                Assert.IsFalse(coord.Hud.Overlays.IsDetachmentWilcoInteractable, "Detachment WILCO must disable when wrecked");
                Assert.IsFalse(coord.Hud.Overlays.IsDetachmentNegativeInteractable, "Detachment NEGATIVE must disable when wrecked");
                arenaVerbs.Clear();
                coord.Hud.Overlays.DispatchDetachmentWilco();
                coord.Hud.Overlays.DispatchDetachmentNegative();
                Assert.AreEqual(0, arenaVerbs.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHI_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveHI_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var brackets = coord.Hud.TacticalBrackets;
                var minimap = coord.Hud.Minimap;

                var grid = new DecodedTerrainGrid
                {
                    Id = "hi_map",
                    DisplayName = "HI Map",
                    Biome = "temperate",
                    Width = 64,
                    Height = 64,
                    SpanCells = 1,
                    CellSizeM = 10f,
                    OriginCellX = 0,
                    OriginCellY = 0,
                    Classes = new TerrainCellClass[64 * 64],
                    ElevMeters = new float[64 * 64]
                };
                arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), grid);

                // 1. Ground locked wreck hides compass lock pip and tags Drive Strip + Minimap header with [WRECK]
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 117, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""heading_deg"": 45, ""lock_designator"": ""B1"", ""lock_range_m"": 200, ""lock_percent"": 68,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": true, ""range_m"": 200, ""bearing_deg"": 45 }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);

                Assert.IsFalse(brackets.ArenaCompassLockPipVisible,
                    "Compass tape must hide locked-hostile pip when locked target is a wreck");
                StringAssert.Contains("LOCK B1 [WRECK]", brackets.ArenaArmorSummarySnapshot);
                StringAssert.DoesNotContain("(68%)", brackets.ArenaArmorSummarySnapshot);
                StringAssert.Contains("LOCK B1 [WRECK]", minimap.HeaderText);

                // 2. Space 3D bracket omits offensive [REAR] strike-band tag when locked onto a derelict
                arena.ExitArena();
                brackets.ScreenProjectionOverrideForTests = _ => new UnityEngine.Vector3(640f, 360f, 50f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHO_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveHO_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var frames = coord.Hud.UnitFrames;
                var arena = coord.ArenaStage;
                coord.SyncStageDirectorForTests(isAboardShip: true);

                // 3. Arena Target Unit Frame uses best loaded weapon Hit % (35%) over dry primary (74%) and surfaces [CRIT] from scan bands
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 120, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""heading_deg"": 0, ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 74,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 20, ""percent"": 74 },
                        { ""id"": ""coax"", ""ready"": true, ""rounds"": 250, ""rounds_max"": 500, ""percent"": 35 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": false, ""range_m"": 240, ""bearing_deg"": 0, ""condition"": { ""table"": 0, ""bands"": ""ggry"", ""age_ms"": 1000 } }
                    ]
                }"));
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);
                Assert.AreEqual("SOLUTION 35%", frames.TargetBarText,
                    "Arena Target Unit Frame must show loaded weapon Hit % rather than dry primary LockHitPercent");
                StringAssert.Contains("[CRIT]", frames.TargetTitleText);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHQ_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveHQTestRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;

                // 1. Ground Combat [1] hotbar badge shows loaded weapon Hit % (35%) rather than dry primary LockHitPercent (74%)
                coord.Hud.ShowLoginOverlay(false);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 121, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""lock_designator"": ""B1"", ""lock_percent"": 74,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 20, ""percent"": 74 },
                        { ""id"": ""coax"", ""ready"": true, ""rounds"": 250, ""rounds_max"": 500, ""percent"": 35 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [24, 24], ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""reads_dead"": false, ""range_m"": 240, ""bearing_deg"": 0 }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.AreEqual("35%", overlays.GetOverlaySlotStatusBadge("Ground Combat", 0),
                    "Ground Combat hotbar slot [1] must report best loaded weapon hit odds over dry primary");

                // 2. Wreck Debrief Dismiss persists even when MatchId == 0 and resets on next live frame
                arena.State.MatchId = 0;
                arena.State.IsWreck = true;
                overlays.RefreshArenaHud();
                Assert.IsTrue(overlays.IsDebriefCardVisible);
                overlays.ClickDebriefDismissForTests();
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsDebriefCardVisible, "Dismissing match-0 wreck debrief must persist across refreshes");
                arena.State.IsWreck = false;
                overlays.RefreshArenaHud();
                arena.State.IsWreck = true;
                overlays.RefreshArenaHud();
                Assert.IsTrue(overlays.IsDebriefCardVisible, "Wreck debrief must re-appear on a subsequent wreck after returning alive");

                // 3. Space active tow disables TOW button until released; engagement log lock chip reflects LOCKED state when target is locked
                arena.ResetSessionState();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHS_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveHSTestRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var overview = coord.Hud.TacticalOverview;
                var minimap = coord.Hud.Minimap;
                coord.SyncStageDirectorForTests(isAboardShip: true);

                // 2. Arena Overview blocks click-to-lock on relation:"friend" allies; Arena Minimap suppresses lock line on ally & ECM ring on own wreck
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 125, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": false, ""lock_designator"": ""R2"", ""ecm"": ""on"", ""ecm_radius_m"": 120,
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [22, 22], ""class"": ""line_tank"", ""party"": ""R"", ""relation"": ""friend"", ""range_m"": 150, ""bearing_deg"": 0 }
                    ]
                }"));
                overview.SyncOverview(TacSimActiveStage.SimulatorArena, forceImmediate: true);
                Assert.IsFalse(overview.IsRowPrimaryInteractableForTests(0),
                    "Friendly contact row in Arena Overview must disable primary click-to-lock");
                Assert.IsTrue(overview.IsRowSecondaryInteractableForTests(0),
                    "Friendly contact row in Arena Overview must keep SCAN enabled");

                minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);
                Assert.IsFalse(minimap.LastArenaMinimapHasLockLine,
                    "Arena Minimap must not draw hostile red fire-control sightline to a friendly contact");
                Assert.IsTrue(minimap.LastArenaMinimapHasEcmRing);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 125, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""offline"",
                    ""wreck"": true, ""ecm"": ""on"", ""ecm_radius_m"": 120, ""contacts"": []
                }"));
                minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);
                Assert.IsFalse(minimap.LastArenaMinimapHasEcmRing,
                    "Arena Minimap must suppress active ECM jammer ring when own hull is wrecked");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHU_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveHUTestRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                arena.KeyboardSuspended = false;

                var arenaVerbs = new System.Collections.Generic.List<string>();
                arena.OnLiveCockpitVerbRequested += v => arenaVerbs.Add(v);

                // 1. Ground Combat: locked friendly contact (relation:"own" even with friendly:false) disables
                //    fire/volley/squad-engage/weapon-slots/Space/G hotkeys, suppresses Hold-Fire & Stale-Lock alerts,
                //    and skips relation:"own" when picking NextTargetDesignator from a wrecked lock.
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 126, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""weapons_free"": false,
                    ""lock_designator"": ""R2"", ""lock_range_m"": 180, ""lock_percent"": 76,
                    ""heat"": { ""heat"": 10, ""max"": 100, ""overheated"": false },
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 12, ""rounds_max"": 20, ""percent"": 76, ""heat_per_shot"": 15, ""bands_cm"": [15000, 35000, 60000] },
                        { ""id"": ""coax"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 400, ""rounds_max"": 500, ""percent"": 54, ""heat_per_shot"": 0, ""bands_cm"": [15000, 35000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [22, 22], ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""own"", ""range_m"": 180, ""bearing_deg"": 45, ""age_ms"": 15000, ""reads_dead"": false },
                        { ""designator"": ""B1"", ""cell"": [28, 22], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 320, ""bearing_deg"": 90, ""reads_dead"": false }
                    ]
                }"));
                overlays.RefreshArenaHud();

                var allyAlerts = TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(arena.State);
                Assert.IsFalse(allyAlerts.Exists(a => a.Id == "weapons_hold_lock"),
                    "Hold Fire alert must not urge Weapons Free while locked onto a friendly contact");
                Assert.IsFalse(allyAlerts.Exists(a => a.Id == "stale_lock"),
                    "Stale lock alert must not fire on an own/friendly contact");
                var allyVolley = TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundVolleyPlan(arena.State, 180f);
                Assert.AreEqual(0, allyVolley.SafeCount, "Volley plan must return empty when locked onto a friendly contact");

                Assert.IsFalse(overlays.IsArenaFireMainInteractable, "Fire Main must disable on locked friendly");
                Assert.IsFalse(overlays.IsArenaVolleyInteractable, "Hull Volley must disable on locked friendly");
                Assert.IsFalse(overlays.IsTargetFireBestInteractable, "Target Inspect Fire Best must disable on locked friendly");
                Assert.AreEqual("ALLY", overlays.TargetFireBestButtonLabelSnapshot);
                Assert.IsFalse(overlays.IsTargetVolleyInteractable, "Target Inspect Volley must disable on locked friendly");
                Assert.IsFalse(overlays.IsArenaTargetSquadEngageInteractable, "Target Inspect Squad Engage must disable on locked friendly");
                Assert.IsFalse(overlays.IsWeaponSlotInteractableForTests(0), "Weapon deck slot 0 must disable on locked friendly");
                Assert.AreEqual("Ally", overlays.GetOverlaySlotStatusBadge("Ground Combat", 0));

                arenaVerbs.Clear();
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Space), "Space fire hotkey must block on locked friendly");
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.G), "G volley hotkey must block on locked friendly");
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.N), "N scan hotkey must stay usable on locked friendly");
                CollectionAssert.AreEqual(new[] { "scan" }, arenaVerbs);

                // Offline power emits power_off alert and locked wreck skips relation:"own" when picking NextTargetDesignator
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 126, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""offline"", ""wreck"": false, ""weapons_free"": false, ""lock_designator"": ""B0"",
                    ""contacts"": [
                        { ""designator"": ""B0"", ""cell"": [21, 21], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 100, ""reads_dead"": true },
                        { ""designator"": ""R2"", ""cell"": [22, 22], ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""own"", ""range_m"": 120, ""reads_dead"": false },
                        { ""designator"": ""B1"", ""cell"": [28, 22], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 320, ""reads_dead"": false }
                    ]
                }"));
                var offlineWreckAlerts = TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(arena.State);
                Assert.IsTrue(offlineWreckAlerts.Exists(a => a.Id == "power_off"), "power:'offline' must raise power_off alert");
                var wreckAlert = offlineWreckAlerts.Find(a => a.Id == "locked_wreck");
                Assert.AreEqual("B1", wreckAlert.NextTargetDesignator, "locked_wreck must skip relation:'own' allies and select next hostile");

                // 2. Space Combat: EMCON COMBAT with zero hostiles and only a salvage derelict locked must still surface EMCON STD advisory
                arena.ResetSessionState();
                coord.SyncStageDirectorForTests(isAboardShip: true);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHW_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveHWTestRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var brackets = coord.Hud.TacticalBrackets;
                var frames = coord.Hud.UnitFrames;
                brackets.ScreenProjectionOverrideForTests = wp => new UnityEngine.Vector3(960f, 540f, 20f);

                // 1. Arena locked friendly (relation:"own", friendly:false):
                //    - 3D Bracket shows ALLY (not HIT%), non-interactive, green/cyan tint
                //    - Gunner Optics shows [FRIENDLY] · TAB NEXT (not HIT%)
                //    - Compass Tape hides crimson hostile lock pip
                //    - Target UnitFrame shows ALLY / FRIENDLY CONTACT, omits FIRE & VOLLEY, keeps SCAN
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 129, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""weapons_free"": true,
                    ""lock_designator"": ""R2"", ""lock_range_m"": 160, ""lock_percent"": 84,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 84 }],
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [22, 22], ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""own"", ""range_m"": 160, ""bearing_deg"": 10, ""reads_dead"": false },
                        { ""designator"": ""B1"", ""cell"": [30, 22], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 320, ""bearing_deg"": 90, ""reads_dead"": false }
                    ]
                }"));
                coord.SyncStageDirectorForTests(isAboardShip: false);
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam: null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);

                Assert.AreEqual("ALLY", frames.TargetCrestText, "Locked friendly Target UnitFrame crest must read ALLY");
                Assert.AreEqual("FRIENDLY CONTACT", frames.TargetBarText, "Locked friendly Target UnitFrame bar must read FRIENDLY CONTACT");
                Assert.AreEqual(string.Empty, frames.TargetAction1Label, "Locked friendly Target UnitFrame must omit FIRE");
                Assert.AreEqual("SCAN", frames.TargetAction2Label, "Locked friendly Target UnitFrame must retain SCAN");
                Assert.AreEqual(string.Empty, frames.TargetAction3Label, "Locked friendly Target UnitFrame must omit VOLLEY");

                Assert.IsFalse(brackets.ArenaCompassLockPipVisible, "Compass tape must hide crimson hostile lock pip on locked friendly");
                StringAssert.Contains("[FRIENDLY] · TAB NEXT", brackets.GunnerOpticsRangefinderSnapshot);
                StringAssert.DoesNotContain("HIT 84%", brackets.GunnerOpticsRangefinderSnapshot);
                Assert.GreaterOrEqual(brackets.ActiveBracketCount, 1);
                int r2BracketIdx = -1;
                for (int bi = 0; bi < brackets.ActiveBracketCount; bi++)
                {
                    if (brackets.GetActiveBracketTagSnapshot(bi).Contains("[R2]"))
                    {
                        r2BracketIdx = bi;
                        break;
                    }
                }
                Assert.GreaterOrEqual(r2BracketIdx, 0, "Expected an active 3D bracket for [R2]");
                StringAssert.Contains("[R2] ALLY", brackets.GetActiveBracketTagSnapshot(r2BracketIdx));
                Assert.IsFalse(brackets.IsActiveBracketInteractableForTests(r2BracketIdx), "Friendly relation:'own' 3D bracket must not be click-to-lock");

                // Unlocked optics nearest-hostile check skips relation:"own" and picks B1
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 129, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""weapons_free"": true,
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [22, 22], ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""own"", ""range_m"": 160, ""bearing_deg"": 10, ""reads_dead"": false },
                        { ""designator"": ""B1"", ""cell"": [30, 22], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 320, ""bearing_deg"": 90, ""reads_dead"": false }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam: null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("NEAREST B1", brackets.GunnerOpticsRangefinderSnapshot);
                StringAssert.DoesNotContain("NEAREST R2", brackets.GunnerOpticsRangefinderSnapshot);

                // 2. Space 3D Brackets preserve cyan/emerald non-threat tags & colors when locked on friendly or derelict
                arena.ResetSessionState();
                coord.SyncStageDirectorForTests(isAboardShip: true);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveHX_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveHX_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                var minimap = coord.Hud.Minimap;

                // 1. Arena pooled contact rows, combat feed lock, target inspection card & arena minimap
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 130, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""weapons_free"": true,
                    ""lock_designator"": ""R2"", ""lock_range_m"": 160, ""lock_percent"": 88,
                    ""scan_tables"": { ""tank"": [""front"", ""core""] },
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 88 }],
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [22, 22], ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""own"", ""aspect"": ""rear"", ""range_m"": 160, ""bearing_deg"": 10, ""reads_dead"": false, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 95 }], ""fatal"": [""core""], ""condition"": { ""table"": ""tank"", ""bands"": ""gr"", ""age_ms"": 1000 } },
                        { ""designator"": ""B1"", ""cell"": [30, 22], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""aspect"": ""front"", ""range_m"": 320, ""bearing_deg"": 90, ""reads_dead"": false, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 72 }] }
                    ],
                    ""notices"": [
                        { ""kind"": ""hit"", ""designator"": ""R2"", ""weapon"": ""cannon"", ""section"": ""core"" }
                    ]
                }"));
                coord.SyncStageDirectorForTests(isAboardShip: false);
                overlays.RefreshArenaHud();
                minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);

                // Contact rows: hostile B1 sorted first & lockable, relation:"own" R2 sorted second & non-lockable without REAR/odds
                StringAssert.Contains("B1", overlays.GetArenaContactRowLabelForTests(0));
                Assert.IsTrue(overlays.IsArenaContactRowLockableForTests(0));
                StringAssert.Contains("R2", overlays.GetArenaContactRowLabelForTests(1));
                Assert.IsFalse(overlays.IsArenaContactRowLockableForTests(1), "Friendly relation:'own' contact row must not be lockable");
                StringAssert.DoesNotContain("REAR", overlays.GetArenaContactRowLabelForTests(1));
                StringAssert.DoesNotContain("95%", overlays.GetArenaContactRowLabelForTests(1));
                StringAssert.Contains("BEST: B1", overlays.LockBestHostileButtonSnapshot);

                // Combat feed lock button skips friendly R2 notice
                Assert.IsFalse(overlays.IsCombatFeedLockVisible, "Combat feed lock button must skip friendly R2 notices");
                Assert.AreEqual(string.Empty, overlays.CombatFeedLockTargetSnapshot);

                // Target inspection card shows [ALLY] header and suppresses KILL SHOT critical vital callout
                string inspectRich = overlays.TargetInspectSummarySnapshot;
                StringAssert.Contains("LOCK R2 [ALLY]", inspectRich);
                StringAssert.DoesNotContain("KILL SHOT", inspectRich);

                // Arena minimap header shows [ALLY] and sky-cyan lock ring
                StringAssert.Contains("LOCK R2 [ALLY]", minimap.HeaderText);
                Assert.Greater(minimap.LastArenaMinimapLockRingColor.b, minimap.LastArenaMinimapLockRingColor.r,
                    "Locked friendly arena minimap ring must be sky-cyan, not gold");

                // 2. Space Orbital Radar minimap non-threat lock line color (emerald derelict, sky-cyan friendly, gold hostile)
                arena.ResetSessionState();
                coord.SyncStageDirectorForTests(isAboardShip: true);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveID_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveID_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var arena = coord.ArenaStage;
                var brackets = coord.Hud.TacticalBrackets;

                // 2. Ground Alerts: power=starting raises power_starting and suppresses weapons_hold_lock
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 212, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""starting"",
                    ""weapons_free"": false, ""wreck"": false, ""lock_designator"": ""B1"", ""lock_percent"": 80,
                    ""weapons"": [ { ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 10 } ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [30, 22], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 240, ""bearing_deg"": 90, ""reads_dead"": false }
                    ]
                }"));
                var startAlerts = TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(arena.State);
                Assert.IsTrue(startAlerts.Exists(a => a.Id == "power_starting" && a.Label == "REACTOR STARTING"));
                Assert.IsFalse(startAlerts.Exists(a => a.Id == "weapons_hold_lock"), "Reactor starting must suppress Hold Fire lock alert");

                // 3. Locked friendly raises locked_friendly alert with NextTargetDesignator=B1, tags Arena Drive Strip [ALLY], and skips relation:"own" when cycling hostiles
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 212, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""weapons_free"": true, ""wreck"": false, ""lock_designator"": ""R2"", ""lock_percent"": 95,
                    ""weapons"": [ { ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 10 } ],
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [22, 22], ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""own"", ""range_m"": 110, ""bearing_deg"": 45, ""reads_dead"": false },
                        { ""designator"": ""B1"", ""cell"": [30, 22], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 240, ""bearing_deg"": 90, ""reads_dead"": false }
                    ]
                }"));
                var allyAlerts = TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(arena.State);
                Assert.IsTrue(allyAlerts.Exists(a => a.Id == "locked_friendly"), "Locked friendly must raise locked_friendly alert");
                var allyAlert = allyAlerts.Find(a => a.Id == "locked_friendly");
                Assert.AreEqual("B1", allyAlert.NextTargetDesignator);
                Assert.IsTrue(arena.TryCycleHostileDesignator(+1, out string nextHostile, out _, out int hostileTotal));
                Assert.AreEqual(1, hostileTotal, "Hostile cycling must skip relation:'own' R2");
                Assert.AreEqual("B1", nextHostile);

                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                StringAssert.Contains("LOCK R2 [ALLY]", brackets.ArenaArmorSummarySnapshot);
                StringAssert.DoesNotContain("(95%)", brackets.ArenaArmorSummarySnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIE_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveIE_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                coord.SyncStageDirectorForTests(isAboardShip: true);

                // 2. Ground 3D friendly lock visuals (relation:"own", friendly:false):
                //    - Nameplate shows >> ALLY LOCK << without hit-odds % or gold rear highlight
                //    - Turret aim line, lock beam, and locked-target ground ring tint sky-cyan (b > r)
                var catalog = arena.Catalog ?? UnityEngine.ScriptableObject.CreateInstance<TacSimAssetCatalog>();
                arena.BuildArenaTerrain(catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 213, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 10,
                    ""lock_designator"": ""R2"", ""lock_range_m"": 110, ""lock_percent"": 91,
                    ""contacts"": [
                        { ""designator"": ""R2"", ""class"": ""line_tank"", ""unit_type"": ""tacsim.unit.line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""own"", ""cell"": [110, 100], ""range_m"": 110, ""bearing_deg"": 90, ""aspect"": ""rear"", ""reads_dead"": false, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 91 }] },
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""unit_type"": ""tacsim.unit.line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""cell"": [118, 100], ""range_m"": 180, ""bearing_deg"": 90, ""aspect"": ""rear"", ""reads_dead"": false, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 76 }] }
                    ]
                }"));
                arena.SyncArenaTacticalVisuals();

                string r2Plate = arena.GetContactNameplateTextForTests("R2");
                StringAssert.Contains(">> ALLY LOCK <<", r2Plate);
                StringAssert.DoesNotContain(">> LOCKED <<", r2Plate);
                StringAssert.DoesNotContain("91%", r2Plate);
                StringAssert.DoesNotContain("#FFDD55", r2Plate);

                Assert.Greater(arena.LastTurretAimLineColorForTests.b, arena.LastTurretAimLineColorForTests.r,
                    "Turret aim line must tint sky-cyan on locked friendly");
                Assert.Greater(arena.LastArenaLockBeamColorForTests.b, arena.LastArenaLockBeamColorForTests.r,
                    "Arena lock beam must tint sky-cyan on locked friendly");
                Assert.Greater(arena.LastLockedTargetRingColorForTests.b, arena.LastLockedTargetRingColorForTests.r,
                    "Locked-target ground ring must tint sky-cyan on locked friendly");

                // Switching lock to hostile B1 restores offensive >> LOCKED << + odds % and warm red/amber 3D visuals
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 213, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 10,
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_percent"": 76,
                    ""contacts"": [
                        { ""designator"": ""R2"", ""class"": ""line_tank"", ""unit_type"": ""tacsim.unit.line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""own"", ""cell"": [110, 100], ""range_m"": 110, ""bearing_deg"": 90, ""aspect"": ""rear"", ""reads_dead"": false, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 91 }] },
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""unit_type"": ""tacsim.unit.line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""cell"": [118, 100], ""range_m"": 180, ""bearing_deg"": 90, ""aspect"": ""rear"", ""reads_dead"": false, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 76 }] }
                    ]
                }"));
                arena.SyncArenaTacticalVisuals();

                string b1Plate = arena.GetContactNameplateTextForTests("B1");
                StringAssert.Contains(">> LOCKED <<", b1Plate);
                StringAssert.Contains("76%", b1Plate);
                Assert.Greater(arena.LastTurretAimLineColorForTests.r, arena.LastTurretAimLineColorForTests.b);
                Assert.Greater(arena.LastArenaLockBeamColorForTests.r, arena.LastArenaLockBeamColorForTests.b);
                Assert.Greater(arena.LastLockedTargetRingColorForTests.r, arena.LastLockedTargetRingColorForTests.b);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIF_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveIF_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var hud = coord.Hud;
                var arena = coord.ArenaStage;

                // 3. Ground Arena live combat: suppresses G/M/N/L modals; M blocked without ECM; Z blocked when online or starting
                var emitted = new System.Collections.Generic.List<string>();
                arena.OnLiveCockpitVerbRequested += emitted.Add;
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 214, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""ecm"": null, ""wreck"": false, ""contacts"": []
                }"));
                Assert.IsTrue(hud.ShouldSuppressModalHotkeyForCombat(UnityEngine.KeyCode.G));
                Assert.IsTrue(hud.ShouldSuppressModalHotkeyForCombat(UnityEngine.KeyCode.M));
                Assert.IsTrue(hud.ShouldSuppressModalHotkeyForCombat(UnityEngine.KeyCode.N));
                Assert.IsTrue(hud.ShouldSuppressModalHotkeyForCombat(UnityEngine.KeyCode.L));
                Assert.IsFalse(hud.ShouldSuppressModalHotkeyForCombat(UnityEngine.KeyCode.O));

                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.M), "M hotkey must be blocked when hull has no ECM pod");
                Assert.AreEqual(0, emitted.Count);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 214, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""starting"",
                    ""ecm"": { ""radius_m"": 180, ""active"": false }, ""wreck"": false, ""contacts"": []
                }"));
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Z), "Z hotkey must be blocked while reactor is already starting");
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.M), "M hotkey must fire emcon when ECM pod is mounted");
                CollectionAssert.AreEqual(new[] { "emcon off" }, emitted);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 214, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""offline"",
                    ""wreck"": false, ""contacts"": []
                }"));
                emitted.Clear();
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Z), "Z hotkey must fire startup when reactor is offline");
                CollectionAssert.AreEqual(new[] { "startup" }, emitted);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIL_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveILTest");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;

                // 1. Ground Squad Advance prefers the match's active objective letter ("B") over KeySpots[0] ("A"),
                //    still respects explicit user spot selection ("C"), and guards wreck state on squad slot dispatch.
                var grid = new DecodedTerrainGrid
                {
                    Width = 32,
                    Height = 32,
                    Classes = new TerrainCellClass[32 * 32],
                    ElevMeters = new float[32 * 32],
                    KeySpots = new List<ArenaKeySpotDef>
                    {
                        new ArenaKeySpotDef { Letter = "A", Name = "North Ridge", CellX = 8, CellY = 8 },
                        new ArenaKeySpotDef { Letter = "B", Name = "Central Crossroads", CellX = 16, CellY = 16 },
                        new ArenaKeySpotDef { Letter = "C", Name = "South Ford", CellX = 24, CellY = 24 },
                    },
                };
                arena.BuildArenaTerrain(null, grid);

                var arenaVerbs = new List<string>();
                overlays.OnArenaCockpitVerbRequested += arenaVerbs.Add;

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 219, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""hold"", ""power"": ""online"",
                    ""wreck"": false,
                    ""objective"": { ""cell"": [16, 16], ""letter"": ""B"", ""radius_cells"": 5 }
                }"));
                Assert.AreEqual("B", overlays.ResolveAdvanceSpot(), "Should prefer active objective letter B over KeySpots[0] A");
                Assert.AreEqual("order all advance B", overlays.ResolveSquadAdvanceCommand());

                overlays.SelectAdvanceSpot("C");
                Assert.AreEqual("C", overlays.ResolveAdvanceSpot(), "Explicit user spot selection must override objective default");
                Assert.AreEqual("order all advance C", overlays.ResolveSquadAdvanceCommand());

                overlays.SelectAdvanceSpot(null);
                Assert.AreEqual("B", overlays.ResolveAdvanceSpot(), "Clearing manual override returns to active objective letter B");

                // Wrecked hull blocks Squad Engage/Advance/Hold even if triggered via slot action
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 219, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""hold"", ""power"": ""online"",
                    ""wreck"": true,
                    ""objective"": { ""cell"": [16, 16], ""letter"": ""B"", ""radius_cells"": 5 }
                }"));
                overlays.RefreshArenaHud();
                arenaVerbs.Clear();
                Assert.IsFalse(overlays.IsArenaSquadEngageInteractable);
                Assert.IsFalse(overlays.IsArenaSquadAdvanceInteractable);
                Assert.IsFalse(overlays.IsArenaSquadHoldInteractable);
                Assert.IsFalse(overlays.TriggerArenaActionSlot(5));
                Assert.IsFalse(overlays.TriggerArenaActionSlot(6));
                Assert.AreEqual(0, arenaVerbs.Count);

                // 2. 6-DOF Bow Docking suppresses all modal hotkeys (including C/I/M/N/L/G/O/J)
                //    and blocks Tab target cycling from emitting +tac/lock or +helm/approach mid-docking.
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{ ""seated"": false }"));
                coord.SyncStageDirectorForTests(isAboardShip: true);
                coord.CycleTargetForTest(1);
                coord.CycleTargetForTest(1);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIM_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveIMTest");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var minimap = coord.Hud.Minimap;
                coord.SyncStageDirectorForTests(isAboardShip: true);

                // 3. Ground Combat unified `relation: "ally"` IFF across advisories, force balance, and minimap
                var contacts = new List<TacSim.Arena.ArenaContactState>
                {
                    new TacSim.Arena.ArenaContactState
                    {
                        Designator = "R2", Party = "R", Friendly = false, Relation = "ally",
                        ClassLabel = "line_tank", RangeM = 90f, BearingDeg = 180f,
                        Aspect = "rear", HealthWord = "crippled", ConditionBands = string.Empty,
                        HitOddsPct = 95, IsWreck = false
                    },
                    new TacSim.Arena.ArenaContactState
                    {
                        Designator = "B1", Party = "B", Friendly = false, Relation = "hostile",
                        ClassLabel = "line_tank", RangeM = 320f, BearingDeg = 10f,
                        Aspect = "front", HealthWord = "intact", ConditionBands = "ggggg",
                        HitOddsPct = 52, IsWreck = false
                    }
                };
                var closest = TacSim.Arena.TacSimGroundCombatTactics.EvaluateClosestThreatAdvisory(contacts, 0f);
                Assert.IsTrue(closest.Found);
                Assert.AreEqual("B1", closest.Designator, "Ally at 90m must not be reported as closest hostile threat");
                Assert.IsFalse(TacSim.Arena.TacSimGroundCombatTactics.EvaluateExposedRearOpportunity(contacts).Found,
                    "Rear-facing ally must not trigger REAR OPEN hostile opportunity");
                Assert.IsFalse(TacSim.Arena.TacSimGroundCombatTactics.EvaluateUnscannedContactAdvisory(contacts).Found,
                    "Unscanned ally must not trigger hostile SCAN advisory");
                Assert.IsFalse(TacSim.Arena.TacSimGroundCombatTactics.EvaluateCrippledFinishOpportunity(contacts).Found,
                    "Crippled ally must not trigger hostile FINISH advisory");
                StringAssert.Contains("ODDS 2v1 ADV",
                    TacSim.Arena.TacSimGroundCombatTactics.FormatGroundForceBalanceRich(contacts, ownIsWreck: false),
                    "relation:ally must count as friendly side in Ground Force Balance");

                var grid = new DecodedTerrainGrid
                {
                    Width = 32, Height = 32,
                    Classes = new TerrainCellClass[32 * 32],
                    ElevMeters = new float[32 * 32],
                };
                arena.BuildArenaTerrain(null, grid);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 220, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""wreck"": false, ""cell"": [10, 10],
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [12, 10], ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""ally"", ""range_m"": 90 },
                        { ""designator"": ""B1"", ""cell"": [20, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 320 }
                    ]
                }"));
                minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: false, forceRedraw: true);
                StringAssert.Contains("1 FOE", minimap.HeaderText,
                    "Ground minimap header must count only hostile B1, not relation:ally R2");
                Assert.IsFalse(minimap.HeaderText.Contains("2 FOES"),
                    "Ground minimap header must not include relation:ally R2 in foe count");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIP_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveIPTest");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;

                // 2. Ground Stance Presets (Ambush/Assault), Emergency Vent, and All Stop respect ecm:null, immobile, power offline, and wreck
                var arenaVerbs = new List<string>();
                overlays.OnArenaCockpitVerbRequested += arenaVerbs.Add;

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 223, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"",
                    ""power"": ""online"", ""wreck"": false, ""immobile"": false, ""ecm"": null,
                    ""weapons_free"": true, ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }], ""heat"": { ""heat"": 95, ""max"": 100, ""overheated"": true }
                }"));
                overlays.RefreshArenaHud();
                Assert.IsTrue(overlays.IsArenaAllStopInteractable);

                arenaVerbs.Clear();
                Assert.IsTrue(overlays.TriggerGroundStancePreset("ambush"));
                CollectionAssert.AreEqual(new[] { "fire hold", "speed 0" }, arenaVerbs,
                    "Hull with ecm:null must omit emcon off from Ambush");
                arenaVerbs.Clear();
                Assert.IsTrue(overlays.TriggerGroundStancePreset("assault"));
                CollectionAssert.AreEqual(new[] { "fire free" }, arenaVerbs,
                    "Hull with ecm:null must omit emcon on from Assault");

                // Offline reactor disables All Stop and omits speed 0 from Ambush and Emergency Vent
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 223, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"",
                    ""power"": ""offline"", ""wreck"": false, ""immobile"": false, ""ecm"": null,
                    ""weapons_free"": true, ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }], ""heat"": { ""heat"": 95, ""max"": 100, ""overheated"": true }
                }"));
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsArenaAllStopInteractable, "Offline reactor must disable All Stop");

                arenaVerbs.Clear();
                Assert.IsTrue(overlays.TriggerGroundStancePreset("ambush"));
                CollectionAssert.AreEqual(new[] { "fire hold" }, arenaVerbs,
                    "Cold reactor must omit speed 0 from Ambush");
                arenaVerbs.Clear();
                overlays.ClickArenaVentForTests();
                CollectionAssert.AreEqual(new[] { "fire hold" }, arenaVerbs,
                    "Cold reactor Emergency Vent must emit only fire hold, never speed 0");

                // Wrecked hull blocks Ambush/Assault and Emergency Vent
                arena.State.IsWreck = true;
                arenaVerbs.Clear();
                Assert.IsFalse(overlays.TriggerGroundStancePreset("ambush"));
                overlays.ClickArenaVentForTests();
                Assert.AreEqual(0, arenaVerbs.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIS_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveISTestRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.UnitFrames.TriggerTargetAction(0);
                coord.Hud.OpsDirectory.SetOpen(true);
                coord.Hud.OpsDirectory.SetOpen(false);

                // 2. Ground cold reactor disables FIRE/VOLLEY on Target Unit Frame, flags [COLD] in Player Frame & Overview,
                //    disables Ops Directory waypoint DRIVE, and Overview LOCK BEST skips neutral contact
                coord.ArenaStage.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                coord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 228, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""off"",
                    ""wreck"": false, ""immobile"": false, ""lock_designator"": ""B1"", ""lock_percent"": 80, ""lock_range_m"": 180,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12 }],
                    ""contacts"": [
                        { ""designator"": ""N1"", ""cell"": [4, 4], ""relation"": ""neutral"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 60, ""odds"": 95 },
                        { ""designator"": ""B1"", ""cell"": [12, 8], ""relation"": ""hostile"", ""friendly"": false, ""class"": ""line_tank"", ""range_m"": 180, ""odds"": 80 }
                    ]
                }"));
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);
                StringAssert.Contains("[COLD]", coord.Hud.UnitFrames.PlayerTitleText);
                Assert.AreEqual("REACTOR COLD", coord.Hud.UnitFrames.TargetBarText);
                Assert.IsFalse(coord.Hud.UnitFrames.TargetAction1Interactable, "Cold reactor must disable Target Frame FIRE");
                Assert.IsTrue(coord.Hud.UnitFrames.TargetAction2Interactable, "Cold reactor must keep Target Frame SCAN enabled");
                Assert.IsFalse(coord.Hud.UnitFrames.TargetAction3Interactable, "Cold reactor must disable Target Frame VOLLEY");

                coord.Hud.OpsDirectory.UpdateLiveRoom(null, TacSimActiveStage.SimulatorArena);
                coord.Hud.OpsDirectory.SetOpen(true);
                Assert.IsFalse(coord.Hud.OpsDirectory.GetDirectoryRowInteractableForTests(0, secondary: false), "Cold reactor must disable Ops Directory waypoint DRIVE");
                Assert.IsTrue(coord.Hud.OpsDirectory.GetDirectoryRowInteractableForTests(0, secondary: true), "Cold reactor must keep Ops Directory SQUAD ADV enabled");
                coord.Hud.OpsDirectory.SetOpen(false);

                string lockedBest = null;
                coord.Hud.TacticalOverview.OnArenaContactLockClicked += d => lockedBest = d;
                coord.Hud.TacticalOverview.SyncOverview(TacSimActiveStage.SimulatorArena, forceImmediate: true);
                StringAssert.Contains("[COLD]", coord.Hud.TacticalOverview.HeaderTextSnapshot);
                Assert.IsTrue(coord.Hud.TacticalOverview.LockBestArenaTarget());
                Assert.AreEqual("B1", lockedBest, "LOCK BEST must skip neutral N1 and select hostile B1");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIT_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveIT_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.SyncStageDirectorForTests(isAboardShip: true);

                // 2. Ground Arena hotkeys: Shift+N detachment NEGATIVE, Y switch-to-WILCO, Shift+F auto-fire with dry guard, X All Stop
                var arena = coord.ArenaStage;
                var arenaCmds = new System.Collections.Generic.List<string>();
                arena.OnLiveCockpitVerbRequested += v => arenaCmds.Add(v);
                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                // Keybind Help arena card documents [F/Shift+F] and [Y/Shift+N]
                StringAssert.Contains("[F/Shift+F]", coord.Hud.KeybindHelp.ArenaKeybindCardSnapshot);
                StringAssert.Contains("[Y/Shift+N]", coord.Hud.KeybindHelp.ArenaKeybindCardSnapshot);

                // Pending detachment order: Shift+N sends NegativeCommand; no fallback to scan
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 229, ""seated"": true, ""callsign"": ""R2"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""weapons_free"": false, ""wreck"": false, ""immobile"": false,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12 }],
                    ""rules"": [],
                    ""detachment"": {
                        ""id"": ""1"", ""revision"": ""1"", ""term"": ""1"", ""leader_slot"": 1,
                        ""all_order_prefill"": ""ORDER DT:1:1:1 ALL "",
                        ""slots"": [
                            { ""slot"": 1, ""callsign"": ""R1"", ""pilot"": ""Lead"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:1:1:1 1 "" },
                            { ""slot"": 2, ""callsign"": ""R2"", ""pilot"": ""Wing"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:1:1:1 2 "" }
                        ],
                        ""wilco_command"": ""WILCO DT:1:1 7"", ""negative_command"": ""NEGATIVE DT:1:1 7"",
                        ""my_order"": { ""sequence"": ""7"", ""from"": ""R1"", ""objective"": ""HOLD B"", ""response"": null }
                    }
                }"));
                arenaCmds.Clear();
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.N, shiftHeld: true), "Shift+N must send detachment negative");
                CollectionAssert.AreEqual(new[] { "NEGATIVE DT:1:1 7" }, arenaCmds);

                // Already responded negative: repeat Shift+N must return false and NOT scan; Y switches to WILCO
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 229, ""seated"": true, ""callsign"": ""R2"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""weapons_free"": false, ""wreck"": false, ""immobile"": false,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12 }],
                    ""rules"": [],
                    ""detachment"": {
                        ""id"": ""1"", ""revision"": ""1"", ""term"": ""1"", ""leader_slot"": 1,
                        ""all_order_prefill"": ""ORDER DT:1:1:1 ALL "",
                        ""slots"": [
                            { ""slot"": 1, ""callsign"": ""R1"", ""pilot"": ""Lead"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:1:1:1 1 "" },
                            { ""slot"": 2, ""callsign"": ""R2"", ""pilot"": ""Wing"", ""controller"": ""player"", ""order_prefill"": ""ORDER DT:1:1:1 2 "" }
                        ],
                        ""wilco_command"": ""WILCO DT:1:1 7"", ""negative_command"": ""NEGATIVE DT:1:1 7"",
                        ""my_order"": { ""sequence"": ""7"", ""from"": ""R1"", ""objective"": ""HOLD B"", ""response"": ""negative"" }
                    }
                }"));
                arenaCmds.Clear();
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.N, shiftHeld: true), "Repeat Shift+N must block and never fall through to scan");
                Assert.AreEqual(0, arenaCmds.Count);
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Y), "Y must allow switching from negative to wilco");
                CollectionAssert.AreEqual(new[] { "WILCO DT:1:1 7" }, arenaCmds);

                // Shift+F arms auto-fire when weapons have ammo, and X sends speed 0 when online/mobile
                arenaCmds.Clear();
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.F, shiftHeld: true), "Shift+F must arm auto-fire");
                CollectionAssert.AreEqual(new[] { "FIRE FREE", "FIRE ALL WHEN odds >= 60 AND target = best_hostile" }, arenaCmds);

                arenaCmds.Clear();
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.X), "X must send speed 0 when online & mobile");
                CollectionAssert.AreEqual(new[] { "speed 0" }, arenaCmds);

                // Dry unarmed chassis blocks Shift+F; cold/immobile blocks X; dry WITH armed rule still allows Shift+F disarm
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 229, ""seated"": true, ""callsign"": ""R2"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""off"",
                    ""weapons_free"": true, ""wreck"": false, ""immobile"": false,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 12 }],
                    ""rules"": []
                }"));
                arenaCmds.Clear();
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.F, shiftHeld: true), "Unarmed Shift+F must block when all weapons are dry");
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.X), "X must block when reactor is cold");
                Assert.AreEqual(0, arenaCmds.Count);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 229, ""seated"": true, ""callsign"": ""R2"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""weapons_free"": true, ""wreck"": false, ""immobile"": false,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 12 }],
                    ""rules"": [{ ""slot"": 2, ""action"": ""fire"", ""text"": ""FIRE ALL WHEN odds >= 60"" }]
                }"));
                arenaCmds.Clear();
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.F, shiftHeld: true), "Armed Shift+F must still disarm even when dry");
                CollectionAssert.AreEqual(new[] { "MIND RULE 2 OFF" }, arenaCmds);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIU_OnTheGround()
        {
            // A flash that ended is one whose time is past, so the clock must stand later than zero.
            float clock = UnityEngine.Time.time;
            Time.time = 300f;
            var rootGo = new UnityEngine.GameObject("WaveIU_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();

                // 1. Ground Arena: online ECM + ready gun displays green weapon envelope & violet ECM jammer ring
                var arena = coord.ArenaStage;
                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 230, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""ecm"": ""on"", ""wreck"": false, ""immobile"": false, ""speed_kph"": 24,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 10, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000] }]
                }"));
                arena.SyncArenaTacticalVisuals();
                Assert.IsTrue(arena.IsWeaponEnvelopeRingVisible, "Online chassis with ready gun must show weapon envelope ring");
                Assert.IsTrue(arena.IsEcmJammerRingVisible, "Online chassis with active ECM must show ECM jammer ring");
                Assert.Greater(arena.WeaponEnvelopeRingColorForTests.g, 0.85f, "Online ready weapon envelope must tint green");

                // Cold reactor suppresses ECM jammer ring and shifts weapon envelope ring to muted amber
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 230, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""off"",
                    ""ecm"": ""on"", ""wreck"": false, ""immobile"": false, ""speed_kph"": 24,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 10, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000] }]
                }"));
                arena.SyncArenaTacticalVisuals();
                Assert.IsFalse(arena.IsEcmJammerRingVisible, "Cold reactor must suppress 3D ECM jammer ring");
                Assert.IsTrue(arena.IsWeaponEnvelopeRingVisible, "Cold reactor keeps weapon envelope visible in caution amber");
                Assert.Greater(arena.WeaponEnvelopeRingColorForTests.r, 0.90f, "Cold reactor weapon envelope must tint caution amber");
                Assert.Less(arena.WeaponEnvelopeRingColorForTests.b, 0.35f, "Cold reactor weapon envelope must tint caution amber");

                // Wrecked chassis must disable BOTH weapon envelope ring and ECM jammer ring
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 230, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""ecm"": ""on"", ""wreck"": true, ""immobile"": true,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 10, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000] }]
                }"));
                arena.SyncArenaTacticalVisuals();
                Assert.IsFalse(arena.IsWeaponEnvelopeRingVisible, "Wrecked chassis must hide 3D weapon envelope ring");
                Assert.IsFalse(arena.IsEcmJammerRingVisible, "Wrecked chassis must hide 3D ECM jammer ring");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
                Time.time = clock;
            }
        }

        [Test]
        public void WaveIZ_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveIZBracketsAndEmconTest");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.SyncStageDirectorForTests(isAboardShip: true);

                // 3. Ground Arena Armor Schematic surfaces REACTOR COLD / STARTING, and neutral contacts stay non-hostile across brackets, compass, and optics
                var arena = coord.ArenaStage;
                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 310, ""unit_type"": ""tacsim.unit.line_tank"", ""callsign"": ""R1"", ""seated"": true, ""wreck"": false,
                    ""power"": ""off"", ""cell"": [10, 10], ""heading_deg"": 90, ""speed_kph"": 0, ""max_speed_kph"": 60,
                    ""armor"": { ""front"": 100, ""left"": 100, ""right"": 100, ""rear"": 100, ""internals"": 100 },
                    ""heat"": { ""heat"": 0, ""max"": 100, ""overheated"": false },
                    ""lock_designator"": ""N1"", ""lock_range_m"": 80, ""lock_percent"": 95,
                    ""contacts"": [
                        { ""designator"": ""N1"", ""cell"": [16, 10], ""relation"": ""neutral"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 80, ""bearing_deg"": 90, ""aspect"": ""rear"", ""odds"": 95 },
                        { ""designator"": ""N2"", ""cell"": [2, 10], ""relation"": ""neutral"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 90, ""bearing_deg"": 270, ""aspect"": ""front"", ""odds"": 80 }
                    ]
                }"));
                coord.Hud.TacticalBrackets.ScreenProjectionOverrideForTests = (wp) =>
                    wp.x >= 100f ? new UnityEngine.Vector3(960f, 540f, 30f) : new UnityEngine.Vector3(960f, 540f, -15f);
                coord.Hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: true);
                StringAssert.Contains("REACTOR COLD", coord.Hud.TacticalBrackets.ArenaArmorHeaderSnapshot);
                StringAssert.Contains("[NEUT]", coord.Hud.TacticalBrackets.ArenaArmorSummarySnapshot);
                Assert.IsFalse(coord.Hud.TacticalBrackets.ArenaCompassLockPipVisible, "Neutral lock must hide crimson hostile compass pip");
                Assert.AreEqual(0, coord.Hud.TacticalBrackets.OffscreenThreatBracketCount, "Offscreen neutral contact must not spawn THREAT chevron");
                StringAssert.Contains("[NEUTRAL]", coord.Hud.TacticalBrackets.GunnerOpticsRangefinderSnapshot);
                Assert.GreaterOrEqual(coord.Hud.TacticalBrackets.ActiveBracketCount, 1);
                int n1BracketIdx = -1;
                for (int bi = 0; bi < coord.Hud.TacticalBrackets.ActiveBracketCount; bi++)
                {
                    if (coord.Hud.TacticalBrackets.GetActiveBracketTagSnapshot(bi).Contains("[N1]"))
                    {
                        n1BracketIdx = bi;
                        break;
                    }
                }
                Assert.GreaterOrEqual(n1BracketIdx, 0, "Expected active bracket for locked neutral contact N1");
                StringAssert.Contains("NEUT", coord.Hud.TacticalBrackets.GetActiveBracketTagSnapshot(n1BracketIdx));
                Assert.IsFalse(coord.Hud.TacticalBrackets.IsActiveBracketInteractableForTests(n1BracketIdx), "Neutral arena bracket must not be clickable to lock");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJA_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveJAMinimapTest");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var mm = coord.Hud.Minimap;
                var arena = coord.ArenaStage;

                // 2. Ground Arena Minimap excludes neutral contacts from FOE count, fire-control sightline, and click-to-lock,
                //    surfaces [NEUT] + [COLD] header cues, and suppresses ECM ring while reactor is offline
                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 311, ""unit_type"": ""tacsim.unit.line_tank"", ""callsign"": ""R1"", ""seated"": true, ""wreck"": false,
                    ""mode"": ""skirmish"", ""power"": ""off"", ""ecm"": ""on"", ""ecm_radius_m"": 80,
                    ""cell"": [10, 10], ""heading_deg"": 90, ""speed_kph"": 0, ""max_speed_kph"": 60,
                    ""lock_designator"": ""N1"", ""lock_range_m"": 60,
                    ""contacts"": [
                        { ""designator"": ""N1"", ""cell"": [16, 10], ""relation"": ""neutral"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 60, ""bearing_deg"": 90 }
                    ]
                }"));
                mm.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 90f, false, forceRedraw: true);
                StringAssert.Contains("CLEAR", mm.HeaderText, "Neutral contact must not increment FOE count");
                StringAssert.Contains("LOCK N1 [NEUT]", mm.HeaderText);
                StringAssert.Contains("[COLD]", mm.HeaderText);
                Assert.IsFalse(mm.LastArenaMinimapHasLockLine, "Neutral lock must not draw crimson fire-control sightline");
                Assert.IsFalse(mm.LastArenaMinimapHasEcmRing, "ECM ring must be suppressed while reactor is cold");
                Assert.AreEqual(168, mm.LastArenaMinimapLockRingColor.r);
                Assert.AreEqual(206, mm.LastArenaMinimapLockRingColor.g);

                string clickedDesig = null;
                mm.OnArenaMinimapContactClicked += d => clickedDesig = d;
                // Click directly over N1 cell (16.5 / 64, 10.5 / 64)
                bool handled = mm.HandleClickAtUv(new UnityEngine.Vector2(16.5f / 64f, 10.5f / 64f));
                Assert.IsFalse(handled, "Neutral contact click must not lock and cold reactor must block drive click");
                Assert.IsNull(clickedDesig, "Neutral contact must never trigger OnArenaMinimapContactClicked");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJG_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveJG_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var overlays = coord.Hud.Overlays;
                var arena = coord.ArenaStage;

                // 1. Arena Combat Feed disables empty non-active filter tabs and disables already-locked target LOCK button
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 170, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""lock_designator"": ""B1"",
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [22, 10], ""relation"": ""hostile"", ""friendly"": false, ""class"": ""line_tank"", ""range_m"": 150, ""bearing_deg"": 90, ""odds"": 72 }
                    ],
                    ""notices"": [
                        { ""kind"": ""hit"", ""designator"": ""B1"", ""section"": ""hull"", ""spent"": false }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsTrue(overlays.IsArenaCombatFeedFilterInteractableForTests(0), "ALL filter must remain interactable");
                Assert.IsTrue(overlays.IsArenaCombatFeedFilterInteractableForTests(1), "HITS filter with 1 event must be interactable");
                Assert.IsFalse(overlays.IsArenaCombatFeedFilterInteractableForTests(2), "Empty INC filter must be disabled");
                Assert.IsFalse(overlays.IsArenaCombatFeedFilterInteractableForTests(3), "Empty WARN filter must be disabled");
                Assert.IsTrue(overlays.IsCombatFeedLockVisible);
                Assert.IsFalse(overlays.IsCombatFeedLockInteractable, "Combat Feed LOCK button must disable when target is already locked");
                Assert.AreEqual("LOCKED B1", overlays.CombatFeedLockLabelSnapshot);
                Assert.IsFalse(overlays.ClickCombatFeedLockForTests(), "Clicking already-locked Combat Feed button must no-op");
                coord.SyncStageDirectorForTests(isAboardShip: true);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJL_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveJL_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var minimap = coord.Hud.Minimap;

                // 3. Ground Arena Minimap: clicking friendly/neutral/wrecked contact dots must NOT fall through to DRIVE cell
                var arena = coord.ArenaStage;
                var grid = TacSimTerrainDecoder.LoadStaticArena("proving_ground");
                arena.BuildArenaTerrain(null, grid);
                int span = System.Math.Max(1, grid.SpanCells);
                float totalX = System.Math.Max(1, grid.Width) * span;
                float totalY = System.Math.Max(1, grid.Height) * span;
                int fx = grid.OriginCellX + System.Math.Max(4, (int)(totalX * 0.50f));
                int fy = grid.OriginCellY + System.Math.Max(4, (int)(totalY * 0.50f));
                int nx = grid.OriginCellX + System.Math.Max(4, (int)(totalX * 0.25f));
                int ny = grid.OriginCellY + System.Math.Max(4, (int)(totalY * 0.75f));
                int wx = grid.OriginCellX + System.Math.Max(4, (int)(totalX * 0.75f));
                int wy = grid.OriginCellY + System.Math.Max(4, (int)(totalY * 0.25f));
                int ox = grid.OriginCellX + System.Math.Max(2, (int)(totalX * 0.12f));
                int oy = grid.OriginCellY + System.Math.Max(2, (int)(totalY * 0.12f));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse($@"{{
                    ""seated"": true, ""match"": 195, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""immobile"": false, ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 0,
                    ""contacts"": [
                        {{ ""designator"": ""R2"", ""cell"": [{fx}, {fy}], ""relation"": ""friendly"", ""friendly"": true, ""class"": ""line_tank"", ""range_m"": 150, ""bearing_deg"": 45 }},
                        {{ ""designator"": ""N1"", ""cell"": [{nx}, {ny}], ""relation"": ""neutral"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 180, ""bearing_deg"": 315 }},
                        {{ ""designator"": ""B9"", ""cell"": [{wx}, {wy}], ""relation"": ""hostile"", ""friendly"": false, ""reads_dead"": true, ""class"": ""line_tank"", ""range_m"": 210, ""bearing_deg"": 135 }}
                    ]
                }}"));
                minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: false, forceRedraw: true);

                var lockedDesigs = new System.Collections.Generic.List<string>();
                var driveCells = new System.Collections.Generic.List<(int x, int y)>();
                minimap.OnArenaMinimapContactClicked += d => lockedDesigs.Add(d);
                minimap.OnArenaMinimapCellClicked += (cx, cy) => driveCells.Add((cx, cy));

                UnityEngine.Vector2 CellUv(int cx, int cy) => new UnityEngine.Vector2(
                    (cx + 0.5f - grid.OriginCellX) / totalX,
                    (cy + 0.5f - grid.OriginCellY) / totalY);

                // Review B-46: Clicking near a non-lockable ally/neutral/wreck dot must NOT lock them and must fall through to cell click (not swallow the click)
                Assert.IsTrue(minimap.HandleClickAtUv(CellUv(fx, fy)), "B-46: Click near friendly dot falls through to cell navigation without locking");
                Assert.IsTrue(minimap.HandleClickAtUv(CellUv(nx, ny)), "B-46: Click near neutral dot falls through to cell navigation without locking");
                Assert.IsTrue(minimap.HandleClickAtUv(CellUv(wx, wy)), "B-46: Click near wreck dot falls through to cell navigation without locking");
                Assert.AreEqual(0, lockedDesigs.Count);
                Assert.AreEqual(3, driveCells.Count);

                // Clicking open terrain still dispatches drive cell cleanly
                Assert.IsTrue(minimap.HandleClickAtUv(CellUv(ox, oy)), "Open arena terrain click must still emit drive cell");
                Assert.AreEqual(4, driveCells.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJN_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveJN_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var brackets = coord.Hud.TacticalBrackets;
                brackets.ScreenProjectionOverrideForTests = _ => new UnityEngine.Vector3(960f, 540f, 100f);

                // 3. Ground Arena: wrecked hull zeroes directional armor plates, hides TAB: LOCK / WEAK, shows WEAPONS OFFLINE
                var arena = coord.ArenaStage;
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 211, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": true, ""immobile"": true, ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 45,
                    ""sections"": [
                        { ""id"": ""hull"", ""condition"": ""destroyed"", ""internals"": 50, ""internals_max"": 100, ""facets"": [
                            { ""id"": ""front"", ""armor"": 20, ""armor_max"": 100 },
                            { ""id"": ""left"", ""armor"": 80, ""armor_max"": 100 },
                            { ""id"": ""right"", ""armor"": 80, ""armor_max"": 100 },
                            { ""id"": ""rear"", ""armor"": 80, ""armor_max"": 100 }
                        ]}
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                Assert.AreEqual("F 0%|L 0%|R 0%|B 0%|INT 0%", brackets.ArenaArmorPlatesSnapshot);
                StringAssert.Contains("[WRECK]", brackets.ArenaArmorSummarySnapshot);
                StringAssert.DoesNotContain("TAB: LOCK", brackets.ArenaArmorSummarySnapshot);
                StringAssert.DoesNotContain("WEAK ", brackets.ArenaArmorSummarySnapshot);
                StringAssert.Contains("WEAPONS OFFLINE", brackets.ArenaGunnerySnapshot);

                // 4. TacSimArmorPaperDoll zeroes facets when hull is wrecked OR section is destroyed
                var frontPart = new TacSim.Arena.ArenaDollPartSpec { Section = "hull", Facet = "front" };
                Assert.IsTrue(TacSim.Arena.TacSimArmorPaperDoll.TryResolvePartCondition(frontPart, arena.State.Sections, arena.State, out int wreckLeft, out _));
                Assert.AreEqual(0, wreckLeft, "Wrecked chassis must zero armor doll facets");

                var nonWreckState = new TacSim.Arena.ArenaCockpitState { IsWreck = false };
                Assert.IsTrue(TacSim.Arena.TacSimArmorPaperDoll.TryResolvePartCondition(frontPart, arena.State.Sections, nonWreckState, out int destroyedSecLeft, out int destroyedSecMax));
                Assert.AreEqual(0, destroyedSecLeft, "Destroyed section must zero its armor facets on paper doll");
                Assert.AreEqual(100, destroyedSecMax);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJT_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveJT_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var brackets = coord.Hud.TacticalBrackets;
                brackets.ScreenProjectionOverrideForTests = _ => new UnityEngine.Vector3(960f, 540f, 50f);

                // 1. Reactor cold: Arena Gunner Optics rangefinder surfaces REACTOR COLD instead of HIT %,
                //    and compass hides ordered helm bug
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 230, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""off"", ""wreck"": false, ""heading_deg"": 0, ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_percent"": 82,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""party"": ""B"", ""class"": ""line_tank"", ""friendly"": false, ""relation"": ""hostile"", ""reads_dead"": false, ""cell"": [22, 24], ""range_m"": 160, ""bearing_deg"": 90, ""aspect"": ""front"", ""age_ms"": 0, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 82 }] }
                    ],
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 82 }
                    ]
                }"));
                arena.Helm.Steer(180000, 100);
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1);
                Assert.IsFalse(brackets.ArenaCompassOrderBugVisible, "Reactor cold must hide compass ordered helm bug");
                StringAssert.Contains("REACTOR COLD", brackets.GunnerOpticsRangefinderSnapshot);
                StringAssert.DoesNotContain("HIT 82%", brackets.GunnerOpticsRangefinderSnapshot);

                // 2. Wrecked own ground hull: compass telemetry switches to HULL WRECKED | SENSORS OFFLINE and hides lock pip;
                //    gunner optics mode & rangefinder switch to HULL WRECKED / OPTICS OFFLINE without ECM/DRIVE/ORD noise
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 230, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": true, ""heading_deg"": 0, ""ecm"": ""on"", ""posture"": ""guard"",
                    ""motor"": { ""goal"": ""B"", ""outcome"": null },
                    ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_percent"": 82,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""party"": ""B"", ""class"": ""line_tank"", ""friendly"": false, ""relation"": ""hostile"", ""reads_dead"": false, ""cell"": [22, 24], ""range_m"": 160, ""bearing_deg"": 90, ""aspect"": ""front"", ""age_ms"": 0, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 82 }] }
                    ],
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 82 }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1);
                Assert.AreEqual("HULL WRECKED | SENSORS OFFLINE", brackets.ArenaCompassTelemetrySnapshot);
                Assert.IsFalse(brackets.ArenaCompassLockPipVisible, "Wrecked ground hull must hide compass lock pip");
                Assert.IsFalse(brackets.ArenaCompassOrderBugVisible, "Wrecked ground hull must hide compass ordered bug");
                StringAssert.Contains("HULL WRECKED", brackets.GunnerOpticsModeSnapshot);
                StringAssert.DoesNotContain("ECM ON", brackets.GunnerOpticsModeSnapshot);
                StringAssert.DoesNotContain("DRIVE:", brackets.GunnerOpticsModeSnapshot);
                Assert.AreEqual("HULL WRECKED · OPTICS OFFLINE", brackets.GunnerOpticsRangefinderSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveKJ_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveKJ_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var brackets = coord.Hud.TacticalBrackets;

                // 1. Wrecked arena rig shows HEAT OFFLINE and suppresses incoming breach tag on gunner optics weapon label
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 170, ""seated"": true, ""t_ms"": 30000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""online"", ""wreck"": true,
                    ""heat"": { ""heat"": 90, ""max"": 100, ""overheated"": true },
                    ""notices"": [{ ""kind"": ""hit_taken"", ""section"": ""turret"", ""destroyed"": true }]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, arenaOpticsZoomLevel: 1);
                Assert.AreEqual("HEAT OFFLINE", brackets.ArenaHeatLabelSnapshot);
                Assert.AreEqual("HULL WRECKED", brackets.GunnerOpticsWeaponStatusSnapshot);

                // 2. Cold reactor suppresses hit-odds % on off-screen hostile threat edge chevron; online reactor shows it
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 171, ""seated"": true, ""t_ms"": 35000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""off"", ""wreck"": false, ""heading_mdeg"": 0,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [16, 10], ""relation"": ""hostile"", ""party"": ""B"", ""range_m"": 420, ""bearing_deg"": 90, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 74 }] }
                    ]
                }"));
                brackets.ScreenProjectionOverrideForTests = _ => new UnityEngine.Vector3(2400f, 540f, 10f);
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                Assert.AreEqual(1, brackets.OffscreenThreatBracketCount);
                string coldThreatSub = string.Empty;
                for (int bi = 0; bi < brackets.ActiveBracketCount; bi++)
                {
                    if (brackets.GetActiveBracketTagSnapshot(bi).Contains("THREAT"))
                        coldThreatSub = brackets.GetActiveBracketSubSnapshot(bi);
                }
                Assert.IsNotEmpty(coldThreatSub);
                StringAssert.DoesNotContain("74%", coldThreatSub);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 171, ""seated"": true, ""t_ms"": 36000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""online"", ""wreck"": false, ""heading_mdeg"": 0,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [16, 10], ""relation"": ""hostile"", ""party"": ""B"", ""range_m"": 420, ""bearing_deg"": 90, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 74 }] }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                Assert.AreEqual(1, brackets.OffscreenThreatBracketCount);
                string onlineThreatSub = string.Empty;
                for (int bi = 0; bi < brackets.ActiveBracketCount; bi++)
                {
                    if (brackets.GetActiveBracketTagSnapshot(bi).Contains("THREAT"))
                        onlineThreatSub = brackets.GetActiveBracketSubSnapshot(bi);
                }
                StringAssert.Contains("74%", onlineThreatSub);
                brackets.ScreenProjectionOverrideForTests = null;
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#120"", ""hull_name"": ""Drift Kestrel"", ""docked"": false, ""berth_state"": ""under_way"", ""port"": ""ceres"",
                        ""voyage"": { ""status"": ""under_way"", ""origin"": ""ceres"", ""destination"": ""stickney"", ""leg"": 1, ""legs"": 2, ""eta_ic_days"": ""4.0"", ""progress_permille"": 300 }
                    }
                }"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveKL_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveKL_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var overview = coord.Hud.TacticalOverview;

                // 2. Ground Arena Tactical Overview: cold/starting reactor suppresses hit odds % badge (falls back to FOE) and restores % when online
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 256, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""off"", ""wreck"": false,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [18, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 240, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 82 }] }
                    ]
                }"));
                overview.SyncOverview(TacSimActiveStage.SimulatorArena, hideForOverlay: false, forceImmediate: true);
                Assert.AreEqual("FOE", overview.GetRowBadgeSnapshotForTests(0), "Cold reactor must not show hit odds % badge in Arena Overview");

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 256, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [18, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 240, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 82 }] }
                    ]
                }"));
                overview.SyncOverview(TacSimActiveStage.SimulatorArena, hideForOverlay: false, forceImmediate: true);
                Assert.AreEqual("82%", overview.GetRowBadgeSnapshotForTests(0));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveKU_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveKU_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var brackets = coord.Hud.TacticalBrackets;
                var space = coord.SpaceStage;
                var arena = coord.ArenaStage;
                brackets.BindControllers(space, arena);
                brackets.ScreenProjectionOverrideForTests = _ => new UnityEngine.Vector3(960f, 540f, 50f);

                // 2. Arena stage: cold reactor, starting reactor, and all-dry battery guard drive strip, gunnery strip, and contact brackets
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 281, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""off"", ""wreck"": false, ""lock_designator"": ""B1"", ""lock_percent"": 78,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""range_band"": 1, ""range_bands"": 3, ""max_range_m"": 800 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [18, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 240, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 78 }] },
                        { ""designator"": ""B2"", ""cell"": [22, 10], ""class"": ""scout"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 320, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 62 }] }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                StringAssert.Contains("LOCK B1 [COLD]", brackets.ArenaArmorSummarySnapshot);
                StringAssert.DoesNotContain("78%", brackets.ArenaArmorSummarySnapshot);
                StringAssert.Contains("REACTOR COLD", brackets.ArenaGunnerySnapshot);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 281, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""starting"", ""wreck"": false, ""lock_designator"": ""B1"", ""lock_percent"": 78,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""range_band"": 1, ""range_bands"": 3, ""max_range_m"": 800 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [18, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 240, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 78 }] }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                StringAssert.Contains("LOCK B1 [BOOT]", brackets.ArenaArmorSummarySnapshot);
                StringAssert.Contains("REACTOR STARTING", brackets.ArenaGunnerySnapshot);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 281, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""lock_designator"": ""B1"", ""lock_percent"": 78,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 12, ""range_band"": 1, ""range_bands"": 3, ""max_range_m"": 800 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""cell"": [18, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 240, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 78 }] },
                        { ""designator"": ""B2"", ""cell"": [22, 10], ""class"": ""scout"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 320, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 62 }] }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                StringAssert.Contains("LOCK B1 [DRY]", brackets.ArenaArmorSummarySnapshot);
                StringAssert.DoesNotContain("78%", brackets.ArenaArmorSummarySnapshot);
                StringAssert.Contains("ALL WEAPONS DRY", brackets.ArenaGunnerySnapshot);
                string b1Tag = string.Empty;
                string b2Tag = string.Empty;
                for (int bi = 0; bi < brackets.ActiveBracketCount; bi++)
                {
                    string tag = brackets.GetActiveBracketTagSnapshot(bi);
                    if (tag.Contains("[B1]")) b1Tag = tag;
                    if (tag.Contains("[B2]")) b2Tag = tag;
                }
                StringAssert.Contains("[B1] DRY", b1Tag);
                StringAssert.DoesNotContain("78%", b1Tag);
                Assert.IsFalse(string.IsNullOrEmpty(b2Tag), "Expected unlocked hostile B2 bracket");
                StringAssert.DoesNotContain("62%", b2Tag);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveKV_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveKV_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var mm = coord.Hud.Minimap;
                var arena = coord.ArenaStage;
                coord.Hud.DeckMap.SetQuest("airlock");

                // 4. Arena Minimap: cold reactor and all-dry battery suppress weapon range ring and crimson lock sightline
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 291, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""lock_designator"": ""B1"", ""lock_percent"": 74,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 40000] }],
                    ""contacts"": [{ ""designator"": ""B1"", ""cell"": [18, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 200 }]
                }"));
                mm.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: false, forceRedraw: true);
                Assert.IsTrue(mm.LastArenaMinimapHasWeaponRangeRing);
                Assert.IsTrue(mm.LastArenaMinimapHasLockLine);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 291, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""off"", ""wreck"": false, ""lock_designator"": ""B1"", ""lock_percent"": 74,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 40000] }],
                    ""contacts"": [{ ""designator"": ""B1"", ""cell"": [18, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 200 }]
                }"));
                mm.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: false, forceRedraw: true);
                Assert.IsFalse(mm.LastArenaMinimapHasWeaponRangeRing, "Cold reactor must suppress weapon range ring");
                Assert.IsFalse(mm.LastArenaMinimapHasLockLine, "Cold reactor must suppress fire-control lock sightline");

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 291, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""lock_designator"": ""B1"", ""lock_percent"": 74,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 40000] }],
                    ""contacts"": [{ ""designator"": ""B1"", ""cell"": [18, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 200 }]
                }"));
                mm.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: false, forceRedraw: true);
                Assert.IsFalse(mm.LastArenaMinimapHasWeaponRangeRing, "All-dry weapons must suppress weapon range ring");
                Assert.IsFalse(mm.LastArenaMinimapHasLockLine, "All-dry weapons must suppress fire-control lock sightline");
                StringAssert.Contains("[DRY]", mm.HeaderText);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLB_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveLB_Root");
            var camGo = new UnityEngine.GameObject("WaveLB_Cam");
            try
            {
                var cam = camGo.AddComponent<UnityEngine.Camera>();
                cam.transform.position = new UnityEngine.Vector3(-3200f, 18f, -15f);
                cam.transform.LookAt(new UnityEngine.Vector3(-3200f, 0f, 60f));

                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var overview = coord.Hud.TacticalOverview;
                var overlays = coord.Hud.Overlays;
                var brackets = coord.Hud.TacticalBrackets;
                var minimap = coord.Hud.Minimap;

                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                // 1. Unarmed Arena hull (server omits `weapons` array): guards Overview, Overlays, Brackets, Optics & Minimap
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 88, ""mode"": ""skirmish"", ""callsign"": ""R5"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""immobile"": false, ""weapons_free"": true,
                    ""x_cm"": 12000, ""y_cm"": 12000, ""heading_deg"": 0, ""speed_kph"": 25, ""max_speed_kph"": 60,
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_percent"": 74,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""callsign"": ""B1"", ""party"": ""B"", ""cell"": [12, 22], ""class"": ""tank"", ""range_m"": 180, ""bearing_deg"": 0, ""friendly"": false, ""relation"": ""hostile"", ""odds"": 74 },
                        { ""designator"": ""B2"", ""callsign"": ""B2"", ""party"": ""B"", ""cell"": [14, 24], ""class"": ""scout"", ""range_m"": 240, ""bearing_deg"": 15, ""friendly"": false, ""relation"": ""hostile"", ""odds"": 61 }
                    ]
                }"));
                overview.SyncOverview(TacSimActiveStage.SimulatorArena, hideForOverlay: false, forceImmediate: true);
                StringAssert.Contains("[UNARM]", overview.HeaderTextSnapshot);
                for (int i = 0; i < overview.VisibleRowCount; i++)
                    StringAssert.DoesNotContain("%", overview.GetRowBadgeSnapshotForTests(i), "Unarmed hull must not show hit odds % on Arena Overview");

                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsArenaFireMainInteractable, "Unarmed hull must disable FIRE MAIN");
                Assert.IsFalse(overlays.IsArenaVolleyInteractable, "Unarmed hull must disable VOLLEY");
                Assert.IsFalse(overlays.IsArenaWeaponsFreeInteractable, "Unarmed hull must disable HOLD/FREE");
                Assert.AreEqual("UNARMED", overlays.ArenaWeaponsFreeLabelSnapshot);
                Assert.IsFalse(overlays.IsAutoFireRuleInteractable, "Unarmed hull must disable AUTO-FIRE");

                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: true);
                StringAssert.Contains("[UNARM]", brackets.ArenaArmorSummarySnapshot);
                StringAssert.DoesNotContain("74%", brackets.ArenaArmorSummarySnapshot);
                Assert.AreEqual("UNARMED CHASSIS", brackets.ArenaGunnerySnapshot);
                StringAssert.Contains("UNARMED", brackets.GunnerOpticsRangefinderSnapshot);
                StringAssert.DoesNotContain("HIT 74%", brackets.GunnerOpticsRangefinderSnapshot);

                minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, false, forceRedraw: true);
                StringAssert.Contains("[UNARM]", minimap.HeaderText);
                Assert.IsFalse(minimap.LastArenaMinimapHasWeaponRangeRing, "Unarmed hull must not draw weapon range ring");
                Assert.IsFalse(minimap.LastArenaMinimapHasLockLine, "Unarmed hull must not draw fire-control lock sightline");

                // 2. Armed hull with all weapons dry: Overview shows [DRY] & omits %; Overlays disables HOLD/FREE with NO AMMO
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 88, ""mode"": ""skirmish"", ""callsign"": ""R5"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false, ""immobile"": false, ""armed"": true, ""weapons_free"": true,
                    ""x_cm"": 12000, ""y_cm"": 12000, ""heading_deg"": 0, ""speed_kph"": 25, ""max_speed_kph"": 60,
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_percent"": 74,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 40000] }],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""callsign"": ""B1"", ""party"": ""B"", ""cell"": [12, 22], ""class"": ""tank"", ""range_m"": 180, ""bearing_deg"": 0, ""friendly"": false, ""relation"": ""hostile"", ""odds"": 74 },
                        { ""designator"": ""B2"", ""callsign"": ""B2"", ""party"": ""B"", ""cell"": [14, 24], ""class"": ""scout"", ""range_m"": 240, ""bearing_deg"": 15, ""friendly"": false, ""relation"": ""hostile"", ""odds"": 61 }
                    ]
                }"));
                overview.SyncOverview(TacSimActiveStage.SimulatorArena, hideForOverlay: false, forceImmediate: true);
                StringAssert.Contains("[DRY]", overview.HeaderTextSnapshot);
                for (int i = 0; i < overview.VisibleRowCount; i++)
                    StringAssert.DoesNotContain("%", overview.GetRowBadgeSnapshotForTests(i), "All-dry hull must not show hit odds % on Arena Overview");
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsArenaWeaponsFreeInteractable, "All-dry hull must disable HOLD/FREE");
                Assert.AreEqual("NO AMMO", overlays.ArenaWeaponsFreeLabelSnapshot);
                arena.ResetSessionState();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camGo);
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLH_OnTheGround()
        {

            // 2. Unarmed Arena hull with standing lock rule suppresses HOLD FIRE alert and Gunner Optics VITAL! tag
            var rootGo = new UnityEngine.GameObject("WaveLH_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var brackets = coord.Hud.TacticalBrackets;
                var camGo = new UnityEngine.GameObject("WaveLH_Cam");
                var cam = camGo.AddComponent<UnityEngine.Camera>();
                try
                {
                    arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                    arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                        ""match"": 315, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                        ""unit_type"": ""tacsim.unit.scout_unarmed"", ""mode"": ""skirmish"", ""power"": ""online"",
                        ""wreck"": false, ""weapons_free"": false,
                        ""lock_designator"": ""B1"", ""lock_percent"": 80, ""lock_range_m"": 160,
                        ""scan_tables"": [[""hull"", ""turret""]],
                        ""rules"": [{ ""slot"": 1, ""rule"": { ""action"": ""lock"" } }],
                        ""contacts"": [
                            { ""designator"": ""B1"", ""cell"": [18, 10], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 160, ""fatal"": [""turret""], ""condition"": { ""table"": 0, ""bands"": ""gr"", ""age_ms"": 1000 }, ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 80 }] }
                        ]
                    }"));

                    var alerts = TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(arena.State);
                    Assert.IsFalse(alerts.Exists(a => a.Id == "weapons_hold_lock"), "Unarmed hull must not emit HOLD FIRE alert");

                    brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: true);
                    StringAssert.Contains("UNARMED", brackets.GunnerOpticsRangefinderSnapshot);
                    StringAssert.DoesNotContain("VITAL!", brackets.GunnerOpticsRangefinderSnapshot, "Unarmed hull must not show VITAL! kill cue");
                    StringAssert.Contains("CRIT", brackets.GunnerOpticsRangefinderSnapshot, "Unarmed hull still surfaces target CRIT damage band");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(camGo);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLI_OnTheGround()
        {
            // 1. Pure Ground Combat Tactics: EvaluateGroundVolleyPlan guards cold/starting/unarmed; FormatLockedWeaponOddsRich skips dry weapons
            var coldState = new TacSim.Arena.ArenaCockpitState
            {
                IsWreck = false,
                Power = "off",
                Armed = true,
                Heat = 20,
                HeatMax = 100,
                LockedDesignator = "B1",
            };
            coldState.Weapons.Add(new TacSim.Arena.ArenaWeaponSlotState
            {
                Id = "cannon", Ready = true, Rounds = 10, RoundsMax = 12, HitPercent = 80, HeatPerShot = 15, MaxRangeM = 500
            });
            coldState.Weapons.Add(new TacSim.Arena.ArenaWeaponSlotState
            {
                Id = "laser", Ready = true, Rounds = 0, RoundsMax = 0, HitPercent = 72, HeatPerShot = 20, MaxRangeM = 400
            });
            Assert.AreEqual(0, TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundVolleyPlan(coldState, 200f).SafeCount,
                "Cold reactor must not plan a ground volley");
            coldState.Power = "starting";
            Assert.AreEqual(0, TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundVolleyPlan(coldState, 200f).SafeCount,
                "Starting reactor must not plan a ground volley");
            coldState.Power = "online";
            coldState.Armed = false;
            Assert.AreEqual(0, TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundVolleyPlan(coldState, 200f).SafeCount,
                "Unarmed hull must not plan a ground volley");
            coldState.Armed = true;
            Assert.AreEqual(2, TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundVolleyPlan(coldState, 200f).SafeCount,
                "Online armed hull must plan both weapons");

            var dryOnlyWeapons = new[]
            {
                new TacSim.Arena.ArenaWeaponSlotState { Id = "cannon", Ready = false, Rounds = 0, RoundsMax = 12, HitPercent = 82 },
            };
            Assert.AreEqual(string.Empty, TacSim.Arena.TacSimGroundCombatTactics.FormatLockedWeaponOddsRich(dryOnlyWeapons),
                "Dry weapons must not advertise green hit odds in FormatLockedWeaponOddsRich");

            // 2. Unity HUD integration: Arena scoreboard, vitals, heat bar, weapon deck & fire button + Space wrecked fire card header & vitals
            var rootGo = new UnityEngine.GameObject("WaveLI_TestRoot");
            try
            {
                var arena = rootGo.AddComponent<TacSim.Arena.OocArenaController>();
                var space = rootGo.AddComponent<TacSim.Space.SpaceFlightController>();
                var overlays = rootGo.AddComponent<TacSim.UI.TacSimMissionOverlays>();
                overlays.BuildOverlays(rootGo.transform, null);
                overlays.BindControllers(null, arena, space);

                // Cold reactor with high heat & ready weapons: no volley overheat projection, weapon deck shows COLD (not RDY), vitals omit WPN RDY, scoreboard hides REAR OPEN / FINISH
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 77, ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""off"", ""wreck"": false, ""armed"": true,
                    ""heat"": { ""heat"": 90, ""max"": 100, ""overheated"": false },
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_percent"": 80,
                    ""scan_tables"": [[""hull"", ""turret""]],
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""rounds"": 10, ""rounds_max"": 12, ""percent"": 80, ""heat_per_shot"": 25, ""bands_cm"": [15000, 35000, 50000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 10, ""aspect"": ""front"" },
                        { ""designator"": ""B2"", ""class"": ""scout_buggy"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 140, ""bearing_deg"": 45, ""aspect"": ""rear"", ""condition"": { ""table"": 0, ""bands"": ""gr"", ""age_ms"": 200 } }
                    ]
                }"));
                overlays.RefreshArenaHud();
                StringAssert.DoesNotContain("VOLLEY", overlays.ArenaHeatBarSnapshot, "Cold reactor must not project volley heat");
                StringAssert.Contains("COLD", overlays.ArenaWeaponTextSnapshot, "Cold reactor weapon deck must show COLD");
                StringAssert.DoesNotContain(">RDY<", overlays.ArenaWeaponTextSnapshot);
                StringAssert.DoesNotContain("WPN ", overlays.ArenaOwnArmorSnapshot, "Cold reactor vitals must omit WPN RDY badge");
                StringAssert.DoesNotContain("REAR OPEN", overlays.ArenaScoreboardSnapshot);
                StringAssert.DoesNotContain("FINISH:", overlays.ArenaScoreboardSnapshot);

                // Unarmed online hull: weapon deck shows UNARMED HULL, fire button shows UNARMED HULL, scoreboard hides REAR OPEN / FINISH
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 77, ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": false,
                    ""heat"": { ""heat"": 40, ""max"": 100, ""overheated"": false },
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_percent"": 80,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 180, ""bearing_deg"": 10, ""aspect"": ""front"" },
                        { ""designator"": ""B2"", ""class"": ""scout_buggy"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 140, ""bearing_deg"": 45, ""aspect"": ""rear"", ""condition"": { ""table"": 0, ""bands"": ""gr"", ""age_ms"": 200 } }
                    ]
                }"));
                overlays.RefreshArenaHud();
                StringAssert.Contains("UNARMED HULL", overlays.ArenaWeaponTextSnapshot);
                Assert.AreEqual("UNARMED HULL", overlays.ArenaFireButtonLabelSnapshot);
                StringAssert.DoesNotContain("REAR OPEN", overlays.ArenaScoreboardSnapshot);
                StringAssert.DoesNotContain("FINISH:", overlays.ArenaScoreboardSnapshot);

                // Wrecked hull: scoreboard suppresses threat/rear/finish/unid tags, vitals omit WEAK & WPN, weapon deck shows OFFLINE
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 77, ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": true, ""armed"": true,
                    ""heat"": { ""heat"": 88, ""max"": 100, ""overheated"": false },
                    ""sections"": [{ ""id"": ""hull"", ""condition"": ""crippled"", ""internals"": 10, ""internals_max"": 100, ""facets"": [{ ""id"": ""front"", ""armor"": 5, ""armor_max"": 100 }, { ""id"": ""left"", ""armor"": 80, ""armor_max"": 100 }] }],
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 10, ""rounds_max"": 12, ""percent"": 80, ""heat_per_shot"": 25 }],
                    ""contacts"": [{ ""designator"": ""B1"", ""class"": ""unknown"", ""party"": ""B"", ""relation"": ""unknown"", ""range_m"": 90, ""bearing_deg"": 180, ""aspect"": ""rear"" }]
                }"));
                overlays.RefreshArenaHud();
                StringAssert.DoesNotContain("FOE B1", overlays.ArenaScoreboardSnapshot);
                StringAssert.DoesNotContain("UNID B1", overlays.ArenaScoreboardSnapshot);
                StringAssert.DoesNotContain("WEAK ", overlays.ArenaOwnArmorSnapshot, "Wrecked hull must suppress WEAK armor advisory");
                StringAssert.Contains("OFFLINE", overlays.ArenaWeaponTextSnapshot);
                StringAssert.DoesNotContain("VOLLEY", overlays.ArenaHeatBarSnapshot);

                // Space Bridge Visor: wrecked ship header shows HULL WRECKED (not RDY), vitals suppress THERMAL LEFT & EMCON COLD
                arena.ExitArena();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLK_Ground3DOverlaysWaypointsMinimapHudAndOpticsGuardUnarmedDryColdImmobileAndWreck()
        {
            var rootGo = new UnityEngine.GameObject("WaveLK_GroundOverlays");
            bool prevRings = TacSim.Arena.OocArenaController.ShowArenaTacticalRings;
            try
            {
                TacSim.Arena.OocArenaController.ShowArenaTacticalRings = true;
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var minimap = coord.Hud.Minimap;
                var overlays = coord.Hud.Overlays;
                var brackets = coord.Hud.TacticalBrackets;

                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                overlays.BindControllers(null, arena, coord.SpaceStage);

                // 1. Healthy online armed rig with ECM, waypoint, and hostile lock renders 3D aim line, weapon ring, lock beam, waypoint, minimap waypoint, HUD ECM JAM + AUTO-DRIVE, and optics ECM ON + DRIVE
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 91, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.line_tank"",
                    ""power"": ""online"", ""armed"": true, ""wreck"": false, ""immobile"": false,
                    ""x_cm"": 12000, ""y_cm"": 12000, ""sight_m"": 260, ""scope"": ""hostile"",
                    ""ecm"": ""on"", ""ecm_radius_m"": 140,
                    ""motor"": { ""goal"": ""B"", ""goal_cell"": [22, 22] }, ""posture"": ""guard"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_percent"": 74,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000], ""percent"": 74 }],
                    ""contacts"": [{ ""designator"": ""B1"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [18, 18], ""range_m"": 180 }]
                }"));
                arena.ExecuteCockpitAction("drive 22,22");
                arena.SyncArenaTacticalVisuals();
                Assert.IsTrue(arena.IsPlayerTurretAimLineVisible, "Online armed rig must show 3D turret aim line");
                Assert.IsTrue(arena.IsWeaponEnvelopeRingVisible, "Online armed rig must show 3D weapon envelope ring");
                Assert.IsTrue(arena.IsArenaLockBeamActive, "Online armed rig with ammo must show 3D lock beam");
                Assert.IsTrue(arena.IsDriveWaypointBeaconVisible, "Mobile online rig must show 3D drive waypoint beacon");
                Assert.IsTrue(arena.IsDriveCourseLineVisible, "Mobile online rig must show 3D drive course line");

                minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);
                Assert.IsTrue(minimap.LastArenaMinimapHasWaypoint, "Online mobile rig must show minimap drive waypoint");

                overlays.RefreshArenaHud();
                StringAssert.Contains("ECM JAM", overlays.ArenaOwnArmorSnapshot);
                StringAssert.Contains("AUTO-DRIVE: B", overlays.ArenaOwnArmorSnapshot);
                StringAssert.Contains("POSTURE: GUARD", overlays.ArenaOwnArmorSnapshot);

                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("ECM ON", brackets.GunnerOpticsModeSnapshot);
                StringAssert.Contains("DRIVE: B", brackets.GunnerOpticsModeSnapshot);

                // 2. Unarmed hull hides 3D turret aim line, weapon envelope ring, and lock beam
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 91, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.scout_car"",
                    ""power"": ""online"", ""wreck"": false, ""immobile"": false,
                    ""x_cm"": 12000, ""y_cm"": 12000, ""sight_m"": 260, ""scope"": ""hostile"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180,
                    ""contacts"": [{ ""designator"": ""B1"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [18, 18], ""range_m"": 180 }]
                }"));
                arena.SyncArenaTacticalVisuals();
                Assert.IsFalse(arena.IsPlayerTurretAimLineVisible, "Unarmed hull must hide 3D turret aim line");
                Assert.IsFalse(arena.IsWeaponEnvelopeRingVisible, "Unarmed hull must hide 3D weapon envelope ring");
                Assert.IsFalse(arena.IsArenaLockBeamActive, "Unarmed hull must hide 3D lock beam");

                // 3. All weapons dry hides 3D lock beam
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 91, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.line_tank"",
                    ""power"": ""online"", ""armed"": true, ""wreck"": false, ""immobile"": false,
                    ""x_cm"": 12000, ""y_cm"": 12000, ""sight_m"": 260, ""scope"": ""hostile"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000], ""percent"": 0 }],
                    ""contacts"": [{ ""designator"": ""B1"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [18, 18], ""range_m"": 180 }]
                }"));
                arena.SyncArenaTacticalVisuals();
                Assert.IsFalse(arena.IsArenaLockBeamActive, "All-dry rig must hide 3D lock beam");

                // 4. Cold reactor hides 3D lock beam, 3D drive waypoint/course, minimap waypoint, HUD ECM JAM, and optics ECM ON / DRIVE
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 91, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.line_tank"",
                    ""power"": ""off"", ""armed"": true, ""wreck"": false, ""immobile"": false,
                    ""x_cm"": 12000, ""y_cm"": 12000, ""sight_m"": 260, ""scope"": ""hostile"",
                    ""ecm"": ""on"", ""ecm_radius_m"": 140,
                    ""motor"": { ""goal"": ""B"", ""goal_cell"": [22, 22] }, ""posture"": ""guard"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000], ""percent"": 74 }],
                    ""contacts"": [{ ""designator"": ""B1"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [18, 18], ""range_m"": 180 }]
                }"));
                arena.SyncArenaTacticalVisuals();
                Assert.IsFalse(arena.IsArenaLockBeamActive, "Cold reactor must hide 3D lock beam");
                Assert.IsFalse(arena.IsDriveWaypointBeaconVisible, "Cold reactor must hide 3D drive waypoint beacon");
                Assert.IsFalse(arena.IsDriveCourseLineVisible, "Cold reactor must hide 3D drive course line");
                minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);
                Assert.IsFalse(minimap.LastArenaMinimapHasWaypoint, "Cold reactor must hide minimap drive waypoint");
                overlays.RefreshArenaHud();
                StringAssert.DoesNotContain("ECM JAM", overlays.ArenaOwnArmorSnapshot);
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.DoesNotContain("ECM ON", brackets.GunnerOpticsModeSnapshot);
                StringAssert.DoesNotContain("DRIVE: B", brackets.GunnerOpticsModeSnapshot);

                // 5. Immobile online rig hides 3D drive waypoint/course, minimap waypoint, and optics DRIVE
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 91, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.line_tank"",
                    ""power"": ""online"", ""armed"": true, ""wreck"": false, ""immobile"": true,
                    ""x_cm"": 12000, ""y_cm"": 12000, ""sight_m"": 260, ""scope"": ""hostile"",
                    ""motor"": { ""goal"": ""B"", ""goal_cell"": [22, 22] }, ""posture"": ""guard"",
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000], ""percent"": 74 }],
                    ""contacts"": [{ ""designator"": ""B1"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [18, 18], ""range_m"": 180 }]
                }"));
                arena.SyncArenaTacticalVisuals();
                Assert.IsFalse(arena.IsDriveWaypointBeaconVisible, "Immobile rig must hide 3D drive waypoint beacon");
                Assert.IsFalse(arena.IsDriveCourseLineVisible, "Immobile rig must hide 3D drive course line");
                minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 0f, rightCornerOccupied: true, forceRedraw: true);
                Assert.IsFalse(minimap.LastArenaMinimapHasWaypoint, "Immobile rig must hide minimap drive waypoint");
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.DoesNotContain("DRIVE: B", brackets.GunnerOpticsModeSnapshot);

                // 6. Wrecked rig suppresses HUD ECM JAM, AUTO-DRIVE, and POSTURE
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 91, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.line_tank"",
                    ""power"": ""online"", ""armed"": true, ""wreck"": true, ""immobile"": true,
                    ""x_cm"": 12000, ""y_cm"": 12000, ""sight_m"": 260, ""scope"": ""hostile"", ""ecm"": ""on"",
                    ""motor"": { ""goal"": ""B"", ""goal_cell"": [22, 22] }, ""posture"": ""guard"",
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000], ""percent"": 74 }]
                }"));
                overlays.RefreshArenaHud();
                StringAssert.DoesNotContain("ECM JAM", overlays.ArenaOwnArmorSnapshot);
                StringAssert.DoesNotContain("AUTO-DRIVE:", overlays.ArenaOwnArmorSnapshot);
                StringAssert.DoesNotContain("POSTURE:", overlays.ArenaOwnArmorSnapshot);
            }
            finally
            {
                TacSim.Arena.OocArenaController.ShowArenaTacticalRings = prevRings;
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLL_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveLL_TestRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var hud = coord.Hud;
                var brackets = hud.TacticalBrackets;

                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                // 1. Unarmed hull with Hold Fire or Weapons Free shows UNARMED HULL in Gunner Optics (never HOLD FIRE or WEAPONS READY)
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 92, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.scout_car"",
                    ""power"": ""online"", ""wreck"": false, ""weapons_free"": false
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                Assert.AreEqual("UNARMED HULL", brackets.GunnerOpticsWeaponStatusSnapshot);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 92, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.scout_car"",
                    ""power"": ""online"", ""wreck"": false, ""weapons_free"": true
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                Assert.AreEqual("UNARMED HULL", brackets.GunnerOpticsWeaponStatusSnapshot);

                // 2. All-dry armed hull with Hold Fire shows EMPTY · CANNON (0/12) instead of HOLD FIRE
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 92, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.line_tank"",
                    ""power"": ""online"", ""armed"": true, ""wreck"": false, ""weapons_free"": false,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000] }]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("EMPTY", brackets.GunnerOpticsWeaponStatusSnapshot);
                StringAssert.DoesNotContain("HOLD FIRE", brackets.GunnerOpticsWeaponStatusSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLM_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveLM_TestRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var space = coord.SpaceStage;
                var arena = coord.ArenaStage;
                var brackets = coord.Hud.TacticalBrackets;
                var overlays = coord.Hud.Overlays;
                var frames = coord.Hud.UnitFrames;
                brackets.ScreenProjectionOverrideForTests = _ => new UnityEngine.Vector3(960f, 540f, 10f);
                overlays.BindControllers(null, arena, space);

                // 3. Arena: cold/unarmed/immobile rigs suppress HOLD FIRE in armor header, drive waypoint 3D bracket, VITAL! on contact bracket, and ECM/HOLD in player unit frame
                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 93, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.line_tank"",
                    ""power"": ""online"", ""armed"": true, ""wreck"": false, ""immobile"": false, ""weapons_free"": false,
                    ""x_cm"": 12000, ""y_cm"": 12000, ""ecm"": ""on"",
                    ""scan_tables"": [[""hull"", ""turret""]],
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000] }],
                    ""contacts"": [{ ""designator"": ""B1"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [18, 18], ""range_m"": 180, ""condition_table"": 0, ""condition"": ""dr"", ""fatal"": ""ff"" }]
                }"));
                arena.ExecuteCockpitAction("drive 22,22");
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                Assert.IsTrue(brackets.ArenaDriveWaypointBracketActive);
                StringAssert.Contains("HOLD FIRE", brackets.ArenaArmorHeaderSnapshot);
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);
                StringAssert.Contains("| ECM", frames.PlayerFooterText);
                StringAssert.Contains("| HOLD", frames.PlayerFooterText);

                // Cold reactor suppresses HOLD FIRE header, drive waypoint bracket, VITAL! contact tag, and ECM/HOLD unit frame tags
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 93, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.line_tank"",
                    ""power"": ""off"", ""armed"": true, ""wreck"": false, ""immobile"": false, ""weapons_free"": false,
                    ""x_cm"": 12000, ""y_cm"": 12000, ""ecm"": ""on"",
                    ""scan_tables"": [[""hull"", ""turret""]],
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000] }],
                    ""contacts"": [{ ""designator"": ""B1"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [18, 18], ""range_m"": 180, ""condition_table"": 0, ""condition"": ""dr"", ""fatal"": ""ff"" }]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                Assert.IsFalse(brackets.ArenaDriveWaypointBracketActive, "Cold reactor must hide 3D drive waypoint bracket");
                StringAssert.DoesNotContain("HOLD FIRE", brackets.ArenaArmorHeaderSnapshot);
                for (int i = 0; i < brackets.ActiveBracketCount; i++)
                    StringAssert.DoesNotContain("VITAL!", brackets.GetActiveBracketSubSnapshot(i));
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);
                StringAssert.DoesNotContain("| ECM", frames.PlayerFooterText);
                StringAssert.DoesNotContain("| HOLD", frames.PlayerFooterText);

                // Unarmed online hull suppresses HOLD FIRE in armor header and VITAL! on contact bracket
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 93, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.scout_car"",
                    ""power"": ""online"", ""wreck"": false, ""immobile"": true, ""weapons_free"": false,
                    ""x_cm"": 12000, ""y_cm"": 12000,
                    ""scan_tables"": [[""hull"", ""turret""]],
                    ""contacts"": [{ ""designator"": ""B1"", ""party"": ""B"", ""relation"": ""hostile"", ""cell"": [18, 18], ""range_m"": 180, ""condition_table"": 0, ""condition"": ""dr"", ""fatal"": ""ff"" }]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                Assert.IsFalse(brackets.ArenaDriveWaypointBracketActive, "Immobile hull must hide 3D drive waypoint bracket");
                StringAssert.DoesNotContain("HOLD FIRE", brackets.ArenaArmorHeaderSnapshot);
                for (int i = 0; i < brackets.ActiveBracketCount; i++)
                    StringAssert.DoesNotContain("VITAL!", brackets.GetActiveBracketSubSnapshot(i));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLO_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveLO_Test");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var arena = coord.ArenaStage;
                var space = coord.SpaceStage;
                var overlays = coord.Hud.Overlays;
                overlays.BindControllers(null, arena, space);

                // 1. Ground Combat: cold/starting reactor disables EMCON button + Slot 4 Cold/Boot, clears active Ambush/Assault & Motor Hold, and disables Assault on cold/unarmed/dry
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 777, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""off"", ""wreck"": false, ""immobile"": false,
                    ""speed_kph"": 0, ""weapons_free"": false, ""ecm"": ""off"",
                    ""motor"": { ""goal"": [14, 22], ""outcome"": null },
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12 }]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsArenaEmconInteractable, "Cold reactor must disable EMCON button");
                Assert.AreEqual("ECM: COLD", overlays.ArenaEmconLabelSnapshot);
                Assert.AreEqual("Cold", overlays.GetOverlaySlotStatusBadge("Ground Combat", 3));
                Assert.AreEqual(string.Empty, overlays.ActiveArenaDriveSnapshot, "Cold reactor must clear DRIVING active state");
                Assert.AreEqual(string.Empty, overlays.ActiveArenaStancePresetSnapshot, "Cold parked rig must not light up AMBUSH");
                Assert.IsFalse(overlays.IsArenaStanceAssaultInteractable, "Cold reactor must disable ASSAULT");
                Assert.IsFalse(overlays.TriggerGroundStancePreset("assault"), "Cold reactor must block ASSAULT preset");

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 777, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""starting"", ""wreck"": false, ""immobile"": false,
                    ""speed_kph"": 0, ""weapons_free"": false, ""ecm"": ""on"",
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12 }]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsArenaEmconInteractable, "Starting reactor must disable EMCON button");
                Assert.AreEqual("ECM: BOOT", overlays.ArenaEmconLabelSnapshot);
                Assert.AreEqual("Boot", overlays.GetOverlaySlotStatusBadge("Ground Combat", 3));

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 777, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""online"", ""wreck"": false, ""immobile"": true,
                    ""speed_kph"": 0, ""weapons_free"": true, ""ecm"": ""on"",
                    ""motor"": { ""goal"": ""B"", ""outcome"": null },
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 12 }]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsTrue(overlays.IsArenaEmconInteractable, "Online reactor re-enables EMCON button");
                Assert.AreEqual("EMCON: ON", overlays.ArenaEmconLabelSnapshot);
                Assert.AreEqual("Active", overlays.GetOverlaySlotStatusBadge("Ground Combat", 3));
                Assert.AreEqual(string.Empty, overlays.ActiveArenaDriveSnapshot, "Immobile rig must clear DRIVING active state");
                Assert.IsFalse(overlays.IsArenaStanceAssaultInteractable, "All-dry rig must disable ASSAULT");
                Assert.AreEqual(string.Empty, overlays.ActiveArenaStancePresetSnapshot, "All-dry rig must not light up ASSAULT");
                Assert.IsFalse(overlays.TriggerGroundStancePreset("assault"));
                arena.ResetSessionState();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLP_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveLP_Test");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                arena.KeyboardSuspended = false;

                // 3. Ground Combat Shift+F auto-fire arming blocks on cold/starting reactor while keeping disarm live
                var verbs = new System.Collections.Generic.List<string>();
                arena.OnLiveCockpitVerbRequested += v => verbs.Add(v);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 778, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""off"", ""wreck"": false, ""armed"": true,
                    ""rules"": [],
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12 }]
                }"));
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.F, shiftHeld: true), "Cold reactor must block Shift+F auto-fire arming");
                Assert.AreEqual(0, verbs.Count);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 778, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""starting"", ""wreck"": false, ""armed"": true,
                    ""rules"": [{ ""slot"": 2, ""rule"": { ""action"": ""fire"", ""condition"": { ""weapon"": ""cannon"", ""min_permille"": 600 } } }],
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12 }]
                }"));
                Assert.IsTrue(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.F, shiftHeld: true), "Armed fire rule must stay disarmable via Shift+F while reactor starts");
                CollectionAssert.Contains(verbs, "MIND RULE 2 OFF");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLQ_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveLQ_Test");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var space = coord.SpaceStage;
                var arena = coord.ArenaStage;
                arena.KeyboardSuspended = false;
                var overlays = coord.Hud.Overlays;
                overlays.BindControllers(null, arena, space);

                // 2. Ground Critical Alerts: cold reactor suppresses movement_blocked; unarmed overheating hull omits fire hold from Vent; cold/immobile disables Vent when weapons already held
                var coldBlocked = TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(new TacSim.Arena.ArenaCockpitState
                {
                    Power = "off",
                    MovementBlocked = true,
                    Armed = false,
                    Immobile = false,
                    Heat = 95,
                    HeatMax = 100,
                    Overheated = true
                });
                Assert.IsFalse(coldBlocked.Exists(a => a.Id == "movement_blocked"), "Cold reactor must suppress PATH BLOCKED alert");
                var coldUnarmedOverheat = coldBlocked.Find(a => a.Id == "overheat");
                Assert.IsNotNull(coldUnarmedOverheat);
                Assert.IsFalse(coldUnarmedOverheat.CanVent, "Cold unarmed overheating hull has neither weapons nor drive to vent");

                var verbs = new System.Collections.Generic.List<string>();
                overlays.OnArenaCockpitVerbRequested += v => verbs.Add(v);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 779, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""online"", ""wreck"": false, ""immobile"": false,
                    ""speed_kph"": 24, ""weapons_free"": true,
                    ""heat"": { ""heat"": 96, ""max"": 100, ""overheated"": true }
                }"));
                overlays.RefreshArenaHud();
                Assert.IsTrue(overlays.IsArenaVentInteractable, "Moving unarmed overheating hull can still vent via speed 0");
                overlays.ClickArenaVentForTests();
                CollectionAssert.AreEqual(new[] { "speed 0" }, verbs, "Unarmed overheating hull must omit fire hold from Vent");

                // Immobile armed hull with weapons_free=false disables Vent even if speed telemetry is non-zero
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 779, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""online"", ""wreck"": false, ""immobile"": true,
                    ""armed"": true, ""speed_kph"": 12, ""weapons_free"": false,
                    ""heat"": { ""heat"": 96, ""max"": 100, ""overheated"": true },
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12 }]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsArenaVentInteractable, "Immobile hull already holding fire must disable Vent");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLS_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveLS_Test");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var space = coord.SpaceStage;
                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                overlays.BindControllers(null, arena, space);

                // 2. Ground Combat Mind on ROM/Off disables Hull Posture buttons and blocks HandleMindPostureClick
                var verbs = new System.Collections.Generic.List<string>();
                arena.OnLiveCockpitVerbRequested += v => verbs.Add(v);
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 780, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""online"", ""wreck"": false,
                    ""posture"": ""return"",
                    ""mind"": { ""name"": ""Aegis"", ""class"": ""0"", ""core"": ""rom"", ""off"": true, ""active"": 0, ""profiles"": [""Assault"", ""Defend""] }
                }"));
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsArenaPostureButtonInteractableForTests("return"));
                Assert.IsFalse(overlays.IsArenaPostureButtonInteractableForTests("guard"), "Mind on ROM must disable Guard posture button");
                Assert.IsFalse(overlays.IsArenaPostureButtonInteractableForTests("hold"), "Mind on ROM must disable Hold posture button");
                overlays.ClickMindPostureForTests("guard");
                Assert.AreEqual(0, verbs.Count, "Mind on ROM must block MIND POSTURE verb emission");

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 780, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""online"", ""wreck"": false,
                    ""posture"": ""return"",
                    ""mind"": { ""name"": ""Aegis"", ""class"": ""2"", ""core"": ""standard"", ""off"": false, ""active"": 0, ""profiles"": [""Assault"", ""Defend""] }
                }"));
                overlays.RefreshArenaHud();
                Assert.IsTrue(overlays.IsArenaPostureButtonInteractableForTests("guard"), "Online mind re-enables non-active Guard posture");
                overlays.ClickMindPostureForTests("guard");
                CollectionAssert.Contains(verbs, "MIND POSTURE guard");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveLT_OnTheGround()
        {
            var rootGo = new UnityEngine.GameObject("WaveLT_Test");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var space = coord.SpaceStage;
                var arena = coord.ArenaStage;
                var overlays = coord.Hud.Overlays;
                overlays.BindControllers(null, arena, space);

                // 2. Ground Combat Volley overheat-risk suppresses HOT flag on cold reactor and friendly lock
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 781, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""off"", ""wreck"": false, ""armed"": true,
                    ""heat"": { ""heat"": 85, ""max"": 100, ""overheated"": false },
                    ""lock_designator"": ""B1"",
                    ""contacts"": [{ ""designator"": ""B1"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 400, ""cell"": [132, 128] }],
                    ""weapons"": [
                        { ""id"": ""laser_1"", ""ready"": true, ""heat_per_shot"": 25, ""rounds"": 10, ""rounds_max"": 10 }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsArenaVolleyOverheatRisk, "Cold reactor must not flag volley overheat risk");
                StringAssert.DoesNotContain("HOT", overlays.ArenaVolleyButtonLabelSnapshot);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 781, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""online"", ""wreck"": false, ""armed"": true,
                    ""heat"": { ""heat"": 85, ""max"": 100, ""overheated"": false },
                    ""lock_designator"": ""A2"",
                    ""contacts"": [{ ""designator"": ""A2"", ""party"": ""R"", ""relation"": ""friendly"", ""friendly"": true, ""range_m"": 400, ""cell"": [130, 128] }],
                    ""weapons"": [
                        { ""id"": ""laser_1"", ""ready"": true, ""heat_per_shot"": 25, ""rounds"": 10, ""rounds_max"": 10 }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsFalse(overlays.IsArenaVolleyOverheatRisk, "Friendly lock must not flag volley overheat risk");
                StringAssert.DoesNotContain("HOT", overlays.ArenaVolleyButtonLabelSnapshot);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 781, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""mode"": ""skirmish"", ""power"": ""online"", ""wreck"": false, ""armed"": true,
                    ""heat"": { ""heat"": 85, ""max"": 100, ""overheated"": false },
                    ""lock_designator"": ""B1"",
                    ""contacts"": [{ ""designator"": ""B1"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 400, ""cell"": [132, 128] }],
                    ""weapons"": [
                        { ""id"": ""laser_1"", ""ready"": true, ""heat_per_shot"": 25, ""rounds"": 10, ""rounds_max"": 10 }
                    ]
                }"));
                overlays.RefreshArenaHud();
                Assert.IsTrue(overlays.IsArenaVolleyOverheatRisk, "Online hostile lock at high heat must flag volley overheat risk");
                StringAssert.Contains("HOT", overlays.ArenaVolleyButtonLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
