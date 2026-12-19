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
            // Weapon hit probability & band append
            Assert.AreEqual(100, TacSimComponentStudioModel.ComputeCircularHitProbPct(0.0));
            int nearHit = TacSimComponentStudioModel.ComputeCircularHitProbPct(2.0);
            int farHit = TacSimComponentStudioModel.ComputeCircularHitProbPct(18.0);
            Assert.Greater(nearHit, farHit);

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

            // Non-finite hit probability guard & no-op reference preservation on missing entry/template keys
            Assert.AreEqual(100, TacSimComponentStudioModel.ComputeCircularHitProbPct(double.NaN));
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
            }

            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
