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
                    if (!IsPortMiningSite(rawPorts[i].Value))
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
                bool isSite = IsPortMiningSite(def);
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

        public const long HubCapitalFloorCr = 100000L;
        public const long DefaultPropellantAskCr = 45L;
        public const long DefaultProvisionsAskCr = 12L;
        public const long DefaultEssentialStockQty = 500L;

        public sealed class StudioCorridorOneWayLeg
        {
            public string SourceRouteId = string.Empty;
            public string FromLocation = string.Empty;
            public string ToLocation = string.Empty;
            public double DurationSeconds;
            public long Propellant;
        }

        public sealed class StudioCorridorServiceReadinessReport
        {
            public int HubCount;
            public int SiteCount;
            public int RouteCount;
            public int UniqueUndirectedPairs;
            public int BidirectionalPairs;
            public readonly List<StudioCorridorOneWayLeg> OneWayLegs = new List<StudioCorridorOneWayLeg>();
            public readonly List<string> HubsMissingPropellant = new List<string>();
            public readonly List<string> HubsMissingProvisions = new List<string>();
            public readonly List<string> ThinCapitalHubs = new List<string>();
            public int AsymmetricPairCount;
            public int NetworkErrorCount;
            public double FuelCoveragePct = 100.0;
            public double ProvisionsCoveragePct = 100.0;
            public double RouteSymmetryPct = 100.0;
            public int ReadinessScore = 100;
            public string ReadinessGrade = "A";
            public bool NeedsHealing;
        }

        public sealed class StudioCorridorServiceHealResult
        {
            public bool Healed;
            public int ReturnRoutesAdded;
            public int EssentialSuppliesAdded;
            public int HubsRecapitalized;
            public int AsymmetricFixed;
            public int ScoreBefore = 100;
            public int ScoreAfter = 100;
        }

        public static StudioCorridorServiceReadinessReport AnalyzeServiceReadiness(JsonNode doc)
        {
            var audit = Audit(doc);
            var rep = new StudioCorridorServiceReadinessReport
            {
                SiteCount = audit.SiteCount,
                RouteCount = audit.RouteCount,
                AsymmetricPairCount = audit.AsymmetricPairs.Count,
                NetworkErrorCount = audit.ErrorCount,
            };

            var routesByDir = new Dictionary<string, List<(string id, string from, string to, double dur, long prop)>>(StringComparer.Ordinal);
            var undirected = new HashSet<string>(StringComparer.Ordinal);

            if (doc != null && doc.IsObject && doc["entries"].IsObject)
            {
                foreach (var kv in doc["entries"].AsObject())
                {
                    var entry = kv.Value;
                    if (!entry.IsObject || entry.Str("kind", string.Empty) != "route" || !entry["def"].IsObject)
                        continue;
                    var def = entry["def"];
                    string from = def.Str("from", string.Empty).Trim();
                    if (string.IsNullOrEmpty(from)) from = def.Str("origin", string.Empty).Trim();
                    string to = def.Str("to", string.Empty).Trim();
                    if (string.IsNullOrEmpty(to)) to = def.Str("destination", string.Empty).Trim();
                    if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || string.Equals(from, to, StringComparison.Ordinal))
                        continue;

                    string dirKey = from + "->" + to;
                    if (!routesByDir.TryGetValue(dirKey, out var list))
                    {
                        list = new List<(string, string, string, double, long)>();
                        routesByDir[dirKey] = list;
                    }
                    list.Add((kv.Key, from, to, ComputeRouteDurationSeconds(def), def.Long("propellant", 0L)));
                    string ua = string.CompareOrdinal(from, to) < 0 ? from : to;
                    string ub = string.CompareOrdinal(from, to) < 0 ? to : from;
                    undirected.Add(ua + "|" + ub);
                }
            }

            foreach (var key in undirected)
            {
                int sep = key.IndexOf('|');
                string a = key.Substring(0, sep);
                string b = key.Substring(sep + 1);
                if (routesByDir.ContainsKey(a + "->" + b) && routesByDir.ContainsKey(b + "->" + a))
                    rep.BidirectionalPairs++;
            }

            foreach (var kv in routesByDir)
            {
                int arrow = kv.Key.IndexOf("->", StringComparison.Ordinal);
                string from = kv.Key.Substring(0, arrow);
                string to = kv.Key.Substring(arrow + 2);
                if (routesByDir.ContainsKey(to + "->" + from)) continue;

                var list = kv.Value;
                var pool = new List<(string id, string from, string to, double dur, long prop)>();
                for (int i = 0; i < list.Count; i++)
                    if (list[i].dur > 0.0) pool.Add(list[i]);
                if (pool.Count == 0) pool.AddRange(list);
                pool.Sort((a, b) =>
                {
                    int c = a.dur.CompareTo(b.dur);
                    return c != 0 ? c : string.CompareOrdinal(a.id, b.id);
                });
                var best = pool[0];
                rep.OneWayLegs.Add(new StudioCorridorOneWayLeg
                {
                    SourceRouteId = best.id,
                    FromLocation = from,
                    ToLocation = to,
                    DurationSeconds = best.dur,
                    Propellant = best.prop,
                });
            }
            rep.OneWayLegs.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.FromLocation, b.FromLocation);
                return c != 0 ? c : string.CompareOrdinal(a.ToLocation, b.ToLocation);
            });

            int hubCount = 0;
            for (int i = 0; i < audit.Ports.Count; i++)
            {
                var p = audit.Ports[i];
                if (p.IsMiningSite) continue;
                hubCount++;
                if (!p.SellsPropellant) rep.HubsMissingPropellant.Add(p.PortId);
                if (!p.SellsProvisions) rep.HubsMissingProvisions.Add(p.PortId);
                if (p.TotalCapitalCr < HubCapitalFloorCr) rep.ThinCapitalHubs.Add(p.PortId);
            }
            rep.HubsMissingPropellant.Sort(StringComparer.Ordinal);
            rep.HubsMissingProvisions.Sort(StringComparer.Ordinal);
            rep.ThinCapitalHubs.Sort(StringComparer.Ordinal);

            rep.HubCount = hubCount;
            rep.UniqueUndirectedPairs = undirected.Count;
            rep.FuelCoveragePct = hubCount > 0
                ? Math.Round(((hubCount - rep.HubsMissingPropellant.Count) / (double)hubCount) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 100.0;
            rep.ProvisionsCoveragePct = hubCount > 0
                ? Math.Round(((hubCount - rep.HubsMissingProvisions.Count) / (double)hubCount) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 100.0;
            rep.RouteSymmetryPct = rep.UniqueUndirectedPairs > 0
                ? Math.Round((rep.BidirectionalPairs / (double)rep.UniqueUndirectedPairs) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 100.0;

            int penalty =
                Math.Min(40, rep.NetworkErrorCount * 20) +
                Math.Min(25, rep.OneWayLegs.Count * 10) +
                Math.Min(24, (rep.HubsMissingPropellant.Count + rep.HubsMissingProvisions.Count) * 8) +
                Math.Min(20, rep.ThinCapitalHubs.Count * 10) +
                Math.Min(15, rep.AsymmetricPairCount * 5);
            rep.ReadinessScore = Math.Max(0, Math.Min(100, 100 - penalty));
            rep.ReadinessGrade = rep.ReadinessScore >= 90 ? "A" : rep.ReadinessScore >= 75 ? "B" : rep.ReadinessScore >= 60 ? "C" : rep.ReadinessScore >= 40 ? "D" : "F";
            rep.NeedsHealing =
                rep.OneWayLegs.Count > 0 ||
                rep.HubsMissingPropellant.Count > 0 ||
                rep.HubsMissingProvisions.Count > 0 ||
                rep.ThinCapitalHubs.Count > 0 ||
                rep.AsymmetricPairCount > 0;
            return rep;
        }

        public static JsonNode HealNetworkServices(JsonNode doc, out StudioCorridorServiceHealResult result)
        {
            var before = AnalyzeServiceReadiness(doc);
            result = new StudioCorridorServiceHealResult
            {
                ScoreBefore = before.ReadinessScore,
                ScoreAfter = before.ReadinessScore,
            };
            if (!before.NeedsHealing || doc == null || !doc.IsObject) return doc;

            JsonNode working = doc;
            if (before.AsymmetricPairCount > 0)
            {
                working = SymmetrizeAsymmetricRoutes(working, out int asymFixed);
                result.AsymmetricFixed = asymFixed;
            }

            var next = working.Clone();
            if (!next["entries"].IsObject) next["entries"] = JsonNode.NewObject();
            var entriesObj = next["entries"].AsObject();

            // Step 2: Synthesize missing return routes
            for (int i = 0; i < before.OneWayLegs.Count; i++)
            {
                var ow = before.OneWayLegs[i];
                var srcDef = entriesObj.TryGetValue(ow.SourceRouteId, out var srcEntry) && srcEntry.IsObject && srcEntry["def"].IsObject
                    ? srcEntry["def"]
                    : JsonNode.NewObject();
                var revDef = srcDef.Clone();
                var revDefObj = revDef.AsObject();
                if (revDef.ContainsKey("origin") || revDef.ContainsKey("destination"))
                {
                    revDefObj["origin"] = JsonNode.FromString(ow.ToLocation);
                    revDefObj["destination"] = JsonNode.FromString(ow.FromLocation);
                }
                if (revDef.ContainsKey("from") || revDef.ContainsKey("to") || !revDef.ContainsKey("origin"))
                {
                    revDefObj["from"] = JsonNode.FromString(ow.ToLocation);
                    revDefObj["to"] = JsonNode.FromString(ow.FromLocation);
                }
                var legsArr = revDef["legs"].AsArray();
                if (legsArr != null && legsArr.Count > 1)
                {
                    var reversed = JsonNode.NewArray();
                    for (int li = legsArr.Count - 1; li >= 0; li--) reversed.Add(legsArr[li].Clone());
                    revDefObj["legs"] = reversed;
                }

                string baseId = "route." + ow.ToLocation + "_to_" + ow.FromLocation;
                string newId = baseId;
                int suffix = 2;
                while (entriesObj.ContainsKey(newId))
                    newId = baseId + "_" + suffix++;

                var newEntry = JsonNode.NewObject();
                newEntry["kind"] = JsonNode.FromString("route");
                newEntry["def"] = revDef;
                entriesObj[newId] = newEntry;
                result.ReturnRoutesAdded++;

                foreach (var kv in entriesObj)
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "port" || !kv.Value["def"].IsObject)
                        continue;
                    var pDef = kv.Value["def"];
                    string loc = pDef.Str("location", kv.Key).Trim();
                    if (string.Equals(loc, ow.ToLocation, StringComparison.Ordinal) && pDef["routes"].IsArray)
                    {
                        var rArr = pDef["routes"].AsArray();
                        bool exists = false;
                        for (int ri = 0; ri < rArr.Count; ri++)
                            if (rArr[ri].AsString(string.Empty) == newId) { exists = true; break; }
                        if (!exists) pDef["routes"].Add(JsonNode.FromString(newId));
                    }
                }
            }

            // Step 3: Seed missing essential supplies (propellant / provisions) on trade hubs
            var missingPropSet = new HashSet<string>(before.HubsMissingPropellant, StringComparer.Ordinal);
            var missingProvSet = new HashSet<string>(before.HubsMissingProvisions, StringComparer.Ordinal);
            var supplyHubs = new HashSet<string>(before.HubsMissingPropellant, StringComparer.Ordinal);
            supplyHubs.UnionWith(before.HubsMissingProvisions);
            var supplyHubList = new List<string>(supplyHubs);
            supplyHubList.Sort(StringComparer.Ordinal);

            for (int i = 0; i < supplyHubList.Count; i++)
            {
                string portId = supplyHubList[i];
                if (!entriesObj.TryGetValue(portId, out var pe) || !pe.IsObject || pe.Str("kind", string.Empty) != "port" || !pe["def"].IsObject)
                    continue;
                var pDef = pe["def"];
                var pDefObj = pDef.AsObject();
                string venue = pDef.Str("venue", portId).Trim();
                if (string.IsNullOrEmpty(venue)) venue = portId;

                if (!pDef["orgs"].IsArray) pDefObj["orgs"] = JsonNode.NewArray();
                var orgs = pDef["orgs"].AsArray();
                if (orgs.Count == 0)
                {
                    var orgNode = JsonNode.NewObject();
                    orgNode["id"] = JsonNode.FromString("org." + portId + "_port");
                    orgNode["name"] = JsonNode.FromString(venue + " Port Authority");
                    orgNode["faction"] = JsonNode.FromString(portId);
                    orgNode["capital_major"] = JsonNode.FromLong(0L);
                    pDef["orgs"].Add(orgNode);
                    orgs = pDef["orgs"].AsArray();
                }
                string firstOrgId = orgs[0].Str("id", "org." + portId + "_port").Trim();
                if (string.IsNullOrEmpty(firstOrgId)) firstOrgId = "org." + portId + "_port";

                if (!pDef["vendors"].IsArray) pDefObj["vendors"] = JsonNode.NewArray();
                var vendors = pDef["vendors"].AsArray();
                if (vendors.Count == 0)
                {
                    var vNode = JsonNode.NewObject();
                    vNode["org"] = JsonNode.FromString(firstOrgId);
                    vNode["storefront"] = JsonNode.FromString(string.Empty);
                    vNode["signatory"] = JsonNode.FromString(string.Empty);
                    vNode["agent"] = JsonNode.FromString(string.Empty);
                    vNode["stock"] = JsonNode.NewArray();
                    vNode["asks"] = JsonNode.NewArray();
                    vNode["bids"] = JsonNode.NewArray();
                    pDef["vendors"].Add(vNode);
                    vendors = pDef["vendors"].AsArray();
                }
                var vendor = vendors[0];
                var vObj = vendor.AsObject();
                if (!vendor["asks"].IsArray) vObj["asks"] = JsonNode.NewArray();
                if (!vendor["stock"].IsArray) vObj["stock"] = JsonNode.NewArray();

                void EnsureSupply(string goodId, long askPrice)
                {
                    var askNode = JsonNode.NewObject();
                    askNode["good"] = JsonNode.FromString(goodId);
                    askNode["price_major"] = JsonNode.FromLong(askPrice);
                    askNode["boards"] = JsonNode.NewArray();
                    vendor["asks"].Add(askNode);
                    var stArr = vendor["stock"].AsArray();
                    bool hasStock = false;
                    for (int si = 0; si < stArr.Count; si++)
                        if (stArr[si].Str("good", string.Empty) == goodId) { hasStock = true; break; }
                    if (!hasStock)
                    {
                        var stNode = JsonNode.NewObject();
                        stNode["good"] = JsonNode.FromString(goodId);
                        stNode["qty"] = JsonNode.FromLong(DefaultEssentialStockQty);
                        stNode["grade"] = JsonNode.FromLong(0L);
                        stNode["issue"] = JsonNode.FromLong(0L);
                        vendor["stock"].Add(stNode);
                    }
                }

                if (missingPropSet.Contains(portId))
                {
                    EnsureSupply("propellant", DefaultPropellantAskCr);
                    result.EssentialSuppliesAdded++;
                }
                if (missingProvSet.Contains(portId))
                {
                    EnsureSupply("provisions", DefaultProvisionsAskCr);
                    result.EssentialSuppliesAdded++;
                }
            }

            // Step 4: Recapitalize thin non-mining hubs to 100,000 cr clearing floor
            for (int i = 0; i < before.ThinCapitalHubs.Count; i++)
            {
                string portId = before.ThinCapitalHubs[i];
                if (!entriesObj.TryGetValue(portId, out var pe) || !pe.IsObject || pe.Str("kind", string.Empty) != "port" || !pe["def"].IsObject)
                    continue;
                var pDef = pe["def"];
                var pDefObj = pDef.AsObject();
                string venue = pDef.Str("venue", portId).Trim();
                if (string.IsNullOrEmpty(venue)) venue = portId;
                if (!pDef["orgs"].IsArray) pDefObj["orgs"] = JsonNode.NewArray();
                var orgs = pDef["orgs"].AsArray();
                long totalCap = 0L;
                for (int oi = 0; oi < orgs.Count; oi++)
                {
                    long c = orgs[oi].Long("capital_major", 0L);
                    if (c > 0L) totalCap += c;
                }
                if (totalCap >= HubCapitalFloorCr) continue;
                long deficit = HubCapitalFloorCr - totalCap;
                if (orgs.Count == 0)
                {
                    var orgNode = JsonNode.NewObject();
                    orgNode["id"] = JsonNode.FromString("org." + portId + "_port");
                    orgNode["name"] = JsonNode.FromString(venue + " Port Authority");
                    orgNode["faction"] = JsonNode.FromString(portId);
                    orgNode["capital_major"] = JsonNode.FromLong(HubCapitalFloorCr);
                    pDef["orgs"].Add(orgNode);
                }
                else
                {
                    long cur = Math.Max(0L, orgs[0].Long("capital_major", 0L));
                    orgs[0].AsObject()["capital_major"] = JsonNode.FromLong(cur + deficit);
                }
                result.HubsRecapitalized++;
            }

            result.Healed =
                result.AsymmetricFixed > 0 ||
                result.ReturnRoutesAdded > 0 ||
                result.EssentialSuppliesAdded > 0 ||
                result.HubsRecapitalized > 0;
            var after = AnalyzeServiceReadiness(next);
            result.ScoreAfter = after.ReadinessScore;
            return next;
        }

        private static bool IsPortMiningSite(JsonNode def)
        {
            if (def == null || !def.IsObject) return false;
            var site = def["site"];
            return site.IsObject || (site.Kind == JsonKind.Bool && site.AsBool(false));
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
