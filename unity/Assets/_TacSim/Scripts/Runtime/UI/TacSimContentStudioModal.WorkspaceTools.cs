// The tools of the Tools panel for the staged files together, for one pack, and for the server's catalog.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using TacSim.Core;
using UnityEngine;

namespace TacSim.UI
{
    public sealed partial class TacSimContentStudioModal
    {
        // ---- What a tool for many files would change ----

        private string ChangesOfDocs(IEnumerable<TacSimPrReadinessModel.StudioWorkspaceDocUpdate> updates)
        {
            var parts = new List<string>();
            foreach (var u in updates)
            {
                var file = Workspace.Get(u.Id);
                string changes = file != null ? TacSimSemanticDiffModel.ListChanges(file.CurrentDoc, u.NextDoc) : string.Empty;
                if (changes.Length > 0) parts.Add($"{file.RepoPath}: {changes}");
            }
            return string.Join("; ", parts);
        }

        private string ChangesOfPlan(
            IEnumerable<TacSimPrReadinessModel.StudioWorkspaceDocUpdate> updates,
            IEnumerable<string> dropped,
            IEnumerable<string> keptAsOld)
        {
            var parts = new List<string>();
            string docs = ChangesOfDocs(updates);
            if (docs.Length > 0) parts.Add(docs);
            foreach (string id in dropped) parts.Add($"{Workspace.Get(id)?.RepoPath ?? id}: leaves the workspace, because nothing in it changed");
            foreach (string id in keptAsOld)
                if (Workspace.Get(id) != null && !Workspace.Get(id).PreserveHistorical) parts.Add($"{Workspace.Get(id).RepoPath}: its live text is kept as a -vN copy");
            return string.Join("; ", parts);
        }

        private static List<TacSimPrReadinessModel.StudioWorkspaceDocUpdate> UpdatesOf(IEnumerable<StudioBatchAffectedFile> files)
        {
            var updates = new List<TacSimPrReadinessModel.StudioWorkspaceDocUpdate>();
            foreach (var f in files) updates.Add(new TacSimPrReadinessModel.StudioWorkspaceDocUpdate { Id = f.Id, NextDoc = f.NextDoc });
            return updates;
        }

        // The staged files with an edit made to a copy of them.
        private List<TacSimPrReadinessModel.StudioWorkspaceDocUpdate> UpdatesOnCopy(Action<ContentWorkspaceChangeSet> edit)
        {
            var copy = new ContentWorkspaceChangeSet();
            foreach (var f in Workspace.GetAllFiles())
                copy.StageEdit(f.Id, f.RepoPath, TryParseBaselineObject(f.BaselinePrettyJson), f.SignedDoc ?? f.CurrentDoc, f.LatchedVersion);
            edit(copy);
            var updates = new List<TacSimPrReadinessModel.StudioWorkspaceDocUpdate>();
            foreach (var f in copy.GetAllFiles()) updates.Add(new TacSimPrReadinessModel.StudioWorkspaceDocUpdate { Id = f.Id, NextDoc = f.CurrentDoc });
            return updates;
        }

        // Stage what a tool for the whole workspace worked out. One Undo takes its texts back.
        private void StagePlan(
            IReadOnlyList<TacSimPrReadinessModel.StudioWorkspaceDocUpdate> updates,
            IReadOnlyList<string> dropped,
            IReadOnlyList<string> keptAsOld)
        {
            StageBatch(() =>
            {
                for (int i = 0; i < dropped.Count; i++) Workspace.Remove(dropped[i]);
                StageUpdatedDocs(updates);
                for (int i = 0; i < keptAsOld.Count; i++) Workspace.SetPreserveHistorical(keptAsOld[i], true);
            });
            InvalidateWorkspacePrState();
        }

        private List<TacSimPrReadinessModel.StudioWorkspaceDocUpdate> HealAllUpdates(out string summary)
        {
            var healed = TacSimWorkspaceQualityRollupModel.HealStagedPacks(Workspace.GetAllFiles(), Catalog);
            summary = healed.Summary;
            return healed.HealedFiles.ConvertAll(f => new TacSimPrReadinessModel.StudioWorkspaceDocUpdate { Id = f.Id, NextDoc = f.NextDoc });
        }

