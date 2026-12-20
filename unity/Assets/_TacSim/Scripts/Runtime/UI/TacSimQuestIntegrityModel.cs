// Pure C# parity Quest Pack Integrity Auditor, Choice-Group Branch Validator,
// Observation Detail & Trade Commodity Checker (parity with web
// quest-integrity-audit.ts, Content Studio PR 37).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioQuestChoiceGroupAudit
    {
        public string Group = string.Empty;
        public readonly List<string> Paths = new List<string>();
        public readonly List<string> QuestIds = new List<string>();
        public bool Balanced;
    }

    public sealed class StudioQuestIntegrityFinding
    {
        public bool IsError;
        public string Code = string.Empty;
        public string QuestId = string.Empty;
        public string CheckpointId = string.Empty;
        public string Message = string.Empty;
        public string SuggestedRoomEntry = string.Empty;
    }

    public sealed class StudioQuestIntegrityReport
    {
        public int PackScore = 100;
        public int QuestCount;
        public int ErrorCount;
        public int WarningCount;
        public readonly List<StudioQuestChoiceGroupAudit> ChoiceGroups = new List<StudioQuestChoiceGroupAudit>();
        public readonly List<StudioQuestIntegrityFinding> Findings = new List<StudioQuestIntegrityFinding>();
    }

    public static class TacSimQuestIntegrityModel
    {
        public static StudioQuestIntegrityReport AuditPack(
            IReadOnlyList<StudioQuestModel> quests,
            ContentStudioCatalog catalog,
            string packId = null)
        {
            var rep = new StudioQuestIntegrityReport();
            if (quests == null) return rep;
            rep.QuestCount = quests.Count;
            string normalizedPackId = (packId ?? string.Empty).Trim();
            var localQuestIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < quests.Count; i++) localQuestIds.Add(quests[i].EntryId);
            var localPrereqParent = new Dictionary<string, string>(StringComparer.Ordinal);

            var npcByEntry = new Dictionary<string, StudioNpcCatalogEntry>(StringComparer.Ordinal);
            var stationByPack = new Dictionary<string, StudioStationEntry>(StringComparer.Ordinal);
            var goodIds = new HashSet<string>(StringComparer.Ordinal);
            var unitIds = new HashSet<string>(StringComparer.Ordinal);

            if (catalog != null)
            {
                for (int i = 0; i < catalog.Npcs.Count; i++) npcByEntry[catalog.Npcs[i].EntryId] = catalog.Npcs[i];
                for (int i = 0; i < catalog.Stations.Count; i++) stationByPack[catalog.Stations[i].PackId] = catalog.Stations[i];
                for (int i = 0; i < catalog.Goods.Count; i++) goodIds.Add(catalog.Goods[i].Id);
                for (int i = 0; i < catalog.Units.Count; i++) unitIds.Add(catalog.Units[i].UnitId);
            }

            var giverCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var choiceGroups = new Dictionary<string, List<(string questId, string path)>>(StringComparer.Ordinal);

            for (int qi = 0; qi < quests.Count; qi++)
            {
                var q = quests[qi];
                giverCounts.TryGetValue(q.Npc, out int gc);
                giverCounts[q.Npc] = gc + 1;

                if (!string.IsNullOrWhiteSpace(q.ChoiceGroup))
                {
                    string grp = q.ChoiceGroup.Trim();
                    if (!choiceGroups.TryGetValue(grp, out var list)) { list = new List<(string, string)>(); choiceGroups[grp] = list; }
                    list.Add((q.EntryId, string.IsNullOrWhiteSpace(q.ChoicePath) ? "(unnamed)" : q.ChoicePath.Trim()));
                    if (string.Equals(q.PrerequisiteKind, "paid_passage", StringComparison.Ordinal))
                        rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "CHOICE_WITH_PAID_PASSAGE", QuestId = q.EntryId, Message = $"Quest '{q.EntryId}' combines a choice group with 'paid_passage' prerequisite." });
                }

                if (string.IsNullOrWhiteSpace(q.Title))
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "EMPTY_QUEST_TITLE", QuestId = q.EntryId, Message = $"Quest '{q.EntryId}' requires a non-empty title." });

                if (Encoding.UTF8.GetByteCount(q.Title ?? string.Empty) > TacSimContentStudioModel.MaxQuestTitleBytes)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "TITLE_TOO_LONG", QuestId = q.EntryId, Message = $"Title exceeds {TacSimContentStudioModel.MaxQuestTitleBytes} bytes." });
                if (Encoding.UTF8.GetByteCount(q.Introduction ?? string.Empty) > TacSimContentStudioModel.MaxQuestIntroBytes)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "INTRO_TOO_LONG", QuestId = q.EntryId, Message = $"Introduction exceeds {TacSimContentStudioModel.MaxQuestIntroBytes} bytes." });
                if (Encoding.UTF8.GetByteCount(q.Completion ?? string.Empty) > TacSimContentStudioModel.MaxQuestCompletionBytes)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "COMPLETION_TOO_LONG", QuestId = q.EntryId, Message = $"Completion exceeds {TacSimContentStudioModel.MaxQuestCompletionBytes} bytes." });
                if (!string.IsNullOrEmpty(q.RewardSummary) && Encoding.UTF8.GetByteCount(q.RewardSummary) > TacSimContentStudioModel.MaxQuestRewardSummaryBytes)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "REWARD_SUMMARY_TOO_LONG", QuestId = q.EntryId, Message = $"Reward summary exceeds {TacSimContentStudioModel.MaxQuestRewardSummaryBytes} bytes." });

                if (!string.IsNullOrWhiteSpace(q.TurnInDestination) && string.IsNullOrWhiteSpace(q.TurnInNpc))
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "ORPHAN_TURN_IN_DEST", QuestId = q.EntryId, Message = $"Quest '{q.Title}' sets turn_in_destination without turn_in_npc." });
                if (!string.IsNullOrWhiteSpace(q.TurnInNpc) && npcByEntry.Count > 0 && !npcByEntry.ContainsKey(q.TurnInNpc.Trim()))
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "MISSING_TURN_IN_NPC", QuestId = q.EntryId, Message = $"Turn-in NPC '{q.TurnInNpc}' not found in catalog." });

                if (string.Equals(q.PrerequisiteKind, "completed", StringComparison.Ordinal))
                {
                    string pre = (q.PrerequisiteQuest ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(pre))
                    {
                        rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "EMPTY_PREREQUISITE_QUEST", QuestId = q.EntryId, Message = $"Quest '{q.Title}' requires completed quest with empty target." });
                    }
                    else
                    {
                        int slashIdx = pre.IndexOf('/');
                        string prePack = slashIdx >= 0 ? pre.Substring(0, slashIdx) : string.Empty;
                        string preEntry = slashIdx >= 0 ? pre.Substring(slashIdx + 1) : pre;
                        if (slashIdx < 0 || string.IsNullOrWhiteSpace(prePack) || string.IsNullOrWhiteSpace(preEntry))
                        {
                            rep.Findings.Add(new StudioQuestIntegrityFinding
                            {
                                IsError = true,
                                Code = "UNQUALIFIED_PREREQUISITE_QUEST",
                                QuestId = q.EntryId,
                                Message = $"Quest '{q.EntryId}' prerequisite '{pre}' must be pack-qualified as 'pack_id/entry_id'.",
                            });
                        }
                        bool isSamePack = slashIdx < 0 || string.IsNullOrEmpty(normalizedPackId) || string.Equals(prePack, normalizedPackId, StringComparison.Ordinal);
                        if (isSamePack && string.Equals(preEntry, q.EntryId, StringComparison.Ordinal))
                        {
                            rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "SELF_PREREQUISITE_CYCLE", QuestId = q.EntryId, Message = $"Quest '{q.EntryId}' cannot require itself." });
                        }
                        else
                        {
                            string localTarget = string.Empty;
                            bool isIntraPack = false;
                            if (slashIdx < 0)
                            {
                                localTarget = pre;
                                isIntraPack = true;
                            }
                            else if (!string.IsNullOrEmpty(normalizedPackId) && string.Equals(prePack, normalizedPackId, StringComparison.Ordinal))
                            {
                                localTarget = preEntry;
                                isIntraPack = true;
                            }
                            else if (string.IsNullOrEmpty(normalizedPackId) && localQuestIds.Contains(preEntry))
                            {
                                localTarget = preEntry;
                            }
                            if (isIntraPack && !localQuestIds.Contains(localTarget))
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "MISSING_PREREQUISITE_QUEST", QuestId = q.EntryId, Message = $"Quest '{q.EntryId}' requires missing intra-pack prerequisite '{pre}'." });
                            else if (!string.IsNullOrEmpty(localTarget) && localQuestIds.Contains(localTarget))
                                localPrereqParent[q.EntryId] = localTarget;
                        }
                    }
                }

                if (npcByEntry.Count > 0)
                {
                    if (!npcByEntry.TryGetValue(q.Npc, out var giver))
                        rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "MISSING_GIVER_NPC", QuestId = q.EntryId, Message = $"Quest giver '{q.Npc}' not found in catalog." });
                    else if (!giver.Interfaces.Contains("quest"))
                        rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = false, Code = "GIVER_MISSING_QUEST_INTERFACE", QuestId = q.EntryId, Message = $"Giver '{giver.Name}' lacks 'quest' interface." });
                }

                if (q.Checkpoints.Count == 0)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "NO_CHECKPOINTS", QuestId = q.EntryId, Message = $"Quest '{q.Title}' has 0 checkpoints." });
                else if (q.Checkpoints.Count > TacSimContentStudioModel.MaxQuestCheckpoints)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "TOO_MANY_CHECKPOINTS", QuestId = q.EntryId, Message = $"Quest '{q.Title}' has {q.Checkpoints.Count} checkpoints (limit {TacSimContentStudioModel.MaxQuestCheckpoints})." });

                var seenCpIds = new HashSet<string>(StringComparer.Ordinal);
                for (int ci = 0; ci < q.Checkpoints.Count; ci++)
                {
                    var cp = q.Checkpoints[ci];
                    string cpId = (cp.Id ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(cpId) && !seenCpIds.Add(cpId))
                        rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "DUPLICATE_CHECKPOINT_ID", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Duplicate checkpoint id '{cp.Id}' on '{q.EntryId}'." });

                    if (Encoding.UTF8.GetByteCount(cp.Instructions ?? string.Empty) > TacSimContentStudioModel.MaxQuestInstructionsBytes)
                        rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "INSTRUCTIONS_TOO_LONG", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Checkpoint '{cp.Id}' instructions exceed {TacSimContentStudioModel.MaxQuestInstructionsBytes} bytes." });

                    string objKind = cp.Objective != null ? cp.Objective.Kind : "observation";
                    if (objKind == "observation" && string.IsNullOrWhiteSpace(cp.Detail))
                        rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "EMPTY_OBSERVATION_DETAIL", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Observation checkpoint '{cp.Id}' requires a non-empty room detail." });

                    if (stationByPack.Count > 0)
                    {
                        if (!stationByPack.TryGetValue(cp.RoomPack, out var st))
                        {
                            rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = false, Code = "UNKNOWN_STATION_PACK", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Checkpoint '{cp.Id}' targets unknown station '{cp.RoomPack}'." });
                        }
                        else
                        {
                            string roomNorm = !string.IsNullOrEmpty(cp.RoomPack) && (cp.RoomEntry ?? string.Empty).StartsWith(cp.RoomPack + ".", StringComparison.Ordinal)
                                ? cp.RoomEntry.Substring(cp.RoomPack.Length + 1)
                                : (cp.RoomEntry ?? string.Empty);
                            StudioRoomEntry rm = null;
                            for (int ri = 0; ri < st.Rooms.Count; ri++)
                                if (string.Equals(st.Rooms[ri].Id, cp.RoomEntry, StringComparison.Ordinal) ||
                                    string.Equals(st.Rooms[ri].Id, roomNorm, StringComparison.Ordinal))
                                { rm = st.Rooms[ri]; break; }
                            if (rm == null)
                                rep.Findings.Add(new StudioQuestIntegrityFinding
                                {
                                    IsError = true,
                                    Code = "BROKEN_CHECKPOINT_ROOM",
                                    QuestId = q.EntryId,
                                    CheckpointId = cp.Id,
                                    Message = $"Checkpoint '{cp.Id}' references missing room '{cp.RoomEntry}'.",
                                    SuggestedRoomEntry = st.Rooms.Count > 0 ? st.Rooms[0].Id : string.Empty,
                                });
                            else if (objKind == "observation" && !string.IsNullOrWhiteSpace(cp.Detail) && rm.Details.Count > 0 && !rm.Details.Contains(cp.Detail.Trim()))
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = false, Code = "MISSING_OBSERVATION_DETAIL", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Detail '{cp.Detail}' is not on room '{rm.Name}'." });
                        }
                    }

                    if (cp.Objective != null)
                    {
                        if (objKind == "contact" && npcByEntry.Count > 0 && !npcByEntry.ContainsKey(cp.Objective.Npc))
                            rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "MISSING_CONTACT_NPC", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Contact objective references missing NPC '{cp.Objective.Npc}'." });
                        if ((objKind == "passenger" || objKind == "paid_passage") && npcByEntry.Count > 0 && !npcByEntry.ContainsKey(cp.Objective.Npc))
                            rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "MISSING_PASSENGER_NPC", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Passenger objective references missing NPC '{cp.Objective.Npc}'." });
                        if ((objKind == "trade" || objKind == "paid_passage") && !string.IsNullOrWhiteSpace(cp.Objective.Origin) &&
                            string.Equals(cp.Objective.Origin.Trim(), (cp.Objective.Destination ?? string.Empty).Trim(), StringComparison.Ordinal))
                            rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "SAME_ORIGIN_DEST", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Objective on '{cp.Id}' has identical origin and destination ('{cp.Objective.Origin}')." });
                        if (objKind == "trade" || objKind == "market_purchase" || objKind == "market_sale" || objKind == "surface_mine")
                        {
                            if (goodIds.Count > 0 && !goodIds.Contains(cp.Objective.Commodity))
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "UNKNOWN_TRADE_COMMODITY", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Commodity objective references unknown good '{cp.Objective.Commodity}'." });
                            if (cp.Objective.Quantity <= 0)
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "INVALID_TRADE_QTY", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Commodity objective on '{cp.Id}' requires positive quantity." });
                        }
                        if (objKind == "ship_refit")
                        {
                            string refitUnit = (cp.Objective.Unit ?? string.Empty).Trim();
                            if (string.IsNullOrEmpty(refitUnit) || (unitIds.Count > 0 && !unitIds.Contains(refitUnit)))
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "UNKNOWN_REFIT_UNIT", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Ship refit objective references unknown unit '{refitUnit}'." });
                        }
                        if (objKind == "survey")
                        {
                            string mode = (cp.Objective.Mode ?? string.Empty).Trim();
                            if (mode != "scan" && mode != "sound")
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "INVALID_SURVEY_MODE", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Survey objective on '{cp.Id}' has invalid mode '{mode}'." });
                        }
                    }
                }
            }

            // Detect multi-hop prerequisite cycles (length >= 2) within the pack
            var cycleReported = new HashSet<string>(StringComparer.Ordinal);
            foreach (string startId in localPrereqParent.Keys)
            {
                var pathIndex = new Dictionary<string, int>(StringComparer.Ordinal);
                var path = new List<string>();
                string cur = startId;
                while (!string.IsNullOrEmpty(cur) && !pathIndex.ContainsKey(cur))
                {
                    pathIndex[cur] = path.Count;
                    path.Add(cur);
                    cur = localPrereqParent.TryGetValue(cur, out string next) ? next : null;
                }
                if (!string.IsNullOrEmpty(cur) && pathIndex.TryGetValue(cur, out int cycleStart))
                {
                    int memberCount = path.Count - cycleStart;
                    if (memberCount >= 2)
                    {
                        var members = path.GetRange(cycleStart, memberCount);
                        string chain = string.Join(" -> ", members) + " -> " + cur;
                        for (int m = 0; m < members.Count; m++)
                        {
                            if (cycleReported.Add(members[m]))
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "PREREQUISITE_CYCLE", QuestId = members[m], Message = $"Quest '{members[m]}' participates in a prerequisite cycle ({chain})." });
                        }
                    }
                }
            }

            foreach (var kv in giverCounts)
            {
                if (kv.Value > TacSimContentStudioModel.MaxQuestsPerNpc)
                {
                    string firstQuestId = string.Empty;
                    for (int qi = 0; qi < quests.Count; qi++)
                        if (string.Equals(quests[qi].Npc, kv.Key, StringComparison.Ordinal)) { firstQuestId = quests[qi].EntryId; break; }
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "GIVER_OVER_CAP", QuestId = firstQuestId, Message = $"Giver '{kv.Key}' carries {kv.Value} quests (limit {TacSimContentStudioModel.MaxQuestsPerNpc})." });
                }
            }

            foreach (var kv in choiceGroups)
            {
                var distinct = new HashSet<string>(StringComparer.Ordinal);
                var cg = new StudioQuestChoiceGroupAudit { Group = kv.Key };
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    distinct.Add(kv.Value[i].path);
                    cg.Paths.Add(kv.Value[i].path);
                    cg.QuestIds.Add(kv.Value[i].questId);
                }
                cg.Balanced = distinct.Count >= 2;
                rep.ChoiceGroups.Add(cg);
                if (distinct.Count < 2)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = false, Code = "SINGLE_BRANCH_CHOICE_GROUP", QuestId = kv.Value[0].questId, Message = $"Choice group '{kv.Key}' only has {distinct.Count} distinct path." });
            }

            for (int i = 0; i < rep.Findings.Count; i++)
                if (rep.Findings[i].IsError) rep.ErrorCount++; else rep.WarningCount++;
            rep.PackScore = Math.Max(0, Math.Min(100, 100 - rep.ErrorCount * 15 - rep.WarningCount * 6));
            return rep;
        }

        public static int RepairQuestBrokenRooms(StudioQuestModel quest, ContentStudioCatalog catalog)
        {
            if (quest == null || catalog == null || catalog.Stations.Count == 0) return 0;
            var stationByPack = new Dictionary<string, StudioStationEntry>(StringComparer.Ordinal);
            for (int i = 0; i < catalog.Stations.Count; i++) stationByPack[catalog.Stations[i].PackId] = catalog.Stations[i];

            int fixedCount = 0;
            for (int i = 0; i < quest.Checkpoints.Count; i++)
            {
                var cp = quest.Checkpoints[i];
                if (!stationByPack.TryGetValue(cp.RoomPack, out var st) || st.Rooms.Count == 0) continue;
                string roomNorm = !string.IsNullOrEmpty(cp.RoomPack) && (cp.RoomEntry ?? string.Empty).StartsWith(cp.RoomPack + ".", StringComparison.Ordinal)
                    ? cp.RoomEntry.Substring(cp.RoomPack.Length + 1)
                    : (cp.RoomEntry ?? string.Empty);
                bool exists = false;
                for (int r = 0; r < st.Rooms.Count; r++)
                    if (string.Equals(st.Rooms[r].Id, cp.RoomEntry, StringComparison.Ordinal) ||
                        string.Equals(st.Rooms[r].Id, roomNorm, StringComparison.Ordinal))
                    { exists = true; break; }
                if (!exists)
                {
                    cp.RoomEntry = st.Rooms[0].Id;
                    fixedCount++;
                }
            }
            return fixedCount;
        }

        public static int RepairQuestIntegrity(StudioQuestModel quest, ContentStudioCatalog catalog, string packId = null)
        {
            if (quest == null) return 0;
            string normalizedPackId = (packId ?? string.Empty).Trim();
            var stationByPack = new Dictionary<string, StudioStationEntry>(StringComparer.Ordinal);
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Stations.Count; i++) stationByPack[catalog.Stations[i].PackId] = catalog.Stations[i];
            }

            int fixedCount = 0;
            if (string.Equals(quest.PrerequisiteKind, "completed", StringComparison.Ordinal))
            {
                string pre = (quest.PrerequisiteQuest ?? string.Empty).Trim();
                int slashIdx = pre.IndexOf('/');
                string prePack = slashIdx >= 0 ? pre.Substring(0, slashIdx) : string.Empty;
                string preEntry = slashIdx >= 0 ? pre.Substring(slashIdx + 1) : pre;
                bool isSelfCycle = string.Equals(preEntry, quest.EntryId, StringComparison.Ordinal) &&
                    (slashIdx < 0 || string.IsNullOrEmpty(normalizedPackId) || string.Equals(prePack, normalizedPackId, StringComparison.Ordinal));
                if (string.IsNullOrEmpty(pre) || isSelfCycle)
                {
                    quest.PrerequisiteKind = "open";
                    quest.PrerequisiteQuest = string.Empty;
                    fixedCount++;
                }
            }
            if (!string.IsNullOrWhiteSpace(quest.ChoiceGroup) && string.Equals(quest.PrerequisiteKind, "paid_passage", StringComparison.Ordinal))
            {
                quest.PrerequisiteKind = "open";
                fixedCount++;
            }
            if (!string.IsNullOrWhiteSpace(quest.TurnInDestination) && string.IsNullOrWhiteSpace(quest.TurnInNpc))
            {
                quest.TurnInDestination = string.Empty;
                fixedCount++;
            }

            if (quest.Checkpoints.Count > TacSimContentStudioModel.MaxQuestCheckpoints)
            {
                int excess = quest.Checkpoints.Count - TacSimContentStudioModel.MaxQuestCheckpoints;
                quest.Checkpoints.RemoveRange(TacSimContentStudioModel.MaxQuestCheckpoints, excess);
                fixedCount += excess;
            }

            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < quest.Checkpoints.Count; i++)
            {
                var cp = quest.Checkpoints[i];
                string baseId = string.IsNullOrWhiteSpace(cp.Id) ? $"step_{i + 1}" : cp.Id.Trim();
                string unique = baseId;
                int suffix = 2;
                while (!usedIds.Add(unique))
                    unique = $"{baseId}_{suffix++}";
                if (!string.Equals(unique, cp.Id, StringComparison.Ordinal))
                {
                    cp.Id = unique;
                    fixedCount++;
                }

                if (stationByPack.TryGetValue(cp.RoomPack, out var st) && st.Rooms.Count > 0)
                {
                    string roomNorm = !string.IsNullOrEmpty(cp.RoomPack) && (cp.RoomEntry ?? string.Empty).StartsWith(cp.RoomPack + ".", StringComparison.Ordinal)
                        ? cp.RoomEntry.Substring(cp.RoomPack.Length + 1)
                        : (cp.RoomEntry ?? string.Empty);
                    StudioRoomEntry rm = null;
                    for (int r = 0; r < st.Rooms.Count; r++)
                        if (string.Equals(st.Rooms[r].Id, cp.RoomEntry, StringComparison.Ordinal) ||
                            string.Equals(st.Rooms[r].Id, roomNorm, StringComparison.Ordinal))
                        { rm = st.Rooms[r]; break; }
                    if (rm == null)
                    {
                        rm = st.Rooms[0];
                        cp.RoomEntry = rm.Id;
                        fixedCount++;
                    }
                    string kind = cp.Objective != null ? cp.Objective.Kind : "observation";
                    if (kind == "observation" && rm.Details.Count > 0 &&
                        (string.IsNullOrWhiteSpace(cp.Detail) || !rm.Details.Contains(cp.Detail.Trim())))
                    {
                        cp.Detail = rm.Details[0];
                        fixedCount++;
                    }
                }

                if (cp.Objective != null)
                {
                    string k = cp.Objective.Kind;
                    if ((k == "trade" || k == "market_purchase" || k == "market_sale" || k == "surface_mine") && cp.Objective.Quantity <= 0)
                    {
                        cp.Objective.Quantity = 1;
                        fixedCount++;
                    }
                    if ((k == "trade" || k == "paid_passage") &&
                        !string.IsNullOrWhiteSpace(cp.Objective.Origin) &&
                        string.Equals(cp.Objective.Origin.Trim(), (cp.Objective.Destination ?? string.Empty).Trim(), StringComparison.Ordinal))
                    {
                        cp.Objective.Destination = string.Equals(cp.Objective.Origin.Trim(), "ceres", StringComparison.Ordinal) ? "stickney" : "ceres";
                        fixedCount++;
                    }
                    if (k == "survey")
                    {
                        string trimmedMode = (cp.Objective.Mode ?? string.Empty).Trim();
                        string normalizedMode = trimmedMode == "sound" ? "sound" : "scan";
                        if (!string.Equals(cp.Objective.Mode, normalizedMode, StringComparison.Ordinal))
                        {
                            cp.Objective.Mode = normalizedMode;
                            fixedCount++;
                        }
                    }
                }
            }
            return fixedCount;
        }

        public sealed class StudioQuestCampaignReadinessReport
        {
            public StudioQuestIntegrityReport Audit = new StudioQuestIntegrityReport();
            public int QuestCount;
            public int RootQuestCount;
            public int ChainedQuestCount;
            public int ChoiceQuestCount;
            public int TotalCheckpoints;
            public double AvgCheckpointsPerQuest;
            public readonly List<string> DistinctObjectiveKinds = new List<string>();
            public int ObjectiveKindCount;
            public readonly List<string> CycleQuestIds = new List<string>();
            public int MissingPrereqCount;
            public int UnqualifiedPrereqCount;
            public int BrokenRefCount;
            public int ByteOverflowCount;
            public int OverCapGiverCount;
            public int UnbalancedChoiceGroupCount;
            public int CampaignReadinessScore = 100;
            public string CampaignReadinessGrade = "A";
            public bool NeedsHealing;
        }

        public sealed class StudioQuestPackHealResult
        {
            public bool Healed;
            public int QuestsTouched;
            public int StructuralFixes;
            public int RefsRepaired;
            public int ProseClamped;
            public int PrereqsRepaired;
            public int CyclesBroken;
            public int GiversRebalanced;
            public int TotalFixes;
            public int ScoreBefore = 100;
            public int ScoreAfter = 100;
            public string Summary = string.Empty;
        }

        private static bool TryTruncateUtf8(string text, int maxBytes, out string truncated)
        {
            truncated = text ?? string.Empty;
            if (string.IsNullOrEmpty(truncated) || Encoding.UTF8.GetByteCount(truncated) <= maxBytes)
                return false;
            var sb = new StringBuilder(truncated.Length);
            int used = 0;
            for (int i = 0; i < truncated.Length; i++)
            {
                int charLen = char.IsHighSurrogate(truncated[i]) && i + 1 < truncated.Length && char.IsLowSurrogate(truncated[i + 1]) ? 2 : 1;
                int bytes = Encoding.UTF8.GetByteCount(truncated, i, charLen);
                if (used + bytes > maxBytes) break;
                sb.Append(truncated, i, charLen);
                used += bytes;
                if (charLen == 2) i++;
            }
            truncated = sb.ToString();
            return true;
        }

        public static StudioQuestCampaignReadinessReport AnalyzeCampaignReadiness(
            IReadOnlyList<StudioQuestModel> quests,
            ContentStudioCatalog catalog,
            string packId = "")
        {
            var audit = AuditPack(quests, catalog, packId);
            var rep = new StudioQuestCampaignReadinessReport
            {
                Audit = audit,
                QuestCount = quests != null ? quests.Count : 0,
            };

            var objectiveKinds = new HashSet<string>(StringComparer.Ordinal);
            if (quests != null)
            {
                for (int i = 0; i < quests.Count; i++)
                {
                    var q = quests[i];
                    if (q.PrerequisiteKind == "open") rep.RootQuestCount++;
                    else if (q.PrerequisiteKind == "completed") rep.ChainedQuestCount++;
                    if (!string.IsNullOrWhiteSpace(q.ChoiceGroup)) rep.ChoiceQuestCount++;
                    rep.TotalCheckpoints += q.Checkpoints.Count;
                    for (int c = 0; c < q.Checkpoints.Count; c++)
                    {
                        string k = q.Checkpoints[c].Objective != null ? (q.Checkpoints[c].Objective.Kind ?? string.Empty).Trim() : string.Empty;
                        if (!string.IsNullOrEmpty(k)) objectiveKinds.Add(k);
                    }
                }
            }
            rep.DistinctObjectiveKinds.AddRange(objectiveKinds);
            rep.DistinctObjectiveKinds.Sort(StringComparer.Ordinal);
            rep.ObjectiveKindCount = rep.DistinctObjectiveKinds.Count;
            rep.AvgCheckpointsPerQuest = rep.QuestCount > 0
                ? Math.Round(rep.TotalCheckpoints / (double)rep.QuestCount, 1, MidpointRounding.AwayFromZero)
                : 0.0;

            var cycleSet = new HashSet<string>(StringComparer.Ordinal);
            int otherErrorCount = 0;
            bool hasMissingObsDetail = false;

            for (int i = 0; i < audit.Findings.Count; i++)
            {
                var f = audit.Findings[i];
                if (f.Code == "PREREQUISITE_CYCLE" || f.Code == "SELF_PREREQUISITE_CYCLE")
                {
                    if (!string.IsNullOrEmpty(f.QuestId)) cycleSet.Add(f.QuestId);
                }
                else if (f.Code == "MISSING_PREREQUISITE_QUEST" || f.Code == "EMPTY_PREREQUISITE_QUEST")
                {
                    rep.MissingPrereqCount++;
                }
                else if (f.Code == "UNQUALIFIED_PREREQUISITE_QUEST")
                {
                    rep.UnqualifiedPrereqCount++;
                }
                else if (f.Code == "BROKEN_CHECKPOINT_ROOM" ||
                         f.Code == "UNKNOWN_TRADE_COMMODITY" ||
                         f.Code == "UNKNOWN_REFIT_UNIT" ||
                         f.Code == "MISSING_GIVER_NPC" ||
                         f.Code == "MISSING_TURN_IN_NPC" ||
                         f.Code == "MISSING_CONTACT_NPC" ||
                         f.Code == "MISSING_PASSENGER_NPC")
                {
                    rep.BrokenRefCount++;
                }
                else if (f.Code == "TITLE_TOO_LONG" ||
                         f.Code == "INTRO_TOO_LONG" ||
                         f.Code == "COMPLETION_TOO_LONG" ||
                         f.Code == "REWARD_SUMMARY_TOO_LONG" ||
                         f.Code == "INSTRUCTIONS_TOO_LONG")
                {
                    rep.ByteOverflowCount++;
                }
                else if (f.Code == "GIVER_OVER_CAP")
                {
                    rep.OverCapGiverCount++;
                }
                else if (f.IsError)
                {
                    otherErrorCount++;
                }
                if (f.Code == "MISSING_OBSERVATION_DETAIL") hasMissingObsDetail = true;
            }

            rep.CycleQuestIds.AddRange(cycleSet);
            rep.CycleQuestIds.Sort(StringComparer.Ordinal);
            for (int i = 0; i < audit.ChoiceGroups.Count; i++)
                if (!audit.ChoiceGroups[i].Balanced) rep.UnbalancedChoiceGroupCount++;

            int penalty = 0;
            penalty += Math.Min(30, rep.CycleQuestIds.Count * 15);
            penalty += Math.Min(20, (rep.MissingPrereqCount + rep.UnqualifiedPrereqCount) * 10);
            penalty += Math.Min(25, rep.BrokenRefCount * 8);
            penalty += Math.Min(15, rep.ByteOverflowCount * 8 + rep.OverCapGiverCount * 10 + otherErrorCount * 8);
            penalty += Math.Min(10, rep.UnbalancedChoiceGroupCount * 5 + Math.Max(0, audit.WarningCount - rep.UnbalancedChoiceGroupCount) * 3);

            rep.CampaignReadinessScore = Math.Max(0, Math.Min(100, 100 - penalty));
            rep.CampaignReadinessGrade = rep.CampaignReadinessScore >= 90
                ? "A"
                : rep.CampaignReadinessScore >= 75
                    ? "B"
                    : rep.CampaignReadinessScore >= 60
                        ? "C"
                        : rep.CampaignReadinessScore >= 40
                            ? "D"
                            : "F";
            rep.NeedsHealing = audit.ErrorCount > 0 || hasMissingObsDetail;
            return rep;
        }

        public static JsonNode HealPackIntegrity(
            JsonNode doc,
            ContentStudioCatalog catalog,
            string packId,
            out StudioQuestPackHealResult result)
        {
            string resolvedPackId = !string.IsNullOrWhiteSpace(packId)
                ? packId.Trim()
                : (doc != null && doc.IsObject && doc["manifest"].IsObject ? doc["manifest"].Str("id", string.Empty).Trim() : string.Empty);

            var working = TacSimContentStudioModel.ExtractQuestModels(doc);
            working.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));
            var before = AnalyzeCampaignReadiness(working, catalog, resolvedPackId);
            result = new StudioQuestPackHealResult
            {
                ScoreBefore = before.CampaignReadinessScore,
                ScoreAfter = before.CampaignReadinessScore,
                Summary = "Quest pack prerequisite graph and catalog links are already healthy.",
            };
            if (!before.NeedsHealing || working.Count == 0 || doc == null || !doc.IsObject)
                return doc;

            var npcByEntry = new Dictionary<string, StudioNpcCatalogEntry>(StringComparer.Ordinal);
            StudioNpcCatalogEntry defaultGiver = null;
            string defaultNpcId = string.Empty;
            if (catalog != null && catalog.Npcs != null)
            {
                for (int i = 0; i < catalog.Npcs.Count; i++)
                {
                    var n = catalog.Npcs[i];
                    npcByEntry[n.EntryId] = n;
                    if (string.IsNullOrEmpty(defaultNpcId)) defaultNpcId = n.EntryId;
                    if (defaultGiver == null && n.Interfaces.Contains("quest")) defaultGiver = n;
                }
                if (defaultGiver == null && catalog.Npcs.Count > 0) defaultGiver = catalog.Npcs[0];
            }

            var goodIds = new HashSet<string>(StringComparer.Ordinal);
            string defaultGoodId = string.Empty;
            if (catalog != null && catalog.Goods != null)
            {
                for (int i = 0; i < catalog.Goods.Count; i++)
                {
                    goodIds.Add(catalog.Goods[i].Id);
                    if (string.IsNullOrEmpty(defaultGoodId)) defaultGoodId = catalog.Goods[i].Id;
                }
                if (goodIds.Contains("metals")) defaultGoodId = "metals";
            }

            var unitIds = new HashSet<string>(StringComparer.Ordinal);
            string defaultRefitUnit = string.Empty;
            if (catalog != null && catalog.Units != null)
            {
                for (int i = 0; i < catalog.Units.Count; i++)
                {
                    unitIds.Add(catalog.Units[i].UnitId);
                    if (string.IsNullOrEmpty(defaultRefitUnit) && catalog.Units[i].IsShip) defaultRefitUnit = catalog.Units[i].UnitId;
                }
                if (string.IsNullOrEmpty(defaultRefitUnit) && catalog.Units.Count > 0) defaultRefitUnit = catalog.Units[0].UnitId;
            }

            string defaultRoomPack = catalog != null && catalog.Stations.Count > 0 ? catalog.Stations[0].PackId : "neighborhood.ceres_freeport";
            string defaultRoomEntry = catalog != null && catalog.Stations.Count > 0 && catalog.Stations[0].Rooms.Count > 0 ? catalog.Stations[0].Rooms[0].Id : "room.c05_registry";

            var dirtyIds = new HashSet<string>(StringComparer.Ordinal);

            // Step 1: Per-quest structural, catalog ref, and UTF-8 prose repair
            for (int i = 0; i < working.Count; i++)
            {
                var q = working[i];
                int sf = RepairQuestIntegrity(q, catalog, resolvedPackId);
                if (sf > 0)
                {
                    result.StructuralFixes += sf;
                    dirtyIds.Add(q.EntryId);
                }

                if (string.IsNullOrWhiteSpace(q.Title))
                {
                    q.Title = q.EntryId;
                    result.StructuralFixes++;
                    dirtyIds.Add(q.EntryId);
                }

                if (q.Checkpoints.Count == 0)
                {
                    q.Checkpoints.Add(new StudioQuestCheckpoint
                    {
                        Id = "step_1",
                        Title = "Report in",
                        RoomPack = defaultRoomPack,
                        RoomEntry = defaultRoomEntry,
                        Instructions = "Check in at the station desk.",
                        Objective = new StudioQuestObjective
                        {
                            Kind = "contact",
                            Origin = "ceres",
                            Destination = "stickney",
                            Commodity = string.IsNullOrEmpty(defaultGoodId) ? "metals" : defaultGoodId,
                            Quantity = 1,
                            NpcPack = defaultRoomPack,
                            Npc = !string.IsNullOrEmpty(defaultNpcId) ? defaultNpcId : (!string.IsNullOrEmpty(q.Npc) ? q.Npc : "npc.oduya"),
                            Mode = "scan",
                        },
                    });
                    result.StructuralFixes++;
                    dirtyIds.Add(q.EntryId);
                }

                if (npcByEntry.Count > 0)
                {
                    if (!npcByEntry.ContainsKey(q.Npc ?? string.Empty) && defaultGiver != null)
                    {
                        q.Npc = defaultGiver.EntryId;
                        result.RefsRepaired++;
                        dirtyIds.Add(q.EntryId);
                    }
                    if (!string.IsNullOrWhiteSpace(q.TurnInNpc) && !npcByEntry.ContainsKey(q.TurnInNpc.Trim()))
                    {
                        q.TurnInNpc = string.Empty;
                        q.TurnInDestination = string.Empty;
                        result.RefsRepaired++;
                        dirtyIds.Add(q.EntryId);
                    }
                }

                for (int c = 0; c < q.Checkpoints.Count; c++)
                {
                    var cp = q.Checkpoints[c];
                    var obj = cp.Objective;
                    if (obj != null)
                    {
                        string k = obj.Kind ?? string.Empty;
                        if ((k == "contact" || k == "passenger" || k == "paid_passage") &&
                            npcByEntry.Count > 0 && !npcByEntry.ContainsKey(obj.Npc ?? string.Empty) && !string.IsNullOrEmpty(defaultNpcId))
                        {
                            obj.Npc = defaultNpcId;
                            result.RefsRepaired++;
                            dirtyIds.Add(q.EntryId);
                        }
                        if ((k == "trade" || k == "market_purchase" || k == "market_sale" || k == "surface_mine") &&
                            goodIds.Count > 0 && !goodIds.Contains(obj.Commodity ?? string.Empty) && !string.IsNullOrEmpty(defaultGoodId))
                        {
                            obj.Commodity = defaultGoodId;
                            result.RefsRepaired++;
                            dirtyIds.Add(q.EntryId);
                        }
                        if (k == "ship_refit" && unitIds.Count > 0 &&
                            (string.IsNullOrWhiteSpace(obj.Unit) || !unitIds.Contains(obj.Unit.Trim())) && !string.IsNullOrEmpty(defaultRefitUnit))
                        {
                            obj.Unit = defaultRefitUnit;
                            result.RefsRepaired++;
                            dirtyIds.Add(q.EntryId);
                        }
                    }
                    if (TryTruncateUtf8(cp.Instructions, TacSimContentStudioModel.MaxQuestInstructionsBytes, out string trInst))
                    {
                        cp.Instructions = trInst;
                        result.ProseClamped++;
                        dirtyIds.Add(q.EntryId);
                    }
                }

                if (TryTruncateUtf8(q.Title, TacSimContentStudioModel.MaxQuestTitleBytes, out string trTitle))
                {
                    q.Title = trTitle;
                    result.ProseClamped++;
                    dirtyIds.Add(q.EntryId);
                }
                if (TryTruncateUtf8(q.Introduction, TacSimContentStudioModel.MaxQuestIntroBytes, out string trIntro))
                {
                    q.Introduction = trIntro;
                    result.ProseClamped++;
                    dirtyIds.Add(q.EntryId);
                }
                if (TryTruncateUtf8(q.Completion, TacSimContentStudioModel.MaxQuestCompletionBytes, out string trComp))
                {
                    q.Completion = trComp;
                    result.ProseClamped++;
                    dirtyIds.Add(q.EntryId);
                }
                if (!string.IsNullOrEmpty(q.RewardSummary) &&
                    TryTruncateUtf8(q.RewardSummary, TacSimContentStudioModel.MaxQuestRewardSummaryBytes, out string trRew))
                {
                    q.RewardSummary = trRew;
                    result.ProseClamped++;
                    dirtyIds.Add(q.EntryId);
                }
            }

            // Step 2a: Qualify bare prereqs & clear missing intra-pack prereqs
            var localQuestIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < working.Count; i++) localQuestIds.Add(working[i].EntryId);

            for (int i = 0; i < working.Count; i++)
            {
                var q = working[i];
                if (q.PrerequisiteKind != "completed") continue;
                string pre = (q.PrerequisiteQuest ?? string.Empty).Trim();
                int slashIdx = pre.IndexOf('/');
                if (slashIdx < 0)
                {
                    if (localQuestIds.Contains(pre) && !string.Equals(pre, q.EntryId, StringComparison.Ordinal) && !string.IsNullOrEmpty(resolvedPackId))
                    {
                        q.PrerequisiteQuest = resolvedPackId + "/" + pre;
                        result.PrereqsRepaired++;
                        dirtyIds.Add(q.EntryId);
                    }
                    else
                    {
                        q.PrerequisiteKind = "open";
                        q.PrerequisiteQuest = string.Empty;
                        result.PrereqsRepaired++;
                        dirtyIds.Add(q.EntryId);
                    }
                }
                else
                {
                    string prePack = pre.Substring(0, slashIdx).Trim();
                    string preEntry = pre.Substring(slashIdx + 1).Trim();
                    bool isMissingIntra =
                        string.IsNullOrEmpty(prePack) ||
                        string.IsNullOrEmpty(preEntry) ||
                        (!string.IsNullOrEmpty(resolvedPackId) && string.Equals(prePack, resolvedPackId, StringComparison.Ordinal) && !localQuestIds.Contains(preEntry));
                    if (isMissingIntra)
                    {
                        q.PrerequisiteKind = "open";
                        q.PrerequisiteQuest = string.Empty;
                        result.PrereqsRepaired++;
                        dirtyIds.Add(q.EntryId);
                    }
                }
            }

            // Step 2b: Deterministic multi-hop prerequisite cycle breaking
            for (int guard = 0; guard < working.Count + 1; guard++)
            {
                var parentMap = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 0; i < working.Count; i++)
                {
                    var q = working[i];
                    if (q.PrerequisiteKind != "completed") continue;
                    string pre = (q.PrerequisiteQuest ?? string.Empty).Trim();
                    int slashIdx = pre.IndexOf('/');
                    string prePack = slashIdx >= 0 ? pre.Substring(0, slashIdx) : string.Empty;
                    string preEntry = slashIdx >= 0 ? pre.Substring(slashIdx + 1) : pre;
                    string localTarget = string.Empty;
                    if (slashIdx < 0) localTarget = pre;
                    else if (!string.IsNullOrEmpty(resolvedPackId) && string.Equals(prePack, resolvedPackId, StringComparison.Ordinal)) localTarget = preEntry;
                    else if (string.IsNullOrEmpty(resolvedPackId) && localQuestIds.Contains(preEntry)) localTarget = preEntry;
                    if (!string.IsNullOrEmpty(localTarget) && localQuestIds.Contains(localTarget))
                        parentMap[q.EntryId] = localTarget;
                }

                string victimId = string.Empty;
                for (int i = 0; i < working.Count; i++)
                {
                    string startId = working[i].EntryId;
                    if (!parentMap.ContainsKey(startId)) continue;
                    var pathIndex = new Dictionary<string, int>(StringComparer.Ordinal);
                    var path = new List<string>();
                    string cur = startId;
                    while (!string.IsNullOrEmpty(cur) && !pathIndex.ContainsKey(cur))
                    {
                        pathIndex[cur] = path.Count;
                        path.Add(cur);
                        parentMap.TryGetValue(cur, out cur);
                    }
                    if (!string.IsNullOrEmpty(cur) && pathIndex.TryGetValue(cur, out int cycleStart))
                    {
                        var members = path.GetRange(cycleStart, path.Count - cycleStart);
                        if (members.Count >= 2)
                        {
                            members.Sort(StringComparer.Ordinal);
                            victimId = members[members.Count - 1];
                            break;
                        }
                    }
                }
                if (string.IsNullOrEmpty(victimId)) break;
                StudioQuestModel victim = null;
                for (int i = 0; i < working.Count; i++)
                    if (string.Equals(working[i].EntryId, victimId, StringComparison.Ordinal)) { victim = working[i]; break; }
                if (victim == null) break;
                victim.PrerequisiteKind = "open";
                victim.PrerequisiteQuest = string.Empty;
                result.CyclesBroken++;
                dirtyIds.Add(victim.EntryId);
            }

            // Step 3: Rebalance over-cap quest givers across available catalog NPCs
            if (catalog != null && catalog.Npcs != null && catalog.Npcs.Count > 1)
            {
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < working.Count; i++)
                {
                    string g = working[i].Npc ?? string.Empty;
                    counts.TryGetValue(g, out int c);
                    counts[g] = c + 1;
                }
                var questNpcs = new List<string>();
                for (int i = 0; i < catalog.Npcs.Count; i++)
                    if (catalog.Npcs[i].Interfaces.Contains("quest")) questNpcs.Add(catalog.Npcs[i].EntryId);
                var pool = new List<string>();
                if (questNpcs.Count >= 2) pool.AddRange(questNpcs);
                else for (int i = 0; i < catalog.Npcs.Count; i++) pool.Add(catalog.Npcs[i].EntryId);
                pool.Sort(StringComparer.Ordinal);

                for (int i = 0; i < working.Count; i++)
                {
                    var q = working[i];
                    string curGiver = q.Npc ?? string.Empty;
                    counts.TryGetValue(curGiver, out int curCnt);
                    if (curCnt <= TacSimContentStudioModel.MaxQuestsPerNpc) continue;
                    string bestCand = string.Empty;
                    int bestCnt = TacSimContentStudioModel.MaxQuestsPerNpc;
                    for (int p = 0; p < pool.Count; p++)
                    {
                        counts.TryGetValue(pool[p], out int c);
                        if (c < bestCnt) { bestCnt = c; bestCand = pool[p]; }
                    }
                    if (!string.IsNullOrEmpty(bestCand) && !string.Equals(bestCand, curGiver, StringComparison.Ordinal))
                    {
                        counts[curGiver] = curCnt - 1;
                        counts[bestCand] = bestCnt + 1;
                        q.Npc = bestCand;
                        result.GiversRebalanced++;
                        dirtyIds.Add(q.EntryId);
                    }
                }
            }

            var current = doc.Clone();
            for (int i = 0; i < working.Count; i++)
            {
                if (dirtyIds.Contains(working[i].EntryId))
                    current = TacSimContentStudioModel.ApplyQuestModelToDoc(current, working[i]);
            }

            result.QuestsTouched = dirtyIds.Count;
            result.TotalFixes =
                result.StructuralFixes +
                result.RefsRepaired +
                result.ProseClamped +
                result.PrereqsRepaired +
                result.CyclesBroken +
                result.GiversRebalanced;
            result.Healed = result.TotalFixes > 0;
            if (!result.Healed) return doc;

            var after = AnalyzeCampaignReadiness(working, catalog, resolvedPackId);
            result.ScoreAfter = after.CampaignReadinessScore;
            result.Summary = $"Healed quest pack across {result.QuestsTouched} quest(s) ({result.TotalFixes} fix(es): cycles -{result.CyclesBroken}, prereqs {result.PrereqsRepaired}, refs {result.RefsRepaired}, struct {result.StructuralFixes}, prose {result.ProseClamped}; score {result.ScoreBefore}% -> {result.ScoreAfter}%).";
            return current;
        }
    }
}
