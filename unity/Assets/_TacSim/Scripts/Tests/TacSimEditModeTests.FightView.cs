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
    /// <summary>What a fight on the ground draws in the view.</summary>
    public sealed partial class TacSimEditModeTests
    {
        [Test]
        public void Arena3DVehicleRecoilHitFlashBeaconAndMindRulesDrawer_AnimatesRecoilFlashesHitsAndRemovesStandingRules()
        {
            var rootGo = new UnityEngine.GameObject("Wave8PR2_RecoilFlashRulesDrawerTest");
            try
            {
                var catalog = TacSimAssetCatalog.LoadOrDefault();

                // 1. Procedural 3D Rig: turret recoil kickback spring, impact hit-flash burst, and operational status beacon
                var rig = TacSimVehicleVisualFactory.SpawnArenaCombatUnit(
                    null, rootGo.transform, "tacsim.unit.line_tank", "R1", "R", UnityEngine.Vector3.zero, 90f);
                Assert.IsNotNull(rig.HitFlashVisual, "Arena rig must include a 3D hit-flash visual");
                Assert.IsNotNull(rig.StatusBeaconRenderer, "Arena rig must include an operational hull status beacon LED");
                Assert.IsFalse(rig.IsHitFlashActive);

                rig.PlayWeaponRecoil();
                Assert.Greater(rig.CurrentRecoilKickOffset, 0.4f, "PlayWeaponRecoil must apply local-Z recoil kickback even on procedural rigs");
                rig.UpdateArticulation(0.40f, 0f, null);
                Assert.AreEqual(0f, rig.CurrentRecoilKickOffset, 0.01f, "Recoil spring must recover smoothly to rest");

                rig.TriggerHitFlash(isCrit: true);
                Assert.IsTrue(rig.IsHitFlashActive, "TriggerHitFlash must illuminate the impact burst");
                rig.UpdateArticulation(0.35f, 0f, null);
                Assert.IsFalse(rig.IsHitFlashActive, "Hit-flash burst must extinguish cleanly after duration");

                // 2. Full live arena integration: hit notice flashes struck contact, mind sealed_rules & order decode, Rules drawer deletes rule slots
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

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 125, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""hold"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 15,
                    ""heat"": { ""heat"": 990, ""max"": 1000, ""overheated"": true },
                    ""rules"": [
                        { ""slot"": 1, ""action"": ""lock"" },
                        { ""slot"": 3, ""rule"": { ""action"": ""fire"", ""condition"": { ""weapon"": ""main_gun"", ""min_permille"": 600 } } }
                    ],
                    ""order"": {
                        ""squad"": ""red"", ""objective"": ""advance"", ""to"": [140, 110],
                        ""hold_fire"": true, ""expires_in_ms"": 45000
                    },
                    ""mind"": {
                        ""name"": ""Standard Doctrine"",
                        ""card"": { ""schema"": ""doctrine.v1"", ""values"": {} },
                        ""sealed_rules"": [""LOCK nearest WHEN nolock"", ""FIRE ALL WHEN odds >= 60""],
                        ""profiles"": [""Sniper"", ""Line""],
                        ""active"": 0, ""class"": ""I"", ""core"": ""II"",
                        ""channels"": [""helm"", ""sensors"", ""fire""], ""off"": false
                    },
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [115, 100], ""range_m"": 150, ""bearing_deg"": 90, ""facing"": ""front"", ""health"": ""scarred"" }
                    ],
                    ""notices"": [
                        { ""kind"": ""hit"", ""weapon"": ""main_gun"", ""designator"": ""B1"", ""section"": ""turret"", ""text"": ""Hit B1 turret."" }
                    ]
                }"));
                hud.Overlays.RefreshArenaHud();

                // Contact B1 flashed on hit notice!
                Assert.IsTrue(arena.TryGetContactRig("B1", out var b1Rig));
                Assert.IsTrue(b1Rig.IsHitFlashActive, "Hit notice on B1 must flash B1's 3D hit-impact shell");

                // Decoded sealed_rules, card schema, and standing order
                Assert.IsNotNull(arena.State.Mind);
                Assert.AreEqual("doctrine.v1", arena.State.Mind.CardSchema);
                Assert.AreEqual(2, arena.State.Mind.SealedRules.Count);
                Assert.IsNotNull(arena.State.StandingOrder);
                Assert.AreEqual("advance", arena.State.StandingOrder.Objective);
                Assert.IsTrue(arena.State.StandingOrder.HoldFire);
                Assert.AreEqual(140, arena.State.StandingOrder.ToCellX);

                // Toggle Rules & Mind Inspector drawer open -> shows 2 standing rule chips, sealed rules, and active order!
                Assert.IsFalse(hud.Overlays.IsRulesDrawerOpen);
                hud.Overlays.ToggleRulesDrawerForTests();
                Assert.IsTrue(hud.Overlays.IsRulesDrawerOpen);
                Assert.AreEqual(2, hud.Overlays.VisibleStandingRulePillCount, "Rules drawer must render one clickable removal pill per active standing rule");
                StringAssert.Contains("LOCK nearest WHEN nolock", hud.Overlays.RulesDrawerSnapshot);
                StringAssert.Contains("ADVANCE", hud.Overlays.RulesDrawerSnapshot);
                StringAssert.Contains("HOLD FIRE", hud.Overlays.RulesDrawerSnapshot);

                // Clicking standing rule pill #1 (slot 3) emits exact verified `MIND RULE 3 OFF`!
                emitted.Clear();
                hud.Overlays.ClickRemoveStandingRulePillForTests(1);
                CollectionAssert.AreEqual(new[] { "MIND RULE 3 OFF" }, emitted);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaTerrainCoverElevationLosAndBiomeAtmosphere_SamplesCoverDetectsRidgeLosAndUpdatesCompassTelemetry()
        {
            // 1. Biome lighting profiles differentiate desert, arctic, regolith (vacuum/no fog), and temperate
            var desert = TacSim.Arena.TacSimArenaEnvironmentBuilder.ResolveBiomeLighting("desert");
            var arctic = TacSim.Arena.TacSimArenaEnvironmentBuilder.ResolveBiomeLighting("arctic");
            var regolith = TacSim.Arena.TacSimArenaEnvironmentBuilder.ResolveBiomeLighting("ceres_regolith");
            Assert.AreEqual("desert", desert.BiomeKey);
            Assert.Greater(desert.SunColor.r, desert.SunColor.b, "Desert sunlight must be warm golden");
            Assert.AreEqual("arctic", arctic.BiomeKey);
            Assert.Greater(arctic.SunColor.b, arctic.SunColor.r, "Arctic sunlight must be crisp cool blue-white");
            Assert.AreEqual("regolith", regolith.BiomeKey);
            Assert.IsFalse(regolith.EnableFog, "Lunar/asteroid vacuum regolith must disable atmospheric fog");

            // 2. Deterministic 32x32 terrain with Heavy Woods hilltop at (6,6, elev=14m), valley target at (24,6, elev=2m), and ridge option at (15,6)
            var grid = new DecodedTerrainGrid
            {
                Id = "intel_test",
                DisplayName = "Intel Ridge",
                Biome = "arctic",
                Width = 32,
                Height = 32,
                CellSizeM = 10f,
                OriginCellX = 0,
                OriginCellY = 0,
                SpanCells = 1,
                Classes = new TerrainCellClass[32 * 32],
                ElevMeters = new float[32 * 32]
            };
            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    int idx = y * 32 + x;
                    grid.Classes[idx] = (x >= 4 && x <= 8 && y >= 4 && y <= 8) ? TerrainCellClass.WoodsHeavy : TerrainCellClass.Ground;
                    grid.ElevMeters[idx] = (x <= 8) ? 14f : 2f;
                }
            }

            // Clear LOS from hilltop heavy woods (65m, 65m) down to valley target (245m, 65m)
            var clearSample = TacSim.Arena.TacSimArenaEnvironmentBuilder.EvaluateUnitTerrainContext(
                grid, 65f, 65f, 2.5f, hasTarget: true, targetLocalX: 245f, targetLocalZ: 65f);
            Assert.AreEqual("HEAVY WOODS", clearSample.CoverLabel);
            Assert.IsTrue(clearSample.HasCover);
            Assert.AreEqual("HIGH GROUND", clearSample.ElevationAdvantage);
            Assert.Greater(clearSample.ElevationDeltaM, 10f);
            Assert.IsFalse(clearSample.IsLineOfSightObstructed);
            Assert.AreEqual("CLEAR", clearSample.LineOfSightStatus);

            // Raise an intervening hill ridge at x=14..16 (elev=28m) -> LOS probe must detect RIDGE obstruction!
            for (int y = 0; y < 32; y++)
                for (int x = 14; x <= 16; x++)
                    grid.ElevMeters[y * 32 + x] = 28f;

            var ridgeSample = TacSim.Arena.TacSimArenaEnvironmentBuilder.EvaluateUnitTerrainContext(
                grid, 65f, 65f, 2.5f, hasTarget: true, targetLocalX: 245f, targetLocalZ: 65f);
            Assert.IsTrue(ridgeSample.IsLineOfSightObstructed, "Tall intervening hill must flag terrain LOS obstruction");
            Assert.AreEqual("RIDGE", ridgeSample.LineOfSightStatus);

            // 3. Full live Arena + Compass Telemetry integration
            var rootGo = new UnityEngine.GameObject("Wave9PR1_TerrainIntelTest");
            try
            {
                var catalog = TacSimAssetCatalog.LoadOrDefault();
                var arenaGo = new UnityEngine.GameObject("Arena");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(catalog, grid);
                Assert.AreEqual("arctic", arena.ActiveBiomeLighting.BiomeKey);

                var camGo = new UnityEngine.GameObject("Cam", typeof(UnityEngine.Camera));
                camGo.transform.SetParent(rootGo.transform, false);
                var cam = camGo.GetComponent<UnityEngine.Camera>();

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.TacticalBrackets.BindControllers(null, arena);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 130, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 6500, ""y_cm"": 6500, ""heading_deg"": 90, ""speed_kph"": 0,
                    ""sensor_height_cm"": 320, ""sight_m"": 260, ""scope"": ""hostile"",
                    ""lock_designator"": ""B1"", ""lock_range_m"": 180, ""lock_percent"": 55,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [24, 6], ""range_m"": 180, ""bearing_deg"": 90, ""facing"": ""front"", ""health"": ""intact"" }
                    ]
                }"));
                hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam, hideForOverlay: false);

                Assert.AreEqual(3.2f, arena.State.SensorHeightM, 0.05f, "sensor_height_cm must decode to meters");
                Assert.AreEqual("HEAVY WOODS", arena.CurrentTerrainIntel.CoverLabel);
                Assert.AreEqual("HIGH GROUND", arena.CurrentTerrainIntel.ElevationAdvantage);
                Assert.IsTrue(arena.CurrentTerrainIntel.IsLineOfSightObstructed);
                Assert.AreEqual("RIDGE", arena.CurrentTerrainIntel.LineOfSightStatus);
                StringAssert.Contains("HEAVY WOODS", hud.TacticalBrackets.ArenaTerrainBadgeSnapshot);
                StringAssert.Contains("HIGH +", hud.TacticalBrackets.ArenaTerrainBadgeSnapshot);
                StringAssert.Contains("RIDGE", hud.TacticalBrackets.ArenaTerrainBadgeSnapshot);
                StringAssert.Contains("HEAVY WOODS", hud.TacticalBrackets.ArenaCompassTelemetrySnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Arena3DWeaponEnvelopeEcmDomeMatchClockAndNoticeDetails_ProjectRingsAndRenderRichFeed()
        {
            var rootGo = new UnityEngine.GameObject("Wave12PR1_ArenaWeaponEcmClockTest");
            try
            {
                var catalog = TacSimAssetCatalog.LoadOrDefault();
                var arenaGo = new UnityEngine.GameObject("ArenaRings");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(catalog, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);
                hud.Minimap.BindWorldSources(null, null, null, arena);

                // 1. Live frame with t_ms=165000 (02:45), active ECM pod ("on"), weapon range bands (360m max), and structured notices
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 155, ""seated"": true, ""t_ms"": 165000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 0,
                    ""sight_m"": 240, ""ecm"": ""on"",
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 2000, ""rounds"": 22, ""rounds_max"": 24, ""hit_percent"": 76, ""range_band"": 2, ""bands_cm"": [12000, 24000, 36000] }
                    ],
                    ""notices"": [
                        { ""kind"": ""emcon_on"", ""detail"": { ""radius_m"": 140 } },
                        { ""kind"": ""identified"", ""designator"": ""B2"", ""was"": ""?1"" },
                        { ""kind"": ""refused"", ""weapon"": ""cannon"", ""refusal"": ""cycling"", ""detail"": { ""secs"": 2 } }
                    ]
                }"));

                Assert.AreEqual(165000L, arena.State.ArenaClockMs);
                Assert.AreEqual(140f, arena.State.EcmRadiusMeters, 0.1f);
                Assert.IsTrue(arena.State.IsEcmJammingActive);
                Assert.IsTrue(arena.IsWeaponEnvelopeRingVisible, "3D Primary Weapon Envelope Ring must be visible when weapon has max range > 15m");
                Assert.IsTrue(arena.IsEcmJammerRingVisible, "3D ECM Jammer Dome Ring must be visible when ECM pod is active");

                // Scoreboard displays live match clock & Combat Feed displays structured ECM radius / ID / Cycling details
                hud.Overlays.RefreshArenaHud();
                StringAssert.Contains("2:45", hud.Overlays.ArenaScoreboardSnapshot);
                Assert.AreEqual(3, hud.Overlays.VisibleCombatFeedEntryCount);
                StringAssert.Contains("140m", hud.Overlays.CombatFeedSnapshot);
                StringAssert.Contains("?1", hud.Overlays.CombatFeedSnapshot);
                StringAssert.Contains("B2", hud.Overlays.CombatFeedSnapshot);
                StringAssert.Contains("2s", hud.Overlays.CombatFeedSnapshot);

                // Arena Minimap renders Weapon Range Ring and active ECM Jammer Ring
                hud.Minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 90f, rightCornerOccupied: true, forceRedraw: true);
                Assert.IsTrue(hud.Minimap.LastArenaMinimapHasSensorRing);
                Assert.IsTrue(hud.Minimap.LastArenaMinimapHasWeaponRangeRing);
                Assert.IsTrue(hud.Minimap.LastArenaMinimapHasEcmRing);

                // Switching ECM pod to "off" (EMCON silent) hides 3D & Minimap ECM rings cleanly while preserving weapon envelope
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 155, ""seated"": true, ""t_ms"": 170000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""x_cm"": 10000, ""y_cm"": 10000, ""heading_deg"": 90, ""speed_kph"": 0,
                    ""sight_m"": 240, ""ecm"": ""off"",
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 22, ""rounds_max"": 24, ""hit_percent"": 76, ""range_band"": 2, ""bands_cm"": [12000, 24000, 36000] }
                    ]
                }"));
                Assert.IsFalse(arena.State.IsEcmJammingActive);
                Assert.IsFalse(arena.IsEcmJammerRingVisible, "EMCON silent must hide 3D ECM Jammer Dome");
                Assert.IsTrue(arena.IsWeaponEnvelopeRingVisible);
                hud.Minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 90f, rightCornerOccupied: true, forceRedraw: true);
                Assert.IsFalse(hud.Minimap.LastArenaMinimapHasEcmRing);

                // Reset hides both 3D tactical rings cleanly
                arena.ResetSessionState();
                Assert.IsFalse(arena.IsWeaponEnvelopeRingVisible);
                Assert.IsFalse(arena.IsEcmJammerRingVisible);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Arena3DContactHealthBarsRichNameplatesAndLiveHoldBeacons_UpdateVisualTelemetry()
        {
            var rootGo = new UnityEngine.GameObject("Wave13PR1_3DHealthBarsAndHoldBeaconsTest");
            try
            {
                var catalog = TacSimAssetCatalog.LoadOrDefault();
                var arenaGo = new UnityEngine.GameObject("Arena3DBars");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                var grid = TacSimTerrainDecoder.LoadStaticArena("proving_ground");
                arena.BuildArenaTerrain(catalog, grid);

                Assert.GreaterOrEqual(grid.KeySpots.Count, 1, "Proving ground must define at least one KeySpot");
                var holdSpot = grid.KeySpots[0];
                string objective = $@"""objective"": {{ ""cell"": [{holdSpot.CellX}, {holdSpot.CellY}], ""letter"": ""{holdSpot.Letter}"", ""radius_cells"": 6 }}";
                string ObjectiveLabel() => System.Linq.Enumerable.First(arena.GetComponentsInChildren<TMPro.TextMeshPro>(), t => t.text.Contains("HOLD ZONE")).text;
                UnityEngine.Vector3 holdLocal = grid.SiteCellToLocalPos(holdSpot.CellX, holdSpot.CellY, 0f);
                float siteCellM = grid.CellSizeM / System.Math.Max(1, grid.SpanCells);
                int holdWorldXcm = UnityEngine.Mathf.RoundToInt((grid.OriginCellX * siteCellM + holdLocal.x) * 100f);
                int holdWorldYcm = UnityEngine.Mathf.RoundToInt((grid.OriginCellY * siteCellM + holdLocal.z) * 100f);

                // 1. Live frame with 3 contacts at distinct health states (intact, scarred, crippled) & player inside hold zone
                arena.ApplyLiveCockpitFrame(JsonNode.Parse($@"{{
                    ""match"": 170, ""seated"": true, ""t_ms"": 90000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""hold"", ""power"": ""online"",
                    ""x_cm"": {holdWorldXcm}, ""y_cm"": {holdWorldYcm}, ""heading_deg"": 90, ""speed_kph"": 0,
                    ""lock_designator"": ""B2"", ""lock_range_m"": 140, ""lock_percent"": 84, {objective},
                    ""contacts"": [
                        {{ ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [220, 220], ""range_m"": 320, ""aspect"": ""front"", ""health"": ""intact"", ""odds"": [{{ ""percent"": 45 }}] }},
                        {{ ""designator"": ""B2"", ""class"": ""scout_mk1"", ""party"": ""B"", ""friendly"": false, ""cell"": [210, 210], ""range_m"": 140, ""aspect"": ""rear"", ""moving"": true, ""health"": ""crippled"", ""odds"": [{{ ""percent"": 84 }}] }},
                        {{ ""designator"": ""R2"", ""class"": ""heavy_mk1"", ""party"": ""R"", ""friendly"": true, ""cell"": [200, 200], ""range_m"": 90, ""aspect"": ""left"", ""health"": ""scarred"" }}
                    ]
                }}"));
                arena.SyncArenaTacticalVisuals();

                // Verify 3D contact health bars track intact / scarred / crippled fills accurately
                Assert.IsTrue(arena.IsContactHealthBarVisibleForTests("B1"));
                Assert.AreEqual(1.0f, arena.GetContactHealthBarFillFracForTests("B1"), 0.02f);
                Assert.IsTrue(arena.IsContactHealthBarVisibleForTests("R2"));
                Assert.AreEqual(0.62f, arena.GetContactHealthBarFillFracForTests("R2"), 0.02f);
                Assert.IsTrue(arena.IsContactHealthBarVisibleForTests("B2"));
                Assert.AreEqual(0.28f, arena.GetContactHealthBarFillFracForTests("B2"), 0.02f);

                // Verify rich 3D locked nameplate contains lock header, odds %, aspect, [CRIT], and moving marker
                string b2Tag = arena.GetContactNameplateTextForTests("B2");
                StringAssert.Contains(">> LOCKED <<", b2Tag);
                StringAssert.Contains("84%", b2Tag);
                StringAssert.Contains("REAR", b2Tag);
                StringAssert.Contains("[CRIT]", b2Tag);

                string r2Tag = arena.GetContactNameplateTextForTests("R2");
                StringAssert.Contains("[SCAR]", r2Tag);

                // Verify the zone's label shows live distance in meters and RED ownership while sole Red player occupies Hold Zone
                Assert.AreEqual("RED", arena.ActiveHoldZoneVisualOwner);
                StringAssert.Contains("· 0m [RED]", ObjectiveLabel());
                StringAssert.EndsWith("m", arena.GetKeySpotLabelForTests(holdSpot.Letter));

                // 2. Blue contact enters Hold Zone -> CONTESTED; B2 becomes wreck -> health bar hides and [WRECK] tag appears
                arena.ApplyLiveCockpitFrame(JsonNode.Parse($@"{{
                    ""match"": 170, ""seated"": true, ""t_ms"": 95000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""hold"", ""power"": ""online"",
                    ""x_cm"": {holdWorldXcm}, ""y_cm"": {holdWorldYcm}, ""heading_deg"": 90, ""speed_kph"": 0, {objective},
                    ""contacts"": [
                        {{ ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [{holdSpot.CellX}, {holdSpot.CellY}], ""range_m"": 12, ""aspect"": ""front"", ""health"": ""intact"" }},
                        {{ ""designator"": ""B2"", ""class"": ""scout_mk1"", ""party"": ""B"", ""friendly"": false, ""cell"": [210, 210], ""range_m"": 140, ""health"": ""wreck"", ""reads_dead"": true }}
                    ]
                }}"));
                arena.SyncArenaTacticalVisuals();

                Assert.AreEqual("CONTESTED", arena.ActiveHoldZoneVisualOwner);
                StringAssert.Contains("[CONTESTED]", ObjectiveLabel());
                Assert.IsFalse(arena.IsContactHealthBarVisibleForTests("B2"), "Wrecked contact must hide its 3D world-space health bar");
                StringAssert.Contains("[WRECK]", arena.GetContactNameplateTextForTests("B2"));

                // 3. A Blue unit alone in the zone makes it BLUE, and a score that no server sends changes nothing (B-480)
                arena.ApplyLiveCockpitFrame(JsonNode.Parse($@"{{
                    ""match"": 170, ""seated"": true, ""t_ms"": 100000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""hold"", ""power"": ""online"",
                    ""x_cm"": {holdWorldXcm + 40000}, ""y_cm"": {holdWorldYcm}, ""hold_score"": 25, {objective},
                    ""contacts"": [
                        {{ ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [{holdSpot.CellX}, {holdSpot.CellY}], ""range_m"": 400, ""health"": ""intact"" }}
                    ]
                }}"));
                arena.SyncArenaTacticalVisuals();
                Assert.AreEqual("BLUE", arena.ActiveHoldZoneVisualOwner);
                StringAssert.Contains("[BLUE]", ObjectiveLabel());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ArenaOffscreenThreatBracketsWaypointCompassAndHoldTint_ProjectAndClickToLock()
        {
            var rootGo = new UnityEngine.GameObject("Wave14PR1_OffscreenThreatsAndWaypointTest");
            try
            {
                var camGo = new UnityEngine.GameObject("ArenaCam", typeof(UnityEngine.Camera));
                camGo.transform.SetParent(rootGo.transform, false);
                var cam = camGo.GetComponent<UnityEngine.Camera>();
                cam.fieldOfView = 60f;
                cam.nearClipPlane = 0.5f;
                cam.farClipPlane = 4000f;

                var arenaGo = new UnityEngine.GameObject("ArenaBracketsTest");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                var grid = TacSimTerrainDecoder.LoadStaticArena("proving_ground");
                arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), grid);

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.TacticalBrackets.BindControllers(null, arena);

                // Place player at cell (100, 100) facing North (+Z), hostile B1 behind player at (100, 75),
                // friendly R2 behind player at (95, 75), and the objective 40 m north, with the player alone inside its ring.
                float siteCellM = grid.CellSizeM / System.Math.Max(1, grid.SpanCells);
                int ownXcm = UnityEngine.Mathf.RoundToInt((grid.OriginCellX + 100) * siteCellM * 100f);
                int ownYcm = UnityEngine.Mathf.RoundToInt((grid.OriginCellY + 100) * siteCellM * 100f);

                arena.ApplyLiveCockpitFrame(JsonNode.Parse($@"{{
                    ""match"": 190, ""seated"": true, ""t_ms"": 45000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""hold"", ""power"": ""online"",
                    ""x_cm"": {ownXcm}, ""y_cm"": {ownYcm}, ""heading_deg"": 0, ""speed_kph"": 12,
                    ""objective"": {{ ""cell"": [100, 104], ""letter"": ""B"", ""radius_cells"": 6 }},
                    ""contacts"": [
                        {{ ""designator"": ""B1"", ""class"": ""scout_mk1"", ""party"": ""B"", ""friendly"": false, ""cell"": [100, 75], ""range_m"": 160, ""aspect"": ""front"", ""health"": ""intact"", ""odds"": [{{ ""percent"": 62 }}] }},
                        {{ ""designator"": ""R2"", ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": true, ""cell"": [95, 75], ""range_m"": 170, ""aspect"": ""front"", ""health"": ""intact"" }}
                    ]
                }}"));
                // Issue a drive waypoint so both 3D HUD waypoint bracket and Compass Tape pip activate
                arena.ExecuteCockpitAction("drive 120,120");
                arena.SyncArenaTacticalVisuals();

                // Position camera slightly behind player looking straight North (+Z), so B1 & R2 (south of player) are strictly behind camera
                UnityEngine.Vector3 ownWorld = arena.PlayerVehicleTransform.position;
                cam.transform.position = ownWorld + new UnityEngine.Vector3(0f, 8f, -12f);
                cam.transform.rotation = UnityEngine.Quaternion.LookRotation(UnityEngine.Vector3.forward, UnityEngine.Vector3.up);
                hud.TacticalBrackets.ScreenProjectionOverrideForTests = wp =>
                {
                    UnityEngine.Vector3 rel = UnityEngine.Quaternion.Inverse(cam.transform.rotation) * (wp - cam.transform.position);
                    float z = rel.z;
                    float sx = 960f + (rel.x / UnityEngine.Mathf.Max(1f, UnityEngine.Mathf.Abs(z))) * 900f;
                    float sy = 540f + (rel.y / UnityEngine.Mathf.Max(1f, UnityEngine.Mathf.Abs(z))) * 900f;
                    return new UnityEngine.Vector3(sx, sy, z);
                };

                hud.TacticalBrackets.SyncBrackets(TacSimActiveStage.SimulatorArena, cam, hideForOverlay: false);

                // 1. Hold Zone bracket carries RED ownership tag
                Assert.IsTrue(hud.TacticalBrackets.ArenaObjectiveBracketActive);
                StringAssert.Contains("RED", hud.TacticalBrackets.GetActiveBracketTagSnapshot(0));

                // 2. Drive Waypoint activates both 3D screen-space bracket and Compass Tape pip
                Assert.IsTrue(hud.TacticalBrackets.ArenaDriveWaypointBracketActive, "Active drive waypoint must project cyan HUD bracket");
                Assert.IsTrue(hud.TacticalBrackets.ArenaCompassWaypointPipVisible, "Active drive waypoint must light up Compass Tape pip");
                StringAssert.Contains("[WP]", hud.TacticalBrackets.GetActiveBracketTagSnapshot(1));

                // 3. Off-screen hostile B1 projects a clamped interactive THREAT edge indicator while off-screen friendly R2 stays hidden
                Assert.AreEqual(1, hud.TacticalBrackets.OffscreenThreatBracketCount, "Only off-screen hostile B1 should clamp as a threat edge indicator");
                string threatTag = hud.TacticalBrackets.GetActiveBracketTagSnapshot(2);
                StringAssert.Contains("[B1]", threatTag);
                StringAssert.Contains("THREAT", threatTag);

                // Clicking the off-screen threat edge bracket immediately emits lock designator "B1"
                string clickedDesig = null;
                hud.TacticalBrackets.OnArenaBracketClicked += d => clickedDesig = d;
                Assert.IsTrue(hud.TacticalBrackets.ClickBracketForTests(2));
                Assert.AreEqual("B1", clickedDesig);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Arena3DHeadingTurretAimLinesAndAnimatedSmokePlumes_ProjectToggleAndBillow()
        {
            var rootGo = new UnityEngine.GameObject("Wave18PR1_3DAimLinesAndSmokePlumesTest");
            bool prevRings = TacSim.Arena.OocArenaController.ShowArenaTacticalRings;
            try
            {
                TacSim.Arena.OocArenaController.ShowArenaTacticalRings = true;
                var arenaGo = new UnityEngine.GameObject("ArenaAimLinesCtrl");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(TacSimAssetCatalog.LoadOrDefault(), TacSimTerrainDecoder.LoadStaticArena("proving_ground"));

                // 1. Live cockpit projects 3D hull heading vector & turret bore sightline
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 401, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""power"": ""online"",
                    ""x_cm"": 12000, ""y_cm"": 12000, ""heading_deg"": 90,
                    ""lock_designator"": ""B1"", ""lock_range_m"": 140, ""lock_percent"": 76,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 12, ""rounds_max"": 20 }],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [12, 26], ""range_m"": 140, ""bearing_deg"": 0, ""health"": ""crippled"" }
                    ]
                }"));
                arena.SyncArenaTacticalVisuals();

                Assert.IsTrue(arena.IsPlayerHeadingLineVisible, "3D hull heading indicator must be visible when ShowArenaTacticalRings is enabled");
                Assert.IsTrue(arena.IsPlayerTurretAimLineVisible, "3D turret aim sightline must be visible when ShowArenaTacticalRings is enabled");

                // 2. Comfort toggle hides both 3D heading and turret aim sightlines cleanly
                TacSim.Arena.OocArenaController.ShowArenaTacticalRings = false;
                arena.SyncArenaTacticalVisuals();
                Assert.IsFalse(arena.IsPlayerHeadingLineVisible);
                Assert.IsFalse(arena.IsPlayerTurretAimLineVisible);

                TacSim.Arena.OocArenaController.ShowArenaTacticalRings = true;
                arena.SyncArenaTacticalVisuals();
                Assert.IsTrue(arena.IsPlayerHeadingLineVisible);
                Assert.IsTrue(arena.IsPlayerTurretAimLineVisible);

                // 3. Damaged & wrecked 3D rigs dynamically billow rising smoke & ember plumes
                Assert.IsTrue(arena.TryGetContactRig("B1", out var b1Rig));
                Assert.IsTrue(b1Rig.IsDamageSmokeActive, "Crippled rig must show damage smoke plume");
                b1Rig.UpdateArticulation(0.25f, 0f, null);
                float h1 = b1Rig.ActiveSmokePlumeHeightOffset;
                float phase1 = b1Rig.SmokePlumeAnimPhase;
                b1Rig.UpdateArticulation(0.35f, 0f, null);
                Assert.Greater(b1Rig.SmokePlumeAnimPhase, phase1, "Damage smoke plume animation phase must advance");
                Assert.AreNotEqual(h1, b1Rig.ActiveSmokePlumeHeightOffset, "Damage smoke puffs must animate vertically across ticks");

                b1Rig.SetDamageState("wreck", wrecked: true);
                Assert.IsTrue(b1Rig.IsWreckSmokeActive, "Wrecked rig must enable smoldering fire/smoke marker");
                Assert.IsNotNull(b1Rig.WreckSmokePlumeA);
                Assert.IsNotNull(b1Rig.WreckSmokePlumeB);
                float wreckY1 = b1Rig.WreckSmokePlumeA.localPosition.y;
                b1Rig.UpdateArticulation(0.40f, 0f, null);
                Assert.AreNotEqual(wreckY1, b1Rig.WreckSmokePlumeA.localPosition.y, "Wreck smoke plume must rise/billow dynamically");

                // 4. Player wreck disables player heading & turret aim sightlines
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 401, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""power"": ""offline"", ""wreck"": true,
                    ""x_cm"": 12000, ""y_cm"": 12000, ""heading_deg"": 90
                }"));
                arena.SyncArenaTacticalVisuals();
                Assert.IsFalse(arena.IsPlayerHeadingLineVisible);
                Assert.IsFalse(arena.IsPlayerTurretAimLineVisible);
            }
            finally
            {
                TacSim.Arena.OocArenaController.ShowArenaTacticalRings = prevRings;
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveGW_GroundOpticsWeaponPriorityDryRangefinderAndEnvelopeRingTint()
        {
            var rootGo = new UnityEngine.GameObject("WaveGW_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);

                var arena = coord.ArenaStage;
                var brackets = coord.Hud.TacticalBrackets;

                // 1. Dry slot 0 (cannon 0/20) + ready slot 1 (coax_laser): Gunner Optics must show RDY COAX LASER [1/2]
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 110, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""weapons_free"": true, ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 74,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 20, ""percent"": 0 },
                        { ""id"": ""coax_laser"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 0, ""percent"": 74 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""front"" }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("RDY · COAX LASER [1/2]", brackets.GunnerOpticsWeaponStatusSnapshot,
                    "Ready secondary must not be masked by dry slot 0 in Gunner Optics");

                // 2. Dry slot 0 (ready_in_ms=0) + cycling loaded slot 1 (mg 1.8s): Gunner Optics must show CYCLE 1.8s MG (not EMPTY CANNON)
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 110, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""weapons_free"": true, ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 55,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": false, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 20, ""percent"": 0 },
                        { ""id"": ""mg"", ""ready"": false, ""ready_in_ms"": 1800, ""rounds"": 40, ""rounds_max"": 60, ""percent"": 55 }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""front"" }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("CYCLE 1.8s · MG (40/60) [0/2]", brackets.GunnerOpticsWeaponStatusSnapshot,
                    "Loaded cycling gun must beat dry slot 0 with ready_in_ms=0");

                // 3. All weapons dry: Gunner Optics weapon shows EMPTY and rangefinder shows NO AMMO (not HIT 55%)
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 110, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""weapons_free"": true, ""lock_designator"": ""B1"", ""lock_range_m"": 240, ""lock_percent"": 55,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 20, ""percent"": 55, ""bands_cm"": [15000, 35000] },
                        { ""id"": ""mg"", ""ready"": false, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": 60, ""percent"": 20, ""bands_cm"": [15000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""relation"": ""hostile"", ""range_m"": 240, ""bearing_deg"": 45, ""aspect"": ""front"" }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                StringAssert.Contains("EMPTY · CANNON (0/20) [0/2]", brackets.GunnerOpticsWeaponStatusSnapshot);
                StringAssert.Contains("NO AMMO", brackets.GunnerOpticsRangefinderSnapshot);
                StringAssert.DoesNotContain("HIT 55%", brackets.GunnerOpticsRangefinderSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIH_Ground3DLockFriendlyPowerSteeringGuards()
        {
            var rootGo = new UnityEngine.GameObject("WaveIH_Root");
            try
            {
                var arena = rootGo.AddComponent<TacSim.Arena.OocArenaController>();
                var emitted = new System.Collections.Generic.List<string>();
                arena.OnLiveCockpitVerbRequested += emitted.Add;

                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 217, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""starting"",
                    ""wreck"": false, ""immobile"": false,
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [22, 22], ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""own"", ""range_m"": 120, ""reads_dead"": false },
                        { ""designator"": ""R3"", ""cell"": [24, 22], ""class"": ""line_tank"", ""party"": ""R"", ""friendly"": false, ""relation"": ""ally"", ""range_m"": 140, ""reads_dead"": false },
                        { ""designator"": ""B1"", ""cell"": [30, 22], ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""relation"": ""hostile"", ""range_m"": 260, ""reads_dead"": false }
                    ]
                }"));
                emitted.Clear();

                // 1. Live steering helm is gated off while reactor is starting/offline
                Assert.IsFalse(arena.CanSteerLiveArenaHelm, "Live Arena WASD helm must be blocked while reactor is starting");

                // 2. 3D contact click-to-lock blocks relation:"own" and relation:"ally" even when friendly:false, while allowing hostile B1
                Assert.IsFalse(arena.TryLock3DContactDesignator("R2"), "3D click-to-lock must reject relation:'own' ally");
                Assert.IsFalse(arena.TryLock3DContactDesignator("R3"), "3D click-to-lock must reject relation:'ally' contact");
                Assert.IsTrue(arena.TryLock3DContactDesignator("B1"), "3D click-to-lock must allow live hostile B1");
                CollectionAssert.AreEqual(new[] { "lock B1" }, emitted);

                // 3. Bringing reactor online re-enables live Arena steering helm
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 217, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""wreck"": false, ""immobile"": false, ""contacts"": []
                }"));
                Assert.IsTrue(arena.CanSteerLiveArenaHelm, "Live Arena WASD helm must re-enable when reactor is online");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveIR_GroundReactorBannerCompassNonHostileLosNeutralOpticsAndReplayZeroDurationSpeed()
        {
            var rootGo = new UnityEngine.GameObject("WaveIRTestRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var arena = coord.ArenaStage;
                var brackets = coord.Hud.TacticalBrackets;
                var replayHud = coord.Hud.ReplayHud;

                // Build a 16x16 map with a tall ridge between player (2,2) and contact (10,2) so LOS is obstructed
                var grid = new DecodedTerrainGrid
                {
                    Width = 16,
                    Height = 16,
                    CellSizeM = 10f,
                    Classes = new TerrainCellClass[16 * 16],
                    ElevMeters = new float[16 * 16],
                };
                for (int y = 0; y < 16; y++)
                {
                    grid.ElevMeters[y * 16 + 6] = 40f;
                    grid.ElevMeters[y * 16 + 10] = 12f;
                }
                arena.BuildArenaTerrain(null, grid);

                // 1. Reactor cold -> critical banner shows REACTOR COLD; locked friendly suppresses compass HIGH/LOS tags
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 225, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"",
                    ""power"": ""off"", ""wreck"": false, ""x_cm"": 2500, ""y_cm"": 2500, ""heading_deg"": 90,
                    ""lock_designator"": ""R2"",
                    ""contacts"": [
                        { ""designator"": ""R2"", ""cell"": [10, 2], ""relation"": ""ally"", ""friendly"": false, ""class"": ""line_tank"", ""range_m"": 80, ""bearing_deg"": 90 }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                Assert.IsTrue(brackets.IsCriticalStatusBannerVisible);
                StringAssert.Contains("REACTOR COLD", brackets.CriticalStatusBannerText);
                StringAssert.DoesNotContain("LOS", brackets.ArenaTerrainBadgeSnapshot, "Locked friendly must suppress obstructed LOS on compass");

                // 2. Reactor starting -> banner shows REACTOR STARTING; unlocked optics ignores neutral contact for NEAREST threat
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 225, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"",
                    ""power"": ""starting"", ""wreck"": false, ""x_cm"": 2500, ""y_cm"": 2500, ""heading_deg"": 90,
                    ""contacts"": [
                        { ""designator"": ""N1"", ""cell"": [4, 2], ""relation"": ""neutral"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 20, ""bearing_deg"": 90 }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null, hideForOverlay: false, arenaOpticsZoomLevel: 1, arenaCupolaView: false);
                Assert.IsTrue(brackets.IsCriticalStatusBannerVisible);
                StringAssert.Contains("REACTOR STARTING", brackets.CriticalStatusBannerText);
                StringAssert.DoesNotContain("NEAREST N1", brackets.GunnerOpticsRangefinderSnapshot, "Neutral contact must not be flagged as NEAREST hostile");

                // 3. Zero-duration replay ignores CyclePlaybackSpeed()
                arena.ResetSessionState();
                arena.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 226, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 0, ""outcome"": ""red"", ""reason"": ""time"", ""mode"": ""skirmish"",
                    ""roster"": [{ ""callsign"": ""R1"", ""team"": ""red"" }],
                    ""keyframes"": [[0, [[10, 10, 90]]]],
                    ""shots"": [], ""destroyed"": []
                }"));
                replayHud.RefreshView();
                float beforeSpeed = arena.ReplayPlaybackSpeed;
                replayHud.CyclePlaybackSpeed();
                Assert.AreEqual(beforeSpeed, arena.ReplayPlaybackSpeed, 0.001f, "Zero-duration replay must not cycle playback speed");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJB_UnityArena3DHotkeysManeuversTacticsAndVisualsNeutralIff()
        {
            var rootGo = new UnityEngine.GameObject("WaveJBArenaNeutralIffTest");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var arena = coord.ArenaStage;
                var emitted = new List<string>();
                arena.OnLiveCockpitVerbRequested += emitted.Add;

                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 312, ""unit_type"": ""tacsim.unit.line_tank"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""seated"": true, ""wreck"": false, ""power"": ""online"", ""weapons_free"": false,
                    ""cell"": [10, 10], ""heading_deg"": 90, ""speed_kph"": 20, ""max_speed_kph"": 60,
                    ""lock_designator"": ""N1"", ""lock_range_m"": 60, ""lock_percent"": 88,
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 88, ""heat_per_shot"": 15, ""bands_cm"": [15000, 35000, 60000] }
                    ],
                    ""contacts"": [
                        { ""designator"": ""N1"", ""cell"": [16, 10], ""relation"": ""neutral"", ""friendly"": false, ""class"": ""unknown"", ""range_m"": 60, ""bearing_deg"": 90, ""age_ms"": 14000, ""aspect"": ""rear"", ""odds"": 88 },
                        { ""designator"": ""B1"", ""cell"": [22, 10], ""relation"": ""hostile"", ""friendly"": false, ""class"": ""line_tank"", ""range_m"": 120, ""bearing_deg"": 90, ""aspect"": ""front"", ""odds"": 72 }
                    ]
                }"));

                // 1. Offensive maneuvers, squad engage and 3D click-to-lock block on neutral contacts. The fire keys ask once (Q-53-14)
                Assert.IsFalse(arena.FlankLockedTarget(90), "Flank must block when locked contact is neutral");
                Assert.IsFalse(arena.EvadeBreakLockedTarget(), "Evade break must block when locked contact is neutral");
                Assert.IsFalse(arena.EngageLockedTargetWithSquad(), "Squad engage must block when locked contact is neutral");
                Assert.IsFalse(arena.TryLock3DContactDesignator("N1"), "3D contact click must not lock a neutral unit");
                Assert.IsFalse(arena.HandleArenaCombatHotkey(UnityEngine.KeyCode.Space), "The first press on a neutral only names the relation");
                Assert.AreEqual(0, emitted.Count, "No offensive verbs should be emitted before the second press");

                // 2. Ground combat tactics alerts emit locked_neutral pointing at nearest live hostile B1,
                //    suppress weapons_hold_lock and stale_lock, empty volley plan, and skip neutral from unscanned scan advisory
                var alerts = TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(arena.State);
                Assert.IsTrue(alerts.Exists(a => a.Id == "locked_neutral" && a.NextTargetDesignator == "B1"),
                    "Locked neutral contact must surface locked_neutral alert with next hostile B1");
                Assert.IsFalse(alerts.Exists(a => a.Id == "weapons_hold_lock"),
                    "Neutral lock must not warn WEAPONS HOLD");
                Assert.IsFalse(alerts.Exists(a => a.Id == "stale_lock"),
                    "Neutral lock must not emit stale_lock warning");
                var volley = TacSim.Arena.TacSimGroundCombatTactics.EvaluateGroundVolleyPlan(arena.State, 60f);
                Assert.AreEqual(0, volley.TotalCount, "Volley plan must be empty when locked target is neutral");
                Assert.AreEqual(0, volley.SafeCount);
                var unscanned = TacSim.Arena.TacSimGroundCombatTactics.EvaluateUnscannedContactAdvisory(new[] { arena.State.Contacts[0] });
                Assert.IsFalse(unscanned.Found, "Neutral unknown contact must not trigger unscanned hostile scan advisory");

                // 3. 3D lock beam, turret aim line, and ground target ring render slate-cyan neutral tint (not hostile red/gold)
                Assert.AreEqual(0.68f, arena.LastLockedTargetRingColorForTests.r, 0.02f);
                Assert.AreEqual(0.84f, arena.LastLockedTargetRingColorForTests.g, 0.02f);
                Assert.AreEqual(0.94f, arena.LastLockedTargetRingColorForTests.b, 0.02f);
                Assert.AreEqual(0.84f, arena.LastTurretAimLineColorForTests.g, 0.02f);
                Assert.AreEqual(0.94f, arena.LastTurretAimLineColorForTests.b, 0.02f);
                Assert.Greater(arena.LastArenaLockBeamColorForTests.b, 0.80f, "Neutral 3D lock beam must be slate-cyan, not crimson");

                // 4. Clicking a hostile 3D contact still locks cleanly
                Assert.IsTrue(arena.TryLock3DContactDesignator("B1"));
                CollectionAssert.AreEqual(new[] { "lock B1" }, emitted);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveJU_GroundUnitFramesAnd3DBracketsGuardWreckedHullAndReactorCold()
        {
            var rootGo = new UnityEngine.GameObject("WaveJU_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var arena = coord.ArenaStage;
                var frames = coord.Hud.UnitFrames;
                var brackets = coord.Hud.TacticalBrackets;
                brackets.ScreenProjectionOverrideForTests = _ => new UnityEngine.Vector3(960f, 540f, 50f);

                // 1. Reactor cold: locked hostile 3D bracket labels COLD (not HIT 82%)
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 235, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""off"", ""wreck"": false, ""speed_kph"": 0, ""heading_deg"": 0,
                    ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_percent"": 82,
                    ""contacts"": [
                        { ""designator"": ""B1"", ""party"": ""B"", ""class"": ""line_tank"", ""friendly"": false, ""relation"": ""hostile"", ""reads_dead"": false, ""cell"": [22, 24], ""range_m"": 160, ""bearing_deg"": 90, ""aspect"": ""front"", ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 82 }] }
                    ],
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 82 }
                    ]
                }"));
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                Assert.Greater(brackets.ActiveBracketCount, 0);
                string allTags = string.Empty;
                for (int bi = 0; bi < brackets.ActiveBracketCount; bi++)
                    allTags += brackets.GetActiveBracketTagSnapshot(bi) + "|";
                StringAssert.Contains("[B1] COLD", allTags);
                StringAssert.DoesNotContain("HIT 82%", allTags);

                // 2. Wrecked own ground hull: Player UnitFrame zeroes armor/heat & clears ECM/HOLD tags,
                //    Target UnitFrame shows HULL WRECKED, and 3D brackets suppress HIT % & offscreen threat chevrons
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 235, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"",
                    ""power"": ""online"", ""wreck"": true, ""speed_kph"": 28, ""heading_deg"": 0,
                    ""ecm"": ""on"", ""weapons_free"": false,
                    ""lock_designator"": ""B1"", ""lock_range_m"": 160, ""lock_percent"": 82,
                    ""sections"": [
                        { ""id"": ""hull"", ""condition"": ""scarred"", ""internals"": 60, ""internals_max"": 100, ""facets"": [
                            { ""id"": ""front"", ""armor"": 70, ""armor_max"": 100 },
                            { ""id"": ""left"", ""armor"": 80, ""armor_max"": 100 },
                            { ""id"": ""right"", ""armor"": 80, ""armor_max"": 100 },
                            { ""id"": ""rear"", ""armor"": 80, ""armor_max"": 100 }
                        ]}
                    ],
                    ""contacts"": [
                        { ""designator"": ""B1"", ""party"": ""B"", ""class"": ""line_tank"", ""friendly"": false, ""relation"": ""hostile"", ""reads_dead"": false, ""cell"": [22, 24], ""range_m"": 160, ""bearing_deg"": 90, ""aspect"": ""front"", ""odds"": [{ ""weapon"": ""cannon"", ""percent"": 82 }] }
                    ],
                    ""weapons"": [
                        { ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 10, ""rounds_max"": 20, ""percent"": 82 }
                    ]
                }"));
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.SimulatorArena);
                Assert.AreEqual("0 kph | SYSTEMS OFFLINE", frames.PlayerSubtitleText);
                Assert.AreEqual("ARMOR 0% [WRECK]", frames.PlayerBar1Text);
                Assert.AreEqual("HULL DESTROYED", frames.PlayerBar2Text);
                StringAssert.DoesNotContain("| ECM", frames.PlayerFooterText);
                StringAssert.DoesNotContain("| HOLD", frames.PlayerFooterText);
                Assert.AreEqual("HULL WRECKED", frames.TargetBarText);

                brackets.ScreenProjectionOverrideForTests = _ => new UnityEngine.Vector3(-200f, 540f, -10f);
                brackets.SyncBrackets(TacSimActiveStage.SimulatorArena, null);
                Assert.AreEqual(0, brackets.OffscreenThreatBracketCount, "Wrecked hull must suppress offscreen threat chevrons");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
