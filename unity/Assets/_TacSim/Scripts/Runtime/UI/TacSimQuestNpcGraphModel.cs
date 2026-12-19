// Pure DOM-free C# parity model for Content Studio PR 7:
// Layered topological Quest Prerequisite & Choice DAG layout with cycle/orphan/
// giver/room validation, and NPC Station Roster & Shared Lore-Pool Network with
// live UTF-8 byte-budget gauges.
using System;
using System.Collections.Generic;
using System.Text;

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
    }
}
