// Pure DOM-free C# Content Integrity Auditor & Live-World vs. Source Drift Engine
// (Content Studio PR 9 — Web + Unity + Rust parity).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioAuditFinding
    {
        public string Severity = "warning";
        public string Category = string.Empty;
        public string PackId = string.Empty;
        public string EntryId = string.Empty;
        public string Message = string.Empty;
        public string Suggestion = string.Empty;
    }

    public sealed class StudioAuditDrift
    {
        public string PackId = string.Empty;
        public string RepoPath = string.Empty;
        public string Status = string.Empty;
        public int ShippedVersion = 1;
        public int? LiveVersion;
        public string Detail = string.Empty;
    }

    public sealed class StudioAuditSummary
    {
        public int CheckedPacks;
        public int ErrorCount;
        public int WarningCount;
        public int DriftCount;
        public readonly List<StudioAuditFinding> Findings = new List<StudioAuditFinding>();
        public readonly List<StudioAuditDrift> Drift = new List<StudioAuditDrift>();

        public static StudioAuditSummary Parse(JsonNode raw)
        {
            var s = new StudioAuditSummary();
            if (raw == null || !raw.IsObject) return s;
            s.CheckedPacks = raw.Int("checked_packs", 0);
            s.ErrorCount = raw.Int("error_count", 0);
            s.WarningCount = raw.Int("warning_count", 0);
            s.DriftCount = raw.Int("drift_count", 0);

            var fArr = raw["findings"].AsArray();
            if (fArr != null)
            {
                for (int i = 0; i < fArr.Count; i++)
                {
                    var f = fArr[i];
                    if (!f.IsObject) continue;
                    s.Findings.Add(new StudioAuditFinding
                    {
                        Severity = f.Str("severity", "warning"),
                        Category = f.Str("category", string.Empty),
                        PackId = f.Str("pack_id", string.Empty),
                        EntryId = f.Str("entry_id", string.Empty),
                        Message = f.Str("message", string.Empty),
                        Suggestion = f.Str("suggestion", string.Empty),
                    });
                }
            }

            var dArr = raw["drift"].AsArray();
            if (dArr != null)
            {
                for (int i = 0; i < dArr.Count; i++)
                {
                    var d = dArr[i];
                    if (!d.IsObject) continue;
                    s.Drift.Add(new StudioAuditDrift
                    {
                        PackId = d.Str("pack_id", string.Empty),
                        RepoPath = d.Str("repo_path", string.Empty),
                        Status = d.Str("status", string.Empty),
                        ShippedVersion = d.Int("shipped_version", 1),
                        LiveVersion = d.ContainsKey("live_version") && !d["live_version"].IsNull
                            ? (int?)d.Int("live_version", 1)
                            : null,
                        Detail = d.Str("detail", string.Empty),
                    });
                }
            }
            return s;
        }
    }

    public sealed class EvaluatedAuditReport
    {
        public bool CatalogLoaded;
        public int CheckedPacks;
        public int ErrorCount;
        public int WarningCount;
        public int DriftCount;
        public int UncheckedStagedCount;
        public int ReadinessScore = 100;
        public bool ReleaseReady = true;
        public readonly List<StudioAuditFinding> Findings = new List<StudioAuditFinding>();
        public readonly List<StudioAuditDrift> Drift = new List<StudioAuditDrift>();

        public string FormatCompactSummary()
        {
            var sb = new StringBuilder();
            string status = !CatalogLoaded ? "Not Loaded" : (ReleaseReady ? "Ready" : "Action Needed");
            sb.Append($"Audit: Readiness {ReadinessScore}% ({status})");
            sb.Append($" | {CheckedPacks} packs | {ErrorCount} err | {WarningCount} warn | {DriftCount} live drift");
            int shown = Math.Min(3, Findings.Count);
            for (int i = 0; i < shown; i++)
                sb.Append($"\n  [{Findings[i].Severity}] {Findings[i].PackId}: {Findings[i].Message}");
            if (Drift.Count > 0)
                sb.Append($"\n  [drift] {Drift[0].RepoPath} ({Drift[0].Status}): {Drift[0].Detail}");
            return sb.ToString();
        }
    }

    public static class TacSimIntegrityAuditModel
    {
        public static EvaluatedAuditReport EvaluateProjectAudit(
            ContentStudioCatalog catalog,
            ContentWorkspaceChangeSet workspace)
        {
            var report = new EvaluatedAuditReport();
            int checkedPacks = catalog != null ? catalog.Packs.Count : 0;

            if (catalog != null && catalog.Audit != null)
            {
                checkedPacks = Math.Max(checkedPacks, catalog.Audit.CheckedPacks);
                report.Findings.AddRange(catalog.Audit.Findings);
                report.Drift.AddRange(catalog.Audit.Drift);
            }
            else if (catalog != null)
            {
                string lanePackId = "tacsim.lane.ceres_phobos";
                for (int i = 0; i < catalog.Packs.Count; i++)
                {
                    var pk = catalog.Packs[i];
                    string rp = pk.RepoPath ?? string.Empty;
                    string id = pk.Id ?? string.Empty;
                    if (rp.StartsWith("lane/", StringComparison.Ordinal) ||
                        rp.Contains("/lane/") ||
                        id.StartsWith("tacsim.lane.", StringComparison.Ordinal))
                    {
                        lanePackId = id;
                        break;
                    }
                }
                var stationRooms = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                for (int i = 0; i < catalog.Stations.Count; i++)
                {
                    var st = catalog.Stations[i];
                    var set = new HashSet<string>(StringComparer.Ordinal);
                    for (int r = 0; r < st.Rooms.Count; r++) set.Add(st.Rooms[r].Id);
                    stationRooms[st.PackId] = set;
                }

                for (int i = 0; i < catalog.Ports.Count; i++)
                {
                    var port = catalog.Ports[i];
                    if (string.IsNullOrEmpty(port.Area)) continue;
                    if (!stationRooms.TryGetValue(port.Area, out HashSet<string> rooms))
                    {
                        report.Findings.Add(new StudioAuditFinding
                        {
                            Severity = "error",
                            Category = "station",
                            PackId = lanePackId,
                            EntryId = port.Id,
                            Message = $"Port {port.Id} references unknown neighborhood {port.Area}.",
                        });
                        continue;
                    }
                    string prefix = port.Area + ".";
                    foreach (var kv in port.Rooms)
                    {
                        string rid = kv.Value.StartsWith(prefix, StringComparison.Ordinal)
                            ? kv.Value.Substring(prefix.Length)
                            : kv.Value;
                        if (!rooms.Contains(rid))
                        {
                            report.Findings.Add(new StudioAuditFinding
                            {
                                Severity = "error",
                                Category = "station",
                                PackId = lanePackId,
                                EntryId = port.Id,
                                Message = $"Port {port.Id} role {kv.Key} points to missing room {rid}.",
                            });
                        }
                    }
                }

                for (int i = 0; i < catalog.Npcs.Count; i++)
                {
                    var npc = catalog.Npcs[i];
                    if (string.IsNullOrEmpty(npc.RoomPack) || string.IsNullOrEmpty(npc.Room)) continue;
                    string roomNorm = npc.Room.StartsWith(npc.RoomPack + ".", StringComparison.Ordinal)
                        ? npc.Room.Substring(npc.RoomPack.Length + 1)
                        : npc.Room;
                    if (!stationRooms.TryGetValue(npc.RoomPack, out HashSet<string> rooms) ||
                        (!rooms.Contains(npc.Room) && !rooms.Contains(roomNorm)))
                    {
                        report.Findings.Add(new StudioAuditFinding
                        {
                            Severity = "error",
                            Category = "npc",
                            PackId = npc.PackId,
                            EntryId = npc.EntryId,
                            Message = $"NPC {npc.EntryId} assigned to missing room {npc.RoomPack}::{npc.Room}.",
                        });
                    }
                }

                for (int i = 0; i < catalog.Packs.Count; i++)
                {
                    var pk = catalog.Packs[i];
                    if (pk.Retired)
                    {
                        report.Drift.Add(new StudioAuditDrift
                        {
                            PackId = pk.Id,
                            RepoPath = pk.RepoPath,
                            Status = "retired",
                            ShippedVersion = pk.Version,
                            LiveVersion = pk.LatchedVersion,
                            Detail = "Pack is retired on the live world.",
                        });
                    }
                    else if (pk.LatchedVersion.HasValue && pk.LatchedVersion.Value != pk.Version)
                    {
                        report.Drift.Add(new StudioAuditDrift
                        {
                            PackId = pk.Id,
                            RepoPath = pk.RepoPath,
                            Status = "version_drift",
                            ShippedVersion = pk.Version,
                            LiveVersion = pk.LatchedVersion,
                            Detail = $"Live world latched v{pk.LatchedVersion.Value} differs from shipped v{pk.Version}.",
                        });
                    }
                }
            }

            if (workspace != null)
            {
                var files = workspace.GetAllFiles();
                for (int i = 0; i < files.Count; i++)
                {
                    var f = files[i];
                    if (f.Refusals.Count > 0)
                    {
                        report.Findings.Insert(0, new StudioAuditFinding
                        {
                            Severity = "error",
                            Category = "workspace",
                            PackId = f.Id,
                            EntryId = f.RepoPath,
                            Message = $"Staged draft {f.RepoPath} has {f.Refusals.Count} validation refusal(s).",
                        });
                    }
                    else if (!f.IsChecked)
                    {
                        report.UncheckedStagedCount++;
                        report.Findings.Insert(0, new StudioAuditFinding
                        {
                            Severity = "warning",
                            Category = "workspace",
                            PackId = f.Id,
                            EntryId = f.RepoPath,
                            Message = $"Staged draft {f.RepoPath} has not been Check & Signed yet.",
                        });
                    }
                }
            }

            int errors = 0;
            for (int i = 0; i < report.Findings.Count; i++)
                if (string.Equals(report.Findings[i].Severity, "error", StringComparison.OrdinalIgnoreCase)) errors++;

            bool catalogLoaded = checkedPacks > 0 ||
                (catalog != null &&
                 (catalog.Stations.Count > 0 ||
                  catalog.Npcs.Count > 0 ||
                  catalog.Units.Count > 0 ||
                  catalog.Ports.Count > 0 ||
                  catalog.Goods.Count > 0));
            report.CatalogLoaded = catalogLoaded;
            report.CheckedPacks = checkedPacks;
            report.ErrorCount = errors;
            report.WarningCount = report.Findings.Count - errors;
            report.DriftCount = report.Drift.Count;
            int penalty = report.ErrorCount * 20 + report.WarningCount * 5 + report.DriftCount * 3;
            report.ReadinessScore = catalogLoaded ? Math.Max(0, Math.Min(100, 100 - penalty)) : 0;
            report.ReleaseReady = catalogLoaded && report.ErrorCount == 0 && report.UncheckedStagedCount == 0;
            return report;
        }

        public static bool FindingMatchesPillar(string category, string pillar)
        {
            if (string.IsNullOrWhiteSpace(pillar) || string.Equals(pillar, "all", StringComparison.OrdinalIgnoreCase))
                return true;
            string c = (category ?? string.Empty).Trim().ToLowerInvariant();
            string p = pillar.Trim().ToLowerInvariant();
            if (p == "stations") return c == "station";
            if (p == "cast") return c == "npc" || c == "quest" || c == "cast";
            if (p == "units")
                return c == "unit" || c == "look" || c == "arena" || c == "encounter" || c == "doctrine" || c == "mind";
            if (p == "economy")
                return c == "industry" || c == "component" || c == "goods" || c == "economy";
            if (p == "corridor") return c == "corridor" || c == "port" || c == "relay";
            return c == "workspace";
        }

        public static List<StudioAuditFinding> FilterFindings(
            EvaluatedAuditReport report,
            string severity = "all",
            string pillar = "all",
            string query = "")
        {
            var results = new List<StudioAuditFinding>();
            if (report == null) return results;
            string sev = string.IsNullOrWhiteSpace(severity) ? "all" : severity.Trim().ToLowerInvariant();
            if (sev == "drift") return results;
            string q = (query ?? string.Empty).Trim().ToLowerInvariant();
            for (int i = 0; i < report.Findings.Count; i++)
            {
                var f = report.Findings[i];
                if (sev != "all" && !string.Equals(f.Severity, sev, StringComparison.OrdinalIgnoreCase)) continue;
                if (!FindingMatchesPillar(f.Category, pillar)) continue;
                if (!string.IsNullOrEmpty(q))
                {
                    bool hit =
                        (f.PackId ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (f.EntryId ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (f.Category ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (f.Message ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (f.Suggestion ?? string.Empty).ToLowerInvariant().Contains(q);
                    if (!hit) continue;
                }
                results.Add(f);
            }
            return results;
        }

        public static string FormatAuditMarkdownReport(
            EvaluatedAuditReport report,
            StudioExecutiveDashboardReport dashboard = null)
        {
            if (report == null) return string.Empty;
            var sb = new StringBuilder();
            string statusLabel = !report.CatalogLoaded
                ? "Not Loaded"
                : (report.ReleaseReady ? "Release Ready" : "Action Needed");
            sb.AppendLine("## Content Studio Integrity Audit");
            sb.AppendLine($"- **Readiness:** {report.ReadinessScore}% ({statusLabel})");
            sb.AppendLine($"- **Coverage:** {report.CheckedPacks} packs | {report.ErrorCount} error(s) | {report.WarningCount} warning(s) | {report.DriftCount} live drift");
            if (dashboard != null && dashboard.Pillars.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("### Health Pillars");
                sb.AppendLine("| Pillar | Score | Status | Summary |");
                sb.AppendLine("|---|---:|---|---|");
                for (int i = 0; i < dashboard.Pillars.Count; i++)
                {
                    var p = dashboard.Pillars[i];
                    sb.AppendLine($"| {p.Label} | {p.Score}% | {p.Grade} | {p.HeadlineMetric} ({p.ErrorCount} err / {p.WarningCount} warn) |");
                }
            }
            if (report.Findings.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine($"### Findings ({report.Findings.Count})");
                int cap = Math.Min(50, report.Findings.Count);
                for (int i = 0; i < cap; i++)
                {
                    var f = report.Findings[i];
                    string sug = !string.IsNullOrEmpty(f.Suggestion) ? $" — _{f.Suggestion}_" : string.Empty;
                    sb.AppendLine($"- **[{(f.Severity ?? "warning").ToUpperInvariant()}]** `{f.PackId}` ({f.Category}): {f.Message}{sug}");
                }
            }
            if (report.Drift.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine($"### Live-World Drift ({report.Drift.Count})");
                int cap = Math.Min(50, report.Drift.Count);
                for (int i = 0; i < cap; i++)
                {
                    var d = report.Drift[i];
                    string path = !string.IsNullOrEmpty(d.RepoPath) ? d.RepoPath : d.PackId;
                    sb.AppendLine($"- **{d.Status}** `{path}`: {d.Detail}");
                }
            }
            if (!report.CatalogLoaded)
            {
                sb.AppendLine();
                sb.AppendLine("_Catalog not loaded yet — connect to server and refresh to audit content packs._");
            }
            else if (report.Findings.Count == 0 && report.Drift.Count == 0)
            {
                sb.AppendLine();
                sb.AppendLine("_All audited cross-pack references, station rooms, units, industry recipes, and source digests are clean._");
            }
            return sb.ToString();
        }

        public sealed class StudioLiveDriftSyncItem
        {
            public string PackId = string.Empty;
            public string RepoPath = string.Empty;
            public string DriftKind = "source_ahead_of_live";
            public string Severity = "info";
            public bool AutoFixable;
            public int ShippedVersion;
            public int? LiveVersion;
            public int? StagedVersion;
            public int? RecommendedVersion;
            public string ActionHint = string.Empty;
        }

        public sealed class StudioLiveWorldDriftSyncPlan
        {
            public int TotalDriftCount;
            public int BlockerCount;
            public int WarningCount;
            public int AutoFixableCount;
            public int RetiredConflictCount;
            public int RetiredArchiveCount;
            public int StagedCollisionCount;
            public int LiveAheadCount;
            public int SourceAheadCount;
            public int SyncedStagedCount;
            public int SyncScore = 100;
            public string Grade = "A";
            public bool ReadyForPr = true;
            public readonly List<StudioLiveDriftSyncItem> Items = new List<StudioLiveDriftSyncItem>();
            public string Summary = string.Empty;
        }

        public sealed class StudioDriftVersionUpdate
        {
            public string Id = string.Empty;
            public string RepoPath = string.Empty;
            public JsonNode NextDoc;
            public int NextVersion;
            public bool PreserveHistorical = true;
        }

        public sealed class StudioLiveWorldDriftReconcileResult
        {
            public readonly List<StudioDriftVersionUpdate> Updates = new List<StudioDriftVersionUpdate>();
            public int ReconciledCount;
            public readonly List<string> SkippedRetiredIds = new List<string>();
            public readonly List<string> Actions = new List<string>();
            public StudioLiveWorldDriftSyncPlan BeforePlan;
            public StudioLiveWorldDriftSyncPlan AfterPlan;
        }

        private static int ReadManifestVersion(JsonNode doc)
        {
            if (doc == null || !doc.IsObject || !doc["manifest"].IsObject) return 0;
            double v = doc["manifest"].Double("version", 0.0);
            if (double.IsNaN(v) || double.IsInfinity(v) || v <= 0.0) return 0;
            return (int)Math.Round(v, MidpointRounding.AwayFromZero);
        }

        private static string DriftGradeFromScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        public static StudioLiveWorldDriftSyncPlan PlanLiveWorldDriftSync(
            EvaluatedAuditReport report,
            IReadOnlyList<StagedContentFile> stagedFiles = null)
        {
            var plan = new StudioLiveWorldDriftSyncPlan();
            if (report == null)
            {
                plan.Summary = "Drift Sync Grade A (100%): 0 drifted (0 blockers, 0 warnings, 0 auto-fixable)";
                return plan;
            }

            var stagedById = new Dictionary<string, StagedContentFile>(StringComparer.Ordinal);
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                    if (stagedFiles[i] != null && !string.IsNullOrEmpty(stagedFiles[i].Id))
                        stagedById[stagedFiles[i].Id] = stagedFiles[i];
            }

            for (int i = 0; i < report.Drift.Count; i++)
            {
                var d = report.Drift[i];
                bool hasStaged = stagedById.TryGetValue(d.PackId, out var staged);
                int? stagedVersion = hasStaged ? (int?)ReadManifestVersion(staged.CurrentDoc) : null;
                bool isRetired = string.Equals(d.Status, "retired", StringComparison.Ordinal);

                string driftKind;
                string severity;
                bool autoFixable = false;
                int? recommendedVersion = null;
                string actionHint;

                if (isRetired)
                {
                    if (hasStaged)
                    {
                        driftKind = "retired_conflict";
                        severity = "blocker";
                        plan.RetiredConflictCount++;
                        actionHint = $"Pack '{d.PackId}' is retired on live world; clone to a new pack ID before opening a PR.";
                    }
                    else
                    {
                        driftKind = "retired_archive";
                        severity = "info";
                        plan.RetiredArchiveCount++;
                        actionHint = $"Retired live pack '{d.PackId}' is archived and untouched in Workspace.";
                    }
                }
                else if (string.Equals(d.Status, "table_override", StringComparison.Ordinal))
                {
                    // A table has no manifest and so no version, which leaves nothing to collide or to bump.
                    driftKind = "live_table_differs";
                    severity = "info";
                    actionHint = hasStaged
                        ? $"The live table '{d.PackId}' differs from source; the staged copy brings the source up to date."
                        : $"The live table '{d.PackId}' differs from source; stage it to bring the source up to date.";
                }
                else
                {
                    int liveV = d.LiveVersion ?? 0;
                    int ceiling = Math.Max(d.ShippedVersion, liveV);
                    recommendedVersion = ceiling + 1;

                    if (hasStaged)
                    {
                        if (liveV > d.ShippedVersion && stagedVersion == liveV)
                        {
                            // A publish raised it to this version. Check raises it again if the text changes.
                            driftKind = "synced_staged";
                            severity = "info";
                            plan.SyncedStagedCount++;
                            actionHint = $"Staged '{d.PackId}' is at v{liveV}, the version that the running world is trying out.";
                        }
                        else if ((stagedVersion ?? 0) <= ceiling)
                        {
                            driftKind = "staged_version_collision";
                            severity = "blocker";
                            autoFixable = true;
                            plan.StagedCollisionCount++;
                            actionHint = $"Bump staged manifest.version of '{d.PackId}' to v{recommendedVersion.Value} and preserve historical snapshot.";
                        }
                        else
                        {
                            driftKind = "synced_staged";
                            severity = "info";
                            plan.SyncedStagedCount++;
                            actionHint = $"Staged '{d.PackId}' is already bumped to v{stagedVersion.Value} (> live v{liveV}).";
                        }
                    }
                    else if (liveV > d.ShippedVersion)
                    {
                        driftKind = "live_ahead_of_source";
                        severity = "warning";
                        plan.LiveAheadCount++;
                        actionHint = $"Live world v{liveV} is ahead of source v{d.ShippedVersion}; bump to v{recommendedVersion.Value} before editing.";
                    }
                    else
                    {
                        driftKind = "source_ahead_of_live";
                        severity = "info";
                        plan.SourceAheadCount++;
                        actionHint = $"Source v{d.ShippedVersion} is ahead of live v{liveV}; ready for reload or latch update.";
                    }
                }

                if (severity == "blocker") plan.BlockerCount++;
                else if (severity == "warning") plan.WarningCount++;
                if (autoFixable) plan.AutoFixableCount++;

                plan.Items.Add(new StudioLiveDriftSyncItem
                {
                    PackId = d.PackId,
                    RepoPath = !string.IsNullOrEmpty(d.RepoPath) ? d.RepoPath : (hasStaged ? staged.RepoPath : string.Empty),
                    DriftKind = driftKind,
                    Severity = severity,
                    AutoFixable = autoFixable,
                    ShippedVersion = d.ShippedVersion,
                    LiveVersion = d.LiveVersion,
                    StagedVersion = stagedVersion,
                    RecommendedVersion = recommendedVersion,
                    ActionHint = actionHint,
                });
            }

            int SevRank(string s) => s == "blocker" ? 0 : (s == "warning" ? 1 : 2);
            plan.Items.Sort((a, b) =>
            {
                int sr = SevRank(a.Severity).CompareTo(SevRank(b.Severity));
                if (sr != 0) return sr;
                int pc = string.CompareOrdinal(a.PackId, b.PackId);
                if (pc != 0) return pc;
                return string.CompareOrdinal(a.DriftKind, b.DriftKind);
            });

            plan.TotalDriftCount = plan.Items.Count;
            int penalty = Math.Min(100, plan.BlockerCount * 28 + plan.WarningCount * 10 + plan.RetiredArchiveCount * 2);
            plan.SyncScore = Math.Max(0, 100 - penalty);
            plan.Grade = DriftGradeFromScore(plan.SyncScore);
            plan.ReadyForPr = plan.BlockerCount == 0;
            plan.Summary = $"Drift Sync Grade {plan.Grade} ({plan.SyncScore}%): {plan.TotalDriftCount} drifted ({plan.BlockerCount} blockers, {plan.WarningCount} warnings, {plan.AutoFixableCount} auto-fixable)";
            return plan;
        }

        public static StudioLiveWorldDriftReconcileResult ReconcileStagedDriftVersions(
            EvaluatedAuditReport report,
            IReadOnlyList<StagedContentFile> stagedFiles)
        {
            var beforePlan = PlanLiveWorldDriftSync(report, stagedFiles);
            var res = new StudioLiveWorldDriftReconcileResult { BeforePlan = beforePlan };
            var stagedById = new Dictionary<string, StagedContentFile>(StringComparer.Ordinal);
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                    if (stagedFiles[i] != null && !string.IsNullOrEmpty(stagedFiles[i].Id))
                        stagedById[stagedFiles[i].Id] = stagedFiles[i];
            }

            var updatedById = new Dictionary<string, StudioDriftVersionUpdate>(StringComparer.Ordinal);
            for (int i = 0; i < beforePlan.Items.Count; i++)
            {
                var item = beforePlan.Items[i];
                if (item.DriftKind == "retired_conflict")
                {
                    if (!res.SkippedRetiredIds.Contains(item.PackId)) res.SkippedRetiredIds.Add(item.PackId);
                    continue;
                }
                if (item.DriftKind != "staged_version_collision" || !item.RecommendedVersion.HasValue) continue;
                if (!stagedById.TryGetValue(item.PackId, out var staged) || staged.CurrentDoc == null) continue;

                var cloned = staged.CurrentDoc.Clone();
                if (!cloned["manifest"].IsObject) continue;
                cloned["manifest"]["version"] = JsonNode.FromLong(item.RecommendedVersion.Value);

                var upd = new StudioDriftVersionUpdate
                {
                    Id = staged.Id,
                    RepoPath = staged.RepoPath,
                    NextDoc = cloned,
                    NextVersion = item.RecommendedVersion.Value,
                    PreserveHistorical = true,
                };
                res.Updates.Add(upd);
                updatedById[staged.Id] = upd;
                res.Actions.Add($"Bumped '{staged.Id}' manifest.version to v{item.RecommendedVersion.Value} (past live v{item.LiveVersion ?? 0}) with historical snapshot preservation.");
            }

            res.SkippedRetiredIds.Sort(StringComparer.Ordinal);
            res.ReconciledCount = res.Updates.Count;

            var virtualFiles = new List<StagedContentFile>();
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    var f = stagedFiles[i];
                    if (f != null && updatedById.TryGetValue(f.Id, out var u))
                    {
                        virtualFiles.Add(new StagedContentFile
                        {
                            Id = f.Id,
                            RepoPath = f.RepoPath,
                            CurrentDoc = u.NextDoc,
                            PreserveHistorical = u.PreserveHistorical,
                        });
                    }
                    else if (f != null)
                    {
                        virtualFiles.Add(f);
                    }
                }
            }
            res.AfterPlan = PlanLiveWorldDriftSync(report, virtualFiles);
            return res;
        }
    }
}
