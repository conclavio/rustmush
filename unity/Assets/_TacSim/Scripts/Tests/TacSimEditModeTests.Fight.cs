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
    }
}
