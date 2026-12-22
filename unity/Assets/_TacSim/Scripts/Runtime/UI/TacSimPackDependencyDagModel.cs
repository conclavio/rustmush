// Pure C# Pack Dependency DAG, Transitive Blast-Radius Analyzer,
// Topological Publish-Order Sorter, and Cascade Requires Pin Synchronizer
// (parity with web pack-dependency-dag.ts, Content Studio PR 31).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public enum DependencyEdgeStatus
    {
        Ok = 0,
        VersionDrift = 1,
        Missing = 2,
        SelfCycle = 3,
    }

    public sealed class StudioPackDependencyEdge
    {
        public string FromPackId = string.Empty;
        public string ToPackId = string.Empty;
        public int RequiredVersion;
        public int? ActualVersion;
        public DependencyEdgeStatus Status = DependencyEdgeStatus.Ok;
    }

    public sealed class StudioPackDependencyNode
    {
        public string Id = string.Empty;
        public string RepoPath = string.Empty;
        public int? Version;
        public bool Staged;
        public int Layer;
        public bool InCycle;
        public readonly List<string> DirectDeps = new List<string>();
        public readonly List<string> DirectDependents = new List<string>();
        public readonly List<string> TransitiveBlastRadius = new List<string>();
    }

    public sealed class StudioPackDependencyDagReport
    {
        public readonly List<StudioPackDependencyNode> Nodes = new List<StudioPackDependencyNode>();
        public readonly List<StudioPackDependencyEdge> Edges = new List<StudioPackDependencyEdge>();
        public readonly List<string> PublishOrder = new List<string>();
        public readonly List<string> CyclePackIds = new List<string>();
        public int DriftCount;
        public int MissingCount;
        public int SelfCycleCount;
        public int DuplicateRequiresCount;
    }

    public sealed class StudioPackNodeImpact
    {
        public StudioPackDependencyNode Node;
        public readonly List<string> TransitiveUpstream = new List<string>();
        public readonly List<string> TransitiveDownstream = new List<string>();
        public readonly List<string> HighlightedNodeIds = new List<string>();
        public readonly List<StudioPackDependencyEdge> OutgoingEdges = new List<StudioPackDependencyEdge>();
        public readonly List<StudioPackDependencyEdge> IncomingEdges = new List<StudioPackDependencyEdge>();
    }

    public static class TacSimPackDependencyDagModel
    {
        private sealed class StagedMeta
        {
            public string FileId = string.Empty;
            public string PackId = string.Empty;
            public string RepoPath = string.Empty;
            public int? Version;
            public readonly List<(string id, int version)> Requires = new List<(string id, int version)>();
        }

        private static JsonNode ResolveEffectiveDoc(StagedContentFile file)
        {
            if (file == null) return null;
            if (file.SignedDoc != null && file.SignedDoc.IsObject) return file.SignedDoc;
            if (file.CurrentDoc != null && file.CurrentDoc.IsObject) return file.CurrentDoc;
            if (!string.IsNullOrEmpty(file.CurrentPrettyJson))
            {
                var parsed = JsonNode.Parse(file.CurrentPrettyJson);
                if (parsed != null && parsed.IsObject) return parsed;
            }
            return null;
        }

        private static StagedMeta ExtractMeta(StagedContentFile file)
        {
            var meta = new StagedMeta
            {
                FileId = file.Id,
                PackId = file.Id,
                RepoPath = file.RepoPath,
            };
            var root = ResolveEffectiveDoc(file);
            if (root == null || !root.IsObject) return meta;
            var manifest = root["manifest"];
            if (!manifest.IsObject) return meta;

            string mid = manifest.Str("id", string.Empty);
            if (!string.IsNullOrEmpty(mid)) meta.PackId = mid;
            var verNode = manifest["version"];
            if (verNode != null && (verNode.Kind == JsonKind.Int || verNode.Kind == JsonKind.Float))
                meta.Version = (int)Math.Round(verNode.AsDouble(1.0), MidpointRounding.AwayFromZero);

            var reqs = manifest["requires"].AsArray();
            if (reqs != null)
            {
                for (int i = 0; i < reqs.Count; i++)
                {
                    var r = reqs[i];
                    if (!r.IsObject) continue;
                    string rid = r.Str("id", string.Empty);
                    if (!string.IsNullOrEmpty(rid))
                        meta.Requires.Add((rid, Math.Max(0, r.Int("version", 1))));
                }
            }
            return meta;
        }

        // Whether a pin is out of date. The catalog lists what the server was built with, and the base
        // branch may have a newer version of a pack that is not staged, so a newer pin on it is left to
        // the author.
        internal static bool IsStalePin(int pinned, (int version, bool staged) held)
        {
            return held.staged ? pinned != held.version : pinned < held.version;
        }

        public static StudioPackDependencyDagReport BuildDag(
            IReadOnlyList<StagedContentFile> stagedFiles,
            IReadOnlyList<StudioPackSummary> catalogPacks = null)
        {
            var report = new StudioPackDependencyDagReport();
            var stagedById = new Dictionary<string, StagedMeta>(StringComparer.Ordinal);
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    var meta = ExtractMeta(stagedFiles[i]);
                    stagedById[meta.PackId] = meta;
                }
            }

            var catalogById = new Dictionary<string, StudioPackSummary>(StringComparer.Ordinal);
            if (catalogPacks != null)
            {
                for (int i = 0; i < catalogPacks.Count; i++)
                    catalogById[catalogPacks[i].Id] = catalogPacks[i];
            }

            var allNodeIds = new HashSet<string>(stagedById.Keys, StringComparer.Ordinal);
            var depsMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var dependentsMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            foreach (var kv in stagedById)
            {
                var s = kv.Value;
                var depIds = new List<string>();
                var seenReqIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < s.Requires.Count; i++)
                {
                    string reqId = s.Requires[i].id;
                    int reqVer = s.Requires[i].version;
                    if (!seenReqIds.Add(reqId))
                        report.DuplicateRequiresCount++;
                    else
                        depIds.Add(reqId);
                    allNodeIds.Add(reqId);

                    int? actual = null;
                    bool isStaged = stagedById.TryGetValue(reqId, out var st);
                    if (isStaged && st.Version.HasValue)
                        actual = st.Version.Value;
                    else if (catalogById.TryGetValue(reqId, out var cat))
                        actual = cat.Version;

                    var status = DependencyEdgeStatus.Ok;
                    if (string.Equals(reqId, s.PackId, StringComparison.Ordinal))
                    {
                        status = DependencyEdgeStatus.SelfCycle;
                        report.SelfCycleCount++;
                    }
                    else if (!actual.HasValue)
                    {
                        status = DependencyEdgeStatus.Missing;
                        report.MissingCount++;
                    }
                    else if (IsStalePin(reqVer, (actual.Value, isStaged)))
                    {
                        status = DependencyEdgeStatus.VersionDrift;
                        report.DriftCount++;
                    }

                    report.Edges.Add(new StudioPackDependencyEdge
                    {
                        FromPackId = s.PackId,
                        ToPackId = reqId,
                        RequiredVersion = reqVer,
                        ActualVersion = actual,
                        Status = status,
                    });

                    if (!string.Equals(reqId, s.PackId, StringComparison.Ordinal))
                    {
                        if (!dependentsMap.TryGetValue(reqId, out var revList))
                        {
                            revList = new List<string>();
                            dependentsMap[reqId] = revList;
                        }
                        if (!revList.Contains(s.PackId)) revList.Add(s.PackId);
                    }
                }
                depsMap[s.PackId] = depIds;
            }

            // Kahn's topological sort over staged packs (upstreams before dependents)
            var stagedIds = new List<string>(stagedById.Keys);
            stagedIds.Sort(StringComparer.Ordinal);
            var inDegree = new Dictionary<string, int>(StringComparer.Ordinal);
            var stagedDependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (int i = 0; i < stagedIds.Count; i++)
            {
                inDegree[stagedIds[i]] = 0;
                stagedDependents[stagedIds[i]] = new List<string>();
            }
            for (int i = 0; i < stagedIds.Count; i++)
            {
                string sid = stagedIds[i];
                if (!depsMap.TryGetValue(sid, out var deps)) continue;
                for (int j = 0; j < deps.Count; j++)
                {
                    string dep = deps[j];
                    if (string.Equals(dep, sid, StringComparison.Ordinal))
                    {
                        inDegree[sid]++;
                    }
                    else if (stagedById.ContainsKey(dep))
                    {
                        inDegree[sid]++;
                        stagedDependents[dep].Add(sid);
                    }
                }
            }

            var ready = new List<string>();
            for (int i = 0; i < stagedIds.Count; i++)
                if (inDegree[stagedIds[i]] == 0) ready.Add(stagedIds[i]);

            while (ready.Count > 0)
            {
                ready.Sort(StringComparer.Ordinal);
                string cur = ready[0];
                ready.RemoveAt(0);
                report.PublishOrder.Add(cur);
                var nexts = stagedDependents[cur];
                for (int i = 0; i < nexts.Count; i++)
                {
                    string nxt = nexts[i];
                    inDegree[nxt]--;
                    if (inDegree[nxt] == 0) ready.Add(nxt);
                }
            }

            var publishedSet = new HashSet<string>(report.PublishOrder, StringComparer.Ordinal);
            var cycleSet = new HashSet<string>(StringComparer.Ordinal);
            bool CanReachSelf(string startId)
            {
                var visited = new HashSet<string>(StringComparer.Ordinal);
                var q = new Queue<string>();
                if (depsMap.TryGetValue(startId, out var direct))
                {
                    for (int k = 0; k < direct.Count; k++)
                    {
                        string d = direct[k];
                        if (string.Equals(d, startId, StringComparison.Ordinal)) return true;
                        if (stagedById.ContainsKey(d) && visited.Add(d)) q.Enqueue(d);
                    }
                }
                while (q.Count > 0)
                {
                    string cur = q.Dequeue();
                    if (!depsMap.TryGetValue(cur, out var nextDeps)) continue;
                    for (int k = 0; k < nextDeps.Count; k++)
                    {
                        string nxt = nextDeps[k];
                        if (string.Equals(nxt, startId, StringComparison.Ordinal)) return true;
                        if (stagedById.ContainsKey(nxt) && visited.Add(nxt)) q.Enqueue(nxt);
                    }
                }
                return false;
            }
            for (int i = 0; i < stagedIds.Count; i++)
            {
                if (!publishedSet.Contains(stagedIds[i]) && CanReachSelf(stagedIds[i]))
                {
                    report.CyclePackIds.Add(stagedIds[i]);
                    cycleSet.Add(stagedIds[i]);
                }
            }

            var layerOf = new Dictionary<string, int>(StringComparer.Ordinal);
            int ComputeLayer(string id, HashSet<string> visiting)
            {
                if (layerOf.TryGetValue(id, out int cached)) return cached;
                if (!visiting.Add(id)) return 1;
                int best = 0;
                if (depsMap.TryGetValue(id, out var dList))
                {
                    for (int k = 0; k < dList.Count; k++)
                    {
                        if (string.Equals(dList[k], id, StringComparison.Ordinal)) continue;
                        best = Math.Max(best, ComputeLayer(dList[k], visiting) + 1);
                    }
                }
                visiting.Remove(id);
                layerOf[id] = best;
                return best;
            }

            var sortedNodes = new List<string>(allNodeIds);
            sortedNodes.Sort(StringComparer.Ordinal);
            for (int i = 0; i < sortedNodes.Count; i++)
            {
                string nid = sortedNodes[i];
                int layer = ComputeLayer(nid, new HashSet<string>(StringComparer.Ordinal));
                stagedById.TryGetValue(nid, out var st);
                catalogById.TryGetValue(nid, out var cat);
                var node = new StudioPackDependencyNode
                {
                    Id = nid,
                    RepoPath = st != null ? st.RepoPath : (cat != null ? cat.RepoPath : nid),
                    Version = st != null ? st.Version : (cat != null ? (int?)cat.Version : null),
                    Staged = st != null,
                    Layer = layer,
                    InCycle = cycleSet.Contains(nid),
                };
                if (depsMap.TryGetValue(nid, out var dList)) node.DirectDeps.AddRange(dList);
                if (dependentsMap.TryGetValue(nid, out var rList)) node.DirectDependents.AddRange(rList);

                // BFS transitive blast radius
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var q = new Queue<string>(node.DirectDependents);
                while (q.Count > 0)
                {
                    string cur = q.Dequeue();
                    if (string.Equals(cur, nid, StringComparison.Ordinal) || !seen.Add(cur)) continue;
                    if (dependentsMap.TryGetValue(cur, out var more))
                    {
                        for (int m = 0; m < more.Count; m++)
                            if (!seen.Contains(more[m])) q.Enqueue(more[m]);
                    }
                }
                var blast = new List<string>(seen);
                blast.Sort(StringComparer.Ordinal);
                node.TransitiveBlastRadius.AddRange(blast);
                report.Nodes.Add(node);
            }

            report.Nodes.Sort((a, b) =>
            {
                int cmp = a.Layer.CompareTo(b.Layer);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Id, b.Id);
            });

            return report;
        }

        public static int SyncStagedRequiresVersions(
            ContentWorkspaceChangeSet workspace,
            IReadOnlyList<StudioPackSummary> catalogPacks,
            out int syncedPins)
        {
            syncedPins = 0;
            if (workspace == null) return 0;
            var all = workspace.GetAllFiles();
            var versionMap = new Dictionary<string, (int version, bool staged)>(StringComparer.Ordinal);
            if (catalogPacks != null)
            {
                for (int i = 0; i < catalogPacks.Count; i++)
                    versionMap[catalogPacks[i].Id] = (catalogPacks[i].Version, false);
            }
            for (int i = 0; i < all.Count; i++)
            {
                var meta = ExtractMeta(all[i]);
                if (meta.Version.HasValue) versionMap[meta.PackId] = (meta.Version.Value, true);
            }

            int filesTouched = 0;
            for (int i = 0; i < all.Count; i++)
            {
                var file = all[i];
                var effective = ResolveEffectiveDoc(file);
                if (effective == null || !effective.IsObject) continue;
                var root = effective.Clone();
                string packId = root["manifest"].IsObject ? root["manifest"].Str("id", file.Id) : file.Id;
                var reqs = root["manifest"]["requires"].AsArray();
                if (reqs == null) continue;

                bool touched = false;
                var cleanedReqs = JsonNode.NewArray();
                var seenIds = new HashSet<string>(StringComparer.Ordinal);
                for (int j = 0; j < reqs.Count; j++)
                {
                    var req = reqs[j];
                    if (!req.IsObject)
                    {
                        cleanedReqs.Add(req.Clone());
                        continue;
                    }
                    string rid = req.Str("id", string.Empty);
                    if (string.IsNullOrEmpty(rid))
                    {
                        cleanedReqs.Add(req.Clone());
                        continue;
                    }
                    if (string.Equals(rid, packId, StringComparison.Ordinal) || !seenIds.Add(rid))
                    {
                        touched = true;
                        syncedPins++;
                        continue;
                    }
                    if (versionMap.TryGetValue(rid, out var held) && IsStalePin(req.Int("version", 0), held))
                    {
                        req["version"] = JsonNode.FromLong(held.version);
                        touched = true;
                        syncedPins++;
                    }
                    cleanedReqs.Add(req);
                }

                if (touched)
                {
                    root["manifest"]["requires"] = cleanedReqs;
                    JsonNode baseline = !string.IsNullOrEmpty(file.BaselinePrettyJson)
                        ? JsonNode.Parse(file.BaselinePrettyJson)
                        : null;
                    workspace.StageEdit(file.Id, file.RepoPath, baseline, root);
                    filesTouched++;
                }
            }
            return filesTouched;
        }

        public static StudioPackNodeImpact InspectNodeImpact(StudioPackDependencyDagReport dag, string packId)
        {
            if (dag == null || string.IsNullOrWhiteSpace(packId)) return null;
            var byId = new Dictionary<string, StudioPackDependencyNode>(StringComparer.Ordinal);
            for (int i = 0; i < dag.Nodes.Count; i++)
                byId[dag.Nodes[i].Id] = dag.Nodes[i];

            if (!byId.TryGetValue(packId, out var node)) return null;

            var impact = new StudioPackNodeImpact { Node = node };
            var upstreamSeen = new HashSet<string>(StringComparer.Ordinal);
            var q = new Queue<string>(node.DirectDeps);
            while (q.Count > 0)
            {
                string cur = q.Dequeue();
                if (string.IsNullOrEmpty(cur) || string.Equals(cur, packId, StringComparison.Ordinal) || !upstreamSeen.Add(cur))
                    continue;
                if (byId.TryGetValue(cur, out var curNode))
                {
                    for (int i = 0; i < curNode.DirectDeps.Count; i++)
                    {
                        string dep = curNode.DirectDeps[i];
                        if (!upstreamSeen.Contains(dep) && !string.Equals(dep, packId, StringComparison.Ordinal))
                            q.Enqueue(dep);
                    }
                }
            }

            var upstreamSorted = new List<string>(upstreamSeen);
            upstreamSorted.Sort(StringComparer.Ordinal);
            impact.TransitiveUpstream.AddRange(upstreamSorted);
            impact.TransitiveDownstream.AddRange(node.TransitiveBlastRadius);

            var highlighted = new HashSet<string>(StringComparer.Ordinal) { packId };
            for (int i = 0; i < impact.TransitiveUpstream.Count; i++) highlighted.Add(impact.TransitiveUpstream[i]);
            for (int i = 0; i < impact.TransitiveDownstream.Count; i++) highlighted.Add(impact.TransitiveDownstream[i]);
            var highlightedSorted = new List<string>(highlighted);
            highlightedSorted.Sort(StringComparer.Ordinal);
            impact.HighlightedNodeIds.AddRange(highlightedSorted);

            for (int i = 0; i < dag.Edges.Count; i++)
            {
                var edge = dag.Edges[i];
                if (string.Equals(edge.FromPackId, packId, StringComparison.Ordinal))
                    impact.OutgoingEdges.Add(edge);
                if (string.Equals(edge.ToPackId, packId, StringComparison.Ordinal))
                    impact.IncomingEdges.Add(edge);
            }
            return impact;
        }

        public static string FormatDagSummary(StudioPackDependencyDagReport dag)
        {
            if (dag == null) return string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine($"### Pack Dependency Graph ({dag.Nodes.Count} packs, {dag.Edges.Count} requires)");
            sb.AppendLine($"- **Version drift**: {dag.DriftCount} | **Missing**: {dag.MissingCount} | **Cycles**: {dag.CyclePackIds.Count} | **Duplicate requires**: {dag.DuplicateRequiresCount}");
            if (dag.PublishOrder.Count > 0)
            {
                sb.Append("- **Safe publish order**: ");
                for (int i = 0; i < dag.PublishOrder.Count; i++)
                {
                    if (i > 0) sb.Append(" -> ");
                    sb.Append($"{i + 1}. `{dag.PublishOrder[i]}`");
                }
                sb.AppendLine();
            }
            if (dag.CyclePackIds.Count > 0)
            {
                sb.Append("- **Cycle packs**: ");
                for (int i = 0; i < dag.CyclePackIds.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append($"`{dag.CyclePackIds[i]}`");
                }
                sb.AppendLine();
            }
            bool wroteFlagged = false;
            for (int i = 0; i < dag.Edges.Count; i++)
            {
                var e = dag.Edges[i];
                if (e.Status == DependencyEdgeStatus.Ok) continue;
                if (!wroteFlagged)
                {
                    sb.AppendLine();
                    sb.AppendLine("#### Flagged Dependency Pins");
                    wroteFlagged = true;
                }
                string actual = e.ActualVersion.HasValue ? "v" + e.ActualVersion.Value : "missing";
                sb.AppendLine($"- `{e.FromPackId}` -> `{e.ToPackId}`: requires v{e.RequiredVersion}, actual {actual} ({e.Status})");
            }
            return sb.ToString();
        }

        public sealed class StudioPackReleaseWave
        {
            public int WaveIndex;
            public readonly List<string> PackIds = new List<string>();
        }

        public sealed class StudioPackDiamondConflict
        {
            public string TargetPackId = string.Empty;
            public readonly List<int> RequiredVersions = new List<int>();
            public int? ActualVersion;
            public readonly List<string> Requesters = new List<string>();
        }

        public sealed class StudioPackCycleBackEdge
        {
            public string FromPackId = string.Empty;
            public string ToPackId = string.Empty;
        }

        public sealed class StudioPackReleaseWavePlan
        {
            public StudioPackDependencyDagReport Dag = new StudioPackDependencyDagReport();
            public readonly List<StudioPackReleaseWave> Waves = new List<StudioPackReleaseWave>();
            public int WaveCount;
            public int MaxParallelism;
            public readonly List<string> CriticalPath = new List<string>();
            public readonly List<string> BlockedPackIds = new List<string>();
            public readonly List<StudioPackDiamondConflict> DiamondConflicts = new List<StudioPackDiamondConflict>();
            public readonly List<StudioPackCycleBackEdge> CycleBackEdges = new List<StudioPackCycleBackEdge>();
            public readonly List<string> UnsortedRequiresPackIds = new List<string>();
            public int ReleaseReadinessScore = 100;
            public string ReleaseReadinessGrade = "A";
            public bool NeedsHealing;
        }

        public sealed class StudioPackReleaseHealResult
        {
            public int FilesTouched;
            public bool Healed;
            public int SelfCyclesRemoved;
            public int CyclesBroken;
            public int DuplicatesRemoved;
            public int MissingPruned;
            public int PinsSynced;
            public int ReorderedPacks;
            public int ScoreBefore = 100;
            public int ScoreAfter = 100;
            public int WaveCountBefore;
            public int WaveCountAfter;
            public string Summary = string.Empty;
        }

        public static StudioPackReleaseWavePlan PlanReleaseWaves(
            IReadOnlyList<StagedContentFile> stagedFiles,
            IReadOnlyList<StudioPackSummary> catalogPacks = null)
        {
            var dag = BuildDag(stagedFiles, catalogPacks);
            var plan = new StudioPackReleaseWavePlan { Dag = dag };

            var stagedById = new Dictionary<string, StagedMeta>(StringComparer.Ordinal);
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    var meta = ExtractMeta(stagedFiles[i]);
                    stagedById[meta.PackId] = meta;
                }
            }
            var stagedIds = new List<string>(stagedById.Keys);
            stagedIds.Sort(StringComparer.Ordinal);
            var stagedSet = new HashSet<string>(stagedIds, StringComparer.Ordinal);

            // 1. Diamond dependency version conflicts across non-self edges
            var diamondVersions = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
            var diamondActual = new Dictionary<string, int?>(StringComparer.Ordinal);
            var diamondReqs = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < dag.Edges.Count; i++)
            {
                var e = dag.Edges[i];
                if (e.Status == DependencyEdgeStatus.SelfCycle) continue;
                if (!diamondVersions.TryGetValue(e.ToPackId, out var vSet))
                {
                    vSet = new HashSet<int>();
                    diamondVersions[e.ToPackId] = vSet;
                    diamondActual[e.ToPackId] = e.ActualVersion;
                    diamondReqs[e.ToPackId] = new HashSet<string>(StringComparer.Ordinal);
                }
                vSet.Add(e.RequiredVersion);
                diamondReqs[e.ToPackId].Add(e.FromPackId);
            }
            foreach (var kv in diamondVersions)
            {
                if (kv.Value.Count >= 2)
                {
                    var conflict = new StudioPackDiamondConflict
                    {
                        TargetPackId = kv.Key,
                        ActualVersion = diamondActual[kv.Key],
                    };
                    var vers = new List<int>(kv.Value);
                    vers.Sort();
                    conflict.RequiredVersions.AddRange(vers);
                    var reqList = new List<string>(diamondReqs[kv.Key]);
                    reqList.Sort(StringComparer.Ordinal);
                    conflict.Requesters.AddRange(reqList);
                    plan.DiamondConflicts.Add(conflict);
                }
            }
            plan.DiamondConflicts.Sort((a, b) => string.CompareOrdinal(a.TargetPackId, b.TargetPackId));

            // 2. Deterministic multi-pack cycle back-edges (staged-only non-self edges)
            var workDeps = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < stagedIds.Count; i++)
            {
                string sid = stagedIds[i];
                var depSet = new HashSet<string>(StringComparer.Ordinal);
                var meta = stagedById[sid];
                for (int r = 0; r < meta.Requires.Count; r++)
                {
                    string rid = meta.Requires[r].id;
                    if (!string.Equals(rid, sid, StringComparison.Ordinal) && stagedSet.Contains(rid))
                        depSet.Add(rid);
                }
                workDeps[sid] = depSet;
            }

            bool CanReachSelfWork(string startId)
            {
                var visited = new HashSet<string>(StringComparer.Ordinal);
                var q = new Queue<string>();
                foreach (string d in workDeps[startId])
                {
                    if (string.Equals(d, startId, StringComparison.Ordinal)) return true;
                    if (visited.Add(d)) q.Enqueue(d);
                }
                while (q.Count > 0)
                {
                    string cur = q.Dequeue();
                    foreach (string nxt in workDeps[cur])
                    {
                        if (string.Equals(nxt, startId, StringComparison.Ordinal)) return true;
                        if (visited.Add(nxt)) q.Enqueue(nxt);
                    }
                }
                return false;
            }

            int maxGuard = stagedIds.Count * stagedIds.Count + 1;
            for (int guard = 0; guard < maxGuard; guard++)
            {
                var inDeg = new Dictionary<string, int>(StringComparer.Ordinal);
                var rev = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                for (int i = 0; i < stagedIds.Count; i++)
                {
                    string sid = stagedIds[i];
                    inDeg[sid] = workDeps[sid].Count;
                    rev[sid] = new List<string>();
                }
                for (int i = 0; i < stagedIds.Count; i++)
                {
                    string sid = stagedIds[i];
                    foreach (string d in workDeps[sid]) rev[d].Add(sid);
                }
                var q = new Queue<string>();
                for (int i = 0; i < stagedIds.Count; i++)
                    if (inDeg[stagedIds[i]] == 0) q.Enqueue(stagedIds[i]);

                var resolved = new HashSet<string>(StringComparer.Ordinal);
                while (q.Count > 0)
                {
                    string cur = q.Dequeue();
                    resolved.Add(cur);
                    var nexts = rev[cur];
                    for (int n = 0; n < nexts.Count; n++)
                    {
                        string nxt = nexts[n];
                        inDeg[nxt]--;
                        if (inDeg[nxt] == 0) q.Enqueue(nxt);
                    }
                }
                if (resolved.Count == stagedIds.Count) break;

                var inCycle = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < stagedIds.Count; i++)
                {
                    string sid = stagedIds[i];
                    if (!resolved.Contains(sid) && CanReachSelfWork(sid)) inCycle.Add(sid);
                }
                if (inCycle.Count == 0) break;

                string bestFrom = string.Empty;
                string bestTo = string.Empty;
                foreach (string u in inCycle)
                {
                    foreach (string v in workDeps[u])
                    {
                        if (!inCycle.Contains(v)) continue;
                        if (string.IsNullOrEmpty(bestFrom) ||
                            string.CompareOrdinal(u, bestFrom) > 0 ||
                            (string.Equals(u, bestFrom, StringComparison.Ordinal) && string.CompareOrdinal(v, bestTo) < 0))
                        {
                            bestFrom = u;
                            bestTo = v;
                        }
                    }
                }
                if (string.IsNullOrEmpty(bestFrom) || string.IsNullOrEmpty(bestTo)) break;
                plan.CycleBackEdges.Add(new StudioPackCycleBackEdge { FromPackId = bestFrom, ToPackId = bestTo });
                workDeps[bestFrom].Remove(bestTo);
            }
            plan.CycleBackEdges.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.FromPackId, b.FromPackId);
                return c != 0 ? c : string.CompareOrdinal(a.ToPackId, b.ToPackId);
            });

            // 3. Wave-by-wave Kahn leveling over staged packs (respecting self-cycles)
            var waveInDeg = new Dictionary<string, int>(StringComparer.Ordinal);
            var waveDeps = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var waveRev = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (int i = 0; i < stagedIds.Count; i++)
            {
                string sid = stagedIds[i];
                waveInDeg[sid] = 0;
                waveDeps[sid] = new HashSet<string>(StringComparer.Ordinal);
                waveRev[sid] = new List<string>();
            }
            for (int i = 0; i < stagedIds.Count; i++)
            {
                string sid = stagedIds[i];
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var meta = stagedById[sid];
                for (int r = 0; r < meta.Requires.Count; r++)
                {
                    string rid = meta.Requires[r].id;
                    if (!seen.Add(rid)) continue;
                    if (string.Equals(rid, sid, StringComparison.Ordinal))
                    {
                        waveInDeg[sid]++;
                    }
                    else if (stagedSet.Contains(rid))
                    {
                        waveInDeg[sid]++;
                        waveDeps[sid].Add(rid);
                        waveRev[rid].Add(sid);
                    }
                }
            }

            var placed = new HashSet<string>(StringComparer.Ordinal);
            var frontier = new List<string>();
            for (int i = 0; i < stagedIds.Count; i++)
                if (waveInDeg[stagedIds[i]] == 0) frontier.Add(stagedIds[i]);

            while (frontier.Count > 0)
            {
                frontier.Sort(StringComparer.Ordinal);
                var wave = new StudioPackReleaseWave { WaveIndex = plan.Waves.Count };
                wave.PackIds.AddRange(frontier);
                plan.Waves.Add(wave);
                if (wave.PackIds.Count > plan.MaxParallelism) plan.MaxParallelism = wave.PackIds.Count;

                var nextFrontier = new List<string>();
                for (int i = 0; i < frontier.Count; i++)
                {
                    string cur = frontier[i];
                    placed.Add(cur);
                    var nexts = waveRev[cur];
                    for (int n = 0; n < nexts.Count; n++)
                    {
                        string nxt = nexts[n];
                        waveInDeg[nxt]--;
                        if (waveInDeg[nxt] == 0) nextFrontier.Add(nxt);
                    }
                }
                frontier = nextFrontier;
            }
            plan.WaveCount = plan.Waves.Count;
            for (int i = 0; i < stagedIds.Count; i++)
                if (!placed.Contains(stagedIds[i])) plan.BlockedPackIds.Add(stagedIds[i]);

            // 4. Critical path across placed waves
            var bestLen = new Dictionary<string, int>(StringComparer.Ordinal);
            var bestPrev = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int w = 0; w < plan.Waves.Count; w++)
            {
                var wPacks = plan.Waves[w].PackIds;
                for (int p = 0; p < wPacks.Count; p++)
                {
                    string pid = wPacks[p];
                    int maxPrevLen = 0;
                    string chosenPrev = null;
                    var depsSorted = new List<string>(waveDeps[pid]);
                    depsSorted.Sort(StringComparer.Ordinal);
                    for (int d = 0; d < depsSorted.Count; d++)
                    {
                        string depId = depsSorted[d];
                        if (!placed.Contains(depId)) continue;
                        int dLen = bestLen.TryGetValue(depId, out int l) ? l : 0;
                        if (dLen > maxPrevLen)
                        {
                            maxPrevLen = dLen;
                            chosenPrev = depId;
                        }
                    }
                    bestLen[pid] = maxPrevLen + 1;
                    bestPrev[pid] = chosenPrev;
                }
            }
            string bestEnd = null;
            int bestEndLen = 0;
            for (int i = 0; i < stagedIds.Count; i++)
            {
                string pid = stagedIds[i];
                if (!placed.Contains(pid)) continue;
                int l = bestLen.TryGetValue(pid, out int bl) ? bl : 0;
                if (l > bestEndLen)
                {
                    bestEndLen = l;
                    bestEnd = pid;
                }
            }
            string cursor = bestEnd;
            while (!string.IsNullOrEmpty(cursor))
            {
                plan.CriticalPath.Add(cursor);
                bestPrev.TryGetValue(cursor, out cursor);
            }
            plan.CriticalPath.Reverse();

            // 5. Canonical requires order check
            for (int i = 0; i < stagedIds.Count; i++)
            {
                string sid = stagedIds[i];
                var meta = stagedById[sid];
                if (meta.Requires.Count < 2) continue;
                for (int r = 1; r < meta.Requires.Count; r++)
                {
                    if (string.CompareOrdinal(meta.Requires[r - 1].id, meta.Requires[r].id) > 0)
                    {
                        plan.UnsortedRequiresPackIds.Add(sid);
                        break;
                    }
                }
            }

            // 6. Score & grade
            int penalty = 0;
            penalty += Math.Min(35, dag.CyclePackIds.Count * 15 + dag.SelfCycleCount * 15);
            penalty += Math.Min(25, dag.MissingCount * 15);
            penalty += Math.Min(20, dag.DriftCount * 6);
            penalty += Math.Min(15, plan.DiamondConflicts.Count * 10);
            penalty += Math.Min(5, dag.DuplicateRequiresCount * 5);

            plan.ReleaseReadinessScore = Math.Max(0, Math.Min(100, 100 - penalty));
            plan.ReleaseReadinessGrade = plan.ReleaseReadinessScore >= 90
                ? "A"
                : plan.ReleaseReadinessScore >= 75
                    ? "B"
                    : plan.ReleaseReadinessScore >= 60
                        ? "C"
                        : plan.ReleaseReadinessScore >= 40
                            ? "D"
                            : "F";
            plan.NeedsHealing =
                dag.DriftCount > 0 ||
                dag.SelfCycleCount > 0 ||
                dag.DuplicateRequiresCount > 0 ||
                plan.CycleBackEdges.Count > 0 ||
                plan.DiamondConflicts.Count > 0 ||
                dag.MissingCount > 0 ||
                plan.UnsortedRequiresPackIds.Count > 0;
            return plan;
        }

        public static int HealReleaseGraph(
            ContentWorkspaceChangeSet workspace,
            IReadOnlyList<StudioPackSummary> catalogPacks,
            out StudioPackReleaseHealResult result,
            bool pruneMissing = true)
        {
            result = new StudioPackReleaseHealResult();
            if (workspace == null) return 0;

            var all = workspace.GetAllFiles();
            var before = PlanReleaseWaves(all, catalogPacks);
            result.ScoreBefore = before.ReleaseReadinessScore;
            result.ScoreAfter = before.ReleaseReadinessScore;
            result.WaveCountBefore = before.WaveCount;
            result.WaveCountAfter = before.WaveCount;

            var backEdgeSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < before.CycleBackEdges.Count; i++)
                backEdgeSet.Add(before.CycleBackEdges[i].FromPackId + "->" + before.CycleBackEdges[i].ToPackId);

            var versionMap = new Dictionary<string, (int version, bool staged)>(StringComparer.Ordinal);
            if (catalogPacks != null)
            {
                for (int i = 0; i < catalogPacks.Count; i++)
                    versionMap[catalogPacks[i].Id] = (catalogPacks[i].Version, false);
            }
            for (int i = 0; i < all.Count; i++)
            {
                var meta = ExtractMeta(all[i]);
                if (meta.Version.HasValue) versionMap[meta.PackId] = (meta.Version.Value, true);
            }

            var ordered = new List<StagedContentFile>(all);
            ordered.Sort((a, b) => string.CompareOrdinal(ExtractMeta(a).PackId, ExtractMeta(b).PackId));

            for (int i = 0; i < ordered.Count; i++)
            {
                var file = ordered[i];
                var effective = ResolveEffectiveDoc(file);
                if (effective == null || !effective.IsObject) continue;
                var root = effective.Clone();
                if (!root["manifest"].IsObject) continue;
                string packId = root["manifest"].Str("id", file.Id);
                var reqs = root["manifest"]["requires"].AsArray();
                if (reqs == null) continue;

                bool touched = false;
                var keptObjs = new List<(string id, JsonNode node)>();
                var passthrough = new List<JsonNode>();
                var seenIds = new HashSet<string>(StringComparer.Ordinal);

                for (int j = 0; j < reqs.Count; j++)
                {
                    var req = reqs[j];
                    if (!req.IsObject)
                    {
                        passthrough.Add(req.Clone());
                        continue;
                    }
                    string rid = req.Str("id", string.Empty);
                    if (string.IsNullOrEmpty(rid))
                    {
                        passthrough.Add(req.Clone());
                        continue;
                    }
                    if (string.Equals(rid, packId, StringComparison.Ordinal))
                    {
                        touched = true;
                        result.SelfCyclesRemoved++;
                        continue;
                    }
                    if (seenIds.Contains(rid))
                    {
                        touched = true;
                        result.DuplicatesRemoved++;
                        continue;
                    }
                    if (backEdgeSet.Contains(packId + "->" + rid))
                    {
                        touched = true;
                        result.CyclesBroken++;
                        continue;
                    }
                    if (!versionMap.TryGetValue(rid, out var held))
                    {
                        if (pruneMissing)
                        {
                            touched = true;
                            result.MissingPruned++;
                            continue;
                        }
                        seenIds.Add(rid);
                        keptObjs.Add((rid, req));
                        continue;
                    }
                    seenIds.Add(rid);
                    if (IsStalePin(req.Int("version", 0), held))
                    {
                        req["version"] = JsonNode.FromLong(held.version);
                        touched = true;
                        result.PinsSynced++;
                    }
                    keptObjs.Add((rid, req));
                }

                bool outOfOrder = false;
                for (int k = 1; k < keptObjs.Count; k++)
                {
                    if (string.CompareOrdinal(keptObjs[k - 1].id, keptObjs[k].id) > 0)
                    {
                        outOfOrder = true;
                        break;
                    }
                }
                if (outOfOrder)
                {
                    keptObjs.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
                    touched = true;
                    result.ReorderedPacks++;
                }

                if (touched)
                {
                    var nextReqs = JsonNode.NewArray();
                    for (int k = 0; k < keptObjs.Count; k++) nextReqs.Add(keptObjs[k].node);
                    for (int k = 0; k < passthrough.Count; k++) nextReqs.Add(passthrough[k]);
                    root["manifest"]["requires"] = nextReqs;
                    JsonNode baseline = !string.IsNullOrEmpty(file.BaselinePrettyJson)
                        ? JsonNode.Parse(file.BaselinePrettyJson)
                        : null;
                    workspace.StageEdit(file.Id, file.RepoPath, baseline, root);
                    result.FilesTouched++;
                }
            }

            result.Healed = result.FilesTouched > 0;
            var after = result.Healed ? PlanReleaseWaves(workspace.GetAllFiles(), catalogPacks) : before;
            result.ScoreAfter = after.ReleaseReadinessScore;
            result.WaveCountAfter = after.WaveCount;
            result.Summary = result.Healed
                ? $"Healed release graph across {result.FilesTouched} pack(s) (cycles -{result.CyclesBroken + result.SelfCyclesRemoved}, pins {result.PinsSynced}, dups -{result.DuplicatesRemoved}, missing -{result.MissingPruned}, sorted {result.ReorderedPacks}; score {result.ScoreBefore}% -> {result.ScoreAfter}%)."
                : "Staged pack release graph is already clean and canonically ordered.";
            return result.FilesTouched;
        }

        public static string FormatReleaseWaveChecklist(StudioPackReleaseWavePlan plan)
        {
            if (plan == null) return string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine($"### Staged Release Wave Plan (Grade {plan.ReleaseReadinessGrade} · {plan.ReleaseReadinessScore}%)");
            sb.AppendLine($"- **Waves**: {plan.WaveCount} · **Max Parallelism**: {plan.MaxParallelism} · **Blocked**: {plan.BlockedPackIds.Count} · **Diamond Conflicts**: {plan.DiamondConflicts.Count}");
            if (plan.CriticalPath.Count > 0)
            {
                sb.Append("- **Critical Path (").Append(plan.CriticalPath.Count).Append(")**: ");
                for (int i = 0; i < plan.CriticalPath.Count; i++)
                {
                    if (i > 0) sb.Append(" -> ");
                    sb.Append('`').Append(plan.CriticalPath[i]).Append('`');
                }
                sb.AppendLine();
            }
            for (int w = 0; w < plan.Waves.Count; w++)
            {
                var wave = plan.Waves[w];
                sb.Append($"- [ ] **Wave {wave.WaveIndex + 1}**: ");
                for (int p = 0; p < wave.PackIds.Count; p++)
                {
                    if (p > 0) sb.Append(", ");
                    sb.Append('`').Append(wave.PackIds[p]).Append('`');
                }
                sb.AppendLine();
            }
            if (plan.DiamondConflicts.Count > 0)
            {
                sb.AppendLine("- **Diamond Version Conflicts**:");
                for (int i = 0; i < plan.DiamondConflicts.Count; i++)
                {
                    var c = plan.DiamondConflicts[i];
                    string actual = c.ActualVersion.HasValue ? "v" + c.ActualVersion.Value : "missing";
                    sb.Append($"  - `{c.TargetPackId}`: requested v{string.Join("/v", c.RequiredVersions)} (actual {actual}) by ");
                    for (int r = 0; r < c.Requesters.Count; r++)
                    {
                        if (r > 0) sb.Append(", ");
                        sb.Append('`').Append(c.Requesters[r]).Append('`');
                    }
                    sb.AppendLine();
                }
            }
            if (plan.CycleBackEdges.Count > 0)
            {
                sb.AppendLine("- **Cycle Back-Edges to Break**:");
                for (int i = 0; i < plan.CycleBackEdges.Count; i++)
                {
                    var e = plan.CycleBackEdges[i];
                    sb.AppendLine($"  - `{e.FromPackId}` -> `{e.ToPackId}`");
                }
            }
            return sb.ToString();
        }

        public sealed class StudioPackBlastRadiusRow
        {
            public string PackId = string.Empty;
            public string RepoPath = string.Empty;
            public int? Version;
            public bool Latched;
            public bool InCycle;
            public int DirectDependentCount;
            public int TransitiveDependentCount;
            public int LatchedDependentCount;
            public int CascadeDepth;
            public int DriftedIncomingCount;
            public int RiskScore;
            public string RiskTier = "isolated";
            public readonly List<string> DownstreamPackIds = new List<string>();
        }

        public sealed class StudioWorkspaceBlastRadiusReport
        {
            public int StagedPackCount;
            public int SystemicCount;
            public int RegionalCount;
            public int LocalCount;
            public int IsolatedCount;
            public int MaxCascadeDepth;
            public int MaxBlastRadiusCount;
            public int LatchedImpactedCount;
            public string HighestRiskPackId = string.Empty;
            public int OverallRiskScore;
            public string OverallRiskTier = "isolated";
            public readonly List<StudioPackBlastRadiusRow> Rows = new List<StudioPackBlastRadiusRow>();
            public string Summary = string.Empty;
            public string MarkdownMatrix = string.Empty;
        }

        private static string ClassifyBlastTier(int score, bool inCycle, int transitiveDependentCount)
        {
            if (score >= 70 || inCycle) return "systemic";
            if (score >= 40) return "regional";
            if (score >= 15 || transitiveDependentCount > 0) return "local";
            return "isolated";
        }

        public static StudioWorkspaceBlastRadiusReport AnalyzeWorkspaceBlastRadius(
            IReadOnlyList<StagedContentFile> stagedFiles,
            IReadOnlyList<StudioPackSummary> catalogPacks = null)
        {
            var dag = BuildDag(stagedFiles, catalogPacks);
            var latchedPackIds = new HashSet<string>(StringComparer.Ordinal);
            if (catalogPacks != null)
            {
                for (int i = 0; i < catalogPacks.Count; i++)
                    if (catalogPacks[i].LatchedVersion.HasValue)
                        latchedPackIds.Add(catalogPacks[i].Id);
            }
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    var f = stagedFiles[i];
                    if (f != null && f.LatchedVersion.HasValue)
                        latchedPackIds.Add(ExtractMeta(f).PackId);
                }
            }

            var revAdj = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var driftedIncoming = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < dag.Edges.Count; i++)
            {
                var e = dag.Edges[i];
                if (!string.Equals(e.FromPackId, e.ToPackId, StringComparison.Ordinal))
                {
                    if (!revAdj.TryGetValue(e.ToPackId, out var list))
                    {
                        list = new List<string>();
                        revAdj[e.ToPackId] = list;
                    }
                    if (!list.Contains(e.FromPackId)) list.Add(e.FromPackId);
                }
                if (e.Status == DependencyEdgeStatus.VersionDrift)
                {
                    driftedIncoming.TryGetValue(e.ToPackId, out int c);
                    driftedIncoming[e.ToPackId] = c + 1;
                }
            }
            foreach (var list in revAdj.Values)
                list.Sort(StringComparer.Ordinal);

            bool acyclic = dag.CyclePackIds.Count == 0;
            var depthMemo = new Dictionary<string, int>(StringComparer.Ordinal);
            int ComputeCascadeDepth(string id, HashSet<string> visiting)
            {
                if (acyclic && depthMemo.TryGetValue(id, out int cached)) return cached;
                if (!revAdj.TryGetValue(id, out var nexts) || nexts.Count == 0)
                {
                    if (acyclic) depthMemo[id] = 0;
                    return 0;
                }
                visiting.Add(id);
                int best = 0;
                for (int i = 0; i < nexts.Count; i++)
                {
                    string nxt = nexts[i];
                    if (visiting.Contains(nxt)) continue;
                    int d = 1 + ComputeCascadeDepth(nxt, visiting);
                    if (d > best) best = d;
                }
                visiting.Remove(id);
                if (acyclic) depthMemo[id] = best;
                return best;
            }

            var rows = new List<StudioPackBlastRadiusRow>();
            var latchedImpacted = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < dag.Nodes.Count; i++)
            {
                var node = dag.Nodes[i];
                if (!node.Staged) continue;
                bool latched = latchedPackIds.Contains(node.Id);
                if (latched) latchedImpacted.Add(node.Id);
                var downstream = new List<string>(node.TransitiveBlastRadius);
                downstream.Sort(StringComparer.Ordinal);
                int latchedDepCount = 0;
                for (int d = 0; d < downstream.Count; d++)
                {
                    if (latchedPackIds.Contains(downstream[d]))
                    {
                        latchedDepCount++;
                        latchedImpacted.Add(downstream[d]);
                    }
                }
                int cascadeDepth = ComputeCascadeDepth(node.Id, new HashSet<string>(StringComparer.Ordinal));
                driftedIncoming.TryGetValue(node.Id, out int driftedIn);
                int rawRisk =
                    downstream.Count * 14 +
                    latchedDepCount * 12 +
                    cascadeDepth * 8 +
                    driftedIn * 10 +
                    (latched ? 12 : 0) +
                    (node.InCycle ? 30 : 0);
                int riskScore = Math.Max(0, Math.Min(100, rawRisk));
                string riskTier = ClassifyBlastTier(riskScore, node.InCycle, downstream.Count);

                var row = new StudioPackBlastRadiusRow
                {
                    PackId = node.Id,
                    RepoPath = node.RepoPath,
                    Version = node.Version,
                    Latched = latched,
                    InCycle = node.InCycle,
                    DirectDependentCount = node.DirectDependents.Count,
                    TransitiveDependentCount = downstream.Count,
                    LatchedDependentCount = latchedDepCount,
                    CascadeDepth = cascadeDepth,
                    DriftedIncomingCount = driftedIn,
                    RiskScore = riskScore,
                    RiskTier = riskTier,
                };
                row.DownstreamPackIds.AddRange(downstream);
                rows.Add(row);
            }

            rows.Sort((a, b) =>
            {
                int cmp = b.RiskScore.CompareTo(a.RiskScore);
                if (cmp != 0) return cmp;
                cmp = b.TransitiveDependentCount.CompareTo(a.TransitiveDependentCount);
                if (cmp != 0) return cmp;
                cmp = b.CascadeDepth.CompareTo(a.CascadeDepth);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            var rep = new StudioWorkspaceBlastRadiusReport
            {
                StagedPackCount = rows.Count,
                LatchedImpactedCount = latchedImpacted.Count,
            };
            rep.Rows.AddRange(rows);

            int maxRowRisk = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r.RiskTier == "systemic") rep.SystemicCount++;
                else if (r.RiskTier == "regional") rep.RegionalCount++;
                else if (r.RiskTier == "local") rep.LocalCount++;
                else rep.IsolatedCount++;
                if (r.CascadeDepth > rep.MaxCascadeDepth) rep.MaxCascadeDepth = r.CascadeDepth;
                if (r.TransitiveDependentCount > rep.MaxBlastRadiusCount) rep.MaxBlastRadiusCount = r.TransitiveDependentCount;
                if (r.RiskScore > maxRowRisk) maxRowRisk = r.RiskScore;
            }

            rep.OverallRiskScore = rows.Count == 0
                ? 0
                : Math.Max(0, Math.Min(100,
                    maxRowRisk +
                    Math.Max(0, rep.SystemicCount - 1) * 8 +
                    Math.Max(0, rep.RegionalCount - 1) * 4 +
                    (dag.CyclePackIds.Count > 0 ? 15 : 0)));
            rep.OverallRiskTier = rows.Count == 0
                ? "isolated"
                : (rep.OverallRiskScore >= 70 || rep.SystemicCount > 0
                    ? "systemic"
                    : (rep.OverallRiskScore >= 40 || rep.RegionalCount > 0
                        ? "regional"
                        : (rep.OverallRiskScore >= 15 || rep.LocalCount > 0 ? "local" : "isolated")));
            rep.HighestRiskPackId = rows.Count > 0 ? rows[0].PackId : string.Empty;
            rep.Summary = rows.Count == 0
                ? "Blast Risk: isolated (0/100) · No staged packs."
                : $"Blast Risk: {rep.OverallRiskTier} ({rep.OverallRiskScore}/100) · {rows.Count} staged · Max Depth {rep.MaxCascadeDepth} · Latched Impact {rep.LatchedImpactedCount} · Top: {rep.HighestRiskPackId}";

            var sb = new StringBuilder();
            sb.Append($"### Pack Blast-Radius Impact Matrix ({rep.OverallRiskTier.ToUpperInvariant()} · {rep.OverallRiskScore}/100)\n");
            sb.Append($"- **Staged Packs**: {rows.Count} ({rep.SystemicCount} systemic · {rep.RegionalCount} regional · {rep.LocalCount} local · {rep.IsolatedCount} isolated)\n");
            sb.Append($"- **Max Cascade Depth**: {rep.MaxCascadeDepth} · **Max Downstream Radius**: {rep.MaxBlastRadiusCount} · **Latched Packs Impacted**: {rep.LatchedImpactedCount}");
            if (rows.Count > 0)
            {
                sb.Append("\n\n| Pack | Tier | Risk | Direct / Transitive | Depth | Latched Deps | Drift In |\n");
                sb.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rows.Count; i++)
                {
                    var r = rows[i];
                    sb.Append($"\n| `{r.PackId}` | {r.RiskTier} | {r.RiskScore}/100 | {r.DirectDependentCount} / {r.TransitiveDependentCount} | {r.CascadeDepth} | {r.LatchedDependentCount} | {r.DriftedIncomingCount} |");
                }
            }
            rep.MarkdownMatrix = sb.ToString();
            return rep;
        }
    }
}
