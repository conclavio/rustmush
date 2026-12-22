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
                    modal.Workspace.MarkChecked(staged.Id, staged.RepoPath, staged.CurrentDoc, "abcdef1234567890", null, null, modal.Workspace.RevisionOf(staged.Id));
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

        [Test]
        public void StationLayoutView_CrossDeckExitWiringAndCompanionNpcStorefrontReassignment_StageIntoWorkspace()
        {
            var go = new GameObject("StudioStationWiringHost");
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

                    var stationDoc = JsonNode.Parse(@"{
                        ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""kind"": ""neighborhood"", ""version"": 4, ""requires"": [], ""digest"": ""0000000000000000000000000000000000000000000000000000000000000000"" },
                        ""entries"": {
                            ""structure.freeport_hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [
                                { ""index"": 0, ""name"": ""Freight Deck"", ""height_m"": 6, ""z_offset_m"": 0 },
                                { ""index"": 1, ""name"": ""Public Deck"", ""height_m"": 4.5, ""z_offset_m"": 6 }
                            ] } },
                            ""room.c01_berth"": { ""kind"": ""room"", ""def"": { ""name"": ""Visiting Berth"", ""short_desc"": ""Berth"", ""desc"": ""Berth"", ""kind"": ""indoor"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""structure.freeport_hub"", 1] }, ""footprint"": { ""rect"": [[110, 110], [210, 125]] }, ""details"": {} } },
                            ""room.c03_arrivals"": { ""kind"": ""room"", ""def"": { ""name"": ""Arrivals"", ""short_desc"": ""Arrivals"", ""desc"": ""Arrivals"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.freeport_hub"", 1] }, ""footprint"": { ""rect"": [[110, 125], [140, 150]] }, ""details"": {} } },
                            ""room.c00_cargo"": { ""kind"": ""room"", ""def"": { ""name"": ""Freight Vault"", ""short_desc"": ""Vault"", ""desc"": ""Vault"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.freeport_hub"", 0] }, ""footprint"": { ""rect"": [[110, 110], [160, 130]] }, ""details"": {} } },
                            ""item.arrivals_manifold"": { ""kind"": ""item"", ""def"": { ""name"": ""Arrivals Manifold"", ""desc"": ""Desk"", ""room"": ""room.c03_arrivals"" } }
                        }
                    }");
                    var castDoc = JsonNode.Parse(@"{
                        ""manifest"": { ""id"": ""tacsim.cast.ceres_freeport"", ""kind"": ""campaign_seed"", ""version"": 1, ""requires"": [], ""digest"": ""0000000000000000000000000000000000000000000000000000000000000000"" },
                        ""entries"": {
                            ""npc.kessler"": { ""kind"": ""npc"", ""def"": { ""name"": ""Kessler"", ""tier"": ""minor"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c01_berth"", ""profile"": { ""persona"": ""Veteran."" } } }
                        }
                    }");
                    var laneDoc = JsonNode.Parse(@"{
                        ""manifest"": { ""id"": ""tacsim.lane.ceres_phobos"", ""kind"": ""campaign_seed"", ""version"": 55, ""requires"": [], ""digest"": ""0000000000000000000000000000000000000000000000000000000000000000"" },
                        ""entries"": {
                            ""ceres_port"": { ""kind"": ""port"", ""def"": { ""location"": ""ceres_freeport"", ""area"": ""neighborhood.ceres_freeport"", ""vendors"": [
                                { ""org"": ""freeport_exchange"", ""storefront"": ""neighborhood.ceres_freeport.room.c01_berth"", ""signatory"": ""neighborhood.ceres_freeport.npc.kessler"", ""stock"": [], ""asks"": [], ""bids"": [] }
                            ] } }
                        }
                    }");

                    var view = modal.StationLayoutView;
                    Assert.IsNotNull(view);
                    modal.Workspace.StageEdit("neighborhood.ceres_freeport", "atlas/neighborhood.ceres_freeport.json", stationDoc, stationDoc);
                    view.Refresh(stationDoc, modal.Catalog, "room.c01_berth");
                    view.SetCompanionDocs(
                        castDoc, "tacsim.cast.ceres_freeport", "cast/ceres_freeport.json",
                        laneDoc, "tacsim.lane.ceres_phobos", "lane/ceres_phobos.json",
                        "ceres_port");

                    // 1. Connect exit options, emerald armed highlight, and cross-deck one-way hatch
                    view.ToggleConnectExitMode();
                    Assert.IsTrue(view.ConnectExitMode);
                    Assert.AreEqual("room.c01_berth", view.ConnectSourceRoomId);
                    Assert.AreEqual("door", view.CycleConnectPortalMode());
                    view.SetConnectExitOptions("hatch", true);
                    Assert.AreEqual("hatch", view.ConnectPortalMode);
                    Assert.IsTrue(view.ConnectOneWay);

                    string exitId = view.TriggerConnectRooms("room.c01_berth", "room.c00_cargo");
                    Assert.AreEqual("exit.c01_berth_c00_cargo", exitId);
                    Assert.IsFalse(view.ConnectExitMode);

                    // 2. Companion NPC upsert, room reassignment, and removal staged into modal Workspace
                    string newNpcId = view.TriggerUpsertStationNpc(null, "Mira Chen", "minor", "Customs clerk.", "room.c01_berth");
                    Assert.AreEqual("npc.mira_chen", newNpcId);
                    Assert.IsTrue(view.TriggerReassignStationNpcRoom("npc.kessler", "room.c03_arrivals"));
                    Assert.IsTrue(view.TriggerRemoveStationNpc("npc.mira_chen"));

                    var stagedCast = modal.Workspace.Get("tacsim.cast.ceres_freeport");
                    Assert.IsNotNull(stagedCast);
                    Assert.AreEqual("room.c03_arrivals", stagedCast.CurrentDoc["entries"]["npc.kessler"]["def"].Str("room", ""));
                    Assert.IsFalse(stagedCast.CurrentDoc["entries"].ContainsKey("npc.mira_chen"));

                    // 3. Companion storefront vendor room reassignment (resolving to item.arrivals_manifold), upsert, and removal
                    Assert.IsTrue(view.TriggerReassignStationVendorRoom(0, "room.c03_arrivals", "npc.kessler"));
                    var stagedLane = modal.Workspace.Get("tacsim.lane.ceres_phobos");
                    Assert.IsNotNull(stagedLane);
                    var v0 = stagedLane.CurrentDoc["entries"]["ceres_port"]["def"]["vendors"][0];
                    Assert.AreEqual("neighborhood.ceres_freeport.item.arrivals_manifold", v0.Str("storefront", ""));
                    Assert.AreEqual("neighborhood.ceres_freeport.npc.kessler", v0.Str("signatory", ""));

                    Assert.IsTrue(view.TriggerUpsertStationVendor(null, "belt_chandlery", "room.c01_berth", "npc.kessler", "water", 15, 300));
                    Assert.AreEqual(2, modal.Workspace.Get("tacsim.lane.ceres_phobos").CurrentDoc["entries"]["ceres_port"]["def"]["vendors"].Count);
                    Assert.IsTrue(view.TriggerRemoveStationVendor(1));
                    Assert.AreEqual(1, modal.Workspace.Get("tacsim.lane.ceres_phobos").CurrentDoc["entries"]["ceres_port"]["def"]["vendors"].Count);
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ModalCascadeReviewAndWorkspaceDiffFiltering_WorkWithWebParity()
        {
            var go = new GameObject("StudioCascadeDiffHost");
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

                    var primaryBase = JsonNode.Parse(@"{""manifest"":{""id"":""neighborhood.ceres_freeport"",""version"":4},""entries"":{""keep"":""same"",""price_major"":10}}");
                    var primaryEdit = JsonNode.Parse(@"{""manifest"":{""id"":""neighborhood.ceres_freeport"",""version"":5},""entries"":{""keep"":""same"",""price_major"":25}}");
                    var cascadeBase = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.cast.ceres_freeport"",""version"":1,""requires"":[{""id"":""neighborhood.ceres_freeport"",""version"":4}]},""entries"":{""unchanged_field"":""stay"",""note"":""old""}}");
                    var cascadePack = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.cast.ceres_freeport"",""version"":2,""requires"":[{""id"":""neighborhood.ceres_freeport"",""version"":5}]},""entries"":{""unchanged_field"":""stay"",""note"":""new""}}");

                    modal.Workspace.StageEdit("neighborhood.ceres_freeport", "atlas/neighborhood.ceres_freeport.json", primaryBase, primaryEdit);
                    modal.Workspace.MarkChecked(
                        "neighborhood.ceres_freeport",
                        "atlas/neighborhood.ceres_freeport.json",
                        primaryEdit,
                        "1111111111111111",
                        new System.Collections.Generic.List<string>(),
                        new System.Collections.Generic.List<CascadePackEntry>
                        {
                            new CascadePackEntry
                            {
                                Id = "tacsim.cast.ceres_freeport",
                                RepoPath = "cast/ceres_freeport.json",
                                Version = 2,
                                Digest = "2222222222222222",
                                Pack = cascadePack,
                                Baseline = cascadeBase,
                            }
                        }, modal.Workspace.RevisionOf("neighborhood.ceres_freeport"));

                    // ReviewCascadeInWorkspace focuses cascade pack, sets status filter to cascade, and switches to Workspace tab
                    Assert.IsTrue(modal.ReviewCascadeInWorkspace());
                    Assert.AreEqual(ContentStudioTab.Workspace, modal.ActiveTab);
                    Assert.AreEqual("cascade", modal.WorkspaceStatusFilter);
                    Assert.AreEqual("tacsim.cast.ceres_freeport", modal.FocusedWorkspacePackId);

                    var filteredFiles = modal.GetFilteredWorkspaceFiles();
                    Assert.AreEqual(1, filteredFiles.Count);
                    Assert.AreEqual("tacsim.cast.ceres_freeport", filteredFiles[0].Id);

                    // Changes-only + search filter drops unchanged context lines while keeping matched changed lines
                    modal.SetWorkspaceFilters("cascade", "", diffChangesOnly: true, diffSearchQuery: "note");
                    string diff = modal.GetFilteredWorkspaceDiff();
                    StringAssert.Contains("note", diff);
                    StringAssert.DoesNotContain("unchanged_field", diff);
                    StringAssert.DoesNotContain("neighborhood.ceres_freeport", diff);

                    // TriggerResignCascadeAndUnchecked dispatches check requests in dependency order
                    int sent = modal.TriggerResignCascadeAndUnchecked();
                    Assert.AreEqual(2, sent);
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void UnitDesignerView_SideBySideComparisonWorkbench_MatchesWebVerdictAndMarkdown()
        {
            var host = new GameObject("UnitCompareHost");
            try
            {
                var view = new TacSimUnitDesignerView(host.transform, null, (_, __) => { });
                var lineTankDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.unit.line_tank"", ""kind"": ""rules"", ""version"": 1, ""requires"": [], ""digest"": ""0000000000000000000000000000000000000000000000000000000000000000"" },
                    ""entries"": {
                        ""unit.line_tank"": { ""kind"": ""unit"", ""def"": {
                            ""id"": ""tacsim.unit.line_tank"", ""label"": ""Line Tank"", ""class"": ""armour"", ""sensor_height_cm"": 220, ""heat_max"": 120, ""heat_dissipation_per_s"": 18,
                            ""sections"": [{ ""id"": ""hull"", ""internals"": 200, ""facets"": [{ ""id"": ""front"", ""armor"": 420 }, { ""id"": ""left"", ""armor"": 220 }, { ""id"": ""right"", ""armor"": 220 }, { ""id"": ""rear"", ""armor"": 120 }] }],
                            ""components"": [{ ""id"": ""main_gun"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.cannon_105"" } }],
                            ""silhouettes"": [{ ""band"": ""front"", ""width_cm"": 350, ""height_cm"": 240 }]
                        } }
                    }
                }");
                var heavyDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.unit.heavy_mk1"", ""kind"": ""rules"", ""version"": 1, ""requires"": [], ""digest"": ""0000000000000000000000000000000000000000000000000000000000000000"" },
                    ""entries"": {
                        ""unit.heavy_mk1"": { ""kind"": ""unit"", ""def"": {
                            ""id"": ""tacsim.unit.heavy_mk1"", ""label"": ""Heavy Tank Mk1"", ""class"": ""armour"", ""sensor_height_cm"": 250, ""heat_max"": 160, ""heat_dissipation_per_s"": 22,
                            ""sections"": [{ ""id"": ""hull"", ""internals"": 340, ""facets"": [{ ""id"": ""front"", ""armor"": 700 }, { ""id"": ""left"", ""armor"": 350 }, { ""id"": ""right"", ""armor"": 350 }, { ""id"": ""rear"", ""armor"": 180 }] }],
                            ""components"": [
                                { ""id"": ""main_gun"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.cannon_105"" } },
                                { ""id"": ""coax"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.autocannon_30"" } }
                            ],
                            ""silhouettes"": [{ ""band"": ""front"", ""width_cm"": 400, ""height_cm"": 280 }]
                        } }
                    }
                }");
                var heavyModel = TacSimUnitDesignerModel.Parse(heavyDoc);
                var catalogUnits = new System.Collections.Generic.List<StudioUnitCatalogEntry>
                {
                    new StudioUnitCatalogEntry
                    {
                        PackId = "tacsim.unit.heavy_mk1",
                        UnitId = "tacsim.unit.heavy_mk1",
                        Label = "Heavy Tank Mk1",
                        UnitClass = "armour",
                        IsShip = false,
                        TotalArmor = 1580,
                        TotalInternals = 340,
                        SectionCount = 1,
                    }
                };

                view.Refresh(lineTankDoc, catalogUnits);
                view.SetCompareTarget("catalog:tacsim.unit.heavy_mk1", 1000.0, "front", heavyModel);

                Assert.IsNotNull(view.LastComparisonReport);
                Assert.IsTrue(view.LastComparisonReport.RightIsExact);
                Assert.AreEqual("right_advantage", view.LastComparisonReport.Verdict);
                StringAssert.Contains("Heavy Tank Mk1 wins duel", view.LastComparisonReport.VerdictSummary);

                string md = view.ExportComparisonMarkdown();
                StringAssert.Contains("### Unit Comparison: Line Tank vs Heavy Tank Mk1 (1000 m, front)", md);
                StringAssert.Contains("| Total Armor |", md);
                StringAssert.Contains("| Head-to-Head TTK |", md);

                string nextId = view.CycleCompareTarget();
                Assert.IsFalse(string.IsNullOrEmpty(nextId));
                Assert.IsNotNull(view.LastComparisonReport);

                // Tactical loadout preset replaces hardpoint rack, tunes thermal sink, and syncs requires
                JsonNode presetDoc = null;
                var presetView = new TacSimUnitDesignerView(host.transform, null, (d, _) => presetDoc = d);
                presetView.Refresh(lineTankDoc, catalogUnits);
                Assert.IsTrue(presetView.TriggerApplyLoadoutPreset("ew_recon"));
                Assert.IsNotNull(presetDoc);
                var parsedPreset = TacSimUnitDesignerModel.Parse(presetDoc);
                Assert.AreEqual(7, parsedPreset.Components.Count);
                Assert.IsTrue(parsedPreset.Components.Exists(c => c.RoleKind == "ecm"));
                Assert.IsTrue(parsedPreset.Components.Exists(c => c.RoleKind == "eccm"));
                Assert.AreEqual(0, TacSimUnitHardpointAuditModel.Analyze(presetDoc).MissingRequires.Count);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void StationLayoutView_MultiDeckStackAndWalkRouteTimeSim_MatchWebParity()
        {
            var host = new GameObject("StationIsoWalkHost");
            try
            {
                var view = new TacSimStationLayoutView(host.transform, null, (_, __) => { }, _ => { });
                var stationDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""kind"": ""neighborhood"", ""version"": 4, ""requires"": [], ""digest"": ""0000000000000000000000000000000000000000000000000000000000000000"" },
                    ""entries"": {
                        ""structure.freeport_hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [
                            { ""index"": 0, ""name"": ""Freight Deck"", ""height_m"": 6, ""z_offset_m"": 0 },
                            { ""index"": 1, ""name"": ""Public Deck"", ""height_m"": 4.5, ""z_offset_m"": 6 }
                        ] } },
                        ""room.c01_berth"": { ""kind"": ""room"", ""def"": { ""name"": ""Berth"", ""short_desc"": ""Berth"", ""desc"": ""Berth"", ""kind"": ""indoor"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""structure.freeport_hub"", 1] }, ""footprint"": { ""rect"": [[110, 110], [210, 125]] } } },
                        ""room.c03_arrivals"": { ""kind"": ""room"", ""def"": { ""name"": ""Arrivals"", ""short_desc"": ""Arrivals"", ""desc"": ""Arrivals"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.freeport_hub"", 1] }, ""footprint"": { ""rect"": [[110, 125], [140, 150]] } } },
                        ""room.c00_cargo"": { ""kind"": ""room"", ""def"": { ""name"": ""Freight Vault"", ""short_desc"": ""Vault"", ""desc"": ""Vault"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.freeport_hub"", 0] }, ""footprint"": { ""rect"": [[110, 110], [160, 130]] } } },
                        ""exit.c01_c03"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.c01_berth"", ""to"": ""room.c03_arrivals"", ""names"": [""Arrivals <N>;n"", ""Berth <S>;s""], ""portal"": { ""mode"": ""door"" } } },
                        ""exit.c03_c00_stair"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.c03_arrivals"", ""to"": ""room.c00_cargo"", ""names"": [""Down <D>;down"", ""Up <U>;up""], ""portal"": { ""mode"": ""stair"", ""dz_m"": -6 } } }
                    }
                }");

                view.Refresh(stationDoc, ContentStudioCatalog.Empty(), "room.c01_berth");
                Assert.IsNotNull(view.LastMultiDeckStack);
                Assert.AreEqual(2, view.LastMultiDeckStack.Layers.Count);
                Assert.AreEqual(1, view.LastMultiDeckStack.Shafts.Count);
                Assert.AreEqual("stair", view.LastMultiDeckStack.Shafts[0].PortalMode);
                Assert.AreEqual(-6.0, view.LastMultiDeckStack.Shafts[0].DzM, 0.01);

                var route = view.EvaluateWalkRoute("room.c01_berth", "room.c00_cargo");
                Assert.IsTrue(route.Found);
                Assert.AreEqual(2, route.Steps.Count);
                Assert.AreEqual(1, route.DeckTransitions);
                Assert.Greater(route.TotalDistanceM, 50.0);
                Assert.Greater(route.EstimatedWalkSeconds, 40.0);

                string summary = view.FormatWalkRouteSummary("room.c01_berth", "room.c00_cargo");
                StringAssert.Contains("2 hops", summary);
                StringAssert.Contains("1 deck", summary);

                // Multi-deck vertical_core wing stamp adds deck + lift shaft; dock_airlock preserves single port.dock
                JsonNode wingDoc = null;
                var wingView = new TacSimStationLayoutView(host.transform, null, (d, _) => wingDoc = d, _ => { });
                wingView.Refresh(stationDoc, ContentStudioCatalog.Empty(), "room.c01_berth");
                var vRes = wingView.TriggerStampWing("vertical_core");
                Assert.IsNotNull(vRes);
                Assert.AreEqual(3, vRes.CreatedRoomIds.Count);
                Assert.AreEqual(3, wingDoc["entries"]["structure.freeport_hub"]["def"]["floors"].Count);

                wingView.Refresh(stationDoc, ContentStudioCatalog.Empty(), "room.c01_berth");
                var dRes = wingView.TriggerStampWing("dock_airlock");
                Assert.IsNotNull(dRes);
                var dBp = TacSimStationLayoutModel.ParseBlueprint(wingDoc);
                int dockCount = 0;
                for (int i = 0; i < dBp.Rooms.Count; i++) if (dBp.Rooms[i].Markers.Contains("port.dock")) dockCount++;
                Assert.AreEqual(1, dockCount);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void QuestNpcView_RolePresetsDialogueBatteryProbeAndCommandSync_MatchWebParity()
        {
            var host = new GameObject("QuestNpcBatteryHost");
            try
            {
                JsonNode latestDoc = null;
                var view = new TacSimQuestNpcView(
                    host.transform,
                    null,
                    (doc, _) => latestDoc = doc,
                    _ => { },
                    () => { });

                var castDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.cast.ceres_freeport"", ""kind"": ""campaign_seed"", ""version"": 1, ""requires"": [] },
                    ""entries"": {
                        ""npc.drift_crew"": {
                            ""kind"": ""npc"",
                            ""def"": {
                                ""name"": ""Drift Hand"",
                                ""tier"": ""minor"",
                                ""room_pack"": ""neighborhood.ceres_freeport"",
                                ""room"": ""room.c05_registry"",
                                ""profile"": {
                                    ""persona"": ""Deck hand."",
                                    ""interfaces"": [""hire""],
                                    ""command_refs"": [],
                                    ""knows"": [""Hull patch routines.""],
                                    ""does_not_know"": [""Classified cipher tables.""],
                                    ""fallback"": [""Ask the harbor desk.""]
                                }
                            }
                        }
                    }
                }");

                view.Refresh(ContentStudioTab.Npcs, "tacsim.cast.ceres_freeport", castDoc, "npc.drift_crew", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastNpcDialogueBattery);
                Assert.AreEqual(100, view.LastNpcDialogueBattery.GroundingScorePct);
                StringAssert.Contains("QA Battery 100% (3/3)", view.TelemetryText);

                var probe = view.ProbeActiveNpc("classified cipher tables");
                Assert.IsNotNull(probe);
                Assert.AreEqual("guardrail_refusal", probe.Verdict);
                Assert.AreSame(probe, view.LastNpcProbeResult);

                Assert.AreEqual(1, view.TriggerSyncActiveNpcCommands());
                Assert.IsNotNull(latestDoc);
                Assert.AreEqual("+sortie", latestDoc["entries"]["npc.drift_crew"]["def"]["profile"]["command_refs"][0].AsString(""));

                view.Refresh(ContentStudioTab.Npcs, "tacsim.cast.ceres_freeport", latestDoc, "npc.drift_crew", ContentStudioCatalog.Empty());
                Assert.IsTrue(view.TriggerAddNpcFromPreset("corridor_courier"));
                Assert.IsTrue(latestDoc["entries"].ContainsKey("npc.courier_1"));
                Assert.IsTrue(latestDoc["entries"].ContainsKey("passenger.courier_1"));
                Assert.AreEqual("room.c05_registry", latestDoc["entries"]["npc.courier_1"]["def"].Str("room", ""));

                // Quest template chaining & checkpoint auto-wire
                var qCatalog = ContentStudioCatalog.Empty();
                var st = new StudioStationEntry { PackId = "neighborhood.stickney_yards", Version = 4 };
                var rm = new StudioRoomEntry { Id = "room.s01_berth", Name = "Berth" };
                rm.Details.Add("berth plaque");
                st.Rooms.Add(rm);
                qCatalog.Stations.Add(st);
                var qNpc = new StudioNpcCatalogEntry
                {
                    PackId = "tacsim.cast.stickney_yards",
                    EntryId = "npc.yard_chief",
                    Name = "Yard Chief",
                    RoomPack = "neighborhood.stickney_yards",
                    Room = "room.s01_berth",
                    Role = "station",
                    QuestCount = 0,
                };
                qNpc.Interfaces.Add("quest");
                qCatalog.Npcs.Add(qNpc);

                var qDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.quests.stickney_ops"", ""kind"": ""campaign_seed"", ""version"": 1, ""requires"": [] },
                    ""entries"": {
                        ""quest.intro"": {
                            ""kind"": ""quest"",
                            ""def"": {
                                ""npc"": ""npc.yard_chief"",
                                ""npc_pack"": ""neighborhood.stickney_yards"",
                                ""title"": ""Intro Run"",
                                ""introduction"": ""Start."",
                                ""completion"": ""Done."",
                                ""prerequisite"": ""open"",
                                ""checkpoints"": [
                                    { ""id"": ""step_1"", ""title"": ""Check"", ""room_pack"": ""neighborhood.bad"", ""room_entry"": ""room.bad"", ""detail"": """", ""instructions"": ""Look."" }
                                ]
                            }
                        }
                    }
                }");
                view.Refresh(ContentStudioTab.Quests, "tacsim.quests.stickney_ops", qDoc, "quest.intro", qCatalog);
                Assert.AreEqual(1, view.TriggerAutoWireActiveQuest());
                Assert.AreEqual("room.s01_berth", latestDoc["entries"]["quest.intro"]["def"]["checkpoints"][0].Str("room_entry", ""));
                Assert.AreEqual("berth plaque", latestDoc["entries"]["quest.intro"]["def"]["checkpoints"][0].Str("detail", ""));

                view.Refresh(ContentStudioTab.Quests, "tacsim.quests.stickney_ops", latestDoc, "quest.intro", qCatalog);
                Assert.IsTrue(view.TriggerAddQuestFromTemplate("station_inspection", chainFromSelected: true));
                Assert.IsTrue(latestDoc["entries"].ContainsKey("quest.inspection_tour_1"));
                Assert.AreEqual("tacsim.quests.stickney_ops/quest.intro",
                    latestDoc["entries"]["quest.inspection_tour_1"]["def"]["prerequisite"]["completed"].Str("quest", ""));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CorridorView_VoyageSensitivityAndTradeLegBuilder_MatchWebParity()
        {
            var host = new GameObject("CorridorSensitivityHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimCorridorView(host.transform, null, (d, _) => committed = d, _ => { }, () => { });
                var cat = ContentStudioCatalog.Empty();
                cat.Goods.Add(new StudioGoodEntry { Id = "metals", Label = "Metals", Stowage = "stow.bulk" });
                cat.Goods.Add(new StudioGoodEntry { Id = "water", Label = "Water", Stowage = "stow.bulk" });
                var laneDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.lane.ceres_phobos"", ""version"": 55, ""requires"": [] },
                    ""entries"": {
                        ""ceres_port"": { ""kind"": ""port"", ""def"": { ""venue"": ""Ceres"", ""location"": ""ceres_freeport"", ""vendors"": [{ ""org"": ""ceres_ex"", ""stock"": [{ ""good"": ""metals"", ""qty"": 200 }], ""asks"": [{ ""good"": ""metals"", ""price_major"": 100 }], ""bids"": [] }] } },
                        ""stickney_port"": { ""kind"": ""port"", ""def"": { ""venue"": ""Stickney"", ""location"": ""stickney_yards"", ""vendors"": [{ ""org"": ""stickney_ex"", ""stock"": [], ""asks"": [], ""bids"": [{ ""good"": ""metals"", ""price_major"": 200, ""intake"": 90 }] }] } },
                        ""route_c_s"": { ""kind"": ""route"", ""def"": { ""from"": ""ceres_freeport"", ""to"": ""stickney_yards"", ""duration_days"": 4.0 } }
                    }
                }");

                view.Refresh(laneDoc, "ceres_port", cat);
                view.SetMode(CorridorVisualMode.Arbitrage);
                view.SetVoyageSensitivity(60, 1.5);
                Assert.IsNotNull(view.LastVoyageReport);
                Assert.AreEqual(60, view.LastVoyageReport.HoldFillPct);
                Assert.AreEqual(1.5, view.LastVoyageReport.FuelCostMultiplier, 0.001);
                Assert.AreEqual(1200, view.LastVoyageReport.BestLeg.NetProfitCr);
                Assert.AreEqual(20.0, view.LastVoyageReport.BestLeg.RoiPct, 0.01);
                Assert.AreEqual(48, view.LastVoyageReport.BestLeg.BreakEvenFillPct.Value);
                StringAssert.Contains("Fill 60%", view.TelemetryText);
                StringAssert.Contains("Fuel 1.5x", view.TelemetryText);

                Assert.IsTrue(view.TriggerUpsertTradeLeg("ceres_port", "stickney_port", "water", 30.0, 90.0));
                Assert.IsNotNull(committed);
                Assert.AreEqual(2, committed["entries"]["ceres_port"]["def"]["vendors"][0]["asks"].Count);
                Assert.AreEqual(2, committed["entries"]["stickney_port"]["def"]["vendors"][0]["bids"].Count);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void LookStudioView_ArchetypeStampsAndSemanticMirrorRepair_MatchWebParity()
        {
            var host = new GameObject("LookArchetypeStampHost");
            try
            {
                JsonNode latest = null;
                var view = new TacSimLookStudioView(host.transform, null, (d, _) => latest = d);
                var lookDoc = JsonNode.Parse(@"{
                    ""units"": [""tacsim.unit.line_tank""],
                    ""label"": ""Line Tank"",
                    ""short"": ""TK"",
                    ""size_cm"": [700, 250],
                    ""doll"": {
                        ""view"": ""top"",
                        ""rows"": [""..FF.."", ""LHHHH."", ""..BB..""],
                        ""legend"": {
                            ""F"": { ""section"": ""hull"", ""facet"": ""front"" },
                            ""B"": { ""section"": ""hull"", ""facet"": ""rear"" },
                            ""L"": { ""section"": ""hull"", ""facet"": ""left"" },
                            ""R"": { ""section"": ""hull"", ""facet"": ""right"" },
                            ""H"": { ""section"": ""hull"" }
                        }
                    }
                }");
                view.Refresh(lookDoc, ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastDollCoverageReport);
                Assert.Less(view.LastDollCoverageReport.SemanticSymmetryPct, 100);
                Assert.IsTrue(view.MirrorLeftToRightDoll());
                Assert.AreEqual(100, view.LastDollCoverageReport.SemanticSymmetryPct);
                Assert.AreEqual("LHHHHR", latest["doll"]["rows"][1].AsString(""));
                StringAssert.Contains("Semantic Sym 100%", view.SummaryText);

                view.ApplyArchetypeStamp("freighter_hull");
                Assert.AreEqual(10, latest["doll"]["rows"].Count);
                Assert.AreEqual("cargo", latest["doll"]["legend"]["C"].Str("section", ""));
                Assert.AreEqual(100, view.LastDollCoverageReport.SemanticSymmetryPct);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_ArenaScenarioPresets_ProduceZeroDeltaBalancedMaps()
        {
            var host = new GameObject("ArenaPresetHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var arenaDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.arena.test"", ""kind"": ""rules"", ""version"": 1, ""requires"": [] },
                    ""entries"": {
                        ""tacsim.arena.test"": {
                            ""kind"": ""arena"",
                            ""def"": { ""label"": ""Test Arena"", ""cols"": 256, ""rows"": 256, ""cell_cm"": 1000, ""entry_zones"": [], ""key_spots"": [], ""waypoints"": { ""nodes"": [], ""edges"": [] }, ""modes"": [], ""tanks"": [] }
                        }
                    }
                }");
                view.Refresh(arenaDoc, "tacsim.arena.test", ContentStudioCatalog.Empty());
                Assert.IsTrue(view.TriggerApplyArenaScenarioPreset("twin_ridge_corridor"));
                Assert.IsNotNull(committed);

                view.Refresh(committed, "tacsim.arena.test", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastArenaReport);
                Assert.AreEqual(0, view.LastArenaReport.Diagnostics.Count);
                Assert.AreEqual(4, view.LastArenaReport.RedCount);
                Assert.AreEqual(4, view.LastArenaReport.BlueCount);
                Assert.IsNotNull(view.LastArenaRouteAudit);
                Assert.AreEqual(100, view.LastArenaRouteAudit.RouteHealthScore);
                Assert.AreEqual(1, view.LastArenaRouteAudit.Objectives.Count);
                Assert.AreEqual(0, view.LastArenaRouteAudit.Objectives[0].RoadDeltaM);

                // B-017: the server knows one mode, an arena declares each mode once, and a slot names a shipped unit.
                var shipped = new[] { "tacsim.unit.line_tank", "tacsim.unit.scout_mk1", "tacsim.unit.biped_mk2" };
                foreach (var preset in TacSimArenaStudioModel.ArenaScenarioPresets)
                {
                    view.Refresh(arenaDoc, "tacsim.arena.test", ContentStudioCatalog.Empty());
                    Assert.IsTrue(view.TriggerApplyArenaScenarioPreset(preset.Id));
                    var def = committed["entries"]["tacsim.arena.test"]["def"];
                    Assert.AreEqual(1, def["modes"].Count, preset.Id);
                    Assert.AreEqual("hold", def["modes"][0].Str("mode"), preset.Id);
                    foreach (var tank in def["tanks"].AsArray())
                        CollectionAssert.Contains(shipped, tank.Str("unit"), preset.Id);
                }
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void Modal_PruneUnchangedStagedFilesAndPassengerOrgBatchMacros_WorkEndToEnd()
        {
            var go = new GameObject("WorkspacePruneBatchHost");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                var noopDoc = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.noop"",""version"":1,""requires"":[]},""entries"":{}}");
                var passBase = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.passengers.ceres"",""version"":1,""requires"":[]},""entries"":{""passenger.nadia"":{""kind"":""passenger"",""def"":{""npc"":""npc.nadia"",""origin"":""ceres"",""destination"":""stickney"",""opening_fare_minor"":30000,""max_fare_minor"":50000,""funding_minor"":50000}}}}");
                var passCur = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.passengers.ceres"",""version"":1,""requires"":[]},""entries"":{""passenger.nadia"":{""kind"":""passenger"",""def"":{""npc"":""npc.nadia"",""origin"":""ceres"",""destination"":""stickney"",""opening_fare_minor"":32000,""max_fare_minor"":50000,""funding_minor"":50000}}}}");
                var portDoc = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.lane.ceres"",""version"":1,""requires"":[]},""entries"":{""ceres_port"":{""kind"":""port"",""def"":{""venue"":""ceres"",""orgs"":[{""id"":""coop"",""name"":""Belt Carriers"",""capital_major"":1000000,""faction"":""freeport""}]}}}}");

                modal.Workspace.StageEdit("tacsim.pack.noop", "units/noop.json", noopDoc, noopDoc);
                modal.Workspace.StageEdit("tacsim.passengers.ceres", "passengers/ceres.json", passBase, passCur);
                modal.Workspace.StageEdit("tacsim.lane.ceres", "lane/ceres_phobos.json", portDoc, portDoc);

                var before = modal.EvaluateWorkspacePrReadiness();
                Assert.AreEqual(2, before.UnchangedFileIds.Count);

                // First apply org capital batch macro so lane/ceres_phobos.json gains a real edit
                int appliedOrg = modal.ApplyBatchRebalanceMacro(
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScalePortOrgCapital, DeltaPct = 20, FilterText = "freeport" },
                    out var orgPrev);
                Assert.AreEqual(1, appliedOrg);
                Assert.AreEqual(1, orgPrev.TotalFieldsChanged);
                Assert.AreEqual(1200000L, modal.Workspace.Get("tacsim.lane.ceres").CurrentDoc["entries"]["ceres_port"]["def"]["orgs"][0].Long("capital_major", 0));

                // Apply passenger fare macro
                int appliedFare = modal.ApplyBatchRebalanceMacro(
                    new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScalePassengerFares, DeltaPct = 25, FilterText = "stickney" },
                    out var farePrev);
                Assert.AreEqual(1, appliedFare);
                Assert.AreEqual(3, farePrev.TotalFieldsChanged);
                Assert.AreEqual(40000L, modal.Workspace.Get("tacsim.passengers.ceres").CurrentDoc["entries"]["passenger.nadia"]["def"].Long("opening_fare_minor", 0));

                // Only tacsim.pack.noop remains unchanged -> PruneUnchangedStagedFiles removes it cleanly
                int pruned = modal.PruneUnchangedStagedFiles();
                Assert.AreEqual(1, pruned);
                Assert.IsNull(modal.Workspace.Get("tacsim.pack.noop"));
                Assert.AreEqual(2, modal.Workspace.Count);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ComponentStudioView_EncounterWavePresetsAndProvingFormations_ComputeThreatBudgetAndCommitCleanly()
        {
            var host = new GameObject("EncounterPresetHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var raiderDoc = JsonNode.Parse(@"{ ""schema"": 5, ""raiders"": [] }");
                view.Refresh(raiderDoc, "", ContentStudioCatalog.Empty());
                string partyId = view.TriggerAddRaiderWavePreset("heavy_siege_line");
                Assert.AreEqual("tacsim.raider.heavy_siege_line", partyId);
                Assert.IsNotNull(committed);

                view.Refresh(committed, "", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastRaiderBudget);
                Assert.AreEqual(4788, view.LastRaiderBudget.ThreatBudgetScore);
                Assert.AreEqual("extreme", view.LastRaiderBudget.DifficultyTier);
                Assert.AreEqual(100, view.LastEncounterAudit.EncounterScore);

                committed = null;
                var scDoc = JsonNode.Parse(@"{ ""format"": 1, ""ground"": ""tacsim.arena.proving_ground"", ""chassis"": { ""I"": ""tacsim.unit.line_tank"", ""II"": ""tacsim.unit.line_tank"", ""III"": ""tacsim.unit.heavy_mk1"" }, ""scenarios"": [] }");
                view.Refresh(scDoc, "", ContentStudioCatalog.Empty());
                string scName = view.TriggerAddProvingFormationPreset("ridge_hold");
                Assert.AreEqual("ridge_hold", scName);
                Assert.IsNotNull(committed);

                view.Refresh(committed, "", ContentStudioCatalog.Empty());
                Assert.AreEqual(1, view.LastScenariosReport.Scenarios.Count);
                Assert.AreEqual(6, view.LastScenariosReport.Scenarios[0].RedCount);
                Assert.AreEqual(6, view.LastScenariosReport.Scenarios[0].BlueCount);
                Assert.AreEqual(560, view.LastScenariosReport.Scenarios[0].EngagementDistanceM);
                Assert.AreEqual(100, view.LastEncounterAudit.EncounterScore);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CorridorView_OuterBodyPresetsAndTransferMatrix_AuditAt100AndReportReachability()
        {
            var host = new GameObject("OuterPresetHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimCorridorView(host.transform, null, (d, _) => committed = d, _ => { }, () => { });
                var doc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.sky.outer_bodies"", ""version"": 1, ""kind"": ""rules_definition"" }, ""entries"": {} }");
                doc = TacSimOuterBodiesModel.StampOuterBodyPreset(doc, "main_belt_metallic", out _);
                view.Refresh(doc, "main_belt_metallic", ContentStudioCatalog.Empty());

                string trojanId = view.TriggerStampOuterBodyPreset("trojan_ice_cluster");
                Assert.AreEqual("trojan_ice_cluster", trojanId);
                Assert.IsNotNull(committed);

                committed = TacSimOuterBodiesModel.StampOuterBodyPreset(committed, "jovian_ice_moon", out _);
                committed = TacSimOuterBodiesModel.StampOuterBodyPreset(committed, "kuiper_dwarf_world", out _);
                view.Refresh(committed, "main_belt_metallic", ContentStudioCatalog.Empty());

                Assert.IsNotNull(view.LastOuterBodiesAudit);
                Assert.AreEqual(100, view.LastOuterBodiesAudit.HealthScore);
                Assert.IsNotNull(view.LastOuterTransferMatrix);
                Assert.AreEqual(3, view.LastOuterTransferMatrix.TotalDestinations);
                Assert.AreEqual(2, view.LastOuterTransferMatrix.WithinDrayTankCount);
                Assert.AreEqual(1, view.LastOuterTransferMatrix.ExceedsDrayTankCount);
                Assert.AreEqual("trojan_ice_cluster", view.LastOuterTransferMatrix.NearestBodyId);
                Assert.AreEqual("kuiper_dwarf_world", view.LastOuterTransferMatrix.FarthestBodyId);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void LookStudioView_SpriteArchetypesAndContrastBooster_UpgradeFlatSheetTo100()
        {
            var host = new GameObject("SpriteContrastHost");
            try
            {
                JsonNode latest = null;
                var view = new TacSimLookStudioView(host.transform, null, (doc, _) => latest = doc);
                var flatDoc = JsonNode.Parse(@"{
                    ""units"": [""tacsim.unit.corvette""],
                    ""label"": ""Corvette"",
                    ""short"": ""CRV"",
                    ""size_cm"": [3200, 1200],
                    ""sprites"": {
                        ""size"": [8, 8],
                        ""anchor"": [4, 7],
                        ""palette"": { ""m"": ""steel"" },
                        ""facings"": {
                            ""front"": { ""still"": [""........"","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."",""........""], ""moving"": [[""........"","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."",""........""],[""........"","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."",""........""]] },
                            ""rear"": { ""still"": [""........"","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."",""........""], ""moving"": [[""........"","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."",""........""],[""........"","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."",""........""]] },
                            ""right"": { ""still"": [""........"","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."",""........""], ""moving"": [[""........"","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."",""........""],[""........"","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."",""........""]] }
                        },
                        ""wreck"": [[""........"","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."","".mmmmmm."",""........""]]
                    }
                }");
                view.Refresh(flatDoc, ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastSpriteContrastReport);
                Assert.AreEqual(0, view.LastSpriteContrastReport.ContrastScore);

                int modPx = view.TriggerEnhanceSpriteContrast();
                Assert.AreEqual(324, modPx);
                Assert.AreEqual(100, view.LastSpriteContrastReport.ContrastScore);
                StringAssert.Contains("Contrast: 100%", view.SummaryText);

                view.CreateStarterSpriteSheet("corvette", "cannon");
                Assert.IsNotNull(latest);
                Assert.AreEqual(100, view.LastSpriteContrastReport.ContrastScore);
                Assert.AreEqual(108, view.LastSpriteContrastReport.FilledPixels);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_MindDoctrineTemplatesAndEnvelopePostures_CommitValidZeroWarningDocs()
        {
            var host = new GameObject("MindPostureHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var mindDoc = JsonNode.Parse(@"{ ""kind"": ""mind_script"", ""repo_path"": ""minds/custom.rhai"", ""source"": ""fn think(v, c) { hold(); }"" }");
                view.Refresh(mindDoc, "", ContentStudioCatalog.Empty());
                view.TriggerApplyMindTemplate("flanker");
                Assert.IsNotNull(committed);
                var analysis = TacSimMindScriptModel.Analyze(committed.Str("source", ""));
                Assert.AreEqual(0, analysis.Warnings.Count);
                Assert.AreEqual("I", analysis.RecommendedClass);
                Assert.AreEqual(474, analysis.EstimatedOps);

                committed = null;
                var envDoc = JsonNode.Parse(@"{
                    ""declared_class"": ""II"",
                    ""mind_abi"": ""tacsim.mind.v2"",
                    ""schema"": { ""sections"": [{ ""id"": ""combat"", ""label"": ""Combat"", ""station"": ""weapons"", ""fields"": [
                        { ""id"": ""stand_off_m"", ""label"": ""Stand-Off"", ""widget"": { ""kind"": ""slider"", ""min"": 200, ""max"": 1000, ""step"": 100, ""default"": 600, ""unit"": ""m"" } },
                        { ""id"": ""doctrine_mode"", ""label"": ""Mode"", ""widget"": { ""kind"": ""choice"", ""choices"": [""hold"", ""screen"", ""assault""], ""default"": ""screen"" } },
                        { ""id"": ""emcon_auto"", ""label"": ""EMCON"", ""widget"": { ""kind"": ""toggle"", ""default"": true } }
                    ] }] },
                    ""presets"": {}
                }");
                view.Refresh(envDoc, "", ContentStudioCatalog.Empty());
                string pname = view.TriggerGenerateEnvelopePosturePreset("aggressive");
                Assert.AreEqual("aggressive", pname);
                Assert.IsNotNull(committed);
                view.Refresh(committed, "", ContentStudioCatalog.Empty());
                Assert.AreEqual(100, view.LastMindEnvelopeReport.Score);
                Assert.AreEqual(800, view.LastMindEnvelopeReport.Presets["aggressive"]["stand_off_m"].AsInt(-1));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CorridorView_StorefrontPresetsAndSolvencyStress_StampZeroWarningVendorsAndUpdateTelemetry()
        {
            var host = new GameObject("StorefrontPresetHost");
            try
            {
                JsonNode latest = null;
                var view = new TacSimCorridorView(host.transform, null, (d, _) => latest = d, _ => { }, () => { });
                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.lane.test"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""pallas_port"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""venue"": ""Pallas Outpost"",
                                ""area"": ""neighborhood.pallas_outpost"",
                                ""orgs"": [],
                                ""vendors"": []
                            }
                        }
                    }
                }");

                view.Refresh(doc, "pallas_port", ContentStudioCatalog.Empty());
                string org1 = view.TriggerStampStorefrontPreset("water_chandlery");
                Assert.AreEqual("water_chandlery", org1);
                Assert.IsNotNull(latest);

                view.Refresh(latest, "pallas_port", ContentStudioCatalog.Empty());
                string org2 = view.TriggerStampStorefrontPreset("alloy_foundry");
                Assert.AreEqual("alloy_foundry", org2);

                view.Refresh(latest, "pallas_port", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastStorefrontEconomics);
                Assert.AreEqual(2, view.LastStorefrontEconomics.Vendors.Count);
                Assert.AreEqual(0, view.LastStorefrontEconomics.TotalWarnings);
                Assert.IsNotNull(view.LastSolvencyStress);
                Assert.AreEqual(100, view.LastSolvencyStress.SolvencyHealthScore);
                StringAssert.Contains("Solvency 30d@50%: 100%", view.TelemetryText);

                view.SetSolvencyStressParams(30, 100);
                Assert.AreEqual(100, view.SolvencyDemandFillPct);
                Assert.AreEqual(2, view.LastSolvencyStress.StockoutVendorCount);
                StringAssert.Contains("Solvency 30d@100%: 70%", view.TelemetryText);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_AmmoCoreAndPowerPlantPresets_ApplyKernelKillMatrixAndHullFits()
        {
            var host = new GameObject("AmmoPlantHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var ammoDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.ammo"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": { ""tacsim.ammunition.custom"": { ""kind"": ""ammunition"", ""def"": { ""label"": ""custom"", ""damage"": 10, ""penetration_class"": ""he"", ""count_per_load"": 20 } } }
                }");
                view.Refresh(ammoDoc, "tacsim.ammunition.custom", ContentStudioCatalog.Empty());
                view.TriggerAction(3); // laser_charge
                Assert.IsNotNull(committed);
                view.Refresh(committed, "tacsim.ammunition.custom", ContentStudioCatalog.Empty());
                Assert.IsTrue(view.LastAmmunitionAnalysis.IsBeam);
                Assert.AreEqual(24, view.LastAmmunitionAnalysis.EffectiveArmorDamage);
                Assert.AreEqual(19, view.LastAmmunitionAnalysis.KillMatrix.Find(r => r.TargetLabel == "Tank Front").RoundsToKill);
                StringAssert.Contains("Beam 1/5th Armor: 24 dmg", view.TelemetryText);

                committed = null;
                var plantDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.plants"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": { ""tacsim.plant.custom"": { ""kind"": ""plant"", ""def"": { ""label"": ""custom"", ""mass_kg"": 500, ""states"": [""off"", ""starting"", ""online""] } } }
                }");
                view.Refresh(plantDoc, "tacsim.plant.custom", ContentStudioCatalog.Empty());
                view.TriggerAction(4); // hauler_mk1
                Assert.IsNotNull(committed);
                view.Refresh(committed, "tacsim.plant.custom", ContentStudioCatalog.Empty());
                Assert.AreEqual(30000.0, view.LastPowerPlantAnalysis.MassKg, 0.01);
                Assert.AreEqual(2, view.LastPowerPlantAnalysis.FittingHullCount);
                StringAssert.Contains("Fits: 2/6 hulls", view.TelemetryText);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_IndustryRecipePresetsAndSupplyBalancer_EliminateBottleneck()
        {
            var host = new GameObject("IndustryBalancerHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var cat = ContentStudioCatalog.Empty();
                cat.Goods.Add(new StudioGoodEntry { Id = "metal_ore", Label = "Metal ore", ReferenceMajor = 70.0 });
                cat.Goods.Add(new StudioGoodEntry { Id = "metals", Label = "Metals", ReferenceMajor = 200.0 });
                cat.Goods.Add(new StudioGoodEntry { Id = "carbon_ore", Label = "Carbon ore", ReferenceMajor = 50.0 });
                cat.Goods.Add(new StudioGoodEntry { Id = "structural_alloys", Label = "Structural alloys", ReferenceMajor = 400.0 });
                var bnDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.recipes"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""ore_milling"": { ""kind"": ""recipe"", ""def"": { ""label"": ""Slow Milling"", ""requires"": [""tacsim.works""], ""work_units"": 10, ""output_lots"": ""pooled"", ""inputs"": [{ ""commodity"": ""metal_ore"", ""units"": 10 }], ""outputs"": [{ ""commodity"": ""metals"", ""units"": 4 }] } },
                        ""alloy_smelting"": { ""kind"": ""recipe"", ""def"": { ""label"": ""Fast Smelting"", ""requires"": [""tacsim.works""], ""work_units"": 1, ""output_lots"": ""pooled"", ""inputs"": [{ ""commodity"": ""metals"", ""units"": 5 }, { ""commodity"": ""carbon_ore"", ""units"": 2 }], ""outputs"": [{ ""commodity"": ""structural_alloys"", ""units"": 4 }] } }
                    }
                }");
                view.Refresh(bnDoc, "ore_milling", cat);
                Assert.IsNotNull(view.LastSupplyBottlenecks);
                Assert.AreEqual(1, view.LastSupplyBottlenecks.BottleneckCount);
                Assert.AreEqual(80, view.LastSupplyBottlenecks.BalancedChainScore);

                var balRep = view.TriggerAutoBalanceIndustryWorkUnits(120.0);
                Assert.AreEqual(2, balRep.AdjustedCount);
                Assert.IsNotNull(committed);
                view.Refresh(committed, "ore_milling", cat);
                Assert.AreEqual(0, view.LastSupplyBottlenecks.BottleneckCount);
                Assert.AreEqual(100, view.LastSupplyBottlenecks.BalancedChainScore);

                string stampedId = view.TriggerStampIndustryRecipePreset("cannon_assembly");
                Assert.AreEqual("cannon_assembly", stampedId);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_WorkshopTariffPresetsAndCabAutoAssign_UpdateLanceEstimateAndCoverFleet()
        {
            var host = new GameObject("WorkshopCabHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var tariffDoc = JsonNode.Parse(@"{ ""version"": 1, ""tariff"": { ""cost_per_structural_point_repair"": 100, ""duration_ic_per_structural_point_repair"": 36, ""base_cost_reconstruct_section"": 80000, ""base_duration_ic_reconstruct_section"": 28800, ""cost_repair_component"": 20000, ""duration_ic_repair_component"": 7200, ""labor_cost_replace_component"": 40000, ""duration_ic_replace_component"": 14400, ""cost_per_ammo_round"": 25, ""duration_ic_rearm_component"": 1800, ""min_multiplier_permille"": 500, ""max_multiplier_permille"": 2000 } }");
                view.Refresh(tariffDoc, "", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastFleetRefitEstimate);
                Assert.AreEqual(7488L, view.LastFleetRefitEstimate.FleetTotalBillCr);
                StringAssert.Contains("4-Hull Lance (2 berths): 7488 cr (32h)", view.TelemetryText);

                Assert.IsTrue(view.TriggerApplyWorkshopTariffPreset("coop_subsidized"));
                Assert.IsNotNull(committed);
                view.Refresh(committed, "", ContentStudioCatalog.Empty());
                Assert.AreEqual(0, view.LastWorkshopAudit.ErrorCount);
                Assert.AreEqual(450.0, view.LastWorkshopAudit.RefitMaxCr, 0.01);

                committed = null;
                var cat = ContentStudioCatalog.Empty();
                cat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", IsShip = false });
                cat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.heavy_mk1", IsShip = false });
                cat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk2", IsShip = false });
                var cabDoc = JsonNode.Parse(@"{ ""version"": 1, ""templates"": { ""armour_cab"": { ""applies"": [""tacsim.unit.line_tank""], ""logistics"": { ""berths"": 1, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 220 } }, ""walker_cab"": { ""applies"": [], ""logistics"": { ""berths"": 1, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 220 } } } }");
                view.Refresh(cabDoc, "armour_cab", cat);
                Assert.AreEqual(2, view.LastCabTemplatesAudit.UncoveredGroundUnits.Count);
                int assigned = view.TriggerAutoAssignUncoveredCabUnits();
                Assert.AreEqual(2, assigned);
                view.Refresh(committed, "armour_cab", cat);
                Assert.AreEqual(0, view.LastCabTemplatesAudit.UncoveredGroundUnits.Count);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_SensorEwPresetsAndEnvelopeSimulator_RestoreCoverWithFilter()
        {
            var host = new GameObject("SensorEwHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var sensorDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.sensor"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": { ""tacsim.sensor.custom"": { ""kind"": ""sensor"", ""def"": { ""label"": ""custom"", ""max_range_cells"": 10, ""max_attenuation"": 0 } } }
                }");
                view.Refresh(sensorDoc, "tacsim.sensor.custom", ContentStudioCatalog.Empty());
                view.TriggerAction(1); // visual_mk1
                Assert.IsNotNull(committed);
                view.Refresh(committed, "tacsim.sensor.custom", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastSensorEnvelope);
                Assert.AreEqual(15, view.LastSensorEnvelope.AttenuationBudget);
                Assert.AreEqual(4, view.LastSensorEnvelope.PiercedCoverCount);
                StringAssert.Contains("budget 15, 4/6 cover", view.TelemetryText);

                view.SetSensorEnvelopeParams(1, true);
                Assert.AreEqual(40, view.LastSensorEnvelope.AttenuationBudget);
                Assert.AreEqual(5, view.LastSensorEnvelope.PiercedCoverCount);
                StringAssert.Contains("budget 40, 5/6 cover", view.TelemetryText);

                view.TriggerAction(2); // thermal_mk1
                view.Refresh(committed, "tacsim.sensor.custom", ContentStudioCatalog.Empty());
                Assert.AreEqual(0, view.LastSensorEwReport.ErrorCount);
                Assert.AreEqual(30, view.LastSensorEnvelope.AttenuationBudget);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_SpaceMountFitPresetsAndSalvoSimulator_ApplyZeroWarningLoadouts()
        {
            var host = new GameObject("SpaceMountFitHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var mountDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.space_mounts"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": { ""tacsim.space_mount.custom"": { ""kind"": ""space_mount"", ""def"": { ""label"": ""custom"", ""family"": {} } } }
                }");
                view.Refresh(mountDoc, "tacsim.space_mount.custom", ContentStudioCatalog.Empty());
                view.TriggerAction(3); // spinal_gun
                Assert.IsNotNull(committed);
                view.Refresh(committed, "tacsim.space_mount.custom", ContentStudioCatalog.Empty());
                Assert.AreEqual("spinal", view.LastSpaceMountBallistics.FamilyKind);
                Assert.AreEqual(1450, view.LastSpaceMountBallistics.SustainedDpm);
                Assert.AreEqual(0, view.LastSpaceMountBallistics.ErrorCount);

                committed = null;
                var fitDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.space_fits"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": { ""tacsim.space_fit.custom"": { ""kind"": ""space_fit"", ""def"": { ""label"": ""custom"", ""mounts"": [] } } }
                }");
                view.Refresh(fitDoc, "tacsim.space_fit.custom", ContentStudioCatalog.Empty());
                Assert.IsTrue(view.TriggerApplySpaceFitPreset("dray_hauler"));
                Assert.IsNotNull(committed);
                view.Refresh(committed, "tacsim.space_fit.custom", ContentStudioCatalog.Empty());
                Assert.AreEqual(100, view.LastSpaceFitAudit.ReadinessScore);
                Assert.AreEqual(1, view.LastSalvoInterception.Leakers);
                StringAssert.Contains("Salvo (2t): 1 leaker(s) (partial_leak)", view.TelemetryText);

                view.SetSalvoSimParams(2, true);
                Assert.AreEqual(0, view.LastSalvoInterception.Leakers);
                StringAssert.Contains("Salvo (2t): 0 leaker(s) (clean_stop)", view.TelemetryText);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void RelayViews_FailoverHardeningAndServiceSlaPresets_EliminateSpofAndQueueBacklog()
        {
            var host = new GameObject("RelayFailoverHost");
            try
            {
                JsonNode committedCorridor = null;
                var corrView = new TacSimCorridorView(host.transform, null, (d, _) => committedCorridor = d, _ => { }, () => { });
                var relayPack = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.relay.luna_ceres"", ""version"": 46, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""network"": {
                            ""kind"": ""relay_network"",
                            ""def"": {
                                ""operator_name"": ""Malapert Exchange"",
                                ""nodes"": {
                                    ""ceres"": { ""label"": ""Ceres"", ""place"": { ""pack"": ""p"", ""entry"": ""r"" }, ""coverage"": [{ ""pack"": ""p"", ""entry"": ""r"" }] },
                                    ""kirkwood"": { ""label"": ""Kirkwood"", ""place"": { ""pack"": ""p"", ""entry"": ""r"" }, ""coverage"": [{ ""pack"": ""p"", ""entry"": ""r"" }] },
                                    ""malapert"": { ""label"": ""Malapert"", ""place"": { ""pack"": ""p"", ""entry"": ""r"" }, ""coverage"": [{ ""pack"": ""p"", ""entry"": ""r"" }] },
                                    ""mercury"": { ""label"": ""Mercury"", ""place"": { ""pack"": ""p"", ""entry"": ""r"" }, ""coverage"": [{ ""pack"": ""p"", ""entry"": ""r"" }] },
                                    ""phobos"": { ""label"": ""Phobos"", ""place"": { ""pack"": ""p"", ""entry"": ""r"" }, ""coverage"": [{ ""pack"": ""p"", ""entry"": ""r"" }] }
                                },
                                ""pairs"": {
                                    ""luna_ceres"": { ""capacity_units_per_ic_second"": 8, ""class_policy"": ""exchange"", ""halves"": [{ ""id"": ""lc.a"", ""node"": ""malapert"" }, { ""id"": ""lc.b"", ""node"": ""ceres"" }] },
                                    ""luna_kirkwood"": { ""capacity_units_per_ic_second"": 8, ""class_policy"": ""exchange"", ""halves"": [{ ""id"": ""lk.a"", ""node"": ""malapert"" }, { ""id"": ""lk.b"", ""node"": ""kirkwood"" }] },
                                    ""luna_mercury"": { ""capacity_units_per_ic_second"": 8, ""class_policy"": ""exchange"", ""halves"": [{ ""id"": ""lm.a"", ""node"": ""malapert"" }, { ""id"": ""lm.b"", ""node"": ""mercury"" }] },
                                    ""luna_phobos"": { ""capacity_units_per_ic_second"": 8, ""class_policy"": ""exchange"", ""halves"": [{ ""id"": ""lp.a"", ""node"": ""malapert"" }, { ""id"": ""lp.b"", ""node"": ""phobos"" }] }
                                }
                            }
                        }
                    }
                }");
                corrView.Refresh(relayPack, "network", ContentStudioCatalog.Empty());
                Assert.IsNotNull(corrView.LastRelayFailover);
                Assert.AreEqual(0, corrView.LastRelayFailover.ResilienceScore);
                Assert.AreEqual("FRAGILE", corrView.LastRelayFailover.Grade);

                int added = corrView.TriggerHardenRelayRedundancy();
                Assert.AreEqual(4, added);
                Assert.IsNotNull(committedCorridor);
                corrView.Refresh(committedCorridor, "network", ContentStudioCatalog.Empty());
                Assert.AreEqual(85, corrView.LastRelayFailover.ResilienceScore);
                Assert.AreEqual("RESILIENT", corrView.LastRelayFailover.Grade);
                Assert.AreEqual(0, corrView.LastRelayReport.Warnings.Count);

                JsonNode committedComp = null;
                var compView = new TacSimComponentStudioView(host.transform, null, (d, _) => committedComp = d, _ => { });
                var svcDoc = JsonNode.Parse(@"{
                    ""policy"": { ""version"": 1, ""bytes_per_unit"": 128, ""short_message_bytes"": 1024, ""burst_units"": 8, ""standard_delay_s"": 60, ""deferred_min_s"": 7200, ""window_period_s"": 86400, ""window_start_s"": 0, ""window_duration_s"": 3600, ""aging_s"": 300 },
                    ""retail"": { ""version"": 1, ""standard_minor"": 100, ""priority_minor"": 500 },
                    ""billing"": { ""tariff"": { ""version"": 1, ""standard_minor"": 2500, ""priority_minor"": 10000, ""sovereign_minor"": 50000 }, ""governments"": [] }
                }");
                compView.Refresh(svcDoc, string.Empty, ContentStudioCatalog.Empty());
                Assert.IsNotNull(compView.LastRelayThroughput);
                Assert.IsTrue(compView.LastRelayThroughput.Congested);
                Assert.AreEqual(320, compView.LastRelayThroughput.BacklogUnits);

                compView.TriggerAction(3); // priority_express
                Assert.IsNotNull(committedComp);
                compView.Refresh(committedComp, string.Empty, ContentStudioCatalog.Empty());
                Assert.IsFalse(compView.LastRelayThroughput.Congested);
                Assert.AreEqual(0, compView.LastRelayThroughput.BacklogUnits);
                Assert.AreEqual(2500.0, compView.LastRelayThroughput.DailyRetailRevenueCr, 0.01);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_MiningToolPresetsShiftOptimizerAndResourceStamps_WorkEndToEnd()
        {
            var host = new GameObject("MiningToolHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var drillDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""id"": ""tacsim.tool.drill_core_mk1"",
                    ""label"": ""Mk1 core drill"",
                    ""role"": { ""drill"": { ""cycle_s"": 1800, ""rock_factor"": 2, ""energy_cu"": 2000, ""yield_t"": { ""lean"": 1, ""fair"": 2, ""rich"": 3 } } }
                }");
                view.Refresh(drillDoc, string.Empty, ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastMiningShift);
                Assert.AreEqual(12, view.LastMiningShift.TotalTonnes);
                Assert.AreEqual(840, view.LastMiningShift.GrossRevenueCr);

                view.TriggerAction(3); // drill_fast_auger
                Assert.IsNotNull(committed);
                view.Refresh(committed, string.Empty, ContentStudioCatalog.Empty());
                view.SetMiningShiftParams(8, 2.0, "rich");
                Assert.AreEqual(36, view.LastMiningShift.TotalTonnes);
                Assert.AreEqual(2520, view.LastMiningShift.GrossRevenueCr);

                committed = null;
                var resDoc = JsonNode.Parse(@"{ ""version"": 1, ""resources"": [{ ""id"": ""tacsim.metals"", ""family"": ""metals"", ""code"": ""MET"", ""label"": ""Metals"", ""scale"": 0 }] }");
                view.Refresh(resDoc, string.Empty, ContentStudioCatalog.Empty());
                view.TriggerAction(2); // + Raw Ore
                Assert.IsNotNull(committed);
                Assert.AreEqual(2, committed["resources"].AsArray().Count);
                Assert.AreEqual("ORE", committed["resources"].AsArray()[1].Str("code", ""));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_GoodsHoldCargoPlannerAndArchetypeStamps_OptimizeDrayAndDrayP()
        {
            var host = new GameObject("GoodsPlannerHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var goodsDoc = JsonNode.Parse(@"{
                    ""version"": 10,
                    ""measures"": [
                        { ""id"": ""si.mass_kg"", ""unit"": ""kg"", ""word"": ""mass"" },
                        { ""id"": ""si.volume_l"", ""unit"": ""L"", ""word"": ""packed volume"" }
                    ],
                    ""goods"": [
                        { ""id"": ""structural_alloys"", ""label"": ""Structural alloys"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 300 }, ""reference_major"": 400 },
                        { ""id"": ""instrument_boards"", ""label"": ""Instrument boards"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 2550 }, ""reference_major"": 900 },
                        { ""id"": ""cobalt_ore"", ""label"": ""Cobalt ore"", ""class"": ""trade"", ""stowage"": ""stow.ore"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 600 }, ""reference_major"": 80 }
                    ]
                }");
                view.Refresh(goodsDoc, "structural_alloys", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastHoldCargoPlan);
                Assert.AreEqual(60000L, view.LastHoldCargoPlan.BestCoLoad.TotalValueCr);
                Assert.AreEqual(41.8, view.LastHoldCargoPlan.BestCoLoad.ValueLiftPct, 0.01);

                view.SetCargoPlannerHull("dray_p");
                Assert.AreEqual(51400L, view.LastHoldCargoPlan.BestCoLoad.TotalValueCr);
                Assert.AreEqual(42.8, view.LastHoldCargoPlan.BestCoLoad.ValueLiftPct, 0.01);

                string stampedId = view.TriggerStampGoodPreset("munitions_crate");
                Assert.AreEqual("ammo_crate", stampedId);
                Assert.IsNotNull(committed);
                Assert.AreEqual(4, committed["goods"].AsArray().Count);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_HullLayupQueueAndResolutionPresets_ApplyCleanly()
        {
            var host = new GameObject("HullResHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var hullPack = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""dray"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Dray hull"", ""output_lots"": ""each"", ""work_units"": 288,
                                ""inputs"": [{ ""commodity"": ""structural_alloys"", ""units"": 163 }, { ""commodity"": ""industrial_parts"", ""units"": 55 }],
                                ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.dray"", ""units"": 1 }],
                                ""requires"": [""tacsim.yard""]
                            }
                        }
                    }
                }");
                view.Refresh(hullPack, "dray", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastShipyardQueue);
                Assert.AreEqual(288, view.LastShipyardQueue.FleetMakespanHours);

                string stamped = view.TriggerStampHullLayupPreset("line_tank");
                Assert.AreEqual("line_tank", stamped);
                Assert.IsNotNull(committed);
                view.Refresh(committed, "line_tank", ContentStudioCatalog.Empty());
                Assert.AreEqual(2, view.LastShipyardQueue.TotalHulls);
                Assert.AreEqual(48, view.LastShipyardQueue.HeavyMakespanHours);

                committed = null;
                var resPack = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.resolution"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.resolution.stock"": {
                            ""kind"": ""resolution"",
                            ""def"": { ""label"": ""Stock"", ""hit_curve"": [[0,0],[1000,350]], ""p_min"": 10, ""p_max"": 950 }
                        }
                    }
                }");
                view.Refresh(resPack, "tacsim.resolution.stock", ContentStudioCatalog.Empty());
                view.TriggerAction(3); // precision_optics
                Assert.IsNotNull(committed);
                view.Refresh(committed, "tacsim.resolution.stock", ContentStudioCatalog.Empty());
                Assert.AreEqual(970, view.LastResolutionAnalysis.PMax);
                StringAssert.Contains("1 km Tank: 52.3%", view.TelemetryText);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_GovernedHardwareFabSimAndConductPresets_ApplyCleanly()
        {
            var host = new GameObject("GovHwConductHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var cat = ContentStudioCatalog.Empty();
                cat.Goods.Add(new StudioGoodEntry { Id = "instrument_boards", Stowage = "stow.bulk", ReferenceMajor = 900 });
                cat.Goods.Add(new StudioGoodEntry { Id = "strategic_ore", Stowage = "stow.ore", ReferenceMajor = 600 });

                var hwDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.hardware"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.hardware.catalogue"": { ""kind"": ""hardware_catalogue"", ""def"": {} },
                        ""tacsim.hardware.recipe"": { ""kind"": ""hardware_recipe"", ""def"": {} }
                    }
                }");
                view.Refresh(hwDoc, "tacsim.hardware.catalogue", cat);
                view.TriggerAction(2); // concord_standard
                Assert.IsNotNull(committed);
                view.Refresh(committed, "tacsim.hardware.catalogue", cat);
                Assert.IsNotNull(view.LastGovernedFabMonth);
                Assert.AreEqual(84, view.LastGovernedFabMonth.TotalDiesProduced);
                Assert.AreEqual(63.4, view.LastGovernedFabMonth.BlendedMarginPct, 0.01);

                view.SetHardwareFabUtilization(50);
                Assert.AreEqual(42, view.LastGovernedFabMonth.TotalDiesProduced);

                committed = null;
                view.Refresh(hwDoc, "tacsim.hardware.recipe", cat);
                view.TriggerAction(2); // integrate
                Assert.IsNotNull(committed);
                Assert.AreEqual("integrate", committed["entries"]["tacsim.hardware.recipe"]["def"].Str("process", ""));

                committed = null;
                var conductDoc = JsonNode.Parse(@"{ ""format"": 1, ""name"": ""safe_conduct.ground.v1"", ""ground"": ""tacsim.arena.proving_ground"", ""cases"": [""convoy""], ""escort_cases"": [""convoy""], ""transit_cases"": [""convoy""] }");
                view.Refresh(conductDoc, string.Empty, cat);
                view.TriggerAction(4); // contested_corridor
                Assert.IsNotNull(committed);
                view.Refresh(committed, string.Empty, cat);
                Assert.AreEqual(8, view.LastProvingConductReport.EscortCount);
                Assert.AreEqual(7, view.LastProvingConductReport.SeedCount);
                Assert.AreEqual(240, view.LastProvingConductReport.MaximumS);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_PicketEngagementManifestClassAndArenaQuickActions_ApplyCleanly()
        {
            var host = new GameObject("PicketManifestArenaHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                string hex64 = new string('a', 64);
                var picketDoc = JsonNode.Parse($@"{{
                    ""corvette"": {{ ""commander"": ""Picket"", ""unit"": ""tacsim.unit.corvette"", ""doctrine"": ""p"", ""doctrine_sha256"": ""{hex64}"", ""pos_m"": [-6000,400,0], ""vel_mmps"": [13800,0,0] }},
                    ""raider"": {{ ""commander"": ""Raider"", ""unit"": ""tacsim.unit.raider_heavy"", ""doctrine"": ""r"", ""doctrine_sha256"": ""{hex64}"", ""pos_m"": [120000,0,0], ""vel_mmps"": [-20000,0,0] }},
                    ""interdictor"": {{ ""commander"": ""Interdictor"", ""unit"": ""tacsim.unit.corvette"", ""doctrine"": ""i"", ""doctrine_sha256"": ""{hex64}"", ""pos_m"": [18000,0,0], ""vel_mmps"": [-20000,0,0] }},
                    ""drone"": {{ ""doctrine"": ""d"", ""doctrine_sha256"": ""{hex64}"" }}
                }}");
                view.Refresh(picketDoc, string.Empty, ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastPicketEngagementSim);
                Assert.AreEqual("point_blank_merge", view.LastPicketEngagementSim.Verdict);
                Assert.AreEqual(3610.1, view.LastPicketEngagementSim.TimeToPdS, 0.01);

                view.TriggerAction(3); // long_intercept
                Assert.IsNotNull(committed);
                view.Refresh(committed, string.Empty, ContentStudioCatalog.Empty());
                Assert.AreEqual("laser_brawl", view.LastPicketEngagementSim.Verdict);
                Assert.AreEqual(1257.2, view.LastPicketEngagementSim.TimeToTorpedoS, 0.01);

                committed = null;
                var manifestDoc = JsonNode.Parse(@"{ ""name"": ""picket.doctrine"", ""mind_abi"": ""v1"", ""declared_class"": ""I"", ""ops_ceiling"": 1500 }");
                view.Refresh(manifestDoc, string.Empty, ContentStudioCatalog.Empty());
                view.TriggerAction(4); // class_3_command
                Assert.IsNotNull(committed);
                view.Refresh(committed, string.Empty, ContentStudioCatalog.Empty());
                Assert.AreEqual("III", view.LastDoctrineManifestReport.DeclaredClass);
                Assert.AreEqual(4500L, view.LastDoctrineManifestReport.OpsCeiling);
                Assert.AreEqual(4, view.LastDoctrineManifestReport.ProfileCount);

                committed = null;
                var arenaDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.arena.test"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.arena.test"": {
                            ""kind"": ""arena"",
                            ""def"": { ""cols"": 256, ""rows"": 256, ""entry_zones"": [], ""key_spots"": [], ""waypoints"": { ""nodes"": [], ""edges"": [] }, ""modes"": [], ""tanks"": [] }
                        }
                    }
                }");
                view.Refresh(arenaDoc, "tacsim.arena.test", ContentStudioCatalog.Empty());
                view.TriggerAction(4); // twin_ridge_corridor
                Assert.IsNotNull(committed);
                Assert.AreEqual(2, committed["entries"]["tacsim.arena.test"]["def"]["key_spots"].AsArray().Count);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void UnitDesignerView_ArmorProfileAndRangeSweep_ConserveBudgetAndShiftEnvelope()
        {
            var host = new GameObject("UnitSweepHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimUnitDesignerView(host.transform, null, (d, _) => committed = d);
                var tankDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.line_tank"", ""version"": 4, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.unit.line_tank"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Line Tank"", ""class"": ""armour"",
                                ""sections"": [{
                                    ""id"": ""hull"",
                                    ""facets"": [
                                        { ""id"": ""front"", ""armor"": 400 },
                                        { ""id"": ""left"", ""armor"": 250 },
                                        { ""id"": ""right"", ""armor"": 250 },
                                        { ""id"": ""rear"", ""armor"": 150 },
                                        { ""id"": ""top"", ""armor"": 100 }
                                    ],
                                    ""internals"": 200
                                }],
                                ""components"": [
                                    { ""id"": ""cannon"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.cannon_105"" } },
                                    { ""id"": ""coax"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.mg_coax"" } }
                                ],
                                ""silhouettes"": [{ ""band"": ""front"", ""width_cm"": 350, ""height_cm"": 240 }]
                            }
                        }
                    }
                }");
                view.Refresh(tankDoc);
                Assert.IsNotNull(view.LastRangeSweep);
                Assert.AreEqual("outmatched", view.LastRangeSweep.EnvelopeVerdict);
                Assert.AreEqual(0, view.LastRangeSweep.FavorableRangeCount);

                Assert.IsTrue(view.TriggerApplyArmorProfile("frontal_assault"));
                Assert.IsNotNull(committed);
                view.Refresh(committed);
                Assert.AreEqual(1150, view.CurrentModel.TotalArmor);
                Assert.AreEqual("close_brawler", view.LastRangeSweep.EnvelopeVerdict);
                Assert.AreEqual(2, view.LastRangeSweep.FavorableRangeCount);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void StationLayoutView_EvacuationSimulatorAndEmergencyHatch_ClearsTrappedRoom()
        {
            var host = new GameObject("StationEvacHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimStationLayoutView(host.transform, null, (d, _) => committed = d, _ => { });
                var stationDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""neighborhood.evac_ui"", ""version"": 1, ""kind"": ""neighborhood"" },
                    ""entries"": {
                        ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""name"": ""Hub"", ""floors"": [{ ""index"": 0, ""name"": ""Main"", ""z_offset_m"": 0, ""height_m"": 4.5 }] } },
                        ""room.airlock"": { ""kind"": ""room"", ""def"": { ""name"": ""Docking Airlock"", ""kind"": ""indoor"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[0,0],[10,10]] } } },
                        ""room.vault"": { ""kind"": ""room"", ""def"": { ""name"": ""Sealed Vault"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[30,0],[40,10]] } } }
                    }
                }");
                view.Refresh(stationDoc, ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastEvacuationReport);
                Assert.AreEqual(1, view.LastEvacuationReport.TrappedRoomIds.Count);
                Assert.AreEqual("B", view.LastEvacuationReport.SafetyGrade);

                string exitId = view.TriggerAddEmergencyBulkheadEscape();
                Assert.IsFalse(string.IsNullOrEmpty(exitId));
                Assert.IsNotNull(committed);
                view.Refresh(committed, ContentStudioCatalog.Empty());
                Assert.AreEqual(0, view.LastEvacuationReport.TrappedRoomIds.Count);
                Assert.AreEqual(100, view.LastEvacuationReport.SafetyScore);
                Assert.AreEqual("A", view.LastEvacuationReport.SafetyGrade);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void LookStudioView_SpriteLiveryAndFacingConsistencyAudit_WorksEndToEnd()
        {
            var host = new GameObject("LookLiveryHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimLookStudioView(host.transform, null, (d, _) => committed = d);
                var lookDoc = JsonNode.Parse(@"{
                    ""units"": [""tacsim.unit.line_tank""],
                    ""label"": ""Line Tank"",
                    ""short"": ""TNK"",
                    ""size_cm"": [620, 260],
                    ""weapons"": { ""cannon_105"": ""105"" }
                }");
                view.Refresh(lookDoc, ContentStudioCatalog.Empty());
                view.CreateStarterSpriteSheet("vehicle", "cannon_105");
                Assert.IsNotNull(view.LastSpriteConsistencyAudit);
                Assert.AreEqual(85, view.LastSpriteConsistencyAudit.ConsistencyScore);
                Assert.AreEqual(34, view.LastSpriteContrastReport.TeamPixelPct);

                Assert.AreEqual(4, view.TriggerApplySpriteMaterialLivery("faction_parade"));
                Assert.AreEqual(41, view.LastSpriteContrastReport.TeamPixelPct);
                Assert.AreEqual(4, view.TriggerApplySpriteMaterialLivery("standard_hull"));
                Assert.AreEqual(34, view.LastSpriteContrastReport.TeamPixelPct);

                view.UpgradeSpritesToEightFacings();
                Assert.AreEqual(100, view.LastSpriteConsistencyAudit.ConsistencyScore);
                view.CopyStillToMovingFrame("front", 0);
                Assert.AreEqual(90, view.LastSpriteConsistencyAudit.ConsistencyScore);

                int modified = view.TriggerAutoAnimateStaticFacings(out int animFacings);
                Assert.AreEqual(1, animFacings);
                Assert.AreEqual(14, modified);
                Assert.AreEqual(100, view.LastSpriteConsistencyAudit.ConsistencyScore);
                Assert.IsNotNull(committed);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ContentStudioModal_PrReleaseImpactAndAutoRemediation_FixesAllSafeIssues()
        {
            var go = new GameObject("StudioModalPrRemediationHost");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();

                modal.Workspace.StageEdit(
                    "neighborhood.ceres_freeport",
                    "atlas/neighborhood.ceres_freeport.json",
                    JsonNode.Parse(@"{ ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 4, ""requires"": [] }, ""entries"": { ""room.a"": { ""def"": { ""name"": ""Old"" } } } }"),
                    JsonNode.Parse(@"{ ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 5, ""requires"": [] }, ""entries"": { ""room.a"": { ""def"": { ""name"": ""New"" } } } }"),
                    latchedVersion: 4);
                modal.Workspace.StageEdit(
                    "tacsim.pack.scout_new",
                    "units/scout_new.json",
                    null,
                    JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.scout_new"", ""version"": 1, ""requires"": [{ ""id"": ""neighborhood.ceres_freeport"", ""version"": 4 }] }, ""entries"": { ""tacsim.unit.scout_new"": { ""def"": { ""label"": ""Scout"" } } } }"));
                modal.Workspace.StageEdit(
                    "tacsim.quest.noop",
                    "quests/noop.json",
                    JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.quest.noop"", ""version"": 1 }, ""entries"": {} }"),
                    JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.quest.noop"", ""version"": 1 }, ""entries"": {} }"));

                var before = modal.AnalyzeWorkspacePrImpact();
                Assert.AreEqual(3, before.Domains.Count);
                Assert.AreEqual(3, before.AutoFixableStepCount);
                Assert.IsTrue(modal.ComposeWorkspaceVerificationCommands().Contains("cargo test -p tacsim --test unit_catalog"));

                int totalFixes = modal.AutoRemediateWorkspacePrIssues(out int snaps, out int pruned, out int synced);
                Assert.AreEqual(1, snaps);
                Assert.AreEqual(1, pruned);
                Assert.AreEqual(1, synced);
                Assert.AreEqual(3, totalFixes);
                Assert.AreEqual(2, modal.Workspace.Count);

                var after = modal.AnalyzeWorkspacePrImpact();
                Assert.AreEqual(0, after.AutoFixableStepCount);
                Assert.IsTrue(modal.ComposeWorkspacePrReleaseNotes().Contains("### Domain Impact & Verification Plan"));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void QuestNpcView_CampaignProgressionSimAndQualifyBarePrereqs_WorksEndToEnd()
        {
            var host = new GameObject("QuestCampaignHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimQuestNpcView(host.transform, null, (d, _) => committed = d, _ => { }, () => { });
                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.quests.ceres_arc"", ""version"": 1, ""kind"": ""quests"" },
                    ""entries"": {
                        ""quest.intro"": {
                            ""kind"": ""quest"",
                            ""def"": {
                                ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"",
                                ""title"": ""Intro"", ""destination"": ""ceres"",
                                ""introduction"": ""Start here."", ""completion"": ""Done."",
                                ""checkpoints"": [{ ""id"": ""s1"", ""title"": ""Inspect"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c05_registry"", ""detail"": ""board"", ""instructions"": ""Inspect board."" }]
                            }
                        },
                        ""quest.followup"": {
                            ""kind"": ""quest"",
                            ""def"": {
                                ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"",
                                ""prerequisite"": { ""completed"": { ""quest"": ""quest.intro"" } },
                                ""title"": ""Follow-up"", ""destination"": ""ceres"",
                                ""introduction"": ""Trade goods."", ""completion"": ""Done."",
                                ""checkpoints"": [{ ""id"": ""s2"", ""title"": ""Trade"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c06_exchange"", ""instructions"": ""Trade parts."", ""objective"": { ""kind"": ""trade"", ""origin"": ""ceres"", ""destination"": ""stickney"", ""commodity"": ""industrial_parts"", ""quantity"": 1 } }]
                            }
                        }
                    }
                }");

                view.Refresh(ContentStudioTab.Quests, "tacsim.quests.ceres_arc", doc, "quest.intro", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastQuestCampaignReport);
                Assert.AreEqual(85, view.LastQuestCampaignReport.CampaignHealthScore);
                Assert.AreEqual(2, view.LastQuestCampaignReport.MaxChainDepth);
                Assert.AreEqual(1, view.LastQuestCampaignReport.UnqualifiedPrereqIds.Count);

                Assert.AreEqual(1, view.TriggerQualifyBarePrerequisites());
                Assert.IsNotNull(committed);
                view.Refresh(ContentStudioTab.Quests, "tacsim.quests.ceres_arc", committed, "quest.intro", ContentStudioCatalog.Empty());
                Assert.AreEqual(100, view.LastQuestCampaignReport.CampaignHealthScore);
                Assert.AreEqual(0, view.LastQuestCampaignReport.UnqualifiedPrereqIds.Count);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CorridorView_MultiHopTradeLoopPlannerAndBackhaulSeeder_ClosesDeadhead()
        {
            var host = new GameObject("CorridorLoopsHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimCorridorView(host.transform, null, (d, _) => committed = d, _ => { }, () => { });
                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.lane.ui_loop"", ""version"": 1 },
                    ""entries"": {
                        ""ceres_port"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""venue"": ""Ceres Freeport"", ""location"": ""ceres"",
                                ""vendors"": [{ ""asks"": [{ ""good"": ""metals"", ""price_major"": 200 }], ""stock"": [{ ""good"": ""metals"", ""qty"": 200 }], ""bids"": [] }]
                            }
                        },
                        ""stickney_port"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""venue"": ""Stickney Yards"", ""location"": ""stickney"",
                                ""vendors"": [{ ""asks"": [], ""stock"": [], ""bids"": [{ ""good"": ""metals"", ""price_major"": 280, ""intake"": 200 }] }]
                            }
                        },
                        ""route.cs"": { ""kind"": ""route"", ""def"": { ""from"": ""ceres"", ""to"": ""stickney"", ""duration_days"": 4, ""hazard"": 2 } },
                        ""route.sc"": { ""kind"": ""route"", ""def"": { ""from"": ""stickney"", ""to"": ""ceres"", ""duration_days"": 4, ""hazard"": 2 } }
                    }
                }");
                view.Refresh(doc, "ceres_port", ContentStudioCatalog.Empty());
                view.SetMode(CorridorVisualMode.Arbitrage);
                Assert.IsNotNull(view.LastTradeLoopReport);
                Assert.AreEqual(0, view.LastTradeLoopReport.TwoWayBalanceScore);
                Assert.AreEqual(1, view.LastTradeLoopReport.DeadheadRoutes.Count);

                Assert.IsTrue(view.TriggerSeedBestBackhaulLeg("industrial_parts", 180.0, 35.0));
                Assert.IsNotNull(committed);
                view.Refresh(committed, "ceres_port", ContentStudioCatalog.Empty());
                Assert.AreEqual(100, view.LastTradeLoopReport.TwoWayBalanceScore);
                Assert.AreEqual(1, view.LastTradeLoopReport.RoundTripCount);
                Assert.AreEqual(0, view.LastTradeLoopReport.DeadheadRoutes.Count);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_ArenaMatchFairnessAndAutoBalance_RestoresParity()
        {
            var host = new GameObject("ArenaFairnessHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var arenaDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.arena_fair"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""tacsim.arena.proving_ground"": {
                            ""kind"": ""arena"",
                            ""def"": {
                                ""label"": ""Skewed Basin"", ""cols"": 256, ""rows"": 256, ""cell_cm"": 1000,
                                ""entry_zones"": [
                                    { ""team"": ""red"", ""x0"": 0, ""y0"": 0, ""x1"": 15, ""y1"": 255 },
                                    { ""team"": ""blue"", ""x0"": 248, ""y0"": 0, ""x1"": 255, ""y1"": 255 }
                                ],
                                ""key_spots"": [{ ""name"": ""Forward Outpost"", ""x"": 70, ""y"": 128 }],
                                ""waypoints"": {
                                    ""nodes"": [
                                        { ""id"": ""muster_red"", ""x"": 10, ""y"": 128 },
                                        { ""id"": ""forward_red"", ""x"": 70, ""y"": 128 },
                                        { ""id"": ""muster_blue"", ""x"": 250, ""y"": 128 }
                                    ],
                                    ""edges"": [[""muster_red"", ""forward_red""], [""forward_red"", ""muster_blue""]]
                                },
                                ""modes"": [{ ""mode"": ""hold"", ""spot"": ""Forward Outpost"", ""radius_cells"": 6, ""hold_ms"": 45000 }],
                                ""tanks"": [
                                    { ""id"": ""red_1"", ""name"": ""Red 1"", ""team"": ""red"", ""x"": 6, ""y"": 128, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                                    { ""id"": ""red_2"", ""name"": ""Red 2"", ""team"": ""red"", ""x"": 6, ""y"": 124, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                                    { ""id"": ""blue_1"", ""name"": ""Blue 1"", ""team"": ""blue"", ""x"": 250, ""y"": 128, ""heading_mdeg"": 270000, ""unit"": ""tacsim.unit.line_tank"" }
                                ]
                            }
                        }
                    }
                }");
                view.Refresh(arenaDoc, "tacsim.arena.proving_ground", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastArenaMatchFairness);
                Assert.AreEqual(1, view.LastArenaMatchFairness.UncontestableModeCount);
                Assert.AreEqual(1, view.LastArenaMatchFairness.SpawnDelta);

                int fixes = view.TriggerAutoBalanceArenaFairness();
                Assert.AreEqual(3, fixes);
                Assert.IsNotNull(committed);
                view.Refresh(committed, "tacsim.arena.proving_ground", ContentStudioCatalog.Empty());
                Assert.AreEqual(0, view.LastArenaMatchFairness.UncontestableModeCount);
                Assert.AreEqual(0, view.LastArenaMatchFairness.SpawnDelta);
                Assert.AreEqual(0, view.LastArenaMatchFairness.EntryAreaDeltaPct);
                Assert.AreEqual(85, view.LastArenaMatchFairness.MatchFairnessScore);
                Assert.AreEqual("B", view.LastArenaMatchFairness.FairnessGrade);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ContentStudioModal_ReleaseTriageScorecard_RanksBlockersAndExportsMarkdown()
        {
            var go = new GameObject("StudioTriageScorecardHost");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                using (var ws = new MushWsClient())
                {
                    modal.BindClient(ws);
                    modal.SetStudioOpen(true);
                    Assert.IsTrue(ws.TryDequeueOutbound(out string catWire));
                    ulong id = JsonNode.Parse(catWire)["d"].ULong("id");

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
                                            {{ ""pack_id"": ""neighborhood.ceres_freeport"", ""version"": 4, ""latched_version"": 4, ""rooms"": [{{ ""id"": ""c01"", ""name"": ""Dock"", ""details"": [] }}] }}
                                        ],
                                        ""audit"": {{
                                            ""checked_packs"": 6, ""error_count"": 1, ""warning_count"": 1, ""drift_count"": 1,
                                            ""findings"": [
                                                {{ ""severity"": ""error"", ""category"": ""station"", ""pack_id"": ""neighborhood.ceres_freeport"", ""entry_id"": ""room.missing"", ""message"": ""Dock points to missing room."" }},
                                                {{ ""severity"": ""warning"", ""category"": ""industry"", ""pack_id"": ""tacsim.industry.recipes"", ""entry_id"": ""fittings"", ""message"": ""Negative alloy margin."" }}
                                            ],
                                            ""drift"": [
                                                {{ ""pack_id"": ""tacsim.lane.ceres_phobos"", ""repo_path"": ""lane/ceres_phobos.json"", ""status"": ""version_drift"", ""shipped_version"": 4, ""live_version"": 3, ""detail"": ""Live v3 differs from shipped v4."" }}
                                            ]
                                        }}
                                    }}
                                }}
                            }}
                        }}")
                    });
                    ws.PumpMainThread();

                    var scorecard = modal.RunReleaseTriageScorecard();
                    Assert.IsNotNull(scorecard);
                    Assert.AreSame(scorecard, modal.LastReleaseScorecard);
                    Assert.AreEqual("blocked", scorecard.ReleaseGateStatus);
                    Assert.AreEqual(1, scorecard.BlockerPackCount);
                    Assert.AreEqual(3, scorecard.Hotspots.Count);
                    Assert.AreEqual("neighborhood.ceres_freeport", scorecard.Hotspots[0].PackId);
                    Assert.AreEqual("blocker", scorecard.Hotspots[0].SeverityTier);
                    Assert.AreEqual(40, scorecard.Hotspots[0].UrgencyScore);

                    string md = modal.ExportReleaseTriageMarkdown();
                    Assert.That(md, Does.Contain("## Content Studio Release Triage Scorecard"));
                    Assert.That(md, Does.Contain("neighborhood.ceres_freeport"));
                    Assert.That(md, Does.Contain("tacsim.lane.ceres_phobos"));
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ContentStudioModal_CatalogOrphanAudit_DetectsUnusedModelsAndJumpsToPack()
        {
            var go = new GameObject("StudioOrphanAuditHost");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                using (var ws = new MushWsClient())
                {
                    modal.BindClient(ws);
                    modal.SetStudioOpen(true);
                    Assert.IsTrue(ws.TryDequeueOutbound(out string catWire));
                    ulong id = JsonNode.Parse(catWire)["d"].ULong("id");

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
                                            {{ ""pack_id"": ""neighborhood.ceres_freeport"", ""rooms"": [{{ ""id"": ""room.empty"", ""name"": ""Empty Bay"", ""details"": [] }}] }}
                                        ],
                                        ""looks"": [
                                            {{ ""id"": ""look.unused"", ""label"": ""Unused Look"", ""model"": """", ""units"": [] }}
                                        ],
                                        ""models"": [
                                            {{ ""id"": ""model.orphan_ship"", ""asset_pack"": ""ships"", ""bytes"": 204800 }}
                                        ]
                                    }}
                                }}
                            }}
                        }}")
                    });
                    ws.PumpMainThread();

                    var report = modal.RunCatalogOrphanAudit();
                    Assert.IsNotNull(report);
                    Assert.AreSame(report, modal.LastOrphanAudit);
                    Assert.AreEqual(3, report.TotalOrphans);
                    Assert.AreEqual(1, report.UnusedModelCount);
                    Assert.AreEqual(204800L, report.TotalModelBytesWasted);
                    Assert.AreEqual(88, report.CleanlinessScore);

                    Assert.IsTrue(modal.JumpToOrphanItem(report.Items[0]));
                    Assert.AreEqual(ContentStudioTab.Stations, modal.ActiveTab);
                    Assert.That(modal.StatusMessage, Does.Contain("Orphan Auditor"));
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ContentStudioModal_BatchRebalanceBundle_PreviewsGuardrailsAndAppliesMultiPackPass()
        {
            var go = new GameObject("StudioBatchBundleHost");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                modal.Workspace.StageEdit("tacsim.unit.line_tank", "units/line_tank.json", null, JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.unit.line_tank"", ""version"": 1 },
                    ""entries"": {
                        ""tacsim.unit.line_tank"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Line Tank"", ""class"": ""armour"",
                                ""sections"": [{ ""id"": ""hull"", ""internals"": 200, ""facets"": [{ ""id"": ""front"", ""armor"": 400 }] }]
                            }
                        }
                    }
                }"));
                modal.Workspace.StageEdit("tacsim.weapon.cannon_105", "weapons/cannon_105.json", null, JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.weapon.cannon_105"", ""version"": 1 },
                    ""entries"": {
                        ""tacsim.weapon.cannon_105"": {
                            ""kind"": ""weapon"",
                            ""def"": { ""label"": ""105mm Cannon"", ""cycle_ms"": 15000, ""heat_per_shot"": 20 }
                        }
                    }
                }"));

                var preview = modal.PreviewBatchRebalanceBundle("durable_brawler_pass");
                Assert.IsNotNull(preview);
                Assert.AreSame(preview, modal.LastBatchBundlePreview);
                Assert.AreEqual("safe", preview.SafetyGrade);
                Assert.AreEqual(2, preview.AffectedFiles.Count);
                Assert.AreEqual(4, preview.TotalFieldsChanged);

                int applied = modal.ApplyBatchRebalanceBundle("durable_brawler_pass", "", out var appliedPreview);
                Assert.AreEqual(2, applied);
                Assert.AreEqual("safe", appliedPreview.SafetyGrade);
                Assert.AreEqual(480L, modal.Workspace.Get("tacsim.unit.line_tank").CurrentDoc["entries"]["tacsim.unit.line_tank"]["def"]["sections"].AsArray()[0]["facets"].AsArray()[0].Long("armor", -1));
                Assert.AreEqual(16500L, modal.Workspace.Get("tacsim.weapon.cannon_105").CurrentDoc["entries"]["tacsim.weapon.cannon_105"]["def"].Long("cycle_ms", -1));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void StationLayoutView_OccupancyAutoRebalance_StaffsStorefrontAndRelievesCrowding()
        {
            var host = new GameObject("StationOccRebalanceHost");
            try
            {
                var view = new TacSimStationLayoutView(host.transform, null, (_, __) => { }, _ => { });
                var stDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""neighborhood.rebalance_hub"", ""version"": 1, ""kind"": ""neighborhood"" },
                    ""entries"": {
                        ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""name"": ""Hub"", ""floors"": [{ ""index"": 0, ""name"": ""Main"", ""z_offset_m"": 0, ""height_m"": 4.5 }] } },
                        ""room.berth"": { ""kind"": ""room"", ""def"": { ""name"": ""Berth"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[0, 0], [10, 10]] } } },
                        ""room.market"": { ""kind"": ""room"", ""def"": { ""name"": ""Market"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[20, 0], [30, 10]] } } },
                        ""item.kiosk"": { ""kind"": ""item"", ""def"": { ""name"": ""Kiosk"", ""room"": ""room.market"" } }
                    }
                }");
                var cat = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                    ""npcs"": [
                        { ""pack_id"": ""tacsim.cast.rebalance_hub"", ""entry_id"": ""npc.a"", ""name"": ""Clerk A"", ""room_pack"": ""neighborhood.rebalance_hub"", ""room"": ""room.berth"", ""code_bound"": false },
                        { ""pack_id"": ""tacsim.cast.rebalance_hub"", ""entry_id"": ""npc.b"", ""name"": ""Clerk B"", ""room_pack"": ""neighborhood.rebalance_hub"", ""room"": ""room.berth"", ""code_bound"": false }
                    ]
                }"));
                view.Refresh(stDoc, cat);
                Assert.IsNotNull(view.LastOccupancyRebalancePlan);
                Assert.AreEqual(1, view.LastOccupancyRebalancePlan.Moves.Count);
                Assert.AreEqual("npc.a", view.LastOccupancyRebalancePlan.Moves[0].NpcEntryId);
                Assert.AreEqual("room.market", view.LastOccupancyRebalancePlan.Moves[0].ToRoomId);
                Assert.AreEqual(100, view.LastOccupancyRebalancePlan.AfterLivelinessScore);

                var castDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.cast.rebalance_hub"", ""version"": 1 },
                    ""entries"": {
                        ""npc.a"": { ""kind"": ""npc"", ""def"": { ""name"": ""Clerk A"", ""room"": ""room.berth"" } },
                        ""npc.b"": { ""kind"": ""npc"", ""def"": { ""name"": ""Clerk B"", ""room"": ""room.berth"" } }
                    }
                }");
                var nextCast = view.TriggerOccupancyRebalanceOnCastDoc(castDoc, out int moved);
                Assert.AreEqual(1, moved);
                Assert.AreEqual("room.market", nextCast["entries"]["npc.a"]["def"].Str("room", ""));
                Assert.AreEqual("room.berth", nextCast["entries"]["npc.b"]["def"].Str("room", ""));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void UnitDesignerView_FleetClassTierAuditAndNormalizer_NormalizesOvertunedDraft()
        {
            var host = new GameObject("UnitTierNormalizerHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimUnitDesignerView(host.transform, null, (d, _) => committed = d);
                var peers = new System.Collections.Generic.List<StudioUnitCatalogEntry>
                {
                    new StudioUnitCatalogEntry { PackId = "p1", UnitId = "tacsim.unit.scout_tank", Label = "Scout Tank", UnitClass = "armour", TotalArmor = 600, TotalInternals = 150, SectionCount = 1, WeaponCount = 1 },
                    new StudioUnitCatalogEntry { PackId = "p2", UnitId = "tacsim.unit.line_tank", Label = "Line Tank", UnitClass = "armour", TotalArmor = 1000, TotalInternals = 200, SectionCount = 1, WeaponCount = 2 },
                    new StudioUnitCatalogEntry { PackId = "p3", UnitId = "tacsim.unit.heavy_mk1", Label = "Heavy Tank", UnitClass = "armour", TotalArmor = 1400, TotalInternals = 300, SectionCount = 1, WeaponCount = 2 },
                };
                var draft = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.super_tank"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.unit.super_tank"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Super Tank"", ""class"": ""armour"",
                                ""sections"": [{
                                    ""id"": ""hull"", ""internals"": 400,
                                    ""facets"": [
                                        { ""id"": ""front"", ""armor"": 1200 },
                                        { ""id"": ""left"", ""armor"": 600 },
                                        { ""id"": ""right"", ""armor"": 600 },
                                        { ""id"": ""rear"", ""armor"": 400 }
                                    ]
                                }],
                                ""components"": [{ ""id"": ""main_gun"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.cannon_105"" } }]
                            }
                        }
                    }
                }");
                view.Refresh(draft, peers);
                Assert.IsNotNull(view.LastClassTierAudit);
                Assert.AreEqual("overtuned", view.LastClassTierAudit.ActiveVerdict);
                Assert.AreEqual(167, view.LastClassTierAudit.ActiveEhpDeltaPct);

                Assert.IsTrue(view.TriggerNormalizeToClassMedian());
                Assert.IsNotNull(committed);
                view.Refresh(committed, peers);
                Assert.AreEqual("within_band", view.LastClassTierAudit.ActiveVerdict);
                Assert.AreEqual(0, view.LastClassTierAudit.ActiveEhpDeltaPct);
                Assert.AreEqual(1200, view.LastClassTierAudit.ActiveEhp);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void StationLayoutView_AutoSanitizeProse_ReplacesBannedClichesAndRestoresFullScore()
        {
            var host = new GameObject("StationProseSanitizeHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimStationLayoutView(host.transform, null, (d, _) => committed = d, _ => { });
                var stDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""neighborhood.prose_clean"", ""version"": 1, ""kind"": ""neighborhood"" },
                    ""entries"": {
                        ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""name"": ""Hub"", ""floors"": [{ ""index"": 0, ""name"": ""Dock"", ""z_offset_m"": 0, ""height_m"": 4.5 }] } },
                        ""room.berth"": {
                            ""kind"": ""room"",
                            ""def"": {
                                ""name"": ""Berth"", ""kind"": ""indoor"",
                                ""short_desc"": ""Docking berth."",
                                ""desc"": ""You see a warp ship docked on gravity plating."",
                                ""surface"": { ""floor"": [""structure.hub"", 0] },
                                ""footprint"": { ""rect"": [[0, 0], [10, 10]] },
                                ""details"": {}
                            }
                        }
                    }
                }");
                view.Refresh(stDoc, ContentStudioCatalog.Empty());
                Assert.Less(view.LastProseLintReport.ProseScore, 100);

                int fixes = view.TriggerAutoSanitizeProse();
                Assert.AreEqual(3, fixes);
                Assert.IsNotNull(committed);
                view.Refresh(committed, ContentStudioCatalog.Empty());
                Assert.AreEqual(100, view.LastProseLintReport.ProseScore);
                Assert.AreEqual(0, view.LastProseLintReport.Findings.Count);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CorridorView_OuterExpeditionAndMiningCircuit_PlansIsruRefuelAndSingleTankModes()
        {
            var host = new GameObject("OuterExpeditionHost");
            try
            {
                var view = new TacSimCorridorView(host.transform, null, (_, __) => { }, _ => { }, () => { });
                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.sky.outer_bodies"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {}
                }");
                doc = TacSimOuterBodiesModel.StampOuterBodyPreset(doc, "main_belt_metallic", out _);
                doc = TacSimOuterBodiesModel.StampOuterBodyPreset(doc, "trojan_ice_cluster", out _);
                doc = TacSimOuterBodiesModel.StampOuterBodyPreset(doc, "kuiper_dwarf_world", out _);

                view.Refresh(doc, "main_belt_metallic", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastOuterMiningCircuit);
                Assert.AreEqual("refuel_viable", view.LastOuterMiningCircuit.FeasibilityVerdict);
                Assert.AreEqual(1, view.LastOuterMiningCircuit.RefuelStopCount);
                Assert.AreEqual(92, view.LastOuterMiningCircuit.ExpeditionScore);

                var kuiperPlan = view.PlanCustomOuterExpedition(new[] { "main_belt_metallic", "kuiper_dwarf_world" }, 0.0, 1000.0);
                Assert.AreEqual("infeasible", kuiperPlan.FeasibilityVerdict);
                Assert.AreEqual(1, kuiperPlan.ExceedsTankLegCount);
                Assert.AreEqual(60, kuiperPlan.ExpeditionScore);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentStudioView_SupplyChainBomAndUnderwaterRebalancer_ExpandsChainAndFixesMargin()
        {
            var host = new GameObject("SupplyChainBomHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d, _ => { });
                var cat = ContentStudioCatalog.Empty();
                cat.Goods.Add(new StudioGoodEntry { Id = "metal_ore", Label = "Metal Ore", GoodClass = "raw", ReferenceMajor = 100.0 });
                cat.Goods.Add(new StudioGoodEntry { Id = "metals", Label = "Metals", GoodClass = "trade", ReferenceMajor = 250.0 });
                cat.Goods.Add(new StudioGoodEntry { Id = "alloys", Label = "Alloys", GoodClass = "trade", ReferenceMajor = 450.0 });
                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.industry.bom"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""rec.smelt"": { ""kind"": ""recipe"", ""def"": { ""label"": ""Smelt"", ""requires"": [""tacsim.smelter""], ""work_units"": 2, ""inputs"": [{ ""commodity"": ""metal_ore"", ""units"": 2 }], ""outputs"": [{ ""commodity"": ""metals"", ""units"": 1 }] } },
                        ""rec.alloy"": { ""kind"": ""recipe"", ""def"": { ""label"": ""Forge"", ""requires"": [""tacsim.foundry""], ""work_units"": 3, ""inputs"": [{ ""commodity"": ""metals"", ""units"": 2 }], ""outputs"": [{ ""commodity"": ""alloys"", ""units"": 1 }] } }
                    }
                }");
                view.Refresh(doc, "rec.alloy", cat);
                Assert.IsNotNull(view.LastSupplyChainBom);
                Assert.AreEqual(2, view.LastSupplyChainBom.ChainDepth);
                Assert.AreEqual(4.0, view.LastSupplyChainBom.RawFeedstock[0].Units, 1e-6);

                int fixedCount = view.TriggerRebalanceUnderwaterRecipes(25.0);
                Assert.AreEqual(1, fixedCount);
                Assert.IsNotNull(committed);
                view.Refresh(committed, "rec.alloy", cat);
                Assert.AreEqual(0, view.LastSupplyChainGraph.UnderwaterRecipeIds.Count);
                Assert.AreEqual(2.0, view.LastSupplyChainBom.RawFeedstock[0].Units, 1e-6);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
