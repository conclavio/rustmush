// Pure DOM-free C# parity model for Content Studio PR 7:
// Layered topological Quest Prerequisite & Choice DAG layout with cycle/orphan/
// giver/room validation, and NPC Station Roster & Shared Lore-Pool Network with
// live UTF-8 byte-budget gauges.
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class QuestDagNodeLayout
    {
        public string Id = string.Empty;
        public string EntryId = string.Empty;
        public string Title = string.Empty;
        public string Npc = string.Empty;
        public int CheckpointCount;
        public bool External;
        public string ChoiceGroup = string.Empty;
        public string ChoicePath = string.Empty;
        public int Rank;
        public int Row;
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class QuestDagLayoutResult
    {
        public readonly List<QuestDagNodeLayout> Nodes = new List<QuestDagNodeLayout>();
        public readonly List<StudioQuestDagEdge> Edges = new List<StudioQuestDagEdge>();
        public readonly List<string> Cycles = new List<string>();
        public readonly List<string> DanglingPrereqs = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public int MaxRank;
    }

    public sealed class NpcByteBudgetItem
    {
        public string Label = string.Empty;
        public int Bytes;
        public int MaxBytes;
        public int Percent;
        public bool Over;
    }

    public sealed class NpcRosterCluster
    {
        public string RoomKey = string.Empty;
        public string RoomName = string.Empty;
        public bool RoomMissing;
        public readonly List<string> NpcEntryIds = new List<string>();
    }

    public sealed class NpcNetworkSummary
    {
        public readonly List<NpcRosterCluster> Clusters = new List<NpcRosterCluster>();
        public readonly Dictionary<string, int> LoreTagCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly List<string> Warnings = new List<string>();
        public int TotalLoreLinks;
        public int CodeBoundCount;
    }

    public sealed class StudioQuestGiverWorkloadRow
    {
        public string NpcId = string.Empty;
        public int QuestCount;
        public int CheckpointCount;
        public readonly List<string> QuestIds = new List<string>();
        public bool InCatalog;
        public bool HasQuestInterface;
        public bool Overloaded;
    }

    public sealed class StudioQuestWorkloadFinding
    {
        public string Code = string.Empty;
        public string Severity = "warn";
        public string TargetId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioQuestGiverWorkloadReport
    {
        public int QuestCount;
        public int DistinctGiverCount;
        public int MaxGiverLoad;
        public double AvgQuestsPerGiver;
        public int OverloadedGiverCount;
        public int HeavyQuestCount;
        public int DuplicateTitleCount;
        public int ErrorCount;
        public int WarnCount;
        public int WorkloadBalanceScore = 100;
        public string Grade = "A";
        public bool Balanced;
        public int RebalanceableCount;
        public readonly List<StudioQuestGiverWorkloadRow> GiverRows = new List<StudioQuestGiverWorkloadRow>();
        public readonly List<StudioQuestWorkloadFinding> Findings = new List<StudioQuestWorkloadFinding>();
        public string Summary = string.Empty;
    }

    public sealed class StudioQuestGiverRebalanceMove
    {
        public string QuestEntryId = string.Empty;
        public string FromNpcId = string.Empty;
        public string ToNpcId = string.Empty;
        public string ToNpcPack = string.Empty;
    }

    public sealed class StudioQuestGiverRebalanceResult
    {
        public JsonNode Doc;
        public bool Changed;
        public int ReassignedCount;
        public readonly List<StudioQuestGiverRebalanceMove> Moves = new List<StudioQuestGiverRebalanceMove>();
        public StudioQuestGiverWorkloadReport BeforeReport;
        public StudioQuestGiverWorkloadReport AfterReport;
    }

    public static class TacSimQuestNpcGraphModel
    {
        public static QuestDagLayoutResult BuildQuestDagLayout(
            string packId,
            IReadOnlyList<StudioQuestModel> quests,
            ContentStudioCatalog catalog = null)
        {
            var result = new QuestDagLayoutResult();
            if (quests == null || quests.Count == 0) return result;

            var localIds = new HashSet<string>(StringComparer.Ordinal);
            var byId = new Dictionary<string, StudioQuestModel>(StringComparer.Ordinal);
            for (int i = 0; i < quests.Count; i++)
            {
                localIds.Add(quests[i].EntryId);
                byId[quests[i].EntryId] = quests[i];
            }

            var npcLookup = new Dictionary<string, StudioNpcCatalogEntry>(StringComparer.Ordinal);
            var roomLookup = new HashSet<string>(StringComparer.Ordinal);
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Npcs.Count; i++)
                    npcLookup[catalog.Npcs[i].EntryId] = catalog.Npcs[i];
                for (int i = 0; i < catalog.Stations.Count; i++)
                {
                    var st = catalog.Stations[i];
                    for (int r = 0; r < st.Rooms.Count; r++)
                        roomLookup.Add(st.PackId + "::" + st.Rooms[r].Id);
                }
            }

            var externalIds = new List<string>();
            var parentOf = new Dictionary<string, string>(StringComparer.Ordinal);

            for (int i = 0; i < quests.Count; i++)
            {
                var q = quests[i];
                if (!string.Equals(q.PrerequisiteKind, "completed", StringComparison.Ordinal))
                    continue;
                string raw = (q.PrerequisiteQuest ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(raw)) continue;

                bool crossPack = false;
                string target = raw;
                int slash = raw.IndexOf('/');
                if (slash >= 0)
                {
                    string p = raw.Substring(0, slash);
                    string e = raw.Substring(slash + 1);
                    if (string.Equals(p, packId, StringComparison.Ordinal) && !string.IsNullOrEmpty(e))
                        target = e;
                    else
                        crossPack = true;
                }
                else
                {
                    result.Warnings.Add($"Unqualified bare prerequisite (must use pack_id/entry_id): {q.EntryId} -> {raw}");
                }

                if (crossPack)
                {
                    if (!externalIds.Contains(target)) externalIds.Add(target);
                    parentOf[q.EntryId] = target;
                    result.Edges.Add(new StudioQuestDagEdge { From = target, To = q.EntryId, CrossPack = true });
                }
                else if (!localIds.Contains(target))
                {
                    string msg = q.EntryId + " -> " + target;
                    result.DanglingPrereqs.Add(msg);
                    result.Warnings.Add("Missing intra-pack prerequisite: " + msg);
                }
                else
                {
                    parentOf[q.EntryId] = target;
                    result.Edges.Add(new StudioQuestDagEdge { From = target, To = q.EntryId, CrossPack = false });
                }
            }

            var cycleSet = new HashSet<string>(StringComparer.Ordinal);
            var rankMap = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < externalIds.Count; i++)
                rankMap[externalIds[i]] = 0;

            int ComputeRank(string id, List<string> stack)
            {
                if (rankMap.TryGetValue(id, out int cached)) return cached;
                int hitIdx = stack.IndexOf(id);
                if (hitIdx >= 0)
                {
                    for (int k = hitIdx; k < stack.Count; k++)
                    {
                        string member = stack[k];
                        if (cycleSet.Add(member))
                        {
                            result.Cycles.Add(member);
                            result.Warnings.Add("Prerequisite cycle detected at " + member);
                        }
                    }
                    return 1;
                }
                if (!parentOf.TryGetValue(id, out string parent))
                {
                    int rootRank = externalIds.Count > 0 ? 1 : 0;
                    rankMap[id] = rootRank;
                    return rootRank;
                }
                stack.Add(id);
                int pr = ComputeRank(parent, stack);
                stack.RemoveAt(stack.Count - 1);
                int r = pr + 1;
                rankMap[id] = r;
                return r;
            }

            for (int i = 0; i < quests.Count; i++)
                ComputeRank(quests[i].EntryId, new List<string>());

            var rowCounts = new Dictionary<int, int>();
            int NextRow(int r)
            {
                rowCounts.TryGetValue(r, out int cur);
                rowCounts[r] = cur + 1;
                if (r > result.MaxRank) result.MaxRank = r;
                return cur;
            }

            for (int i = 0; i < externalIds.Count; i++)
            {
                string ext = externalIds[i];
                int slash = ext.IndexOf('/');
                result.Nodes.Add(new QuestDagNodeLayout
                {
                    Id = ext,
                    EntryId = ext,
                    Title = slash >= 0 ? ext.Substring(slash + 1) : ext,
                    Npc = slash >= 0 ? ext.Substring(0, slash) : "external",
                    External = true,
                    Rank = 0,
                    Row = NextRow(0),
                });
            }

            for (int i = 0; i < quests.Count; i++)
            {
                var q = quests[i];
                int rank = rankMap.TryGetValue(q.EntryId, out int rr) ? rr : 0;
                var node = new QuestDagNodeLayout
                {
                    Id = q.EntryId,
                    EntryId = q.EntryId,
                    Title = string.IsNullOrEmpty(q.Title) ? q.EntryId : q.Title,
                    Npc = q.Npc,
                    CheckpointCount = q.Checkpoints.Count,
                    External = false,
                    ChoiceGroup = q.ChoiceGroup,
                    ChoicePath = q.ChoicePath,
                    Rank = rank,
                    Row = NextRow(rank),
                };

                if (cycleSet.Contains(q.EntryId))
                    node.Warnings.Add("Cycle in prerequisite chain");
                if (q.Checkpoints.Count == 0)
                    node.Warnings.Add("No checkpoints defined");
                if (q.Checkpoints.Count > TacSimContentStudioModel.MaxQuestCheckpoints)
                    node.Warnings.Add("Exceeds max checkpoints");

                if (npcLookup.Count > 0)
                {
                    if (!npcLookup.TryGetValue(q.Npc, out StudioNpcCatalogEntry giver))
                    {
                        node.Warnings.Add("Giver " + q.Npc + " missing from catalog");
                    }
                    else
                    {
                        if (!giver.Interfaces.Contains("quest"))
                            node.Warnings.Add("Giver " + q.Npc + " lacks quest interface");
                        if (giver.QuestCount > TacSimContentStudioModel.MaxQuestsPerNpc)
                            node.Warnings.Add("Giver " + q.Npc + " exceeds max quests");
                    }
                }

                if (roomLookup.Count > 0)
                {
                    for (int c = 0; c < q.Checkpoints.Count; c++)
                    {
                        var cp = q.Checkpoints[c];
                        if (!string.IsNullOrEmpty(cp.RoomPack) && !string.IsNullOrEmpty(cp.RoomEntry) &&
                            !roomLookup.Contains(cp.RoomPack + "::" + cp.RoomEntry))
                        {
                            node.Warnings.Add("Checkpoint " + cp.Id + " room not found");
                        }
                    }
                }

                for (int w = 0; w < node.Warnings.Count; w++)
                    result.Warnings.Add(q.EntryId + ": " + node.Warnings[w]);

                result.Nodes.Add(node);
            }

            return result;
        }

        public static List<NpcByteBudgetItem> ComputeNpcByteBudgets(StudioNpcModel npc)
        {
            var list = new List<NpcByteBudgetItem>();
            if (npc == null) return list;

            NpcByteBudgetItem Make(string label, string text, int maxBytes)
            {
                int bytes = Encoding.UTF8.GetByteCount(text ?? string.Empty);
                int pct = Math.Min(100, (int)Math.Round((bytes / (double)Math.Max(1, maxBytes)) * 100.0, MidpointRounding.AwayFromZero));
                return new NpcByteBudgetItem
                {
                    Label = label,
                    Bytes = bytes,
                    MaxBytes = maxBytes,
                    Percent = pct,
                    Over = bytes > maxBytes,
                };
            }

            list.Add(Make("Persona", npc.Persona, TacSimContentStudioModel.MaxNpcPersonaBytes));
            list.Add(Make("Background", npc.Background, TacSimContentStudioModel.MaxNpcBackgroundBytes));
            list.Add(Make("Speech Style", npc.SpeechStyle, TacSimContentStudioModel.MaxNpcSpeechBytes));
            return list;
        }

        public static NpcNetworkSummary BuildNpcNetworkSummary(
            IReadOnlyList<StudioNpcModel> npcs,
            ContentStudioCatalog catalog = null)
        {
            var summary = new NpcNetworkSummary();
            if (npcs == null || npcs.Count == 0) return summary;

            var knownRooms = new Dictionary<string, string>(StringComparer.Ordinal);
            var codeBound = new HashSet<string>(StringComparer.Ordinal);
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Stations.Count; i++)
                {
                    var st = catalog.Stations[i];
                    for (int r = 0; r < st.Rooms.Count; r++)
                        knownRooms[st.PackId + "::" + st.Rooms[r].Id] = st.Rooms[r].Name;
                }
                for (int i = 0; i < catalog.Npcs.Count; i++)
                {
                    if (catalog.Npcs[i].CodeBound)
                        codeBound.Add(catalog.Npcs[i].EntryId);
                }
            }

            var clustersByKey = new Dictionary<string, NpcRosterCluster>(StringComparer.Ordinal);
            for (int i = 0; i < npcs.Count; i++)
            {
                var n = npcs[i];
                if (codeBound.Contains(n.EntryId)) summary.CodeBoundCount++;

                string rk = n.RoomPack + "::" + n.Room;
                if (!clustersByKey.TryGetValue(rk, out NpcRosterCluster cluster))
                {
                    bool hasName = knownRooms.TryGetValue(rk, out string rmName);
                    bool missing = knownRooms.Count > 0 && !hasName;
                    if (missing) summary.Warnings.Add("Unresolved station room: " + rk);
                    cluster = new NpcRosterCluster
                    {
                        RoomKey = rk,
                        RoomName = hasName ? rmName : n.Room,
                        RoomMissing = missing,
                    };
                    clustersByKey[rk] = cluster;
                    summary.Clusters.Add(cluster);
                }
                cluster.NpcEntryIds.Add(n.EntryId);

                for (int t = 0; t < n.Tags.Count; t++)
                {
                    string tag = n.Tags[t];
                    if (string.IsNullOrEmpty(tag)) continue;
                    summary.LoreTagCounts.TryGetValue(tag, out int cnt);
                    summary.LoreTagCounts[tag] = cnt + 1;
                    summary.TotalLoreLinks++;
                }
            }

            return summary;
        }

        private static double Round1AwayQng(double v) =>
            v >= 0 ? Math.Floor(v * 10.0 + 0.5) / 10.0 : -Math.Floor(-v * 10.0 + 0.5) / 10.0;

        private static string GradeFromQngScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        private static List<(string entryId, string npcPack)> SelectEligibleCatalogGivers(ContentStudioCatalog catalog)
        {
            var outList = new List<(string entryId, string npcPack)>();
            if (catalog == null || catalog.Npcs.Count == 0) return outList;
            var questCapable = new List<StudioNpcCatalogEntry>();
            for (int i = 0; i < catalog.Npcs.Count; i++)
            {
                if (catalog.Npcs[i].Interfaces.Contains("quest"))
                    questCapable.Add(catalog.Npcs[i]);
            }
            var pool = questCapable.Count > 0 ? questCapable : new List<StudioNpcCatalogEntry>(catalog.Npcs);
            pool.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));
            for (int i = 0; i < pool.Count; i++)
            {
                var n = pool[i];
                outList.Add((n.EntryId, !string.IsNullOrEmpty(n.RoomPack) ? n.RoomPack : n.PackId));
            }
            return outList;
        }

        public static StudioQuestGiverWorkloadReport AuditGiverWorkload(
            IReadOnlyList<StudioQuestModel> quests,
            ContentStudioCatalog catalog = null,
            int maxQuestsPerGiver = 3)
        {
            int cap = Math.Max(1, Math.Min(TacSimContentStudioModel.MaxQuestsPerNpc, maxQuestsPerGiver));
            var sortedQuests = quests != null ? new List<StudioQuestModel>(quests) : new List<StudioQuestModel>();
            sortedQuests.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));

            var npcById = new Dictionary<string, StudioNpcCatalogEntry>(StringComparer.Ordinal);
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Npcs.Count; i++)
                {
                    var n = catalog.Npcs[i];
                    if (!string.IsNullOrEmpty(n.EntryId) && !npcById.ContainsKey(n.EntryId))
                        npcById[n.EntryId] = n;
                }
            }
            var eligibleCatalog = SelectEligibleCatalogGivers(catalog);

            var byGiver = new Dictionary<string, (List<string> qIds, int cps)>(StringComparer.Ordinal);
            var findings = new List<StudioQuestWorkloadFinding>();
            var titleMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            int heavyCount = 0;
            int missingGiverCount = 0;

            for (int i = 0; i < sortedQuests.Count; i++)
            {
                var q = sortedQuests[i];
                string npc = (q.Npc ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(npc))
                {
                    missingGiverCount++;
                    findings.Add(new StudioQuestWorkloadFinding
                    {
                        Code = "MISSING_GIVER_ID",
                        Severity = "error",
                        TargetId = q.EntryId,
                        Message = $"Quest '{q.EntryId}' has no assigned giver NPC.",
                    });
                }
                else
                {
                    if (!byGiver.TryGetValue(npc, out var rec))
                        rec = (new List<string>(), 0);
                    rec.qIds.Add(q.EntryId);
                    rec.cps += q.Checkpoints.Count;
                    byGiver[npc] = rec;
                }

                string normTitle = (q.Title ?? string.Empty).Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(normTitle))
                {
                    if (!titleMap.TryGetValue(normTitle, out var tList))
                    {
                        tList = new List<string>();
                        titleMap[normTitle] = tList;
                    }
                    tList.Add(q.EntryId);
                }

                if (q.Checkpoints.Count > 4)
                {
                    heavyCount++;
                    findings.Add(new StudioQuestWorkloadFinding
                    {
                        Code = "HEAVY_CHECKPOINT_QUEST",
                        Severity = "warn",
                        TargetId = q.EntryId,
                        Message = $"Quest '{q.EntryId}' carries {q.Checkpoints.Count} checkpoints (recommended <= 4 for crisp session pacing).",
                    });
                }
            }

            var rep = new StudioQuestGiverWorkloadReport();
            var giverKeys = new List<string>(byGiver.Keys);
            giverKeys.Sort(StringComparer.Ordinal);
            int maxLoad = 0;
            int overloadedCount = 0;
            int excessCount = 0;

            for (int i = 0; i < giverKeys.Count; i++)
            {
                string npcId = giverKeys[i];
                var rec = byGiver[npcId];
                int cnt = rec.qIds.Count;
                if (cnt > maxLoad) maxLoad = cnt;
                bool inCat = npcById.TryGetValue(npcId, out var catNpc);
                bool overloaded = cnt > cap;
                if (overloaded)
                {
                    overloadedCount++;
                    excessCount += cnt - cap;
                }
                var row = new StudioQuestGiverWorkloadRow
                {
                    NpcId = npcId,
                    QuestCount = cnt,
                    CheckpointCount = rec.cps,
                    InCatalog = inCat,
                    HasQuestInterface = inCat && catNpc.Interfaces.Contains("quest"),
                    Overloaded = overloaded,
                };
                row.QuestIds.AddRange(rec.qIds);
                row.QuestIds.Sort(StringComparer.Ordinal);
                rep.GiverRows.Add(row);

                if (cnt > TacSimContentStudioModel.MaxQuestsPerNpc)
                {
                    findings.Add(new StudioQuestWorkloadFinding
                    {
                        Code = "GIVER_ENGINE_CAP_EXCEEDED",
                        Severity = "error",
                        TargetId = npcId,
                        Message = $"Giver '{npcId}' carries {cnt} quests (exceeds engine cap {TacSimContentStudioModel.MaxQuestsPerNpc}).",
                    });
                }
                else if (overloaded)
                {
                    findings.Add(new StudioQuestWorkloadFinding
                    {
                        Code = "GIVER_WORKLOAD_OVERLOADED",
                        Severity = "warn",
                        TargetId = npcId,
                        Message = $"Giver '{npcId}' carries {cnt} quests (target <= {cap} per giver).",
                    });
                }
            }

            var titleKeys = new List<string>(titleMap.Keys);
            titleKeys.Sort(StringComparer.Ordinal);
            int dupTitleCount = 0;
            for (int i = 0; i < titleKeys.Count; i++)
            {
                var qIds = titleMap[titleKeys[i]];
                if (qIds.Count > 1)
                {
                    dupTitleCount++;
                    findings.Add(new StudioQuestWorkloadFinding
                    {
                        Code = "DUPLICATE_QUEST_TITLE",
                        Severity = "warn",
                        TargetId = qIds[0],
                        Message = $"Quests {string.Join(", ", qIds)} share an identical display title.",
                    });
                }
            }

            if (sortedQuests.Count >= 4 && rep.GiverRows.Count == 1 && eligibleCatalog.Count >= 2)
            {
                findings.Add(new StudioQuestWorkloadFinding
                {
                    Code = "SINGLE_GIVER_MONOPOLY",
                    Severity = "warn",
                    TargetId = rep.GiverRows[0].NpcId,
                    Message = $"All {sortedQuests.Count} quests concentrate on '{rep.GiverRows[0].NpcId}' despite {eligibleCatalog.Count} quest-capable cast members.",
                });
            }

            findings.Sort((a, b) =>
            {
                int sc = a.Severity == b.Severity ? 0 : (a.Severity == "error" ? -1 : 1);
                if (sc != 0) return sc;
                int cc = string.CompareOrdinal(a.Code, b.Code);
                return cc != 0 ? cc : string.CompareOrdinal(a.TargetId, b.TargetId);
            });

            int errCount = 0;
            int warnCount = 0;
            for (int i = 0; i < findings.Count; i++)
            {
                if (findings[i].Severity == "error") errCount++;
                else warnCount++;
            }

            int spareSlots = 0;
            for (int i = 0; i < eligibleCatalog.Count; i++)
            {
                int curLoad = byGiver.TryGetValue(eligibleCatalog[i].entryId, out var r) ? r.qIds.Count : 0;
                if (curLoad < cap) spareSlots += cap - curLoad;
            }

            rep.QuestCount = sortedQuests.Count;
            rep.DistinctGiverCount = rep.GiverRows.Count;
            rep.MaxGiverLoad = maxLoad;
            rep.AvgQuestsPerGiver = rep.GiverRows.Count > 0 ? Round1AwayQng((double)sortedQuests.Count / rep.GiverRows.Count) : 0;
            rep.OverloadedGiverCount = overloadedCount;
            rep.HeavyQuestCount = heavyCount;
            rep.DuplicateTitleCount = dupTitleCount;
            rep.ErrorCount = errCount;
            rep.WarnCount = warnCount;
            rep.WorkloadBalanceScore = Math.Max(0, Math.Min(100, 100 - errCount * 20 - warnCount * 8));
            rep.Grade = GradeFromQngScore(rep.WorkloadBalanceScore);
            rep.Balanced = errCount == 0 && overloadedCount == 0;
            rep.RebalanceableCount = Math.Min(missingGiverCount + excessCount, spareSlots);
            rep.Findings.AddRange(findings);
            rep.Summary = $"Giver Workload {rep.Grade} ({rep.WorkloadBalanceScore}%) \u00b7 {rep.QuestCount} quests / {rep.DistinctGiverCount} givers \u00b7 max {rep.MaxGiverLoad} (cap {cap}) \u00b7 {rep.ErrorCount}e/{rep.WarnCount}w";
            return rep;
        }

        public static StudioQuestGiverRebalanceResult RebalanceGiverWorkload(
            JsonNode doc,
            ContentStudioCatalog catalog = null,
            int maxQuestsPerGiver = 3)
        {
            int cap = Math.Max(1, Math.Min(TacSimContentStudioModel.MaxQuestsPerNpc, maxQuestsPerGiver));
            var beforeQuests = TacSimContentStudioModel.ExtractQuestModels(doc);
            var beforeRep = AuditGiverWorkload(beforeQuests, catalog, cap);

            if (doc == null || !doc.IsObject || !doc["entries"].IsObject)
            {
                return new StudioQuestGiverRebalanceResult
                {
                    Doc = doc,
                    Changed = false,
                    ReassignedCount = 0,
                    BeforeReport = beforeRep,
                    AfterReport = beforeRep,
                };
            }

            var eligible = SelectEligibleCatalogGivers(catalog);
            if (eligible.Count == 0 || beforeRep.RebalanceableCount == 0)
            {
                return new StudioQuestGiverRebalanceResult
                {
                    Doc = doc,
                    Changed = false,
                    ReassignedCount = 0,
                    BeforeReport = beforeRep,
                    AfterReport = beforeRep,
                };
            }

            var clone = doc.Clone();
            var entries = clone["entries"].AsObject();

            var loadByNpc = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < beforeRep.GiverRows.Count; i++)
                loadByNpc[beforeRep.GiverRows[i].NpcId] = beforeRep.GiverRows[i].QuestCount;
            for (int i = 0; i < eligible.Count; i++)
                if (!loadByNpc.ContainsKey(eligible[i].entryId)) loadByNpc[eligible[i].entryId] = 0;

            var toMove = new List<(string questId, string fromNpc)>();
            var sortedQuests = new List<StudioQuestModel>(beforeQuests);
            sortedQuests.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));
            for (int i = 0; i < sortedQuests.Count; i++)
                if (string.IsNullOrWhiteSpace(sortedQuests[i].Npc))
                    toMove.Add((sortedQuests[i].EntryId, string.Empty));
            for (int i = 0; i < beforeRep.GiverRows.Count; i++)
            {
                var row = beforeRep.GiverRows[i];
                if (row.QuestCount > cap)
                {
                    for (int qi = cap; qi < row.QuestIds.Count; qi++)
                        toMove.Add((row.QuestIds[qi], row.NpcId));
                }
            }

            var res = new StudioQuestGiverRebalanceResult { BeforeReport = beforeRep };
            for (int mi = 0; mi < toMove.Count; mi++)
            {
                var item = toMove[mi];
                int bestIdx = -1;
                int bestLoad = int.MaxValue;
                for (int ci = 0; ci < eligible.Count; ci++)
                {
                    int ld = loadByNpc.TryGetValue(eligible[ci].entryId, out int v) ? v : 0;
                    if (ld >= cap) continue;
                    if (ld < bestLoad || (ld == bestLoad && bestIdx >= 0 && string.CompareOrdinal(eligible[ci].entryId, eligible[bestIdx].entryId) < 0))
                    {
                        bestIdx = ci;
                        bestLoad = ld;
                    }
                }
                if (bestIdx < 0) break;
                var best = eligible[bestIdx];
                if (!entries.TryGetValue(item.questId, out var rawEntry) || rawEntry == null || !rawEntry.IsObject || !rawEntry["def"].IsObject)
                    continue;
                var def = rawEntry["def"];
                def["npc"] = JsonNode.FromString(best.entryId);
                if (!string.IsNullOrEmpty(best.npcPack))
                    def["npc_pack"] = JsonNode.FromString(best.npcPack);

                if (!string.IsNullOrEmpty(item.fromNpc) && loadByNpc.TryGetValue(item.fromNpc, out int fl))
                    loadByNpc[item.fromNpc] = Math.Max(0, fl - 1);
                loadByNpc[best.entryId] = bestLoad + 1;
                res.Moves.Add(new StudioQuestGiverRebalanceMove
                {
                    QuestEntryId = item.questId,
                    FromNpcId = item.fromNpc,
                    ToNpcId = best.entryId,
                    ToNpcPack = best.npcPack,
                });
            }

            res.Changed = res.Moves.Count > 0;
            res.ReassignedCount = res.Moves.Count;
            res.Doc = res.Changed ? clone : doc;
            res.AfterReport = AuditGiverWorkload(TacSimContentStudioModel.ExtractQuestModels(res.Doc), catalog, cap);
            return res;
        }
    }
}
