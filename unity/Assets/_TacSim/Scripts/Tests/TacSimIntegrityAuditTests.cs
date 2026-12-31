using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimIntegrityAuditTests
    {
        [Test]
        public void DriftPlan_CallsNoCollision_WhenTheStagedPackIsTheTextThatAPublishRaised()
        {
            var report = new EvaluatedAuditReport();
            report.Drift.Add(new StudioAuditDrift { PackId = "tacsim.cast.ceres", RepoPath = "cast/ceres.json", Status = "version_drift", ShippedVersion = 1, LiveVersion = 2 });
            TacSimIntegrityAuditModel.StudioLiveWorldDriftSyncPlan At(int version) => TacSimIntegrityAuditModel.PlanLiveWorldDriftSync(report, new List<StagedContentFile>
            {
                new StagedContentFile { Id = "tacsim.cast.ceres", RepoPath = "cast/ceres.json", CurrentDoc = JsonNode.Parse("{\"manifest\":{\"id\":\"tacsim.cast.ceres\",\"version\":" + version + "}}") },
            });
            Assert.AreEqual(0, At(2).StagedCollisionCount);
            Assert.AreEqual(1, At(2).SyncedStagedCount);
            // The shipped version again, under a trial, is a collision as before.
            Assert.AreEqual(1, At(1).StagedCollisionCount);
        }

        [Test]
        public void IntegrityAudit_ParsesServerAuditAndOverlaysUncheckedWorkspaceEdits()
        {
            var raw = JsonNode.Parse(@"{
                ""packs"": [{ ""id"": ""tacsim.pack.line_tank"", ""repo_path"": ""units/line_tank.json"", ""family"": ""unit"", ""version"": 1 }],
                ""audit"": {
                    ""checked_packs"": 64,
                    ""error_count"": 0,
                    ""warning_count"": 1,
                    ""drift_count"": 1,
                    ""findings"": [
                        { ""severity"": ""warning"", ""category"": ""industry"", ""pack_id"": ""tacsim.industry.recipes"", ""entry_id"": ""fittings"", ""message"": ""Unpriced good."", ""suggestion"": ""Check goods.json."" }
                    ],
                    ""drift"": [
                        { ""pack_id"": ""market/workshop_tariff.json"", ""repo_path"": ""market/workshop_tariff.json"", ""status"": ""table_override"", ""shipped_version"": 1, ""live_version"": null, ""detail"": ""Override active."" }
                    ]
                }
            }");

            var cat = ContentStudioCatalog.Parse(raw);
            Assert.IsNotNull(cat.Audit);
            Assert.AreEqual(64, cat.Audit.CheckedPacks);

            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("tacsim.pack.line_tank", "units/line_tank.json", JsonNode.Parse("{}"), JsonNode.Parse("{\"v\":2}"));

            var report = TacSimIntegrityAuditModel.EvaluateProjectAudit(cat, ws);
            Assert.AreEqual(64, report.CheckedPacks);
            Assert.AreEqual(0, report.ErrorCount);
            Assert.AreEqual(2, report.WarningCount);
            Assert.AreEqual(1, report.DriftCount);
            Assert.AreEqual(1, report.UncheckedStagedCount);
            Assert.IsFalse(report.ReleaseReady);
            Assert.That(report.FormatCompactSummary(), Does.Contain("market/workshop_tariff.json"));

            // Filter by pillar & query, and generate Markdown audit report
            var econOnly = TacSimIntegrityAuditModel.FilterFindings(report, "all", "economy", "fittings");
            Assert.AreEqual(1, econOnly.Count);
            Assert.AreEqual("tacsim.industry.recipes", econOnly[0].PackId);
            var stationOnly = TacSimIntegrityAuditModel.FilterFindings(report, "all", "stations", string.Empty);
            Assert.AreEqual(0, stationOnly.Count);

            var dash = TacSimStudioHealthDashboardModel.Build(cat, ws);
            string md = TacSimIntegrityAuditModel.FormatAuditMarkdownReport(report, dash);
            Assert.That(md, Does.Contain("## Content Studio Integrity Audit"));
            Assert.That(md, Does.Contain("### Health Pillars"));
            Assert.That(md, Does.Contain("tacsim.industry.recipes"));
            Assert.That(md, Does.Contain("market/workshop_tariff.json"));
        }

        [Test]
        public void IntegrityAudit_FallbackDetectsBrokenPortRoomAndVersionDrift()
        {
            var cat = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                ""stations"": [{ ""pack_id"": ""neighborhood.ceres_freeport"", ""rooms"": [{ ""id"": ""room.c04_concourse"", ""name"": ""Concourse"" }] }],
                ""ports"": [{ ""id"": ""ceres_port"", ""area"": ""neighborhood.ceres_freeport"", ""rooms"": { ""exchange"": ""room.missing"" } }],
                ""packs"": [{ ""id"": ""tacsim.lane.ceres_phobos"", ""repo_path"": ""lane/ceres_phobos.json"", ""version"": 55, ""latched_version"": 54, ""retired"": false }]
            }"));

            var report = TacSimIntegrityAuditModel.EvaluateProjectAudit(cat, null);
            Assert.AreEqual(1, report.ErrorCount);
            Assert.AreEqual(1, report.DriftCount);
            Assert.IsFalse(report.ReleaseReady);

            // Pack-prefixed NPC room reference passes fallback cross-pack audit
            cat.Npcs.Add(new StudioNpcCatalogEntry
            {
                PackId = "tacsim.cast.ceres_freeport",
                EntryId = "npc.prefixed",
                RoomPack = "neighborhood.ceres_freeport",
                Room = "neighborhood.ceres_freeport.room.c04_concourse",
            });
            var withNpc = TacSimIntegrityAuditModel.EvaluateProjectAudit(cat, null);
            Assert.IsFalse(withNpc.Findings.Exists(f => f.EntryId == "npc.prefixed"));

            // B-118: empty or null catalog reports Not Loaded (score 0, releaseReady false)
            var emptyRep = TacSimIntegrityAuditModel.EvaluateProjectAudit(ContentStudioCatalog.Empty(), null);
            Assert.IsFalse(emptyRep.CatalogLoaded);
            Assert.AreEqual(0, emptyRep.ReadinessScore);
            Assert.IsFalse(emptyRep.ReleaseReady);
            Assert.That(emptyRep.FormatCompactSummary(), Does.Contain("Not Loaded"));
            Assert.That(TacSimIntegrityAuditModel.FormatAuditMarkdownReport(emptyRep), Does.Contain("Not Loaded"));
        }

        [Test]
        public void ContentStudioModal_WorkspaceTabDisplaysProjectAuditSummary()
        {
            var go = new GameObject("TestAuditModal");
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
                                    ""packs"": [],
                                    ""audit"": {{
                                        ""checked_packs"": 62,
                                        ""error_count"": 0,
                                        ""warning_count"": 0,
                                        ""drift_count"": 0,
                                        ""findings"": [],
                                        ""drift"": []
                                    }}
                                }}
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

                modal.SelectTab(ContentStudioTab.Workspace);
                var rep = modal.RunProjectAudit();
                Assert.AreEqual(62, rep.CheckedPacks);
                Assert.AreEqual(100, rep.ReadinessScore);
                Assert.IsTrue(rep.ReleaseReady);
                Assert.That(modal.InspectorSummaryText, Does.Contain("Audit: advice score 100% (No error found here)"));
            }

            UnityEngine.Object.DestroyImmediate(go);
        }

        [Test]
        public void ContentStudioModal_PlansAndReconcilesLiveWorldDriftCollisionsIdempotently()
        {
            var go = new GameObject("TestModalDriftSync");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                modal.Catalog.Packs.Add(new StudioPackSummary
                {
                    Id = "tacsim.pack.line_tank",
                    RepoPath = "units/line_tank.json",
                    Version = 2,
                    LatchedVersion = 4,
                    Retired = false,
                });
                var baseDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.line_tank"", ""version"": 2 }, ""entries"": {} }");
                var editDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.line_tank"", ""version"": 3 }, ""entries"": {} }");
                modal.Workspace.StageEdit("tacsim.pack.line_tank", "units/line_tank.json", baseDoc, editDoc, 4);

                var plan = modal.RunLiveDriftSyncPlan();
                Assert.AreEqual(1, plan.StagedCollisionCount);
                Assert.IsFalse(plan.ReadyForPr);

                var rec1 = modal.TriggerReconcileStagedDrift();
                Assert.AreEqual(1, rec1.ReconciledCount);
                Assert.IsTrue(rec1.AfterPlan.ReadyForPr);
                Assert.AreEqual(5, modal.Workspace.Get("tacsim.pack.line_tank").CurrentDoc["manifest"].Int("version", 0));
                Assert.IsTrue(modal.Workspace.Get("tacsim.pack.line_tank").PreserveHistorical);

                var rec2 = modal.TriggerReconcileStagedDrift();
                Assert.AreEqual(0, rec2.ReconciledCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>53a, B-162: a table has no manifest, and the server refuses one that is given one.</summary>
        [Test]
        public void B162_ReconcileLeavesAStandaloneTableWithoutAManifest()
        {
            var table = JsonNode.Parse(@"{ ""goods"": [] }");
            var report = new EvaluatedAuditReport();
            report.Drift.Add(new StudioAuditDrift
            {
                PackId = "market/goods.json",
                RepoPath = "market/goods.json",
                Status = "table_override",
                ShippedVersion = 1,
            });
            var staged = new[] { new StagedContentFile { Id = "market/goods.json", RepoPath = "market/goods.json", CurrentDoc = table } };

            var res = TacSimIntegrityAuditModel.ReconcileStagedDriftVersions(report, staged);
            Assert.AreEqual(0, res.ReconciledCount);
            Assert.IsTrue(res.BeforePlan.ReadyForPr);
            Assert.AreEqual("live_table_differs", res.BeforePlan.Items[0].DriftKind);
            Assert.That(res.BeforePlan.Items[0].ActionHint, Does.Contain("differs from source"));
        }
    }
}
