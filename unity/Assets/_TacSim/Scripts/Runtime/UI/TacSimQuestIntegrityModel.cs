// Pure C# parity Quest Pack Integrity Auditor, Choice-Group Branch Validator,
// Observation Detail & Trade Commodity Checker (parity with web
// quest-integrity-audit.ts, Content Studio PR 37).
using System;
using System.Collections.Generic;
using System.Text;

namespace TacSim.UI
{
    public sealed class StudioQuestIntegrityFinding
    {
        public bool IsError;
        public string Code = string.Empty;
        public string QuestId = string.Empty;
        public string CheckpointId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioQuestIntegrityReport
    {
        public int PackScore = 100;
        public int QuestCount;
        public int ErrorCount;
        public int WarningCount;
        public readonly List<StudioQuestIntegrityFinding> Findings = new List<StudioQuestIntegrityFinding>();
    }

    public static class TacSimQuestIntegrityModel
    {
        public static StudioQuestIntegrityReport AuditPack(
            IReadOnlyList<StudioQuestModel> quests,
            ContentStudioCatalog catalog)
        {
            var rep = new StudioQuestIntegrityReport();
            if (quests == null) return rep;
            rep.QuestCount = quests.Count;

            var npcByEntry = new Dictionary<string, StudioNpcCatalogEntry>(StringComparer.Ordinal);
            var stationByPack = new Dictionary<string, StudioStationEntry>(StringComparer.Ordinal);
            var goodIds = new HashSet<string>(StringComparer.Ordinal);

            if (catalog != null)
            {
                for (int i = 0; i < catalog.Npcs.Count; i++) npcByEntry[catalog.Npcs[i].EntryId] = catalog.Npcs[i];
                for (int i = 0; i < catalog.Stations.Count; i++) stationByPack[catalog.Stations[i].PackId] = catalog.Stations[i];
                for (int i = 0; i < catalog.Goods.Count; i++) goodIds.Add(catalog.Goods[i].Id);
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
                }

                if (Encoding.UTF8.GetByteCount(q.Title ?? string.Empty) > 80)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "TITLE_TOO_LONG", QuestId = q.EntryId, Message = "Title exceeds 80 bytes." });
                if (Encoding.UTF8.GetByteCount(q.Introduction ?? string.Empty) > 600)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "INTRO_TOO_LONG", QuestId = q.EntryId, Message = "Introduction exceeds 600 bytes." });
                if (Encoding.UTF8.GetByteCount(q.Completion ?? string.Empty) > 600)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "COMPLETION_TOO_LONG", QuestId = q.EntryId, Message = "Completion exceeds 600 bytes." });

                if (npcByEntry.Count > 0)
                {
                    if (!npcByEntry.TryGetValue(q.Npc, out var giver))
                        rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "MISSING_GIVER_NPC", QuestId = q.EntryId, Message = $"Quest giver '{q.Npc}' not found in catalog." });
                    else if (!giver.Interfaces.Contains("quest"))
                        rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = false, Code = "GIVER_MISSING_QUEST_INTERFACE", QuestId = q.EntryId, Message = $"Giver '{giver.Name}' lacks 'quest' interface." });
                }

                if (q.Checkpoints.Count == 0)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "NO_CHECKPOINTS", QuestId = q.EntryId, Message = $"Quest '{q.Title}' has 0 checkpoints." });

                for (int ci = 0; ci < q.Checkpoints.Count; ci++)
                {
                    var cp = q.Checkpoints[ci];
                    if (Encoding.UTF8.GetByteCount(cp.Instructions ?? string.Empty) > 500)
                        rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "INSTRUCTIONS_TOO_LONG", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Checkpoint '{cp.Id}' instructions exceed 500 bytes." });

                    if (stationByPack.Count > 0)
                    {
                        if (!stationByPack.TryGetValue(cp.RoomPack, out var st))
                        {
                            rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = false, Code = "UNKNOWN_STATION_PACK", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Checkpoint '{cp.Id}' targets unknown station '{cp.RoomPack}'." });
                        }
                        else
                        {
                            StudioRoomEntry rm = null;
                            for (int ri = 0; ri < st.Rooms.Count; ri++)
                                if (string.Equals(st.Rooms[ri].Id, cp.RoomEntry, StringComparison.Ordinal)) { rm = st.Rooms[ri]; break; }
                            if (rm == null)
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "BROKEN_CHECKPOINT_ROOM", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Checkpoint '{cp.Id}' references missing room '{cp.RoomEntry}'." });
                            else if (cp.Objective != null && cp.Objective.Kind == "observation" && !string.IsNullOrWhiteSpace(cp.Detail) && rm.Details.Count > 0 && !rm.Details.Contains(cp.Detail.Trim()))
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = false, Code = "MISSING_OBSERVATION_DETAIL", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Detail '{cp.Detail}' is not on room '{rm.Name}'." });
                        }
                    }

                    if (cp.Objective != null)
                    {
                        if (cp.Objective.Kind == "contact" && npcByEntry.Count > 0 && !npcByEntry.ContainsKey(cp.Objective.Npc))
                            rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "MISSING_CONTACT_NPC", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Contact objective references missing NPC '{cp.Objective.Npc}'." });
                        if (cp.Objective.Kind == "trade")
                        {
                            if (goodIds.Count > 0 && !goodIds.Contains(cp.Objective.Commodity))
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "UNKNOWN_TRADE_COMMODITY", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Trade objective references unknown commodity '{cp.Objective.Commodity}'." });
                            if (cp.Objective.Quantity <= 0)
                                rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "INVALID_TRADE_QTY", QuestId = q.EntryId, CheckpointId = cp.Id, Message = $"Trade objective on '{cp.Id}' requires positive quantity." });
                        }
                    }
                }
            }

            foreach (var kv in giverCounts)
                if (kv.Value > 8)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "GIVER_OVER_CAP", Message = $"Giver '{kv.Key}' carries {kv.Value} quests (limit 8)." });

            foreach (var kv in choiceGroups)
            {
                var distinct = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < kv.Value.Count; i++) distinct.Add(kv.Value[i].path);
                if (kv.Value.Count < 2)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = false, Code = "SINGLE_BRANCH_CHOICE_GROUP", QuestId = kv.Value[0].questId, Message = $"Choice group '{kv.Key}' only has 1 branch." });
                else if (distinct.Count < kv.Value.Count)
                    rep.Findings.Add(new StudioQuestIntegrityFinding { IsError = true, Code = "DUPLICATE_CHOICE_PATH", QuestId = kv.Value[0].questId, Message = $"Choice group '{kv.Key}' has duplicate choice_path labels." });
            }

            for (int i = 0; i < rep.Findings.Count; i++)
                if (rep.Findings[i].IsError) rep.ErrorCount++; else rep.WarningCount++;
            rep.PackScore = Math.Max(0, Math.Min(100, 100 - rep.ErrorCount * 15 - rep.WarningCount * 6));
            return rep;
        }
    }
}
