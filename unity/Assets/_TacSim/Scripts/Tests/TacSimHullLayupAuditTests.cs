using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimHullLayupAuditTests
    {
        private static List<StudioUnitCatalogEntry> SampleUnits()
        {
            return new List<StudioUnitCatalogEntry>
            {
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray", UnitClass = "hauler", DryMassT = 240.0, IsShip = true },
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk1", UnitClass = "walker", DryMassT = 54.0, IsShip = false },
            };
        }

        private static List<StudioGoodEntry> SampleGoods()
        {
            return new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "structural_alloys", ReferenceMajor = 450.0 },
                new StudioGoodEntry { Id = "industrial_parts", ReferenceMajor = 520.0 },
            };
        }

        [Test]
        public void HealthyHullPackPassesWithZeroFindingsAndExactDoc39Bill()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                ""entries"": {
                    ""dray"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Dray hull"",
                            ""output_lots"": ""each"",
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 163 },
                                { ""commodity"": ""industrial_parts"", ""units"": 55 }
                            ],
                            ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.dray"", ""units"": 1 }],
                            ""requires"": [""tacsim.yard""],
                            ""work_units"": 288
                        }
                    },
                    ""biped_mk1"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Mk1 biped hull"",
                            ""output_lots"": ""each"",
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 34 },
                                { ""commodity"": ""industrial_parts"", ""units"": 15 }
                            ],
                            ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.biped_mk1"", ""units"": 1 }],
                            ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                            ""work_units"": 72
                        }
                    }
                }
            }");

            var report = TacSimHullLayupAuditModel.Audit(doc, SampleUnits(), SampleGoods());
            Assert.IsTrue(report.IsHullPack);
            Assert.AreEqual(2, report.HullCount);
            Assert.AreEqual(1, report.LightHullCount);
            Assert.AreEqual(1, report.HeavyHullCount);
            Assert.AreEqual(0, report.ErrorCount);
            Assert.AreEqual(0, report.WarningCount);
            Assert.AreEqual(100, report.HealthScore);

            Assert.IsFalse(TacSimHullLayupAuditModel.HealFleetPack(doc, SampleUnits(), SampleGoods()).Changed);
        }

        [Test]
        public void BrokenHullPackIsFlagged_AndItsLegalFiguresStayAsAuthored()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                ""entries"": {
                    ""dray"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Dray hull"",
                            ""output_lots"": ""pooled"",
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 300 },
                                { ""commodity"": ""industrial_parts"", ""units"": 10 }
                            ],
                            ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.wrong"", ""units"": 2 }],
                            ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                            ""work_units"": 48
                        }
                    },
                    ""biped_mk1"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Mk1 biped hull"",
                            ""output_lots"": ""each"",
                            ""inputs"": [{ ""commodity"": ""structural_alloys"", ""units"": 40 }],
                            ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.biped_mk1"", ""units"": 1 }],
                            ""requires"": [],
                            ""work_units"": 48
                        }
                    }
                }
            }");

            var before = TacSimHullLayupAuditModel.Audit(doc, SampleUnits(), SampleGoods());
            Assert.GreaterOrEqual(before.ErrorCount, 5);

            // Every one of these figures loads, so the heal leaves them to the author.
            var healed = TacSimHullLayupAuditModel.HealFleetPack(doc, SampleUnits(), SampleGoods());
            Assert.IsFalse(healed.Changed);
            Assert.AreSame(doc, healed.Doc);
        }

        [Test]
        public void DuplicateInputIsReported_AndARecipeOfNoWorkIsMended()
        {
            var units = new List<StudioUnitCatalogEntry>
            {
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk1", UnitClass = "walker", DryMassT = 0.0 },
            };
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                ""entries"": {
                    ""biped_mk1"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Mk1 biped hull"",
                            ""output_lots"": ""each"",
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 20 },
                                { ""commodity"": ""structural_alloys"", ""units"": 14 },
                                { ""commodity"": ""industrial_parts"", ""units"": 15 }
                            ],
                            ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.biped_mk1"", ""units"": 1 }],
                            ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                            ""work_units"": 0
                        }
                    }
                }
            }");

            var before = TacSimHullLayupAuditModel.Audit(doc, units, SampleGoods());
            Assert.AreEqual("walker", before.Rows[0].UnitClass);
            Assert.AreEqual(70, before.Rows[0].ExpectedSharePct);
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "DUPLICATE_INPUT_COMMODITY"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "NON_POSITIVE_WORK_UNITS"));

            var healed = TacSimHullLayupAuditModel.HealFleetPack(doc, units, SampleGoods());
            Assert.AreEqual(1, healed.TotalFixes);
            var after = TacSimHullLayupAuditModel.Audit(healed.Doc, units, SampleGoods());
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual("DUPLICATE_INPUT_COMMODITY", string.Join(",", after.Findings.ConvertAll(f => f.Code)));
            Assert.AreEqual(48, after.Rows[0].WorkUnits);
        }

        [Test]
        public void RefusedInputLinesAreMended_AndAnExtraOutputIsLeft()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                ""entries"": {
                    ""dray"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Dray hull"",
                            ""output_lots"": ""each"",
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 163 },
                                { ""commodity"": ""industrial_parts"", ""units"": 55 },
                                { ""commodity"": ""wiring_harness"", ""units"": 0 },
                                { ""commodity"": """", ""units"": 5 }
                            ],
                            ""outputs"": [
                                { ""commodity"": ""tacsim.hull_kit.dray"", ""units"": 1 },
                                { ""commodity"": ""scrap_metal"", ""units"": 2 }
                            ],
                            ""requires"": [""tacsim.yard""],
                            ""work_units"": 288
                        }
                    }
                }
            }");

            var before = TacSimHullLayupAuditModel.Audit(doc, SampleUnits(), SampleGoods());
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "KIT_OUTPUT_ID_MISMATCH"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "NON_POSITIVE_INPUT_UNITS"));

            var healed = TacSimHullLayupAuditModel.HealFleetPack(doc, SampleUnits(), SampleGoods());
            Assert.AreEqual(1, healed.TotalFixes);
            var lines = healed.Doc["entries"]["dray"]["def"]["inputs"];
            Assert.AreEqual((4, 1, 5), (lines.Count, lines[2].Int("units", 0), lines[3].Int("units", 0)));
            var after = TacSimHullLayupAuditModel.Audit(healed.Doc, SampleUnits(), SampleGoods());
            Assert.AreEqual("KIT_OUTPUT_ID_MISMATCH,NON_POSITIVE_INPUT_UNITS", string.Join(",", after.Findings.ConvertAll(f => f.Code)));
        }

        [Test]
        public void NonNumericWorkUnitsAreFlaggedAndRepairedCleanly()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                ""entries"": {
                    ""custom_rig"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Custom rig hull"",
                            ""output_lots"": ""each"",
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 30 },
                                { ""commodity"": ""industrial_parts"", ""units"": 10 }
                            ],
                            ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.custom_rig"", ""units"": 1 }],
                            ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                            ""work_units"": ""corrupt""
                        }
                    }
                }
            }");

            var before = TacSimHullLayupAuditModel.Audit(doc, null, SampleGoods());
            Assert.AreEqual(0, before.Rows[0].WorkUnits);
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "NON_POSITIVE_WORK_UNITS"));

            var healed = TacSimHullLayupAuditModel.HealFleetPack(doc, null, SampleGoods());
            Assert.AreEqual(1, healed.TotalFixes);
            var after = TacSimHullLayupAuditModel.Audit(healed.Doc, null, SampleGoods());
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual(48, after.Rows[0].WorkUnits);
        }

        [Test]
        public void ComponentStudioView_HullHeal_NeitherDeletesAnOrphanNorWritesARecipe()
        {
            var rootGo = new UnityEngine.GameObject("HullFleetViewTestRoot");
            try
            {
                JsonNode committed = null;
                string statusMsg = null;
                var view = new TacSimComponentStudioView(rootGo.transform, null, (doc, msg) =>
                {
                    committed = doc;
                    statusMsg = msg;
                });

                var catalog = new ContentStudioCatalog();
                catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray", Label = "Dray", UnitClass = "hauler", IsShip = true, DryMassT = 240.0 });
                catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.heavy_mk2", Label = "Heavy Mk2", UnitClass = "vehicle", IsShip = false, DryMassT = 65.0 });
                catalog.Goods.Add(new StudioGoodEntry { Id = "structural_alloys", ReferenceMajor = 450.0 });
                catalog.Goods.Add(new StudioGoodEntry { Id = "industrial_parts", ReferenceMajor = 520.0 });

                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                    ""entries"": {
                        ""dray"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Dray hull"", ""output_lots"": ""each"",
                                ""inputs"": [
                                    { ""commodity"": ""structural_alloys"", ""units"": 163 },
                                    { ""commodity"": ""industrial_parts"", ""units"": 55 }
                                ],
                                ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.dray"", ""units"": 1 }],
                                ""requires"": [""tacsim.yard""],
                                ""work_units"": 288
                            }
                        },
                        ""ghost_hull"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Ghost hull"", ""output_lots"": ""each"",
                                ""inputs"": [
                                    { ""commodity"": ""structural_alloys"", ""units"": 20 },
                                    { ""commodity"": ""industrial_parts"", ""units"": 7 }
                                ],
                                ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.ghost_hull"", ""units"": 1 }],
                                ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                                ""work_units"": 48
                            }
                        }
                    }
                }");

                view.Refresh(doc, "dray", catalog);
                Assert.IsNotNull(view.LastHullLayupReadiness);
                Assert.AreEqual(50, view.LastHullLayupReadiness.FleetCoveragePct);
                Assert.AreEqual(1, view.LastHullLayupReadiness.UncoveredUnitIds.Count);
                Assert.AreEqual(1, view.LastHullLayupReadiness.OrphanHullEntryIds.Count);

                var res = view.TriggerHealHullLayupFleetPack();
                Assert.IsNotNull(res);
                Assert.IsFalse(res.Changed);
                Assert.IsNull(committed);
                Assert.IsNull(statusMsg);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        private static JsonNode SkiffHulls(int work) => JsonNode.Parse(@"{
            ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
            ""entries"": { ""skiff"": { ""kind"": ""recipe"", ""def"": {
                ""label"": ""Skiff hull"", ""output_lots"": ""each"",
                ""inputs"": [
                    { ""commodity"": ""structural_alloys"", ""units"": 163 },
                    { ""commodity"": ""industrial_parts"", ""units"": 55 }
                ],
                ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.skiff"", ""units"": 1 }],
                ""requires"": [""tacsim.yard""], ""work_units"": " + work + @"
            } } }
        }");

        private const string SkiffUnit = @"{
            ""manifest"": { ""id"": ""tacsim.pack.skiff"", ""version"": 1 },
            ""entries"": { ""tacsim.unit.skiff"": { ""kind"": ""unit"", ""def"": {
                ""label"": ""Skiff"", ""class"": ""hauler"",
                ""sections"": [{ ""id"": ""hull"", ""facets"": [{ ""id"": ""front"", ""armor"": 5 }], ""internals"": 9 }],
                ""logistics"": { ""dry_mass_t"": 240, ""berths"": 1 }
            } } }
        }";

        private static ContentStudioCatalog StationOnServer()
        {
            var catalog = new ContentStudioCatalog();
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.space_station", UnitClass = "station", IsShip = true });
            return catalog;
        }

        [Test]
        public void WorkspaceRollup_FindsTheUnitOfAHullRecipeAmongTheStagedPacks()
        {
            StagedContentFile Hulls(int work) => new StagedContentFile { Id = "hulls", RepoPath = "industry/hulls-v2.json", CurrentDoc = SkiffHulls(work) };
            var unit = new StagedContentFile { Id = "skiff", RepoPath = "units/skiff.json", CurrentDoc = JsonNode.Parse(SkiffUnit) };
            var catalog = StationOnServer();
            StudioWorkspaceFileQualityRow Row(StagedContentFile[] files, ContentStudioCatalog cat, params StagedContentFile[] beside) =>
                TacSimWorkspaceQualityRollupModel.AnalyzeRollup(files, cat, beside).Rows.Find(r => r.Id == "hulls");

            StringAssert.Contains("neither on the server nor staged: skiff", Row(new[] { Hulls(288) }, catalog).NextAction);
            foreach (var row in new[] { Row(new[] { Hulls(288), unit }, catalog), Row(new[] { Hulls(288) }, catalog, unit) })
            {
                Assert.AreEqual(0, row.ErrorCount);
                Assert.AreEqual(0, row.WarningCount);
                Assert.AreEqual("No fault found in the hull recipes", row.NextAction);
            }
            // Before the server's list is here, nobody can say that a hull has no unit.
            var cutter = new StagedContentFile { Id = "cutter", RepoPath = "units/cutter.json", CurrentDoc = JsonNode.Parse(SkiffUnit.Replace("skiff", "cutter")) };
            StringAssert.Contains("nor staged: skiff", Row(new[] { Hulls(288), cutter }, catalog).NextAction);
            StringAssert.DoesNotContain("nor staged", Row(new[] { Hulls(288), cutter }, null).NextAction);
            var delta = TacSimWorkspaceQualityRollupModel.AnalyzeQualityDelta(new[] { Hulls(288), unit }, catalog).Rows.Find(r => r.Id == "hulls");
            Assert.AreEqual(0, delta.CurrentErrors + delta.CurrentWarnings);

            // The mend of a recipe of no work reads the staged unit's dry mass.
            var healed = TacSimWorkspaceQualityRollupModel.HealStagedPacks(new[] { Hulls(0), unit }, catalog).HealedFiles.Find(f => f.Id == "hulls");
            Assert.AreEqual(288, healed.NextDoc["entries"]["skiff"]["def"].Int("work_units", 0));
        }

        [Test]
        public void HullUnits_KeepTheServersFiguresOfAUnitThatIsNotStaged()
        {
            var catalog = StationOnServer();
            var skiff = new StudioUnitCatalogEntry { UnitId = "tacsim.unit.skiff", UnitClass = "hauler", IsShip = true, DryMassT = 240 };
            catalog.Units.Add(skiff);
            StagedContentFile[] Hulls(int work) => new[] { new StagedContentFile { Id = "hulls", RepoPath = "industry/hulls-v2.json", CurrentDoc = SkiffHulls(work) } };

            var units = TacSimStagedCatalogOverlayModel.HullUnits(Hulls(0), catalog);
            var healed = TacSimWorkspaceQualityRollupModel.HealStagedPacks(Hulls(0), catalog).HealedFiles.Find(f => f.Id == "hulls");
            Assert.AreEqual(288, healed.NextDoc["entries"]["skiff"]["def"].Int("work_units", 0));

            Assert.AreEqual(1, TacSimWorkspaceQualityRollupModel.AnalyzeRollup(Hulls(48), catalog).Rows[0].ErrorCount);
            Assert.AreEqual(0, TacSimWorkspaceQualityRollupModel.AnalyzeRollup(Hulls(288), catalog).Rows[0].ErrorCount);
            var drift = TacSimHullLayupAuditModel.Audit(SkiffHulls(48), units, SampleGoods()).Findings;
            Assert.IsTrue(drift.Exists(f => f.Code == "WORK_UNITS_DRY_MASS_DRIFT"));
            CollectionAssert.AreEqual(catalog.Units, units);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void StudioModal_ComponentView_ReadsTheMassOfAStagedUnitAndOfAServerUnit(bool staged)
        {
            string serverSkiff = staged ? string.Empty
                : @", { ""pack_id"": ""tacsim.pack.skiff"", ""unit_id"": ""tacsim.unit.skiff"", ""class"": ""hauler"", ""is_ship"": true, ""dry_mass_t"": 240 }";
            var go = new UnityEngine.GameObject("HullStagedUnitModal");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                using (var ws = new MushWsClient())
                {
                    modal.BindClient(ws);
                    modal.SetStudioOpen(true);
                    Reply(ws, 1, @"{ ""status"": ""catalog"", ""catalog"": {
                        ""units"": [{ ""pack_id"": ""tacsim.pack.space_station"", ""unit_id"": ""tacsim.unit.space_station"", ""class"": ""station"", ""is_ship"": true }" + serverSkiff + @"],
                        ""packs"": [{ ""id"": ""tacsim.industry.hulls"", ""repo_path"": ""industry/hulls-v2.json"", ""family"": ""component"", ""kind"": ""rules_definition"", ""version"": 3, ""entry_count"": 1 }]
                    } }");
                    if (staged) modal.Workspace.StageEdit("tacsim.pack.skiff", "units/skiff.json", null, JsonNode.Parse(SkiffUnit));
                    modal.SelectTab(ContentStudioTab.Components);
                    Reply(ws, 2, @"{ ""status"": ""document"", ""id"": ""tacsim.industry.hulls"", ""repo_path"": ""industry/hulls-v2.json"",
                        ""latched_version"": 3, ""retired"": false, ""content"": " + SkiffHulls(0).ToJson() + " }");

                    var view = modal.ComponentStudioView;
                    Assert.AreEqual(1, view.LastHullLayupReadiness.Audit.HullCount);
                    Assert.IsEmpty(view.LastHullLayupReadiness.OrphanHullEntryIds);
                    view.SetShipyardSlipways(3, 1);
                    Assert.IsEmpty(view.LastHullLayupReadiness.OrphanHullEntryIds);
                    Assert.IsTrue(view.TriggerHealHullLayupFleetPack().Changed);
                    Assert.AreEqual(288, modal.ActiveDocument["entries"]["skiff"]["def"].Int("work_units", 0));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>Answer the request that the modal sent last.</summary>
        private static void Reply(MushWsClient ws, int seq, string result)
        {
            ulong id = 0;
            while (ws.TryDequeueOutbound(out string wire)) id = JsonNode.Parse(wire)["d"].ULong("id");
            ws.InjectSyntheticEnvelope(new MushEnvelope
            {
                Seq = (ulong)seq,
                EventType = "invoke_result",
                Data = JsonNode.Parse($@"{{ ""id"": {id}, ""result"": {{ ""service"": ""content_studio"", ""result"": {result} }} }}"),
            });
            ws.PumpMainThread();
        }

        [Test]
        public void YardRecipeThatMakesNoHullKit_IsNotAHull()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.yard_parts"", ""version"": 1 },
                ""entries"": { ""deck_plate"": { ""kind"": ""recipe"", ""def"": {
                    ""label"": ""Deck plate"", ""output_lots"": ""pooled"",
                    ""inputs"": [{ ""commodity"": ""structural_alloys"", ""units"": 2 }],
                    ""outputs"": [{ ""commodity"": ""deck_plate"", ""units"": 4 }],
                    ""requires"": [""tacsim.yard""], ""work_units"": 12
                } } }
            }");
            var report = TacSimHullLayupAuditModel.Audit(doc, SampleUnits(), SampleGoods());
            Assert.IsFalse(report.IsHullPack);
            Assert.AreEqual(0, report.HullCount);
            Assert.AreEqual(0, report.Findings.Count);
            Assert.IsFalse(TacSimHullLayupAuditModel.HealFleetPack(doc, SampleUnits(), SampleGoods()).Changed);
        }
    }
}