        /// <summary>Mend in every staged file what the server refuses, and nothing else (Q-53-21).</summary>
        public void TriggerHealAllStaged()
        {
            var updates = HealAllUpdates(out string summary);
            if (updates.Count == 0) return;
            StageBatch(() => StageUpdatedDocs(updates));
            StatusMessage = summary;
            RefreshAllViews();
        }

        // ---- The staged files ----

        private void AddWorkspaceTools(List<StudioTool> tools)
        {
            List<string> staged() => new List<StagedContentFile>(Workspace.GetAllFiles()).ConvertAll(f => f.Id);

            tools.Add(Tell("List Files", "The staged files of one state.", i =>
            {
                SetWorkspaceFilters(i.Text(0), i.Text(1), WorkspaceDiffChangesOnly, WorkspaceDiffSearchQuery);
                var files = GetFilteredWorkspaceFiles();
                return Lines($"{files.Count} file(s)", files.ConvertAll(f => $"{f.RepoPath} ({f.Id})"));
            }, Pick("State", "all", "unsigned", "refused", "new", "cascade"), MayBox("With the words")));
            tools.Add(Tell("File Diff", "The diff of the selected file.", i =>
            {
                SetWorkspaceFilters(WorkspaceStatusFilter, WorkspaceFilterQuery, i.Yes(0), i.Text(1));
                return GetFilteredWorkspaceDiff(SelectedEntryId);
            }, Pick("Changed lines only", "yes", "no"), MayBox("With the words")));
            tools.Add(Tell("Diff of All Files", "One diff of every staged file, to copy.", i => BuildCombinedWorkspaceDiff()));
            tools.Add(Do("Review Followers", "Opens the first file that a check staged because it requires another.", i =>
            {
                if (ReviewCascadeInWorkspace()) RequestRead(FocusedWorkspacePackId);
                else ErrorMessage = "No check has staged a file that requires another.";
            }));
            tools.Add(Do("Keep Live Text", "Puts the live text of the selected file into the pull request as a -vN copy, or leaves it out.",
                i =>
                {
                    var file = Workspace.Get(SelectedEntryId);
                    if (file == null) throw new StudioToolProblem("No file is staged.");
                    SetPreserveHistorical(file.Id, i.Yes(0));
                    StatusMessage = $"{file.RepoPath}: the live text is {(i.Yes(0) ? "kept as a -vN copy" : "not kept")}.";
                }, Pick("Keep it", "yes", "no")));
            var clear = Do("Clear Workspace", "Drops every staged file with its edits. Save a snapshot first if you may want them again.", i => ClearWorkspace());
            clear.AsksFirst = true;
            clear.Changes = i => string.Join("; ", new List<StagedContentFile>(Workspace.GetAllFiles()).ConvertAll(f => f.RepoPath + ": leaves the workspace"));
            tools.Add(clear);
            tools.Add(Tell("Save Snapshot", "Copies all staged files to the clipboard as one text. Keep it in a file.", i =>
            {
                string text = ExportWorkspaceSnapshot();
                GUIUtility.systemCopyBuffer = text;
                return $"Copied {Workspace.Count} staged file(s), {text.Length} characters.";
            }));
            var restore = Do("Restore Snapshot", "Reads a snapshot from the clipboard. It takes the place of all staged files.", i => RestoreWorkspaceSnapshot(GUIUtility.systemCopyBuffer));
            restore.AsksFirst = true;
            restore.Changes = i => $"{Workspace.Count} staged file(s) leave the workspace; the clipboard's {(GUIUtility.systemCopyBuffer ?? string.Empty).Length} characters take their place";
            tools.Add(restore);

            var heal = Do("Heal All", "Mends in every staged file what the server refuses, and pins that are out of date.", i => TriggerHealAllStaged());
            heal.AsksFirst = true;
            heal.Changes = i => ChangesOfDocs(HealAllUpdates(out _));
            tools.Add(heal);
            tools.Add(Tell("Reference Check", "References between packs that lead nowhere.", i =>
            {
                var audit = AnalyzeWorkspaceCrossPackRefs();
                return Lines(audit.Summary, audit.Findings.ConvertAll(f => f.Candidates.Count > 0 ? $"{f.Message} It could be: {string.Join(", ", f.Candidates)}." : f.Message));
            }));
            var sync = Do("Sync References", "Mends the references that a rename in the workspace broke. For one that could go to more than one place, choose the place.",
                i => TriggerSyncWorkspaceCrossPackRefs(ChoiceOf(i)),
                MayHint("Reference", () => AnalyzeWorkspaceCrossPackRefs().Findings.FindAll(f => f.Candidates.Count > 0).ConvertAll(f => f.Key)),
                MayHint("Goes to", () =>
                {
                    var all = new List<string>();
                    foreach (var f in AnalyzeWorkspaceCrossPackRefs().Findings) all.AddRange(f.Candidates);
                    return all;
                }));
            sync.AsksFirst = true;
            sync.Changes = i => ChangesOfDocs(TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(Workspace.GetAllFiles(), Catalog, ChoiceOf(i)).UpdatedDocs);
            tools.Add(sync);
            var pins = Do("Sync Pins", "Raises each pin that is older than the pack it names.", i => SyncWorkspaceDependencyPins(out _));
            pins.AsksFirst = true;
            pins.Changes = i => ChangesOfDocs(UpdatesOnCopy(copy => TacSimPackDependencyDagModel.SyncStagedRequiresVersions(copy, Catalog?.Packs, out _)));
            tools.Add(pins);
            tools.Add(Do("Drop Unchanged Files", "Takes the files whose text is still the baseline's out of the workspace.", i => PruneUnchangedStagedFiles()));

            tools.Add(Tell("Drift from the World", "Staged files whose pack the running world has in another version.", i =>
            {
                var plan = RunLiveDriftSyncPlan();
                return Lines(plan.Summary, plan.Items.ConvertAll(d => $"{d.PackId}: {d.ActionHint}"));
            }));
            var reconcile = Do("Reconcile Drift", "Raises the version of each staged file that the running world has passed.", i => TriggerReconcileStagedDrift());
            reconcile.AsksFirst = true;
            reconcile.Changes = i => ChangesOfDocs(TacSimIntegrityAuditModel.ReconcileStagedDriftVersions(RunProjectAudit(), Workspace.GetAllFiles()).Updates
                .ConvertAll(u => new TacSimPrReadinessModel.StudioWorkspaceDocUpdate { Id = u.Id, NextDoc = u.NextDoc }));
            tools.Add(reconcile);

            AddPullRequestTools(tools);
            AddBatchTools(tools);

            tools.Add(Tell("Dependency Graph", "Which staged pack requires which, and the order to publish them in.", i => ExportWorkspaceDagSummary()));
            tools.Add(Tell("Pack Impact", "What a pack requires, and what requires it.", i =>
            {
                var impact = InspectWorkspacePackImpact(i.Text(0));
                return $"Requires: {string.Join(", ", impact.TransitiveUpstream)}\nRequired by: {string.Join(", ", impact.TransitiveDownstream)}";
            }, Hint("Pack", staged)));
            tools.Add(Tell("Publish Order", "The staged packs in groups that can be published together.", i => ExportWorkspaceReleaseChecklist()));
            tools.Add(Tell("Reach of the Changes", "How far a change of each staged pack goes.", i => ExportWorkspaceBlastRadiusMarkdown()));
            tools.Add(Tell("Advice on All Files", "This client's advice on every staged file. Only the server's Check says what it takes.", i => AnalyzeWorkspaceQualityRollup().MarkdownSummary));
            tools.Add(Tell("Advice since the Baseline", "What the edits did to the advice on each file.", i => AnalyzeWorkspaceQualityDelta().MarkdownTable));
            tools.Add(Tell("Advice by Kind of File", "The same advice, for each kind of file.", i => ExportWorkspaceExecutiveDossierMarkdown()));
            tools.Add(Tell("Advice by Kind, Changes", "What the edits did to it.", i => ExportWorkspaceExecutiveDeltaMarkdown()));

            tools.Add(Tell("Project Audit", "What the server's audit and this client find in the catalog and the workspace.", i =>
            {
                var found = FilterProjectAuditFindings(i.Text(0), i.Text(1), i.Text(2));
                return Lines($"{found.Count} finding(s)", found.ConvertAll(f => $"[{f.Severity}] {f.PackId} {f.EntryId}: {f.Message}"));
            }, Pick("Weight", "all", "error", "warning"), Pick("Area", "all", "stations", "cast", "units", "economy", "corridor", "workspace"), MayBox("With the words")));
            tools.Add(Tell("Project Audit Report", "The whole audit as a text to copy.", i => ExportProjectAuditMarkdown()));
            tools.Add(Do("Open Pack", "Opens a pack on the tab of its kind.", i => { CloseTools(); OpenPackInEditor(i.Text(0)); }, Hint("Pack", () =>
            {
                var ids = staged();
                foreach (var pack in Catalog.Packs)
                    if (!ids.Contains(pack.Id)) ids.Add(pack.Id);
                return ids;
            })));
            tools.Add(Tell("Packs to Look at First", "The packs with the most findings.", i => ExportReleaseTriageMarkdown()));
            tools.Add(Tell("State of the Work", "The catalog and the workspace on one page.", i => RunLiveCommandCenter().MarkdownReport));
            tools.Add(Tell("Work List", "What to do next, and why.", i => BuildAuthoringBacklogPlan().MarkdownPlan));
            tools.Add(Tell("Coverage by Kind", "How much content of each kind there is.", i => AuditCatalogDomainCoverage().MarkdownMatrix));
        }

