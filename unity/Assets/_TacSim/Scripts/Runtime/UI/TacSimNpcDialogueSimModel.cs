using System;
using System.Collections.Generic;
using System.Text;

namespace TacSim.UI
{
    public sealed class StudioNpcPromptPreview
    {
        public string AssembledPrompt = string.Empty;
        public int CharCount;
        public int EstimatedTokens;
        public int TierTokenCap;
        public bool OverBudget;
        public int AttachedLoreCount;
        public readonly List<string> MissingCommands = new List<string>();
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioNpcProbeResult
    {
        public string Query = string.Empty;
        public string Verdict = "fallback"; // "guardrail_refusal" | "grounded_fact" | "lore_recall" | "fallback"
        public readonly List<string> MatchedItems = new List<string>();
        public string SimulatedReply = string.Empty;
    }

    public sealed class StudioQuestPacingReport
    {
        public int CheckpointCount;
        public int DistinctStations;
        public int DistinctRooms;
        public double EstimatedMinutes;
        public readonly Dictionary<string, int> ObjectiveMix = new Dictionary<string, int>(StringComparer.Ordinal);
        public int PacingScore;
        public readonly List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Pure C# parity NPC Dialogue Prompt Assembler, Token Budget &amp; Interface Auditor,
    /// Deterministic Player Probe Simulator, and Quest Pacing Estimator
    /// (mirrors `web/src/lib/content/npc-dialogue-sim.ts`).
    /// </summary>
    public static class TacSimNpcDialogueSimModel
    {
        private static readonly Dictionary<string, string> InterfaceCommandMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "hire", "+sortie" },
            { "passenger", "+passage" },
            { "quest", "+quest" },
            { "coop", "+coop" },
        };

        private static bool IsPublicLore(string tier) =>
            string.IsNullOrEmpty(tier) || string.Equals(tier, "public", StringComparison.Ordinal);

        public static List<string> CollectAttachedLoreLines(
            StudioNpcModel npc,
            IReadOnlyList<StudioLorePoolModel> lorePools = null)
        {
            var lines = new List<string>();
            if (npc == null) return lines;
            for (int i = 0; i < npc.Lore.Count; i++)
            {
                if (IsPublicLore(npc.Lore[i].Tier) && !string.IsNullOrWhiteSpace(npc.Lore[i].Fact))
                    lines.Add($"{npc.Lore[i].Subject}: {npc.Lore[i].Fact}");
            }
            if (lorePools != null && npc.Tags.Count > 0)
            {
                var tagSet = new HashSet<string>(StringComparer.Ordinal);
                for (int t = 0; t < npc.Tags.Count; t++)
                {
                    string trimmed = (npc.Tags[t] ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(trimmed)) tagSet.Add(trimmed);
                }
                for (int p = 0; p < lorePools.Count; p++)
                {
                    var pool = lorePools[p];
                    string poolTag = pool != null ? (pool.Tag ?? string.Empty).Trim() : string.Empty;
                    if (string.IsNullOrEmpty(poolTag) || !tagSet.Contains(poolTag)) continue;
                    for (int e = 0; e < pool.Entries.Count; e++)
                    {
                        if (IsPublicLore(pool.Entries[e].Tier) && !string.IsNullOrWhiteSpace(pool.Entries[e].Fact))
                            lines.Add($"[#{poolTag}] {pool.Entries[e].Subject}: {pool.Entries[e].Fact}");
                    }
                }
            }
            return lines;
        }

        public static StudioNpcPromptPreview AssemblePromptPreview(
            StudioNpcModel npc,
            IReadOnlyList<StudioLorePoolModel> lorePools = null)
        {
            var res = new StudioNpcPromptPreview();
            if (npc == null) return res;

            var attachedLore = CollectAttachedLoreLines(npc, lorePools);
            var parts = new List<string>
            {
                $"Name: {npc.Name} ({npc.EntryId}) | Tier: {npc.Tier} | Role: {npc.Role}",
                $"Station: {npc.RoomPack} :: {npc.Room}",
                $"Persona: {npc.Persona}",
                $"Background: {npc.Background}",
                $"Speech style: {npc.SpeechStyle}",
            };
            if (npc.Goals.Count > 0) parts.Add("Goals:\n- " + string.Join("\n- ", npc.Goals));
            if (npc.Knows.Count > 0) parts.Add("Knows:\n- " + string.Join("\n- ", npc.Knows));
            if (npc.DoesNotKnow.Count > 0) parts.Add("Out of scope (do not invent):\n- " + string.Join("\n- ", npc.DoesNotKnow));
            res.AttachedLoreCount = attachedLore.Count;
            if (attachedLore.Count > 0)
            {
                int take = Math.Min(8, attachedLore.Count);
                parts.Add($"Shared lore ({attachedLore.Count}):\n- " + string.Join("\n- ", attachedLore.GetRange(0, take)));
            }
            if (npc.CommandRefs.Count > 0) parts.Add("Command guidance: " + string.Join(", ", npc.CommandRefs));

            res.AssembledPrompt = string.Join("\n\n", parts);
            res.CharCount = res.AssembledPrompt.Length;
            res.EstimatedTokens = Math.Max(1, (res.CharCount + 3) / 4);
            res.TierTokenCap = npc.Tier == "major" ? 1600
                : (npc.Tier == "supporting" ? 1000
                : (npc.Tier == "minor" ? 600
                : (npc.Tier == "extra" ? 450 : 800)));
            res.OverBudget = res.EstimatedTokens > res.TierTokenCap;

            var existingCmds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < npc.CommandRefs.Count; i++)
                existingCmds.Add((npc.CommandRefs[i] ?? string.Empty).Trim());
            for (int i = 0; i < npc.Interfaces.Count; i++)
            {
                if (InterfaceCommandMap.TryGetValue(npc.Interfaces[i], out string reqCmd) &&
                    !existingCmds.Contains(reqCmd) &&
                    !res.MissingCommands.Contains(reqCmd))
                {
                    res.MissingCommands.Add(reqCmd);
                }
            }

