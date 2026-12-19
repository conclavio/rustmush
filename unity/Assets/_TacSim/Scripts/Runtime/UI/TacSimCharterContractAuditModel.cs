// Unity Content Studio Crew Offer & Passenger Charter Contract Integrity Auditor
// — parity with web/src/lib/content/charter-contract-audit.ts (PR 54).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioCharterFinding
    {
        public string Severity = "warn";
        public string Code = string.Empty;
        public string EntryId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioCrewContractSummary
    {
        public string EntryId = string.Empty;
        public string NpcId = string.Empty;
        public string Port = string.Empty;
        public string MissionScope = "crew_for_hire";
        public readonly List<string> Duties = new List<string>();
    }

    public sealed class StudioPassengerContractSummary
    {
        public string EntryId = string.Empty;
        public string NpcId = string.Empty;
        public string Origin = string.Empty;
        public string Destination = string.Empty;
        public long OpeningFareCr;
        public long MaxFareCr;
        public long FundingCr;
    }

    public sealed class StudioCharterContractAuditReport
    {
        public int CrewCount;
        public int PassengerCount;
        public int MiningDuties;
        public int CombatDuties;
        public int RecoveryDuties;
        public int TechnicianDuties;
        public long TotalPassengerFundingCr;
        public readonly List<StudioCrewContractSummary> CrewContracts = new List<StudioCrewContractSummary>();
        public readonly List<StudioPassengerContractSummary> PassengerContracts = new List<StudioPassengerContractSummary>();
        public readonly List<StudioCharterFinding> Findings = new List<StudioCharterFinding>();
        public int ErrorCount;
        public int WarningCount;
        public int ContractScore = 100;
    }

    public static class TacSimCharterContractAuditModel
    {
        private static bool IsValidCrewDuty(string d) =>
            d == "mining" || d == "combat" || d == "recovery" || d == "technician";

        private static string NormalizeLocalNpcRef(string rawRef, string manifestId)
        {
            string trimmed = (rawRef ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed) || string.IsNullOrEmpty(manifestId)) return trimmed;
            string prefix = manifestId + ".";
            return trimmed.StartsWith(prefix, StringComparison.Ordinal)
                ? trimmed.Substring(prefix.Length)
                : trimmed;
        }

        public static StudioCharterContractAuditReport Audit(JsonNode doc, IReadOnlyList<StudioPortEntry> ports = null)
        {
            var rep = new StudioCharterContractAuditReport();
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return rep;

            string manifestId = doc["manifest"].IsObject ? doc["manifest"].Str("id", string.Empty).Trim() : string.Empty;
            var entries = doc["entries"].AsObject();
            var npcCmds = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var kv in entries)
            {
                if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "npc") continue;
                var cmds = new HashSet<string>(StringComparer.Ordinal);
                var prof = kv.Value["def"]["profile"];
                var arr = prof.IsObject ? prof["command_refs"].AsArray() : null;
                if (arr != null)
                {
                    for (int i = 0; i < arr.Count; i++)
                        if (arr[i].Kind == JsonKind.String) cmds.Add(arr[i].AsString().Trim());
                }
                npcCmds[kv.Key] = cmds;
            }

            var knownPorts = new HashSet<string>(StringComparer.Ordinal);
            if (ports != null)
            {
                for (int i = 0; i < ports.Count; i++)
                {
                    if (!string.IsNullOrEmpty(ports[i].Id)) knownPorts.Add(ports[i].Id);
                    if (!string.IsNullOrEmpty(ports[i].Venue)) knownPorts.Add(ports[i].Venue);
                    if (!string.IsNullOrEmpty(ports[i].Location)) knownPorts.Add(ports[i].Location);
                }
            }

            foreach (var kv in entries)
            {
                if (!kv.Value.IsObject) continue;
                string kind = kv.Value.Str("kind", string.Empty);
                var def = kv.Value["def"];
                if (!def.IsObject) continue;

                if (kind == "crew_offer" || kind == "crew_for_hire")
                {
                    rep.CrewCount++;
                    string npcId = NormalizeLocalNpcRef(def.Str("npc", string.Empty), manifestId);
                    var terms = (kind == "crew_offer" && def["terms"].IsObject) ? def["terms"] : def;
                    string port = terms.Str("port", string.Empty).Trim();
                    string missionScope = terms.Str("mission_scope", "crew_for_hire");
                    var duties = terms["duties"].AsArray();
                    int dutyCount = 0;
                    var seenDuties = new HashSet<string>(StringComparer.Ordinal);
                    var crewRow = new StudioCrewContractSummary
                    {
                        EntryId = kv.Key,
                        NpcId = npcId,
                        Port = port,
                        MissionScope = missionScope,
                    };
                    if (duties != null)
                    {
                        for (int i = 0; i < duties.Count; i++)
                        {
                            string d = duties[i].Kind == JsonKind.String ? duties[i].AsString().Trim() : string.Empty;
                            if (string.IsNullOrEmpty(d)) continue;
                            dutyCount++;
                            crewRow.Duties.Add(d);
                            if (d == "mining") rep.MiningDuties++;
                            else if (d == "combat") rep.CombatDuties++;
                            else if (d == "recovery") rep.RecoveryDuties++;
                            else if (d == "technician") rep.TechnicianDuties++;

                            if (!IsValidCrewDuty(d))
                                AddFinding(rep, "error", "UNKNOWN_CREW_DUTY", kv.Key, $"Crew contract '{kv.Key}' declares unknown duty '{d}'.");
                            else if (!seenDuties.Add(d))
                                AddFinding(rep, "warn", "DUPLICATE_CREW_DUTY", kv.Key, $"Crew contract '{kv.Key}' lists duplicate duty '{d}'.");
                        }
                    }
                    rep.CrewContracts.Add(crewRow);

                    if (string.IsNullOrEmpty(npcId) || !npcCmds.TryGetValue(npcId, out var cmds))
                        AddFinding(rep, "error", "ORPHAN_CONTRACT_NPC", kv.Key, $"Crew contract '{kv.Key}' references missing character '{npcId}'.");
                    else if (!cmds.Contains("+sortie") && !cmds.Contains("+crew"))
                        AddFinding(rep, "warn", "MISSING_CHARTER_COMMAND", kv.Key, $"Crew character '{npcId}' lacks '+sortie' or '+crew' command ref.");

                    if (dutyCount == 0)
                        AddFinding(rep, "error", "EMPTY_CREW_DUTIES", kv.Key, $"Crew contract '{kv.Key}' declares zero duties.");
                    if (knownPorts.Count > 0 && (string.IsNullOrEmpty(port) || !knownPorts.Contains(port)))
                        AddFinding(rep, "warn", "UNKNOWN_CONTRACT_PORT", kv.Key, $"Crew contract '{kv.Key}' port '{port}' not found in corridor catalog.");
                }
                else if (kind == "passenger")
                {
                    rep.PassengerCount++;
                    string npcId = NormalizeLocalNpcRef(def.Str("npc", string.Empty), manifestId);
                    string origin = def.Str("origin", string.Empty).Trim();
                    string dest = def.Str("destination", string.Empty).Trim();

                    long openMinor = HasNum(def, "opening_fare_minor")
                        ? (long)Math.Round(def.Double("opening_fare_minor", 0.0), MidpointRounding.AwayFromZero)
                        : (long)Math.Round(def.Double("fare_minor", 0.0), MidpointRounding.AwayFromZero);
                    long maxMinor = HasNum(def, "max_fare_minor")
                        ? (long)Math.Round(def.Double("max_fare_minor", 0.0), MidpointRounding.AwayFromZero)
                        : openMinor;
                    long fundMinor = HasNum(def, "funding_minor")
                        ? (long)Math.Round(def.Double("funding_minor", 0.0), MidpointRounding.AwayFromZero)
                        : maxMinor;

                    long fundCr = (long)Math.Round(fundMinor / 100.0, MidpointRounding.AwayFromZero);
                    long openCr = (long)Math.Round(openMinor / 100.0, MidpointRounding.AwayFromZero);
                    long maxCr = (long)Math.Round(maxMinor / 100.0, MidpointRounding.AwayFromZero);
                    rep.TotalPassengerFundingCr += Math.Max(0L, fundCr);
                    rep.PassengerContracts.Add(new StudioPassengerContractSummary
                    {
                        EntryId = kv.Key,
                        NpcId = npcId,
                        Origin = origin,
                        Destination = dest,
                        OpeningFareCr = openCr,
                        MaxFareCr = maxCr,
                        FundingCr = fundCr,
                    });

                    if (string.IsNullOrEmpty(npcId) || !npcCmds.TryGetValue(npcId, out var cmds))
                        AddFinding(rep, "error", "ORPHAN_CONTRACT_NPC", kv.Key, $"Passenger '{kv.Key}' references missing character '{npcId}'.");
                    else if (!cmds.Contains("+passage"))
                        AddFinding(rep, "warn", "MISSING_CHARTER_COMMAND", kv.Key, $"Passenger character '{npcId}' lacks '+passage' command ref.");

                    if (string.IsNullOrEmpty(origin) || string.IsNullOrEmpty(dest))
                        AddFinding(rep, "error", "MISSING_CONTRACT_PORT", kv.Key, $"Passenger '{kv.Key}' requires both origin and destination ports.");
                    else if (origin == dest)
                        AddFinding(rep, "error", "SAME_ORIGIN_DESTINATION", kv.Key, $"Passenger '{kv.Key}' origin and destination are identical ('{origin}').");
                    if (openMinor <= 0L || maxMinor < openMinor)
                        AddFinding(rep, "error", "INVERTED_FARE_BAND", kv.Key, $"Passenger '{kv.Key}' opening fare ({openCr} cr) exceeds max fare ({maxCr} cr).");
                    if (fundMinor < maxMinor)
                        AddFinding(rep, "error", "UNFUNDED_MAX_FARE", kv.Key, $"Passenger '{kv.Key}' max fare ({maxCr} cr) exceeds funded bankroll ({fundCr} cr).");
                    if (knownPorts.Count > 0)
                    {
                        if (!string.IsNullOrEmpty(origin) && !knownPorts.Contains(origin))
                            AddFinding(rep, "warn", "UNKNOWN_CONTRACT_PORT", kv.Key, $"Passenger '{kv.Key}' origin '{origin}' unknown.");
                        if (!string.IsNullOrEmpty(dest) && !knownPorts.Contains(dest))
                            AddFinding(rep, "warn", "UNKNOWN_CONTRACT_PORT", kv.Key, $"Passenger '{kv.Key}' destination '{dest}' unknown.");
                    }
                }
            }

            rep.ContractScore = Math.Max(0, 100 - rep.ErrorCount * 20 - rep.WarningCount * 8);
            return rep;
        }

        public static JsonNode Repair(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return doc;
            var next = doc.Clone();
            string manifestId = next["manifest"].IsObject ? next["manifest"].Str("id", string.Empty).Trim() : string.Empty;
            var entries = next["entries"];

            foreach (var kv in entries.AsObject())
            {
                var e = kv.Value;
                if (!e.IsObject || !e["def"].IsObject) continue;
                string kind = e.Str("kind", string.Empty);
                var def = e["def"];

                if (kind == "crew_offer" || kind == "crew_for_hire")
                {
                    var terms = (kind == "crew_offer" && def["terms"].IsObject) ? def["terms"] : def;
                    var duties = terms["duties"].AsArray();
                    var validUnique = new List<string>();
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    int rawCount = 0;
                    if (duties != null)
                    {
                        for (int i = 0; i < duties.Count; i++)
                        {
                            string d = duties[i].Kind == JsonKind.String ? duties[i].AsString().Trim() : string.Empty;
                            if (string.IsNullOrEmpty(d)) continue;
                            rawCount++;
                            if (IsValidCrewDuty(d) && seen.Add(d)) validUnique.Add(d);
                        }
                    }
                    if (validUnique.Count == 0)
                    {
                        var arr = JsonNode.NewArray();
                        arr.Add(JsonNode.FromString("recovery"));
                        terms["duties"] = arr;
                        fixedCount++;
                    }
                    else if (validUnique.Count != rawCount || (duties != null && duties.Count != validUnique.Count))
                    {
                        var arr = JsonNode.NewArray();
                        for (int i = 0; i < validUnique.Count; i++) arr.Add(JsonNode.FromString(validUnique[i]));
                        terms["duties"] = arr;
                        fixedCount++;
                    }
                    EnsureNpcCommand(entries, NormalizeLocalNpcRef(def.Str("npc", string.Empty), manifestId), "+sortie", "+crew", ref fixedCount);
                }
                else if (kind == "passenger")
                {
                    string origin = def.Str("origin", string.Empty).Trim();
                    string dest = def.Str("destination", string.Empty).Trim();
                    if (string.IsNullOrEmpty(origin))
                    {
                        origin = dest == "ceres" ? "stickney" : "ceres";
                        def["origin"] = JsonNode.FromString(origin);
                        fixedCount++;
                    }
                    if (string.IsNullOrEmpty(dest))
                    {
                        dest = origin == "ceres" ? "stickney" : "ceres";
                        def["destination"] = JsonNode.FromString(dest);
                        fixedCount++;
                    }
                    if (origin == dest)
                    {
                        def["destination"] = JsonNode.FromString(origin == "ceres" ? "stickney" : "ceres");
                        fixedCount++;
                    }
                    if (HasNum(def, "opening_fare_minor"))
                    {
                        long openVal = (long)Math.Round(def.Double("opening_fare_minor", 0.0), MidpointRounding.AwayFromZero);
                        if (openVal <= 0L)
                        {
                            openVal = 30000L;
                            def["opening_fare_minor"] = JsonNode.FromLong(openVal);
                            fixedCount++;
                        }
                        long maxVal = HasNum(def, "max_fare_minor") ? (long)Math.Round(def.Double("max_fare_minor", 0.0), MidpointRounding.AwayFromZero) : openVal;
                        if (maxVal < openVal)
                        {
                            maxVal = openVal;
                            def["max_fare_minor"] = JsonNode.FromLong(maxVal);
                            fixedCount++;
                        }
                        if (HasNum(def, "funding_minor") && (long)Math.Round(def.Double("funding_minor", 0.0), MidpointRounding.AwayFromZero) < maxVal)
                        {
                            def["funding_minor"] = JsonNode.FromLong(maxVal);
                            fixedCount++;
                        }
                    }
                    else if (HasNum(def, "fare_minor"))
                    {
                        long openVal = (long)Math.Round(def.Double("fare_minor", 0.0), MidpointRounding.AwayFromZero);
                        if (openVal <= 0L)
                        {
                            openVal = 30000L;
                            def["fare_minor"] = JsonNode.FromLong(openVal);
                            fixedCount++;
                        }
                        long maxVal = HasNum(def, "max_fare_minor") ? (long)Math.Round(def.Double("max_fare_minor", 0.0), MidpointRounding.AwayFromZero) : openVal;
                        if (maxVal < openVal)
                        {
                            maxVal = openVal;
                            def["max_fare_minor"] = JsonNode.FromLong(maxVal);
                            fixedCount++;
                        }
                        if (HasNum(def, "funding_minor") && (long)Math.Round(def.Double("funding_minor", 0.0), MidpointRounding.AwayFromZero) < maxVal)
                        {
                            def["funding_minor"] = JsonNode.FromLong(maxVal);
                            fixedCount++;
                        }
                    }
                    else
                    {
                        def["opening_fare_minor"] = JsonNode.FromLong(30000L);
                        fixedCount++;
                        long maxVal = HasNum(def, "max_fare_minor") ? (long)Math.Round(def.Double("max_fare_minor", 0.0), MidpointRounding.AwayFromZero) : 50000L;
                        if (!HasNum(def, "max_fare_minor") || maxVal < 30000L)
                        {
                            maxVal = Math.Max(30000L, maxVal);
                            def["max_fare_minor"] = JsonNode.FromLong(maxVal);
                            fixedCount++;
                        }
                        if (HasNum(def, "funding_minor") && (long)Math.Round(def.Double("funding_minor", 0.0), MidpointRounding.AwayFromZero) < maxVal)
                        {
                            def["funding_minor"] = JsonNode.FromLong(maxVal);
                            fixedCount++;
                        }
                    }
                    EnsureNpcCommand(entries, NormalizeLocalNpcRef(def.Str("npc", string.Empty), manifestId), "+passage", null, ref fixedCount);
                }
            }
            return fixedCount > 0 ? next : doc;
        }

        private static bool HasNum(JsonNode obj, string key)
        {
            var n = obj[key];
            return n != null && (n.Kind == JsonKind.Int || n.Kind == JsonKind.Float);
        }

        private static void EnsureNpcCommand(JsonNode entries, string npcId, string cmd, string altCmd, ref int fixedCount)
        {
            if (string.IsNullOrEmpty(npcId)) return;
            var npc = entries[npcId];
            if (!npc.IsObject || npc.Str("kind", string.Empty) != "npc" || !npc["def"].IsObject) return;
            if (!npc["def"]["profile"].IsObject) npc["def"]["profile"] = JsonNode.NewObject();
            var prof = npc["def"]["profile"];
            var arr = prof["command_refs"].AsArray();
            if (arr == null)
            {
                var created = JsonNode.NewArray();
                created.Add(JsonNode.FromString(cmd));
                prof["command_refs"] = created;
                fixedCount++;
                return;
            }
            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i].Kind != JsonKind.String) continue;
                string v = arr[i].AsString().Trim();
                if (v == cmd || (!string.IsNullOrEmpty(altCmd) && v == altCmd)) return;
            }
            arr.Add(JsonNode.FromString(cmd));
            fixedCount++;
        }

        private static void AddFinding(StudioCharterContractAuditReport rep, string sev, string code, string eid, string msg)
        {
            rep.Findings.Add(new StudioCharterFinding { Severity = sev, Code = code, EntryId = eid, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }
    }
}
