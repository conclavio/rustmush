using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimContentStudioModalWorkflowTests
    {
        private static void InjectCatalog(MushWsClient ws, ulong id)
        {
            ws.InjectSyntheticEnvelope(new MushEnvelope
            {
                Seq = 1,
                EventType = "invoke_result",
                Data = JsonNode.Parse($@"{{
                    ""id"": {id},
                    ""result"": {{
                        ""service"": ""content_studio"",
                        ""result"": {{
                            ""status"": ""catalog"",
                            ""catalog"": {{
                                ""stations"": [
                                    {{ ""pack_id"": ""neighborhood.ceres_freeport"", ""version"": 4, ""latched_version"": 4, ""rooms"": [{{ ""id"": ""room.c01_berth"", ""name"": ""Berth Gallery"" }}] }}
                                ],
                                ""units"": [
                                    {{ ""pack_id"": ""tacsim.unit.line_tank"", ""repo_path"": ""units/line_tank.json"", ""unit_id"": ""tacsim.unit.line_tank"", ""label"": ""Line Tank"" }}
                                ],
                                ""packs"": [
                                    {{ ""id"": ""neighborhood.ceres_freeport"", ""repo_path"": ""atlas/neighborhood.ceres_freeport.json"", ""family"": ""station"", ""kind"": ""neighborhood"", ""version"": 4, ""entry_count"": 2, ""latched_version"": 4 }},
                                    {{ ""id"": ""tacsim.unit.line_tank"", ""repo_path"": ""units/line_tank.json"", ""family"": ""unit"", ""kind"": ""rules_definition"", ""version"": 1, ""entry_count"": 1, ""latched_version"": 1 }}
                                ]
                            }}
                        }}
                    }}
                }}")
            });
            ws.PumpMainThread();
        }

        [Test]
        public void Modal_WizardsCloneSnapshotExportsCheckAllAndViewTogglesWorkEndToEnd()
        {
            var go = new GameObject("StudioModalWorkflowHost");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();

                using (var ws = new MushWsClient())
                {
                    modal.BindClient(ws);
                    modal.SetStudioOpen(true);
                    Assert.IsTrue(modal.IsStudioOpen);
                    Assert.IsTrue(ws.TryDequeueOutbound(out string catWire));
                    InjectCatalog(ws, JsonNode.Parse(catWire)["d"].ULong("id"));

                    // Create Station, Unit, Component, and Look via Wizards
                    modal.CreateNewStationFromWizard("vesta_outpost", "Vesta Outpost", "orbital_hub", 2, true);
                    Assert.GreaterOrEqual(modal.Workspace.Count, 2);

                    modal.CreateNewUnitFromWizard("clipper_mk1", "Clipper Hauler", "corvette");
                    string createdUnitPackId = modal.SelectedDocumentId;
                    modal.CreateNewComponentFromWizard("rail_75", "75 mm railgun", "weapon");
                    modal.CreateNewLookFromWizard("clipper_look", "Clipper Look", "tacsim.unit.clipper_mk1", "CLP");
                    Assert.GreaterOrEqual(modal.Workspace.Count, 5);

                    // Clone active document
                    bool cloned = modal.CloneActiveDocument("clipper_look_v2", "Clipper Look Mk2");
                    Assert.IsTrue(cloned);

                    // Workspace exports: combined diff, PR markdown, DAG summary, release notes, audit, PR bundle JSON
                    Assert.IsFalse(string.IsNullOrEmpty(modal.BuildCombinedWorkspaceDiff()));
                    Assert.IsFalse(string.IsNullOrEmpty(modal.BuildWorkspacePrMarkdownSummary()));
                    Assert.IsFalse(string.IsNullOrEmpty(modal.ExportWorkspaceDagSummary()));
                    Assert.IsFalse(string.IsNullOrEmpty(modal.ComposeWorkspacePrReleaseNotes()));
                    Assert.IsFalse(string.IsNullOrEmpty(modal.ExportProjectAuditMarkdown()));
                    string prBundle = modal.BuildCurrentPrBundleJson("feat-studio-test", "feat(content): test bundle");
                    StringAssert.Contains("feat-studio-test", prBundle);

                    // Snapshot export -> clear -> restore round-trip
                    int countBeforeClear = modal.Workspace.Count;
                    string snapshotJson = modal.ExportWorkspaceSnapshot();
                    Assert.IsFalse(string.IsNullOrEmpty(snapshotJson));
                    modal.ClearWorkspace();
                    Assert.AreEqual(0, modal.Workspace.Count);
                    Assert.IsTrue(modal.RestoreWorkspaceSnapshot(snapshotJson));
                    Assert.AreEqual(countBeforeClear, modal.Workspace.Count);

                    // RequestCheckAllStaged queues server check envelopes & PruneExpiredPending clears stale entries
                    int queued = modal.RequestCheckAllStaged();
                    Assert.Greater(queued, 0);
                    Assert.Greater(modal.PendingRequestCount, 0);
                    modal.PruneExpiredPending(999999f);
                    Assert.AreEqual(0, modal.PendingRequestCount);

                    // View & layout toggles
                    modal.SetRawJsonVisible(true);
                    Assert.IsTrue(modal.ShowRawJson);
                    modal.SetRawJsonVisible(false);
                    Assert.IsFalse(modal.ShowRawJson);

                    modal.SetQuestNpcGraphVisible(false);
                    Assert.IsFalse(modal.ShowQuestNpcGraph);
                    modal.SetCorridorVisualsVisible(false);
                    Assert.IsFalse(modal.ShowCorridorVisuals);
                    modal.Toggle3DPreview();
                    modal.Set3DPreviewEnabled(false);

                    // Navigation & search hit jump
                    modal.OpenToWorkspace();
                    modal.OpenPackInEditor(createdUnitPackId);
                    Assert.AreEqual(createdUnitPackId, modal.SelectedDocumentId);
                    modal.SetActivePreserveHistorical(true);

                    bool jumpedUnit = modal.OpenToUnit("line_tank");
                    Assert.IsTrue(jumpedUnit);

                    bool jumpedHit = modal.JumpToSearchHit(new StudioGlobalSearchHit
                    {
                        Tab = ContentStudioTab.Stations,
                        PackId = "neighborhood.ceres_freeport",
                        Title = "Berth Gallery",
                    });
                    Assert.IsTrue(jumpedHit);

                    // Session reset closes studio & clears workspace; ToggleStudio re-opens it
                    modal.ResetSessionState(true);
                    Assert.AreEqual(0, modal.Workspace.Count);
                    Assert.IsFalse(modal.IsStudioOpen);
                    modal.ToggleStudio();
                    Assert.IsTrue(modal.IsStudioOpen);
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ModalCheckStatusPillAndUnitDesignerCatalogDuelTargetPicker_WorkWithWebParity()
        {
            var go = new GameObject("StudioStatusAndDuelHost");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                using (var ws = new MushWsClient())
                {
                    modal.BindClient(ws);
                    modal.SetStudioOpen(true);
                    Assert.IsTrue(ws.TryDequeueOutbound(out string catWire));
                    InjectCatalog(ws, JsonNode.Parse(catWire)["d"].ULong("id"));

                    // Clean before staging
                    Assert.AreEqual("clean", modal.ActiveCheckStatusKind);
                    Assert.AreEqual(0, modal.UncheckedStagedCount);

                    // Wizard stages unchecked pack -> status pill becomes "unchecked"
                    modal.CreateNewUnitFromWizard("vanguard_mk1", "Vanguard Mk1", "line_tank");
                    Assert.AreEqual("unchecked", modal.ActiveCheckStatusKind);
                    Assert.AreEqual("Modified · Unchecked", modal.ActiveCheckStatusLabel);
                    Assert.AreEqual(1, modal.UncheckedStagedCount);
                    StringAssert.Contains("[Modified · Unchecked]", modal.BannerText);

                    // Mark checked with digest -> status pill becomes "checked"
                    var staged = modal.Workspace.Get(modal.SelectedDocumentId);
                    modal.Workspace.MarkChecked(staged.Id, staged.RepoPath, staged.CurrentDoc, "abcdef1234567890", null, null);
                    Assert.AreEqual("checked", modal.ActiveCheckStatusKind);
                    Assert.AreEqual("Server Checked (abcdef12)", modal.ActiveCheckStatusLabel);
                    Assert.AreEqual(0, modal.UncheckedStagedCount);

                    // UnitDesignerView catalog duel target picker & facet cycling
                    var unitHost = new GameObject("UnitDuelHost");
                    try
                    {
                        var view = new TacSimUnitDesignerView(unitHost.transform, null, (_, __) => { });
                        var catalogUnits = new System.Collections.Generic.List<StudioUnitCatalogEntry>
                        {
                            new StudioUnitCatalogEntry
                            {
                                PackId = "tacsim.unit.heavy_mk1",
                                UnitId = "tacsim.unit.heavy_mk1",
                                Label = "Heavy Tank Mk1",
                                UnitClass = "armour",
                                IsShip = false,
                                TotalArmor = 1600,
                                TotalInternals = 320,
                                SectionCount = 4,
                            }
                        };
                        view.Refresh(staged.CurrentDoc, catalogUnits);
                        view.SetDuelParameters("catalog:tacsim.unit.heavy_mk1", 1200.0, "side");
                        Assert.IsNotNull(view.LastDuelResult);
                        Assert.AreEqual("Heavy Tank Mk1", view.LastDuelResult.TargetLabel);
                        Assert.AreEqual("side", view.LastDuelResult.TargetFacet);
                        Assert.AreEqual(1200.0, view.LastDuelResult.RangeM, 0.01);
                        Assert.AreEqual(100, view.LastDuelResult.TargetArmor); // 1600/4=400 per sec * 0.25 side = 100

                        Assert.AreEqual("rear", view.CycleDuelFacet());
                        string nextTarget = view.CycleDuelTarget();
                        Assert.IsFalse(string.IsNullOrEmpty(nextTarget));
                    }
                    finally
                    {
                        Object.DestroyImmediate(unitHost);
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