        private static Dictionary<string, string> ChoiceOf(StudioToolInput input)
        {
            var choices = new Dictionary<string, string>(StringComparer.Ordinal);
            if (input.TextOrNull(0) != null && input.TextOrNull(1) != null) choices[input.Text(0)] = input.Text(1);
            return choices;
        }

        // ---- The pull request ----

        /// <summary>Asks the content pull request service how it stands. A test puts its own in here.</summary>
        public Func<string, string, Task<ContentRepoStatus>> FetchRepoStatus = TacSimContentPrCoordinator.FetchRepoStatusAsync;

        private async void ShowRepoStatus()
        {
            string text;
            try
            {
                var st = await FetchRepoStatus(PrBaseUrl, _workspacePrToken.Trim());
                text = $"Service: {(st.Enabled ? "on" : "off")}\nBase: {st.BaseBranch} @ {st.HeadSha}\nMay push: {(st.PushEnabled ? "yes" : "no")}\nCan open pull requests: {(st.GhAvailable ? "yes" : "no")}\n"
                    + $"May change: {string.Join(", ", st.Allowlist)}\nOpen branches of the studio: {(st.OpenStudioBranches.Count > 0 ? string.Join(", ", st.OpenStudioBranches) : "none")}";
            }
            catch (Exception ex)
            {
                text = "The service did not answer: " + ex.Message;
            }
            ShowToolResult(text);
        }

