// Unity Content Studio Crew Offer & Passenger Charter Contract Integrity Auditor
// — parity with web/src/lib/content/charter-contract-audit.ts (PR 54).
using System;
using System.Collections.Generic;
using System.Text;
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

            // The game matches a contract on the port's venue, never on its entry id or its location.
            var venues = new HashSet<string>(StringComparer.Ordinal);
            var venueByAlias = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; ports != null && i < ports.Count; i++)
            {
                string venue = ports[i].Venue;
                if (string.IsNullOrEmpty(venue)) continue;
                venues.Add(venue);
                foreach (string alias in new[] { ports[i].Id, ports[i].Location })
                    if (!string.IsNullOrEmpty(alias) && !venueByAlias.ContainsKey(alias)) venueByAlias[alias] = venue;
            }
            string UnknownPort(string port) => venueByAlias.TryGetValue(port, out string venue)
                ? $"'{port}' is not a venue; the game looks for '{venue}'"
                : $"'{port}' not found in corridor catalog";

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
                    if (venues.Count > 0 && !venues.Contains(port))
                        AddFinding(rep, "warn", "UNKNOWN_CONTRACT_PORT", kv.Key, $"Crew contract '{kv.Key}' port {UnknownPort(port)}.");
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
                    if (venues.Count > 0)
                    {
                        if (!string.IsNullOrEmpty(origin) && !venues.Contains(origin))
                            AddFinding(rep, "warn", "UNKNOWN_CONTRACT_PORT", kv.Key, $"Passenger '{kv.Key}' origin {UnknownPort(origin)}.");
                        if (!string.IsNullOrEmpty(dest) && !venues.Contains(dest))
                            AddFinding(rep, "warn", "UNKNOWN_CONTRACT_PORT", kv.Key, $"Passenger '{kv.Key}' destination {UnknownPort(dest)}.");
                    }
                }
            }

            rep.ContractScore = Math.Max(0, 100 - rep.ErrorCount * 20 - rep.WarningCount * 8);
            return rep;
        }

        private static bool HasNum(JsonNode obj, string key)
        {
            var n = obj[key];
            return n != null && (n.Kind == JsonKind.Int || n.Kind == JsonKind.Float);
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

        // =========================================================================
        // Charter pack advice: contracts, duty coverage and return trips in one report
        // =========================================================================

        public sealed class StudioCharterReadinessFinding
        {
            public string Severity = "warn";
            public string Code = string.Empty;
            public string EntryId = string.Empty;
            public string Message = string.Empty;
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
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public readonly List<StudioCharterReadinessFinding> Findings = new List<StudioCharterReadinessFinding>();
            public string NextPriorityAction = string.Empty;
        }

        private static string GradeFromCharterScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        public static StudioCharterPackReadinessReport AnalyzePackReadiness(
            JsonNode doc,
            IReadOnlyList<StudioPortEntry> ports = null)
        {
            var audit = Audit(doc, ports);
            var coverage = AnalyzeCoverageAndYield(doc, ports);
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

                rep.Findings.Add(new StudioCharterReadinessFinding
                {
                    Severity = f.Severity,
                    Code = f.Code,
                    EntryId = f.EntryId,
                    Message = f.Message,
                });
            }

            if (!rep.HasCharters)
            {
                rep.Findings.Add(new StudioCharterReadinessFinding
                {
                    Severity = "error",
                    Code = "EMPTY_CHARTER_PACK",
                    EntryId = string.Empty,
                    Message = "Pack declares zero crew or passenger contracts.",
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
                    Message = $"Passenger route \"{routeKey}\" has no return trip in this pack.",
                });
            }

            int errs = 0;
            int warns = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                var f = rep.Findings[i];
                if (f.Severity == "error") errs++;
                else warns++;
            }

            rep.TotalErrors = errs;
            rep.TotalWarnings = warns;
            rep.ReadinessScore = Math.Max(0, 100 - errs * 15 - warns * 6);
            rep.Grade = GradeFromCharterScore(rep.ReadinessScore);
            rep.ReadyForRelease = errs == 0 && rep.ReadinessScore >= 80;

            if (errs == 0 && warns == 0)
            {
                rep.NextPriorityAction = "This audit found nothing to change.";
            }
            else
            {
                rep.NextPriorityAction = $"Review {rep.Findings.Count} charter audit finding(s).";
            }

            return rep;
        }

        // =========================================================================
        // Multi-Pack Passenger, Crew & Corridor Traffic Charter Portfolio Matrix
        // (PR 276 / Engine #158)
        // =========================================================================

        public sealed class StudioCharterPortfolioPackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
        }

        public sealed class StudioCharterPortfolioFinding
        {
            public string Severity = "warning"; // "error" | "warning"
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioCharterPortfolioPackRow
        {
            public string PackId = string.Empty;
            public string ManifestId = string.Empty;
            public int ManifestVersion;
            public bool IsHistoricalSnapshot;
            public int CrewCount;
            public int PassengerCount;
            public long TotalPassengerFundingCr;
            public int ContractScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public int ErrorCount;
            public int WarningCount;
        }

        public sealed class StudioCatalogCharterPortfolioReport
        {
            public int TotalCharterPacks;
            public int ActivePackCount;
            public int HistoricalSnapshotCount;
            public int ReadyPackCount;
            public int BlockedPackCount;
            public int CorridorPacksLinked;
            public int ActiveCrewCount;
            public int ActivePassengerCount;
            public long TotalActiveFundingCr;
            public readonly List<string> CoveredDuties = new List<string>();
            public readonly List<string> MissingDuties = new List<string>();
            public readonly List<string> ActiveRouteLegs = new List<string>();
            public readonly List<string> OneWayRouteLegs = new List<string>();
            public int ReturnSymmetryPct;
            public int RoutablePassengerCount;
            public int UnroutablePassengerCount;
            public readonly List<string> DistinctActivePorts = new List<string>();
            public int ErrorCount;
            public int WarningCount;
            public int PortfolioScore;
            public string Grade = "F";
            public readonly List<StudioCharterPortfolioPackRow> Packs = new List<StudioCharterPortfolioPackRow>();
            public readonly List<StudioCharterPortfolioFinding> Findings = new List<StudioCharterPortfolioFinding>();
            public string Summary = string.Empty;
            public string MarkdownReport = string.Empty;
        }

        private static readonly string[] CanonicalPortfolioDuties =
        {
            "combat",
            "mining",
            "recovery",
            "technician",
        };

        private static int RoundAwayFromZeroPortfolio(double val)
        {
            return val >= 0.0 ? (int)Math.Floor(val + 0.5) : -(int)Math.Floor(-val + 0.5);
        }

        public static bool IsCharterPortfolioPackDoc(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var entriesNode = doc["entries"];
            if (entriesNode == null || !entriesNode.IsObject) return false;
            var dict = entriesNode.AsObject();
            if (dict == null) return false;
            foreach (var kv in dict)
            {
                var e = kv.Value;
                if (e == null || !e.IsObject || e["def"] == null || !e["def"].IsObject) continue;
                string kind = e.Str("kind", string.Empty);
                if (kind == "crew_offer" || kind == "crew_for_hire" || kind == "passenger")
                    return true;
            }
            return false;
        }

        private static bool IsCorridorLaneDoc(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var entriesNode = doc["entries"];
            if (entriesNode == null || !entriesNode.IsObject) return false;
            var dict = entriesNode.AsObject();
            if (dict == null) return false;
            foreach (var kv in dict)
            {
                var e = kv.Value;
                if (e == null || !e.IsObject || e["def"] == null || !e["def"].IsObject) continue;
                string kind = e.Str("kind", string.Empty);
                if (kind == "port" || kind == "route")
                    return true;
            }
            return false;
        }

        private static bool CanReachCorridorLoc(Dictionary<string, HashSet<string>> adj, string start, string goal)
        {
            if (string.IsNullOrEmpty(start) || string.IsNullOrEmpty(goal)) return false;
            if (string.Equals(start, goal, StringComparison.Ordinal)) return true;
            var visited = new HashSet<string>(StringComparer.Ordinal) { start };
            var queue = new Queue<string>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                string cur = queue.Dequeue();
                if (!adj.TryGetValue(cur, out var neighbors)) continue;
                foreach (string nxt in neighbors)
                {
                    if (string.Equals(nxt, goal, StringComparison.Ordinal)) return true;
                    if (visited.Add(nxt)) queue.Enqueue(nxt);
                }
            }
            return false;
        }

        public static StudioCatalogCharterPortfolioReport AuditCatalogCharterPortfolio(
            IReadOnlyList<StudioCharterPortfolioPackInput> inputs,
            IReadOnlyList<StudioPortEntry> ports = null)
        {
            var rep = new StudioCatalogCharterPortfolioReport();
            var effectivePorts = new List<StudioPortEntry>();
            var tokenToVenue = new Dictionary<string, string>(StringComparer.Ordinal);
            var tokenToLocation = new Dictionary<string, string>(StringComparer.Ordinal);
            var corridorAdj = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            int corridorPacksLinked = 0;
            int corridorRouteCount = 0;

            void RegisterPortAliases(string id, string venue, string location)
            {
                string canonVenue = !string.IsNullOrEmpty(venue) ? venue : (!string.IsNullOrEmpty(id) ? id : location);
                string canonLoc = !string.IsNullOrEmpty(location) ? location : (!string.IsNullOrEmpty(id) ? id : venue);
                string[] toks = { id, venue, location };
                for (int ti = 0; ti < toks.Length; ti++)
                {
                    string tok = toks[ti];
                    if (string.IsNullOrEmpty(tok)) continue;
                    if (!tokenToVenue.ContainsKey(tok) && !string.IsNullOrEmpty(canonVenue)) tokenToVenue[tok] = canonVenue;
                    if (!tokenToLocation.ContainsKey(tok) && !string.IsNullOrEmpty(canonLoc)) tokenToLocation[tok] = canonLoc;
                }
            }

            if (ports != null)
            {
                for (int i = 0; i < ports.Count; i++)
                {
                    effectivePorts.Add(ports[i]);
                    RegisterPortAliases(
                        (ports[i].Id ?? string.Empty).Trim(),
                        (ports[i].Venue ?? string.Empty).Trim(),
                        (ports[i].Location ?? string.Empty).Trim());
                }
            }

            var charterPacks = new List<(string packId, string manifestId, int manifestVersion, JsonNode doc)>();
            var maxVersionByManifest = new Dictionary<string, int>(StringComparer.Ordinal);
            var manifestVersionOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    var inp = inputs[i];
                    if (inp == null || inp.Doc == null) continue;

                    if (IsCorridorLaneDoc(inp.Doc))
                    {
                        corridorPacksLinked++;
                        var laneDict = inp.Doc["entries"].AsObject();
                        var lKeys = new List<string>(laneDict.Keys);
                        lKeys.Sort(StringComparer.Ordinal);
                        for (int lk = 0; lk < lKeys.Count; lk++)
                        {
                            string eid = lKeys[lk];
                            var raw = laneDict[eid];
                            if (raw == null || !raw.IsObject || raw["def"] == null || !raw["def"].IsObject) continue;
                            string kind = raw.Str("kind", string.Empty);
                            var def = raw["def"];
                            if (kind == "port")
                            {
                                string venue = def.Str("venue", string.Empty).Trim();
                                string loc = def.Str("location", string.Empty).Trim();
                                RegisterPortAliases(eid, venue, loc);
                                effectivePorts.Add(new StudioPortEntry
                                {
                                    Id = eid,
                                    Venue = !string.IsNullOrEmpty(venue) ? venue : eid,
                                    Location = !string.IsNullOrEmpty(loc) ? loc : eid,
                                });
                            }
                            else if (kind == "route")
                            {
                                string fromLoc = def.Str("from", string.Empty).Trim();
                                string toLoc = def.Str("to", string.Empty).Trim();
                                if (!string.IsNullOrEmpty(fromLoc) && !string.IsNullOrEmpty(toLoc))
                                {
                                    corridorRouteCount++;
                                    if (!corridorAdj.TryGetValue(fromLoc, out var set))
                                    {
                                        set = new HashSet<string>(StringComparer.Ordinal);
                                        corridorAdj[fromLoc] = set;
                                    }
                                    set.Add(toLoc);
                                }
                            }
                        }
                    }

                    if (!IsCharterPortfolioPackDoc(inp.Doc)) continue;

                    var manifest = inp.Doc["manifest"];
                    string manifestId = manifest != null && manifest.IsObject ? manifest.Str("id", string.Empty).Trim() : string.Empty;
                    int manifestVersion = 0;
                    if (manifest != null && manifest.IsObject && manifest["version"] != null && manifest["version"].IsNumber)
                    {
                        double mv = manifest["version"].AsDouble(0.0);
                        if (!double.IsNaN(mv) && !double.IsInfinity(mv) && mv > 0)
                            manifestVersion = (int)Math.Floor(mv);
                    }
                    string trimmedPackId = (inp.PackId ?? string.Empty).Trim();
                    string packId = !string.IsNullOrEmpty(trimmedPackId)
                        ? trimmedPackId
                        : (!string.IsNullOrEmpty(manifestId) ? manifestId : $"charter_{i + 1}");

                    charterPacks.Add((packId, manifestId, manifestVersion, inp.Doc));

                    if (!string.IsNullOrEmpty(manifestId))
                    {
                        if (manifestVersion > 0)
                        {
                            int curMax = maxVersionByManifest.TryGetValue(manifestId, out int cm) ? cm : 0;
                            if (manifestVersion > curMax) maxVersionByManifest[manifestId] = manifestVersion;
                        }
                        string verKey = $"{manifestId}@v{manifestVersion}";
                        if (!manifestVersionOwners.TryGetValue(verKey, out var owners))
                        {
                            owners = new List<string>();
                            manifestVersionOwners[verKey] = owners;
                        }
                        owners.Add(packId);
                    }
                }
            }

            var sortedVerKeys = new List<string>(manifestVersionOwners.Keys);
            sortedVerKeys.Sort(StringComparer.Ordinal);
            for (int vi = 0; vi < sortedVerKeys.Count; vi++)
            {
                string verKey = sortedVerKeys[vi];
                var owners = manifestVersionOwners[verKey];
                if (owners.Count > 1)
                {
                    var sortedOwners = new List<string>(owners);
                    sortedOwners.Sort(StringComparer.Ordinal);
                    rep.Findings.Add(new StudioCharterPortfolioFinding
                    {
                        Severity = "error",
                        Code = "DUPLICATE_CHARTER_MANIFEST_VERSION",
                        TargetId = verKey,
                        Message = $"Duplicate charter manifest '{verKey}' declared across packs: {string.Join(", ", sortedOwners)}.",
                    });
                }
            }

            int historicalSnapshotCount = 0;
            int activeCrewCount = 0;
            int activePassengerCount = 0;
            long totalActiveFundingCr = 0;
            int routablePassengerCount = 0;
            int unroutablePassengerCount = 0;

            var activeDutySeen = new HashSet<string>(StringComparer.Ordinal);
            var activePortsSet = new HashSet<string>(StringComparer.Ordinal);
            var activeNpcOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var activeLegSet = new HashSet<string>(StringComparer.Ordinal);
            var activeLegPairs = new Dictionary<string, (string origin, string dest)>(StringComparer.Ordinal);

            for (int pi = 0; pi < charterPacks.Count; pi++)
            {
                var cp = charterPacks[pi];
                bool isHistoricalSnapshot = false;
                if (!string.IsNullOrEmpty(cp.manifestId) && cp.manifestVersion > 0)
                {
                    int maxVer = maxVersionByManifest.TryGetValue(cp.manifestId, out int mv) ? mv : cp.manifestVersion;
                    if (cp.manifestVersion < maxVer)
                    {
                        isHistoricalSnapshot = true;
                        historicalSnapshotCount++;
                    }
                }

                var audit = Audit(cp.doc, effectivePorts);
                bool readyForRelease = audit.ErrorCount == 0 && audit.ContractScore >= 80;

                if (!isHistoricalSnapshot && audit.ErrorCount > 0)
                {
                    rep.Findings.Add(new StudioCharterPortfolioFinding
                    {
                        Severity = "error",
                        Code = "CHARTER_PACK_INTEGRITY_ERROR",
                        TargetId = cp.packId,
                        Message = $"Charter pack '{cp.packId}' has {audit.ErrorCount} contract integrity error(s) (score {audit.ContractScore}%).",
                    });
                }

                if (!isHistoricalSnapshot)
                {
                    activeCrewCount += audit.CrewCount;
                    activePassengerCount += audit.PassengerCount;
                    totalActiveFundingCr += audit.TotalPassengerFundingCr;

                    var entriesDict = cp.doc["entries"] != null && cp.doc["entries"].IsObject ? cp.doc["entries"].AsObject() : null;
                    if (entriesDict != null)
                    {
                        var eKeys = new List<string>(entriesDict.Keys);
                        eKeys.Sort(StringComparer.Ordinal);
                        for (int ek = 0; ek < eKeys.Count; ek++)
                        {
                            string eid = eKeys[ek];
                            var ev = entriesDict[eid];
                            if (ev != null && ev.IsObject && string.Equals(ev.Str("kind", string.Empty), "npc", StringComparison.Ordinal))
                            {
                                if (!activeNpcOwners.TryGetValue(eid, out var owners))
                                {
                                    owners = new List<string>();
                                    activeNpcOwners[eid] = owners;
                                }
                                owners.Add(cp.packId);
                            }
                        }
                    }

                    for (int ci = 0; ci < audit.CrewContracts.Count; ci++)
                    {
                        var crew = audit.CrewContracts[ci];
                        string pTok = tokenToVenue.TryGetValue(crew.Port, out string pv) ? pv : crew.Port;
                        if (!string.IsNullOrEmpty(pTok)) activePortsSet.Add(pTok);
                        for (int di = 0; di < crew.Duties.Count; di++)
                        {
                            if (IsValidCrewDuty(crew.Duties[di])) activeDutySeen.Add(crew.Duties[di]);
                        }
                    }

                    for (int psi = 0; psi < audit.PassengerContracts.Count; psi++)
                    {
                        var pass = audit.PassengerContracts[psi];
                        string origVenue = tokenToVenue.TryGetValue(pass.Origin, out string ov) ? ov : pass.Origin;
                        string destVenue = tokenToVenue.TryGetValue(pass.Destination, out string dv) ? dv : pass.Destination;
                        if (!string.IsNullOrEmpty(origVenue)) activePortsSet.Add(origVenue);
                        if (!string.IsNullOrEmpty(destVenue)) activePortsSet.Add(destVenue);

                        if (pass.OpeningFareCr > 0 && pass.MaxFareCr == pass.OpeningFareCr)
                        {
                            rep.Findings.Add(new StudioCharterPortfolioFinding
                            {
                                Severity = "warning",
                                Code = "FLAT_PASSENGER_FARE_BAND",
                                TargetId = $"{cp.packId}:{pass.EntryId}",
                                Message = $"Passenger '{pass.EntryId}' ({cp.packId}) has a flat fare band ({pass.OpeningFareCr} cr) with zero negotiation headroom.",
                            });
                        }

                        if (!string.IsNullOrEmpty(origVenue) && !string.IsNullOrEmpty(destVenue) &&
                            !string.Equals(origVenue, destVenue, StringComparison.Ordinal))
                        {
                            string legKey = $"{origVenue}->{destVenue}";
                            activeLegSet.Add(legKey);
                            activeLegPairs[legKey] = (origVenue, destVenue);
                        }

                        if (corridorRouteCount > 0 && !string.IsNullOrEmpty(pass.Origin) && !string.IsNullOrEmpty(pass.Destination) &&
                            !string.Equals(pass.Origin, pass.Destination, StringComparison.Ordinal))
                        {
                            string fromLoc = tokenToLocation.TryGetValue(pass.Origin, out string fl) ? fl : pass.Origin;
                            string toLoc = tokenToLocation.TryGetValue(pass.Destination, out string tl) ? tl : pass.Destination;
                            if (CanReachCorridorLoc(corridorAdj, fromLoc, toLoc))
                            {
                                routablePassengerCount++;
                            }
                            else
                            {
                                unroutablePassengerCount++;
                                rep.Findings.Add(new StudioCharterPortfolioFinding
                                {
                                    Severity = "error",
                                    Code = "UNROUTABLE_PASSENGER_CORRIDOR_LEG",
                                    TargetId = $"{cp.packId}:{pass.EntryId}",
                                    Message = $"Passenger '{pass.EntryId}' ({cp.packId}) route '{pass.Origin} -> {pass.Destination}' has no connected corridor flight path.",
                                });
                            }
                        }
                    }
                }

                rep.Packs.Add(new StudioCharterPortfolioPackRow
                {
                    PackId = cp.packId,
                    ManifestId = cp.manifestId,
                    ManifestVersion = cp.manifestVersion,
                    IsHistoricalSnapshot = isHistoricalSnapshot,
                    CrewCount = audit.CrewCount,
                    PassengerCount = audit.PassengerCount,
                    TotalPassengerFundingCr = audit.TotalPassengerFundingCr,
                    ContractScore = audit.ContractScore,
                    Grade = GradeFromCharterScore(audit.ContractScore),
                    ReadyForRelease = readyForRelease,
                    ErrorCount = audit.ErrorCount,
                    WarningCount = audit.WarningCount,
                });
            }

            var sortedNpcIds = new List<string>(activeNpcOwners.Keys);
            sortedNpcIds.Sort(StringComparer.Ordinal);
            for (int ni = 0; ni < sortedNpcIds.Count; ni++)
            {
                string npcId = sortedNpcIds[ni];
                var owners = activeNpcOwners[npcId];
                if (owners.Count > 1)
                {
                    var sortedOwners = new List<string>(owners);
                    sortedOwners.Sort(StringComparer.Ordinal);
                    rep.Findings.Add(new StudioCharterPortfolioFinding
                    {
                        Severity = "error",
                        Code = "DUPLICATE_CHARTER_NPC_ID",
                        TargetId = npcId,
                        Message = $"Duplicate active charter character '{npcId}' declared across packs: {string.Join(", ", sortedOwners)}.",
                    });
                }
            }

            int totalCharterPacks = rep.Packs.Count;
            int activePackCount = totalCharterPacks - historicalSnapshotCount;
            int readyPackCount = 0;
            for (int i = 0; i < rep.Packs.Count; i++)
                if (rep.Packs[i].ReadyForRelease) readyPackCount++;
            int blockedPackCount = totalCharterPacks - readyPackCount;

            for (int i = 0; i < CanonicalPortfolioDuties.Length; i++)
            {
                string d = CanonicalPortfolioDuties[i];
                if (activeDutySeen.Contains(d)) rep.CoveredDuties.Add(d);
                else rep.MissingDuties.Add(d);
            }

            var activeRouteLegs = new List<string>(activeLegSet);
            activeRouteLegs.Sort(StringComparer.Ordinal);
            rep.ActiveRouteLegs.AddRange(activeRouteLegs);

            for (int i = 0; i < activeRouteLegs.Count; i++)
            {
                string legKey = activeRouteLegs[i];
                var pair = activeLegPairs[legKey];
                string reverseKey = $"{pair.dest}->{pair.origin}";
                if (!activeLegSet.Contains(reverseKey))
                {
                    rep.OneWayRouteLegs.Add(legKey);
                    rep.Findings.Add(new StudioCharterPortfolioFinding
                    {
                        Severity = "warning",
                        Code = "ONE_WAY_PASSENGER_CORRIDOR",
                        TargetId = legKey,
                        Message = $"Passenger corridor leg '{pair.origin} -> {pair.dest}' has no active return passenger charter.",
                    });
                }
            }

            int returnSymmetryPct = activeRouteLegs.Count == 0
                ? 100
                : RoundAwayFromZeroPortfolio(((double)(activeRouteLegs.Count - rep.OneWayRouteLegs.Count) / activeRouteLegs.Count) * 100.0);

            if (totalCharterPacks == 0)
            {
                rep.Findings.Add(new StudioCharterPortfolioFinding
                {
                    Severity = "error",
                    Code = "EMPTY_CHARTER_PORTFOLIO",
                    TargetId = "portfolio",
                    Message = "No valid passenger charter or crew offer packs were supplied to audit.",
                });
            }
            else
            {
                if (activeCrewCount > 0)
                {
                    for (int i = 0; i < rep.MissingDuties.Count; i++)
                    {
                        string mdDuty = rep.MissingDuties[i];
                        rep.Findings.Add(new StudioCharterPortfolioFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_CREW_DUTY_COVERAGE",
                            TargetId = mdDuty,
                            Message = $"Crew roster has zero active '{mdDuty}' duty offers across the portfolio.",
                        });
                    }
                    if (activePassengerCount == 0)
                    {
                        rep.Findings.Add(new StudioCharterPortfolioFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_PASSENGER_CHARTER_PACK",
                            TargetId = "passengers",
                            Message = "Charter portfolio defines crew offers without any active passenger charter packs.",
                        });
                    }
                }
                else if (activePassengerCount > 0)
                {
                    rep.Findings.Add(new StudioCharterPortfolioFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_CREW_OFFER_PACK",
                        TargetId = "crew",
                        Message = "Charter portfolio defines passenger charters without any active crew offer packs.",
                    });
                }
            }

            rep.Packs.Sort((a, b) =>
            {
                int c = (a.IsHistoricalSnapshot ? 1 : 0).CompareTo(b.IsHistoricalSnapshot ? 1 : 0);
                if (c != 0) return c;
                c = (a.ReadyForRelease ? 1 : 0).CompareTo(b.ReadyForRelease ? 1 : 0);
                if (c != 0) return c;
                c = a.ContractScore.CompareTo(b.ContractScore);
                if (c != 0) return c;
                c = b.ErrorCount.CompareTo(a.ErrorCount);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            rep.Findings.Sort((a, b) =>
            {
                int c = (string.Equals(a.Severity, "error", StringComparison.Ordinal) ? 0 : 1)
                    .CompareTo(string.Equals(b.Severity, "error", StringComparison.Ordinal) ? 0 : 1);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Code, b.Code);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.TargetId, b.TargetId);
                if (c != 0) return c;
                return string.CompareOrdinal(a.Message, b.Message);
            });

            int errorCount = 0;
            int warningCount = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (string.Equals(rep.Findings[i].Severity, "error", StringComparison.Ordinal)) errorCount++;
                else warningCount++;
            }

            int portfolioScore = totalCharterPacks == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - errorCount * 16 - warningCount * 5));
            string grade = GradeFromCharterScore(portfolioScore);

            var sortedPorts = new List<string>(activePortsSet);
            sortedPorts.Sort(StringComparer.Ordinal);
            rep.DistinctActivePorts.AddRange(sortedPorts);

            rep.TotalCharterPacks = totalCharterPacks;
            rep.ActivePackCount = activePackCount;
            rep.HistoricalSnapshotCount = historicalSnapshotCount;
            rep.ReadyPackCount = readyPackCount;
            rep.BlockedPackCount = blockedPackCount;
            rep.CorridorPacksLinked = corridorPacksLinked;
            rep.ActiveCrewCount = activeCrewCount;
            rep.ActivePassengerCount = activePassengerCount;
            rep.TotalActiveFundingCr = totalActiveFundingCr;
            rep.ReturnSymmetryPct = returnSymmetryPct;
            rep.RoutablePassengerCount = routablePassengerCount;
            rep.UnroutablePassengerCount = unroutablePassengerCount;
            rep.ErrorCount = errorCount;
            rep.WarningCount = warningCount;
            rep.PortfolioScore = portfolioScore;
            rep.Grade = grade;
            rep.Summary = $"Charter portfolio: advice score {portfolioScore}% · {readyPackCount}/{totalCharterPacks} packs without errors ({historicalSnapshotCount} hist) · {activeCrewCount} crew ({rep.CoveredDuties.Count}/4 duties) · {activePassengerCount} passengers ({returnSymmetryPct}% return, {totalActiveFundingCr} cr) · {errorCount}e/{warningCount}w";

            string coveredStr = rep.CoveredDuties.Count > 0 ? string.Join(", ", rep.CoveredDuties) : "none";
            string portsStr = rep.DistinctActivePorts.Count > 0 ? string.Join(", ", rep.DistinctActivePorts) : "none";
            var md = new StringBuilder();
            md.Append("## Multi-Pack Passenger, Crew & Corridor Charter Portfolio Matrix\n\n");
            md.Append($"- **Advice score:** {portfolioScore}% — {errorCount} error(s), {warningCount} warning(s)\n");
            md.Append($"- **Packs:** {totalCharterPacks} charter pack(s) ({activePackCount} active, {historicalSnapshotCount} historical, {readyPackCount}/{totalCharterPacks} without errors) · {corridorPacksLinked} corridor pack(s) linked\n");
            md.Append($"- **Workforce & Travel:** {activeCrewCount} active crew ({rep.CoveredDuties.Count}/4 duties: {coveredStr}) · {activePassengerCount} active passenger(s) ({totalActiveFundingCr} cr total funding, {returnSymmetryPct}% return symmetry)\n");
            md.Append($"- **Corridor Reach:** {rep.DistinctActivePorts.Count} active port(s) ({portsStr}) · {routablePassengerCount} routable / {unroutablePassengerCount} unroutable legs");

            if (rep.Packs.Count > 0)
            {
                md.Append("\n\n### Charter Packs (Weakest First)\n\n");
                md.Append("| Pack | Version | Crew | Passengers | Funding (cr) | Score | Status |\n");
                md.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rep.Packs.Count; i++)
                {
                    var pr = rep.Packs[i];
                    string verStr = pr.ManifestVersion > 0 ? $"v{pr.ManifestVersion}" : "-";
                    string status = pr.IsHistoricalSnapshot ? "historical" : (pr.ErrorCount == 0 ? "no errors" : "has errors");
                    md.Append($"\n| `{pr.PackId}` | {verStr} | {pr.CrewCount} | {pr.PassengerCount} | {pr.TotalPassengerFundingCr} | {pr.ContractScore}% | {status} |");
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
