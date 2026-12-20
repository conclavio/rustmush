// Unity Content Studio Cast Pack Audit, Lore-Pool Coverage Matrix & Pack-Wide
// Interface Command Synchronizer — parity with web/src/lib/content/cast-pack-audit.ts (PR 39).
using System;
using System.Collections.Generic;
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
    }
}
