using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public class TacSimWorkspaceQualityRollupTests
    {
        private static List<StagedContentFile> MakeMixedBrokenWorkspace()
        {
            return new List<StagedContentFile>
            {
                new StagedContentFile
                {
                    Id = "neighborhood.broken_hub",
                    RepoPath = "atlas/neighborhood.broken_hub.json",
                    CurrentDoc = TacSimStationTestGround.Give(JsonNode.Parse(@"{
                        ""manifest"": { ""id"": ""neighborhood.broken_hub"", ""version"": 1, ""kind"": ""neighborhood"" },
                        ""entries"": {
                            ""neighborhood"": { ""kind"": ""neighborhood"", ""def"": { ""name"": ""Broken Hub"", ""region"": ""sol"", ""setting"": ""station"" } },
                            ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""name"": ""Hub"", ""floors"": [{ ""index"": 0, ""name"": ""Deck 0"", ""z_offset_m"": 0, ""height_m"": 4.5 }] } },
                            ""room.dock"": {
                                ""kind"": ""room"",
                                ""def"": {
                                    ""name"": ""Main Dock"", ""short_desc"": """",
                                    ""desc"": ""You see warp hulls landing on gravity plating."",
                                    ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] },
                                    ""footprint"": { ""rect"": [[0, 0], [20, 20]] }, ""markers"": [""port.dock""], ""details"": {}
                                }
                            },
                            ""room.orphan"": {
                                ""kind"": ""room"",
                                ""def"": {
                                    ""name"": ""Orphan Vault"", ""short_desc"": ""Vault."", ""desc"": ""Short."",
                                    ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] },
                                    ""footprint"": { ""rect"": [[40, 0], [60, 20]] }, ""details"": {}
                                }
                            }
                        }
                    }")),
                },
                new StagedContentFile
                {
                    Id = "tacsim.goods.table",
                    RepoPath = "market/goods.json",
                    CurrentDoc = JsonNode.Parse(@"{
                        ""version"": 10, ""measures"": [],
                        ""goods"": [{
                            ""id"": ""metals"", ""label"": ""Metals"", ""family"": ""metals"", ""class"": ""trade"",
                            ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.bulk"",
                            ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 0
                        }]
                    }"),
                },
                new StagedContentFile
                {
                    Id = "tacsim.market.workshop_tariff",
                    RepoPath = "market/workshop_tariff.json",
                    CurrentDoc = JsonNode.Parse(@"{
                        ""version"": 99,
                        ""tariff"": {
                            ""cost_per_structural_point_repair"": 0,
                            ""duration_ic_per_structural_point_repair"": 36,
                            ""base_cost_reconstruct_section"": 80000,
                            ""base_duration_ic_reconstruct_section"": 28800,
                            ""cost_repair_component"": 20000,
                            ""duration_ic_repair_component"": 7200,
                            ""labor_cost_replace_component"": 40000,
                            ""duration_ic_replace_component"": 14400,
                            ""cost_per_ammo_round"": 25,
                            ""duration_ic_rearm_component"": 1800,
                            ""min_multiplier_permille"": 2500,
                            ""max_multiplier_permille"": 500
                        }
                    }"),
                },
                new StagedContentFile
                {
                    Id = "tacsim.relays.service",
                    RepoPath = "relays/service-v1.json",
                    CurrentDoc = JsonNode.Parse(@"{
                        ""policy"": {
                            ""version"": 1, ""bytes_per_unit"": 128, ""short_message_bytes"": 64,
                            ""burst_units"": 1, ""standard_delay_s"": 600, ""deferred_min_s"": 300,
                            ""window_period_s"": 86400, ""window_start_s"": 0, ""window_duration_s"": 3600, ""aging_s"": 0
                        },
                        ""scandal_title"": ""Delays"", ""scandal_summary"": ""Traffic waits."",
                        ""retail"": { ""version"": 1, ""standard_minor"": 500, ""priority_minor"": 100, ""quote_secs"": 0, ""reservation_secs"": 60 },
                        ""billing"": {
                            ""tariff"": { ""version"": 1, ""period_secs"": 86400, ""standard_minor"": 5000, ""priority_minor"": 2000, ""sovereign_minor"": 1000, ""quote_secs"": 0 },
                            ""governments"": [{ ""port"": ""ceres_port"", ""institution"": ""registry"", ""government"": ""Freeport"" }]
                        }
                    }"),
                },
                new StagedContentFile
                {
                    Id = "minds/patrol.rhai",
                    RepoPath = "minds/patrol.rhai",
                    CurrentDoc = JsonNode.Parse(@"{ ""kind"": ""mind_script"", ""source"": ""fn think() {}\n"" }"),
                },
            };
        }

        [Test]
        public void DetectsAllSupportedPackDomainsAndUnsupportedScripts()
        {
            Assert.AreEqual("station", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""room.a"":{""kind"":""room"",""def"":{}}}}"), "atlas/neighborhood.x.json"));
            Assert.AreEqual("unit", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""u1"":{""kind"":""unit"",""def"":{}}}}"), "units/tank.json"));
            Assert.AreEqual("quest", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""q1"":{""kind"":""quest"",""def"":{}}}}"), "quests/arc.json"));
            Assert.AreEqual("look", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""doll"":{},""sprites"":{}}"), "looks/tank.json"));
            Assert.AreEqual("space_fit", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""f1"":{""kind"":""space_fit"",""def"":{}}}}"), "space/fits.json"));
            Assert.AreEqual("governed_hardware", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""h1"":{""kind"":""hardware_catalogue"",""def"":{}}}}"), "hardware/governed_hardware.json"));
            Assert.AreEqual("corridor", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""p1"":{""kind"":""port"",""def"":{}}}}"), "lane/ceres.json"));
            Assert.AreEqual("goods", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""version"":10,""goods"":[]}"), "market/goods.json"));
            Assert.AreEqual("industry", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""r1"":{""kind"":""recipe"",""def"":{}}}}"), "industry/recipes.json"));
            Assert.AreEqual("hull_layup", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""h1"":{""kind"":""hull_layup"",""def"":{}}}}"), "industry/hulls.json"));
            Assert.AreEqual("charter", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""c1"":{""kind"":""crew_contract"",""def"":{}}}}"), "charters/crew.json"));
            Assert.AreEqual("relay_service", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""policy"":{},""billing"":{}}"), "relays/service-v1.json"));
            Assert.AreEqual("proving_conduct", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""cases"":[],""escort_cases"":[]}"), "proving/conduct.json"));
            Assert.AreEqual("arena", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""a1"":{""kind"":""arena"",""def"":{}}}}"), "arenas/basin.json"));
            Assert.AreEqual("outer_bodies", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""b1"":{""kind"":""body"",""def"":{}}}}"), "sky/outer_bodies.json"));
            Assert.AreEqual("ground_weapon", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""w1"":{""kind"":""weapon"",""def"":{}}}}"), "weapons/guns.json"));
            Assert.AreEqual("space_mount", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""m1"":{""kind"":""space_mount"",""def"":{}}}}"), "space/mounts.json"));
            Assert.AreEqual("sensor_ew", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""s1"":{""kind"":""sensor"",""def"":{}}}}"), "sensors/ew.json"));
            Assert.AreEqual("ballistics_power", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""entries"":{""c1"":{""kind"":""core"",""def"":{}}}}"), "cores/pack.json"));
            Assert.AreEqual("workshop_tariff", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""tariff"":{}}"), "market/workshop_tariff.json"));
            Assert.AreEqual("cab_templates", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""templates"":{}}"), "industry/cab_templates.json"));
            Assert.AreEqual("resource_table", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""version"":1,""resources"":[]}"), "resources.json"));
            Assert.AreEqual("mining_tool", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""version"":1,""id"":""drill"",""role"":{}}"), "tools/drill_core_mk1.json"));
            Assert.AreEqual("raiders_table", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""raiders"":[]}"), "field/raiders.json"));
            Assert.AreEqual("proving_scenarios", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""scenarios"":[]}"), "proving/scenarios.json"));
            Assert.AreEqual("picket_cast", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""corvette"":{},""raider"":{}}"), "space/picket_cast.json"));
            Assert.AreEqual("mind_envelope", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""schema"":{""sections"":[]}}"), "minds/acceptance/field_pilot.envelope.json"));
            Assert.AreEqual("mind_manifest", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""rated_class"":""I"",""ops_ceiling"":1500}"), "minds/kirkwood_picket.json"));
            Assert.AreEqual("unsupported", TacSimWorkspaceQualityRollupModel.DetectPackDomain(JsonNode.Parse(@"{""kind"":""mind_script"",""source"":""""}"), "minds/patrol.rhai"));
        }

        [Test]
        public void AggregatesRollupAndHealsThePacksWhoseHealerKeepsTheRuleOnce()
        {
            var files = MakeMixedBrokenWorkspace();
            files.Add(new StagedContentFile
            {
                Id = "tacsim.quests.chain", RepoPath = "quests/chain.json",
                CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.quests.chain"" }, ""entries"": {
                    ""quest.a"": { ""kind"": ""quest"", ""def"": { ""npc"": ""npc.x"", ""title"": ""A"", ""prerequisite"": ""open"", ""checkpoints"": [] } },
                    ""quest.b"": { ""kind"": ""quest"", ""def"": { ""npc"": ""npc.x"", ""title"": ""B"", ""prerequisite"": { ""completed"": { ""quest"": ""quest.a"" } }, ""checkpoints"": [] } } } }"),
            });
            var before = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(files, null);
            Assert.AreEqual(6, before.TotalFiles);
            Assert.AreEqual(5, before.AuditedFiles);
            Assert.AreEqual(1, before.UnsupportedFiles);
            Assert.AreEqual(5, before.BlockedFiles);
            Assert.AreEqual(0, before.PassingFiles);
            // The healers of the other three would also change legal fields, so Heal All leaves those packs alone.
            Assert.AreEqual(2, before.HealableFiles);
            Assert.IsFalse(before.ReadyForRelease);
            Assert.That(before.MarkdownSummary, Does.Contain("## Workspace Content Quality Rollup"));

            var healed = TacSimWorkspaceQualityRollupModel.HealStagedPacks(files, null);
            Assert.IsTrue(healed.Healed);
            CollectionAssert.AreEqual(new[] { "tacsim.quests.chain", "tacsim.relays.service" }, healed.HealedFiles.ConvertAll(f => f.Id));
            Assert.AreEqual(6, healed.TotalActions);
            Assert.AreEqual("tacsim.quests.chain/quest.a",
                healed.HealedFiles[0].NextDoc["entries"]["quest.b"]["def"]["prerequisite"]["completed"].Str("quest"));
            Assert.AreEqual(1, healed.ReportAfter.PassingFiles);
            StringAssert.DoesNotMatch("Grade|[Rr]eady|Blocked", healed.Summary + healed.ReportAfter.MarkdownSummary);

            var updatedById = new Dictionary<string, JsonNode>();
            for (int i = 0; i < healed.HealedFiles.Count; i++)
                updatedById[healed.HealedFiles[i].Id] = healed.HealedFiles[i].NextDoc;
            var nextFiles = new List<StagedContentFile>();
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                nextFiles.Add(new StagedContentFile
                {
                    Id = f.Id,
                    RepoPath = f.RepoPath,
                    CurrentDoc = updatedById.TryGetValue(f.Id, out var nd) ? nd : f.CurrentDoc,
                });
            }
            var second = TacSimWorkspaceQualityRollupModel.HealStagedPacks(nextFiles, null);
            Assert.IsFalse(second.Healed);
            Assert.AreEqual(0, second.TotalActions);
        }

        [Test]
        public void AnalyzeAndHealRollup_CoversCastAndRelayNetworkDomainsAndLeavesBothAlone()
        {
            var cat = ContentStudioCatalog.Empty();
            var st = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4, LatchedVersion = 4 };
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c04_concourse", Name = "Concourse", Zone = "public" });
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c15_maintenance", Name = "Maintenance", Zone = "restricted" });
            cat.Stations.Add(st);

            var castDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.cast.test"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""npc.clerk"": {
                        ""kind"": ""npc"",
                        ""def"": {
                            ""name"": """",
                            ""room_pack"": ""neighborhood.ceres_freeport"",
                            ""room"": ""room.missing"",
                            ""tier"": ""minor"",
                            ""tags"": [],
                            ""profile"": { ""persona"": ""Short"", ""speech_style"": """", ""interfaces"": [""quest""], ""command_refs"": [], ""fallback"": [] }
                        }
                    }
                }
            }");
            var relayDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.relay.test"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""network"": {
                        ""kind"": ""relay_network"",
                        ""def"": {
                            ""operator"": ""Freeport Relay"",
                            ""nodes"": {
                                ""ceres"": {
                                    ""label"": ""Ceres"",
                                    ""place"": { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.deleted"" },
                                    ""coverage"": [{ ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c04_concourse"" }]
                                }
                            },
                            ""links"": []
                        }
                    }
                }
            }");

            Assert.AreEqual("cast", TacSimWorkspaceQualityRollupModel.DetectPackDomain(castDoc, "cast/test.json"));
            Assert.AreEqual("relay_network", TacSimWorkspaceQualityRollupModel.DetectPackDomain(relayDoc, "relays/luna_ceres.json"));

            var files = new List<StagedContentFile>
            {
                new StagedContentFile { Id = "tacsim.cast.test", RepoPath = "cast/test.json", CurrentDoc = castDoc },
                new StagedContentFile { Id = "tacsim.relay.test", RepoPath = "relays/luna_ceres.json", CurrentDoc = relayDoc },
            };

            var before = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(files, cat);
            Assert.AreEqual(2, before.AuditedFiles);
            Assert.AreEqual(2, before.BlockedFiles);
            Assert.IsFalse(before.ReadyForRelease);

            var heal = TacSimWorkspaceQualityRollupModel.HealStagedPacks(files, cat);
            Assert.IsFalse(heal.Healed);
            Assert.AreEqual(0, before.HealableFiles);
        }

        [Test]
        public void ARowWithErrorsAndNothingToHeal_NamesItsFirstError()
        {
            var lane = JsonNode.Parse(System.IO.File.ReadAllText(TacSimStudioHealersTests.ContentPath("lane/ceres_phobos.json")));
            var files = new[] { new StagedContentFile { Id = "tacsim.lane", RepoPath = "lane/ceres_phobos.json", CurrentDoc = lane } };
            Assert.AreEqual(0, TacSimWorkspaceQualityRollupModel.AnalyzeRollup(files, null).Rows[0].ErrorCount);
            lane["entries"]["ceres_aitken"]["def"]["to"] = JsonNode.FromString("nowhere");
            var row = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(files, null).Rows[0];
            Assert.Greater(row.ErrorCount, 0);
            Assert.AreEqual("Route 'ceres_aitken' destination 'nowhere' not found.", row.NextAction);

            var quest = new[]
            {
                new StagedContentFile
                {
                    Id = "tacsim.quests.a", RepoPath = "quests/a.json",
                    CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.quests.a"" }, ""entries"": { ""quest.a"": { ""kind"": ""quest"", ""def"": { ""npc"": ""npc.x"", ""title"": ""A"", ""prerequisite"": ""open"", ""checkpoints"": [] } } } }"),
                },
            };
            Assert.AreEqual("Quest 'A' has 0 checkpoints.", TacSimWorkspaceQualityRollupModel.AnalyzeRollup(quest, null).Rows[0].NextAction);
        }

        [Test]
        public void AnalyzeQualityDelta_And_RunWorkspaceReleasePipeline_PrunesAndEmbedsPrBodyAndHealsNothing()
        {
            string cleanDrillJson = @"{
                ""version"": 1,
                ""id"": ""tacsim.tool.drill_core_mk1"",
                ""label"": ""Mk1 core drill"",
                ""role"": { ""drill"": { ""cycle_s"": 1800, ""rock_factor"": 2, ""energy_cu"": 2000, ""yield_t"": { ""lean"": 1, ""fair"": 2, ""rich"": 3 } } },
                ""note"": ""Standard Mk1 drill.""
            }";
            var regressedDrill = JsonNode.Parse(@"{
                ""version"": 1,
                ""id"": ""tacsim.tool.drill_core_mk1"",
                ""label"": """",
                ""role"": { ""drill"": { ""cycle_s"": 0, ""rock_factor"": 0, ""energy_cu"": 0, ""yield_t"": { ""lean"": 0, ""fair"": 0, ""rich"": 0 } } }
            }");

            var files = new List<StagedContentFile>
            {
                new StagedContentFile
                {
                    Id = "tacsim.tool.drill_core_mk1",
                    RepoPath = "tools/drill_core_mk1.json",
                    BaselinePrettyJson = cleanDrillJson,
                    CurrentDoc = regressedDrill,
                },
                new StagedContentFile
                {
                    Id = "tacsim.tool.unchanged",
                    RepoPath = "tools/unchanged.json",
                    BaselinePrettyJson = cleanDrillJson,
                    CurrentDoc = JsonNode.Parse(cleanDrillJson),
                    IsChecked = true,
                    Digest = "sig",
                },
            };

            var deltaBefore = TacSimWorkspaceQualityRollupModel.AnalyzeQualityDelta(files, null);
            Assert.IsTrue(deltaBefore.HasRegressions);
            Assert.AreEqual(1, deltaBefore.RegressedCount);
            Assert.AreEqual("tacsim.tool.drill_core_mk1", deltaBefore.RegressedFileIds[0]);
            Assert.Less(deltaBefore.NetScoreDelta, 0);

            var pipe = TacSimWorkspaceQualityRollupModel.RunWorkspaceReleasePipeline(files, null, null);
            Assert.IsTrue(pipe.Changed);
            Assert.AreEqual(1, pipe.PrunedIds.Count);
            Assert.AreEqual("tacsim.tool.unchanged", pipe.PrunedIds[0]);
            Assert.AreEqual(1, pipe.RegressionsBefore);
            Assert.AreEqual(1, pipe.RegressionsAfter);
            StringAssert.Contains("### Content Studio advice (30 domains)", pipe.ComposedPrBody);
            StringAssert.Contains("Change since the baseline:", pipe.ComposedPrBody);

            var second = TacSimWorkspaceQualityRollupModel.RunWorkspaceReleasePipeline(pipe.Files, null, null);
            Assert.IsFalse(second.Changed);
            Assert.AreEqual(0, second.TotalActions);
        }

        [Test]
        public void AuditWorkspaceCatalogExecutiveMatrix_AggregatesMultiDomainPacksAndExportsModalDossier()
        {
            var modal = new TacSimContentStudioModal();
            var batteryDoc = JsonNode.Parse(@"{
                ""version"": 1,
                ""id"": ""tacsim.tool.battery_mk1"",
                ""label"": ""Mk1 rig battery"",
                ""role"": { ""battery"": { ""capacity_cu"": 100000, ""bay_recharge_cu_per_ic_hour"": 50000, ""drive_cu_per_nominal_cell"": 15, ""reserve_permille"": 50 } },
                ""note"": ""Standard Mk1 rig battery.""
            }");
            var drillDoc = JsonNode.Parse(@"{
                ""version"": 1,
                ""id"": ""tacsim.tool.drill_core_mk1"",
                ""label"": ""Mk1 core drill"",
                ""role"": { ""drill"": { ""cycle_s"": 1800, ""rock_factor"": 2, ""energy_cu"": 2000, ""yield_t"": { ""lean"": 1, ""fair"": 2, ""rich"": 3 } } },
                ""note"": ""Standard Mk1 core drill.""
            }");
            var scannerDoc = JsonNode.Parse(@"{
                ""version"": 1,
                ""id"": ""tacsim.tool.scanner_mk1"",
                ""label"": ""Mk1 survey mast"",
                ""role"": { ""scanner"": { ""scan_s"": 600, ""scan_radius_cells"": 48, ""mast_cm"": 250, ""scan_cu"": 1000, ""sound_s"": 1200, ""sound_radius_cells"": 16, ""quiet_radius_cells"": 8, ""sound_cu"": 2000 } },
                ""note"": ""Standard Mk1 survey mast.""
            }");

            modal.Workspace.StageEdit("tacsim.tool.battery_mk1", "tools/battery_mk1.json", null, batteryDoc);
            modal.Workspace.StageEdit("tacsim.tool.drill_core_mk1", "tools/drill_core_mk1.json", null, drillDoc);
            modal.Workspace.StageEdit("tacsim.tool.scanner_mk1", "tools/scanner_mk1.json", null, scannerDoc);

            var exec = modal.AuditWorkspaceExecutiveMatrix();
            Assert.AreEqual(15, exec.TotalSupportedDomains);
            Assert.AreEqual(1, exec.EvaluatedDomainCount);
            Assert.AreEqual(3, exec.TotalStagedFiles);
            Assert.AreEqual("CONDITIONAL", exec.Verdict);
            Assert.AreEqual("A", exec.Grade);
            Assert.GreaterOrEqual(exec.ExecutiveScore, 90);
            Assert.AreEqual(0, exec.TotalErrors);
            Assert.Greater(exec.TotalWarnings, 0);
            Assert.Greater(exec.RemediationPlan.Count, 0);
            Assert.AreEqual(exec.RemediationPlan.Count, exec.AutoHealableActionCount + exec.ManualActionCount);
            Assert.AreSame(exec, modal.LastWorkspaceExecutiveMatrix);
            StringAssert.Contains("Executive Catalog Matrix:", modal.StatusMessage);

            string md = modal.ExportWorkspaceExecutiveDossierMarkdown();
            StringAssert.Contains("## Content Studio Executive Catalog Matrix Dossier", md);
            StringAssert.Contains("Surface Mining & Field-Ops Suite", md);
            StringAssert.Contains("### Prioritized Remediation Plan", md);

            var empty = TacSimWorkspaceQualityRollupModel.AuditWorkspaceCatalogExecutiveMatrix(null, null);
            Assert.AreEqual(15, empty.TotalSupportedDomains);
            Assert.AreEqual(0, empty.EvaluatedDomainCount);
            Assert.AreEqual(0, empty.RemediationPlan.Count);
            Assert.AreEqual("NO_MATRIX_DOMAINS", empty.Verdict);
            Assert.AreEqual("F", empty.Grade);
        }

        [Test]
        public void AuditWorkspaceExecutiveMatrixDelta_DetectsRegressionsAndExportsModalGateMarkdown()
        {
            var modal = new TacSimContentStudioModal();
            var batteryDoc = JsonNode.Parse(@"{
                ""version"": 1,
                ""id"": ""tacsim.tool.battery_mk1"",
                ""label"": ""Mk1 rig battery"",
                ""role"": { ""battery"": { ""capacity_cu"": 100000, ""bay_recharge_cu_per_ic_hour"": 50000, ""drive_cu_per_nominal_cell"": 15, ""reserve_permille"": 50 } },
                ""note"": ""Standard Mk1 rig battery.""
            }");
            var goodDrillDoc = JsonNode.Parse(@"{
                ""version"": 1,
                ""id"": ""tacsim.tool.drill_core_mk1"",
                ""label"": ""Mk1 core drill"",
                ""role"": { ""drill"": { ""cycle_s"": 1800, ""rock_factor"": 2, ""energy_cu"": 2000, ""yield_t"": { ""lean"": 1, ""fair"": 2, ""rich"": 3 } } },
                ""note"": ""Standard Mk1 core drill.""
            }");
            var badDrillDoc = JsonNode.Parse(@"{
                ""version"": 1,
                ""id"": ""tacsim.tool.drill_core_mk1"",
                ""label"": """",
                ""role"": { ""drill"": { ""cycle_s"": 0, ""rock_factor"": 0, ""energy_cu"": 999999, ""yield_t"": { ""lean"": 0, ""fair"": 0, ""rich"": 0 } } }
            }");
            var scannerDoc = JsonNode.Parse(@"{
                ""version"": 1,
                ""id"": ""tacsim.tool.scanner_mk1"",
                ""label"": ""Mk1 survey mast"",
                ""role"": { ""scanner"": { ""scan_s"": 600, ""scan_radius_cells"": 48, ""mast_cm"": 250, ""scan_cu"": 1000, ""sound_s"": 1200, ""sound_radius_cells"": 16, ""quiet_radius_cells"": 8, ""sound_cu"": 2000 } },
                ""note"": ""Standard Mk1 survey mast.""
            }");

            modal.Workspace.StageEdit("tacsim.tool.battery_mk1", "tools/battery_mk1.json", batteryDoc, batteryDoc);
            modal.Workspace.StageEdit("tacsim.tool.drill_core_mk1", "tools/drill_core_mk1.json", goodDrillDoc, badDrillDoc);
            modal.Workspace.StageEdit("tacsim.tool.scanner_mk1", "tools/scanner_mk1.json", scannerDoc, scannerDoc);

            var delta = modal.AuditWorkspaceExecutiveMatrixDelta();
            Assert.AreEqual("FAIL_REGRESSION", delta.GateVerdict);
            Assert.IsTrue(delta.HasRegressions);
            Assert.AreEqual(1, delta.RegressedDomainCount);
            Assert.AreEqual("field_ops", delta.RegressedDomainIds[0]);
            Assert.AreSame(delta, modal.LastWorkspaceExecutiveDelta);
            StringAssert.Contains("Cross-Domain Matrix Gate [Fail (Regression)]", modal.StatusMessage);

            string md = modal.ExportWorkspaceExecutiveDeltaMarkdown();
            StringAssert.Contains("## Cross-Domain Executive Matrix Regression Gate", md);
            StringAssert.Contains("Surface Mining & Field-Ops Suite", md);
        }

        // B-196: the rollup checks a picket's pin against the doctrine that the workspace holds.
        [Test]
        public void Rollup_ReportsAndHealsAPicketPinThatAStagedDoctrineLeftBehind()
        {
            JsonNode cast = TacSimEncounterStudioTests.Shipped("space", "picket_cast.json");
            string source = TacSimContentWizardGoldenTests.ReadText("content", "minds", "belt_raider.rhai");
            JsonNode Script(string text)
            {
                var doc = JsonNode.NewObject();
                doc["kind"] = JsonNode.FromString("mind_script");
                doc["repo_path"] = JsonNode.FromString("minds/belt_raider.rhai");
                doc["source"] = JsonNode.FromString(text);
                return doc;
            }
            var castFile = new StagedContentFile
            {
                Id = "cast", RepoPath = "space/picket_cast.json", BaselinePrettyJson = cast.ToPrettyJson(), CurrentDoc = cast,
            };
            var staged = new List<StagedContentFile>
            {
                castFile,
                new StagedContentFile
                {
                    Id = "mind", RepoPath = "minds/belt_raider.rhai",
                    BaselinePrettyJson = Script(source).ToPrettyJson(), CurrentDoc = Script(source + "\n// later\n"),
                },
            };

            var alone = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(new[] { castFile }).Rows[0];
            Assert.AreEqual(0, alone.ErrorCount);
            Assert.AreEqual("Doctrine digest not checked: its script is not staged", alone.NextAction);

            var row = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(staged).Rows.Find(r => r.Id == "cast");
            Assert.AreEqual(1, row.ErrorCount);
            Assert.AreEqual(1, row.AutoFixableCount);
            Assert.IsFalse(row.ReadyForRelease);
            CollectionAssert.AreEqual(new[] { "cast" }, TacSimWorkspaceQualityRollupModel.AnalyzeQualityDelta(staged).RegressedFileIds);
            var matrixRow = TacSimWorkspaceQualityRollupModel.AuditWorkspaceExecutiveMatrixDelta(staged).Rows
                .Find(r => r.DomainId == "encounters_proving");
            Assert.AreEqual("regressed", matrixRow.Trend);

            var healed = TacSimWorkspaceQualityRollupModel.HealStagedPacks(staged);
            Assert.AreEqual(1, healed.HealedFilesCount);
            Assert.AreEqual(1, healed.TotalActions);
            Assert.AreEqual(0, healed.ReportAfter.TotalErrors);

            // A clone or a batch hands over one file and names the rest: the doctrine among them counts too.
            var beside = TacSimWorkspaceQualityRollupModel.HealStagedPacks(
                new[] { castFile }, null, new[] { staged[1] });
            Assert.AreEqual(1, beside.HealedFilesCount);
            Assert.AreEqual(0, beside.ReportAfter.TotalErrors);
        }
    }
}
