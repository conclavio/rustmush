using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimEncounterStudioTests
    {
        [Test]
        public void EncounterModelAndView_AnalyzeRaidersScenariosAndPicketCast()
        {
            var raidersDoc = JsonNode.Parse(@"{
                ""schema"": 5,
                ""raiders"": [
                    {
                        ""id"": ""tacsim.raider.ahuna_skulks"",
                        ""label"": ""Skulk raiders"",
                        ""leader"": ""Varga Teodor"",
                        ""organization"": ""Skulk Syndicate"",
                        ""resolve_permille"": 400,
                        ""site"": ""ahuna_port"",
                        ""carrier"": { ""cell"": [28, -2], ""ramp"": [31, -2] },
                        ""units"": [{ ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Skulk One"" }],
                        ""director"": { ""presence_flights"": 3, ""ore_kg"": 1000 }
                    }
                ]
            }");
            Assert.AreEqual(ComponentDocShape.RaidersTable, TacSimContentStudioModel.DetectComponentDocShape(raidersDoc));

            var scenariosDoc = JsonNode.Parse(@"{
                ""format"": 1,
                ""ground"": ""tacsim.arena.proving_ground"",
                ""chassis"": { ""I"": ""tacsim.unit.line_tank"", ""II"": ""tacsim.unit.line_tank"", ""III"": ""tacsim.unit.heavy_mk1"" },
                ""scenarios"": [
                    { ""name"": ""duel"", ""mode"": ""skirmish"", ""red"": [[100, 97]], ""blue"": [[150, 97]] }
                ]
            }");
            Assert.AreEqual(ComponentDocShape.ProvingScenarios, TacSimContentStudioModel.DetectComponentDocShape(scenariosDoc));

            var picketDoc = JsonNode.Parse(@"{
                ""corvette"": { ""commander"": ""C"", ""hull_name"": ""Corvette"", ""doctrine"": ""kirkwood_picket"", ""doctrine_sha256"": ""00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e"", ""pos_m"": [-6000, 400, 0], ""vel_mmps"": [13800, 0, 0] },
                ""raider"": { ""commander"": ""R"", ""hull_name"": ""Raider"", ""doctrine"": ""belt_raider"", ""doctrine_sha256"": ""47ca72c7efdaabd92c741850138258314966394fa9ee501309ce7140f05ccbe4"", ""pos_m"": [120000, 0, 0], ""vel_mmps"": [-20000, 0, 0] },
                ""interdictor"": { ""commander"": ""I"", ""hull_name"": ""Interdictor"", ""doctrine"": ""interdictor_patrol"", ""doctrine_sha256"": ""dce6882f4a92a7f69aab1cee83a314e9bcbb458a46e43d94eb0d87d052256eda"", ""pos_m"": [18000, 0, 0], ""vel_mmps"": [-20000, 0, 0] },
                ""drone"": { ""doctrine"": ""drone_mining"", ""doctrine_sha256"": ""f4dc7cde619e84175685b66d228a19c2c66001d114b6d94f70e8d026627eda04"" }
            }");
            Assert.AreEqual(ComponentDocShape.PicketCast, TacSimContentStudioModel.DetectComponentDocShape(picketDoc));

            var host = new GameObject("HostEnc");
            var view = new TacSimComponentStudioView(host.transform, null, (_, __) => { });

            view.Refresh(raidersDoc, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastRaidersReport);
            Assert.AreEqual(3, view.LastRaidersReport.Parties[0].RampChebyshevDist);
            Assert.IsTrue(view.LastRaidersReport.Parties[0].RampValid);

            view.Refresh(scenariosDoc, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastScenariosReport);
            Assert.AreEqual(500, view.LastScenariosReport.Scenarios[0].EngagementDistanceM);

            view.Refresh(picketDoc, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastPicketReport);
            Assert.AreEqual(0, view.LastPicketReport.Warnings.Count);
            Assert.Greater(view.LastPicketReport.ClosingSpeedMs, 30.0);
            Assert.Less(view.LastPicketReport.ClosestApproachKm, 1.0);
            Object.DestroyImmediate(host);
        }

        [Test]
        public void EncounterCrossPackAuditorsAndOneClickRepairs_HealRaidersScenariosAndPicketIntercept()
        {
            var catalog = ContentStudioCatalog.Empty();
            catalog.Ports.Add(new StudioPortEntry { Id = "ahuna_port" });
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray" });
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank" });
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.heavy_mk1" });
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.corvette" });
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.raider_heavy" });

            JsonNode committed = null;
            var host = new GameObject("HostEncAudit");
            var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => committed = doc);

            var brokenRaiders = JsonNode.Parse(@"{
                ""schema"": 5,
                ""raiders"": [{
                    ""id"": ""tacsim.raider.test"",
                    ""label"": ""Broken"",
                    ""resolve_permille"": 1500,
                    ""site"": ""ahuna_port"",
                    ""carrier"": { ""unit"": ""tacsim.unit.dray"", ""cell"": [10, 10], ""ramp"": [30, 10] },
                    ""units"": [{ ""unit"": ""tacsim.unit.line_tank"", ""name"": ""One"", ""heading_mdeg"": -90000 }],
                    ""director"": { ""cooldown_ic_s"": 0, ""threat"": 5 }
                }]
            }");
            view.Refresh(brokenRaiders, string.Empty, catalog);
            Assert.GreaterOrEqual(view.LastEncounterAudit.ErrorCount, 2);
            Assert.GreaterOrEqual(view.TriggerRepairRaiders(), 4);
            view.Refresh(committed, string.Empty, catalog);
            Assert.AreEqual(100, view.LastEncounterAudit.EncounterScore);

            var brokenScenarios = JsonNode.Parse(@"{
                ""format"": 1,
                ""ground"": ""tacsim.arena.proving_ground"",
                ""chassis"": { ""I"": ""tacsim.unit.line_tank"", ""II"": ""tacsim.unit.line_tank"", ""III"": ""tacsim.unit.heavy_mk1"" },
                ""scenarios"": [{ ""name"": ""duel"", ""mode"": ""skirmish"", ""red"": [[100, 97], [100, 97], [300, 98]], ""blue"": [[150, 97]] }]
            }");
            committed = null;
            view.Refresh(brokenScenarios, string.Empty, catalog);
            Assert.GreaterOrEqual(view.LastEncounterAudit.ErrorCount, 2);
            Assert.GreaterOrEqual(view.TriggerRepairProvingScenarios(), 3);
            view.Refresh(committed, string.Empty, catalog);
            Assert.AreEqual(100, view.LastEncounterAudit.EncounterScore);

            var divergingPicket = JsonNode.Parse(@"{
                ""corvette"": { ""commander"": ""C"", ""hull_name"": ""Corvette"", ""unit"": ""tacsim.unit.corvette"", ""doctrine"": ""picket"", ""doctrine_sha256"": ""00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e"", ""pos_m"": [-6000, 0, 0], ""vel_mmps"": [10000, 0, 0] },
                ""raider"": { ""commander"": ""R"", ""hull_name"": ""Raider"", ""unit"": ""tacsim.unit.raider_heavy"", ""doctrine"": ""raider"", ""doctrine_sha256"": ""47ca72c7efdaabd92c741850138258314966394fa9ee501309ce7140f05ccbe4"", ""pos_m"": [120000, 0, 0], ""vel_mmps"": [25000, 0, 0] },
                ""drone"": { ""doctrine"": ""drone"", ""doctrine_sha256"": ""f4dc7cde619e84175685b66d228a19c2c66001d114b6d94f70e8d026627eda04"" }
            }");
            committed = null;
            view.Refresh(divergingPicket, string.Empty, catalog);
            Assert.GreaterOrEqual(view.LastEncounterAudit.WarningCount, 1);
            Assert.AreEqual(1, view.TriggerAlignPicketIntercept());
            view.Refresh(committed, string.Empty, catalog);
            Assert.AreEqual(100, view.LastEncounterAudit.EncounterScore);

            Object.DestroyImmediate(host);
        }

        [Test]
        public void EncounterRepairs_SolveMovingTargetInterceptCrossTeamCollisionsAndSchema5Raiders()
        {
            const string ValidSha = "00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e";
            var movingCross = JsonNode.Parse($@"{{
                ""corvette"": {{ ""commander"": ""C"", ""hull_name"": ""Corvette"", ""unit"": ""tacsim.unit.corvette"", ""doctrine"": ""picket"", ""doctrine_sha256"": ""{ValidSha.ToUpperInvariant()}"", ""pos_m"": [0, 0, 0], ""vel_mmps"": [0, 30000, 0] }},
                ""raider"": {{ ""commander"": ""R"", ""hull_name"": ""Raider"", ""unit"": ""tacsim.unit.raider_heavy"", ""doctrine"": ""raider"", ""doctrine_sha256"": ""{ValidSha}"", ""pos_m"": [100000, 0, 0], ""vel_mmps"": [15000, 0, 0] }},
                ""interdictor"": {{ ""commander"": ""I"", ""hull_name"": ""Interdictor"", ""unit"": ""tacsim.unit.corvette"", ""doctrine"": ""patrol"", ""doctrine_sha256"": ""{ValidSha}"", ""pos_m"": [18000, 0, 0], ""vel_mmps"": [-20000, 0, 0] }},
                ""drone"": {{ ""doctrine"": ""drone"", ""doctrine_sha256"": ""{ValidSha.ToUpperInvariant()}"" }}
            }}");
            var aligned = TacSimEncounterStudioModel.AlignPicketInterceptVector(movingCross, out int pFixes);
            Assert.AreEqual(3, pFixes);
            var picketAfter = TacSimEncounterStudioModel.AnalyzePicketCast(aligned);
            Assert.AreEqual(0.0, picketAfter.ClosestApproachKm, 0.01);
            Assert.IsTrue(picketAfter.HasInterdictorIntercept);
            Assert.AreEqual(100, TacSimEncounterStudioModel.AuditPicketCast(aligned).EncounterScore);

            var collidingScenarios = JsonNode.Parse(@"{
                ""format"": 1,
                ""ground"": ""tacsim.arena.proving_ground"",
                ""scenarios"": [
                    { ""name"": ""overlap"", ""mode"": ""skirmish"", ""red"": [[100, 97]], ""blue"": [[100, 97]] },
                    { ""name"": ""centerline"", ""mode"": ""skirmish"", ""red"": [[128, 97]], ""blue"": [] }
                ]
            }");
            Assert.AreEqual(3, TacSimEncounterStudioModel.AuditProvingScenarios(collidingScenarios).ErrorCount);
            var fixedSc = TacSimEncounterStudioModel.RepairProvingScenarios(collidingScenarios, out int scFixes);
            Assert.GreaterOrEqual(scFixes, 2);
            var fixedScReport = TacSimEncounterStudioModel.AnalyzeProvingScenarios(fixedSc);
            Assert.AreEqual(6, fixedScReport.Scenarios[0].RedCount);
            Assert.AreEqual(6, fixedScReport.Scenarios[0].BlueCount);
            Assert.AreEqual(100, TacSimEncounterStudioModel.AuditProvingScenarios(fixedSc).EncounterScore);

            // B-127: detect and resync stale doctrine_sha256 in picket cast
            var doctrineSrc = new System.Collections.Generic.Dictionary<string, string>
            {
                ["picket"] = "fn think(v, c) { hold(); }\n",
            };
            var stalePicket = TacSimEncounterStudioModel.AuditPicketCast(aligned, null, doctrineSrc);
            Assert.IsTrue(stalePicket.Findings.Exists(f => f.Code == "STALE_DOCTRINE_SHA256" && f.Subject == "corvette"));
            var resyncedPicket = TacSimEncounterStudioModel.AlignPicketInterceptVector(aligned, out int dFixes, doctrineSrc);
            Assert.GreaterOrEqual(dFixes, 1);
            Assert.AreEqual(TacSimMindEnvelopeModel.ComputeSha256HexUtf8(doctrineSrc["picket"]), resyncedPicket["corvette"].Str("doctrine_sha256"));
            Assert.AreEqual(100, TacSimEncounterStudioModel.AuditPicketCast(resyncedPicket, null, doctrineSrc).EncounterScore);

            var badRaiders = JsonNode.Parse(@"{
                ""schema"": 4,
                ""raiders"": [
                    {
                        ""id"": ""dup_id"", ""label"": ""One"", ""resolve_permille"": 500, ""site"": ""ahuna_port"",
                        ""carrier"": { ""unit"": ""tacsim.unit.dray"", ""cell"": [10, 10], ""ramp"": [12, 10], ""heading_mdeg"": -45000 },
                        ""units"": [{ ""unit"": ""tacsim.unit.line_tank"", ""name"": ""U1"", ""resolve_permille"": 1400 }],
                        ""director"": { ""presence_flights"": 0, ""ore_kg"": -50, ""cooldown_ic_s"": 43200, ""threat"": 1 }
                    },
                    {
                        ""id"": ""dup_id"", ""label"": ""Two"", ""resolve_permille"": 500, ""site"": ""urvara_port"",
                        ""carrier"": { ""unit"": ""tacsim.unit.dray"", ""cell"": [20, 10], ""ramp"": [22, 10], ""heading_mdeg"": 0 },
                        ""units"": [{ ""unit"": ""tacsim.unit.line_tank"", ""name"": ""U2"" }],
                        ""director"": { ""presence_flights"": 2, ""ore_kg"": 500, ""cooldown_ic_s"": 43200, ""threat"": 1 }
                    }
                ]
            }");
            var rAudit = TacSimEncounterStudioModel.AuditRaiders(badRaiders);
            Assert.IsTrue(rAudit.Findings.Exists(f => f.Code == "INVALID_RAIDER_SCHEMA"));
            Assert.IsTrue(rAudit.Findings.Exists(f => f.Code == "DUPLICATE_RAIDER_ID"));
            Assert.IsTrue(rAudit.Findings.Exists(f => f.Code == "INVALID_RESOLVE"));
            Assert.IsTrue(rAudit.Findings.Exists(f => f.Code == "INVALID_DIRECTOR_THRESHOLD"));

            var rFixed = TacSimEncounterStudioModel.RepairRaiders(badRaiders, out int rFixes);
            Assert.GreaterOrEqual(rFixes, 6);
            Assert.AreEqual(100, TacSimEncounterStudioModel.AuditRaiders(rFixed).EncounterScore);

            var rAdded = TacSimEncounterStudioModel.MutateRaiderUnits(rFixed, 0, true, "tacsim.unit.scout_mk1", "U3");
            Assert.AreEqual(2, TacSimEncounterStudioModel.AnalyzeRaiders(rAdded).Parties[0].UnitCount);
        }

        [Test]
        public void ProvingScenarioSchemaAndInterdictorOnlyPicketCast_AuditAndRepairWithParity()
        {
            var brokenSc = JsonNode.Parse(@"{
                ""format"": 2,
                ""ground"": """",
                ""chassis"": { ""I"": ""tacsim.unit.line_tank"", ""II"": """" },
                ""scenarios"": [
                    { ""name"": """", ""mode"": ""bogus"", ""red"": [[100, 97]], ""blue"": [[150, 97]] },
                    { ""name"": ""duel"", ""mode"": ""skirmish"", ""red"": [[100, 97]], ""blue"": [[150, 97]] },
                    { ""name"": ""duel"", ""mode"": ""hold"", ""red"": [], ""blue"": [] }
                ]
            }");
            var scAudit = TacSimEncounterStudioModel.AuditProvingScenarios(brokenSc);
            Assert.IsTrue(scAudit.Findings.Exists(f => f.Code == "INVALID_SCENARIOS_FORMAT"));
            Assert.IsTrue(scAudit.Findings.Exists(f => f.Code == "MISSING_GROUND_ARENA"));
            Assert.IsTrue(scAudit.Findings.Exists(f => f.Code == "MISSING_CHASSIS_TIER"));
            Assert.IsTrue(scAudit.Findings.Exists(f => f.Code == "EMPTY_SCENARIO_NAME"));
            Assert.IsTrue(scAudit.Findings.Exists(f => f.Code == "DUPLICATE_SCENARIO_NAME"));
            Assert.IsTrue(scAudit.Findings.Exists(f => f.Code == "INVALID_SCENARIO_MODE"));

            var scFixed = TacSimEncounterStudioModel.RepairProvingScenarios(brokenSc, out int scFixes);
            Assert.GreaterOrEqual(scFixes, 7);
            Assert.AreEqual(100, TacSimEncounterStudioModel.AuditProvingScenarios(scFixed).EncounterScore);

            const string ValidSha = "00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e";
            var interdictorOnly = JsonNode.Parse($@"{{
                ""corvette"": {{ ""commander"": ""C"", ""hull_name"": ""Corvette"", ""unit"": ""tacsim.unit.corvette"", ""doctrine"": ""picket"", ""doctrine_sha256"": ""{ValidSha}"", ""pos_m"": [0, 0, 0], ""vel_mmps"": [0, 0, 0] }},
                ""interdictor"": {{ ""commander"": ""I"", ""hull_name"": ""Interdictor"", ""unit"": ""tacsim.unit.corvette"", ""doctrine"": ""patrol"", ""doctrine_sha256"": ""{ValidSha}"", ""pos_m"": [18000, 0, 0], ""vel_mmps"": [20000, 0, 0] }},
                ""drone"": {{ ""doctrine"": ""drone"", ""doctrine_sha256"": ""{ValidSha}"" }}
            }}");
            var pAudit = TacSimEncounterStudioModel.AuditPicketCast(interdictorOnly);
            Assert.IsTrue(pAudit.Findings.Exists(f => f.Code == "DIVERGING_INTERCEPT_VECTOR" && f.Subject == "interdictor"));
            Assert.IsFalse(pAudit.Findings.Exists(f => f.Subject == "raider"));

            var aligned = TacSimEncounterStudioModel.AlignPicketInterceptVector(interdictorOnly, out int pFixes);
            Assert.AreEqual(1, pFixes);
            Assert.AreEqual(100, TacSimEncounterStudioModel.AuditPicketCast(aligned).EncounterScore);

            // Missing carrier cell/ramp defaults match Web ([20,0] / [22,0]) and resolve_permille out-of-range warns in AnalyzeRaiders
            var defaultCellRaider = JsonNode.Parse(@"{
                ""schema"": 5,
                ""raiders"": [{
                    ""id"": ""default_cells"",
                    ""label"": ""Default"",
                    ""resolve_permille"": 1200,
                    ""carrier"": { ""unit"": ""tacsim.unit.dray"" },
                    ""units"": [{ ""unit"": ""tacsim.unit.line_tank"", ""name"": ""U1"" }],
                    ""director"": { ""presence_flights"": 1, ""ore_kg"": 100, ""cooldown_ic_s"": 3600, ""threat"": 1 }
                }]
            }");
            var rRep = TacSimEncounterStudioModel.AnalyzeRaiders(defaultCellRaider);
            Assert.AreEqual(2, rRep.Parties[0].RampChebyshevDist);
            Assert.IsTrue(rRep.Parties[0].RampValid);
            Assert.IsTrue(rRep.Parties[0].Warnings.Exists(w => w.Contains("Resolve permille")));
            var rAuditDef = TacSimEncounterStudioModel.AuditRaiders(defaultCellRaider);
            Assert.IsFalse(rAuditDef.Findings.Exists(f => f.Code == "RAMP_OUT_OF_REACH"));
        }

        [Test]
        public void EncounterLifecycle_DuplicateRemovePartiesScenariosAndSpawnsMatchWebParity()
        {
            var raidersDoc = JsonNode.Parse(@"{
                ""schema"": 5,
                ""raiders"": [{
                    ""id"": ""tacsim.raider.ahuna_skulks"",
                    ""label"": ""Skulk raiders"",
                    ""site"": ""ahuna_port"",
                    ""carrier"": { ""cell"": [28, -2], ""ramp"": [31, -2] },
                    ""units"": [{ ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Skulk One"" }],
                    ""director"": { ""presence_flights"": 3, ""ore_kg"": 1000 }
                }]
            }");
            Assert.AreSame(raidersDoc, TacSimEncounterStudioModel.RemoveRaiderParty(raidersDoc, 0, out bool remSingleParty, out _));
            Assert.IsFalse(remSingleParty);

            JsonNode committed = null;
            var host = new GameObject("HostEncLife");
            var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => committed = doc);

            view.Refresh(raidersDoc, string.Empty, ContentStudioCatalog.Empty());
            string newPartyId = view.TriggerDuplicateRaiderParty(0);
            Assert.AreEqual("tacsim.raider.ahuna_skulks_copy", newPartyId);
            Assert.AreEqual(2, committed["raiders"].Count);
            Assert.AreEqual("Skulk raiders (Copy)", committed["raiders"][1].Str("label"));

            var movedRamp = TacSimEncounterStudioModel.UpdateRaiderPartyCells(committed, 1, rampX: 30);
            Assert.AreEqual(30, movedRamp["raiders"][1]["carrier"]["ramp"][0].AsInt());

            view.Refresh(movedRamp, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsTrue(view.TriggerRemoveRaiderParty(1));
            Assert.AreEqual(1, committed["raiders"].Count);

            // Proving scenarios lifecycle + spawn cell CRUD + single-spawn guard
            var scDoc = JsonNode.Parse(@"{
                ""format"": 1,
                ""ground"": ""tacsim.arena.proving_ground"",
                ""chassis"": { ""I"": ""tacsim.unit.line_tank"", ""II"": ""tacsim.unit.line_tank"", ""III"": ""tacsim.unit.heavy_mk1"" },
                ""scenarios"": [{ ""name"": ""duel"", ""mode"": ""skirmish"", ""red"": [[100, 97], [102, 99]], ""blue"": [[150, 97]] }]
            }");
            Assert.AreSame(scDoc, TacSimEncounterStudioModel.RemoveProvingScenario(scDoc, 0, out bool remSingleSc, out _));
            Assert.IsFalse(remSingleSc);
            Assert.AreSame(scDoc, TacSimEncounterStudioModel.MutateScenarioSpawn(scDoc, 0, "blue", false, removeIndex: 0));

            view.Refresh(scDoc, string.Empty, ContentStudioCatalog.Empty());
            view.TriggerMutateScenarioSpawn(0, "red", false, removeIndex: 1);
            Assert.AreEqual(1, committed["scenarios"][0]["red"].Count);

            var editedCell = TacSimEncounterStudioModel.UpdateScenarioSpawnCell(committed, 0, "red", 0, 108, 95);
            Assert.AreEqual(108, editedCell["scenarios"][0]["red"][0][0].AsInt());
            var renamed = TacSimEncounterStudioModel.UpdateProvingScenarioMeta(editedCell, 0, "ridge_duel", "hold");
            Assert.AreEqual("hold", renamed["scenarios"][0].Str("mode"));

            view.Refresh(renamed, string.Empty, ContentStudioCatalog.Empty());
            string newScName = view.TriggerDuplicateProvingScenario(0);
            Assert.AreEqual("ridge_duel_copy", newScName);
            Assert.AreEqual(2, committed["scenarios"].Count);

            view.Refresh(committed, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsTrue(view.TriggerRemoveProvingScenario(1));
            Assert.AreEqual(1, committed["scenarios"].Count);

            Object.DestroyImmediate(host);
        }

        [Test]
        public void EncounterSuiteReadinessAndOneClickHealer_HealsAllThreeModesThroughView()
        {
            JsonNode committed = null;
            var host = new GameObject("HostEncSuite");
            var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => committed = doc);

            // Proving scenarios missing chassis and hold mode
            var brokenProving = JsonNode.Parse(@"{
                ""format"": 2,
                ""ground"": """",
                ""scenarios"": [{ ""name"": ""duel"", ""mode"": ""skirmish"", ""red"": [[100, 97]], ""blue"": [[100, 97]] }]
            }");
            view.Refresh(brokenProving, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastEncounterSuiteReadiness);
            Assert.AreEqual("proving_scenarios", view.LastEncounterSuiteReadiness.SuiteKind);
            Assert.IsFalse(view.LastEncounterSuiteReadiness.ReadyForRelease);
            Assert.Greater(view.LastEncounterSuiteReadiness.AutoFixableCount, 0);

            var scHeal = view.TriggerHealEncounterSuite();
            Assert.IsNotNull(scHeal);
            Assert.IsTrue(scHeal.Changed);
            Assert.Greater(scHeal.TotalActions, 0);
            Assert.IsNotNull(committed);

            view.Refresh(committed, string.Empty, ContentStudioCatalog.Empty());
            Assert.AreEqual(100, view.LastEncounterSuiteReadiness.ReadinessScore);
            Assert.AreEqual("A", view.LastEncounterSuiteReadiness.Grade);
            Assert.IsTrue(view.LastEncounterSuiteReadiness.ReadyForRelease);
            Assert.IsFalse(view.TriggerHealEncounterSuite().Changed);

            // Picket cast missing drone & diverging intercept
            var brokenPicket = JsonNode.Parse(@"{
                ""corvette"": { ""commander"": ""C"", ""hull_name"": ""Corvette"", ""unit"": ""tacsim.unit.corvette"", ""doctrine"": ""picket"", ""doctrine_sha256"": ""00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e"", ""pos_m"": [0, 0, 0], ""vel_mmps"": [0, 20000, 0] },
                ""raider"": { ""commander"": ""R"", ""hull_name"": ""Raider"", ""unit"": ""tacsim.unit.raider_heavy"", ""doctrine"": ""raider"", ""doctrine_sha256"": ""47ca72c7efdaabd92c741850138258314966394fa9ee501309ce7140f05ccbe4"", ""pos_m"": [100000, 0, 0], ""vel_mmps"": [15000, 0, 0] }
            }");
            committed = null;
            view.Refresh(brokenPicket, string.Empty, ContentStudioCatalog.Empty());
            Assert.AreEqual("picket_cast", view.LastEncounterSuiteReadiness.SuiteKind);
            Assert.IsTrue(view.TriggerHealEncounterSuite().Changed);
            view.Refresh(committed, string.Empty, ContentStudioCatalog.Empty());
            Assert.AreEqual(100, view.LastEncounterSuiteReadiness.ReadinessScore);
            Assert.IsTrue(view.LastEncounterSuiteReadiness.ReadyForRelease);
            Assert.IsNotNull(view.LastEncounterPortfolioMatrix);
            Assert.AreEqual(1, view.LastEncounterPortfolioMatrix.TotalPacks);
            Assert.AreEqual(1, view.LastEncounterPortfolioMatrix.ReadyPackCount);

            Object.DestroyImmediate(host);
        }

        [Test]
        public void AuditEncounterCatalogMatrix_ReportsEmptyAndDetectsShapes()
        {
            var empty = TacSimEncounterStudioModel.AuditEncounterCatalogMatrix(
                new[]
                {
                    new TacSimEncounterStudioModel.StudioEncounterCatalogPackInput
                    {
                        PackId = "other.json",
                        Doc = JsonNode.Parse(@"{""hello"":1}"),
                    },
                });
            Assert.AreEqual(0, empty.TotalPacks);
            Assert.AreEqual(0, empty.PortfolioScore);
            Assert.AreEqual("F", empty.Grade);
            Assert.AreEqual(1, empty.ErrorCount);
            Assert.AreEqual("EMPTY_ENCOUNTER_PORTFOLIO", empty.Findings[0].Code);
        }
    }
}
