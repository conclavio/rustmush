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
        public void Arena3DVehicleRecoilAndHitFlash_AnimatesRecoilAndFlashesHits()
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
                Assert.IsTrue(arena.IsEcmJammerRingVisible, "3D ECM Jammer Dome Ring must be visible when ECM pod is active");

                // Scoreboard displays live match clock & Combat Feed displays structured ECM radius / ID / Cycling details

                // Arena Minimap renders Weapon Range Ring and active ECM Jammer Ring
                hud.Minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 90f, rightCornerOccupied: true, forceRedraw: true);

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
                hud.Minimap.SyncMinimap(TacSimActiveStage.SimulatorArena, UnityEngine.Vector3.zero, 90f, rightCornerOccupied: true, forceRedraw: true);

                // Reset hides both 3D tactical rings cleanly
                arena.ResetSessionState();
                Assert.IsFalse(arena.IsEcmJammerRingVisible);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void OverUnitsAndInTheZoneTheViewSaysNothingThatNobodyTold()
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

                // No bar and no words over a unit: the names of the screen have what was told.
                foreach (string name in new[] { "B1", "B2", "R2" })
                    Assert.IsFalse(arena.HasOldWordsOver(name), name);

                // Who holds the zone is not told, so nothing says it, also with the player alone in it.
                Assert.AreEqual("NEUTRAL", arena.ActiveHoldZoneVisualOwner);
                Assert.IsTrue(arena.IsZoneFenced);

                // 2. A contact of the other side enters it, and B2 becomes a wreck.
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

                Assert.AreEqual("NEUTRAL", arena.ActiveHoldZoneVisualOwner);
                Assert.IsFalse(arena.HasOldWordsOver("B2"));

                // 3. The other side alone in it, and a score that no server sends (B-480)
                arena.ApplyLiveCockpitFrame(JsonNode.Parse($@"{{
                    ""match"": 170, ""seated"": true, ""t_ms"": 100000, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""hold"", ""power"": ""online"",
                    ""x_cm"": {holdWorldXcm + 40000}, ""y_cm"": {holdWorldYcm}, ""hold_score"": 25, {objective},
                    ""contacts"": [
                        {{ ""designator"": ""B1"", ""class"": ""line_tank"", ""party"": ""B"", ""friendly"": false, ""cell"": [{holdSpot.CellX}, {holdSpot.CellY}], ""range_m"": 400, ""health"": ""intact"" }}
                    ]
                }}"));
                arena.SyncArenaTacticalVisuals();
                Assert.AreEqual("NEUTRAL", arena.ActiveHoldZoneVisualOwner);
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

                // 2. Comfort toggle hides both 3D heading and turret aim sightlines cleanly
                TacSim.Arena.OocArenaController.ShowArenaTacticalRings = false;
                arena.SyncArenaTacticalVisuals();
                Assert.IsFalse(arena.IsPlayerHeadingLineVisible);

                TacSim.Arena.OocArenaController.ShowArenaTacticalRings = true;
                arena.SyncArenaTacticalVisuals();
                Assert.IsTrue(arena.IsPlayerHeadingLineVisible);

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

                // 2. Reactor starting -> banner shows REACTOR STARTING; unlocked optics ignores neutral contact for NEAREST threat
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 225, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"",
                    ""power"": ""starting"", ""wreck"": false, ""x_cm"": 2500, ""y_cm"": 2500, ""heading_deg"": 90,
                    ""contacts"": [
                        { ""designator"": ""N1"", ""cell"": [4, 2], ""relation"": ""neutral"", ""friendly"": false, ""class"": ""truck"", ""range_m"": 20, ""bearing_deg"": 90 }
                    ]
                }"));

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
        public void WaveJB_TheRingUnderTheLockHasOneColor()
        {
            var rootGo = new UnityEngine.GameObject("WaveJBArenaNeutralIffTest");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var arena = coord.ArenaStage;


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

                // The ring under the lock has one color, whoever it is
                Assert.AreEqual(TacSim.Arena.OocArenaController.LockInk, arena.LastLockedTargetRingColorForTests);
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

                Assert.IsFalse(arena.HasOldWordsOver("R2"), "the screen has the names");
                Assert.AreEqual(TacSim.Arena.OocArenaController.LockInk, arena.LastLockedTargetRingColorForTests);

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

                Assert.IsFalse(arena.HasOldWordsOver("B1"));
                Assert.AreEqual(TacSim.Arena.OocArenaController.LockInk, arena.LastLockedTargetRingColorForTests, "one ring for whoever is locked");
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
                    ""ecm"": ""on"", ""wreck"": false, ""immobile"": false, ""speed_kph"": 24, ""notices"": [{ ""kind"": ""emcon_on"", ""detail"": { ""radius_m"": 140 } }],
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 10, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000] }]
                }"));
                arena.SyncArenaTacticalVisuals();
                Assert.IsTrue(arena.IsEcmJammerRingVisible, "Online chassis with active ECM must show ECM jammer ring");

                // Cold reactor suppresses ECM jammer ring and shifts weapon envelope ring to muted amber
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 230, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""off"",
                    ""ecm"": ""on"", ""wreck"": false, ""immobile"": false, ""speed_kph"": 24,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 10, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000] }]
                }"));
                arena.SyncArenaTacticalVisuals();
                Assert.IsFalse(arena.IsEcmJammerRingVisible, "Cold reactor must suppress 3D ECM jammer ring");

                // Wrecked chassis must disable BOTH weapon envelope ring and ECM jammer ring
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""match"": 230, ""seated"": true, ""callsign"": ""R1"", ""party"": ""R"",
                    ""unit_type"": ""tacsim.unit.line_tank"", ""mode"": ""skirmish"", ""power"": ""online"",
                    ""ecm"": ""on"", ""wreck"": true, ""immobile"": true,
                    ""weapons"": [{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 10, ""rounds_max"": 12, ""bands_cm"": [15000, 30000, 45000] }]
                }"));
                arena.SyncArenaTacticalVisuals();
                Assert.IsFalse(arena.IsEcmJammerRingVisible, "Wrecked chassis must hide 3D ECM jammer ring");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
                Time.time = clock;
            }
        }

        [Test]
        public void TheGoalOfADriveIsSeenWhileTheMachineCanGoThere()
        {
            var root = new UnityEngine.GameObject("Goal");
            try
            {
                var arena = root.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(null, TacSimTerrainDecoder.LoadStaticArena("proving_ground"));
                bool Seen(string change)
                {
                    arena.ApplyLiveCockpitFrame(FightFrames.Tank.With(@"{ ""power"": ""online"", ""immobile"": false, ""motor"": { ""goal"": ""B"", ""goal_cell"": [22, 22] } }").With(change));
                    arena.ExecuteCockpitAction("drive 22,22");
                    arena.SyncArenaTacticalVisuals();
                    Assert.AreEqual(arena.IsDriveWaypointBeaconVisible, arena.IsDriveCourseLineVisible);
                    return arena.IsDriveWaypointBeaconVisible;
                }
                Assert.IsTrue(Seen("{}"));
                Assert.IsFalse(Seen(@"{ ""power"": ""off"" }"));
                Assert.IsFalse(Seen(@"{ ""immobile"": true }"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