            if (res.OverBudget)
                res.Warnings.Add($"Estimated {res.EstimatedTokens} tokens exceeds {npc.Tier} tier budget ({res.TierTokenCap}).");
            if (res.MissingCommands.Count > 0)
                res.Warnings.Add("Interfaces expect command refs: " + string.Join(", ", res.MissingCommands));
            if (npc.Fallback.Count == 0)
                res.Warnings.Add("No deterministic fallback lines authored.");
            if (npc.DoesNotKnow.Count == 0)
                res.Warnings.Add("No out-of-scope guardrails (`does_not_know`) authored.");

            return res;
        }

        public static List<string> SyncRecommendedCommands(StudioNpcModel npc)
        {
            var next = new List<string>();
            if (npc == null) return next;
            next.AddRange(npc.CommandRefs);
            var existing = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < next.Count; i++)
                existing.Add((next[i] ?? string.Empty).Trim());
            for (int i = 0; i < npc.Interfaces.Count; i++)
            {
                if (InterfaceCommandMap.TryGetValue(npc.Interfaces[i], out string reqCmd) && existing.Add(reqCmd))
                    next.Add(reqCmd);
            }
            return next;
        }

        public static StudioNpcProbeResult ProbeDialogue(
            StudioNpcModel npc,
            string playerMessage,
            IReadOnlyList<StudioLorePoolModel> lorePools = null)
        {
            string query = (playerMessage ?? string.Empty).Trim();
            var res = new StudioNpcProbeResult { Query = query };
            if (npc == null) return res;

            var qTokens = Tokenize(query);

            // 1. Out-of-scope guardrails
            for (int i = 0; i < npc.DoesNotKnow.Count; i++)
            {
                if (OverlapScore(qTokens, npc.DoesNotKnow[i]) > 0)
                    res.MatchedItems.Add(npc.DoesNotKnow[i]);
            }
            if (res.MatchedItems.Count > 0)
            {
                res.Verdict = "guardrail_refusal";
                string fb = npc.Fallback.Count > 0 ? npc.Fallback[0] : "That is outside my watch.";
                res.SimulatedReply = $"[Guardrail hit] \"{fb}\" (declines: {res.MatchedItems[0]})";
                return res;
            }

            // 2. Direct knows (top 2 matches + command guidance hints — parity with web)
            var scoredKnows = new List<(string text, int score, int idx)>();
            for (int i = 0; i < npc.Knows.Count; i++)
            {
                int sc = OverlapScore(qTokens, npc.Knows[i]);
                if (sc > 0) scoredKnows.Add((npc.Knows[i], sc, i));
            }
            if (scoredKnows.Count > 0)
            {
                scoredKnows.Sort((a, b) =>
                {
                    int cmp = b.score.CompareTo(a.score);
                    return cmp != 0 ? cmp : a.idx.CompareTo(b.idx);
                });
                res.Verdict = "grounded_fact";
                int take = Math.Min(2, scoredKnows.Count);
                for (int i = 0; i < take; i++) res.MatchedItems.Add(scoredKnows[i].text);
                string cmdHint = string.Empty;
                if (npc.CommandRefs.Count > 0)
                {
                    int hintCount = Math.Min(2, npc.CommandRefs.Count);
                    cmdHint = " (hints: " + string.Join(", ", npc.CommandRefs.GetRange(0, hintCount)) + ")";
                }
                res.SimulatedReply = $"\"{scoredKnows[0].text}\"{cmdHint}";
                return res;
            }

            // 3. Personal & tag-attached shared lore (top 2 matches — parity with web)
            var attachedLore = CollectAttachedLoreLines(npc, lorePools);
            var scoredLore = new List<(string text, int score, int idx)>();
            for (int i = 0; i < attachedLore.Count; i++)
            {
                int sc = OverlapScore(qTokens, attachedLore[i]);
                if (sc > 0) scoredLore.Add((attachedLore[i], sc, i));
            }
            if (scoredLore.Count > 0)
            {
                scoredLore.Sort((a, b) =>
                {
                    int cmp = b.score.CompareTo(a.score);
                    return cmp != 0 ? cmp : a.idx.CompareTo(b.idx);
                });
                res.Verdict = "lore_recall";
                int take = Math.Min(2, scoredLore.Count);
                for (int i = 0; i < take; i++) res.MatchedItems.Add(scoredLore[i].text);
                res.SimulatedReply = $"[Lore recall] \"{scoredLore[0].text}\"";
                return res;
            }

            // 4. Deterministic fallback
            res.Verdict = "fallback";
            string fallbackLine = npc.Fallback.Count > 0 ? npc.Fallback[0] : "No fallback authored yet.";
            if (npc.Fallback.Count > 0) res.MatchedItems.Add(fallbackLine);
            res.SimulatedReply = $"[Fallback] \"{fallbackLine}\"";
            return res;
        }

        public static StudioQuestPacingReport AnalyzeQuestPacing(StudioQuestModel quest)
        {
            var res = new StudioQuestPacingReport();
            if (quest == null)
            {
                res.Warnings.Add("No quest selected.");
                return res;
            }

            var stations = new HashSet<string>(StringComparer.Ordinal);
            var rooms = new HashSet<string>(StringComparer.Ordinal);
            double minutes = 1.0;
            string prevStation = quest.NpcPack ?? string.Empty;
            int consecTalk = 0;
            int maxConsecTalk = 0;
            int missingInstr = 0;

            for (int i = 0; i < quest.Checkpoints.Count; i++)
            {
                var cp = quest.Checkpoints[i];
                if (!string.IsNullOrEmpty(cp.RoomPack)) stations.Add(cp.RoomPack);
                if (!string.IsNullOrEmpty(cp.RoomEntry)) rooms.Add(cp.RoomPack + ":" + cp.RoomEntry);
                string kind = cp.Objective != null ? cp.Objective.Kind : "observation";
                res.ObjectiveMix[kind] = res.ObjectiveMix.TryGetValue(kind, out int prev) ? prev + 1 : 1;
                minutes += ObjectiveMinutes(kind);
                if (!string.IsNullOrEmpty(cp.RoomPack) && !string.IsNullOrEmpty(prevStation) &&
                    !string.Equals(cp.RoomPack, prevStation, StringComparison.Ordinal))
                {
                    minutes += 3.5;
                }
                if (!string.IsNullOrEmpty(cp.RoomPack)) prevStation = cp.RoomPack;

                if (kind == "contact" || kind == "observation")
                {
                    consecTalk++;
                    if (consecTalk > maxConsecTalk) maxConsecTalk = consecTalk;
                }
                else
                {
                    consecTalk = 0;
                }
                if (string.IsNullOrWhiteSpace(cp.Instructions)) missingInstr++;
            }

            if (quest.Checkpoints.Count == 0) res.Warnings.Add("Quest has zero checkpoints.");
            if (string.IsNullOrWhiteSpace(quest.Introduction)) res.Warnings.Add("Giver introduction prose is empty.");
            if (string.IsNullOrWhiteSpace(quest.Completion)) res.Warnings.Add("Completion prose is empty.");
            if (maxConsecTalk >= 3) res.Warnings.Add($"{maxConsecTalk} consecutive contact/observation steps with no trade, transit, or survey break.");
            if (missingInstr > 0) res.Warnings.Add($"{missingInstr} checkpoint(s) missing player guidance instructions.");

            res.CheckpointCount = quest.Checkpoints.Count;
            res.DistinctStations = stations.Count;
            res.DistinctRooms = rooms.Count;
            res.EstimatedMinutes = Math.Round(minutes, 1, MidpointRounding.AwayFromZero);
            int penalty = res.Warnings.Count * 16 + (quest.Checkpoints.Count == 0 ? 40 : 0);
            res.PacingScore = Math.Max(0, Math.Min(100, 100 - penalty));
            return res;
        }

        private static double ObjectiveMinutes(string kind)
        {
            switch (kind)
            {
                case "observation": return 1.5;
                case "contact": return 2.0;
                case "coop_enrolment": return 2.5;
                case "market_purchase": return 2.5;
                case "market_sale": return 2.5;
                case "ship_refit": return 3.0;
                case "trade": return 3.5;
                case "passenger": return 4.5;
                case "paid_passage": return 5.0;
                case "survey": return 5.5;
                case "surface_mine": return 6.0;
                case "survey_commission": return 6.5;
                default: return 3.0;
            }
        }

        private static HashSet<string> Tokenize(string text)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(text)) return set;
            var cur = new StringBuilder();
            string lower = text.ToLowerInvariant();
            for (int i = 0; i < lower.Length; i++)
            {
                char c = lower[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_')
                {
                    cur.Append(c);
                }
                else if (cur.Length > 0)
                {
                    if (cur.Length >= 3) set.Add(cur.ToString());
                    cur.Clear();
                }
            }
            if (cur.Length >= 3) set.Add(cur.ToString());
            return set;
        }

        private static int OverlapScore(HashSet<string> queryTokens, string text)
        {
            if (queryTokens.Count == 0 || string.IsNullOrEmpty(text)) return 0;
            var target = Tokenize(text);
            int hits = 0;
            foreach (var t in queryTokens)
            {
                if (target.Contains(t)) hits++;
            }
            return hits;
        }
    }
}
