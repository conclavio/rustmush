using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimSemanticDiffClonerMindTests
    {
        [Test]
        public void SemanticDiff_ComputesNumericDeltasAndPrMarkdown()
        {
            var before = JsonNode.Parse(@"{""manifest"":{""digest"":""a""},""entries"":{""u"":{""def"":{""armor"":180,""label"":""Tank""}}}}");
            var after = JsonNode.Parse(@"{""manifest"":{""digest"":""b""},""entries"":{""u"":{""def"":{""armor"":220,""label"":""Tank Mk2"",""note"":""Up-armored""}}}}");

            var diff = TacSimSemanticDiffModel.Compute(before, after);
            Assert.AreEqual(1, diff.AddedCount);
            Assert.GreaterOrEqual(diff.ChangedCount, 2);

            bool foundDelta = false;
            for (int i = 0; i < diff.Changes.Count; i++)
            {
                if (diff.Changes[i].Path.EndsWith(".armor") && diff.Changes[i].NumericDelta == 40.0)
                    foundDelta = true;
            }
            Assert.IsTrue(foundDelta);

            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("tacsim.pack.line_tank", "units/line_tank.json", before, after);
            string md = TacSimSemanticDiffModel.BuildPrMarkdownSummary(ws.GetAllFiles());
            Assert.IsTrue(md.Contains("crates/tacsim/content/units/line_tank.json"));
            Assert.IsTrue(md.Contains("(+40)"));
            Assert.IsFalse(md.Contains("manifest.digest"));

            // Numeric equality across Int vs Float (10 vs 10.0) must produce 0 changes
            var intDoc = JsonNode.Parse(@"{""mass"":10}");
            var floatDoc = JsonNode.Parse(@"{""mass"":10.0}");
            Assert.AreEqual(0, TacSimSemanticDiffModel.Compute(intDoc, floatDoc).Changes.Count);

            // BuildPrMarkdownSummary uses SignedDoc when present
            var signedStage = new StagedContentFile
            {
                Id = "tacsim.pack.signed_test",
                RepoPath = "units/signed_test.json",
                BaselinePrettyJson = @"{""armor"":100}",
                CurrentDoc = JsonNode.Parse(@"{""armor"":100}"),
                SignedDoc = JsonNode.Parse(@"{""armor"":150}"),
                IsChecked = true,
            };
            string signedMd = TacSimSemanticDiffModel.BuildPrMarkdownSummary(new[] { signedStage });
            Assert.IsTrue(signedMd.Contains("(+50)"));

            // Raw non-JSON baseline (e.g., Rhai source) must not throw in BuildPrMarkdownSummary
            var rawStage = new StagedContentFile
            {
                Id = "minds/picket.rhai",
                RepoPath = "minds/picket.rhai",
                BaselinePrettyJson = "fn think(v) { hold(); }",
                CurrentDoc = JsonNode.FromString("fn think(v) { fire(); }"),
            };
            string rawMd = TacSimSemanticDiffModel.BuildPrMarkdownSummary(new[] { rawStage });
            Assert.IsTrue(rawMd.Contains("crates/tacsim/content/minds/picket.rhai"));
        }

        [Test]
        public void PackCloner_ClonesUnitAndStationAndStagesIntoModalWorkspace()
        {
            var unitDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.corvette"", ""version"": 5, ""kind"": ""rules_definition"", ""digest"": ""deadbeef"" },
                ""entries"": { ""tacsim.unit.corvette"": { ""kind"": ""unit"", ""def"": { ""label"": ""Corvette"" } } }
            }");
            var cloned = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                unitDoc, "tacsim.pack.corvette", "units/corvette.json", "corvette_escort", "Escort Corvette");

            Assert.AreEqual("tacsim.pack.corvette_escort", cloned.Primary.Id);
            Assert.AreEqual("units/corvette_escort.json", cloned.Primary.RepoPath);
            Assert.AreEqual(ContentStudioTab.Units, cloned.Primary.Tab);
            Assert.AreEqual(1, cloned.Primary.Doc["manifest"].Int("version", 0));
            Assert.AreEqual("Escort Corvette", cloned.Primary.Doc["entries"]["tacsim.unit.corvette_escort"]["def"].Str("label", string.Empty));

            var stDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 9, ""kind"": ""neighborhood"", ""digest"": ""abc"" },
                ""entries"": {
                    ""neighborhood"": { ""kind"": ""neighborhood"", ""def"": { ""name"": ""Ceres Freeport"" } },
                    ""site.main"": { ""kind"": ""site"", ""def"": { ""name"": ""Ceres Freeport"" } },
                    ""room.c01"": { ""kind"": ""room"", ""def"": { ""link"": ""neighborhood.ceres_freeport.room.c02"" } }
                }
            }");
            var clonedSt = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                stDoc, "neighborhood.ceres_freeport", "atlas/neighborhood.ceres_freeport.json", "pallas_hub", "Pallas Hub");
            Assert.AreEqual("neighborhood.pallas_hub", clonedSt.Primary.Id);
            Assert.AreEqual("neighborhood.pallas_hub.room.c02", clonedSt.Primary.Doc["entries"]["room.c01"]["def"].Str("link", string.Empty));
            Assert.AreEqual("Pallas Hub", clonedSt.Primary.Doc["entries"]["neighborhood"]["def"].Str("name", string.Empty));
            Assert.AreEqual("Pallas Hub", clonedSt.Primary.Doc["entries"]["site.main"]["def"].Str("name", string.Empty));
            Assert.IsFalse(string.IsNullOrEmpty(clonedSt.Primary.RegistrationSnippet));

            // Region biome clone + preview parity
            var regPreview = TacSimPackClonerModel.PreviewCloneTarget("region.ceres_freeport", "atlas/region.ceres_freeport.json", "vesta_port");
            Assert.AreEqual("region.vesta_port", regPreview.NewId);
            Assert.AreEqual("atlas/region.vesta_port.json", regPreview.NewRepoPath);
            Assert.AreEqual(ContentStudioTab.Corridor, regPreview.Tab);

            var regDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""region.ceres_freeport"", ""version"": 2, ""kind"": ""region"", ""digest"": ""abc"" },
                ""entries"": {
                    ""region.ceres_freeport"": { ""kind"": ""region"", ""def"": { ""name"": ""Ceres"" } },
                    ""locality.ceres_freeport"": { ""kind"": ""locality"", ""def"": { ""region"": ""region.ceres_freeport"", ""name"": ""Ceres Freeport"" } }
                }
            }");
            var clonedReg = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                regDoc, "region.ceres_freeport", "atlas/region.ceres_freeport.json", "vesta_port", "Vesta Port");
            Assert.AreEqual("region.vesta_port", clonedReg.Primary.Id);
            Assert.AreEqual(ContentStudioTab.Corridor, clonedReg.Primary.Tab);
            Assert.AreEqual("Vesta Port", clonedReg.Primary.Doc["entries"]["region.vesta_port"]["def"].Str("name", string.Empty));
            Assert.AreEqual("region.vesta_port", clonedReg.Primary.Doc["entries"]["locality.vesta_port"]["def"].Str("region", string.Empty));

            // Weapon, Arena, and Cast collision-free entry remap
            var wpnDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.cannon_105"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": { ""tacsim.weapon.cannon_105"": { ""kind"": ""weapon"", ""def"": { ""label"": ""105 mm cannon"" } } }
            }");
            var clonedWpn = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                wpnDoc, "tacsim.pack.cannon_105", "weapons/cannon_105.json", "rail_120", "120 mm railgun");
            Assert.IsTrue(clonedWpn.Primary.Doc["entries"].ContainsKey("tacsim.weapon.rail_120"));
            Assert.IsFalse(clonedWpn.Primary.Doc["entries"].ContainsKey("tacsim.weapon.cannon_105"));
            Assert.AreEqual("120 mm railgun", clonedWpn.Primary.Doc["entries"]["tacsim.weapon.rail_120"]["def"].Str("label", string.Empty));

            var castDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.cast.vesta_outpost"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""npc.vesta_outpost_dockmaster"": { ""kind"": ""npc"", ""def"": { ""name"": ""Dockmaster"" } },
                    ""npc.vesta_outpost_factor"": { ""kind"": ""npc"", ""def"": { ""name"": ""Factor"" } }
                }
            }");
            var clonedCast = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                castDoc, "tacsim.cast.vesta_outpost", "cast/vesta_outpost.json", "pallas_hub");
            Assert.IsTrue(clonedCast.Primary.Doc["entries"].ContainsKey("npc.pallas_hub_dockmaster"));
            Assert.IsTrue(clonedCast.Primary.Doc["entries"].ContainsKey("npc.pallas_hub_factor"));
            Assert.IsFalse(clonedCast.Primary.Doc["entries"].ContainsKey("npc.vesta_outpost_dockmaster"));

            // Flat tool with full repo path & compound .envelope.json mind suffix parity
            var toolDoc = JsonNode.Parse(@"{ ""version"": 1, ""id"": ""tacsim.tool.drill_core_mk1"", ""label"": ""Mk1 core drill"" }");
            var clonedTool = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                toolDoc, "tacsim.tool.drill_core_mk1", "crates/tacsim/content/tools/drill_core_mk1.json", "drill_core_mk2", "Mk2 Core Drill");
            Assert.AreEqual("tacsim.tool.drill_core_mk2", clonedTool.Primary.Id);
            Assert.AreEqual("tools/drill_core_mk2.json", clonedTool.Primary.RepoPath);
            Assert.AreEqual("tacsim.tool.drill_core_mk2", clonedTool.Primary.Doc.Str("id", string.Empty));
            Assert.AreEqual("Mk2 Core Drill", clonedTool.Primary.Doc.Str("label", string.Empty));

            var envDoc = JsonNode.Parse(@"{ ""id"": ""line_tank"", ""name"": ""Line Tank"", ""rated_class"": ""I"" }");
            var clonedEnv = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                envDoc, "minds/line_tank.envelope.json", "minds/line_tank.envelope.json", "heavy_escort", "Heavy Escort Doctrine");
            Assert.AreEqual("minds/heavy_escort.envelope.json", clonedEnv.Primary.Id);
            Assert.AreEqual("minds/heavy_escort.envelope.json", clonedEnv.Primary.RepoPath);
            Assert.AreEqual("heavy_escort", clonedEnv.Primary.Doc.Str("id", string.Empty));
            Assert.AreEqual("Heavy Escort Doctrine", clonedEnv.Primary.Doc.Str("name", string.Empty));

            // Industry recipe clone renames only the recipe key + hull_kit.<oldKey> without mangling commodity IDs
            var recDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.iron"", ""version"": 3, ""kind"": ""rules_definition"", ""digest"": ""abc"" },
                ""entries"": {
                    ""iron"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Iron smelting"",
                            ""inputs"": [{ ""commodity"": ""iron_ore"", ""units"": 4 }],
                            ""outputs"": [
                                { ""commodity"": ""refined_iron"", ""units"": 2 },
                                { ""commodity"": ""tacsim.hull_kit.iron"", ""units"": 1 }
                            ]
                        }
                    }
                }
            }");
            var clonedRec = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                recDoc, "tacsim.pack.iron", "industry/iron.json", "alloy_plates", "Alloy Plates");
            Assert.IsTrue(clonedRec.Primary.Doc["entries"].ContainsKey("alloy_plates"));
            Assert.IsFalse(clonedRec.Primary.Doc["entries"].ContainsKey("iron"));
            Assert.AreEqual("iron_ore", clonedRec.Primary.Doc["entries"]["alloy_plates"]["def"]["inputs"][0].Str("commodity", string.Empty));
            Assert.AreEqual("refined_iron", clonedRec.Primary.Doc["entries"]["alloy_plates"]["def"]["outputs"][0].Str("commodity", string.Empty));
            Assert.AreEqual("tacsim.hull_kit.alloy_plates", clonedRec.Primary.Doc["entries"]["alloy_plates"]["def"]["outputs"][1].Str("commodity", string.Empty));

            var upperRhai = TacSimPackClonerModel.PreviewCloneTarget("minds/SCOUT.RHAI", "minds/SCOUT.RHAI", "escort_v2");
            Assert.AreEqual("minds/escort_v2.rhai", upperRhai.NewRepoPath);
            Assert.AreEqual("minds/escort_v2.rhai", upperRhai.NewId);

            // PR 227: Post-clone verification, slug-leak scrubber, collision remapper, and 31-domain heal
            var brokenRegDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""region.old_crater"", ""kind"": ""atlas_region"", ""version"": 1, ""requires"": [] },
                ""entries"": {
                    ""region.old_crater"": {
                        ""kind"": ""region"",
                        ""def"": {
                            ""name"": """",
                            ""kind"": ""surface"",
                            ""body"": ""old_crater"",
                            ""extent"": [[0, 0], [400, 400]],
                            ""ground_resolution_cm"": 1000,
                            ""background"": { ""surface"": ""regolith"", ""mix"": [], ""relief_cm"": 0, ""relief_period_cm"": 1000, ""seed"": 2350 },
                            ""theme"": { ""name"": """", ""banned"": [], ""pov_rules"": """" }
                        }
                    },
                    ""locality.base_pad"": {
                        ""kind"": ""locality"",
                        ""def"": { ""name"": ""Base Pad"", ""kind"": ""port"", ""region"": ""region.old_crater"", ""footprint"": [[10, 10], [80, 10], [80, 80], [10, 80]] }
                    }
                }
            }");
            var verifiedReg = TacSimPackClonerModel.CloneAndHealDocumentWithNewSlug(
                brokenRegDoc, "region.old_crater", "atlas/region.old_crater.json", "juno_crater", "", null, null);
            Assert.AreEqual("A", verifiedReg.AfterVerification.Grade);
            Assert.AreEqual(100, verifiedReg.AfterVerification.IntegrityScore);
            Assert.AreEqual(0, verifiedReg.AfterVerification.CollidingEntryIds.Count);
            Assert.AreEqual(0, verifiedReg.AfterVerification.LeakedSlugPaths.Count);
            Assert.IsTrue(verifiedReg.AfterVerification.ReadyToStage);
            Assert.Greater(verifiedReg.TotalFixes, 0);
        }

        [Test]
        public void MindScriptModel_FlagsAHostCallWithTheWrongNumberOfArguments()
        {
            var res = TacSimMindScriptModel.Analyze(
                "fn think(v, c) {\n    let foe = best_hostile(v);\n    fall_back_to_waypoint();\n    goto([1, 2]);\n" +
                "    trace(\"a, b\");\n    lock(clamp(1, (2 + 3), 4));\n}");
            CollectionAssert.AreEqual(
                new[] { "best_hostile with 1 argument(s), it takes 9", "fall_back_to_waypoint with 0 argument(s), it takes 4" },
                res.UnknownCalls);
            Assert.AreEqual(1, res.Warnings.Count);
        }

        [Test]
        public void MindScriptModelAndView_AnalyzesRhaiOpsAndFitsCoreClasses()
        {
            string src = TacSimMindScriptModel.BuildStarterTemplate("escort");
            var analysis = TacSimMindScriptModel.Analyze(src);
            Assert.IsTrue(analysis.HasThinkFn);
            Assert.Contains("lock", analysis.ApiCalls);
            Assert.Contains("fire", analysis.ApiCalls);
            Assert.Contains("escort_engage", analysis.TraceTags);
            Assert.AreEqual("I", analysis.RecommendedClass);
            Assert.AreEqual(0, analysis.Warnings.Count);

            var bad = TacSimMindScriptModel.Analyze("loop { let x = 1; }");
            Assert.IsFalse(bad.HasThinkFn);
            Assert.GreaterOrEqual(bad.Warnings.Count, 3);

            string houseSrc =
                "// Comment with sleep(10) and eval(\"x\") should be ignored\n" +
                "fn march(view, goal) {\n" +
                "    this.goal = goal;\n" +
                "    goto(goal);\n" +
                "}\n" +
                "fn think(view, card) {\n" +
                "    if view.power != \"online\" { startup(); return; }\n" +
                "    let r = ranges(view, card.get(\"band_permille\"), true);\n" +
                "    if health_permille(view) < card.withdraw_permille { this.march(view, entry_cell(view)); return; }\n" +
                "    arm(1, 2, card.get(\"fire_min_permille\"), 15, 0, 0, 400);\n" +
                "}";
            var houseAnalysis = TacSimMindScriptModel.Analyze(houseSrc);
            Assert.Contains("march", houseAnalysis.Functions);
            Assert.Contains("think", houseAnalysis.Functions);
            Assert.Contains("goal", houseAnalysis.MemoryKeys);
            Assert.Contains("band_permille", houseAnalysis.CardParams);
            Assert.Contains("withdraw_permille", houseAnalysis.CardParams);
            Assert.Contains("arm", houseAnalysis.ApiCalls);
            Assert.Contains("goto", houseAnalysis.ApiCalls);
            Assert.AreEqual(0, houseAnalysis.ForbiddenSymbols.Count);
            Assert.AreEqual(0, houseAnalysis.Warnings.Count);

            var badSandbox = TacSimMindScriptModel.Analyze(
                "import \"evil\" as e;\nfn think(v, c) { this.excessively_long_memory_key_name = 1; sleep(5); eval(\"1\"); hold(); }");
            Assert.Contains("import", badSandbox.ForbiddenSymbols);
            Assert.Contains("sleep", badSandbox.ForbiddenSymbols);
            Assert.Contains("eval", badSandbox.ForbiddenSymbols);
            Assert.IsTrue(badSandbox.Warnings.Exists(w => w.Contains("Sandbox-disabled")));
            Assert.IsTrue(badSandbox.Warnings.Exists(w => w.Contains("24 chars")));

            string withBlockComments =
                "/* Block comment with sleep(5) and eval(\"x\") and fn fake() {} */\n" +
                "fn think(view, card) {\n" +
                "    this[\"stance_key\"] = 1;\n" +
                "    let lim = card[\"band_m\"];\n" +
                "    let t = terrain_at([4, 5]);\n" +
                "    let c = clamp(lim, 10, 500);\n" +
                "    if t != () && c > 0 { hold(); }\n" +
                "}";
            var cleanBlock = TacSimMindScriptModel.Analyze(withBlockComments);
            CollectionAssert.AreEqual(new[] { "think" }, cleanBlock.Functions);
            Assert.AreEqual(0, cleanBlock.ForbiddenSymbols.Count);
            Assert.Contains("stance_key", cleanBlock.MemoryKeys);
            Assert.Contains("band_m", cleanBlock.CardParams);
            Assert.Contains("terrain_at", cleanBlock.ApiCalls);
            Assert.Contains("clamp", cleanBlock.ApiCalls);
            Assert.AreEqual(0, cleanBlock.Warnings.Count);

            var unclosedBlock = TacSimMindScriptModel.Analyze("fn think(v, c) { hold(); } /* unclosed");
            Assert.IsTrue(unclosedBlock.Warnings.Exists(w => w.Contains("Unclosed /*")));

            var sbMany = new System.Text.StringBuilder("fn think(v, c) {\n");
            for (int k = 0; k < 35; k++) sbMany.Append("    this.k_").Append(k).Append(" = ").Append(k).Append(";\n");
            sbMany.Append("    hold();\n}");
            var classII = TacSimMindScriptModel.Analyze(sbMany.ToString());
            Assert.IsFalse(classII.CoreFits[0].Fits);
            Assert.IsTrue(classII.CoreFits[1].Fits);
            Assert.AreEqual("II", classII.RecommendedClass);

            // Equality check on this.* is not a write, and string literals never trigger fn/forbidden/loop/API matches
            string strSafe =
                "fn think(v, c) {\n" +
                "    if this.mode == \"patrol\" && this[\"stance\"] == \"hold\" {\n" +
                "        trace(\"fn fake() eval() sleep() for if loop { lock() }\");\n" +
                "        hold();\n" +
                "    }\n" +
                "}";
            var strRes = TacSimMindScriptModel.Analyze(strSafe);
            CollectionAssert.AreEqual(new[] { "think" }, strRes.Functions);
            Assert.AreEqual(0, strRes.MemoryKeys.Count);
            Assert.AreEqual(0, strRes.ForbiddenSymbols.Count);
            Assert.AreEqual(0, strRes.LoopCount);
            Assert.AreEqual(1, strRes.BranchCount);
            Assert.AreEqual(0, strRes.Warnings.Count);
            Assert.IsFalse(strRes.ApiCalls.Contains("lock"));

            var rootGo = new GameObject("TestMindViewRoot");
            try
            {
                var view = new TacSimComponentStudioView(rootGo.transform, null, null);
                var mindDoc = JsonNode.NewObject();
                mindDoc["kind"] = JsonNode.FromString("mind_script");
                mindDoc["repo_path"] = JsonNode.FromString("minds/kirkwood_picket.rhai");
                mindDoc["source"] = JsonNode.FromString(src);
                view.Refresh(mindDoc, string.Empty, ContentStudioCatalog.Empty());
                Assert.AreEqual(ComponentDocShape.MindScript, view.CurrentShape);
                Assert.IsNotNull(view.LastMindAnalysis);
                Assert.AreEqual(3, view.ActiveBarCount);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void SemanticBreakingChangeClassifier_DetectsHazardsAndModalExportsChecklist()
        {
            var baseDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.unit_a"", ""version"": 2, ""requires"": [{ ""id"": ""tacsim.pack.cannon_105"", ""version"": 1 }] },
                ""entries"": {
                    ""tacsim.unit.a"": { ""kind"": ""unit"", ""def"": { ""armor"": 400 } },
                    ""tacsim.unit.removed"": { ""kind"": ""unit"", ""def"": { ""armor"": 100 } }
                }
            }");
            var nextDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.unit_a"", ""version"": 2, ""requires"": [] },
                ""entries"": {
                    ""tacsim.unit.a"": { ""kind"": ""unit"", ""def"": { ""armor"": 900 } }
                }
            }");

            var go = new GameObject("TestModalBreakingAudit");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                modal.Workspace.StageEdit("tacsim.pack.unit_a", "units/unit_a.json", baseDoc, nextDoc, 2);

                var rep = modal.RunWorkspaceBreakingChangeAudit();
                Assert.IsNotNull(rep);
                Assert.AreSame(rep, modal.LastBreakingChangeReport);
                Assert.AreEqual("major", rep.SemverBump);
                Assert.AreEqual("critical", rep.RiskTier);
                Assert.AreEqual(2, rep.BreakingCount);
                Assert.AreEqual(2, rep.CautionCount);
                Assert.IsFalse(rep.SafeForFastMerge);

                string md = modal.ExportWorkspaceMigrationMarkdown();
                StringAssert.Contains("### Migration Risk & SemVer Assessment", md);
                StringAssert.Contains("ENTRY_DELETED", md);
                StringAssert.Contains("LATCHED_INPLACE_EDIT", md);
                StringAssert.Contains("- [ ]", md);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void VariantFamilyBatchCloner_ClonesHealsAndGuardsIntraBatchDuplicates()
        {
            var specs = TacSimPackClonerModel.ParseVariantFamilySpecs("juno_crater:Juno Crater, pallas_basin:Pallas Basin, juno_crater:Dup");
            Assert.AreEqual(3, specs.Count);
            var srcDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""region.old_crater"", ""kind"": ""atlas_region"", ""version"": 1, ""requires"": [] },
                ""entries"": {
                    ""region.old_crater"": {
                        ""kind"": ""region"",
                        ""def"": {
                            ""name"": """", ""kind"": ""surface"", ""body"": ""old_crater"",
                            ""extent"": [[0, 0], [400, 400]], ""ground_resolution_cm"": 1000,
                            ""background"": { ""surface"": ""regolith"", ""mix"": [], ""relief_cm"": 0, ""relief_period_cm"": 1000, ""seed"": 2350 },
                            ""theme"": { ""name"": """", ""banned"": [], ""pov_rules"": """" }
                        }
                    }
                }
            }");

            var batch = TacSimPackClonerModel.CloneVariantFamilyBatch(
                srcDoc, "region.old_crater", "atlas/region.old_crater.json", specs, null, null);
            Assert.AreEqual(3, batch.RequestedCount);
            Assert.AreEqual(2, batch.ReadyCount);
            Assert.AreEqual(1, batch.DuplicateTargetCount);
            Assert.IsNotNull(batch.CombinedWizardResult);
            Assert.AreEqual("region.juno_crater", batch.CombinedWizardResult.Primary.Id);
            Assert.AreEqual(1, batch.CombinedWizardResult.Companions.Count);
            Assert.AreEqual("region.pallas_basin", batch.CombinedWizardResult.Companions[0].Id);
            StringAssert.Contains("### Variant Family Clone Batch", batch.MarkdownSummary);
        }
    }
}
