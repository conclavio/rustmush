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

    public sealed class StudioCharterContractAuditReport
    {
        public int CrewCount;
        public int PassengerCount;
        public int MiningDuties;
        public int CombatDuties;
        public int RecoveryDuties;
        public long TotalPassengerFundingCr;
        public readonly List<StudioCharterFinding> Findings = new List<StudioCharterFinding>();
        public int ErrorCount;
        public int WarningCount;
        public int ContractScore = 100;
    }

    public static class TacSimCharterContractAuditModel
    {
        public static StudioCharterContractAuditReport Audit(JsonNode doc, IReadOnlyList<StudioPortEntry> ports = null)
        {
            var rep = new StudioCharterContractAuditReport();
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return rep;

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
                    string npcId = def.Str("npc", string.Empty).Trim();
                    var terms = (kind == "crew_offer" && def["terms"].IsObject) ? def["terms"] : def;
                    string port = terms.Str("port", string.Empty).Trim();
                    var duties = terms["duties"].AsArray();
                    int dutyCount = 0;
                    if (duties != null)
                    {
                        for (int i = 0; i < duties.Count; i++)
                        {
                            string d = duties[i].Kind == JsonKind.String ? duties[i].AsString().Trim() : string.Empty;
                            if (string.IsNullOrEmpty(d)) continue;
                            dutyCount++;
                            if (d == "mining") rep.MiningDuties++;
                            else if (d == "combat") rep.CombatDuties++;
                            else if (d == "recovery") rep.RecoveryDuties++;
                        }
                    }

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
                    string npcId = def.Str("npc", string.Empty).Trim();
                    string origin = def.Str("origin", string.Empty).Trim();
                    string dest = def.Str("destination", string.Empty).Trim();

                    long openMinor = HasNum(def, "opening_fare_minor")
                        ? (long)Math.Round(def.Double("opening_fare_minor", 0.0))
                        : (long)Math.Round(def.Double("fare_minor", 0.0));
                    long maxMinor = HasNum(def, "max_fare_minor")
                        ? (long)Math.Round(def.Double("max_fare_minor", 0.0))
                        : openMinor;
                    long fundMinor = HasNum(def, "funding_minor")
                        ? (long)Math.Round(def.Double("funding_minor", 0.0))
                        : maxMinor;

                    rep.TotalPassengerFundingCr += Math.Max(0L, fundMinor / 100L);

                    if (string.IsNullOrEmpty(npcId) || !npcCmds.TryGetValue(npcId, out var cmds))
                        AddFinding(rep, "error", "ORPHAN_CONTRACT_NPC", kv.Key, $"Passenger '{kv.Key}' references missing character '{npcId}'.");
                    else if (!cmds.Contains("+passage"))
                        AddFinding(rep, "warn", "MISSING_CHARTER_COMMAND", kv.Key, $"Passenger character '{npcId}' lacks '+passage' command ref.");

                    if (!string.IsNullOrEmpty(origin) && origin == dest)
                        AddFinding(rep, "error", "SAME_ORIGIN_DESTINATION", kv.Key, $"Passenger '{kv.Key}' origin and destination are identical ('{origin}').");
                    if (openMinor <= 0L || maxMinor < openMinor)
                        AddFinding(rep, "error", "INVERTED_FARE_BAND", kv.Key, $"Passenger '{kv.Key}' opening fare ({openMinor / 100} cr) exceeds max fare ({maxMinor / 100} cr).");
                    if (fundMinor < maxMinor)
                        AddFinding(rep, "error", "UNFUNDED_MAX_FARE", kv.Key, $"Passenger '{kv.Key}' max fare ({maxMinor / 100} cr) exceeds funded bankroll ({fundMinor / 100} cr).");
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
                    if (duties == null || duties.Count == 0)
                    {
                        var arr = JsonNode.NewArray();
                        arr.Add(JsonNode.FromString("recovery"));
                        terms["duties"] = arr;
                        fixedCount++;
                    }
                    EnsureNpcCommand(entries, def.Str("npc", string.Empty).Trim(), "+sortie", "+crew", ref fixedCount);
                }
                else if (kind == "passenger")
                {
                    string origin = def.Str("origin", string.Empty).Trim();
                    string dest = def.Str("destination", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(origin) && origin == dest)
                    {
                        def["destination"] = JsonNode.FromString(origin == "ceres" ? "stickney" : "ceres");
                        fixedCount++;
                    }
                    if (HasNum(def, "opening_fare_minor"))
                    {
                        long openVal = (long)Math.Round(def.Double("opening_fare_minor", 0.0));
                        if (openVal <= 0L)
                        {
                            openVal = 30000L;
                            def["opening_fare_minor"] = JsonNode.FromLong(openVal);
                            fixedCount++;
                        }
                        long maxVal = HasNum(def, "max_fare_minor") ? (long)Math.Round(def.Double("max_fare_minor", 0.0)) : openVal;
                        if (maxVal < openVal)
                        {
                            maxVal = openVal;
                            def["max_fare_minor"] = JsonNode.FromLong(maxVal);
                            fixedCount++;
                        }
                        if (HasNum(def, "funding_minor") && (long)Math.Round(def.Double("funding_minor", 0.0)) < maxVal)
                        {
                            def["funding_minor"] = JsonNode.FromLong(maxVal);
                            fixedCount++;
                        }
                    }
                    else if (HasNum(def, "fare_minor") && def.Double("fare_minor", 0.0) <= 0.0)
                    {
                        def["fare_minor"] = JsonNode.FromLong(30000L);
                        fixedCount++;
                    }
                    EnsureNpcCommand(entries, def.Str("npc", string.Empty).Trim(), "+passage", null, ref fixedCount);
                }
            }
            return next;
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
