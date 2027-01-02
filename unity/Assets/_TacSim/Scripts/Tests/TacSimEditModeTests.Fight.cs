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
    /// <summary>A machine in a fight on the ground as the view has it: the feed, the mark of a hit and the optics. Its screen is in TacSimFightTests.</summary>
    public sealed partial class TacSimEditModeTests
    {
        [Test]
        public void TheProjectionOfADetachmentIsReadStrictly()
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
        }

        [Test]
        public void ANewOrderIsToldOnceAndAProjectionThatDoesNotFitIsThrownAway()
        {
            var root = new UnityEngine.GameObject("Detachment");
            try
            {
                var arena = root.AddComponent<TacSim.Arena.OocArenaController>();
                int orders = 0;
                arena.OnNewDetachmentOrderReceived += _ => orders++;
                arena.ApplyLiveCockpitFrame(FightFrames.Detachment);
                Assert.AreEqual(1, orders);
                arena.ApplyLiveCockpitFrame(FightFrames.Detachment);
                Assert.AreEqual(1, orders, "the same order again");
                Assert.IsNotNull(arena.State.Detachment);
                arena.ApplyLiveCockpitFrame(FightFrames.Detachment.With(@"{ ""detachment"": { ""id"": ""bad"", ""revision"": ""7"", ""term"": ""3"", ""slots"": [] } }"));
                Assert.IsNull(arena.State.Detachment);
                Assert.IsTrue(arena.State.DetachmentProjectionInvalid);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>What the view, the sheet of the character and the sounds read.</summary>
        [Test]
        public void TheFrameOfAMachineIsReadForTheView()
        {
            var root = new UnityEngine.GameObject("Machine");
            try
            {
                var arena = root.AddComponent<TacSim.Arena.OocArenaController>();
                var sent = new List<string>();
                arena.OnLiveCockpitVerbRequested += sent.Add;
                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 7, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""posture"": ""guard"", ""odds_floor_permille"": 555, ""receiver"": { ""reach_percent"": 72 }, ""motor"": { ""goal"": [14, 22] }, ""lock"": ""7"", ""lock_designator"": ""X3"",
                    ""mind"": { ""name"": ""Standard Doctrine"", ""class"": ""II"", ""active"": 1, ""profiles"": [""Line"", ""Sniper""] },
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 8, ""rounds_max"": 12, ""range_band"": { ""index"": 1, ""of"": 3, ""max_range_cm"": 45000, ""dispersion_mrad"": 12 } }],
                    ""contacts"": [{ ""id"": ""6"", ""designator"": ""X3"", ""cell"": [12, 12], ""relation"": ""hostile"" }, { ""id"": ""7"", ""designator"": ""N1"", ""cell"": [14, 12], ""relation"": ""neutral"" }]
                }"));
                var state = arena.State;
                Assert.AreEqual(("guard", 56, 72, "14,22"), (state.Posture, state.OddsFloorPercent, state.ReceiverReachPercent, state.MotorGoal));
                Assert.AreEqual(("Standard Doctrine", "Sniper"), (state.Mind.Name, state.Mind.ActiveProfileName));
                Assert.AreEqual((1, 3, 450f, 12), (state.Weapons[0].RangeBandIndex, state.Weapons[0].RangeBandTotal, state.Weapons[0].MaxRangeM, state.Weapons[0].DispersionMrad));
                Assert.IsFalse(arena.IsUnarmedHull);
                // The id says who is locked, as on the screen. A name that does not fit to it lets no shot at a neutral through.
                Assert.IsTrue(arena.TryGetLockedContact(out var locked));
                Assert.AreEqual("N1", locked.Designator);
                Assert.IsFalse(arena.MayFireAtLock());

                arena.ExecuteCockpitAction("scan B1;+ic");
                CollectionAssert.IsEmpty(sent, "no second command hides in a name");
                arena.ExecuteCockpitAction("drive 16,12");
                Assert.AreEqual((true, 16, 12), (state.HasDriveWaypoint, state.DriveWaypointCellX, state.DriveWaypointCellY));
                arena.ExecuteCockpitAction("stop");
                Assert.IsFalse(state.HasDriveWaypoint);
                CollectionAssert.AreEqual(new[] { "drive 16,12", "speed 0" }, sent);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{ ""match"": 7, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"", ""unit_type"": ""tacsim.unit.line_tank"", ""power"": ""online"" }"));
                Assert.IsTrue(arena.IsUnarmedHull, "a frame without the key of the guns is of a machine without any");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ArenaHitmarkersAndDirectionalDamageArcs_PulseAndFade()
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
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaGunnerOpticsZoom_CyclesFov()
        {
            var rootGo = new UnityEngine.GameObject("Wave10PR1_ArenaGunnerOpticsTest");
            try
            {
                var camGo = new UnityEngine.GameObject("OpticsCam");
                camGo.transform.SetParent(rootGo.transform, false);
                var cam = camGo.AddComponent<UnityEngine.Camera>();
                var rig = rootGo.AddComponent<TacSim.Character.TacSimCameraRig>();
                rig.ControlledCamera = cam;
                rig.ApplyCameraPreferences(100, 100, false, 62, savePrefs: false);

                // 1. Camera rig [Q] optics zoom cycles 1x -> 2.5x -> 4x -> 1x in GroundVehicleChase and smoothly narrows FOV
                rig.SetMode(TacSim.Character.CameraRigMode.GroundVehicleChase);
                Assert.AreEqual(0, rig.ArenaOpticsZoomLevel);
                Assert.IsFalse(rig.IsArenaOpticsZoomed);
                Assert.AreEqual(62f, rig.TargetOpticsFov, 0.1f);

                Assert.AreEqual(1, rig.CycleArenaOpticsZoom());
                Assert.AreEqual(1, rig.ArenaOpticsZoomLevel);
                Assert.IsTrue(rig.IsArenaOpticsZoomed);
                Assert.AreEqual(2.5f, rig.ArenaOpticsMagnification, 0.01f);
                Assert.Less(rig.TargetOpticsFov, 35f, "2.5x gunner zoom must narrow camera FOV significantly");

                rig.StepOpticsFov(1.0f);
                Assert.AreEqual(rig.TargetOpticsFov, cam.fieldOfView, 0.25f, "StepOpticsFov must converge camera FOV smoothly toward TargetOpticsFov");

                rig.CycleArenaOpticsZoom();
                Assert.AreEqual(2, rig.ArenaOpticsZoomLevel);
                Assert.AreEqual(4.0f, rig.ArenaOpticsMagnification, 0.01f);
                Assert.Less(rig.TargetOpticsFov, 22f, "4x sniper zoom must narrow camera FOV further");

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
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
