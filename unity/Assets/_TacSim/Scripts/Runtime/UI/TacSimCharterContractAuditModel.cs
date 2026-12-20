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

    public sealed class StudioCrewDutyCoverageRow
    {
        public string Duty = string.Empty;
        public int CrewCount;
        public readonly List<string> Ports = new List<string>();
        public bool Covered;
    }

    public sealed class StudioPassengerRouteYieldRow
    {
        public string EntryId = string.Empty;
        public string NpcId = string.Empty;
        public string Origin = string.Empty;
        public string Destination = string.Empty;
        public long OpeningFareCr;
        public long MaxFareCr;
        public long FundingCr;
        public long NegotiationHeadroomCr;
        public double HeadroomPct;
        public long BankrollBufferCr;
        public bool HasReturnRoute;
    }

    public sealed class StudioCharterCoverageYieldReport
    {
        public int CrewCount;
        public int PassengerCount;
        public readonly List<StudioCrewDutyCoverageRow> DutyRows = new List<StudioCrewDutyCoverageRow>();
        public int CoveredDutyCount;
        public readonly List<string> MissingDuties = new List<string>();
        public int DutyCoveragePct;
        public readonly List<string> DistinctCrewPorts = new List<string>();
        public readonly List<StudioPassengerRouteYieldRow> Routes = new List<StudioPassengerRouteYieldRow>();
        public int DistinctDirectedRouteCount;
        public readonly List<string> OutboundOnlyRoutes = new List<string>();
        public int ReturnCoveragePct = 100;
        public long TotalOpeningFarePoolCr;
        public long TotalMaxFarePoolCr;
        public long TotalFundingPoolCr;
        public long AvgOpeningFareCr;
        public long AvgMaxFareCr;
        public double AvgHeadroomPct;
        public int CharterReadinessScore = 100;
        public string ReadinessGrade = "A";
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

        private static readonly string[] CanonicalCrewDuties = { "mining", "combat", "recovery", "technician" };

        public static StudioCharterCoverageYieldReport AnalyzeCoverageAndYield(
            JsonNode doc,
            IReadOnlyList<StudioPortEntry> ports = null)
        {
            var audit = Audit(doc, ports);
            var rep = new StudioCharterCoverageYieldReport
            {
                CrewCount = audit.CrewCount,
                PassengerCount = audit.PassengerCount,
            };

            var dutyCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var dutyPortSets = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < CanonicalCrewDuties.Length; i++)
            {
                dutyCounts[CanonicalCrewDuties[i]] = 0;
                dutyPortSets[CanonicalCrewDuties[i]] = new HashSet<string>(StringComparer.Ordinal);
            }
            var allCrewPorts = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < audit.CrewContracts.Count; i++)
            {
                var c = audit.CrewContracts[i];
                if (!string.IsNullOrEmpty(c.Port)) allCrewPorts.Add(c.Port);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int j = 0; j < c.Duties.Count; j++)
                {
                    string d = c.Duties[j];
                    if (!IsValidCrewDuty(d) || !seen.Add(d)) continue;
                    dutyCounts[d]++;
                    if (!string.IsNullOrEmpty(c.Port)) dutyPortSets[d].Add(c.Port);
                }
            }

            for (int i = 0; i < CanonicalCrewDuties.Length; i++)
            {
                string duty = CanonicalCrewDuties[i];
                int cnt = dutyCounts[duty];
                var row = new StudioCrewDutyCoverageRow
                {
                    Duty = duty,
                    CrewCount = cnt,
                    Covered = cnt > 0,
                };
                var pList = new List<string>(dutyPortSets[duty]);
                pList.Sort(StringComparer.Ordinal);
                row.Ports.AddRange(pList);
                rep.DutyRows.Add(row);
                if (cnt > 0) rep.CoveredDutyCount++;
                else rep.MissingDuties.Add(duty);
            }

            rep.DutyCoveragePct = (int)Math.Round(rep.CoveredDutyCount * 100.0 / CanonicalCrewDuties.Length, MidpointRounding.AwayFromZero);
            var sortedCrewPorts = new List<string>(allCrewPorts);
            sortedCrewPorts.Sort(StringComparer.Ordinal);
            rep.DistinctCrewPorts.AddRange(sortedCrewPorts);

            var validDirected = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < audit.PassengerContracts.Count; i++)
            {
                var p = audit.PassengerContracts[i];
                if (!string.IsNullOrEmpty(p.Origin) && !string.IsNullOrEmpty(p.Destination) && p.Origin != p.Destination)
                    validDirected.Add($"{p.Origin}->{p.Destination}");
            }

            for (int i = 0; i < audit.PassengerContracts.Count; i++)
            {
                var p = audit.PassengerContracts[i];
                long headroomCr = Math.Max(0L, p.MaxFareCr - p.OpeningFareCr);
                double headroomPct = p.OpeningFareCr > 0L
                    ? Math.Round(headroomCr * 100.0 / p.OpeningFareCr, 1, MidpointRounding.AwayFromZero)
                    : 0.0;
                bool hasReturn = !string.IsNullOrEmpty(p.Origin) && !string.IsNullOrEmpty(p.Destination) &&
                    p.Origin != p.Destination && validDirected.Contains($"{p.Destination}->{p.Origin}");
                rep.Routes.Add(new StudioPassengerRouteYieldRow
                {
                    EntryId = p.EntryId,
                    NpcId = p.NpcId,
                    Origin = p.Origin,
                    Destination = p.Destination,
                    OpeningFareCr = p.OpeningFareCr,
                    MaxFareCr = p.MaxFareCr,
                    FundingCr = p.FundingCr,
                    NegotiationHeadroomCr = headroomCr,
                    HeadroomPct = headroomPct,
                    BankrollBufferCr = p.FundingCr - p.MaxFareCr,
                    HasReturnRoute = hasReturn,
                });
            }

            rep.Routes.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.Origin, b.Origin);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Destination, b.Destination);
                if (c != 0) return c;
                return string.CompareOrdinal(a.EntryId, b.EntryId);
            });

            var outboundOnly = new List<string>();
            foreach (string key in validDirected)
            {
                int sep = key.IndexOf("->", StringComparison.Ordinal);
                if (sep <= 0) continue;
                string orig = key.Substring(0, sep);
                string dest = key.Substring(sep + 2);
                if (!validDirected.Contains($"{dest}->{orig}"))
                    outboundOnly.Add(key);
            }
            outboundOnly.Sort(StringComparer.Ordinal);
            rep.OutboundOnlyRoutes.AddRange(outboundOnly);

            rep.DistinctDirectedRouteCount = validDirected.Count;
            rep.ReturnCoveragePct = rep.DistinctDirectedRouteCount == 0
                ? 100
                : (int)Math.Round((rep.DistinctDirectedRouteCount - rep.OutboundOnlyRoutes.Count) * 100.0 / rep.DistinctDirectedRouteCount, MidpointRounding.AwayFromZero);

            double sumHeadroom = 0.0;
            for (int i = 0; i < rep.Routes.Count; i++)
            {
                var r = rep.Routes[i];
                rep.TotalOpeningFarePoolCr += Math.Max(0L, r.OpeningFareCr);
                rep.TotalMaxFarePoolCr += Math.Max(0L, r.MaxFareCr);
                rep.TotalFundingPoolCr += Math.Max(0L, r.FundingCr);
                sumHeadroom += r.HeadroomPct;
            }
            if (rep.Routes.Count > 0)
            {
                rep.AvgOpeningFareCr = (long)Math.Round((double)rep.TotalOpeningFarePoolCr / rep.Routes.Count, MidpointRounding.AwayFromZero);
                rep.AvgMaxFareCr = (long)Math.Round((double)rep.TotalMaxFarePoolCr / rep.Routes.Count, MidpointRounding.AwayFromZero);
                rep.AvgHeadroomPct = Math.Round(sumHeadroom / rep.Routes.Count, 1, MidpointRounding.AwayFromZero);
            }

            int crewGapPenalty = audit.CrewCount > 0 ? rep.MissingDuties.Count * 10 : 0;
            int returnGapPenalty = Math.Min(30, rep.OutboundOnlyRoutes.Count * 10);
            rep.CharterReadinessScore = Math.Max(0, 100 - audit.ErrorCount * 20 - audit.WarningCount * 8 - crewGapPenalty - returnGapPenalty);
            rep.ReadinessGrade = rep.CharterReadinessScore >= 90
                ? "A"
                : rep.CharterReadinessScore >= 75
                    ? "B"
                    : rep.CharterReadinessScore >= 55
                        ? "C"
                        : "D";
            return rep;
        }

        private static string NextUniqueCharterKey(JsonNode entries, string baseKey)
        {
            if (entries[baseKey] == null || entries[baseKey].Kind == JsonKind.Null) return baseKey;
            int n = 2;
            while (entries[$"{baseKey}_{n}"] != null && entries[$"{baseKey}_{n}"].Kind != JsonKind.Null) n++;
            return $"{baseKey}_{n}";
        }

        private static string SlugToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "port";
            var chars = new System.Text.StringBuilder();
            bool prevUnderscore = true;
            string lower = raw.Trim().ToLowerInvariant();
            for (int i = 0; i < lower.Length; i++)
            {
                char ch = lower[i];
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    chars.Append(ch);
                    prevUnderscore = false;
                }
                else if (!prevUnderscore)
                {
                    chars.Append('_');
                    prevUnderscore = true;
                }
            }
            string s = chars.ToString().Trim('_');
            return string.IsNullOrEmpty(s) ? "port" : s;
        }

        public static JsonNode SeedMissingCharterCoverage(
            JsonNode doc,
            out List<string> seededCrewDuties,
            out List<string> seededReturnRoutes,
            bool seedMissingCrewDuties = true,
            bool seedReturnCharters = true,
            string defaultPort = null)
        {
            seededCrewDuties = new List<string>();
            seededReturnRoutes = new List<string>();
            if (doc == null || !doc.IsObject) return doc;

            var report = AnalyzeCoverageAndYield(doc);
            bool needsCrew = seedMissingCrewDuties && report.CrewCount > 0 && report.MissingDuties.Count > 0;
            bool needsReturns = seedReturnCharters && report.OutboundOnlyRoutes.Count > 0;
            if (!needsCrew && !needsReturns) return doc;

            var clone = doc.Clone();
            if (!clone["entries"].IsObject) clone["entries"] = JsonNode.NewObject();
            var entries = clone["entries"];

            string roomPack = "neighborhood.ceres_freeport";
            string roomEntry = "room.c10_slack_line";
            foreach (var kv in entries.AsObject())
            {
                if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "npc") continue;
                var def = kv.Value["def"];
                if (def.IsObject)
                {
                    string rp = def.Str("room_pack", string.Empty).Trim();
                    string rm = def.Str("room", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(rp)) roomPack = rp;
                    if (!string.IsNullOrEmpty(rm)) roomEntry = rm;
                }
                break;
            }

            string primaryPort = report.DistinctCrewPorts.Count > 0
                ? report.DistinctCrewPorts[0]
                : (!string.IsNullOrWhiteSpace(defaultPort) ? defaultPort.Trim() : "ceres");

            if (needsCrew)
            {
                for (int i = 0; i < report.MissingDuties.Count; i++)
                {
                    string duty = report.MissingDuties[i];
                    string name, persona, bg;
                    if (duty == "mining")
                    {
                        name = "Field Drill Operator";
                        persona = "A steady prospecting rig operator who checks core logs before taking a shift.";
                        bg = "Available at port for contracted mining sorties.";
                    }
                    else if (duty == "combat")
                    {
                        name = "Armed Escort Specialist";
                        persona = "A disciplined convoy guard who reviews rules of engagement before boarding.";
                        bg = "Available at port for contracted escort and picket duty.";
                    }
                    else if (duty == "recovery")
                    {
                        name = "Salvage Recovery Lead";
                        persona = "A calm winch and recovery specialist who inspects tow rigging before undocking.";
                        bg = "Available at port for contracted vessel and hull recovery sorties.";
                    }
                    else
                    {
                        name = "Dockyard Systems Technician";
                        persona = "A methodical propulsion and hull technician with a tool roll over one shoulder.";
                        bg = "Available at port for contracted maintenance and field repair sorties.";
                    }

                    string npcId = NextUniqueCharterKey(entries, $"npc.crew_{duty}");
                    string crewId = NextUniqueCharterKey(entries, $"crew.{duty}");

                    var npcEntry = JsonNode.NewObject();
                    npcEntry["kind"] = JsonNode.FromString("npc");
                    var npcDef = JsonNode.NewObject();
                    npcDef["name"] = JsonNode.FromString(name);
                    npcDef["room_pack"] = JsonNode.FromString(roomPack);
                    npcDef["room"] = JsonNode.FromString(roomEntry);
                    npcDef["tier"] = JsonNode.FromString("minor");
                    var profile = JsonNode.NewObject();
                    profile["persona"] = JsonNode.FromString(persona);
                    profile["background"] = JsonNode.FromString(bg);
                    profile["speech_style"] = JsonNode.FromString("Plain and practical.");
                    var ifaces = JsonNode.NewArray(); ifaces.Add(JsonNode.FromString("help"));
                    profile["interfaces"] = ifaces;
                    var cmdRefs = JsonNode.NewArray(); cmdRefs.Add(JsonNode.FromString("+sortie"));
                    profile["command_refs"] = cmdRefs;
                    var fb = JsonNode.NewArray(); fb.Add(JsonNode.FromString("Check +sortie/crew for my standing contract terms."));
                    profile["fallback"] = fb;
                    npcDef["profile"] = profile;
                    var tags = JsonNode.NewArray(); tags.Add(JsonNode.FromString("corridor_trade"));
                    npcDef["tags"] = tags;
                    npcEntry["def"] = npcDef;
                    entries[npcId] = npcEntry;

                    var crewEntry = JsonNode.NewObject();
                    crewEntry["kind"] = JsonNode.FromString("crew_offer");
                    var crewDef = JsonNode.NewObject();
                    crewDef["npc"] = JsonNode.FromString(npcId);
                    var terms = JsonNode.NewObject();
                    terms["schema"] = JsonNode.FromLong(1);
                    terms["port"] = JsonNode.FromString(primaryPort);
                    terms["mission_scope"] = JsonNode.FromString("subordinate_operator");
                    var dutiesArr = JsonNode.NewArray(); dutiesArr.Add(JsonNode.FromString(duty));
                    terms["duties"] = dutiesArr;
                    crewDef["terms"] = terms;
                    crewEntry["def"] = crewDef;
                    entries[crewId] = crewEntry;

                    seededCrewDuties.Add(duty);
                }
            }

            if (needsReturns)
            {
                for (int i = 0; i < report.OutboundOnlyRoutes.Count; i++)
                {
                    string routeKey = report.OutboundOnlyRoutes[i];
                    int sep = routeKey.IndexOf("->", StringComparison.Ordinal);
                    if (sep <= 0) continue;
                    string origin = routeKey.Substring(0, sep);
                    string dest = routeKey.Substring(sep + 2);
                    var sample = report.Routes.Find(r => r.Origin == origin && r.Destination == dest);
                    long openMinor = Math.Max(10000L, (sample != null ? sample.OpeningFareCr : 300L) * 100L);
                    long maxMinor = Math.Max(openMinor, (sample != null ? sample.MaxFareCr : 500L) * 100L);
                    string slug = $"{SlugToken(dest)}_to_{SlugToken(origin)}";
                    string npcId = NextUniqueCharterKey(entries, $"npc.return_{slug}");
                    string passId = NextUniqueCharterKey(entries, $"passenger.return_{slug}");

                    var npcEntry = JsonNode.NewObject();
                    npcEntry["kind"] = JsonNode.FromString("npc");
                    var npcDef = JsonNode.NewObject();
                    npcDef["name"] = JsonNode.FromString($"Return Traveler ({dest} to {origin})");
                    npcDef["room_pack"] = JsonNode.FromString(roomPack);
                    npcDef["room"] = JsonNode.FromString(roomEntry);
                    npcDef["tier"] = JsonNode.FromString("minor");
                    var profile = JsonNode.NewObject();
                    profile["persona"] = JsonNode.FromString($"A corridor traveler seeking return passage from {dest} back to {origin}.");
                    profile["background"] = JsonNode.FromString($"Finishing an assignment at {dest} and booking a return berth to {origin}.");
                    profile["speech_style"] = JsonNode.FromString("Direct and courteous.");
                    var ifaces = JsonNode.NewArray(); ifaces.Add(JsonNode.FromString("passenger")); ifaces.Add(JsonNode.FromString("help"));
                    profile["interfaces"] = ifaces;
                    var cmdRefs = JsonNode.NewArray(); cmdRefs.Add(JsonNode.FromString("+passage")); cmdRefs.Add(JsonNode.FromString("+ship"));
                    profile["command_refs"] = cmdRefs;
                    var fb = JsonNode.NewArray(); fb.Add(JsonNode.FromString($"Check +passage for my return terms from {dest} to {origin}."));
                    profile["fallback"] = fb;
                    npcDef["profile"] = profile;
                    var tags = JsonNode.NewArray(); tags.Add(JsonNode.FromString("corridor_trade"));
                    npcDef["tags"] = tags;
                    npcEntry["def"] = npcDef;
                    entries[npcId] = npcEntry;

                    var passEntry = JsonNode.NewObject();
                    passEntry["kind"] = JsonNode.FromString("passenger");
                    var passDef = JsonNode.NewObject();
                    passDef["npc"] = JsonNode.FromString(npcId);
                    passDef["origin"] = JsonNode.FromString(dest);
                    passDef["destination"] = JsonNode.FromString(origin);
                    passDef["opening_fare_minor"] = JsonNode.FromLong(openMinor);
                    passDef["max_fare_minor"] = JsonNode.FromLong(maxMinor);
                    passDef["funding_minor"] = JsonNode.FromLong(maxMinor);
                    passEntry["def"] = passDef;
                    entries[passId] = passEntry;

                    seededReturnRoutes.Add($"{dest}->{origin}");
                }
            }

            return clone;
        }

        // =========================================================================
        // Unified Charter Contract & Passenger Economy Readiness Scorecard &
        // 1-Click 4-Stage Full Charter Healer (PR 214, Engine #96)
        // =========================================================================

        public sealed class StudioCharterReadinessFinding
        {
            public string Severity = "warn";
            public string Code = string.Empty;
            public string EntryId = string.Empty;
            public string Message = string.Empty;
            public bool AutoFixable;
        }

        public sealed class StudioCharterPackReadinessReport
        {
            public StudioCharterContractAuditReport Audit = new StudioCharterContractAuditReport();
            public StudioCharterCoverageYieldReport Coverage = new StudioCharterCoverageYieldReport();
            public bool HasCharters;
            public int CrewCount;
            public int PassengerCount;
            public int CoveredDutyCount;
            public int DutyCoveragePct;
            public int ReturnCoveragePct = 100;
            public long TotalPassengerFundingCr;
            public double AvgHeadroomPct;
            public int FlatFareCount;
            public int OrphanNpcCount;
            public int UnknownPortCount;
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public readonly List<StudioCharterReadinessFinding> Findings = new List<StudioCharterReadinessFinding>();
            public string NextPriorityAction = string.Empty;
        }

        public sealed class StudioCharterPackFullHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int BootstrappedContractsCount;
            public int SynthesizedNpcCount;
            public int ReboundPortCount;
            public int RepairedContractCount;
            public int ExpandedFlatFareCount;
            public int SeededCoverageCount;
            public int TotalActions;
            public int BeforeScore;
            public int AfterScore;
            public string BeforeGrade = "A";
            public string AfterGrade = "A";
        }

        private static string GradeFromCharterScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        private static void CollectCanonicalPorts(
            IReadOnlyList<StudioPortEntry> ports,
            out List<string> canonicalPorts,
            out HashSet<string> knownPortTokens)
        {
            canonicalPorts = new List<string>();
            knownPortTokens = new HashSet<string>(StringComparer.Ordinal);
            var seenCanonical = new HashSet<string>(StringComparer.Ordinal);
            if (ports == null) return;
            for (int i = 0; i < ports.Count; i++)
            {
                string id = (ports[i].Id ?? string.Empty).Trim();
                string venue = (ports[i].Venue ?? string.Empty).Trim();
                string loc = (ports[i].Location ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(id)) knownPortTokens.Add(id);
                if (!string.IsNullOrEmpty(venue)) knownPortTokens.Add(venue);
                if (!string.IsNullOrEmpty(loc)) knownPortTokens.Add(loc);
                string primary = !string.IsNullOrEmpty(id) ? id : (!string.IsNullOrEmpty(venue) ? venue : loc);
                if (!string.IsNullOrEmpty(primary) && seenCanonical.Add(primary))
                    canonicalPorts.Add(primary);
            }
        }

        public static StudioCharterPackReadinessReport AnalyzePackReadiness(
            JsonNode doc,
            IReadOnlyList<StudioPortEntry> ports = null)
        {
            var audit = Audit(doc, ports);
            var coverage = AnalyzeCoverageAndYield(doc, ports);
            CollectCanonicalPorts(ports, out var canonicalPorts, out _);

            var crewIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < audit.CrewContracts.Count; i++)
                crewIds.Add(audit.CrewContracts[i].EntryId);

            var rep = new StudioCharterPackReadinessReport
            {
                Audit = audit,
                Coverage = coverage,
                HasCharters = audit.CrewCount > 0 || audit.PassengerCount > 0,
                CrewCount = audit.CrewCount,
                PassengerCount = audit.PassengerCount,
                CoveredDutyCount = coverage.CoveredDutyCount,
                DutyCoveragePct = coverage.DutyCoveragePct,
                ReturnCoveragePct = coverage.ReturnCoveragePct,
                TotalPassengerFundingCr = audit.TotalPassengerFundingCr,
                AvgHeadroomPct = coverage.AvgHeadroomPct,
            };

            for (int i = 0; i < audit.Findings.Count; i++)
            {
                var f = audit.Findings[i];
                if (f.Code == "ORPHAN_CONTRACT_NPC") rep.OrphanNpcCount++;
                if (f.Code == "UNKNOWN_CONTRACT_PORT") rep.UnknownPortCount++;

                bool fixable = true;
                if (f.Code == "UNKNOWN_CONTRACT_PORT")
                {
                    fixable = crewIds.Contains(f.EntryId)
                        ? canonicalPorts.Count >= 1
                        : canonicalPorts.Count >= 2;
                }

                rep.Findings.Add(new StudioCharterReadinessFinding
                {
                    Severity = f.Severity,
                    Code = f.Code,
                    EntryId = f.EntryId,
                    Message = f.Message,
                    AutoFixable = fixable,
                });
            }

            if (!rep.HasCharters)
            {
                rep.Findings.Add(new StudioCharterReadinessFinding
                {
                    Severity = "error",
                    Code = "EMPTY_CHARTER_PACK",
                    EntryId = string.Empty,
                    Message = "Pack declares zero crew or passenger contracts; bootstrap starter charters.",
                    AutoFixable = true,
                });
            }

            for (int i = 0; i < audit.PassengerContracts.Count; i++)
            {
                var p = audit.PassengerContracts[i];
                if (p.OpeningFareCr > 0L && p.MaxFareCr == p.OpeningFareCr)
                {
                    rep.FlatFareCount++;
                    rep.Findings.Add(new StudioCharterReadinessFinding
                    {
                        Severity = "warn",
                        Code = "FLAT_FARE_BAND",
                        EntryId = p.EntryId,
                        Message = $"Passenger \"{p.EntryId}\" has flat fare ({p.OpeningFareCr} cr) with 0% negotiation headroom.",
                        AutoFixable = true,
                    });
                }
            }

            if (audit.CrewCount > 0)
            {
                for (int i = 0; i < coverage.MissingDuties.Count; i++)
                {
                    string duty = coverage.MissingDuties[i];
                    rep.Findings.Add(new StudioCharterReadinessFinding
                    {
                        Severity = "warn",
                        Code = "MISSING_CREW_DUTY_COVERAGE",
                        EntryId = string.Empty,
                        Message = $"No crew contract covers canonical \"{duty}\" duty.",
                        AutoFixable = true,
                    });
                }
            }

            for (int i = 0; i < coverage.OutboundOnlyRoutes.Count; i++)
            {
                string routeKey = coverage.OutboundOnlyRoutes[i];
                rep.Findings.Add(new StudioCharterReadinessFinding
                {
                    Severity = "warn",
                    Code = "ONE_WAY_PASSENGER_CORRIDOR",
                    EntryId = string.Empty,
                    Message = $"Outbound passenger route \"{routeKey}\" lacks a return charter.",
                    AutoFixable = true,
                });
            }

            int errs = 0;
            int warns = 0;
            int fixables = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                var f = rep.Findings[i];
                if (f.Severity == "error") errs++;
                else warns++;
                if (f.AutoFixable) fixables++;
            }

            rep.TotalErrors = errs;
            rep.TotalWarnings = warns;
            rep.AutoFixableCount = fixables;
            rep.ReadinessScore = Math.Max(0, 100 - errs * 15 - warns * 6);
            rep.Grade = GradeFromCharterScore(rep.ReadinessScore);
            rep.ReadyForRelease = errs == 0 && rep.ReadinessScore >= 80;

            if (errs == 0 && warns == 0)
            {
                rep.NextPriorityAction = "Charter pack is release-ready with complete duty coverage, funded fares, and symmetric return routes.";
            }
            else if (!rep.HasCharters)
            {
                rep.NextPriorityAction = "Run Heal Charter Pack to bootstrap starter crew and bidirectional passenger charters.";
            }
            else if (fixables > 0)
            {
                rep.NextPriorityAction = $"Run Heal Charter Pack to auto-repair {fixables} contract, NPC, port, fare, and coverage issue(s).";
            }
            else
            {
                rep.NextPriorityAction = $"Review remaining {rep.Findings.Count} charter audit finding(s) before release.";
            }

            return rep;
        }

        private static string PickOtherPort(List<string> canonicalPorts, string exclude, string fallback)
        {
            for (int i = 0; i < canonicalPorts.Count; i++)
            {
                if (canonicalPorts[i] != exclude) return canonicalPorts[i];
            }
            return fallback;
        }

        public static StudioCharterPackFullHealResult HealPackFull(
            JsonNode doc,
            IReadOnlyList<StudioPortEntry> ports = null)
        {
            var before = AnalyzePackReadiness(doc, ports);
            var res = new StudioCharterPackFullHealResult
            {
                Doc = doc,
                BeforeScore = before.ReadinessScore,
                AfterScore = before.ReadinessScore,
                BeforeGrade = before.Grade,
                AfterGrade = before.Grade,
            };
            if (doc == null || !doc.IsObject) return res;

            CollectCanonicalPorts(ports, out var canonicalPorts, out var knownPortTokens);
            string defaultOrigin = canonicalPorts.Count > 0 ? canonicalPorts[0] : "ceres";
            string defaultDest = canonicalPorts.Count > 1
                ? canonicalPorts[1]
                : (defaultOrigin == "ceres" ? "stickney" : "ceres");

            var workDoc = doc.Clone();
            if (!workDoc["entries"].IsObject) workDoc["entries"] = JsonNode.NewObject();
            var entries = workDoc["entries"];
            var entriesObj = entries.AsObject();
            string manifestId = workDoc["manifest"].IsObject ? workDoc["manifest"].Str("id", string.Empty).Trim() : string.Empty;

            string roomPack = "neighborhood.ceres_freeport";
            string roomEntry = "room.c10_slack_line";
            var initKeys = new List<string>(entriesObj.Keys);
            initKeys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < initKeys.Count; i++)
            {
                var e = entriesObj[initKeys[i]];
                if (e == null || !e.IsObject || e.Str("kind", string.Empty) != "npc") continue;
                var d = e["def"];
                if (d.IsObject)
                {
                    string rp = d.Str("room_pack", string.Empty).Trim();
                    string rm = d.Str("room", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(rp)) roomPack = rp;
                    if (!string.IsNullOrEmpty(rm)) roomEntry = rm;
                }
                break;
            }

            // Stage 1a: Bootstrap empty charter pack
            if (!before.HasCharters)
            {
                string crewNpcId = NextUniqueCharterKey(entries, "npc.crew_recovery");
                string crewId = NextUniqueCharterKey(entries, "crew.recovery");
                var cNpc = JsonNode.NewObject();
                cNpc["kind"] = JsonNode.FromString("npc");
                var cDef = JsonNode.NewObject();
                cDef["name"] = JsonNode.FromString("Salvage Recovery Lead");
                cDef["room_pack"] = JsonNode.FromString(roomPack);
                cDef["room"] = JsonNode.FromString(roomEntry);
                cDef["tier"] = JsonNode.FromString("minor");
                var cProf = JsonNode.NewObject();
                cProf["persona"] = JsonNode.FromString("A calm winch and recovery specialist who inspects tow rigging before undocking.");
                cProf["background"] = JsonNode.FromString("Available at port for contracted vessel and hull recovery sorties.");
                cProf["speech_style"] = JsonNode.FromString("Plain and practical.");
                var cIf = JsonNode.NewArray(); cIf.Add(JsonNode.FromString("help"));
                cProf["interfaces"] = cIf;
                var cCmd = JsonNode.NewArray(); cCmd.Add(JsonNode.FromString("+sortie"));
                cProf["command_refs"] = cCmd;
                var cFb = JsonNode.NewArray(); cFb.Add(JsonNode.FromString("Check +sortie/crew for my standing contract terms."));
                cProf["fallback"] = cFb;
                cDef["profile"] = cProf;
                var cTags = JsonNode.NewArray(); cTags.Add(JsonNode.FromString("corridor_trade"));
                cDef["tags"] = cTags;
                cNpc["def"] = cDef;
                entries[crewNpcId] = cNpc;

                var cEntry = JsonNode.NewObject();
                cEntry["kind"] = JsonNode.FromString("crew_offer");
                var cOfferDef = JsonNode.NewObject();
                cOfferDef["npc"] = JsonNode.FromString(crewNpcId);
                var cTerms = JsonNode.NewObject();
                cTerms["schema"] = JsonNode.FromLong(1L);
                cTerms["port"] = JsonNode.FromString(defaultOrigin);
                cTerms["mission_scope"] = JsonNode.FromString("subordinate_operator");
                var cDuties = JsonNode.NewArray(); cDuties.Add(JsonNode.FromString("recovery"));
                cTerms["duties"] = cDuties;
                cOfferDef["terms"] = cTerms;
                cEntry["def"] = cOfferDef;
                entries[crewId] = cEntry;

                string passNpcId = NextUniqueCharterKey(entries, "npc.passenger_starter");
                string passId = NextUniqueCharterKey(entries, "passenger.starter");
                var pNpc = JsonNode.NewObject();
                pNpc["kind"] = JsonNode.FromString("npc");
                var pDef = JsonNode.NewObject();
                pDef["name"] = JsonNode.FromString($"Corridor Traveler ({defaultOrigin} to {defaultDest})");
                pDef["room_pack"] = JsonNode.FromString(roomPack);
                pDef["room"] = JsonNode.FromString(roomEntry);
                pDef["tier"] = JsonNode.FromString("minor");
                var pProf = JsonNode.NewObject();
                pProf["persona"] = JsonNode.FromString($"A steady traveler seeking passage from {defaultOrigin} to {defaultDest}.");
                pProf["background"] = JsonNode.FromString($"Wrapping up work at {defaultOrigin} and booking a berth to {defaultDest}.");
                pProf["speech_style"] = JsonNode.FromString("Direct and courteous.");
                var pIf = JsonNode.NewArray(); pIf.Add(JsonNode.FromString("passenger")); pIf.Add(JsonNode.FromString("help"));
                pProf["interfaces"] = pIf;
                var pCmd = JsonNode.NewArray(); pCmd.Add(JsonNode.FromString("+passage")); pCmd.Add(JsonNode.FromString("+ship"));
                pProf["command_refs"] = pCmd;
                var pFb = JsonNode.NewArray(); pFb.Add(JsonNode.FromString($"Check +passage for my current fare terms to {defaultDest}."));
                pProf["fallback"] = pFb;
                pDef["profile"] = pProf;
                var pTags = JsonNode.NewArray(); pTags.Add(JsonNode.FromString("corridor_trade"));
                pDef["tags"] = pTags;
                pNpc["def"] = pDef;
                entries[passNpcId] = pNpc;

                var pEntry = JsonNode.NewObject();
                pEntry["kind"] = JsonNode.FromString("passenger");
                var pOfferDef = JsonNode.NewObject();
                pOfferDef["npc"] = JsonNode.FromString(passNpcId);
                pOfferDef["origin"] = JsonNode.FromString(defaultOrigin);
                pOfferDef["destination"] = JsonNode.FromString(defaultDest);
                pOfferDef["opening_fare_minor"] = JsonNode.FromLong(30000L);
                pOfferDef["max_fare_minor"] = JsonNode.FromLong(50000L);
                pOfferDef["funding_minor"] = JsonNode.FromLong(50000L);
                pEntry["def"] = pOfferDef;
                entries[passId] = pEntry;

                res.BootstrappedContractsCount = 2;
            }

            // Stage 1b: Synthesize missing companion NPCs (`ORPHAN_CONTRACT_NPC`)
            var s1Keys = new List<string>(entriesObj.Keys);
            s1Keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < s1Keys.Count; i++)
            {
                string entryId = s1Keys[i];
                var e = entriesObj[entryId];
                if (e == null || !e.IsObject) continue;
                string kind = e.Str("kind", string.Empty);
                if (kind != "crew_offer" && kind != "crew_for_hire" && kind != "passenger") continue;
                if (!e["def"].IsObject) e["def"] = JsonNode.NewObject();
                var def = e["def"];
                string rawNpc = def.Str("npc", string.Empty).Trim();
                string localNpcId = NormalizeLocalNpcRef(rawNpc, manifestId);
                var existingNpc = !string.IsNullOrEmpty(localNpcId) && entriesObj.ContainsKey(localNpcId)
                    ? entriesObj[localNpcId]
                    : null;
                if (string.IsNullOrEmpty(localNpcId) || existingNpc == null || !existingNpc.IsObject || existingNpc.Str("kind", string.Empty) != "npc")
                {
                    bool canUseLocal = !string.IsNullOrEmpty(localNpcId) && !entriesObj.ContainsKey(localNpcId);
                    string targetNpcId = canUseLocal
                        ? localNpcId
                        : NextUniqueCharterKey(entries, $"npc.{SlugToken(entryId)}");
                    bool isPass = kind == "passenger";

                    var npcEntry = JsonNode.NewObject();
                    npcEntry["kind"] = JsonNode.FromString("npc");
                    var npcDef = JsonNode.NewObject();
                    npcDef["name"] = JsonNode.FromString(isPass ? $"Charter Passenger ({entryId})" : $"Contract Crew ({entryId})");
                    npcDef["room_pack"] = JsonNode.FromString(roomPack);
                    npcDef["room"] = JsonNode.FromString(roomEntry);
                    npcDef["tier"] = JsonNode.FromString("minor");
                    var prof = JsonNode.NewObject();
                    prof["persona"] = JsonNode.FromString(isPass
                        ? "A punctual corridor traveler reviewing berth availability."
                        : "A practical contracted operator waiting for sortie orders.");
                    prof["background"] = JsonNode.FromString(isPass
                        ? "Booked for independent corridor passage."
                        : "Available at port for contracted sortie duties.");
                    prof["speech_style"] = JsonNode.FromString("Plain and direct.");
                    var ifaces = JsonNode.NewArray();
                    if (isPass) { ifaces.Add(JsonNode.FromString("passenger")); ifaces.Add(JsonNode.FromString("help")); }
                    else { ifaces.Add(JsonNode.FromString("help")); }
                    prof["interfaces"] = ifaces;
                    var cmdRefs = JsonNode.NewArray();
                    if (isPass) { cmdRefs.Add(JsonNode.FromString("+passage")); cmdRefs.Add(JsonNode.FromString("+ship")); }
                    else { cmdRefs.Add(JsonNode.FromString("+sortie")); }
                    prof["command_refs"] = cmdRefs;
                    var fb = JsonNode.NewArray();
                    fb.Add(JsonNode.FromString(isPass
                        ? "Check +passage for my current travel terms."
                        : "Check +sortie/crew for my standing contract terms."));
                    prof["fallback"] = fb;
                    npcDef["profile"] = prof;
                    var tags = JsonNode.NewArray(); tags.Add(JsonNode.FromString("corridor_trade"));
                    npcDef["tags"] = tags;
                    npcEntry["def"] = npcDef;
                    entries[targetNpcId] = npcEntry;

                    def["npc"] = JsonNode.FromString(targetNpcId);
                    res.SynthesizedNpcCount++;
                }
            }

            // Stage 2a: Rebind unknown/empty corridor ports against `ports`
            if (knownPortTokens.Count > 0)
            {
                var s2Keys = new List<string>(entriesObj.Keys);
                s2Keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < s2Keys.Count; i++)
                {
                    var e = entriesObj[s2Keys[i]];
                    if (e == null || !e.IsObject || !e["def"].IsObject) continue;
                    string kind = e.Str("kind", string.Empty);
                    var def = e["def"];
                    if ((kind == "crew_offer" || kind == "crew_for_hire") && canonicalPorts.Count >= 1)
                    {
                        var terms = (kind == "crew_offer" && def["terms"].IsObject) ? def["terms"] : def;
                        string port = terms.Str("port", string.Empty).Trim();
                        if (string.IsNullOrEmpty(port) || !knownPortTokens.Contains(port))
                        {
                            terms["port"] = JsonNode.FromString(canonicalPorts[0]);
                            res.ReboundPortCount++;
                        }
                    }
                    else if (kind == "passenger" && canonicalPorts.Count >= 2)
                    {
                        string origin = def.Str("origin", string.Empty).Trim();
                        string dest = def.Str("destination", string.Empty).Trim();
                        if (string.IsNullOrEmpty(origin) || !knownPortTokens.Contains(origin))
                        {
                            origin = PickOtherPort(canonicalPorts, dest, canonicalPorts[0]);
                            def["origin"] = JsonNode.FromString(origin);
                            res.ReboundPortCount++;
                        }
                        if (string.IsNullOrEmpty(dest) || !knownPortTokens.Contains(dest) || dest == origin)
                        {
                            dest = PickOtherPort(canonicalPorts, origin, canonicalPorts[1]);
                            def["destination"] = JsonNode.FromString(dest);
                            res.ReboundPortCount++;
                        }
                    }
                }
            }

            // Stage 2b: Canonical contract schema, duties, fares & command refs repair
            workDoc = Repair(workDoc, out int repairedContracts);
            res.RepairedContractCount = repairedContracts;

            // Stage 3: Expand flat fare bands (`max === opening`) to +50% negotiation headroom
            var s3Clone = workDoc.Clone();
            var s3Entries = s3Clone["entries"].AsObject();
            if (s3Entries != null)
            {
                var s3Keys = new List<string>(s3Entries.Keys);
                s3Keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < s3Keys.Count; i++)
                {
                    var e = s3Entries[s3Keys[i]];
                    if (e == null || !e.IsObject || e.Str("kind", string.Empty) != "passenger" || !e["def"].IsObject) continue;
                    var def = e["def"];
                    long openMinor = HasNum(def, "opening_fare_minor")
                        ? (long)Math.Round(def.Double("opening_fare_minor", 0.0), MidpointRounding.AwayFromZero)
                        : (HasNum(def, "fare_minor")
                            ? (long)Math.Round(def.Double("fare_minor", 0.0), MidpointRounding.AwayFromZero)
                            : 0L);
                    long maxMinor = HasNum(def, "max_fare_minor")
                        ? (long)Math.Round(def.Double("max_fare_minor", 0.0), MidpointRounding.AwayFromZero)
                        : openMinor;
                    long openCr = (long)Math.Round(openMinor / 100.0, MidpointRounding.AwayFromZero);
                    long maxCr = (long)Math.Round(maxMinor / 100.0, MidpointRounding.AwayFromZero);
                    if (openCr > 0L && maxCr == openCr)
                    {
                        long nextMaxMinor = Math.Max(
                            openMinor + 10000L,
                            (long)Math.Round(openMinor * 1.5, MidpointRounding.AwayFromZero));
                        def["max_fare_minor"] = JsonNode.FromLong(nextMaxMinor);
                        long curFund = HasNum(def, "funding_minor")
                            ? (long)Math.Round(def.Double("funding_minor", 0.0), MidpointRounding.AwayFromZero)
                            : -1L;
                        if (!HasNum(def, "funding_minor") || curFund < nextMaxMinor)
                            def["funding_minor"] = JsonNode.FromLong(nextMaxMinor);
                        res.ExpandedFlatFareCount++;
                    }
                }
            }
            if (res.ExpandedFlatFareCount > 0) workDoc = s3Clone;

            // Stage 4: Seed missing crew duties & outbound-only passenger return routes
            workDoc = SeedMissingCharterCoverage(
                workDoc,
                out var seededCrew,
                out var seededReturns,
                true,
                true,
                defaultOrigin);
            res.SeededCoverageCount = seededCrew.Count + seededReturns.Count;

            res.TotalActions = res.BootstrappedContractsCount +
                               res.SynthesizedNpcCount +
                               res.ReboundPortCount +
                               res.RepairedContractCount +
                               res.ExpandedFlatFareCount +
                               res.SeededCoverageCount;
            res.Changed = res.TotalActions > 0;
            res.Doc = res.Changed ? workDoc : doc;

            var after = AnalyzePackReadiness(res.Doc, ports);
            res.AfterScore = after.ReadinessScore;
            res.AfterGrade = after.Grade;
            return res;
        }
    }
}