        private void AddPullRequestTools(List<StudioTool> tools)
        {
            tools.Add(Tell("Repository Status", "Whether the pull request service is on, with the token of the form.", i =>
            {
                ShowToolResult($"Asking {PrBaseUrl}...");
                ShowRepoStatus();
                return _toolResult;
            }));
            var fix = Do("Mend Simple Blocks", "Keeps the live text of changed packs, drops unchanged files and raises old pins.", i => AutoRemediateWorkspacePrIssues(out _, out _, out _));
            fix.AsksFirst = true;
            fix.Changes = i =>
            {
                var impact = AnalyzeWorkspacePrImpact();
                return ChangesOfPlan(
                    UpdatesOnCopy(copy => TacSimPackDependencyDagModel.SyncStagedRequiresVersions(copy, Catalog?.Packs, out _)),
                    impact.Readiness.UnchangedFileIds,
                    impact.LatchedMissingSnapshotIds);
            };
            tools.Add(fix);
            tools.Add(Tell("Versions to Raise", "Changed packs whose version, pins or live copy do not follow yet.", i =>
            {
                var prep = AnalyzeWorkspaceReleasePrep();
                return $"Advice score {prep.PrepScore}%\nVersion to raise: {string.Join(", ", prep.LatchedNeedsBumpIds)}\nLive text to keep: {string.Join(", ", prep.LatchedNeedsSnapshotIds)}\n"
                    + $"Pins to raise in: {string.Join(", ", prep.ProjectedDriftedPackIds)}\nUnchanged: {string.Join(", ", prep.UnchangedPrunableIds)}\nEntries removed in: {string.Join(", ", prep.BreakingRemovalFileIds)}";
            }));
            var prepare = Do("Prepare Pull Request", "Raises the version of each changed pack and the pins that name it, and drops unchanged files.", i => TriggerPrepareWorkspaceForPr());
            prepare.AsksFirst = true;
            prepare.Changes = i =>
            {
                var plan = TacSimPrReadinessModel.PrepareWorkspaceForPr(Workspace.GetAllFiles(), Catalog?.Packs);
                return ChangesOfPlan(plan.UpdatedDocs, plan.PrunedIds, plan.SnapshotsEnabledIds);
            };
            tools.Add(prepare);
            var pipeline = Tell("Heal and Prepare", "Heal All, Sync References and Prepare Pull Request in one step. The result is a text for the pull request.", i => TriggerRunWorkspaceReleasePipeline().ComposedPrBody);
            pipeline.AsksFirst = true;
            pipeline.Changes = i =>
            {
                var plan = TacSimWorkspaceQualityRollupModel.RunWorkspaceReleasePipeline(Workspace.GetAllFiles(), Catalog, Catalog?.Packs, CollectCodeBoundNpcIds(), LastPreflightResult);
                return ChangesOfPlan(plan.UpdatedDocs, plan.PrunedIds, plan.SnapshotsEnabledIds);
            };
            tools.Add(pipeline);

            tools.Add(Tell("Payload Check", "The files that a pull request would send: paths, sizes and digests.", i =>
            {
                var report = RunPrPayloadVerification();
                return Lines(report.Summary, report.Findings.ConvertAll(f => $"[{f.Severity}] {f.Path}: {f.Message}"));
            }));
            tools.Add(Tell("Change Summary", "What changed in words, for the text of a pull request.", i => BuildWorkspacePrMarkdownSummary()));
            tools.Add(Tell("Notes for the Reader", "The whole text of a pull request: changes, risks, advice and how to check them.", i => ComposeWorkspacePrReleaseNotes()));
            tools.Add(Tell("Reviewer Checklist", "Changes that can break what players have, and what to look at.", i => ExportWorkspaceMigrationMarkdown()));
            tools.Add(Tell("Commands to Verify", "The tests that cover the changed files.", i => ComposeWorkspaceVerificationCommands()));
            tools.Add(Tell("Lines for New Packs", "What a new pack needs in the repository.", i => Lines("Rust registration", GetNewPackRegistrationSnippets().ConvertAll(s => $"{s.repoPath}\n{s.snippet}"))));

            tools.Add(Tell("Split into Pull Requests", "How the files could go in several smaller pull requests.", i =>
                PlanWorkspacePrWaves(i.Int(0), i.Int(1) * 1024, "main", i.Yes(2)).MarkdownPlan,
                Box("Files in each", "6"), Box("Kilobytes in each", "512"), Pick("Apart by kind", "yes", "no")));
            tools.Add(Tell("Scripts for the Split", "The commands that make those branches in a checkout.", i =>
            {
                var stack = BuildWorkspacePrWaveStackExport(i.Int(1), i.Int(2) * 1024, "main", i.Yes(3), i.Text(4), i.Yes(5));
                return i.Text(0) == "bash" ? stack.BashScript : i.Text(0) == "powershell" ? stack.PowershellScript : stack.ManifestJson;
            }, Pick("As", "bash", "powershell", "json"), Box("Files in each", "6"), Box("Kilobytes in each", "512"), Pick("Apart by kind", "yes", "no"), Box("Remote", "origin"), Pick("As drafts", "no", "yes")));

            tools.Add(Tell("Dossier", "All that is known of the staged files, as release notes or as data.", i =>
                i.Text(0) == "notes" ? ExportReleaseDossierMarkdown() : ExportReleaseDossierJson(), Pick("As", "notes", "json")));
            tools.Add(Tell("Pin Dossier", "Keeps the dossier of now, to compare a later one with it.", i => $"Kept the dossier of {PinCurrentDossierAsBaseline().StagedFilesCount} file(s)."));
            tools.Add(Tell("Compare with Saved", "What changed since a dossier that you copied as json. Copy that text again first.", i =>
                CompareReleaseDossierManifestJson(GUIUtility.systemCopyBuffer)?.MarkdownChangelog ?? "The clipboard holds no dossier as json."));
            tools.Add(Tell("Compare with Pinned", "What changed since the dossier was pinned.", i => CompareWithPinnedDossier()?.MarkdownChangelog ?? "Pin a dossier first."));
        }

