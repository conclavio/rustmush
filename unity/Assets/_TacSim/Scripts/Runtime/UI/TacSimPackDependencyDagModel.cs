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
                    if (stagedById.TryGetValue(reqId, out var st) && st.Version.HasValue)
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
                    else if (actual.Value != reqVer)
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
            var versionMap = new Dictionary<string, int>(StringComparer.Ordinal);
            if (catalogPacks != null)
            {
                for (int i = 0; i < catalogPacks.Count; i++)
                    versionMap[catalogPacks[i].Id] = catalogPacks[i].Version;
            }
            for (int i = 0; i < all.Count; i++)
            {
                var meta = ExtractMeta(all[i]);
                if (meta.Version.HasValue) versionMap[meta.PackId] = meta.Version.Value;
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
                    if (versionMap.TryGetValue(rid, out int actual) && req.Int("version", 0) != actual)
                    {
                        req["version"] = JsonNode.FromLong(actual);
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
    }
}
