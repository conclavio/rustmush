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
    }
}
