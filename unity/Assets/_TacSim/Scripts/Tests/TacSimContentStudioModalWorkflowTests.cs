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
    }
}
