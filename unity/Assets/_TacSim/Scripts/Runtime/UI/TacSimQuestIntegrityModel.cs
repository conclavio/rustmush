// Pure C# parity Quest Pack Integrity Auditor, Choice-Group Branch Validator,
// Observation Detail & Trade Commodity Checker (parity with web
// quest-integrity-audit.ts, Content Studio PR 37).
using System;
using System.Collections.Generic;
using System.Text;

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
    }
}
