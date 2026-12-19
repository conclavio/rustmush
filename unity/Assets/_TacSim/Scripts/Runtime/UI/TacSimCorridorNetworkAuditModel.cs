// Unity Content Studio Solar Corridor Port Graph Connectivity, Route Symmetry,
// and Market Liquidity Auditor — parity with web/src/lib/content/corridor-network-audit.ts (PR 46).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioCorridorNetworkFinding
    {
        public string Severity = "warn";
        public string Code = string.Empty;
        public string EntryId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioAsymmetricRoutePair
    {
        public string ForwardRouteId = string.Empty;
        public string ReverseRouteId = string.Empty;
        public string FromLocation = string.Empty;
        public string ToLocation = string.Empty;
        public double ForwardSeconds;
        public double ReverseSeconds;
        public int DeltaPct;
        public double ForwardPropellant;
        public double ReversePropellant;
    }

    public sealed class StudioPortNetworkSummary
    {
        public string PortId = string.Empty;
        public string LocationId = string.Empty;
        public string Venue = string.Empty;
        public bool IsMiningSite;
        public int OutboundRoutes;
        public int InboundRoutes;
        public bool ReachableFromAnchor;
        public bool CanReturnToAnchor;
        public int OrgCount;
        public long TotalCapitalCr;
        public int VendorCount;
        public int AskCount;
        public int BidCount;
        public bool SellsPropellant;
        public bool SellsProvisions;
        public int? WorkshopMultiplierPermille;
    }

    public sealed class StudioCorridorNetworkAuditReport
    {
        public string AnchorLocationId = string.Empty;
        public int PortCount;
        public int HubCount;
        public int SiteCount;
        public int RouteCount;
        public int ReachablePortCount;
        public bool StronglyConnected;
        public long TotalCorridorCapitalCr;
        public int TotalVendors;
        public int TotalAsks;
        public int TotalBids;
        public readonly List<StudioPortNetworkSummary> Ports = new List<StudioPortNetworkSummary>();
        public readonly List<StudioAsymmetricRoutePair> AsymmetricPairs = new List<StudioAsymmetricRoutePair>();
        public readonly List<StudioCorridorNetworkFinding> Findings = new List<StudioCorridorNetworkFinding>();
        public int ErrorCount;
        public int WarningCount;
    }

    public static class TacSimCorridorNetworkAuditModel
    {
        private sealed class RawRoute
        {
            public string RouteId;
            public string From;
            public string To;
            public double DurationSeconds;
            public double Propellant;
        }

        public static StudioCorridorNetworkAuditReport Audit(JsonNode doc)
        {
            var rep = new StudioCorridorNetworkAuditReport();
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return rep;

            var entries = doc["entries"].AsObject();
            var locationIds = new HashSet<string>(StringComparer.Ordinal);
            var bodyByLoc = new Dictionary<string, string>(StringComparer.Ordinal);
            var routeIds = new HashSet<string>(StringComparer.Ordinal);
            var rawPorts = new List<KeyValuePair<string, JsonNode>>();
            var rawRoutes = new List<RawRoute>();

            foreach (var kv in entries)
            {
                if (!kv.Value.IsObject) continue;
                string kind = kv.Value.Str("kind", string.Empty);
                var def = kv.Value["def"];
                if (!def.IsObject) continue;

                if (kind == "location" || kind == "place")
                {
                    locationIds.Add(kv.Key);
                    string body = def.Str("body", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(body)) bodyByLoc[kv.Key] = body;
                }
                else if (kind == "port")
                {
                    rawPorts.Add(new KeyValuePair<string, JsonNode>(kv.Key, def));
                    string loc = def.Str("location", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(loc)) locationIds.Add(loc);
                }
                else if (kind == "route")
                {
                    routeIds.Add(kv.Key);
                    string from = def.Str("from", def.Str("origin", string.Empty)).Trim();
                    string to = def.Str("to", def.Str("destination", string.Empty)).Trim();
                    rawRoutes.Add(new RawRoute
                    {
                        RouteId = kv.Key,
                        From = from,
                        To = to,
                        DurationSeconds = ComputeRouteDurationSeconds(def),
                        Propellant = def.Double("propellant", 0.0)
                    });
                }
            }

            var fwdAdj = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var revAdj = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var outCount = new Dictionary<string, int>(StringComparer.Ordinal);
            var inCount = new Dictionary<string, int>(StringComparer.Ordinal);
            var routesByDir = new Dictionary<string, List<RawRoute>>(StringComparer.Ordinal);

            for (int i = 0; i < rawRoutes.Count; i++)
            {
                var r = rawRoutes[i];
                if (string.IsNullOrEmpty(r.From) || !locationIds.Contains(r.From))
                    AddFinding(rep, "error", "DANGLING_ROUTE_ENDPOINT", r.RouteId, $"Route '{r.RouteId}' origin '{r.From}' not found.");
                if (string.IsNullOrEmpty(r.To) || !locationIds.Contains(r.To))
                    AddFinding(rep, "error", "DANGLING_ROUTE_ENDPOINT", r.RouteId, $"Route '{r.RouteId}' destination '{r.To}' not found.");
                if (!string.IsNullOrEmpty(r.From) && string.Equals(r.From, r.To, StringComparison.Ordinal))
                    AddFinding(rep, "error", "SELF_LOOP_ROUTE", r.RouteId, $"Route '{r.RouteId}' starts and ends at the same location '{r.From}'.");
                if (r.DurationSeconds <= 0.0)
                    AddFinding(rep, "error", "NON_POSITIVE_ROUTE_DURATION", r.RouteId, $"Route '{r.RouteId}' has non-positive total duration ({r.DurationSeconds:0}s).");

                if (!string.IsNullOrEmpty(r.From) && !string.IsNullOrEmpty(r.To))
                {
                    AddEdge(fwdAdj, r.From, r.To);
                    AddEdge(revAdj, r.To, r.From);
                    outCount[r.From] = (outCount.TryGetValue(r.From, out int oc) ? oc : 0) + 1;
                    inCount[r.To] = (inCount.TryGetValue(r.To, out int ic) ? ic : 0) + 1;
                    string dir = r.From + "->" + r.To;
                    if (!routesByDir.TryGetValue(dir, out var list))
                    {
                        list = new List<RawRoute>();
                        routesByDir[dir] = list;
                    }
                    list.Add(r);
                }
            }

            // Pick anchor hub
            string anchor = string.Empty;
            for (int i = 0; i < rawPorts.Count; i++)
            {
                string loc = rawPorts[i].Value.Str("location", rawPorts[i].Key);
                if (loc == "ceres_freeport") { anchor = loc; break; }
            }
            if (string.IsNullOrEmpty(anchor))
            {
                for (int i = 0; i < rawPorts.Count; i++)
                {
                    if (!rawPorts[i].Value["site"].IsObject)
                    {
                        anchor = rawPorts[i].Value.Str("location", rawPorts[i].Key);
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(anchor) && rawPorts.Count > 0)
                anchor = rawPorts[0].Value.Str("location", rawPorts[0].Key);

            rep.AnchorLocationId = anchor;
            var reachFwd = !string.IsNullOrEmpty(anchor) ? BfsReachable(anchor, fwdAdj) : new HashSet<string>(StringComparer.Ordinal);
            var reachRev = !string.IsNullOrEmpty(anchor) ? BfsReachable(anchor, revAdj) : new HashSet<string>(StringComparer.Ordinal);

            // Check asymmetric opposing direct routes
            var checkedPairs = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rawRoutes.Count; i++)
            {
                var r = rawRoutes[i];
                if (string.IsNullOrEmpty(r.From) || string.IsNullOrEmpty(r.To) || r.From == r.To) continue;
                string pairKey = string.CompareOrdinal(r.From, r.To) < 0 ? r.From + "|" + r.To : r.To + "|" + r.From;
                if (!checkedPairs.Add(pairKey)) continue;

                if (!routesByDir.TryGetValue(r.From + "->" + r.To, out var fwdList) ||
                    !routesByDir.TryGetValue(r.To + "->" + r.From, out var revList))
                    continue;

                var bestFwd = PickFastest(fwdList);
                var bestRev = PickFastest(revList);
                double maxDur = Math.Max(bestFwd.DurationSeconds, bestRev.DurationSeconds);
                double diff = Math.Abs(bestFwd.DurationSeconds - bestRev.DurationSeconds);
                int deltaPct = maxDur > 0.0 ? (int)Math.Round(diff / maxDur * 100.0, MidpointRounding.AwayFromZero) : 0;
                bool propMismatch = Math.Abs(bestFwd.Propellant - bestRev.Propellant) > 0.001;
                bodyByLoc.TryGetValue(r.From, out string fromBody);
                bodyByLoc.TryGetValue(r.To, out string toBody);
                bool isInterBody = !string.IsNullOrEmpty(fromBody) && !string.IsNullOrEmpty(toBody) &&
                    !string.Equals(fromBody, toBody, StringComparison.Ordinal);

                if ((!isInterBody && deltaPct > 15 && diff >= 60.0) || propMismatch)
                {
                    rep.AsymmetricPairs.Add(new StudioAsymmetricRoutePair
                    {
                        ForwardRouteId = bestFwd.RouteId,
                        ReverseRouteId = bestRev.RouteId,
                        FromLocation = r.From,
                        ToLocation = r.To,
                        ForwardSeconds = bestFwd.DurationSeconds,
                        ReverseSeconds = bestRev.DurationSeconds,
                        DeltaPct = deltaPct,
                        ForwardPropellant = bestFwd.Propellant,
                        ReversePropellant = bestRev.Propellant
                    });
                    AddFinding(rep, "warn", "ASYMMETRIC_ROUTE_PAIR", bestFwd.RouteId,
                        $"Routes '{bestFwd.RouteId}' and '{bestRev.RouteId}' differ by {deltaPct}%.");
                }
            }

            // Audit ports
            rep.RouteCount = rawRoutes.Count;
            bool allConnected = rawPorts.Count > 0;

            for (int i = 0; i < rawPorts.Count; i++)
            {
                string portId = rawPorts[i].Key;
                var def = rawPorts[i].Value;
                string loc = def.Str("location", portId);
                string venue = def.Str("venue", portId);
                bool isSite = def["site"].IsObject;
                if (isSite) rep.SiteCount++; else rep.HubCount++;

                bool canReach = string.IsNullOrEmpty(anchor) || reachFwd.Contains(loc);
                bool canReturn = string.IsNullOrEmpty(anchor) || reachRev.Contains(loc);
                if (canReach) rep.ReachablePortCount++;
                if (!canReach || !canReturn) allConnected = false;

                if (!canReach)
                    AddFinding(rep, "error", "ISOLATED_PORT", portId, $"Port '{venue}' ({loc}) is unreachable from '{anchor}'.");
                else if (!canReturn)
                    AddFinding(rep, "error", "ONE_WAY_PORT", portId, $"Port '{venue}' ({loc}) has no return path to '{anchor}'.");

                if (def["routes"].IsObject)
                {
                    foreach (var rkv in def["routes"].AsObject())
                    {
                        var arr = rkv.Value.AsArray();
                        if (arr == null) continue;
                        for (int j = 0; j < arr.Count; j++)
                        {
                            string rid = arr[j].Kind == JsonKind.String ? arr[j].AsString() : string.Empty;
                            if (!string.IsNullOrEmpty(rid) && !routeIds.Contains(rid))
                                AddFinding(rep, "error", "MISSING_PORT_ROUTE_REF", portId, $"Port '{venue}' references missing route '{rid}'.");
                        }
                    }
                }

                var orgIds = new HashSet<string>(StringComparer.Ordinal);
                long portCap = 0L;
                var orgs = def["orgs"].AsArray();
                int orgCount = orgs != null ? orgs.Count : 0;
                if (orgs != null)
                {
                    for (int j = 0; j < orgs.Count; j++)
                    {
                        if (!orgs[j].IsObject) continue;
                        string oid = orgs[j].Str("id", string.Empty).Trim();
                        if (!string.IsNullOrEmpty(oid)) orgIds.Add(oid);
                        double cap = orgs[j].Double("capital_major", 0.0);
                        if (cap > 0.0) portCap += (long)Math.Round(cap, MidpointRounding.AwayFromZero);
                    }
                }
                rep.TotalCorridorCapitalCr += portCap;

                var vendors = def["vendors"].AsArray();
                int vendorCount = vendors != null ? vendors.Count : 0;
                int askCount = 0, bidCount = 0;
                bool sellsProp = false, sellsProv = false;

                if (vendors != null)
                {
                    for (int j = 0; j < vendors.Count; j++)
                    {
                        var v = vendors[j];
                        if (!v.IsObject) continue;
                        string vorg = v.Str("org", string.Empty).Trim();
                        if (!string.IsNullOrEmpty(vorg) && !orgIds.Contains(vorg))
                            AddFinding(rep, "error", "UNASSIGNED_VENDOR_ORG", portId, $"Port '{venue}' vendor org '{vorg}' is not declared.");

                        var asks = v["asks"].AsArray();
                        var bids = v["bids"].AsArray();
                        if (asks != null)
                        {
                            askCount += asks.Count;
                            for (int a = 0; a < asks.Count; a++)
                            {
                                string g = asks[a].IsObject ? asks[a].Str("good", string.Empty) : string.Empty;
                                if (g == "propellant") sellsProp = true;
                                if (g == "provisions") sellsProv = true;
                            }
                        }
                        if (bids != null) bidCount += bids.Count;
                    }
                }

                rep.TotalVendors += vendorCount;
                rep.TotalAsks += askCount;
                rep.TotalBids += bidCount;

                if (!isSite)
                {
                    if (!sellsProp || !sellsProv)
                        AddFinding(rep, "warn", "MISSING_ESSENTIAL_SUPPLY", portId, $"Hub '{venue}' lacks standing fuel or provisions ask.");
                    if (portCap < 100000L)
                        AddFinding(rep, "warn", "THIN_PORT_CAPITAL", portId, $"Hub '{venue}' org capital ({portCap} cr) below 100,000 cr.");
                }

                var workshop = def["workshop"];
                int? workshopMult = null;
                if (workshop.IsObject && (workshop["multiplier_permille"].Kind == JsonKind.Int || workshop["multiplier_permille"].Kind == JsonKind.Float))
                {
                    workshopMult = workshop.Int("multiplier_permille", 0);
                }

                rep.Ports.Add(new StudioPortNetworkSummary
                {
                    PortId = portId,
                    LocationId = loc,
                    Venue = venue,
                    IsMiningSite = isSite,
                    OutboundRoutes = outCount.TryGetValue(loc, out int oc) ? oc : 0,
                    InboundRoutes = inCount.TryGetValue(loc, out int ic) ? ic : 0,
                    ReachableFromAnchor = canReach,
                    CanReturnToAnchor = canReturn,
                    OrgCount = orgCount,
                    TotalCapitalCr = portCap,
                    VendorCount = vendorCount,
                    AskCount = askCount,
                    BidCount = bidCount,
                    SellsPropellant = sellsProp,
                    SellsProvisions = sellsProv,
                    WorkshopMultiplierPermille = workshopMult
                });
            }

            rep.Ports.Sort((a, b) =>
            {
                if (a.IsMiningSite != b.IsMiningSite) return a.IsMiningSite ? 1 : -1;
                int capCmp = b.TotalCapitalCr.CompareTo(a.TotalCapitalCr);
                return capCmp != 0 ? capCmp : string.Compare(a.Venue, b.Venue, StringComparison.Ordinal);
            });

            rep.PortCount = rep.Ports.Count;
            rep.StronglyConnected = allConnected;
            return rep;
        }

        public static JsonNode SymmetrizeAsymmetricRoutes(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var rep = Audit(doc);
            if (rep.AsymmetricPairs.Count == 0) return doc;

            var next = doc.Clone();
            var entries = next["entries"];
            if (!entries.IsObject) return next;
            var bodyByLoc = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in entries.AsObject())
            {
                if (!kv.Value.IsObject) continue;
                string kind = kv.Value.Str("kind", string.Empty);
                if ((kind == "location" || kind == "place") && kv.Value["def"].IsObject)
                {
                    string body = kv.Value["def"].Str("body", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(body)) bodyByLoc[kv.Key] = body;
                }
            }

            for (int i = 0; i < rep.AsymmetricPairs.Count; i++)
            {
                var p = rep.AsymmetricPairs[i];
                bodyByLoc.TryGetValue(p.FromLocation, out string fromBody);
                bodyByLoc.TryGetValue(p.ToLocation, out string toBody);
                bool isInterBody = !string.IsNullOrEmpty(fromBody) && !string.IsNullOrEmpty(toBody) &&
                    !string.Equals(fromBody, toBody, StringComparison.Ordinal);
                long avgSec = Math.Max(1L, (long)Math.Round((p.ForwardSeconds + p.ReverseSeconds) / 2.0, MidpointRounding.AwayFromZero));
                long avgProp = Math.Max(0L, (long)Math.Round((p.ForwardPropellant + p.ReversePropellant) / 2.0, MidpointRounding.AwayFromZero));

                ApplyRouteSymmetry(entries[p.ForwardRouteId], avgSec, avgProp, isInterBody);
                ApplyRouteSymmetry(entries[p.ReverseRouteId], avgSec, avgProp, isInterBody);
                fixedCount++;
            }

            return next;
        }

        private static void ApplyRouteSymmetry(JsonNode entry, long avgSec, long avgProp, bool isInterBody)
        {
            if (entry == null || !entry.IsObject || entry.Str("kind", string.Empty) != "route") return;
            var def = entry["def"];
            if (!def.IsObject) return;
            if (!isInterBody)
            {
                var legs = def["legs"].AsArray();
                long targetTotal = (legs != null && legs.Count > 0) ? Math.Max(legs.Count, avgSec) : avgSec;
                if (legs != null && legs.Count > 0)
                {
                    long prefix = 0L;
                    for (int i = 0; i < legs.Count - 1; i++)
                    {
                        if (legs[i].IsObject) prefix += Math.Max(0L, (long)Math.Round(legs[i].Double("base_s", 0.0), MidpointRounding.AwayFromZero));
                    }
                    if (targetTotal - prefix >= 1L)
                    {
                        var last = legs[legs.Count - 1];
                        if (last.IsObject) last["base_s"] = JsonNode.FromLong(targetTotal - prefix);
                    }
                    else
                    {
                        double[] weights = new double[legs.Count];
                        double weightSum = 0.0;
                        for (int i = 0; i < legs.Count; i++)
                        {
                            double s = legs[i].IsObject ? legs[i].Double("base_s", 0.0) : 0.0;
                            weights[i] = s > 0.0 ? s : 1.0;
                            weightSum += weights[i];
                        }
                        long allocated = 0L;
                        for (int i = 0; i < legs.Count - 1; i++)
                        {
                            long remaining = legs.Count - 1 - i;
                            long maxAllowed = targetTotal - allocated - remaining;
                            long share = Math.Max(1L, Math.Min(maxAllowed, (long)Math.Round((weights[i] / weightSum) * targetTotal, MidpointRounding.AwayFromZero)));
                            if (legs[i].IsObject) legs[i]["base_s"] = JsonNode.FromLong(share);
                            allocated += share;
                        }
                        var last = legs[legs.Count - 1];
                        if (last.IsObject) last["base_s"] = JsonNode.FromLong(Math.Max(1L, targetTotal - allocated));
                    }
                }
                if (def["duration_seconds"] != null && !def["duration_seconds"].IsNull)
                    def["duration_seconds"] = JsonNode.FromLong(targetTotal);
            }
            if ((def["propellant"] != null && !def["propellant"].IsNull) || avgProp > 0L)
                def["propellant"] = JsonNode.FromLong(avgProp);
        }

        private static double ComputeRouteDurationSeconds(JsonNode def)
        {
            double explicitSec = def.Double("duration_seconds", 0.0);
            if (explicitSec > 0.0) return explicitSec;
            var legs = def["legs"].AsArray();
            if (legs == null) return 0.0;
            double sum = 0.0;
            for (int i = 0; i < legs.Count; i++)
            {
                if (legs[i].IsObject)
                {
                    double s = legs[i].Double("base_s", 0.0);
                    if (s > 0.0) sum += s;
                }
            }
            return sum;
        }

        private static RawRoute PickFastest(List<RawRoute> list)
        {
            RawRoute best = null;
            for (int i = 0; i < list.Count; i++)
            {
                var cand = list[i];
                if (cand.DurationSeconds <= 0.0) continue;
                if (best == null || cand.DurationSeconds < best.DurationSeconds ||
                    (cand.DurationSeconds == best.DurationSeconds && string.CompareOrdinal(cand.RouteId, best.RouteId) < 0))
                    best = cand;
            }
            if (best != null) return best;
            best = list[0];
            for (int i = 1; i < list.Count; i++)
            {
                if (list[i].DurationSeconds < best.DurationSeconds ||
                    (list[i].DurationSeconds == best.DurationSeconds && string.CompareOrdinal(list[i].RouteId, best.RouteId) < 0))
                    best = list[i];
            }
            return best;
        }

        private static void AddEdge(Dictionary<string, HashSet<string>> adj, string a, string b)
        {
            if (!adj.TryGetValue(a, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                adj[a] = set;
            }
            set.Add(b);
        }

        private static HashSet<string> BfsReachable(string start, Dictionary<string, HashSet<string>> adj)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal) { start };
            var queue = new Queue<string>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                string cur = queue.Dequeue();
                if (!adj.TryGetValue(cur, out var nexts)) continue;
                foreach (var n in nexts)
                {
                    if (visited.Add(n)) queue.Enqueue(n);
                }
            }
            return visited;
        }

        private static void AddFinding(StudioCorridorNetworkAuditReport rep, string sev, string code, string entryId, string msg)
        {
            rep.Findings.Add(new StudioCorridorNetworkFinding
            {
                Severity = sev,
                Code = code,
                EntryId = entryId,
                Message = msg
            });
            if (sev == "error") rep.ErrorCount++;
            else rep.WarningCount++;
        }
    }
}