        // ---- Changes over many files ----

        private void AddBatchTools(List<StudioTool> tools)
        {
            StudioBatchMacroSpec spec(StudioToolInput i) => new StudioBatchMacroSpec
            {
                Kind = (StudioBatchMacroKind)Enum.Parse(typeof(StudioBatchMacroKind), i.Text(0)),
                DeltaPct = i.Number(1),
                FilterText = i.Text(2),
            };
            var batchFields = new[] { Pick("What", Enum.GetNames(typeof(StudioBatchMacroKind))), Box("By, percent", "10"), MayBox("Only ids with") };
            tools.Add(Tell("Try Batch Change", "What a change of one figure in every staged file would do, and what the advice says of it.", i =>
                $"{TacSimBatchRebalanceModel.FormatBatchPreviewSummary(PreviewBatchRebalanceMacro(spec(i)))}\n{EvaluateBatchMacroSafety(spec(i)).Summary}", batchFields));
            var batch = Do("Batch Change", "Changes one figure in every staged file. One Undo takes it back.", i => ApplyBatchRebalanceMacro(spec(i), out _), batchFields);
            batch.AsksFirst = true;
            batch.Changes = i => ChangesOfDocs(UpdatesOf(PreviewBatchRebalanceMacro(spec(i)).AffectedFiles));
            tools.Add(batch);

            var bundle = Do("Balance Bundle", "Several batch changes that belong together. One Undo takes them back.", i => ApplyBatchRebalanceBundle(i.Text(0), i.Text(1), out _),
                Pick("Bundle", Array.ConvertAll(TacSimBatchRebalanceModel.BundlePresets, b => b.Id)), MayBox("Only ids with"));
            bundle.AsksFirst = true;
            bundle.Changes = i => ChangesOfDocs(UpdatesOf(PreviewBatchRebalanceBundle(i.Text(0), i.Text(1)).AffectedFiles));
            tools.Add(bundle);

            StudioWorkspaceRefactorSpec words(StudioToolInput i) => new StudioWorkspaceRefactorSpec
            {
                FindText = i.Text(0), ReplaceText = i.Text(1), IncludeKeys = i.Yes(2), ExactStringOnly = i.Yes(3), MatchCase = i.Yes(4), FileFilter = i.Text(5),
            };
            var replace = Do("Find and Replace", "Replaces words in every staged file, also in ids. It stops when that would break a reference.", i => ApplyWorkspaceFindReplace(words(i)),
                Box("Find"), MayBox("Put in its place"), Pick("In ids too", "yes", "no"), Pick("Whole texts only", "no", "yes"), Pick("Mind capitals", "yes", "no"), MayBox("Only files with"));
            replace.AsksFirst = true;
            replace.Changes = i =>
            {
                var preview = PreviewWorkspaceFindReplace(words(i));
                if (preview.SafetyVerdict == "blocked")
                    throw new StudioToolProblem($"Blocked: {string.Join("; ", TacSimGlobalSearchModel.RefactorBlockedReasons(preview))}.");
                return ChangesOfDocs(preview.UpdatedDocs);
            };
            tools.Add(replace);
        }

