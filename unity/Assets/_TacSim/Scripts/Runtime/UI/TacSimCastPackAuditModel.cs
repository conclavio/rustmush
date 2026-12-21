// Unity Content Studio Cast Pack Audit, Lore-Pool Coverage Matrix & Pack-Wide
// Interface Command Synchronizer — parity with web/src/lib/content/cast-pack-audit.ts (PR 39 + PR 253).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioCastAuditFinding
    {
        public string Severity = "warning";
        public string Code = string.Empty;
        public string TargetKind = "npc";
        public string EntryId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioLoreCoverageRow
    {
        public string EntryId = string.Empty;
        public string Tag = string.Empty;
        public int FactCount;
        public int PublicCount;
        public int GuardedCount;
        public int SecretCount;
        public readonly List<string> Subscribers = new List<string>();
        public bool Orphan => Subscribers.Count == 0;
    }

    public sealed class StudioCastPackAuditReport
    {
        public int NpcCount;
        public int EnabledCount;
        public int LorePoolCount;
        public int MajorCount;
        public int MinorCount;
        public int ExtraCount;
        public int StationCount;
        public int CrewCount;
        public int PassengerCount;
        public long TotalDailyTokens;
        public int DriftedCommandCount;
        public readonly List<StudioLoreCoverageRow> LoreCoverage = new List<StudioLoreCoverageRow>();
        public readonly List<StudioCastAuditFinding> Findings = new List<StudioCastAuditFinding>();
        public int ErrorCount;
        public int WarningCount;
        public int PackScore = 100;
    }

    public static class TacSimCastPackAuditModel
    {
        public const int MaxProfileCommandRefs = 8;

        // Crew hiring lives under `+sortie` (`crates/tacsim/src/detachment/crew/commands.rs:9-18`).
        private static readonly Dictionary<string, string> InterfaceCommands = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "hire", "+sortie" },
            { "passenger", "+passage" },
            { "quest", "+quest" },
            { "coop", "+coop" },
        };

        public static StudioCastPackAuditReport Audit(JsonNode doc, ContentStudioCatalog catalog)
        {
            var report = new StudioCastPackAuditReport();
            if (doc == null || !doc.IsObject) return report;

            var npcs = TacSimContentStudioModel.ExtractNpcModels(doc);
            var pools = TacSimContentStudioModel.ExtractLorePools(doc);
            report.NpcCount = npcs.Count;
            report.LorePoolCount = pools.Count;

            var stationRooms = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            if (catalog != null && catalog.Stations != null)
            {
                for (int i = 0; i < catalog.Stations.Count; i++)
                {
                    var st = catalog.Stations[i];
                    var set = new HashSet<string>(StringComparer.Ordinal);
                    for (int r = 0; r < st.Rooms.Count; r++) set.Add(st.Rooms[r].Id);
                    stationRooms[st.PackId] = set;
                }
            }

            var knownLoreTags = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < pools.Count; i++)
            {
                string tag = (pools[i].Tag ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(tag)) knownLoreTags.Add(tag);
            }
            if (catalog != null && catalog.LorePools != null)
            {
                for (int i = 0; i < catalog.LorePools.Count; i++)
                {
                    string tag = (catalog.LorePools[i].Tag ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(tag)) knownLoreTags.Add(tag);
                }
            }

            var subscribersByTag = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var personaSeen = new Dictionary<string, string>(StringComparer.Ordinal);

            for (int i = 0; i < npcs.Count; i++)
            {
                var npc = npcs[i];
                if (npc.Tier == "major") report.MajorCount++;
                else if (npc.Tier == "extra") report.ExtraCount++;
                else report.MinorCount++;

                if (npc.Role == "crew") report.CrewCount++;
                else if (npc.Role == "passenger") report.PassengerCount++;
                else report.StationCount++;

                if (npc.Enabled)
                {
                    report.EnabledCount++;
                    long tok = npc.DailyTokens.HasValue
                        ? npc.DailyTokens.Value
                        : (npc.Tier == "major" ? 1600L : npc.Tier == "extra" ? 400L : 800L);
                    report.TotalDailyTokens += tok;
                }

                if (stationRooms.Count > 0)
                {
                    string roomNorm = !string.IsNullOrEmpty(npc.RoomPack) && npc.Room.StartsWith(npc.RoomPack + ".", StringComparison.Ordinal)
                        ? npc.Room.Substring(npc.RoomPack.Length + 1)
                        : npc.Room;
                    if (!stationRooms.TryGetValue(npc.RoomPack, out HashSet<string> rooms))
                        AddFinding(report, "error", "BROKEN_CAST_STATION", "npc", npc.EntryId, $"{npc.Name} references unknown station '{npc.RoomPack}'.");
                    else if (!rooms.Contains(npc.Room) && !rooms.Contains(roomNorm))
                        AddFinding(report, "error", "BROKEN_CAST_ROOM", "npc", npc.EntryId, $"{npc.Name} references missing room '{npc.Room}'.");
                }

                if (npc.CommandRefs.Count > MaxProfileCommandRefs)
                    AddFinding(report, "error", "TOO_MANY_COMMAND_REFS", "npc", npc.EntryId, $"{npc.Name} declares {npc.CommandRefs.Count} command refs (loader cap is {MaxProfileCommandRefs}).");

                var missingCmds = MissingCommandsFor(npc);
                if (missingCmds.Count > 0)
                {
                    report.DriftedCommandCount++;
                    AddFinding(report, "warning", "MISSING_COMMAND_REF", "npc", npc.EntryId, $"{npc.Name} missing command ref(s): {string.Join(", ", missingCmds)}.");
                }

                if (npc.Fallback.Count == 0)
                    AddFinding(report, "warning", "MISSING_FALLBACK", "npc", npc.EntryId, $"{npc.Name} has no fallback lines.");

                string normPersona = (npc.Persona ?? string.Empty).Trim().ToLowerInvariant();
                if (normPersona.Length >= 20)
                {
                    if (personaSeen.TryGetValue(normPersona, out string prior))
                        AddFinding(report, "warning", "DUPLICATE_PERSONA", "npc", npc.EntryId, $"{npc.Name} shares identical persona prose with {prior}.");
                    else
                        personaSeen[normPersona] = npc.EntryId;
                }

                var npcSeenTags = new HashSet<string>(StringComparer.Ordinal);
                for (int t = 0; t < npc.Tags.Count; t++)
                {
                    string tag = (npc.Tags[t] ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(tag) || !npcSeenTags.Add(tag)) continue;
                    if (!subscribersByTag.TryGetValue(tag, out List<string> subs))
                    {
                        subs = new List<string>();
                        subscribersByTag[tag] = subs;
                    }
                    subs.Add(npc.EntryId);
                    if (knownLoreTags.Count > 0 && !knownLoreTags.Contains(tag))
                        AddFinding(report, "warning", "DANGLING_LORE_TAG", "npc", npc.EntryId, $"{npc.Name} subscribes to unknown lore tag '#{tag}'.");
                }

                if (npc.CrewTerms != null)
                {
                    if (npc.CrewTerms.Duties.Count == 0 || npc.CrewTerms.FeeMinor < 0)
                        AddFinding(report, "error", "INVALID_CREW_TERMS", "npc", npc.EntryId, $"{npc.Name} has invalid crew duties or negative fee.");
                }
                if (npc.PassengerTerms != null)
                {
                    if (string.Equals(npc.PassengerTerms.Origin, npc.PassengerTerms.Destination, StringComparison.Ordinal) ||
                        npc.PassengerTerms.DeadlineDays <= 0)
                    {
                        AddFinding(report, "error", "INVALID_PASSENGER_TERMS", "npc", npc.EntryId, $"{npc.Name} passenger route has identical origin/destination or non-positive deadline.");
                    }
                }
            }

            for (int p = 0; p < pools.Count; p++)
            {
                var pool = pools[p];
                string tag = (pool.Tag ?? string.Empty).Trim();
                int pubCount = 0;
                int guardCount = 0;
                int secCount = 0;
                for (int e = 0; e < pool.Entries.Count; e++)
                {
                    if (pool.Entries[e].Tier == "secret") secCount++;
                    else if (pool.Entries[e].Tier == "guarded") guardCount++;
                    else pubCount++;
                }
                var row = new StudioLoreCoverageRow
                {
                    EntryId = pool.EntryId,
                    Tag = tag,
                    FactCount = pool.Entries.Count,
                    PublicCount = pubCount,
                    GuardedCount = guardCount,
                    SecretCount = secCount,
                };
                if (subscribersByTag.TryGetValue(tag, out List<string> subs))
                    row.Subscribers.AddRange(subs);
                if (row.Orphan)
                    AddFinding(report, "warning", "ORPHAN_LORE_POOL", "lore", pool.EntryId, $"Lore pool '#{tag}' has zero subscribed cast members.");
                report.LoreCoverage.Add(row);
            }

            report.PackScore = Math.Max(0, 100 - report.ErrorCount * 15 - report.WarningCount * 5);
            return report;
        }

        public static JsonNode SyncAllPackCommands(JsonNode doc, out int updatedNpcs, out int addedCommands)
        {
            updatedNpcs = 0;
            addedCommands = 0;
            if (doc == null || !doc.IsObject) return doc;
            var npcs = TacSimContentStudioModel.ExtractNpcModels(doc);
            var current = doc.Clone();

            for (int i = 0; i < npcs.Count; i++)
            {
                var npc = npcs[i];
                var missing = MissingCommandsFor(npc);
                int availableSlots = Math.Max(0, MaxProfileCommandRefs - npc.CommandRefs.Count);
                if (missing.Count == 0 || availableSlots == 0) continue;
                int countToAdd = Math.Min(missing.Count, availableSlots);
                for (int m = 0; m < countToAdd; m++) npc.CommandRefs.Add(missing[m]);
                current = TacSimContentStudioModel.ApplyNpcModelToDoc(current, npc);
                updatedNpcs++;
                addedCommands += countToAdd;
            }
            return updatedNpcs > 0 ? current : doc;
        }

        private static List<string> MissingCommandsFor(StudioNpcModel npc)
        {
            var existing = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < npc.CommandRefs.Count; i++)
                existing.Add((npc.CommandRefs[i] ?? string.Empty).Trim());
            var missing = new List<string>();
            for (int i = 0; i < npc.Interfaces.Count; i++)
            {
                if (InterfaceCommands.TryGetValue(npc.Interfaces[i], out string cmd)
                    && !existing.Contains(cmd)
                    && !missing.Contains(cmd))
                {
                    missing.Add(cmd);
                }
            }
            return missing;
        }

        private static void AddFinding(StudioCastPackAuditReport rep, string sev, string code, string kind, string entryId, string msg)
        {
            rep.Findings.Add(new StudioCastAuditFinding
            {
                Severity = sev,
                Code = code,
                TargetKind = kind,
                EntryId = entryId,
                Message = msg,
            });
            if (sev == "error") rep.ErrorCount++;
            else rep.WarningCount++;
        }

        public const long DefaultDailyTokenCap = 12000L;

        public sealed class StudioCastTokenConsumerRow
        {
            public string EntryId = string.Empty;
            public string Name = string.Empty;
            public string Tier = "minor";
            public long DailyTokens;
        }

        public sealed class StudioCastTokenAndLoreBudgetReport
        {
            public long DailyTokenCap = DefaultDailyTokenCap;
            public long MajorTokens;
            public long MinorTokens;
            public long ExtraTokens;
            public long TotalDailyTokens;
            public double BudgetUtilizationPct;
            public long OverBudgetTokens;
            public bool IsOverBudget;
            public readonly List<string> MissingFallbackNpcIds = new List<string>();
            public double FallbackCoveragePct = 100.0;
            public readonly List<string> OrphanPoolTags = new List<string>();
            public int DanglingTagCount;
            public double LoreCoveragePct = 100.0;
            public int DriftedCommandCount;
            public readonly List<string> OverCapCommandNpcIds = new List<string>();
            public readonly List<StudioCastTokenConsumerRow> TopConsumers = new List<StudioCastTokenConsumerRow>();
            public int OpsReadinessScore = 100;
            public string OpsReadinessGrade = "A";
            public bool NeedsHealing;
        }

        public sealed class StudioCastPackHealResult
        {
            public bool Healed;
            public int CommandsFixed;
            public int FallbacksAdded;
            public int OrphanPoolsBound;
            public int DanglingTagsPruned;
            public int TokenBudgetsScaled;
            public int ScoreBefore = 100;
            public int ScoreAfter = 100;
        }

        private static long DefaultTokensForTier(string tier) =>
            tier == "major" ? 1600L : tier == "extra" ? 400L : 800L;

        private static long FloorTokensForTier(string tier) =>
            tier == "major" ? 800L : tier == "extra" ? 200L : 400L;

        private static int TierRank(string tier) =>
            tier == "major" ? 0 : tier == "minor" ? 1 : 2;

        public static StudioCastTokenAndLoreBudgetReport AnalyzeTokenAndLoreBudget(
            JsonNode doc,
            ContentStudioCatalog catalog,
            long dailyTokenCap = DefaultDailyTokenCap)
        {
            var audit = Audit(doc, catalog);
            long tokenCap = Math.Max(1000L, dailyTokenCap);
            var rep = new StudioCastTokenAndLoreBudgetReport
            {
                DailyTokenCap = tokenCap,
                DriftedCommandCount = audit.DriftedCommandCount,
            };
            if (doc == null || !doc.IsObject) return rep;

            var npcs = TacSimContentStudioModel.ExtractNpcModels(doc);
            var pools = TacSimContentStudioModel.ExtractLorePools(doc);

            var knownLoreTags = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < pools.Count; i++)
            {
                string tag = (pools[i].Tag ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(tag)) knownLoreTags.Add(tag);
            }
            if (catalog != null && catalog.LorePools != null)
            {
                for (int i = 0; i < catalog.LorePools.Count; i++)
                {
                    string tag = (catalog.LorePools[i].Tag ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(tag)) knownLoreTags.Add(tag);
                }
            }

            var consumers = new List<StudioCastTokenConsumerRow>();
            for (int i = 0; i < npcs.Count; i++)
            {
                var npc = npcs[i];
                if (npc.Enabled)
                {
                    long tok = npc.DailyTokens.HasValue ? npc.DailyTokens.Value : DefaultTokensForTier(npc.Tier);
                    if (npc.Tier == "major") rep.MajorTokens += tok;
                    else if (npc.Tier == "extra") rep.ExtraTokens += tok;
                    else rep.MinorTokens += tok;
                    consumers.Add(new StudioCastTokenConsumerRow
                    {
                        EntryId = npc.EntryId,
                        Name = npc.Name,
                        Tier = npc.Tier,
                        DailyTokens = tok,
                    });
                }
                if (npc.Fallback.Count == 0) rep.MissingFallbackNpcIds.Add(npc.EntryId);
                if (npc.CommandRefs.Count > MaxProfileCommandRefs) rep.OverCapCommandNpcIds.Add(npc.EntryId);
                if (knownLoreTags.Count > 0)
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    for (int t = 0; t < npc.Tags.Count; t++)
                    {
                        string tag = (npc.Tags[t] ?? string.Empty).Trim();
                        if (string.IsNullOrEmpty(tag) || !seen.Add(tag)) continue;
                        if (!knownLoreTags.Contains(tag)) rep.DanglingTagCount++;
                    }
                }
            }

            rep.MissingFallbackNpcIds.Sort(StringComparer.Ordinal);
            rep.OverCapCommandNpcIds.Sort(StringComparer.Ordinal);
            consumers.Sort((a, b) =>
            {
                int c = b.DailyTokens.CompareTo(a.DailyTokens);
                return c != 0 ? c : string.CompareOrdinal(a.EntryId, b.EntryId);
            });
            for (int i = 0; i < consumers.Count && i < 3; i++) rep.TopConsumers.Add(consumers[i]);

            var orphanSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < audit.LoreCoverage.Count; i++)
            {
                var row = audit.LoreCoverage[i];
                string t = (row.Tag ?? string.Empty).Trim();
                if (row.Orphan && !string.IsNullOrEmpty(t)) orphanSet.Add(t);
            }
            rep.OrphanPoolTags.AddRange(orphanSet);
            rep.OrphanPoolTags.Sort(StringComparer.Ordinal);

            rep.TotalDailyTokens = rep.MajorTokens + rep.MinorTokens + rep.ExtraTokens;
            rep.BudgetUtilizationPct = Math.Round((rep.TotalDailyTokens / (double)tokenCap) * 100.0, 1, MidpointRounding.AwayFromZero);
            rep.OverBudgetTokens = Math.Max(0L, rep.TotalDailyTokens - tokenCap);
            rep.IsOverBudget = rep.OverBudgetTokens > 0L;
            rep.FallbackCoveragePct = npcs.Count > 0
                ? Math.Round(((npcs.Count - rep.MissingFallbackNpcIds.Count) / (double)npcs.Count) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 100.0;
            rep.LoreCoveragePct = audit.LoreCoverage.Count > 0
                ? Math.Round(((audit.LoreCoverage.Count - rep.OrphanPoolTags.Count) / (double)audit.LoreCoverage.Count) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 100.0;

            int penalty = 0;
            if (rep.IsOverBudget)
                penalty += Math.Min(30, Math.Max(10, (int)Math.Round((rep.OverBudgetTokens / (double)tokenCap) * 40.0, MidpointRounding.AwayFromZero)));
            penalty += Math.Min(20, rep.MissingFallbackNpcIds.Count * 6);
            penalty += Math.Min(20, rep.OrphanPoolTags.Count * 8);
            penalty += Math.Min(15, rep.DanglingTagCount * 5);
            penalty += Math.Min(15, rep.DriftedCommandCount * 5 + rep.OverCapCommandNpcIds.Count * 10);

            rep.OpsReadinessScore = Math.Max(0, Math.Min(100, 100 - penalty));
            rep.OpsReadinessGrade = rep.OpsReadinessScore >= 90 ? "A" : rep.OpsReadinessScore >= 75 ? "B" : rep.OpsReadinessScore >= 60 ? "C" : rep.OpsReadinessScore >= 40 ? "D" : "F";
            rep.NeedsHealing =
                rep.IsOverBudget ||
                rep.MissingFallbackNpcIds.Count > 0 ||
                (rep.OrphanPoolTags.Count > 0 && npcs.Count > 0) ||
                rep.DanglingTagCount > 0 ||
                rep.DriftedCommandCount > 0 ||
                rep.OverCapCommandNpcIds.Count > 0;
            return rep;
        }

        public static JsonNode HealPackHygieneAndBudget(
            JsonNode doc,
            ContentStudioCatalog catalog,
            out StudioCastPackHealResult result,
            long dailyTokenCap = DefaultDailyTokenCap)
        {
            var before = AnalyzeTokenAndLoreBudget(doc, catalog, dailyTokenCap);
            result = new StudioCastPackHealResult
            {
                ScoreBefore = before.OpsReadinessScore,
                ScoreAfter = before.OpsReadinessScore,
            };
            if (!before.NeedsHealing || doc == null || !doc.IsObject) return doc;

            var npcs = TacSimContentStudioModel.ExtractNpcModels(doc);
            var pools = TacSimContentStudioModel.ExtractLorePools(doc);
            var knownLoreTags = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < pools.Count; i++)
            {
                string tag = (pools[i].Tag ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(tag)) knownLoreTags.Add(tag);
            }
            if (catalog != null && catalog.LorePools != null)
            {
                for (int i = 0; i < catalog.LorePools.Count; i++)
                {
                    string tag = (catalog.LorePools[i].Tag ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(tag)) knownLoreTags.Add(tag);
                }
            }

            npcs.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));
            var dirtyIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < npcs.Count; i++)
            {
                var npc = npcs[i];
                if (npc.CommandRefs.Count > MaxProfileCommandRefs)
                {
                    npc.CommandRefs.RemoveRange(MaxProfileCommandRefs, npc.CommandRefs.Count - MaxProfileCommandRefs);
                    result.CommandsFixed++;
                    dirtyIds.Add(npc.EntryId);
                }
                var missingCmds = MissingCommandsFor(npc);
                int slots = Math.Max(0, MaxProfileCommandRefs - npc.CommandRefs.Count);
                if (missingCmds.Count > 0 && slots > 0)
                {
                    int addCount = Math.Min(missingCmds.Count, slots);
                    for (int m = 0; m < addCount; m++) npc.CommandRefs.Add(missingCmds[m]);
                    result.CommandsFixed += addCount;
                    dirtyIds.Add(npc.EntryId);
                }

                if (npc.Fallback.Count == 0)
                {
                    string label = string.IsNullOrWhiteSpace(npc.Name) ? npc.EntryId : npc.Name.Trim();
                    npc.Fallback.Add($"{label} checks the manifest and gives a measured nod.");
                    result.FallbacksAdded++;
                    dirtyIds.Add(npc.EntryId);
                }

                if (knownLoreTags.Count > 0 && npc.Tags.Count > 0)
                {
                    var nextTags = new List<string>();
                    var seenPruned = new HashSet<string>(StringComparer.Ordinal);
                    bool changedTags = false;
                    for (int t = 0; t < npc.Tags.Count; t++)
                    {
                        string tag = (npc.Tags[t] ?? string.Empty).Trim();
                        if (string.IsNullOrEmpty(tag)) continue;
                        if (!knownLoreTags.Contains(tag))
                        {
                            changedTags = true;
                            if (seenPruned.Add(tag)) result.DanglingTagsPruned++;
                        }
                        else if (!nextTags.Contains(tag))
                        {
                            nextTags.Add(tag);
                        }
                    }
                    if (changedTags)
                    {
                        npc.Tags.Clear();
                        npc.Tags.AddRange(nextTags);
                        dirtyIds.Add(npc.EntryId);
                    }
                }
            }

            if (before.OrphanPoolTags.Count > 0 && npcs.Count > 0)
            {
                var hostPool = new List<StudioNpcModel>();
                for (int i = 0; i < npcs.Count; i++)
                    if (npcs[i].Enabled) hostPool.Add(npcs[i]);
                if (hostPool.Count == 0) hostPool.AddRange(npcs);
                hostPool.Sort((a, b) =>
                {
                    int c = TierRank(a.Tier).CompareTo(TierRank(b.Tier));
                    return c != 0 ? c : string.CompareOrdinal(a.EntryId, b.EntryId);
                });
                var primaryHost = hostPool[0];
                for (int oi = 0; oi < before.OrphanPoolTags.Count; oi++)
                {
                    string tag = before.OrphanPoolTags[oi];
                    if (!primaryHost.Tags.Contains(tag))
                    {
                        primaryHost.Tags.Add(tag);
                        result.OrphanPoolsBound++;
                        dirtyIds.Add(primaryHost.EntryId);
                    }
                }
            }

            var enabledNpcs = new List<StudioNpcModel>();
            long curTotal = 0L;
            long reducibleTotal = 0L;
            for (int i = 0; i < npcs.Count; i++)
            {
                if (!npcs[i].Enabled) continue;
                enabledNpcs.Add(npcs[i]);
                long tok = npcs[i].DailyTokens.HasValue ? npcs[i].DailyTokens.Value : DefaultTokensForTier(npcs[i].Tier);
                curTotal += tok;
                reducibleTotal += Math.Max(0L, tok - FloorTokensForTier(npcs[i].Tier));
            }
            if (curTotal > before.DailyTokenCap && reducibleTotal > 0L)
            {
                long excess = curTotal - before.DailyTokenCap;
                double cutRatio = Math.Min(1.0, excess / (double)reducibleTotal);
                for (int i = 0; i < enabledNpcs.Count; i++)
                {
                    var npc = enabledNpcs[i];
                    long cur = npc.DailyTokens.HasValue ? npc.DailyTokens.Value : DefaultTokensForTier(npc.Tier);
                    long floor = FloorTokensForTier(npc.Tier);
                    if (cur <= floor) continue;
                    double rawTarget = cur - (cur - floor) * cutRatio;
                    long nextTok = Math.Max(floor, (long)Math.Floor((rawTarget + 1e-9) / 50.0) * 50L);
                    if (nextTok != cur)
                    {
                        npc.DailyTokens = nextTok;
                        result.TokenBudgetsScaled++;
                        dirtyIds.Add(npc.EntryId);
                    }
                }
            }

            var current = doc.Clone();
            for (int i = 0; i < npcs.Count; i++)
            {
                if (dirtyIds.Contains(npcs[i].EntryId))
                    current = TacSimContentStudioModel.ApplyNpcModelToDoc(current, npcs[i]);
            }

            result.Healed =
                result.CommandsFixed > 0 ||
                result.FallbacksAdded > 0 ||
                result.OrphanPoolsBound > 0 ||
                result.DanglingTagsPruned > 0 ||
                result.TokenBudgetsScaled > 0;
            if (!result.Healed) return doc;
            var after = AnalyzeTokenAndLoreBudget(current, catalog, before.DailyTokenCap);
            result.ScoreAfter = after.OpsReadinessScore;
            return current;
        }

        // -------------------------------------------------------------------
        // Unified Cast & NPC Pack Release Gate Scorecard & 1-Click 5-Stage Healer
        // (Content Studio PR 221 — Engine #103)
        // -------------------------------------------------------------------

        public sealed class StudioCastReleaseGatePillar
        {
            public string Id = string.Empty;
            public string Label = string.Empty;
            public int Weight;
            public int Score = 100;
            public int ErrorCount;
            public int WarningCount;
            public string Summary = string.Empty;
        }

        public sealed class StudioCastReleaseGateFinding
        {
            public string Severity = "warning";
            public string Code = string.Empty;
            public string Pillar = string.Empty;
            public string EntryId = string.Empty;
            public bool AutoFixable;
            public string Message = string.Empty;
        }

        public sealed class StudioCastReleaseGateReport
        {
            public int NpcCount;
            public int EnabledCount;
            public int LorePoolCount;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public int ErrorCount;
            public int WarningCount;
            public int AutoFixableCount;
            public StudioCastPackAuditReport Audit = new StudioCastPackAuditReport();
            public StudioCastTokenAndLoreBudgetReport Budget = new StudioCastTokenAndLoreBudgetReport();
            public readonly List<StudioCastReleaseGatePillar> Pillars = new List<StudioCastReleaseGatePillar>();
            public readonly List<StudioCastReleaseGateFinding> Findings = new List<StudioCastReleaseGateFinding>();
            public string NextPriorityAction = string.Empty;
        }

        public sealed class StudioCastPackFullHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int PlacementRepaired;
            public int ProfilesEnriched;
            public int LorePoolsSeeded;
            public int HygieneActions;
            public int TotalActions;
            public StudioCastReleaseGateReport BeforeReadiness;
            public StudioCastReleaseGateReport AfterReadiness;
            public string Summary = string.Empty;
        }

        private static readonly string[] CastAnchorRoomHints =
        {
            "concourse", "slack", "bar", "gallery", "arrivals", "exchange", "plaza", "commons",
        };

        private static int PillarRank(string id)
        {
            switch (id)
            {
                case "placement_schema": return 0;
                case "profile_dialogue": return 1;
                case "lore_interfaces": return 2;
                case "token_ops": return 3;
                default: return 4;
            }
        }

        private static string GradeForCastScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static string HumanizeCastSlug(string rawId)
        {
            string stripped = rawId != null && rawId.StartsWith("npc.", StringComparison.Ordinal)
                ? rawId.Substring(4)
                : (rawId ?? string.Empty);
            var rawParts = stripped.Split(new[] { '_', '-', '.' }, StringSplitOptions.RemoveEmptyEntries);
            var parts = new List<string>();
            for (int i = 0; i < rawParts.Length; i++)
            {
                string p = rawParts[i].Trim();
                if (p.Length == 0) continue;
                parts.Add(char.ToUpperInvariant(p[0]) + (p.Length > 1 ? p.Substring(1) : string.Empty));
            }
            return parts.Count > 0 ? string.Join(" ", parts) : "Station Resident";
        }

        private static string PickBestCastAnchorRoom(List<string> rooms)
        {
            if (rooms == null || rooms.Count == 0) return "room.c04_concourse";
            for (int h = 0; h < CastAnchorRoomHints.Length; h++)
            {
                string hint = CastAnchorRoomHints[h];
                for (int r = 0; r < rooms.Count; r++)
                {
                    if (rooms[r].ToLowerInvariant().Contains(hint)) return rooms[r];
                }
            }
            return rooms[0];
        }

        public static StudioCastReleaseGateReport AnalyzeReleaseGate(
            JsonNode doc,
            ContentStudioCatalog catalog = null,
            long dailyTokenCap = DefaultDailyTokenCap)
        {
            var npcs = TacSimContentStudioModel.ExtractNpcModels(doc);
            var pools = TacSimContentStudioModel.ExtractLorePools(doc);
            npcs.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));
            pools.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));

            var audit = Audit(doc, catalog);
            var budget = AnalyzeTokenAndLoreBudget(doc, catalog, dailyTokenCap);

            bool hasAnyCatalogRoom = false;
            if (catalog != null && catalog.Stations != null)
            {
                for (int i = 0; i < catalog.Stations.Count; i++)
                {
                    if (catalog.Stations[i] != null && catalog.Stations[i].Rooms.Count > 0)
                    {
                        hasAnyCatalogRoom = true;
                        break;
                    }
                }
            }

            var findings = new List<StudioCastReleaseGateFinding>();

            if (npcs.Count == 0)
            {
                findings.Add(new StudioCastReleaseGateFinding
                {
                    Severity = "error",
                    Code = "EMPTY_CAST_PACK",
                    Pillar = "placement_schema",
                    EntryId = "pack",
                    AutoFixable = false,
                    Message = "Cast pack contains no NPC entries.",
                });
            }

            var npcById = new Dictionary<string, StudioNpcModel>(StringComparer.Ordinal);
            for (int i = 0; i < npcs.Count; i++)
            {
                var npc = npcs[i];
                npcById[npc.EntryId] = npc;
                if (string.IsNullOrWhiteSpace(npc.Name))
                {
                    findings.Add(new StudioCastReleaseGateFinding
                    {
                        Severity = "error",
                        Code = "BLANK_NPC_NAME",
                        Pillar = "placement_schema",
                        EntryId = npc.EntryId,
                        AutoFixable = true,
                        Message = $"Cast entry '{npc.EntryId}' has a blank display name.",
                    });
                }
            }

            var poolById = new Dictionary<string, StudioLorePoolModel>(StringComparer.Ordinal);
            for (int i = 0; i < pools.Count; i++)
            {
                var pool = pools[i];
                poolById[pool.EntryId] = pool;
                string trimmedTag = (pool.Tag ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(trimmedTag))
                {
                    findings.Add(new StudioCastReleaseGateFinding
                    {
                        Severity = "error",
                        Code = "BLANK_LORE_TAG",
                        Pillar = "placement_schema",
                        EntryId = pool.EntryId,
                        AutoFixable = true,
                        Message = $"Lore pool '{pool.EntryId}' has a blank tag.",
                    });
                }
                if (pool.Entries.Count == 0)
                {
                    string displayTag = string.IsNullOrEmpty(trimmedTag) ? pool.EntryId : trimmedTag;
                    findings.Add(new StudioCastReleaseGateFinding
                    {
                        Severity = "warning",
                        Code = "EMPTY_LORE_POOL",
                        Pillar = "lore_interfaces",
                        EntryId = pool.EntryId,
                        AutoFixable = true,
                        Message = $"Lore pool '#{displayTag}' has zero authored facts.",
                    });
                }
            }

            for (int i = 0; i < npcs.Count; i++)
            {
                var npc = npcs[i];
                string label = string.IsNullOrWhiteSpace(npc.Name) ? npc.EntryId : npc.Name.Trim();
                if (((npc.Persona ?? string.Empty).Trim()).Length < 12)
                {
                    findings.Add(new StudioCastReleaseGateFinding
                    {
                        Severity = "warning",
                        Code = "THIN_NPC_PERSONA",
                        Pillar = "profile_dialogue",
                        EntryId = npc.EntryId,
                        AutoFixable = true,
                        Message = $"{label} has a missing or overly brief persona (< 12 chars).",
                    });
                }
                if (string.IsNullOrWhiteSpace(npc.SpeechStyle))
                {
                    findings.Add(new StudioCastReleaseGateFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_SPEECH_STYLE",
                        Pillar = "profile_dialogue",
                        EntryId = npc.EntryId,
                        AutoFixable = true,
                        Message = $"{label} has no speech_style guidance.",
                    });
                }
            }

            for (int i = 0; i < audit.Findings.Count; i++)
            {
                var f = audit.Findings[i];
                npcById.TryGetValue(f.EntryId, out var npc);
                string npcLabel = npc != null ? npc.Name : f.EntryId;
                switch (f.Code)
                {
                    case "BROKEN_CAST_STATION":
                        findings.Add(new StudioCastReleaseGateFinding
                        {
                            Severity = f.Severity,
                            Code = f.Code,
                            Pillar = "placement_schema",
                            EntryId = f.EntryId,
                            AutoFixable = hasAnyCatalogRoom,
                            Message = npc != null
                                ? $"{npcLabel} references unknown station '{npc.RoomPack}'."
                                : f.Message,
                        });
                        break;
                    case "BROKEN_CAST_ROOM":
                        findings.Add(new StudioCastReleaseGateFinding
                        {
                            Severity = f.Severity,
                            Code = f.Code,
                            Pillar = "placement_schema",
                            EntryId = f.EntryId,
                            AutoFixable = hasAnyCatalogRoom,
                            Message = npc != null
                                ? $"{npcLabel} references missing room '{npc.Room}' on {npc.RoomPack}."
                                : f.Message,
                        });
                        break;
                    case "INVALID_CREW_TERMS":
                    case "INVALID_PASSENGER_TERMS":
                        findings.Add(new StudioCastReleaseGateFinding
                        {
                            Severity = f.Severity,
                            Code = f.Code,
                            Pillar = "placement_schema",
                            EntryId = f.EntryId,
                            AutoFixable = false,
                            Message = f.Message,
                        });
                        break;
                    case "MISSING_FALLBACK":
                        findings.Add(new StudioCastReleaseGateFinding
                        {
                            Severity = f.Severity,
                            Code = f.Code,
                            Pillar = "profile_dialogue",
                            EntryId = f.EntryId,
                            AutoFixable = true,
                            Message = $"{npcLabel} has no offline fallback lines.",
                        });
                        break;
                    case "DUPLICATE_PERSONA":
                        findings.Add(new StudioCastReleaseGateFinding
                        {
                            Severity = f.Severity,
                            Code = f.Code,
                            Pillar = "profile_dialogue",
                            EntryId = f.EntryId,
                            AutoFixable = true,
                            Message = f.Message,
                        });
                        break;
                    case "TOO_MANY_COMMAND_REFS":
                    case "DANGLING_LORE_TAG":
                        findings.Add(new StudioCastReleaseGateFinding
                        {
                            Severity = f.Severity,
                            Code = f.Code,
                            Pillar = "lore_interfaces",
                            EntryId = f.EntryId,
                            AutoFixable = true,
                            Message = f.Message,
                        });
                        break;
                    case "MISSING_COMMAND_REF":
                    {
                        var missingCmds = npc != null ? MissingCommandsFor(npc) : new List<string>();
                        findings.Add(new StudioCastReleaseGateFinding
                        {
                            Severity = f.Severity,
                            Code = f.Code,
                            Pillar = "lore_interfaces",
                            EntryId = f.EntryId,
                            AutoFixable = npc != null && npc.CommandRefs.Count < MaxProfileCommandRefs,
                            Message = missingCmds.Count > 0
                                ? $"{npcLabel} missing command ref(s): {string.Join(", ", missingCmds)}."
                                : f.Message,
                        });
                        break;
                    }
                    case "ORPHAN_LORE_POOL":
                    {
                        poolById.TryGetValue(f.EntryId, out var pool);
                        string tag = pool != null ? (pool.Tag ?? string.Empty).Trim() : f.EntryId;
                        findings.Add(new StudioCastReleaseGateFinding
                        {
                            Severity = f.Severity,
                            Code = f.Code,
                            Pillar = "lore_interfaces",
                            EntryId = f.EntryId,
                            AutoFixable = npcs.Count > 0,
                            Message = $"Lore pool '#{tag}' has zero subscribed cast members.",
                        });
                        break;
                    }
                }
            }

            long reducibleTotal = 0L;
            for (int i = 0; i < npcs.Count; i++)
            {
                if (!npcs[i].Enabled) continue;
                long cur = npcs[i].DailyTokens.HasValue ? npcs[i].DailyTokens.Value : DefaultTokensForTier(npcs[i].Tier);
                reducibleTotal += Math.Max(0L, cur - FloorTokensForTier(npcs[i].Tier));
            }
            if (budget.IsOverBudget)
            {
                findings.Add(new StudioCastReleaseGateFinding
                {
                    Severity = "warning",
                    Code = "OVER_DAILY_TOKEN_BUDGET",
                    Pillar = "token_ops",
                    EntryId = "pack",
                    AutoFixable = reducibleTotal > 0L,
                    Message = $"Daily token budget ({budget.TotalDailyTokens}/{budget.DailyTokenCap}) exceeds cap by {budget.OverBudgetTokens} tokens.",
                });
            }

            findings.Sort((a, b) =>
            {
                int sev = (a.Severity == "error" ? 0 : 1).CompareTo(b.Severity == "error" ? 0 : 1);
                if (sev != 0) return sev;
                int pr = PillarRank(a.Pillar).CompareTo(PillarRank(b.Pillar));
                if (pr != 0) return pr;
                int c = string.CompareOrdinal(a.Code, b.Code);
                if (c != 0) return c;
                int e = string.CompareOrdinal(a.EntryId, b.EntryId);
                if (e != 0) return e;
                return string.CompareOrdinal(a.Message, b.Message);
            });

            int c1e = 0, c1w = 0, c2e = 0, c2w = 0, c3e = 0, c3w = 0, c4e = 0, c4w = 0;
            int totalErrors = 0, totalWarnings = 0, totalAutoFix = 0;
            for (int i = 0; i < findings.Count; i++)
            {
                var f = findings[i];
                bool isErr = f.Severity == "error";
                if (isErr) totalErrors++; else totalWarnings++;
                if (f.AutoFixable) totalAutoFix++;
                switch (f.Pillar)
                {
                    case "placement_schema": if (isErr) c1e++; else c1w++; break;
                    case "profile_dialogue": if (isErr) c2e++; else c2w++; break;
                    case "lore_interfaces": if (isErr) c3e++; else c3w++; break;
                    case "token_ops": if (isErr) c4e++; else c4w++; break;
                }
            }

            int p1Score = Math.Max(0, 100 - c1e * 25 - c1w * 10);
            int p2Score = Math.Max(0, 100 - c2e * 20 - c2w * 8);
            int p3Score = Math.Max(0, 100 - c3e * 25 - c3w * 7);
            int p4Score = budget.IsOverBudget
                ? Math.Max(0, 100 - Math.Min(60, Math.Max(15, (int)Math.Round((budget.OverBudgetTokens / (double)budget.DailyTokenCap) * 80.0, MidpointRounding.AwayFromZero))))
                : 100;

            int rawWeighted = (int)Math.Round((p1Score * 30 + p2Score * 25 + p3Score * 25 + p4Score * 20) / 100.0, MidpointRounding.AwayFromZero);
            int readinessScore = totalErrors > 0 ? Math.Min(rawWeighted, 74) : rawWeighted;
            string grade = GradeForCastScore(readinessScore);
            bool readyForRelease = totalErrors == 0 && readinessScore >= 80;

            var rep = new StudioCastReleaseGateReport
            {
                NpcCount = npcs.Count,
                EnabledCount = audit.EnabledCount,
                LorePoolCount = pools.Count,
                ReadinessScore = readinessScore,
                Grade = grade,
                ReadyForRelease = readyForRelease,
                ErrorCount = totalErrors,
                WarningCount = totalWarnings,
                AutoFixableCount = totalAutoFix,
                Audit = audit,
                Budget = budget,
                NextPriorityAction = findings.Count > 0
                    ? findings[0].Message
                    : "Cast pack meets all placement, profile, lore, and token-budget release gates.",
            };

            string fbPct = budget.FallbackCoveragePct.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            string lorePct = budget.LoreCoveragePct.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            string utilPct = budget.BudgetUtilizationPct.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

            rep.Pillars.Add(new StudioCastReleaseGatePillar
            {
                Id = "placement_schema",
                Label = "Placement & Schema",
                Weight = 30,
                Score = p1Score,
                ErrorCount = c1e,
                WarningCount = c1w,
                Summary = (c1e == 0 && c1w == 0)
                    ? $"{npcs.Count} cast member(s) cleanly placed"
                    : $"{c1e} placement/schema error(s)",
            });
            rep.Pillars.Add(new StudioCastReleaseGatePillar
            {
                Id = "profile_dialogue",
                Label = "Profile & Voice",
                Weight = 25,
                Score = p2Score,
                ErrorCount = c2e,
                WarningCount = c2w,
                Summary = c2w == 0
                    ? $"Fallbacks {fbPct}% · distinct personas"
                    : $"{c2w} profile/fallback warning(s)",
            });
            rep.Pillars.Add(new StudioCastReleaseGatePillar
            {
                Id = "lore_interfaces",
                Label = "Lore & Interfaces",
                Weight = 25,
                Score = p3Score,
                ErrorCount = c3e,
                WarningCount = c3w,
                Summary = (c3e == 0 && c3w == 0)
                    ? $"Lore {lorePct}% · commands synced"
                    : $"{c3e} command err · {c3w} lore/cmd warn",
            });
            rep.Pillars.Add(new StudioCastReleaseGatePillar
            {
                Id = "token_ops",
                Label = "LLM Token Ops",
                Weight = 20,
                Score = p4Score,
                ErrorCount = c4e,
                WarningCount = c4w,
                Summary = $"{budget.TotalDailyTokens}/{budget.DailyTokenCap} tok/day ({utilPct}%)",
            });
            rep.Findings.AddRange(findings);
            return rep;
        }

        public static StudioCastPackFullHealResult HealPackFull(
            JsonNode doc,
            ContentStudioCatalog catalog = null,
            long dailyTokenCap = DefaultDailyTokenCap)
        {
            var before = AnalyzeReleaseGate(doc, catalog, dailyTokenCap);
            var cloned = doc != null ? doc.Clone() : JsonNode.NewObject();
            if (before.AutoFixableCount == 0 || doc == null || !doc.IsObject)
            {
                return new StudioCastPackFullHealResult
                {
                    Doc = cloned,
                    Changed = false,
                    BeforeReadiness = before,
                    AfterReadiness = before,
                    Summary = "Cast pack already satisfies all auto-fixable release gates.",
                };
            }

            var workingDoc = cloned;
            var npcs = TacSimContentStudioModel.ExtractNpcModels(workingDoc);
            var pools = TacSimContentStudioModel.ExtractLorePools(workingDoc);
            npcs.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));
            pools.Sort((a, b) => string.CompareOrdinal(a.EntryId, b.EntryId));

            var stationRoomsByPack = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var stationPackIds = new List<string>();
            if (catalog != null && catalog.Stations != null)
            {
                for (int i = 0; i < catalog.Stations.Count; i++)
                {
                    var st = catalog.Stations[i];
                    if (st == null || string.IsNullOrEmpty(st.PackId) || st.Rooms.Count == 0) continue;
                    var list = new List<string>(st.Rooms.Count);
                    for (int r = 0; r < st.Rooms.Count; r++) list.Add(st.Rooms[r].Id);
                    stationRoomsByPack[st.PackId] = list;
                    stationPackIds.Add(st.PackId);
                }
            }
            stationPackIds.Sort(StringComparer.Ordinal);
            string fallbackStationPackId = stationPackIds.Count > 0 ? stationPackIds[0] : string.Empty;

            int placementRepaired = 0;
            int profilesEnriched = 0;
            int lorePoolsSeeded = 0;
            var dirtyNpcIds = new HashSet<string>(StringComparer.Ordinal);

            var entriesObj = workingDoc["entries"] != null && workingDoc["entries"].IsObject
                ? workingDoc["entries"].AsObject()
                : null;
            if (entriesObj != null)
            {
                for (int i = 0; i < pools.Count; i++)
                {
                    var pool = pools[i];
                    if (!entriesObj.TryGetValue(pool.EntryId, out var entryNode) || entryNode == null || !entryNode.IsObject) continue;
                    var defNode = entryNode["def"];
                    if (defNode == null || !defNode.IsObject) continue;
                    var defObj = defNode.AsObject();

                    if (string.IsNullOrWhiteSpace(pool.Tag))
                    {
                        string derived = (pool.EntryId.StartsWith("lore.", StringComparison.Ordinal)
                            ? pool.EntryId.Substring(5)
                            : pool.EntryId).Trim();
                        if (string.IsNullOrEmpty(derived)) derived = "station_lore";
                        defObj["tag"] = JsonNode.FromString(derived);
                        pool.Tag = derived;
                        placementRepaired++;
                    }

                    if (pool.Entries.Count == 0)
                    {
                        string tagLabel = HumanizeCastSlug(pool.Tag);
                        var factObj = JsonNode.NewObject();
                        var factDict = factObj.AsObject();
                        factDict["tier"] = JsonNode.FromString("public");
                        factDict["subject"] = JsonNode.FromString($"{tagLabel} overview");
                        factDict["fact"] = JsonNode.FromString($"Publicly posted corridor briefing covering {pool.Tag} operations and standing notices.");
                        var arr = JsonNode.NewArray();
                        arr.AsArray().Add(factObj);
                        defObj["entries"] = arr;
                        pool.Entries.Add(new StudioLoreFact
                        {
                            Tier = "public",
                            Subject = $"{tagLabel} overview",
                            Fact = $"Publicly posted corridor briefing covering {pool.Tag} operations and standing notices.",
                            Source = string.Empty,
                        });
                        lorePoolsSeeded++;
                    }
                }
            }

            var seenPersonas = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < npcs.Count; i++)
            {
                var npc = npcs[i];
                if (string.IsNullOrWhiteSpace(npc.Name))
                {
                    npc.Name = HumanizeCastSlug(npc.EntryId);
                    dirtyNpcIds.Add(npc.EntryId);
                    placementRepaired++;
                }

                if (!string.IsNullOrEmpty(fallbackStationPackId))
                {
                    string roomNorm = !string.IsNullOrEmpty(npc.RoomPack) && npc.Room.StartsWith(npc.RoomPack + ".", StringComparison.Ordinal)
                        ? npc.Room.Substring(npc.RoomPack.Length + 1)
                        : npc.Room;
                    if (!stationRoomsByPack.TryGetValue(npc.RoomPack, out var rooms))
                    {
                        npc.RoomPack = fallbackStationPackId;
                        npc.Room = PickBestCastAnchorRoom(stationRoomsByPack[fallbackStationPackId]);
                        dirtyNpcIds.Add(npc.EntryId);
                        placementRepaired++;
                    }
                    else if (!rooms.Contains(npc.Room) && !rooms.Contains(roomNorm))
                    {
                        npc.Room = PickBestCastAnchorRoom(rooms);
                        dirtyNpcIds.Add(npc.EntryId);
                        placementRepaired++;
                    }
                }

                if (((npc.Persona ?? string.Empty).Trim()).Length < 12)
                {
                    string label = string.IsNullOrWhiteSpace(npc.Name) ? npc.EntryId : npc.Name.Trim();
                    string roleDesc = npc.Role == "crew"
                        ? "belt-rated working hand"
                        : npc.Role == "passenger"
                            ? "corridor traveler waiting on transit"
                            : "station regular keeping the watch";
                    string roomRef = string.IsNullOrEmpty(npc.Room) ? "the concourse" : npc.Room;
                    npc.Persona = $"{label} is a practical {roleDesc} stationed around {roomRef}.";
                    dirtyNpcIds.Add(npc.EntryId);
                    profilesEnriched++;
                }

                string normPersona = (npc.Persona ?? string.Empty).Trim().ToLowerInvariant();
                if (normPersona.Length >= 20 && seenPersonas.Contains(normPersona))
                {
                    string label = string.IsNullOrWhiteSpace(npc.Name) ? npc.EntryId : npc.Name.Trim();
                    string roomLabel = string.IsNullOrEmpty(npc.Room) ? npc.EntryId : npc.Room;
                    string candidate = $"{(npc.Persona ?? string.Empty).Trim()} Keeps shift watch near {roomLabel} ({label}).";
                    while (seenPersonas.Contains(candidate.Trim().ToLowerInvariant()))
                    {
                        candidate = $"{candidate} ({npc.EntryId})";
                    }
                    npc.Persona = candidate;
                    dirtyNpcIds.Add(npc.EntryId);
                    profilesEnriched++;
                }
                string finalNorm = (npc.Persona ?? string.Empty).Trim().ToLowerInvariant();
                if (finalNorm.Length >= 20) seenPersonas.Add(finalNorm);

                if (string.IsNullOrWhiteSpace(npc.SpeechStyle))
                {
                    npc.SpeechStyle = "Plain, direct, and grounded in working 2350 corridor trade.";
                    dirtyNpcIds.Add(npc.EntryId);
                    profilesEnriched++;
                }
            }

            for (int i = 0; i < npcs.Count; i++)
            {
                if (dirtyNpcIds.Contains(npcs[i].EntryId))
                    workingDoc = TacSimContentStudioModel.ApplyNpcModelToDoc(workingDoc, npcs[i]);
            }

            workingDoc = HealPackHygieneAndBudget(workingDoc, catalog, out var hygieneRes, dailyTokenCap);
            int hygieneActions =
                hygieneRes.CommandsFixed +
                hygieneRes.FallbacksAdded +
                hygieneRes.OrphanPoolsBound +
                hygieneRes.DanglingTagsPruned +
                hygieneRes.TokenBudgetsScaled;

            int totalActions = placementRepaired + profilesEnriched + lorePoolsSeeded + hygieneActions;
            bool changed = totalActions > 0;
            var after = changed ? AnalyzeReleaseGate(workingDoc, catalog, dailyTokenCap) : before;

            return new StudioCastPackFullHealResult
            {
                Doc = workingDoc,
                Changed = changed,
                PlacementRepaired = placementRepaired,
                ProfilesEnriched = profilesEnriched,
                LorePoolsSeeded = lorePoolsSeeded,
                HygieneActions = hygieneActions,
                TotalActions = totalActions,
                BeforeReadiness = before,
                AfterReadiness = after,
                Summary = changed
                    ? $"Healed cast pack ({totalActions} action(s): Grade {before.Grade} {before.ReadinessScore}% -> Grade {after.Grade} {after.ReadinessScore}%)."
                    : "Cast pack already satisfies all auto-fixable release gates.",
            };
        }

        public sealed class StudioCatalogHubStaffingRow
        {
            public string PackId = string.Empty;
            public string StationName = string.Empty;
            public bool HasPort;
            public int RoomCount;
            public int StorefrontCount;
            public int NpcCount;
            public int StationRoleCount;
            public int CrewCount;
            public int PassengerCount;
            public int QuestGiverCount;
            public int CodeBoundCount;
            public double StaffingRatio;
            public string Status = "staffed"; // "unstaffed" | "understaffed" | "staffed"
            public string RecommendedAction = string.Empty;
        }

        public sealed class StudioCatalogCastCoverageFinding
        {
            public string Severity = "warning";
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioCatalogCastCoverageReport
        {
            public int TotalStations;
            public int StaffedStationCount;
            public int UnstaffedStationCount;
            public int UnderstaffedStationCount;
            public int UnstaffedPortHubCount;
            public int StationCoveragePct = 100;
            public int TotalNpcs;
            public int StationRoleNpcs;
            public int CrewNpcs;
            public int PassengerNpcs;
            public int QuestGiverNpcs;
            public int CodeBoundNpcs;
            public int ErrorCount;
            public int WarningCount;
            public int CoverageScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public readonly List<StudioCatalogHubStaffingRow> Hubs = new List<StudioCatalogHubStaffingRow>();
            public readonly List<StudioCatalogCastCoverageFinding> Findings = new List<StudioCatalogCastCoverageFinding>();
            public string Summary = string.Empty;
            public string Markdown = string.Empty;
        }

        private static int HubStatusRank(string status)
        {
            if (status == "unstaffed") return 0;
            if (status == "understaffed") return 1;
            return 2;
        }

        /// <summary>
        /// Audit NPC & Hub staffing coverage across the entire Content Studio catalog.
        /// </summary>
        public static StudioCatalogCastCoverageReport AuditCatalogCastCoverage(ContentStudioCatalog catalog)
        {
            var rep = new StudioCatalogCastCoverageReport();
            var stations = catalog != null && catalog.Stations != null ? catalog.Stations : new List<StudioStationEntry>();
            var ports = catalog != null && catalog.Ports != null ? catalog.Ports : new List<StudioPortEntry>();
            var npcs = catalog != null && catalog.Npcs != null ? catalog.Npcs : new List<StudioNpcCatalogEntry>();

            var portStationIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ports.Count; i++)
            {
                string area = (ports[i].Area ?? string.Empty).Trim();
                string venue = (ports[i].Venue ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(area)) portStationIds.Add(area);
                if (!string.IsNullOrEmpty(venue)) portStationIds.Add(venue);
            }

            var stationRoomsByPack = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < stations.Count; i++)
            {
                string pk = (stations[i].PackId ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(pk)) continue;
                var set = new HashSet<string>(StringComparer.Ordinal);
                for (int r = 0; r < stations[i].Rooms.Count; r++)
                {
                    string rid = (stations[i].Rooms[r].Id ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(rid)) set.Add(rid);
                }
                stationRoomsByPack[pk] = set;
            }

            var npcsByStation = new Dictionary<string, List<StudioNpcCatalogEntry>>(StringComparer.Ordinal);
            var entryIdsByNormName = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            for (int i = 0; i < npcs.Count; i++)
            {
                var npc = npcs[i];
                string role = (npc.Role ?? "station").Trim();
                if (role == "crew") rep.CrewNpcs++;
                else if (role == "passenger") rep.PassengerNpcs++;
                else rep.StationRoleNpcs++;

                bool isQuestGiver = npc.QuestCount > 0 || npc.Interfaces.Contains("quest");
                if (isQuestGiver) rep.QuestGiverNpcs++;
                if (npc.CodeBound) rep.CodeBoundNpcs++;

                string rp = (npc.RoomPack ?? string.Empty).Trim();
                string rm = (npc.Room ?? string.Empty).Trim();
                string entryId = !string.IsNullOrWhiteSpace(npc.EntryId) ? npc.EntryId.Trim() : "npc.unknown";

                if (!string.IsNullOrEmpty(rp))
                {
                    if (!npcsByStation.TryGetValue(rp, out var bucket))
                    {
                        bucket = new List<StudioNpcCatalogEntry>();
                        npcsByStation[rp] = bucket;
                    }
                    bucket.Add(npc);
                }

                if (stations.Count > 0 && !string.IsNullOrEmpty(rp))
                {
                    if (!stationRoomsByPack.TryGetValue(rp, out var roomSet))
                    {
                        rep.Findings.Add(new StudioCatalogCastCoverageFinding
                        {
                            Severity = "error",
                            Code = "ORPHAN_NPC_STATION",
                            TargetId = entryId,
                            Message = $"Cast member '{entryId}' references unknown station pack '{rp}'.",
                        });
                    }
                    else if (roomSet.Count > 0 && !string.IsNullOrEmpty(rm))
                    {
                        string stripped = rm.StartsWith(rp + ".", StringComparison.Ordinal)
                            ? rm.Substring(rp.Length + 1)
                            : rm;
                        if (!roomSet.Contains(rm) && !roomSet.Contains(stripped))
                        {
                            rep.Findings.Add(new StudioCatalogCastCoverageFinding
                            {
                                Severity = "error",
                                Code = "ORPHAN_NPC_ROOM",
                                TargetId = entryId,
                                Message = $"Cast member '{entryId}' references missing room '{rm}' on '{rp}'.",
                            });
                        }
                    }
                }

                string normName = (npc.Name ?? string.Empty).Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(normName))
                {
                    if (!entryIdsByNormName.TryGetValue(normName, out var ids))
                    {
                        ids = new List<string>();
                        entryIdsByNormName[normName] = ids;
                    }
                    ids.Add(entryId);
                }
            }

            foreach (var kv in entryIdsByNormName)
            {
                if (kv.Value.Count >= 2)
                {
                    var sortedIds = new List<string>(kv.Value);
                    sortedIds.Sort(StringComparer.Ordinal);
                    rep.Findings.Add(new StudioCatalogCastCoverageFinding
                    {
                        Severity = "warning",
                        Code = "DUPLICATE_NPC_NAME",
                        TargetId = kv.Key,
                        Message = $"Duplicate NPC display name '{kv.Key}' shared by {string.Join(", ", sortedIds)}.",
                    });
                }
            }

            for (int i = 0; i < stations.Count; i++)
            {
                var st = stations[i];
                string packId = (st.PackId ?? string.Empty).Trim();
                string stationName = !string.IsNullOrWhiteSpace(st.Name) ? st.Name.Trim() : packId;
                bool hasPort = portStationIds.Contains(packId);
                int roomCount = st.Rooms.Count;
                int storefrontCount = st.Items.Count;
                npcsByStation.TryGetValue(packId, out var stNpcs);
                int npcCount = stNpcs != null ? stNpcs.Count : 0;

                int stRole = 0, stCrew = 0, stPax = 0, stQuest = 0, stCode = 0;
                if (stNpcs != null)
                {
                    for (int ni = 0; ni < stNpcs.Count; ni++)
                    {
                        var n = stNpcs[ni];
                        string r = (n.Role ?? "station").Trim();
                        if (r == "crew") stCrew++;
                        else if (r == "passenger") stPax++;
                        else stRole++;
                        if (n.QuestCount > 0 || n.Interfaces.Contains("quest")) stQuest++;
                        if (n.CodeBound) stCode++;
                    }
                }

                double staffingRatio = roomCount > 0
                    ? Math.Round((double)npcCount / roomCount, 2, MidpointRounding.AwayFromZero)
                    : 0.0;

                string status;
                if (npcCount == 0)
                {
                    status = "unstaffed";
                    rep.UnstaffedStationCount++;
                    if (hasPort)
                    {
                        rep.UnstaffedPortHubCount++;
                        rep.Findings.Add(new StudioCatalogCastCoverageFinding
                        {
                            Severity = "error",
                            Code = "UNSTAFFED_PORT_HUB",
                            TargetId = packId,
                            Message = $"Active trade port station '{packId}' has zero cast NPCs.",
                        });
                    }
                    else
                    {
                        rep.Findings.Add(new StudioCatalogCastCoverageFinding
                        {
                            Severity = "warning",
                            Code = "UNSTAFFED_STATION",
                            TargetId = packId,
                            Message = $"Station '{packId}' has zero cast NPCs.",
                        });
                    }
                }
                else if ((hasPort && npcCount < 2) || (npcCount == 1 && roomCount >= 4))
                {
                    status = "understaffed";
                    rep.StaffedStationCount++;
                    rep.UnderstaffedStationCount++;
                    if (hasPort)
                    {
                        rep.Findings.Add(new StudioCatalogCastCoverageFinding
                        {
                            Severity = "warning",
                            Code = "UNDERSTAFFED_PORT_HUB",
                            TargetId = packId,
                            Message = $"Trade port station '{packId}' has only {npcCount} cast NPC (recommended 2+).",
                        });
                    }
                }
                else
                {
                    status = "staffed";
                    rep.StaffedStationCount++;
                }

                string recAction;
                if (status == "unstaffed")
                    recAction = hasPort ? "Author cast pack for active trade port hub" : "Add station regulars to populate rooms";
                else if (status == "understaffed")
                    recAction = hasPort ? "Add second cast regular / broker for port traffic" : "Add another NPC to balance multi-room coverage";
                else if (stQuest == 0 && hasPort)
                    recAction = "Wire a quest giver for port arrival guidance";
                else
                    recAction = "Hub cast coverage met";

                rep.Hubs.Add(new StudioCatalogHubStaffingRow
                {
                    PackId = packId,
                    StationName = stationName,
                    HasPort = hasPort,
                    RoomCount = roomCount,
                    StorefrontCount = storefrontCount,
                    NpcCount = npcCount,
                    StationRoleCount = stRole,
                    CrewCount = stCrew,
                    PassengerCount = stPax,
                    QuestGiverCount = stQuest,
                    CodeBoundCount = stCode,
                    StaffingRatio = staffingRatio,
                    Status = status,
                    RecommendedAction = recAction,
                });
            }

            if (stations.Count > 0 && rep.CrewNpcs == 0)
            {
                rep.Findings.Add(new StudioCatalogCastCoverageFinding
                {
                    Severity = "warning",
                    Code = "MISSING_CREW_POOL",
                    TargetId = "catalog",
                    Message = "Catalog has zero hireable crew-role NPCs.",
                });
            }
            if (stations.Count > 0 && rep.PassengerNpcs == 0)
            {
                rep.Findings.Add(new StudioCatalogCastCoverageFinding
                {
                    Severity = "warning",
                    Code = "MISSING_PASSENGER_POOL",
                    TargetId = "catalog",
                    Message = "Catalog has zero charter passenger-role NPCs.",
                });
            }

            rep.Findings.Sort((a, b) =>
            {
                int sev = (a.Severity == "error" ? 0 : 1).CompareTo(b.Severity == "error" ? 0 : 1);
                if (sev != 0) return sev;
                int c = string.CompareOrdinal(a.Code, b.Code);
                if (c != 0) return c;
                int t = string.CompareOrdinal(a.TargetId, b.TargetId);
                if (t != 0) return t;
                return string.CompareOrdinal(a.Message, b.Message);
            });

            rep.Hubs.Sort((a, b) =>
            {
                int sr = HubStatusRank(a.Status).CompareTo(HubStatusRank(b.Status));
                if (sr != 0) return sr;
                if (a.HasPort != b.HasPort) return a.HasPort ? -1 : 1;
                int nc = a.NpcCount.CompareTo(b.NpcCount);
                if (nc != 0) return nc;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            rep.TotalStations = rep.Hubs.Count;
            rep.TotalNpcs = npcs.Count;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") rep.ErrorCount++;
                else rep.WarningCount++;
            }

            if (rep.TotalStations == 0 && rep.TotalNpcs == 0)
            {
                rep.StationCoveragePct = 100;
                rep.CoverageScore = 100;
                rep.Grade = "A";
                rep.ReadyForRelease = true;
                rep.Summary = "No stations or NPCs in catalog to audit.";
            }
            else
            {
                rep.StationCoveragePct = rep.TotalStations > 0
                    ? (int)Math.Round((rep.StaffedStationCount * 100.0) / rep.TotalStations, MidpointRounding.AwayFromZero)
                    : 100;
                int rawScore = Math.Max(0, 100 - rep.ErrorCount * 18 - rep.WarningCount * 6);
                rep.CoverageScore = rep.ErrorCount > 0 ? Math.Min(rawScore, 74) : rawScore;
                rep.Grade = GradeForCastScore(rep.CoverageScore);
                rep.ReadyForRelease = rep.ErrorCount == 0 && rep.CoverageScore >= 80;
                rep.Summary = $"Catalog Cast Coverage {rep.Grade} ({rep.CoverageScore}%): {rep.TotalNpcs} NPC(s) ({rep.StationRoleNpcs} station / {rep.CrewNpcs} crew / {rep.PassengerNpcs} pax) across {rep.StaffedStationCount}/{rep.TotalStations} station(s) · {rep.ErrorCount} err / {rep.WarningCount} warn.";
            }

            var sb = new StringBuilder();
            sb.Append("### Catalog NPC & Hub Staffing Coverage Matrix\n\n");
            sb.Append(rep.Summary);
            if (rep.Hubs.Count > 0)
            {
                sb.Append("\n\n| Station | Port | Rooms | NPCs | Quest Givers | Status | Next Action |\n");
                sb.Append("| --- | :---: | ---: | ---: | ---: | :---: | --- |");
                for (int i = 0; i < rep.Hubs.Count; i++)
                {
                    var h = rep.Hubs[i];
                    sb.Append($"\n| {h.PackId} | {(h.HasPort ? "yes" : "no")} | {h.RoomCount} | {h.NpcCount} | {h.QuestGiverCount} | {h.Status} | {h.RecommendedAction} |");
                }
            }
            rep.Markdown = sb.ToString();
            return rep;
        }
    }
}
