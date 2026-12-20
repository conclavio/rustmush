using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimComponentStudioViewCoverageTests
    {
        private static ContentStudioCatalog MakeCatalog()
        {
            var cat = ContentStudioCatalog.Empty();
            cat.Goods.Add(new StudioGoodEntry { Id = "carbon_ore", Label = "Carbon Ore", GoodClass = "trade", ReferenceMajor = 50 });
            cat.Goods.Add(new StudioGoodEntry { Id = "structural_alloys", Label = "Structural Alloys", GoodClass = "trade", ReferenceMajor = 400 });
            cat.Goods.Add(new StudioGoodEntry { Id = "industrial_parts", Label = "Industrial Parts", GoodClass = "trade", ReferenceMajor = 900 });
            cat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", Label = "Line Tank", IsShip = false });
            cat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.scout_mk1", Label = "Scout Mk1", IsShip = false });
            return cat;
        }

        [Test]
        public void ComponentView_RendersAndMutatesRulesPackWeaponsSensorsMountsFitsAmmoResolutionPowerAndCore()
        {
            var host = new GameObject("CompViewRulesHost");
            try
            {
                JsonNode lastCommitted = null;
                string lastReason = string.Empty;
                string lastSelected = string.Empty;
                var view = new TacSimComponentStudioView(
                    host.transform,
                    null,
                    (doc, reason) => { lastCommitted = doc; lastReason = reason; },
                    id => lastSelected = id);
                var catalog = MakeCatalog();

                // 1. Weapon + normalize + remove band
                var weaponDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.weapons"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.weapon.cannon_105"": {
                            ""kind"": ""weapon"",
                            ""def"": {
                                ""label"": ""105 mm cannon"",
                                ""cycle_ms"": 15000,
                                ""heat_per_shot"": 10,
                                ""bands"": [
                                    { ""max_range_cm"": 150000, ""dispersion_mrad"": 3 },
                                    { ""max_range_cm"": 250000, ""dispersion_mrad"": 6 }
                                ]
                            }
                        }
                    }
                }");
                view.Refresh(weaponDoc, "tacsim.weapon.cannon_105", catalog);
                Assert.IsNotNull(view.LastGroundWeaponAudit);
                Assert.Greater(view.ActiveBarCount, 0);
                view.TriggerAction(1);
                Assert.IsNotNull(lastCommitted);
                view.TriggerNormalizeGroundWeaponBounds();
                view.TriggerRemoveWeaponBand(1);
                Assert.AreEqual(1, lastCommitted["entries"]["tacsim.weapon.cannon_105"]["def"]["bands"].Count);

                // 2. Sensor + EW matrix + normalize
                var sensorDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.sensors"", ""version"": 1 },
                    ""entries"": {
                        ""tacsim.sensor.ecm_mk1"": {
                            ""kind"": ""sensor"",
                            ""def"": {
                                ""label"": ""Mk1 Jammer"",
                                ""jamming"": { ""radius_cells"": 6, ""attenuation_cost"": 25, ""signature_permille"": 150 }
                            }
                        }
                    }
                }");
                view.Refresh(sensorDoc, "tacsim.sensor.ecm_mk1", catalog);
                Assert.IsNotNull(view.LastSensorEwReport);
                Assert.AreEqual(52, view.LastSensorEwReport.BurnThroughTwoPodsRangeM);
                view.TriggerNormalizeSensorBounds();

                // 3. Space Mount + Ballistics + normalize
                var mountDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.mounts"", ""version"": 1 },
                    ""entries"": {
                        ""tacsim.space_mount.turret_laser"": {
                            ""kind"": ""space_mount"",
                            ""def"": {
                                ""label"": ""Turret Laser"",
                                ""family"": {
                                    ""laser"": {
                                        ""base_damage"": 30, ""falloff_half_m"": 25000, ""max_range_m"": 100000, ""defence_range_m"": 50000,
                                        ""heat_per_shot_permille"": 140,
                                        ""modes"": { ""offence"": { ""cycle_ms"": 5000 }, ""defence"": { ""cycle_ms"": 5000 } }
                                    }
                                }
                            }
                        }
                    }
                }");
                view.Refresh(mountDoc, "tacsim.space_mount.turret_laser", catalog);
                Assert.IsNotNull(view.LastSpaceMountBallistics);
                view.TriggerNormalizeSpaceMountBounds();

                // 4. Space Fit + repair + remove mount
                var fitDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.fits"", ""version"": 1 },
                    ""entries"": {
                        ""tacsim.space_fit.corvette"": {
                            ""kind"": ""space_fit"",
                            ""def"": {
                                ""label"": ""Corvette Fit"",
                                ""decoys"": 4,
                                ""mounts"": [
                                    { ""id"": ""pdc_1"", ""mount"": ""tacsim.space_mount.rotary_pd"", ""magazine"": 2000 },
                                    { ""id"": ""pdc_2"", ""mount"": ""tacsim.space_mount.rotary_pd"", ""magazine"": 2000 }
                                ]
                            }
                        }
                    }
                }");
                view.Refresh(fitDoc, "tacsim.space_fit.corvette", catalog);
                Assert.IsNotNull(view.LastSpaceFitAudit);
                view.TriggerAction(1);
                view.TriggerRepairSpaceFit();
                view.TriggerRemoveSpaceFitMount(1);
                Assert.AreEqual(1, lastCommitted["entries"]["tacsim.space_fit.corvette"]["def"]["mounts"].Count);

                // 5. Ammunition, Resolution, ComputeCore, PowerPlant
                var miscPack = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.misc"", ""version"": 1 },
                    ""entries"": {
                        ""ammo_he"": { ""kind"": ""ammunition"", ""def"": { ""label"": ""105 HE"", ""damage"": 120, ""blast_radius_cells"": 1 } },
                        ""res_stock"": { ""kind"": ""resolution"", ""def"": { ""label"": ""Stock"", ""p_min"": 10, ""p_max"": 950, ""hit_curve"": [[0,0],[1000,350],[16000,980]] } },
                        ""core_mk1"": { ""kind"": ""core"", ""def"": { ""label"": ""Doctrine Core"", ""class"": ""I"", ""ops_per_tick"": 1500, ""heat_per_tick"": 1 } },
                        ""plant_v1"": { ""kind"": ""plant"", ""def"": { ""label"": ""Vehicle Plant"", ""mass_kg"": 1800, ""states"": [""off"", ""idle"", ""active""] } }
                    }
                }");
                view.Refresh(miscPack, "ammo_he", catalog);
                Assert.IsNotNull(view.LastAmmunitionAnalysis);
                view.Refresh(miscPack, "res_stock", catalog);
                Assert.IsNotNull(view.LastResolutionAnalysis);
                view.TriggerNormalizeResolutionCurve();
                view.Refresh(miscPack, "core_mk1", catalog);
                Assert.IsNotNull(view.LastComputeCoreAnalysis);
                view.Refresh(miscPack, "plant_v1", catalog);
                Assert.IsNotNull(view.LastPowerPlantAnalysis);
                view.TriggerNormalizePowerPlant();
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentView_RendersAndRepairsGoodsWorkshopCabToolsResourcesEncountersRelayConductMindAndArena()
        {
            var host = new GameObject("CompViewShapesHost");
            try
            {
                JsonNode lastDoc = null;
                var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => lastDoc = doc);
                var catalog = MakeCatalog();

                // 1. Goods catalog
                var goodsDoc = JsonNode.Parse(@"{
                    ""version"": 10,
                    ""measures"": [{ ""id"": ""si.mass_kg"", ""unit"": ""kg"", ""word"": ""mass"" }],
                    ""goods"": [
                        { ""id"": ""metals"", ""label"": ""Metals"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 200 }
                    ]
                }");
                view.Refresh(goodsDoc, string.Empty, catalog);
                Assert.IsNotNull(view.LastGoodsAudit);
                Assert.AreEqual(0, view.LastGoodsAudit.ErrorCount);

                // 2. Workshop Tariff + clamp
                var tariffDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""tariff"": {
                        ""cost_per_structural_point_repair"": 100, ""duration_ic_per_structural_point_repair"": 36,
                        ""base_cost_reconstruct_section"": 80000, ""base_duration_ic_reconstruct_section"": 28800,
                        ""cost_repair_component"": 20000, ""duration_ic_repair_component"": 7200,
                        ""labor_cost_replace_component"": 60000, ""duration_ic_replace_component"": 14400,
                        ""cost_per_ammo_round"": 25, ""duration_ic_rearm_component"": 1800,
                        ""min_multiplier_permille"": 500, ""max_multiplier_permille"": 2500
                    }
                }");
                view.Refresh(tariffDoc, string.Empty, catalog);
                Assert.IsNotNull(view.LastWorkshopAudit);
                Assert.IsTrue(view.LastWorkshopAudit.ExceedsBayCeiling);
                view.TriggerClampWorkshopBayCeiling();
                Assert.IsFalse(TacSimWorkshopCabAuditModel.AuditWorkshopTariff(lastDoc).ExceedsBayCeiling);

                // 3. Cab Templates + repair
                var cabDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""templates"": {
                        ""armour_cab"": {
                            ""applies"": [""tacsim.unit.line_tank""],
                            ""logistics"": { ""berths"": 2, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 150 },
                            ""interior"": { ""space"": ""cab"", ""store"": ""locker"", ""rooms"": [{ ""id"": ""cab"" }, { ""id"": ""locker"" }] }
                        }
                    }
                }");
                view.Refresh(cabDoc, string.Empty, catalog);
                Assert.IsNotNull(view.LastCabTemplatesAudit);
                view.TriggerRepairCabTemplates();
                Assert.GreaterOrEqual(lastDoc["templates"]["armour_cab"]["logistics"].Int("payload_ceiling_kg", 0), 200);

                // 4. Mining tool + normalize
                var toolDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""id"": ""tacsim.tool.battery_mk1"",
                    ""role"": { ""battery"": { ""capacity_cu"": 100000, ""bay_recharge_cu_per_ic_hour"": 50000, ""drive_cu_per_nominal_cell"": 15, ""reserve_permille"": 50 } }
                }");
                view.Refresh(toolDoc, string.Empty, catalog);
                Assert.IsNotNull(view.LastToolSortieAudit);
                view.TriggerNormalizeToolParams();

                // 5. Resources table + normalize
                var resDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""resources"": [{ ""id"": ""metal_ore"", ""code"": ""m"", ""label"": ""Metal Ore"", ""base_yield_kg"": 1000 }]
                }");
                view.Refresh(resDoc, string.Empty, catalog);
                Assert.IsNotNull(view.LastResourceAudit);
                view.TriggerNormalizeResourceCodes();

                // 6. Raiders table + duplicate/mutate/remove/repair
                var raidersDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""raiders"": [
                        { ""id"": ""belt_skiff"", ""label"": ""Belt Skiff"", ""units"": [{ ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Skiff-1"" }] }
                    ]
                }");
                view.Refresh(raidersDoc, string.Empty, catalog);
                Assert.IsNotNull(view.LastRaidersReport);
                string dupParty = view.TriggerDuplicateRaiderParty(0);
                Assert.IsFalse(string.IsNullOrEmpty(dupParty));
                view.Refresh(lastDoc, string.Empty, catalog);
                view.TriggerMutateRaiderUnits(0, true, "tacsim.unit.scout_mk1", "Skiff-2");
                view.Refresh(lastDoc, string.Empty, catalog);
                Assert.IsTrue(view.TriggerRemoveRaiderParty(1));
                view.TriggerRepairRaiders();

                // 7. Proving Scenarios + duplicate/mutate/remove/repair
                var scenDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""chassis"": { ""tank"": ""tacsim.unit.line_tank"" },
                    ""scenarios"": [
                        {
                            ""id"": ""duel_1"", ""label"": ""Tank Duel"", ""arena"": ""tacsim.arena.proving"",
                            ""red"": [{ ""unit"": ""tacsim.unit.line_tank"", ""x"": 10, ""y"": 10 }],
                            ""blue"": [{ ""unit"": ""tacsim.unit.line_tank"", ""x"": 50, ""y"": 50 }]
                        }
                    ]
                }");
                view.Refresh(scenDoc, string.Empty, catalog);
                Assert.IsNotNull(view.LastScenariosReport);
                string dupScen = view.TriggerDuplicateProvingScenario(0);
                Assert.IsFalse(string.IsNullOrEmpty(dupScen));
                view.Refresh(lastDoc, string.Empty, catalog);
                view.TriggerMutateScenarioSpawn(0, "red", true, 12, 14);
                view.Refresh(lastDoc, string.Empty, catalog);
                Assert.IsTrue(view.TriggerRemoveProvingScenario(1));
                view.TriggerRepairProvingScenarios();

                // 8. Picket cast + align
                var picketDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""corvette"": { ""name"": ""Cutlass"", ""unit"": ""tacsim.unit.corvette"", ""x_km"": 0, ""y_km"": 0 },
                    ""raider"": { ""name"": ""Skiff"", ""unit"": ""tacsim.unit.raider_heavy"", ""x_km"": 80, ""y_km"": 0 }
                }");
                view.Refresh(picketDoc, string.Empty, catalog);
                Assert.IsNotNull(view.LastPicketReport);
                view.TriggerAlignPicketIntercept();

                // 9. Relay service + governments + repair
                var relaySvc = JsonNode.Parse(@"{
                    ""policy"": { ""version"": 1, ""bytes_per_unit"": 128, ""short_message_bytes"": 1024, ""burst_units"": 8, ""standard_delay_s"": 60, ""deferred_min_s"": 7200, ""window_period_s"": 86400, ""window_start_s"": 0, ""window_duration_s"": 3600, ""aging_s"": 300 },
                    ""retail"": { ""version"": 1, ""standard_minor"": 500, ""priority_minor"": 500, ""quote_secs"": 600, ""reservation_secs"": 86400 },
                    ""billing"": { ""tariff"": { ""version"": 1, ""period_secs"": 86400, ""standard_minor"": 2500, ""priority_minor"": 10000, ""sovereign_minor"": 50000, ""quote_secs"": 600 }, ""governments"": [{ ""port"": ""luna_port"", ""institution"": ""orbital_access"", ""government"": ""Concord"" }] }
                }");
                view.Refresh(relaySvc, string.Empty, catalog);
                Assert.IsNotNull(view.LastRelayServiceReport);
                Assert.IsNotNull(view.LastRelayServiceAudit);
                view.TriggerAddRelayGovernment("ceres_port", "Freeport", "registry");
                view.Refresh(lastDoc, string.Empty, catalog);
                view.TriggerRemoveRelayGovernment(1);
                view.Refresh(lastDoc, string.Empty, catalog);
                Assert.Greater(view.TriggerRepairRelayServiceSla(), 0);

                // 10. Proving conduct + cases + repair
                var conductDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""cases"": [""live_fire""],
                    ""escort_cases"": [""live_fire""],
                    ""transit_cases"": [""live_fire""]
                }");
                view.Refresh(conductDoc, string.Empty, catalog);
                Assert.IsNotNull(view.LastProvingConductReport);
                view.TriggerAddConductCase("evasion");
                view.Refresh(lastDoc, string.Empty, catalog);
                view.TriggerToggleConductRoleCase("escort_cases", "evasion");
                view.Refresh(lastDoc, string.Empty, catalog);
                view.TriggerRemoveConductCase("evasion");
                view.TriggerRepairProvingConduct();

                // 11. Mind Envelope + presets + clamp, and Doctrine Manifest + repair
                var envDoc = JsonNode.Parse(@"{
                    ""schema"": { ""sections"": [{ ""id"": ""c"", ""label"": ""Conduct"", ""station"": ""helm"", ""fields"": [{ ""id"": ""leash"", ""label"": ""Leash"", ""widget"": { ""kind"": ""slider"", ""min"": 50, ""max"": 400, ""step"": 50, ""default"": 150, ""scale"": 1, ""unit"": ""m"" } }] }] },
                    ""profiles"": { ""Escort"": { ""leash"": 999 }, ""Transit"": { ""leash"": 150 } },
                    ""declared_class"": ""II""
                }");
                view.Refresh(envDoc, string.Empty, catalog);
                Assert.IsNotNull(view.LastMindEnvelopeReport);
                Assert.Greater(view.TriggerClampAndSyncEnvelope(), 0);
                view.Refresh(lastDoc, string.Empty, catalog);
                view.TriggerAddEnvelopePreset("Picket");
                view.Refresh(lastDoc, string.Empty, catalog);
                string dupPre = view.TriggerDuplicateEnvelopePreset("Escort");
                Assert.IsFalse(string.IsNullOrEmpty(dupPre));
                view.Refresh(lastDoc, string.Empty, catalog);
                Assert.IsTrue(view.TriggerRemoveEnvelopePreset(dupPre));

                var manDoc = JsonNode.Parse(@"{
                    ""name"": ""Bad Doctrine"",
                    ""content_id"": ""house.bad"",
                    ""declared_class"": ""I"",
                    ""ops_ceiling"": 4500,
                    ""source_sha256"": ""AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"",
                    ""functions"": [""patrol""]
                }");
                view.Refresh(manDoc, string.Empty, catalog);
                Assert.IsNotNull(view.LastDoctrineManifestReport);
                Assert.Greater(view.TriggerRepairDoctrineManifest(), 0);

                // 12. Arena pack + key spots + waypoints + hold modes + spawns + heal
                var arenaDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.arena.test"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.arena.test"": {
                            ""kind"": ""arena"",
                            ""def"": {
                                ""label"": ""Test Arena"",
                                ""cols"": 64, ""rows"": 64,
                                ""key_spots"": { ""alpha"": { ""x"": 32, ""y"": 32 } },
                                ""waypoints"": [{ ""id"": ""wp_1"", ""x"": 16, ""y"": 16, ""neighbors"": [] }],
                                ""hold_modes"": [{ ""spot"": ""alpha"", ""radius_cells"": 4, ""hold_ms"": 60000 }],
                                ""spawns"": { ""red"": [{ ""id"": ""r1"", ""unit"": ""tacsim.unit.line_tank"", ""x"": 8, ""y"": 8 }], ""blue"": [{ ""id"": ""b1"", ""unit"": ""tacsim.unit.line_tank"", ""x"": 56, ""y"": 56 }] }
                            }
                        }
                    }
                }");
                view.Refresh(arenaDoc, "tacsim.arena.test", catalog);
                Assert.IsNotNull(view.LastArenaReport);
                view.TriggerAddArenaKeySpot("bravo", 20, 40);
                view.Refresh(lastDoc, "tacsim.arena.test", catalog);
                view.TriggerMoveArenaKeySpot("bravo", 24, 42);
                view.Refresh(lastDoc, "tacsim.arena.test", catalog);
                view.TriggerAddArenaWaypoint("wp_2", 48, 48, "wp_1");
                view.Refresh(lastDoc, "tacsim.arena.test", catalog);
                view.TriggerToggleArenaWaypointEdge("wp_1", "wp_2");
                view.Refresh(lastDoc, "tacsim.arena.test", catalog);
                view.TriggerAddArenaHoldMode("bravo", 5, 90000);
                view.Refresh(lastDoc, "tacsim.arena.test", catalog);
                view.TriggerUpdateArenaHoldMode(0, "alpha", 6, 120000);
                view.Refresh(lastDoc, "tacsim.arena.test", catalog);
                view.TriggerAddArenaTankSpawn("red", "tacsim.unit.scout_mk1");
                view.Refresh(lastDoc, "tacsim.arena.test", catalog);
                view.TriggerRemoveArenaHoldMode(1);
                view.Refresh(lastDoc, "tacsim.arena.test", catalog);
                view.TriggerRemoveArenaWaypoint("wp_2");
                view.Refresh(lastDoc, "tacsim.arena.test", catalog);
                view.TriggerRemoveArenaKeySpot("bravo");
                view.Refresh(lastDoc, "tacsim.arena.test", catalog);
                view.TriggerHealArenaGraphAndSpawns();
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentView_WeaponRolePresetsAndHitCurveComparison_MatchWebParity()
        {
            var host = new GameObject("CompViewWeaponCompareHost");
            try
            {
                JsonNode lastDoc = null;
                var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => lastDoc = doc);
                var catalog = MakeCatalog();
                var weaponDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.weapon.proto"", ""kind"": ""rules"", ""version"": 1, ""requires"": [], ""digest"": ""0000000000000000000000000000000000000000000000000000000000000000"" },
                    ""entries"": {
                        ""tacsim.weapon.proto"": { ""kind"": ""weapon"", ""def"": {
                            ""label"": ""Proto Cannon"", ""ammunition"": ""tacsim.ammo.slug"",
                            ""delivery"": ""direct"", ""cycle_ms"": 10000, ""burst_rounds"": 1, ""muzzle_speed_cms"": 120000, ""heat_per_shot"": 12,
                            ""bands"": [{ ""max_range_cm"": 120000, ""dispersion_mrad"": 4 }]
                        } }
                    }
                }");

                view.Refresh(weaponDoc, "tacsim.weapon.proto", catalog);
                Assert.IsNotNull(view.LastWeaponComparison);
                Assert.AreEqual(8, view.LastWeaponComparison.Samples.Count);
                StringAssert.Contains("Compare vs 105 mm Cannon (Doc 49)", view.TelemetryText);

                Assert.IsTrue(view.TriggerApplyWeaponPreset("sniper_rail"));
                Assert.IsNotNull(lastDoc);
                var railDef = lastDoc["entries"]["tacsim.weapon.proto"]["def"];
                Assert.AreEqual("Proto Cannon", railDef.Str("label", ""));
                Assert.AreEqual("tacsim.ammo.slug", railDef.Str("ammunition", ""));
                Assert.AreEqual(15000L, railDef.Long("cycle_ms", 0));
                Assert.AreEqual(28L, railDef.Long("heat_per_shot", 0));

                view.Refresh(lastDoc, "tacsim.weapon.proto", catalog);
                view.SetCompareWeaponTarget("tacsim.weapon.laser_mk1", 18.0);
                Assert.AreEqual(3200, view.LastWeaponComparison.LeftMaxRangeM);
                Assert.AreEqual(2400, view.LastWeaponComparison.RightMaxRangeM);
                Assert.GreaterOrEqual(view.LastWeaponComparison.LeftHit1000, 90);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentView_RaiderCampaignEscalationCurveAndAutoTuner_MatchWebParity()
        {
            var host = new GameObject("CompViewRaiderCurveHost");
            try
            {
                JsonNode lastDoc = null;
                var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => lastDoc = doc);
                var catalog = MakeCatalog();
                var raidersDoc = JsonNode.Parse(@"{
                    ""schema"": 5,
                    ""raiders"": [
                        {
                            ""id"": ""raider_heavy"", ""label"": ""Bastion Spearhead"", ""leader"": ""Vex Korin"", ""organization"": ""Red Bastion Reavers"",
                            ""resolve_permille"": 800, ""site"": ""ahuna_port"",
                            ""carrier"": { ""unit"": ""tacsim.unit.dray"", ""name"": ""Bastion Barge"", ""cell"": [32, 0], ""heading_mdeg"": 90000, ""ramp"": [35, 0] },
                            ""units"": [
                                { ""unit"": ""tacsim.unit.heavy_mk1"", ""name"": ""Bastion One"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.heavy_mk1"", ""name"": ""Bastion Two"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Escort One"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Escort Two"", ""heading_mdeg"": 90000 }
                            ],
                            ""director"": { ""presence_flights"": 2, ""ore_kg"": 1000, ""cooldown_ic_s"": 1800, ""threat"": 2 }
                        },
                        {
                            ""id"": ""raider_scout"", ""label"": ""Outrider Probe"", ""leader"": ""Dario Kest"", ""organization"": ""Belt Outriders"",
                            ""resolve_permille"": 400, ""site"": ""ahuna_port"",
                            ""carrier"": { ""unit"": ""tacsim.unit.dray"", ""name"": ""Outrider Skiff"", ""cell"": [24, 0], ""heading_mdeg"": 90000, ""ramp"": [27, 0] },
                            ""units"": [
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Scout One"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Scout Two"", ""heading_mdeg"": 90000 }
                            ],
                            ""director"": { ""presence_flights"": 1, ""ore_kg"": 500, ""cooldown_ic_s"": 28800, ""threat"": 2 }
                        },
                        {
                            ""id"": ""raider_mid"", ""label"": ""Picket Lance"", ""leader"": ""Sora Lind"", ""organization"": ""Iron Picket Guild"",
                            ""resolve_permille"": 500, ""site"": ""ahuna_port"",
                            ""carrier"": { ""unit"": ""tacsim.unit.dray"", ""name"": ""Picket Barge"", ""cell"": [28, 4], ""heading_mdeg"": 90000, ""ramp"": [31, 4] },
                            ""units"": [
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Picket One"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Picket Two"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.heavy_mk1"", ""name"": ""Picket Hammer"", ""heading_mdeg"": 90000 }
                            ],
                            ""director"": { ""presence_flights"": 2, ""ore_kg"": 1000, ""cooldown_ic_s"": 36000, ""threat"": 3 }
                        }
                    ]
                }");

                view.Refresh(raidersDoc, "raider_heavy", catalog);
                Assert.IsNotNull(view.LastRaiderCampaignCurve);
                Assert.AreEqual(48, view.LastRaiderCampaignCurve.CampaignCurveScore);
                Assert.AreEqual("D", view.LastRaiderCampaignCurve.CurveGrade);
                Assert.AreEqual(1, view.LastRaiderCampaignCurve.InvertedGateCount);

                Assert.AreEqual(3, view.TriggerAutoTuneRaiderEscalation());
                Assert.IsNotNull(lastDoc);
                view.Refresh(lastDoc, "raider_heavy", catalog);
                Assert.AreEqual(100, view.LastRaiderCampaignCurve.CampaignCurveScore);
                Assert.AreEqual("A", view.LastRaiderCampaignCurve.CurveGrade);
                Assert.AreEqual(0, view.LastRaiderCampaignCurve.Findings.Count);
                Assert.AreEqual(0, view.TriggerAutoTuneRaiderEscalation());
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentView_MindScriptCallGraphAndPruner_WorksEndToEnd()
        {
            var host = new GameObject("CompViewMindCallGraphHost");
            try
            {
                JsonNode lastDoc = null;
                var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => lastDoc = doc);
                var mindDoc = JsonNode.NewObject();
                mindDoc["kind"] = JsonNode.FromString("mind_script");
                mindDoc["repo_path"] = JsonNode.FromString("minds/hygiene.rhai");
                mindDoc["source"] = JsonNode.FromString(
                    "fn helper_live(v) { return best_hostile(v); }\n" +
                    "fn dead_legacy(v) { return range_to(v, 0); }\n" +
                    "fn dead_chain(v) { return dead_legacy(v); }\n" +
                    "fn think(v, c) { let f = helper_live(v); if f != () { lock(f.id); } hold(); }");

                view.Refresh(mindDoc, "minds/hygiene.rhai", MakeCatalog());
                Assert.IsNotNull(view.LastMindCallGraphAudit);
                Assert.AreEqual(2, view.LastMindCallGraphAudit.DeadFunctions.Count);
                Assert.AreEqual(80, view.LastMindCallGraphAudit.QualityScore);

                Assert.AreEqual(2, view.TriggerPruneDeadMindFunctions());
                Assert.IsNotNull(lastDoc);
                view.Refresh(lastDoc, "minds/hygiene.rhai", MakeCatalog());
                Assert.AreEqual(0, view.LastMindCallGraphAudit.DeadFunctions.Count);
                Assert.AreEqual(100, view.LastMindCallGraphAudit.QualityScore);
                Assert.AreEqual("A", view.LastMindCallGraphAudit.QualityGrade);
                Assert.AreEqual(0, view.TriggerPruneDeadMindFunctions());
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentView_GroundWeaponThermalEnvelopeAndAutoTuner_WorksEndToEnd()
        {
            var host = new GameObject("CompViewWeaponThermalHost");
            try
            {
                JsonNode lastDoc = null;
                var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => lastDoc = doc);
                var weaponDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.hot_laser"", ""version"": 1 },
                    ""entries"": {
                        ""tacsim.weapon.hot_laser"": {
                            ""kind"": ""weapon"",
                            ""def"": {
                                ""label"": ""Hot Pulse Laser"",
                                ""delivery"": ""beam"",
                                ""cycle_ms"": 5000,
                                ""burst_rounds"": 1,
                                ""muzzle_speed_cms"": 0,
                                ""heat_per_shot"": 20,
                                ""ammunition"": ""tacsim.ammunition.laser_charge"",
                                ""bands"": [
                                    { ""max_range_cm"": 120000, ""dispersion_mrad"": 2 },
                                    { ""max_range_cm"": 240000, ""dispersion_mrad"": 4 }
                                ]
                            }
                        }
                    }
                }");

                view.Refresh(weaponDoc, "tacsim.weapon.hot_laser", MakeCatalog());
                Assert.IsNotNull(view.LastWeaponThermalEnvelope);
                Assert.AreEqual(66.7, view.LastWeaponThermalEnvelope.ThermalDutyCyclePct, 0.01);
                Assert.AreEqual(4, view.LastWeaponThermalEnvelope.OverheatLockoutsPerMin);
                Assert.AreEqual("tacsim.weapon.laser_mk1", view.LastWeaponThermalEnvelope.ClosestBenchmarkId);
                Assert.IsTrue(view.LastWeaponThermalEnvelope.NeedsThermalTuning);

                var res = view.TriggerAutoTuneWeaponThermal("preserve_cadence");
                Assert.IsTrue(res.Tuned);
                Assert.AreEqual(10, res.NextHeatPerShot);
                Assert.AreEqual(100.0, res.DutyCycleAfterPct, 0.01);
                Assert.IsNotNull(lastDoc);

                view.Refresh(lastDoc, "tacsim.weapon.hot_laser", MakeCatalog());
                Assert.AreEqual(100.0, view.LastWeaponThermalEnvelope.ThermalDutyCyclePct, 0.01);
                Assert.AreEqual(0, view.LastWeaponThermalEnvelope.OverheatLockoutsPerMin);
                Assert.AreEqual(100, view.LastWeaponThermalEnvelope.BalanceScore);
                Assert.IsFalse(view.TriggerAutoTuneWeaponThermal("preserve_cadence").Tuned);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentView_GoodsValueChainAndPriceNormalizer_WorksEndToEnd()
        {
            var host = new GameObject("CompViewGoodsValueChainHost");
            try
            {
                JsonNode lastDoc = null;
                var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => lastDoc = doc);
                var goodsDoc = JsonNode.Parse(@"{
                    ""version"": 10,
                    ""measures"": [
                        { ""id"": ""si.mass_kg"", ""unit"": ""kg"", ""word"": ""mass"" },
                        { ""id"": ""si.volume_l"", ""unit"": ""L"", ""word"": ""volume"" }
                    ],
                    ""goods"": [
                        { ""id"": ""metal_ore"", ""label"": ""Metal Ore"", ""family"": ""metals"", ""class"": ""trade"", ""stowage"": ""stow.ore"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 500 }, ""reference_major"": 70 },
                        { ""id"": ""metals"", ""label"": ""Metals"", ""family"": ""metals"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 60 },
                        { ""id"": ""rare_ingot"", ""label"": ""Rare Ingot"", ""family"": ""exotics"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 300 }, ""reference_major"": 4000 }
                    ]
                }");

                view.Refresh(goodsDoc, "metals", MakeCatalog());
                Assert.IsNotNull(view.LastGoodsValueChain);
                Assert.AreEqual(1, view.LastGoodsValueChain.InvertedLinkCount);
                Assert.AreEqual(1, view.LastGoodsValueChain.HoldOutlierCount);
                Assert.AreEqual(63, view.LastGoodsValueChain.ValueChainScore);

                var res = view.TriggerNormalizeGoodsPriceTiers();
                Assert.AreEqual(2, res.AdjustedCount);
                Assert.AreEqual(100, res.ScoreAfter);
                Assert.IsNotNull(lastDoc);

                view.Refresh(lastDoc, "metals", MakeCatalog());
                Assert.AreEqual(0, view.LastGoodsValueChain.InvertedLinkCount);
                Assert.AreEqual(0, view.LastGoodsValueChain.HoldOutlierCount);
                Assert.AreEqual(100, view.LastGoodsValueChain.ValueChainScore);
                Assert.AreEqual("A", view.LastGoodsValueChain.ValueChainGrade);
                Assert.AreEqual(0, view.TriggerNormalizeGoodsPriceTiers().AdjustedCount);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
