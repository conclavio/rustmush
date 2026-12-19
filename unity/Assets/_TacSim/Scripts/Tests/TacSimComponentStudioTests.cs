using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimComponentStudioTests
    {
        [Test]
        public void ComponentModel_ComputesBallisticsSensorSpaceMountRecipeTariffAndTools()
        {
            // Weapon hit probability & band append (resolution.json p_max = 950 permille -> 95%)
            Assert.AreEqual(95, TacSimComponentStudioModel.ComputeCircularHitProbPct(0.0));
            int nearHit = TacSimComponentStudioModel.ComputeCircularHitProbPct(2.0);
            int farHit = TacSimComponentStudioModel.ComputeCircularHitProbPct(18.0);
            Assert.Greater(nearHit, farHit);
            // Exact resolution.json curve check: 3.5m width at 1000m, 3 mrad dispersion (+1 mrad gunnery = 4 mrad)
            // angular_urad = 3500, error_urad = 4000, x_permille = 875 -> lerp((500,150),(1000,350)) = 300 permille -> 30%
            Assert.AreEqual(30, TacSimComponentStudioModel.ComputeEngineHitProbPct(1000.0, 3.0, 3.5));

            var weaponPack = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.cannon_105"" },
                ""entries"": {
                    ""tacsim.weapon.cannon_105"": {
                        ""kind"": ""weapon"",
                        ""def"": {
                            ""label"": ""105 mm cannon"",
                            ""cycle_ms"": 15000,
                            ""heat_per_shot"": 10,
                            ""bands"": [{ ""max_range_cm"": 150000, ""dispersion_mrad"": 3 }]
                        }
                    }
                }
            }");
            var withBand = TacSimComponentStudioModel.AddWeaponBand(weaponPack, "tacsim.weapon.cannon_105");
            Assert.AreEqual(2, withBand["entries"]["tacsim.weapon.cannon_105"]["def"]["bands"].Count);
            Assert.AreEqual(40.0, TacSimComponentStudioModel.ComputeWeaponHeatPerMinute(weaponPack["entries"]["tacsim.weapon.cannon_105"]["def"]), 0.1);

            // Sensor / ECM detection profile
            var ecm = TacSimComponentStudioModel.ComputeSensorProfile(JsonNode.Parse(@"{
                ""max_range_cells"": 1,
                ""signature"": [],
                ""jamming"": { ""radius_cells"": 6, ""attenuation_cost"": 25, ""signature_permille"": 150 }
            }"));
            Assert.IsTrue(ecm.IsJammer);
            Assert.AreEqual(60, ecm.JammingRadiusM);
            Assert.AreEqual(15, ecm.JammingSignaturePct);

            // Space mount family summary
            var tubes = TacSimComponentStudioModel.ParseSpaceMountSummary(JsonNode.Parse(@"{
                ""label"": ""Twin torpedo tubes"",
                ""family"": { ""tubes"": { ""salvo"": 2, ""reload_ms"": 8000, ""accel_mps2"": 250, ""dv_mps"": 12000, ""warhead_damage"": 180 } }
            }"));
            Assert.AreEqual("tubes", tubes.FamilyKind);
            Assert.That(tubes.Headline, Does.Contain("360 alpha"));

            // Industry recipe BOM & margin
            var goods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "structural_alloys", ReferenceMajor = 250.0 },
                new StudioGoodEntry { Id = "carbon_ore", ReferenceMajor = 80.0 },
                new StudioGoodEntry { Id = "industrial_parts", ReferenceMajor = 420.0 }
            };
            var econ = TacSimComponentStudioModel.ComputeRecipeEconomics(JsonNode.Parse(@"{
                ""inputs"": [
                    { ""commodity"": ""structural_alloys"", ""units"": 5 },
                    { ""commodity"": ""carbon_ore"", ""units"": 1 }
                ],
                ""outputs"": [
                    { ""commodity"": ""industrial_parts"", ""units"": 5 }
                ],
                ""work_units"": 6
            }"), goods);
            Assert.AreEqual(1330.0, econ.InputCostCr, 0.01);
            Assert.AreEqual(2100.0, econ.OutputValueCr, 0.01);
            Assert.AreEqual(770.0, econ.GrossMarginCr, 0.01);

            // Workshop tariff bay ceiling check
            var tariff = JsonNode.Parse(@"{
                ""version"": 1,
                ""tariff"": { ""labor_cost_replace_component"": 40000, ""max_multiplier_permille"": 2000 }
            }");
            Assert.AreEqual(ComponentDocShape.WorkshopTariff, TacSimContentStudioModel.DetectComponentDocShape(tariff));
            Assert.IsFalse(TacSimComponentStudioModel.ComputeWorkshopTariffPreview(tariff).ExceedsBayCeiling);
            var overTariff = TacSimComponentStudioModel.AdjustWorkshopTariffField(tariff, "labor_cost_replace_component", 20000L, 1000L);
            Assert.IsTrue(TacSimComponentStudioModel.ComputeWorkshopTariffPreview(overTariff).ExceedsBayCeiling);

            // Cab templates & mining tool
            var cab = JsonNode.Parse(@"{ ""version"": 1, ""templates"": { ""armour_cab"": { ""applies"": [""tacsim.unit.line_tank""], ""logistics"": { ""berths"": 1 } } } }");
            Assert.AreEqual(ComponentDocShape.CabTemplates, TacSimContentStudioModel.DetectComponentDocShape(cab));
            var toggled = TacSimComponentStudioModel.ToggleCabTemplateUnit(cab, "armour_cab", "tacsim.unit.scout_mk1");
            Assert.AreEqual(2, toggled["templates"]["armour_cab"]["applies"].Count);

            var battery = TacSimComponentStudioModel.ComputeToolRoleSummary(JsonNode.Parse(@"{
                ""version"": 1,
                ""id"": ""tacsim.tool.battery_mk1"",
                ""role"": { ""battery"": { ""capacity_cu"": 100000, ""bay_recharge_cu_per_ic_hour"": 50000, ""drive_cu_per_nominal_cell"": 15, ""reserve_permille"": 50 } }
            }"));
            Assert.AreEqual("battery", battery.RoleKind);
            Assert.That(battery.Highlights[0], Does.Contain("95000 cu"));

            // Non-finite hit probability guard (resolution.json p_max = 95%) & no-op reference preservation on missing entry/template keys
            Assert.AreEqual(95, TacSimComponentStudioModel.ComputeCircularHitProbPct(double.NaN));
            Assert.AreSame(weaponPack, TacSimComponentStudioModel.AddWeaponBand(weaponPack, "tacsim.weapon.missing"));
            Assert.AreSame(weaponPack, TacSimComponentStudioModel.AdjustWeaponCycleMs(weaponPack, "tacsim.weapon.missing", 1000L));
            Assert.AreSame(weaponPack, TacSimComponentStudioModel.AddSpaceFitMount(weaponPack, "tacsim.space_fit.missing", "m1", "ref", 1));
            Assert.AreSame(weaponPack, TacSimComponentStudioModel.AdjustSpaceFitDecoys(weaponPack, "tacsim.space_fit.missing", 1));
            Assert.AreSame(weaponPack, TacSimComponentStudioModel.AddRecipeLine(weaponPack, "missing_rec", "inputs", "iron_ore", 1));
            Assert.AreSame(weaponPack, TacSimComponentStudioModel.AdjustRecipeWorkUnits(weaponPack, "missing_rec", 1));
            Assert.AreSame(cab, TacSimComponentStudioModel.ToggleCabTemplateUnit(cab, "missing_cab", "tacsim.unit.dray"));
            Assert.AreSame(cab, TacSimComponentStudioModel.AdjustCabTemplateLogistics(cab, "missing_cab", "berths", 1L, 1L));
        }

        [Test]
        public void ContentStudioModal_MountsComponentStudioViewAndCommitsRecipeEdit()
        {
            var go = new GameObject("TestComponentStudioModal");
            var modal = go.AddComponent<TacSimContentStudioModal>();
            modal.BuildStudioUi();

            using (var ws = new MushWsClient())
            {
                modal.BindClient(ws);
                modal.SetStudioOpen(true);
                Assert.IsTrue(ws.TryDequeueOutbound(out string catWire));
                ulong catId = JsonNode.Parse(catWire)["d"].ULong("id");

                ws.InjectSyntheticEnvelope(new MushEnvelope
                {
                    Seq = 1,
                    EventType = "invoke_result",
                    Data = JsonNode.Parse($@"{{
                        ""id"": {catId},
                        ""result"": {{
                            ""service"": ""content_studio"",
                            ""result"": {{
                                ""status"": ""catalog"",
                                ""catalog"": {{
                                    ""goods"": [
                                        {{ ""id"": ""structural_alloys"", ""label"": ""Structural alloys"", ""reference_major"": 200 }},
                                        {{ ""id"": ""industrial_parts"", ""label"": ""Industrial parts"", ""reference_major"": 450 }}
                                    ],
                                    ""packs"": [
                                        {{ ""id"": ""tacsim.pack.recipes"", ""repo_path"": ""industry/recipes-v2.json"", ""family"": ""component"", ""kind"": ""rules_definition"", ""version"": 2, ""entry_count"": 1 }}
                                    ]
                                }}
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

                modal.SelectTab(ContentStudioTab.Components);
                Assert.IsTrue(ws.TryDequeueOutbound(out string readWire));
                ulong readId = JsonNode.Parse(readWire)["d"].ULong("id");

                ws.InjectSyntheticEnvelope(new MushEnvelope
                {
                    Seq = 2,
                    EventType = "invoke_result",
                    Data = JsonNode.Parse($@"{{
                        ""id"": {readId},
                        ""result"": {{
                            ""service"": ""content_studio"",
                            ""result"": {{
                                ""status"": ""document"",
                                ""id"": ""tacsim.pack.recipes"",
                                ""repo_path"": ""industry/recipes-v2.json"",
                                ""latched_version"": 2,
                                ""retired"": false,
                                ""content"": {{
                                    ""manifest"": {{ ""id"": ""tacsim.pack.recipes"", ""version"": 2, ""kind"": ""rules_definition"", ""requires"": [] }},
                                    ""entries"": {{
                                        ""fittings"": {{
                                            ""kind"": ""recipe"",
                                            ""def"": {{
                                                ""label"": ""Fittings batch"",
                                                ""inputs"": [{{ ""commodity"": ""structural_alloys"", ""units"": 4 }}],
                                                ""outputs"": [{{ ""commodity"": ""industrial_parts"", ""units"": 3 }}],
                                                ""work_units"": 5,
                                                ""output_lots"": ""pooled""
                                            }}
                                        }}
                                    }}
                                }}
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

                Assert.IsNotNull(modal.ComponentStudioView);
                Assert.IsTrue(modal.ComponentStudioView.Root.activeSelf);
                Assert.GreaterOrEqual(modal.ComponentStudioView.ActiveBarCount, 2);
                Assert.That(modal.ComponentStudioView.TelemetryText, Does.Contain("550 cr"));

                // Trigger Work +1 action (slot 4) -> stages edit in workspace
                modal.ComponentStudioView.TriggerAction(4);
                Assert.AreEqual(6, modal.ActiveDocument["entries"]["fittings"]["def"].Int("work_units", 0));
                Assert.AreEqual(1, modal.Workspace.Count);

                // Single-entry removal is blocked; duplicating creates collision-free copy and selects it
                Assert.IsFalse(modal.ComponentStudioView.TriggerRemoveActiveEntry());
                string dupId = modal.ComponentStudioView.TriggerDuplicateActiveEntry();
                Assert.AreEqual("fittings_copy", dupId);
                Assert.AreEqual("fittings_copy", modal.SelectedEntryId);
                Assert.AreEqual("Fittings batch (Copy)", modal.ActiveDocument["entries"]["fittings_copy"]["def"].Str("label", string.Empty));

                // Removing duplicated recipe line & entry restores pack cleanly
                modal.ComponentStudioView.TriggerRemoveRecipeLine("inputs", 0);
                Assert.AreEqual(0, modal.ActiveDocument["entries"]["fittings_copy"]["def"]["inputs"].Count);
                Assert.IsTrue(modal.ComponentStudioView.TriggerRemoveActiveEntry());
                Assert.IsFalse(modal.ActiveDocument["entries"].ContainsKey("fittings_copy"));
                Assert.AreEqual("fittings", modal.SelectedEntryId);
            }

            UnityEngine.Object.DestroyImmediate(go);
        }

        [Test]
        public void ComponentModel_DuplicateRemoveLifecycleAndUniqueMountIdsMatchWebParity()
        {
            // Unique keys & mount IDs skip collisions
            Assert.AreEqual("pdc_2", TacSimComponentStudioModel.NextUniqueMountId(new[] { "pdc_1", "pdc_3" }, "pdc"));
            Assert.AreEqual("cannon_copy_2", TacSimComponentStudioModel.NextUniqueCatalogKey(new[] { "cannon", "cannon_copy" }, "cannon"));

            // Weapon band removal preserves at least 1 band
            var weaponPack = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.weapons"" },
                ""entries"": {
                    ""w1"": { ""kind"": ""weapon"", ""def"": { ""label"": ""Autocannon"", ""bands"": [{ ""max_range_cm"": 100000, ""dispersion_mrad"": 3 }] } }
                }
            }");
            Assert.AreSame(weaponPack, TacSimComponentStudioModel.RemoveWeaponBand(weaponPack, "w1", 0));
            var twoBands = TacSimComponentStudioModel.AddWeaponBand(weaponPack, "w1");
            var oneBand = TacSimComponentStudioModel.RemoveWeaponBand(twoBands, "w1", 0);
            Assert.AreEqual(1, oneBand["entries"]["w1"]["def"]["bands"].Count);

            // Space fit mount removal & collision-free mount addition
            var fitPack = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.fits"" },
                ""entries"": {
                    ""fit1"": { ""kind"": ""space_fit"", ""def"": { ""label"": ""Corvette"", ""mounts"": [
                        { ""id"": ""pdc_1"", ""mount"": ""tacsim.space_mount.rotary_pd"" },
                        { ""id"": ""pdc_2"", ""mount"": ""tacsim.space_mount.rotary_pd"" }
                    ] } }
                }
            }");
            var removedMount = TacSimComponentStudioModel.RemoveSpaceFitMount(fitPack, "fit1", 0);
            Assert.AreEqual(1, removedMount["entries"]["fit1"]["def"]["mounts"].Count);
            Assert.AreEqual("pdc_2", removedMount["entries"]["fit1"]["def"]["mounts"][0].Str("id", string.Empty));

            // Goods duplicate & single-good guard
            var goodsDoc = JsonNode.Parse(@"{
                ""goods"": [{ ""id"": ""iron_ore"", ""label"": ""Iron ore"", ""reference_major"": 95 }],
                ""measures"": [""si.mass_kg""]
            }");
            Assert.AreSame(goodsDoc, TacSimComponentStudioModel.RemoveGoodRow(goodsDoc, "iron_ore", out bool remSingleGood, out _));
            Assert.IsFalse(remSingleGood);
            var dupGood = TacSimComponentStudioModel.DuplicateGoodRow(goodsDoc, "iron_ore", out string newGoodId);
            Assert.AreEqual("iron_ore_copy", newGoodId);
            Assert.AreEqual(2, dupGood["goods"].Count);
            Assert.AreEqual("Iron ore (Copy)", dupGood["goods"][1].Str("label", string.Empty));
            var afterRemGood = TacSimComponentStudioModel.RemoveGoodRow(dupGood, newGoodId, out bool remGood, out string nextGoodId);
            Assert.IsTrue(remGood);
            Assert.AreEqual("iron_ore", nextGoodId);
            Assert.AreEqual(1, afterRemGood["goods"].Count);

            // Cab template duplicate clears applies[] & single-template guard
            var cabDoc = JsonNode.Parse(@"{
                ""version"": 1,
                ""templates"": { ""armour_cab"": { ""applies"": [""tacsim.unit.line_tank""], ""logistics"": { ""berths"": 1 } } }
            }");
            Assert.AreSame(cabDoc, TacSimComponentStudioModel.RemoveCabTemplate(cabDoc, "armour_cab", out bool remSingleCab, out _));
            Assert.IsFalse(remSingleCab);
            var dupCab = TacSimComponentStudioModel.DuplicateCabTemplate(cabDoc, "armour_cab", out string newCabKey);
            Assert.AreEqual("armour_cab_copy", newCabKey);
            Assert.AreEqual(0, dupCab["templates"][newCabKey]["applies"].Count);
            Assert.AreEqual(1, dupCab["templates"][newCabKey]["logistics"].Int("berths", 0));
            var afterRemCab = TacSimComponentStudioModel.RemoveCabTemplate(dupCab, newCabKey, out bool remCab, out string nextCabKey);
            Assert.IsTrue(remCab);
            Assert.AreEqual("armour_cab", nextCabKey);
            Assert.AreEqual(1, afterRemCab["templates"].AsObject().Count);

            // B-76: Mounting a turret laser on a space_fit emits required modes & mode and omits magazine
            var fitDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_fits"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.space_fit.corvette"": {
                        ""kind"": ""space_fit"",
                        ""def"": {
                            ""label"": ""Corvette"",
                            ""mounts"": [{ ""id"": ""pdc_1"", ""mount"": ""tacsim.space_mount.rotary_pd"", ""magazine"": 2000 }]
                        }
                    }
                }
            }");
            var withLaser = TacSimComponentStudioModel.AddSpaceFitMount(
                fitDoc,
                "tacsim.space_fit.corvette",
                "laser_1",
                "tacsim.space_mount.turret_laser",
                0,
                new[] { "offence", "defence" },
                "offence");
            var laserMount = withLaser["entries"]["tacsim.space_fit.corvette"]["def"]["mounts"][1];
            Assert.AreEqual("tacsim.space_mount.turret_laser", laserMount.Str("mount", string.Empty));
            Assert.AreEqual("offence", laserMount.Str("mode", string.Empty));
            Assert.AreEqual(2, laserMount["modes"].Count);
            Assert.IsFalse(laserMount.ContainsKey("magazine"));
        }
    }
}
