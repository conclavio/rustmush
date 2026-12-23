using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimUnitDesignerTests
    {
        private static JsonNode SampleDrayDoc()
        {
            return JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.dray"", ""version"": 5, ""kind"": ""rules_definition"", ""requires"": [] },
                ""entries"": {
                    ""tacsim.unit.dray"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Dray-class bulk hauler"",
                            ""class"": ""hauler"",
                            ""sections"": [
                                { ""id"": ""hull"", ""facets"": [{ ""id"": ""front"", ""armor"": 120 }, { ""id"": ""rear"", ""armor"": 60 }], ""internals"": 600, ""consequences"": [{ ""kind"": ""destroy_unit"" }] },
                                { ""id"": ""hold"", ""facets"": [{ ""id"": ""left"", ""armor"": 60 }, { ""id"": ""right"", ""armor"": 60 }], ""internals"": 400, ""consequences"": [{ ""kind"": ""slow"" }] }
                            ],
                            ""components"": [
                                { ""id"": ""power"", ""section"": ""hull"", ""role"": { ""kind"": ""power"", ""plant"": ""tacsim.plant.hauler_mk1"" } }
                            ],
                            ""mobility"": { ""tracked"": { ""max_speed_cms"": 0, ""accel_cms2"": 100, ""brake_cms2"": 200, ""turn_rate_mdeg_s"": 1000 } },
                            ""facets"": [
                                { ""band"": ""front"", ""sections"": [{ ""section"": ""hull"", ""weight"": 100 }] },
                                { ""band"": ""rear"", ""sections"": [{ ""section"": ""hull"", ""weight"": 100 }] }
                            ],
                            ""silhouettes"": [
                                { ""band"": ""front"", ""width_cm"": 1800, ""height_cm"": 1600 },
                                { ""band"": ""rear"", ""width_cm"": 1800, ""height_cm"": 1600 }
                            ],
                            ""sensor_height_cm"": 1500,
                            ""logistics"": {
                                ""dry_mass_t"": 240,
                                ""berths"": 2,
                                ""payload_ceiling_kg"": 181000,
                                ""stowage"": {
                                    ""propellant"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 80000 } }
                                },
                                ""drive"": { ""class"": ""coast_hauler"", ""law"": { ""flip"": { ""accel_mg"": 1000, ""exhaust_kms"": 26833, ""landing_accel_mg"": 50 } } }
                            },
                            ""interior"": {
                                ""space"": ""airlock"",
                                ""store"": ""stowage"",
                                ""rooms"": [
                                    { ""id"": ""airlock"", ""name"": ""Airlock"", ""kind"": ""walkable"", ""short_desc"": ""Lock."" },
                                    { ""id"": ""bridge"", ""name"": ""Bridge"", ""kind"": ""walkable"", ""short_desc"": ""Bridge."" },
                                    { ""id"": ""stowage"", ""name"": ""Stowage"", ""kind"": ""store"", ""short_desc"": ""Hold."" }
                                ],
                                ""exits"": [{ ""from"": ""airlock"", ""to"": ""bridge"", ""names"": [""Bridge <U>;u"", ""Airlock <D>;d""] }]
                            }
                        }
                    }
                }
            }");
        }

        [Test]
        public void UnitDesignerModel_ComputesTsiolkovskyPhysicsValidatesAndMutates()
        {
            var doc = SampleDrayDoc();
            var model = TacSimUnitDesignerModel.Parse(doc);
            Assert.IsNotNull(model);
            Assert.IsTrue(model.IsShip);
            Assert.AreEqual(300, model.TotalArmor);
            Assert.AreEqual(1000, model.TotalInternals);
            Assert.AreEqual(0, TacSimUnitDesignerModel.Validate(model).Count);

            var perf = TacSimUnitDesignerModel.ComputeShipPerformance(model);
            Assert.IsTrue(perf.HasDrive);
            Assert.Greater(perf.LoadedDeltaVKms, 5000.0);
            Assert.IsTrue(perf.CeresStickneyDays.HasValue);
            Assert.AreEqual(3.3, System.Math.Round(perf.CeresStickneyDays.Value, 1));

            doc = TacSimUnitDesignerModel.AdjustSectionArmor(doc, "hull", 20);
            doc = TacSimUnitDesignerModel.AddComponent(doc, "dorsal_laser", "hull", "weapon", "tacsim.weapon.laser_mk1");
            doc = TacSimUnitDesignerModel.UpdateShipDrive(doc, 260.0, 2000.0, null);
            doc = TacSimUnitDesignerModel.AddInteriorRoom(doc, "Medbay", "bridge", out string roomId);
            Assert.AreEqual("medbay", roomId);

            var updated = TacSimUnitDesignerModel.Parse(doc);
            Assert.AreEqual(340, updated.TotalArmor);
            Assert.AreEqual(2, updated.Components.Count);
            Assert.AreEqual(2000.0, updated.AccelMg);
            Assert.AreEqual(4, updated.InteriorRooms.Count);
            Assert.AreEqual(0, TacSimUnitDesignerModel.Validate(updated).Count);
        }

        [Test]
        public void UnitDesignerModel_ValidatesFacetsDeduplicatesIdsAndSupportsFullMutatorParity()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.dray"", ""version"": 5, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.unit.dray"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Dray"", ""class"": ""hauler"",
                            ""heat_max"": 0, ""heat_dissipation_per_s"": 0,
                            ""sections"": [{ ""id"": ""hull"", ""facets"": [{ ""id"": ""front"", ""armor"": 120 }], ""internals"": 400 }],
                            ""components"": [{ ""id"": ""power"", ""section"": ""hull"", ""role"": { ""kind"": ""power"", ""plant"": ""tacsim.plant.hauler_mk1"" } }],
                            ""mobility"": { ""tracked"": { ""max_speed_cms"": 100, ""accel_cms2"": 50, ""brake_cms2"": 50, ""turn_rate_mdeg_s"": 500 } },
                            ""facets"": [{ ""band"": ""front"", ""sections"": [{ ""section"": ""hull"", ""weight"": 70 }, { ""section"": ""ghost"", ""weight"": 10 }] }],
                            ""silhouettes"": [{ ""band"": ""front"", ""width_cm"": 1800, ""height_cm"": 1600 }],
                            ""logistics"": { ""dry_mass_t"": 240, ""stowage"": { ""propellant"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 80000 } } } },
                            ""interior"": {
                                ""space"": ""airlock"",
                                ""rooms"": [
                                    { ""id"": ""airlock"", ""name"": ""Airlock"", ""kind"": ""walkable"" },
                                    { ""id"": ""bridge"", ""name"": ""Bridge"", ""kind"": ""walkable"" }
                                ],
                                ""exits"": [{ ""from"": ""airlock"", ""to"": ""bridge"", ""names"": [""Bridge""] }],
                                ""gauges"": { ""cargo"": [""airlock"", ""bridge""] }
                            }
                        }
                    }
                }
            }");

            var parsed = TacSimUnitDesignerModel.Parse(doc);
            Assert.AreEqual(1, parsed.FacetBands.Count);
            Assert.AreEqual(1, parsed.Silhouettes.Count);
            var issues = TacSimUnitDesignerModel.Validate(parsed);
            // B-124: non-100 positive weights (80) are valid per unit.rs:1545; zero-sum is invalid
            Assert.IsFalse(issues.Exists(i => i.Code == "bad_hit_weights"));
            Assert.IsTrue(issues.Exists(i => i.Code == "dangling_weight_section"));
            var zeroWeightDoc = doc.Clone();
            zeroWeightDoc["entries"]["tacsim.unit.dray"]["def"]["facets"][0]["sections"][0]["weight"] = JsonNode.FromLong(0);
            zeroWeightDoc["entries"]["tacsim.unit.dray"]["def"]["facets"][0]["sections"][1]["weight"] = JsonNode.FromLong(0);
            Assert.IsTrue(TacSimUnitDesignerModel.Validate(TacSimUnitDesignerModel.Parse(zeroWeightDoc)).Exists(i => i.Code == "bad_hit_weights"));

            // B-123: mounting an ECM pod uses ecm role (never sensor sight)
            var withEcm = TacSimUnitDesignerModel.AddComponent(doc, "jammer", "hull", "sensor", "tacsim.ew.ecm_mk1");
            var ecmComp = TacSimUnitDesignerModel.Parse(withEcm).Components.Find(c => c.Id == "jammer");
            Assert.IsNotNull(ecmComp);
            Assert.AreEqual("ecm", ecmComp.RoleKind);

            // B-176: a changed sight brings its thermal channel, or takes the old one away
            var sight = TacSimUnitDesignerModel.AddComponent(doc, "sight", "hull", "sensor", "tacsim.sensor.visual_mk1");
            int sightIndex = TacSimUnitDesignerModel.Parse(sight).Components.FindIndex(c => c.Id == "sight");
            string SightRole(JsonNode d) => d["entries"]["tacsim.unit.dray"]["def"]["components"][sightIndex]["role"].ToJson();
            var warm = TacSimUnitDesignerModel.UpdateComponentRef(sight, sightIndex, "tacsim.sensor.thermal_mk1");
            Assert.AreEqual(TacSimUnitDesignerModel.SensorRole("tacsim.sensor.thermal_mk1").ToJson(), SightRole(warm));
            StringAssert.Contains("powered_permille", SightRole(warm));
            Assert.AreEqual(SightRole(sight), SightRole(TacSimUnitDesignerModel.UpdateComponentRef(warm, sightIndex, "tacsim.sensor.visual_mk1")));

            // Duplicate id auto-suffixes and laser auto-seeds zero thermal sink
            var next = TacSimUnitDesignerModel.AddComponent(doc, "power", "hull", "weapon", "tacsim.weapon.laser_mk1");
            next = TacSimUnitDesignerModel.UpdateUnitIdentity(next, label: "Dray Mk2", note: "Refitted");
            next = TacSimUnitDesignerModel.UpdateSectionArmor(next, "hull", "front", 200);
            next = TacSimUnitDesignerModel.UpdateSectionInternals(next, "hull", 500);
            next = TacSimUnitDesignerModel.UpdateMobility(next, maxSpeedCms: 400);
            next = TacSimUnitDesignerModel.UpdateStowageBay(next, "propellant", maxMassKg: 95000);
            next = TacSimUnitDesignerModel.RemoveInteriorRoom(next, "bridge");

            var post = TacSimUnitDesignerModel.Parse(next);
            Assert.AreEqual("Dray Mk2", post.Label);
            Assert.AreEqual("Refitted", post.Note);
            Assert.AreEqual(200, post.TotalArmor);
            Assert.AreEqual(500, post.TotalInternals);
            Assert.AreEqual(400, post.MaxSpeedCms);
            Assert.AreEqual(100, post.HeatMax);
            Assert.AreEqual("power_2", post.Components[1].Id);
            Assert.AreEqual(95000.0, post.Stowage[0].MaxMassKg ?? 0.0, 0.01);
            Assert.AreEqual(1, post.InteriorRooms.Count);
            Assert.AreEqual(1, next["entries"]["tacsim.unit.dray"]["def"]["interior"]["gauges"]["cargo"].AsArray().Count);

            var removedComp = TacSimUnitDesignerModel.RemoveComponent(next, 1);
            Assert.AreEqual(1, TacSimUnitDesignerModel.Parse(removedComp).Components.Count);

            // Corrupt non-numeric fields parse as null, capability refId parses, non-walkable room[0] does not break BFS, and no-op room removal preserves doc ref
            var edgeDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.edge"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.unit.edge"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Edge"", ""class"": ""hauler"",
                            ""heat_max"": ""bad"", ""heat_dissipation_per_s"": ""bad"",
                            ""sections"": [{ ""id"": ""hull"", ""facets"": [{ ""id"": ""front"", ""armor"": 50 }], ""internals"": 100 }],
                            ""components"": [{ ""id"": ""aux"", ""section"": ""hull"", ""role"": { ""kind"": ""utility"", ""capability"": ""tacsim.aux"" } }],
                            ""logistics"": { ""dry_mass_t"": 100, ""stowage"": { ""cargo"": { ""limits"": { ""si.mass_kg"": ""bad"" } } } },
                            ""interior"": {
                                ""space"": ""missing_lock"",
                                ""rooms"": [
                                    { ""id"": ""stowage"", ""name"": ""Stowage"", ""kind"": ""stowage"" },
                                    { ""id"": ""bridge"", ""name"": ""Bridge"", ""kind"": ""walkable"" },
                                    { ""id"": ""galley"", ""name"": ""Galley"", ""kind"": ""walkable"" }
                                ],
                                ""exits"": [{ ""from"": ""bridge"", ""to"": ""galley"", ""names"": [""Galley"", ""Bridge""] }]
                            }
                        }
                    }
                }
            }");
            var edgeParsed = TacSimUnitDesignerModel.Parse(edgeDoc);
            Assert.IsNull(edgeParsed.HeatMax);
            Assert.IsNull(edgeParsed.HeatDissipationPerS);
            Assert.IsNull(edgeParsed.Stowage[0].MaxMassKg);
            Assert.AreEqual("tacsim.aux", edgeParsed.Components[0].RefId);
            Assert.IsFalse(TacSimUnitDesignerModel.Validate(edgeParsed).Exists(i => i.Code == "unreachable_compartment"));
            Assert.AreSame(edgeDoc, TacSimUnitDesignerModel.RemoveInteriorRoom(edgeDoc, "nonexistent"));
        }

        [Test]
        public void ContentStudioModal_MountsUnitDesignerViewAndMutatesLiveShipPack()
        {
            var go = new GameObject("StudioUnitModalTest");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                using (var ws = new MushWsClient())
                {
                    modal.BindClient(ws);
                    modal.SelectTab(ContentStudioTab.Units);
                    modal.SetStudioOpen(true);
                    ws.TryDequeueOutbound(out _);

                    ulong readId = modal.RequestRead("tacsim.pack.dray");
                    ws.TryDequeueOutbound(out _);
                    var docPayload = JsonNode.NewObject();
                    docPayload["status"] = JsonNode.FromString("document");
                    docPayload["id"] = JsonNode.FromString("tacsim.pack.dray");
                    docPayload["repo_path"] = JsonNode.FromString("units/dray.json");
                    docPayload["content"] = SampleDrayDoc();
                    var outer = JsonNode.NewObject();
                    outer["service"] = JsonNode.FromString("content_studio");
                    outer["result"] = docPayload;
                    var envData = JsonNode.NewObject();
                    envData["id"] = JsonNode.FromLong((long)readId);
                    envData["result"] = outer;

                    ws.InjectSyntheticEnvelope(new MushEnvelope
                    {
                        Seq = 1,
                        EventType = "invoke_result",
                        Data = envData,
                    });
                    ws.PumpMainThread();

                    Assert.IsNotNull(modal.UnitDesignerView);
                    Assert.IsTrue(modal.UnitDesignerView.Root.activeSelf);
                    Assert.AreEqual(300, modal.UnitDesignerView.CurrentModel.TotalArmor);

                    modal.UnitDesignerView.AdjustSelectedSectionArmor(20);
                    Assert.AreEqual(340, modal.UnitDesignerView.CurrentModel.TotalArmor);
                    Assert.AreEqual(1, modal.Workspace.Count);

                    modal.UnitDesignerView.TriggerAddInteriorCompartment();
                    Assert.AreEqual(4, modal.UnitDesignerView.CurrentModel.InteriorRooms.Count);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void UnitDesignerViewAndModel_ScaleMirrorArmorUniqueIdsAndHardpointRepairsMatchWebParity()
        {
            var go = new GameObject("UnitArmorMacrosTest");
            try
            {
                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.tank"", ""version"": 1, ""requires"": [] },
                    ""entries"": {
                        ""tacsim.unit.tank"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Line Tank"",
                                ""class"": ""armour"",
                                ""sections"": [
                                    { ""id"": ""hull"", ""internals"": 200, ""facets"": [{ ""id"": ""front"", ""armor"": 100 }, { ""id"": ""left"", ""armor"": 80 }, { ""id"": ""right"", ""armor"": 60 }] },
                                    { ""id"": ""left_track"", ""internals"": 90, ""facets"": [{ ""id"": ""left"", ""armor"": 50 }] },
                                    { ""id"": ""right_track"", ""internals"": 70, ""facets"": [{ ""id"": ""right"", ""armor"": 30 }] }
                                ],
                                ""components"": [
                                    { ""id"": ""mount_2"", ""section"": ""hull"", ""role"": { ""weapon"": ""tacsim.weapon.laser_mk1"" } }
                                ],
                                ""facets"": [{ ""band"": ""front"", ""sections"": [{ ""section"": ""hull"", ""weight"": 100 }] }]
                            }
                        }
                    }
                }");

                JsonNode latest = doc;
                var view = new TacSimUnitDesignerView(go.transform, null, (next, _) => latest = next);
                view.Refresh(latest);

                // Scale armor +10%
                Assert.IsTrue(view.TriggerScaleAllArmor(1.1));
                Assert.AreEqual(110, latest["entries"]["tacsim.unit.tank"]["def"]["sections"][0]["facets"][0].Int("armor"));
                view.Refresh(latest);

                // Mirror left/right facets & twin tracks
                Assert.IsTrue(view.TriggerMirrorSymmetricArmor());
                var secs = latest["entries"]["tacsim.unit.tank"]["def"]["sections"];
                Assert.AreEqual(77, secs[0]["facets"][1].Int("armor"));
                Assert.AreEqual(77, secs[0]["facets"][2].Int("armor"));
                Assert.AreEqual(80, secs[1].Int("internals"));
                Assert.AreEqual(80, secs[2].Int("internals"));
                Assert.AreEqual(44, secs[1]["facets"][0].Int("armor"));
                Assert.AreEqual(44, secs[2]["facets"][0].Int("armor"));
                view.Refresh(latest);

                // Collision-free MountWeaponOnSelected allocates mount_1 (when mount_2 already exists), then mount_3
                view.MountWeaponOnSelected("tacsim.weapon.laser_mk1");
                Assert.AreEqual("mount_1", latest["entries"]["tacsim.unit.tank"]["def"]["components"][1].Str("id"));
                view.Refresh(latest);

                // Sync manifest.requires directly from Unity view
                int synced = view.TriggerSyncUnitRequires();
                Assert.Greater(synced, 0);
                view.Refresh(latest);

                // Remove component #2 cleanly
                Assert.IsTrue(view.TriggerRemoveComponent(1));
                Assert.AreEqual(1, latest["entries"]["tacsim.unit.tank"]["def"]["components"].Count);
                view.Refresh(latest);

                // Mount core & plant, swap fitted refs, and trigger identity/armor/mobility/stowage mutations
                Assert.IsTrue(view.TriggerMountCore("tacsim.core.line"));
                view.Refresh(latest);
                Assert.IsTrue(view.TriggerMountPlant("tacsim.plant.vehicle_mk1"));
                view.Refresh(latest);
                Assert.IsTrue(view.TriggerUpdateComponentRef(1, "tacsim.core.command"));
                view.Refresh(latest);
                Assert.AreEqual("tacsim.core.command", latest["entries"]["tacsim.unit.tank"]["def"]["components"][1]["role"].Str("core"));

                Assert.IsTrue(view.TriggerUpdateUnitIdentity(label: "Command Tank", note: "Updated"));
                view.Refresh(latest);
                Assert.IsTrue(view.TriggerUpdateSectionFacetArmor("hull", "front", 320));
                view.Refresh(latest);
                Assert.AreEqual("Command Tank", view.CurrentModel.Label);
                Assert.AreEqual(320, latest["entries"]["tacsim.unit.tank"]["def"]["sections"][0]["facets"][0].Int("armor"));

                // B-76: Ground unit without logistics/interior disables ship drive & room actions and refuses partial blocks
                Assert.IsFalse(view.IsDriveBoostEnabled);
                Assert.IsFalse(view.IsAddShipRoomEnabled);
                JsonNode beforeGroundShipActions = latest;
                view.BoostShipDrive(250.0);
                view.TriggerAddInteriorCompartment();
                Assert.AreSame(beforeGroundShipActions, latest);
                Assert.AreSame(beforeGroundShipActions, TacSimUnitDesignerModel.UpdateShipDrive(beforeGroundShipActions, null, 250.0, null));
                Assert.AreSame(beforeGroundShipActions, TacSimUnitDesignerModel.AddInteriorRoom(beforeGroundShipActions, "Bogus Deck", string.Empty, out string bogusRoomId));
                Assert.AreEqual(string.Empty, bogusRoomId);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void UnitDesignerView_MatchupParityAuditAndAutoTuneParityIdempotent()
        {
            var repoRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "..", ".."));
            string tankPath = System.IO.Path.Combine(repoRoot, "crates", "tacsim", "content", "units", "line_tank.json");
            if (!System.IO.File.Exists(tankPath))
            {
                repoRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
                tankPath = System.IO.Path.Combine(repoRoot, "crates", "tacsim", "content", "units", "line_tank.json");
            }
            Assert.IsTrue(System.IO.File.Exists(tankPath), $"Expected shipped unit at {tankPath}");
            var tankDoc = JsonNode.Parse(System.IO.File.ReadAllText(tankPath));

            var go = new GameObject("MatchupParityHost");
            try
            {
                JsonNode latest = tankDoc;
                var view = new TacSimUnitDesignerView(go.transform, null, (next, msg) => { latest = next; });
                view.Refresh(tankDoc);
                view.SetCompareTarget("heavy_mk1", 1000.0, "front");
                view.SetCompareGoalMode("parity");

                var before = view.RunMatchupParityAudit();
                Assert.IsNotNull(before);
                Assert.AreEqual(3, before.RangeBands.Count);
                Assert.IsFalse(before.MeetsGoal);

                var tune1 = view.TriggerAutoTuneForMatchup();
                Assert.IsTrue(tune1.Changed);
                Assert.IsTrue(tune1.AfterReport.MeetsGoal);
                Assert.AreEqual("A", tune1.AfterReport.Grade);
                Assert.AreEqual(100, tune1.AfterReport.MatchupScore);

                var tune2 = view.TriggerAutoTuneForMatchup();
                Assert.IsFalse(tune2.Changed);
                Assert.AreEqual(0, tune2.FixesApplied);
                Assert.IsNotNull(latest);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [TestCase(@"{ ""mobility"": { ""legged"": {} } }", "walker")]
        [TestCase(@"{ ""mobility"": { ""legged"": {}, ""tracked"": {} } }", "armour")]
        [TestCase(@"{ ""class"": ""drone"", ""mobility"": { ""legged"": {} } }", "drone")]
        [TestCase("{}", "armour")]
        public void UnitClassOf_ReadsALeggedUnitWithNoClassAsAWalker(string def, string want)
        {
            Assert.AreEqual(want, TacSimUnitDesignerModel.UnitClassOf(JsonNode.Parse(def)));
        }

        [Test]
        public void ArmorTools_NeverTakeAFacetBelowTheOnePointTheLoaderNeeds()
        {
            int Front(JsonNode doc) => TacSimUnitDesignerModel.Parse(doc).Sections[0].Facets[0].Armor;
            Assert.AreEqual(1, Front(TacSimUnitDesignerModel.UpdateSectionArmor(SampleDrayDoc(), "hull", "front", 0)));
            Assert.AreEqual(1, Front(TacSimUnitDesignerModel.AdjustSectionArmor(SampleDrayDoc(), "hull", -9999)));
            var shrunk = TacSimUnitDesignerModel.Parse(TacSimUnitDesignerModel.ScaleUnitArmor(SampleDrayDoc(), 0.001));
            foreach (var s in shrunk.Sections)
                foreach (var f in s.Facets) Assert.AreEqual(1, f.Armor, s.Id + "." + f.Id);
            foreach (string profile in new[] { "frontal_assault", "balanced_line", "flank_escort", "all_round_brawler" })
            {
                var thin = SampleDrayDoc();
                var facets = thin["entries"]["tacsim.unit.dray"]["def"]["sections"][0]["facets"];
                for (int i = 0; i < facets.Count; i++) facets[i]["armor"] = JsonNode.FromLong(1);
                foreach (var f in TacSimUnitDesignerModel.Parse(TacSimUnitDesignerModel.ApplyArmorDistributionProfile(thin, profile)).Sections[0].Facets)
                    Assert.AreEqual(1, f.Armor, profile + " " + f.Id);
            }
            var bare = SampleDrayDoc();
            bare["entries"]["tacsim.unit.dray"]["def"]["sections"][0]["facets"][0]["armor"] = JsonNode.FromLong(0);
            bare["entries"]["tacsim.unit.dray"]["def"]["sections"][1]["internals"] = JsonNode.FromLong(0);
            var issues = TacSimUnitDesignerModel.Validate(TacSimUnitDesignerModel.Parse(bare));
            Assert.IsTrue(issues.Exists(i => i.IsError && i.Code == "invalid_facet_armor"));
            Assert.IsTrue(issues.Exists(i => i.IsError && i.Code == "invalid_internals"));
        }
    }
}