        // ---- One pack ----

        private void AddPackTools(List<StudioTool> tools)
        {
            tools.Add(Tell("Check Clone", "What a copy of the open pack under another slug would share with packs that exist.", i =>
            {
                var report = PreviewActiveCloneVerification(i.Text(0), i.Text(1));
                return Lines(report.Summary, report.Findings.ConvertAll(f => $"[{f.Severity}] {f.Target}: {f.Message}"));
            }, Box("New slug"), MayBox("New name")));
            tools.Add(Do("Clone Pack", "Copies the open pack under another slug, with ids of its own.", i => CloneActiveDocumentWithFreshEntryIds(i.Text(0), i.Text(1)), Box("New slug"), MayBox("New name")));
            tools.Add(Tell("Clone Family", "Copies the open pack several times. Give slug:name, slug:name.", i => CloneVariantFamilyFromActiveDocument(i.Text(0))?.MarkdownSummary, Box("Slugs and names")));
        }

        // ---- The catalog ----

        private void AddCatalogTools(List<StudioTool> tools)
        {
            tools.Add(Tell("Search", "Finds rooms, people, goods, units and packs in the server's catalog. With a number it opens that hit.", i =>
            {
                var hits = SearchCatalog(i.Text(0), i.Text(1));
                int? open = i.IntOrNull(2);
                if (open.HasValue)
                {
                    if (open.Value < 1 || open.Value > hits.Count) throw new StudioToolProblem($"There are {hits.Count} hit(s).");
                    CloseTools();
                    JumpToSearchHit(hits[open.Value - 1]);
                    return null;
                }
                var counts = new List<string>();
                foreach (var kv in CountCatalogSearchHits(i.Text(0)))
                    if (kv.Value > 0) counts.Add($"{kv.Key} {kv.Value}");
                int n = 0;
                return Lines(string.Join(", ", counts), hits.ConvertAll(h => $"{++n}. {h.Kind} {h.Title} ({h.EntityId}) in {h.PackId}"));
            }, Box("Words"), Pick("Kind", "all", "station", "room", "item", "npc", "lore", "unit", "look", "model", "port", "good", "cluster", "pack"), MayBox("Open number")));
            tools.Add(Tell("Who Uses It", "Everything in the catalog that names an id. Look here before you rename or remove it.", i =>
            {
                var report = InspectEntityImpact(i.Text(0));
                var lines = report.References.ConvertAll(r => $"{r.SourceKind} {r.SourceLabel} in {r.SourcePackId}: {r.Relation}");
                lines.AddRange(report.CodeBoundWarnings);
                return Lines(report.Traced ? $"{report.References.Count} reference(s)" : report.UntracedReason, lines);
            }, new StudioToolField { Label = "Id", Start = () => SelectedEntryId ?? string.Empty }));
            tools.Add(Tell("Unused Content", "Empty rooms, models that no look uses and the like. With a number it opens that row.", i =>
            {
                var items = RunCatalogOrphanAudit().Items;
                int? open = i.IntOrNull(0);
                if (open.HasValue)
                {
                    if (open.Value < 1 || open.Value > items.Count) throw new StudioToolProblem($"There are {items.Count} row(s).");
                    CloseTools();
                    JumpToOrphanItem(items[open.Value - 1]);
                    return null;
                }
                int n = 0;
                return Lines($"{items.Count} row(s)", items.ConvertAll(o => $"{++n}. {o.Title} in {o.PackId}: {o.Detail}"));
            }, MayBox("Open number")));
            tools.Add(Tell("Where I Stand", "What the room around you has in the catalog.", i =>
            {
                var here = InspectLiveWorldContext();
                var lines = new List<string>();
                foreach (var target in new[] { here.RoomTarget, here.PortTarget })
                    if (target != null) lines.Add($"{target.EntityKind}: {target.Label} in {target.PackId}");
                foreach (var npc in here.NpcTargets) lines.Add($"npc: {npc.Label} in {npc.PackId}");
                foreach (var act in here.QuickCreateActions) lines.Add($"To add: {act.Label}. {act.Reason}");
                return Lines(here.Summary, lines);
            }));
            tools.Add(Do("Open This Port", "Opens the port that you are at.", i => { CloseTools(); OpenToCurrentPort(); }));
            tools.Add(Do("Open Unit", "Opens the file of a unit.", i => { CloseTools(); OpenToUnit(i.Text(0)); }, Hint("Unit", UnitIds)));
            tools.Add(Do("Open Look of Unit", "Opens the look that draws a unit.", i => { CloseTools(); OpenToBoundUnitLook(i.Text(0)); }, Hint("Unit", UnitIds)));

            if (ActiveTab != ContentStudioTab.Corridor) return;
            var shop = new[]
            {
                Box("Station slug", "ceres_freeport"), Hint("Port", PortIds), Box("Room", "room.c10_slack_line"), Box("Slug", "belt_factor"), Box("Organization", "Belt Factor Syndicate"),
                Box("Clerk", "Tamsin Sato"), Box("Capital", "60000"), Box("Faction", "company"), Box("Goods as good:ask:stock", "structural_alloys:720:240"),
            };
            tools.Add(Tell("Figures of a New Shop", "What a shop would hold and owe, and the prices and capital that would suit it.", i =>
            {
                var spec = ShopOf(i);
                var tuned = AutoTuneStorefrontBundleSpec(spec);
                string text = Lines(AnalyzeStorefrontBundleSpec(spec).Summary, AnalyzeStorefrontBundleSpec(spec).Findings.ConvertAll(f => f.Message));
                return tuned.Changed
                    ? $"{text}\nBetter: capital {tuned.TunedSpec.CapitalMajor}, goods {string.Join(", ", tuned.TunedSpec.Goods.ConvertAll(g => $"{g.Good}:{g.AskPriceMajor}:{g.StockQty}"))}"
                    : text;
            }, shop));
            tools.Add(Do("New Shop with Clerk", "Adds a shop, its clerk and its goods to a station, its cast and the trade lane. A slug that is taken is refused.", i =>
            {
                var s = ShopOf(i);
                CreateStorefrontBundleFromWizard(s.StationSlug, s.PortId, s.RoomId, s.VendorSlug, s.OrgName, s.ClerkName, s.CapitalMajor, s.Faction, s.Goods);
            }, shop));
        }

        private static StudioStorefrontBundleSpec ShopOf(StudioToolInput i)
        {
            var spec = new StudioStorefrontBundleSpec
            {
                StationSlug = i.Text(0), PortId = i.Text(1), RoomId = i.Text(2), VendorSlug = i.Text(3), OrgName = i.Text(4), ClerkName = i.Text(5), CapitalMajor = i.Int(6), Faction = i.Text(7),
            };
            foreach (string line in i.Text(8).Split(','))
            {
                string[] p = line.Trim().Split(':');
                if (p.Length != 3 ||
                    !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out int ask) ||
                    !int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out int stock))
                    throw new StudioToolProblem("Give the goods as good:ask:stock, with commas between them.");
                spec.Goods.Add(new StorefrontGoodSpec { Good = p[0].Trim(), AskPriceMajor = ask, StockQty = stock });
            }
            return spec;
        }
    }
}
