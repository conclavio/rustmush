// Quest pack audit: choice groups, room details, commodity links, and the mends for the few
// faults that have one right answer. In parity with web quest-integrity-audit.ts.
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

                foreach (string pre in PrerequisiteQuests(q))
                {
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
                            else if (q.PrerequisiteKind == "completed" && !string.IsNullOrEmpty(localTarget) && localQuestIds.Contains(localTarget))
                                localPrereqParent[q.EntryId] = localTarget;
                        }
                    }
                }

                if (npcByEntry.Count > 0)
                {
                    if (!npcByEntry.TryGetValue(q.Npc, out var giver))
                        rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "MISSING_GIVER_NPC", QuestId = q.EntryId, Message = $"Quest giver '{q.Npc}' not found in catalog." });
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
                            else if (objKind == "observation" && !string.IsNullOrWhiteSpace(cp.Detail) && rm.Details.Count > 0 && !rm.Details.Exists(d => FoldDetailKeyword(d) == FoldDetailKeyword(cp.Detail)))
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
                        if (objKind == "works_order")
                        {
                            if (!World.TacSimReference.RecipesOf("works").Exists(recipe => recipe.Id == cp.Objective.Recipe))
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "UNKNOWN_WORKS_RECIPE", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Works order objective references unknown recipe '{cp.Objective.Recipe}'." });
                            if (cp.Objective.Runs <= 0)
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "INVALID_WORKS_RUNS", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Works order objective on '{cp.Id}' requires a positive number of runs." });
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

        /// <summary>Fold a room-detail word the way the game does before it looks one up (`fold_detail_keyword`).</summary>
        public static string FoldDetailKeyword(string keyword)
        {
            var sb = new StringBuilder();
            char last = 'x';
            foreach (char c in (keyword ?? string.Empty).Trim())
            {
                if (c != ' ') sb.Append(c >= 'A' && c <= 'Z' ? (char)(c + 32) : c);
                else if (last != ' ') sb.Append('_');
                last = c;
            }
            return sb.ToString();
        }

        /// <summary>The quests that the prerequisite of a quest names. An empty name is one that is missing.</summary>
        private static string[] PrerequisiteQuests(StudioQuestModel quest) =>
            quest.PrerequisiteKind == "open" || quest.PrerequisiteKind == "paid_passage"
                ? Array.Empty<string>()
                : Array.ConvertAll((quest.PrerequisiteQuest ?? string.Empty).Split(','), name => name.Trim());

        /// <summary>
        /// Mend the faults in one quest that the server refuses and that have one right answer:
        /// a blank or repeated checkpoint id, a prerequisite in this pack without its pack id,
        /// or a turn-in destination with no turn-in person.
        /// Every other finding needs the author. Without write, only count them.
        /// </summary>
        public static int RepairQuestIntegrity(StudioQuestModel quest, string packId, ISet<string> localQuestIds, bool write = true)
        {
            int fixedCount = 0;
            string pack = (packId ?? string.Empty).Trim();
            string pre = (quest.PrerequisiteQuest ?? string.Empty).Trim();
            if (quest.PrerequisiteKind == "completed" && pack.Length > 0 && pre != quest.EntryId && localQuestIds.Contains(pre))
            {
                if (write) quest.PrerequisiteQuest = $"{pack}/{pre}";
                fixedCount++;
            }
            if (!string.IsNullOrWhiteSpace(quest.TurnInDestination) && string.IsNullOrWhiteSpace(quest.TurnInNpc))
            {
                if (write) quest.TurnInDestination = string.Empty;
                fixedCount++;
            }

            // Keep every id that is already good, so a new id never takes one of them.
            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < quest.Checkpoints.Count; i++) usedIds.Add((quest.Checkpoints[i].Id ?? string.Empty).Trim());
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < quest.Checkpoints.Count; i++)
            {
                var cp = quest.Checkpoints[i];
                string id = (cp.Id ?? string.Empty).Trim();
                if (id.Length == 0 || seenIds.Contains(id))
                {
                    string baseId = id.Length > 0 ? id : $"step_{i + 1}";
                    string unique = baseId;
                    for (int suffix = 2; !usedIds.Add(unique); suffix++) unique = $"{baseId}_{suffix}";
                    if (write) cp.Id = unique;
                    id = unique;
                    fixedCount++;
                }
                seenIds.Add(id);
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
            public bool NeedsHealing;
        }

        public sealed class StudioQuestPackHealResult
        {
            public bool Healed;
            public int QuestsTouched;
            public int TotalFixes;
            public int ScoreBefore = 100;
            public int ScoreAfter = 100;
            public string Summary = string.Empty;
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
            var localQuestIds = LocalIds(quests);
            for (int i = 0; quests != null && i < quests.Count; i++)
                rep.NeedsHealing |= RepairQuestIntegrity(quests[i], packId, localQuestIds, write: false) > 0;
            return rep;
        }

        private static HashSet<string> LocalIds(IReadOnlyList<StudioQuestModel> quests)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; quests != null && i < quests.Count; i++) ids.Add(quests[i].EntryId);
            return ids;
        }

        /// <summary>
        /// Mend every quest of a pack with RepairQuestIntegrity. The pack comes back
        /// unchanged when it has none of those faults.
        /// </summary>
        public static JsonNode HealPackIntegrity(
            JsonNode doc,
            ContentStudioCatalog catalog,
            string packId,
            out StudioQuestPackHealResult result)
        {
            var manifest = doc != null && doc.IsObject ? doc["manifest"] : JsonNode.Null;
            string resolvedPackId = !string.IsNullOrWhiteSpace(packId) ? packId.Trim() : manifest.Str("id", string.Empty).Trim();
            var quests = TacSimContentStudioModel.ExtractQuestModels(doc);
            int scoreBefore = AnalyzeCampaignReadiness(quests, catalog, resolvedPackId).CampaignReadinessScore;
            result = new StudioQuestPackHealResult
            {
                ScoreBefore = scoreBefore,
                ScoreAfter = scoreBefore,
                Summary = "No fault here has an automatic mend.",
            };

            var localQuestIds = LocalIds(quests);
            var asRead = TacSimContentStudioModel.ExtractQuestModels(doc);
            var nextDoc = doc != null ? doc.Clone() : JsonNode.Null;
            for (int i = 0; i < quests.Count; i++)
            {
                int fixedCount = RepairQuestIntegrity(quests[i], resolvedPackId, localQuestIds);
                if (fixedCount == 0) continue;
                // Only the mended fields are written. The editor's own write fills in and drops others.
                var mended = quests[i];
                var def = nextDoc["entries"][mended.EntryId]["def"];
                if (mended.PrerequisiteQuest != asRead[i].PrerequisiteQuest)
                    def["prerequisite"]["completed"]["quest"] = JsonNode.FromString(mended.PrerequisiteQuest);
                if (mended.TurnInDestination != asRead[i].TurnInDestination) def.RemoveKey("turn_in_destination");
                var checkpoints = def["checkpoints"].AsArray();
                int at = 0;
                for (int c = 0; checkpoints != null && c < checkpoints.Count; c++)
                {
                    if (!checkpoints[c].IsObject) continue;
                    if (mended.Checkpoints[at].Id != asRead[i].Checkpoints[at].Id)
                        checkpoints[c]["id"] = JsonNode.FromString(mended.Checkpoints[at].Id);
                    at++;
                }
                result.QuestsTouched++;
                result.TotalFixes += fixedCount;
            }
            if (result.TotalFixes == 0) return doc;

            result.Healed = true;
            result.ScoreAfter = AnalyzeCampaignReadiness(TacSimContentStudioModel.ExtractQuestModels(nextDoc), catalog, resolvedPackId).CampaignReadinessScore;
            result.Summary = $"Mended {result.TotalFixes} fault(s) in {result.QuestsTouched} quest(s).";
            return nextDoc;
        }

        // =========================================================================
        // Multi-Pack Catalog Quest Suite & Port Coverage Auditor (PR 258 / Engine #140)
        // =========================================================================

        public sealed class StudioQuestSuitePackInput
        {
            public string PackId = string.Empty;
            public readonly List<StudioQuestModel> Quests = new List<StudioQuestModel>();
        }

        public sealed class StudioQuestSuiteCoverageFinding
        {
            public string Severity = "warning";
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioQuestSuitePortCoverageRow
        {
            public string PortId = string.Empty;
            public string Venue = string.Empty;
            public int QuestCount;
            public int GiverCount;
            public bool Covered;
        }

        public sealed class StudioQuestSuiteGiverCoverageRow
        {
            public string NpcId = string.Empty;
            public string Name = string.Empty;
            public int QuestCount;
            public int PackCount;
            public bool OverCap;
            public bool HasQuestInterface = true;
        }

        public sealed class StudioCatalogQuestCoverageReport
        {
            public int PackCount;
            public int TotalQuests;
            public int TotalPortCount;
            public int CoveredPortCount;
            public int PortCoveragePct = 100;
            public int CoveredPillarCount;
            public readonly List<string> MissingPillars = new List<string>();
            public int CrossPackEdgeCount;
            public int MaxChainDepth;
            public int OverCapGiverCount;
            public int ErrorCount;
            public int WarningCount;
            public int Score = 100;
            public readonly List<StudioQuestSuitePortCoverageRow> PortRows = new List<StudioQuestSuitePortCoverageRow>();
            public readonly List<StudioQuestSuiteGiverCoverageRow> GiverRows = new List<StudioQuestSuiteGiverCoverageRow>();
            public readonly List<StudioQuestSuiteCoverageFinding> Findings = new List<StudioQuestSuiteCoverageFinding>();
            public string Summary = string.Empty;
            public string MarkdownReport = string.Empty;
        }

        private static readonly string[] QuestActivityPillarOrder = new[]
        {
            "onboarding",
            "trade",
            "field_industry",
            "survey",
        };

        private static string ClassifyQuestObjectivePillar(string kind)
        {
            if (kind == "trade" || kind == "market_purchase" || kind == "market_sale" || kind == "passenger")
                return "trade";
            if (kind == "surface_mine" || kind == "works_order" || kind == "ship_refit" || kind == "prospecting_license" || kind == "rig_aboard")
                return "field_industry";
            if (kind == "survey_commission" || kind == "survey")
                return "survey";
            return "onboarding";
        }

        private static int RoundPctAwayQuest(int num, int den)
        {
            if (den <= 0) return 100;
            return (int)Math.Floor((num * 100.0) / den + 0.5);
        }

        private sealed class FlattenedSuiteQuest
        {
            public string PackId;
            public string QualifiedId;
            public StudioQuestModel Quest;
        }

        public static StudioCatalogQuestCoverageReport AuditCatalogQuestCoverage(
            IReadOnlyList<StudioQuestSuitePackInput> packs,
            ContentStudioCatalog catalog)
        {
            var sortedPacks = new List<StudioQuestSuitePackInput>();
            if (packs != null)
            {
                for (int i = 0; i < packs.Count; i++)
                    if (packs[i] != null) sortedPacks.Add(packs[i]);
            }
            sortedPacks.Sort((a, b) => string.CompareOrdinal((a.PackId ?? string.Empty).Trim(), (b.PackId ?? string.Empty).Trim()));

            var entries = new List<FlattenedSuiteQuest>();
            var packIdsPresent = new HashSet<string>(StringComparer.Ordinal);
            var allQualifiedIds = new HashSet<string>(StringComparer.Ordinal);

            for (int pi = 0; pi < sortedPacks.Count; pi++)
            {
                var p = sortedPacks[pi];
                string pid = (p.PackId ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(pid)) packIdsPresent.Add(pid);
                var qs = new List<StudioQuestModel>(p.Quests);
                qs.Sort((a, b) => string.CompareOrdinal(a.EntryId ?? string.Empty, b.EntryId ?? string.Empty));
                for (int qi = 0; qi < qs.Count; qi++)
                {
                    var q = qs[qi];
                    string eid = q.EntryId ?? string.Empty;
                    string qid = string.IsNullOrEmpty(pid) ? eid : pid + "/" + eid;
                    entries.Add(new FlattenedSuiteQuest { PackId = pid, QualifiedId = qid, Quest = q });
                    allQualifiedIds.Add(qid);
                }
            }

            var npcMap = new Dictionary<string, (string name, bool hasQuestInterface)>(StringComparer.Ordinal);
            if (catalog != null && catalog.Npcs != null)
            {
                for (int i = 0; i < catalog.Npcs.Count; i++)
                {
                    var n = catalog.Npcs[i];
                    npcMap[n.EntryId] = (
                        string.IsNullOrEmpty(n.Name) ? n.EntryId : n.Name,
                        n.Interfaces != null && n.Interfaces.Contains("quest"));
                }
            }

            var catalogPorts = new List<StudioPortEntry>();
            if (catalog != null && catalog.Ports != null)
            {
                catalogPorts.AddRange(catalog.Ports);
                catalogPorts.Sort((a, b) => string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty));
            }

            var portQuestSets = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var portGiverSets = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < catalogPorts.Count; i++)
            {
                portQuestSets[catalogPorts[i].Id] = new HashSet<string>(StringComparer.Ordinal);
                portGiverSets[catalogPorts[i].Id] = new HashSet<string>(StringComparer.Ordinal);
            }

            void TouchPortToken(string tok, string qualifiedId, string giverId)
            {
                string norm = (tok ?? string.Empty).Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(norm)) return;
                for (int i = 0; i < catalogPorts.Count; i++)
                {
                    var p = catalogPorts[i];
                    string pidLow = (p.Id ?? string.Empty).Trim().ToLowerInvariant();
                    string locLow = (p.Location ?? string.Empty).Trim().ToLowerInvariant();
                    if (norm == pidLow || (locLow.Length > 0 && norm == locLow))
                    {
                        portQuestSets[p.Id].Add(qualifiedId);
                        if (!string.IsNullOrEmpty(giverId)) portGiverSets[p.Id].Add(giverId);
                    }
                }
            }

            void TouchPortArea(string area, string qualifiedId, string giverId)
            {
                string norm = (area ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(norm)) return;
                for (int i = 0; i < catalogPorts.Count; i++)
                {
                    var p = catalogPorts[i];
                    if ((p.Area ?? string.Empty).Trim() == norm)
                    {
                        portQuestSets[p.Id].Add(qualifiedId);
                        if (!string.IsNullOrEmpty(giverId)) portGiverSets[p.Id].Add(giverId);
                    }
                }
            }

            var giverCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var giverPacks = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var entryIdPacks = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var titleOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var pillarCounts = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["onboarding"] = 0,
                ["trade"] = 0,
                ["field_industry"] = 0,
                ["survey"] = 0,
            };

            for (int ei = 0; ei < entries.Count; ei++)
            {
                var e = entries[ei];
                var q = e.Quest;
                string giverId = (q.Npc ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(giverId))
                {
                    giverCounts.TryGetValue(giverId, out int gc);
                    giverCounts[giverId] = gc + 1;
                    if (!giverPacks.TryGetValue(giverId, out var gp))
                    {
                        gp = new HashSet<string>(StringComparer.Ordinal);
                        giverPacks[giverId] = gp;
                    }
                    gp.Add(e.PackId);
                }

                string eid = q.EntryId ?? string.Empty;
                if (!entryIdPacks.TryGetValue(eid, out var ep))
                {
                    ep = new HashSet<string>(StringComparer.Ordinal);
                    entryIdPacks[eid] = ep;
                }
                ep.Add(e.PackId);

                string normTitle = (q.Title ?? string.Empty).Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(normTitle))
                {
                    if (!titleOwners.TryGetValue(normTitle, out var list))
                    {
                        list = new List<string>();
                        titleOwners[normTitle] = list;
                    }
                    list.Add(e.QualifiedId);
                }

                TouchPortToken(q.Destination, e.QualifiedId, giverId);
                TouchPortToken(q.TurnInDestination, e.QualifiedId, giverId);

                for (int ci = 0; ci < q.Checkpoints.Count; ci++)
                {
                    var cp = q.Checkpoints[ci];
                    string kind = cp.Objective != null && !string.IsNullOrEmpty(cp.Objective.Kind)
                        ? cp.Objective.Kind
                        : "observation";
                    string pillar = ClassifyQuestObjectivePillar(kind);
                    pillarCounts[pillar] = pillarCounts[pillar] + 1;
                    TouchPortArea(cp.RoomPack, e.QualifiedId, giverId);
                    if (kind == "trade" || kind == "passenger" || kind == "paid_passage")
                    {
                        TouchPortToken(cp.Objective?.Origin, e.QualifiedId, giverId);
                        TouchPortToken(cp.Objective?.Destination, e.QualifiedId, giverId);
                    }
                    else if (kind == "market_purchase" || kind == "market_sale" || kind == "works_order")
                    {
                        TouchPortToken(cp.Objective?.Market, e.QualifiedId, giverId);
                    }
                    else if (kind == "ship_refit")
                    {
                        TouchPortToken(cp.Objective?.Destination, e.QualifiedId, giverId);
                    }
                }
            }

            var rep = new StudioCatalogQuestCoverageReport
            {
                PackCount = sortedPacks.Count,
                TotalQuests = entries.Count,
            };

            if (entries.Count == 0)
            {
                rep.Findings.Add(new StudioQuestSuiteCoverageFinding
                {
                    Severity = "error",
                    Code = "EMPTY_QUEST_SUITE",
                    TargetId = "suite",
                    Message = "No quests authored across loaded suite packs.",
                });
            }

            var parentMap = new Dictionary<string, string>(StringComparer.Ordinal);
            int crossPackEdgeCount = 0;

            for (int ei = 0; ei < entries.Count; ei++)
            {
                var e = entries[ei];
                var q = e.Quest;
                if (!string.Equals(q.PrerequisiteKind, "completed", StringComparison.Ordinal)) continue;
                string pre = (q.PrerequisiteQuest ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(pre)) continue;
                int slashIdx = pre.IndexOf('/');
                string prePack = slashIdx >= 0 ? pre.Substring(0, slashIdx).Trim() : e.PackId;
                string preEntry = slashIdx >= 0 ? pre.Substring(slashIdx + 1).Trim() : pre;
                string targetKey = string.IsNullOrEmpty(prePack) ? preEntry : prePack + "/" + preEntry;
                if (allQualifiedIds.Contains(targetKey))
                {
                    parentMap[e.QualifiedId] = targetKey;
                    if (!string.Equals(prePack, e.PackId, StringComparison.Ordinal))
                        crossPackEdgeCount++;
                }
                else if (string.IsNullOrEmpty(prePack) || packIdsPresent.Contains(prePack))
                {
                    rep.Findings.Add(new StudioQuestSuiteCoverageFinding
                    {
                        Severity = "error",
                        Code = "BROKEN_SUITE_PREREQUISITE",
                        TargetId = e.QualifiedId,
                        Message = $"Quest '{e.QualifiedId}' requires missing suite prerequisite '{targetKey}'.",
                    });
                }
            }
            rep.CrossPackEdgeCount = crossPackEdgeCount;

            var sortedQualifiedIds = new List<string>(entries.Count);
            for (int i = 0; i < entries.Count; i++) sortedQualifiedIds.Add(entries[i].QualifiedId);
            sortedQualifiedIds.Sort(StringComparer.Ordinal);

            var seenCycleSigs = new HashSet<string>(StringComparer.Ordinal);
            var cycleNodes = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < sortedQualifiedIds.Count; i++)
            {
                string startId = sortedQualifiedIds[i];
                if (!parentMap.ContainsKey(startId)) continue;
                var pathIdx = new Dictionary<string, int>(StringComparer.Ordinal);
                var path = new List<string>();
                string cur = startId;
                while (!string.IsNullOrEmpty(cur) && !pathIdx.ContainsKey(cur))
                {
                    pathIdx[cur] = path.Count;
                    path.Add(cur);
                    cur = parentMap.TryGetValue(cur, out string nxt) ? nxt : null;
                }
                if (!string.IsNullOrEmpty(cur) && pathIdx.TryGetValue(cur, out int startIdx))
                {
                    var cycle = path.GetRange(startIdx, path.Count - startIdx);
                    for (int c = 0; c < cycle.Count; c++) cycleNodes.Add(cycle[c]);
                    var sortedCycle = new List<string>(cycle);
                    sortedCycle.Sort(StringComparer.Ordinal);
                    string sig = string.Join(" -> ", sortedCycle);
                    if (seenCycleSigs.Add(sig))
                    {
                        rep.Findings.Add(new StudioQuestSuiteCoverageFinding
                        {
                            Severity = "error",
                            Code = "SUITE_PREREQ_CYCLE",
                            TargetId = sortedCycle.Count > 0 ? sortedCycle[0] : startId,
                            Message = $"Prerequisite cycle detected across quest suite: {sig}.",
                        });
                    }
                }
            }

            var depthMemo = new Dictionary<string, int>(StringComparer.Ordinal);
            int ComputeDepth(string id, HashSet<string> stack)
            {
                if (cycleNodes.Contains(id) || stack.Contains(id)) return 0;
                if (depthMemo.TryGetValue(id, out int cached)) return cached;
                if (!parentMap.TryGetValue(id, out string parent))
                {
                    depthMemo[id] = 1;
                    return 1;
                }
                if (cycleNodes.Contains(parent))
                {
                    depthMemo[id] = 0;
                    return 0;
                }
                stack.Add(id);
                int pd = ComputeDepth(parent, stack);
                stack.Remove(id);
                int d = pd > 0 ? pd + 1 : 0;
                depthMemo[id] = d;
                return d;
            }

            int maxChainDepth = 0;
            for (int i = 0; i < sortedQualifiedIds.Count; i++)
            {
                int d = ComputeDepth(sortedQualifiedIds[i], new HashSet<string>(StringComparer.Ordinal));
                if (d > maxChainDepth) maxChainDepth = d;
            }
            rep.MaxChainDepth = maxChainDepth;

            // Global giver workload
            foreach (var kv in giverCounts)
            {
                bool hasMeta = npcMap.TryGetValue(kv.Key, out var meta);
                int pCount = giverPacks.TryGetValue(kv.Key, out var gp) ? gp.Count : 0;
                bool overCap = kv.Value > TacSimContentStudioModel.MaxQuestsPerNpc;
                rep.GiverRows.Add(new StudioQuestSuiteGiverCoverageRow
                {
                    NpcId = kv.Key,
                    Name = hasMeta ? meta.name : kv.Key,
                    QuestCount = kv.Value,
                    PackCount = pCount,
                    OverCap = overCap,
                    HasQuestInterface = !hasMeta || meta.hasQuestInterface,
                });
            }
            rep.GiverRows.Sort((a, b) =>
            {
                int cmp = b.QuestCount.CompareTo(a.QuestCount);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.NpcId, b.NpcId);
            });

            int overCapGiverCount = 0;
            for (int i = 0; i < rep.GiverRows.Count; i++)
            {
                var g = rep.GiverRows[i];
                if (g.OverCap)
                {
                    overCapGiverCount++;
                    rep.Findings.Add(new StudioQuestSuiteCoverageFinding
                    {
                        Severity = "error",
                        Code = "GLOBAL_GIVER_OVER_CAP",
                        TargetId = g.NpcId,
                        Message = $"Quest giver '{g.NpcId}' has {g.QuestCount} quest(s) across {g.PackCount} pack(s), exceeding cap {TacSimContentStudioModel.MaxQuestsPerNpc}.",
                    });
                }
                if (npcMap.Count > 0 && !npcMap.ContainsKey(g.NpcId))
                {
                    rep.Findings.Add(new StudioQuestSuiteCoverageFinding
                    {
                        Severity = "error",
                        Code = "UNKNOWN_QUEST_GIVER",
                        TargetId = g.NpcId,
                        Message = $"Quest giver '{g.NpcId}' is not defined in the catalog cast.",
                    });
                }
            }
            rep.OverCapGiverCount = overCapGiverCount;

            // Duplicate cross-pack entry IDs
            var sortedEntryIds = new List<string>(entryIdPacks.Keys);
            sortedEntryIds.Sort(StringComparer.Ordinal);
            for (int i = 0; i < sortedEntryIds.Count; i++)
            {
                string eid = sortedEntryIds[i];
                var pSet = entryIdPacks[eid];
                if (pSet.Count > 1)
                {
                    var pNames = new List<string>(pSet);
                    pNames.Sort(StringComparer.Ordinal);
                    rep.Findings.Add(new StudioQuestSuiteCoverageFinding
                    {
                        Severity = "warning",
                        Code = "DUPLICATE_CROSS_PACK_QUEST_ID",
                        TargetId = eid,
                        Message = $"Quest entry '{eid}' is duplicated across {pSet.Count} pack(s) ({string.Join(", ", pNames)}).",
                    });
                }
            }

            // Duplicate quest titles
            var sortedTitles = new List<string>(titleOwners.Keys);
            sortedTitles.Sort(StringComparer.Ordinal);
            for (int i = 0; i < sortedTitles.Count; i++)
            {
                string t = sortedTitles[i];
                var owners = titleOwners[t];
                if (owners.Count > 1)
                {
                    var sortedOwners = new List<string>(owners);
                    sortedOwners.Sort(StringComparer.Ordinal);
                    rep.Findings.Add(new StudioQuestSuiteCoverageFinding
                    {
                        Severity = "warning",
                        Code = "DUPLICATE_QUEST_TITLE",
                        TargetId = sortedOwners.Count > 0 ? sortedOwners[0] : t,
                        Message = $"Duplicate quest title shared by {sortedOwners.Count} quest(s): {string.Join(", ", sortedOwners)}.",
                    });
                }
            }

            // Port coverage rows (weakest-first)
            for (int i = 0; i < catalogPorts.Count; i++)
            {
                var p = catalogPorts[i];
                int qCnt = portQuestSets[p.Id].Count;
                int gCnt = portGiverSets[p.Id].Count;
                rep.PortRows.Add(new StudioQuestSuitePortCoverageRow
                {
                    PortId = p.Id,
                    Venue = string.IsNullOrEmpty(p.Venue) ? p.Id : p.Venue,
                    QuestCount = qCnt,
                    GiverCount = gCnt,
                    Covered = qCnt > 0,
                });
            }
            rep.PortRows.Sort((a, b) =>
            {
                int cmp = a.QuestCount.CompareTo(b.QuestCount);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.PortId, b.PortId);
            });

            int coveredPortCount = 0;
            for (int i = 0; i < rep.PortRows.Count; i++)
            {
                var pr = rep.PortRows[i];
                if (pr.Covered)
                {
                    coveredPortCount++;
                }
                else
                {
                    rep.Findings.Add(new StudioQuestSuiteCoverageFinding
                    {
                        Severity = "warning",
                        Code = "UNCOVERED_PORT_DESTINATION",
                        TargetId = pr.PortId,
                        Message = $"Port '{pr.PortId}' ({pr.Venue}) has zero quests referencing it.",
                    });
                }
            }

            // 4-Pillar gameplay activity coverage
            int coveredPillarCount = 0;
            for (int i = 0; i < QuestActivityPillarOrder.Length; i++)
            {
                string pillar = QuestActivityPillarOrder[i];
                if (pillarCounts[pillar] > 0)
                {
                    coveredPillarCount++;
                }
                else
                {
                    rep.MissingPillars.Add(pillar);
                    if (entries.Count > 0)
                    {
                        rep.Findings.Add(new StudioQuestSuiteCoverageFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_ACTIVITY_PILLAR",
                            TargetId = pillar,
                            Message = $"Activity pillar '{pillar}' has zero quest objectives across the suite.",
                        });
                    }
                }
            }
            rep.CoveredPillarCount = coveredPillarCount;

            int errCount = 0;
            int warnCount = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") errCount++;
                else warnCount++;
            }
            rep.ErrorCount = errCount;
            rep.WarningCount = warnCount;
            rep.Score = entries.Count == 0 ? 0 : Math.Max(0, Math.Min(100, 100 - errCount * 18 - warnCount * 6));
            rep.TotalPortCount = rep.PortRows.Count;
            rep.CoveredPortCount = coveredPortCount;
            rep.PortCoveragePct = RoundPctAwayQuest(coveredPortCount, rep.TotalPortCount);
            // The audit sees no other pack. A giver needs no `quest` interface: the server adds it (quest/content.rs).
            rep.Summary = $"Open and staged packs only. Quest suite advice score {rep.Score}% · {sortedPacks.Count} pack(s) · {entries.Count} quest(s) · {coveredPortCount}/{rep.TotalPortCount} ports ({rep.PortCoveragePct}%) · {coveredPillarCount}/4 pillars · depth {maxChainDepth} · {errCount}e/{warnCount}w";

            var md = new StringBuilder();
            md.Append("## Catalog Quest Suite & Port Coverage Report\n");
            md.Append('\n');
            md.Append("Open and staged packs only.\n\n");
            md.Append($"- **Advice score:** {rep.Score}% — {errCount} error(s), {warnCount} warning(s)\n");
            md.Append($"- **Suite:** {sortedPacks.Count} pack(s) · {entries.Count} quest(s) · {crossPackEdgeCount} cross-pack edge(s) · max chain depth {maxChainDepth}\n");
            md.Append($"- **Port Coverage:** {coveredPortCount}/{rep.TotalPortCount} ({rep.PortCoveragePct}%)\n");
            string pillarSuffix = rep.MissingPillars.Count > 0
                ? $" (missing: {string.Join(", ", rep.MissingPillars)})"
                : " (all covered)";
            md.Append($"- **Activity Pillars:** {coveredPillarCount}/4 covered{pillarSuffix}");

            if (rep.PortRows.Count > 0)
            {
                md.Append("\n\n### Port Quest Coverage\n\n| Port | Venue | Quests | Givers | Status |\n| :--- | :--- | :---: | :---: | :---: |");
                for (int i = 0; i < rep.PortRows.Count; i++)
                {
                    var pr = rep.PortRows[i];
                    md.Append($"\n| `{pr.PortId}` | {pr.Venue.Replace("|", "/")} | {pr.QuestCount} | {pr.GiverCount} | {(pr.Covered ? "Covered" : "Uncovered")} |");
                }
            }

            if (rep.GiverRows.Count > 0)
            {
                md.Append("\n\n### Global Quest Giver Workload\n\n| Giver | Name | Quests | Packs | Status |\n| :--- | :--- | :---: | :---: | :---: |");
                for (int i = 0; i < rep.GiverRows.Count; i++)
                {
                    var gr = rep.GiverRows[i];
                    md.Append($"\n| `{gr.NpcId}` | {gr.Name.Replace("|", "/")} | {gr.QuestCount}/{TacSimContentStudioModel.MaxQuestsPerNpc} | {gr.PackCount} | {(gr.OverCap ? "Over Cap" : "OK")} |");
                }
            }

            if (rep.Findings.Count > 0)
            {
                md.Append("\n\n### Findings\n");
                for (int i = 0; i < rep.Findings.Count; i++)
                {
                    var f = rep.Findings[i];
                    md.Append($"\n- **[{f.Severity.ToUpperInvariant()} / {f.Code}]** {f.Message}");
                }
            }

            rep.MarkdownReport = md.ToString();
            return rep;
        }
    }
}
