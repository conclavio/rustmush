// Pure DOM-free C# parity model for Content Studio PR 8:
// Solar Corridor port/route summary, Cross-Port Trade Arbitrage Spread Matrix
// (with Dray / Dray-P full-hold profit & same-port loop warnings), and 4x4
// Mining Site Claim Block (A-P) Heatmap & tenure patcher.
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class CorridorArbitrageRow
    {
        public string GoodId = string.Empty;
        public string GoodLabel = string.Empty;
        public string BuyPortId = string.Empty;
        public string BuyVenue = string.Empty;
        public double AskPriceCr;
        public string SellPortId = string.Empty;
        public string SellVenue = string.Empty;
        public double BidPriceCr;
        public int BidIntake;
        public double UnitMarginCr;
        public double MarginPct;
        public int HoldCapacityUnits;
        public string HoldShipLabel = "Dray";
        public int FullHoldProfitCr;
        public double? RouteDays;
        public int? ProfitPerDayCr;
        public bool IsSamePortLoop;
    }

    public sealed class CorridorPortNodeInfo
    {
        public string PortId = string.Empty;
        public string Venue = string.Empty;
        public string Location = string.Empty;
        public bool IsMiningSite;
        public int VendorCount;
        public int OrgCount;
    }

    public sealed class CorridorRouteInfo
    {
        public string RouteId = string.Empty;
        public string From = string.Empty;
        public string To = string.Empty;
        public double DurationDays;
        public int MaxHazard;
        public int MaxInterdiction;
    }

    public sealed class CorridorMapSummary
    {
        public readonly List<CorridorPortNodeInfo> Ports = new List<CorridorPortNodeInfo>();
        public readonly List<CorridorRouteInfo> Routes = new List<CorridorRouteInfo>();
    }

    public sealed class ClaimBlockState
    {
        public string Id = string.Empty;
        public string Tenure = "open";
        public string Holder = string.Empty;
        public int WorkedPermille;
        public int WorkedPct => Math.Max(0, Math.Min(100, (int)Math.Round(WorkedPermille / 10.0, MidpointRounding.AwayFromZero)));
    }

    public static class TacSimCorridorArbitrageModel
    {
        private static readonly string[] BlockLetters =
        {
            "A", "B", "C", "D", "E", "F", "G", "H",
            "I", "J", "K", "L", "M", "N", "O", "P"
        };

        public static CorridorMapSummary BuildCorridorMapSummary(JsonNode doc)
        {
            var summary = new CorridorMapSummary();
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return summary;

            foreach (var kv in doc["entries"].AsObject())
            {
                var entry = kv.Value;
                if (!entry.IsObject || !entry["def"].IsObject) continue;
                string kind = entry.Str("kind", string.Empty);
                var def = entry["def"];
                if (kind == "port")
                {
                    summary.Ports.Add(new CorridorPortNodeInfo
                    {
                        PortId = kv.Key,
                        Venue = def.Str("venue", kv.Key),
                        Location = def.Str("location", kv.Key),
                        IsMiningSite = def["site"].IsObject,
                        VendorCount = def["vendors"].IsArray ? def["vendors"].Count : 0,
                        OrgCount = def["orgs"].IsArray ? def["orgs"].Count : 0,
                    });
                }
                else if (kind == "route")
                {
                    string from = def.Str("from", def.Str("origin", string.Empty));
                    string to = def.Str("to", def.Str("destination", string.Empty));
                    double durS = def.Double("duration_seconds", 0.0);
                    int maxHazard = 0;
                    int maxInterdiction = 0;
                    var legs = def["legs"].AsArray();
                    if (legs != null && legs.Count > 0)
                    {
                        double sumS = 0.0;
                        for (int i = 0; i < legs.Count; i++)
                        {
                            sumS += legs[i].Double("base_s", 0.0);
                            int h = legs[i].Int("hazard", 0);
                            if (h > maxHazard) maxHazard = h;
                            int intr = legs[i].Int("interdiction", 0);
                            if (intr > maxInterdiction) maxInterdiction = intr;
                        }
                        if (durS <= 0.0) durS = sumS;
                    }
                    summary.Routes.Add(new CorridorRouteInfo
                    {
                        RouteId = kv.Key,
                        From = from,
                        To = to,
                        DurationDays = Math.Round(durS / 86400.0, 1, MidpointRounding.AwayFromZero),
                        MaxHazard = maxHazard,
                        MaxInterdiction = maxInterdiction,
                    });
                }
            }

            summary.Ports.Sort((a, b) => string.CompareOrdinal(a.PortId, b.PortId));
            summary.Routes.Sort((a, b) => string.CompareOrdinal(a.RouteId, b.RouteId));
            return summary;
        }

        private struct Quote
        {
            public string PortId;
            public string Venue;
            public double PriceCr;
            public int Intake;
        }

        public static List<CorridorArbitrageRow> ComputeCorridorArbitrage(
            JsonNode doc,
            IReadOnlyList<StudioGoodEntry> goodsCatalog)
        {
            var rows = new List<CorridorArbitrageRow>();
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return rows;

            var goodsById = new Dictionary<string, StudioGoodEntry>(StringComparer.Ordinal);
            if (goodsCatalog != null)
            {
                for (int i = 0; i < goodsCatalog.Count; i++)
                    goodsById[goodsCatalog[i].Id] = goodsCatalog[i];
            }

            var locByPort = new Dictionary<string, string>(StringComparer.Ordinal);
            var routeDaysByPair = new Dictionary<string, double>(StringComparer.Ordinal);
            var asksByGood = new Dictionary<string, List<Quote>>(StringComparer.Ordinal);
            var bidsByGood = new Dictionary<string, List<Quote>>(StringComparer.Ordinal);

            var bodyByLoc = new Dictionary<string, string>(StringComparer.Ordinal);
            var bodyOrbits = new Dictionary<string, (double orbitAu, double phaseDeg, string parent)>(StringComparer.Ordinal);
            foreach (var kv in doc["entries"].AsObject())
            {
                var entry = kv.Value;
                if (!entry.IsObject || !entry["def"].IsObject) continue;
                string kind = entry.Str("kind", string.Empty);
                var def = entry["def"];
                if (kind == "place" || kind == "location")
                {
                    string b = def.Str("body", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(b)) bodyByLoc[kv.Key] = b;
                }
                else if (kind == "body")
                {
                    double uau = def.Double("orbit_uau", 0.0);
                    double au = uau > 0.0 ? uau / 1_000_000.0 : def.Double("orbit_au", 0.0);
                    double phaseDeg = def.ContainsKey("phase_mdeg") ? def.Double("phase_mdeg", 0.0) / 1000.0 : def.Double("phase_deg_at_epoch", 0.0);
                    string parent = def.Str("parent", string.Empty).Trim();
                    if (au > 0.0) bodyOrbits[kv.Key] = (au, phaseDeg, parent);
                }
            }
            bool TrySkyFlipDays(string b1, string b2, out double skyDays)
            {
                skyDays = 0.0;
                if (!bodyOrbits.TryGetValue(b1, out var o1) || !bodyOrbits.TryGetValue(b2, out var o2)) return false;
                double r1 = o1.phaseDeg * Math.PI / 180.0;
                double x1 = o1.orbitAu * Math.Cos(r1), y1 = o1.orbitAu * Math.Sin(r1);
                if (!string.IsNullOrEmpty(o1.parent) && bodyOrbits.TryGetValue(o1.parent, out var p1))
                {
                    double pr = p1.phaseDeg * Math.PI / 180.0;
                    x1 += p1.orbitAu * Math.Cos(pr); y1 += p1.orbitAu * Math.Sin(pr);
                }
                double r2 = o2.phaseDeg * Math.PI / 180.0;
                double x2 = o2.orbitAu * Math.Cos(r2), y2 = o2.orbitAu * Math.Sin(r2);
                if (!string.IsNullOrEmpty(o2.parent) && bodyOrbits.TryGetValue(o2.parent, out var p2))
                {
                    double pr = p2.phaseDeg * Math.PI / 180.0;
                    x2 += p2.orbitAu * Math.Cos(pr); y2 += p2.orbitAu * Math.Sin(pr);
                }
                double dx = x2 - x1, dy = y2 - y1;
                double distM = Math.Max(1e6, Math.Sqrt(dx * dx + dy * dy) * 149_597_870_700.0);
                skyDays = (2.0 * Math.Sqrt(distM / 9.80665)) / 86400.0;
                return true;
            }

            foreach (var kv in doc["entries"].AsObject())
            {
                var entry = kv.Value;
                if (!entry.IsObject || !entry["def"].IsObject) continue;
                string kind = entry.Str("kind", string.Empty);
                var def = entry["def"];

                if (kind == "route")
                {
                    string from = def.Str("from", def.Str("origin", string.Empty));
                    string to = def.Str("to", def.Str("destination", string.Empty));
                    double totalDays = 0.0;
                    var legs = def["legs"].AsArray();
                    if (legs != null && legs.Count > 0)
                    {
                        string curLoc = from;
                        for (int i = 0; i < legs.Count; i++)
                        {
                            string nextLoc = legs[i].Str("to", string.Empty);
                            bodyByLoc.TryGetValue(curLoc, out string b1);
                            bodyByLoc.TryGetValue(nextLoc, out string b2);
                            if (!string.IsNullOrEmpty(b1) && !string.IsNullOrEmpty(b2) && b1 != b2 && TrySkyFlipDays(b1, b2, out double sd))
                                totalDays += sd;
                            else
                                totalDays += legs[i].Double("base_s", 0.0) / 86400.0;
                            if (!string.IsNullOrEmpty(nextLoc)) curLoc = nextLoc;
                        }
                    }
                    else
                    {
                        double durS = def.Double("duration_seconds", 0.0);
                        bodyByLoc.TryGetValue(from, out string b1);
                        bodyByLoc.TryGetValue(to, out string b2);
                        if (!string.IsNullOrEmpty(b1) && !string.IsNullOrEmpty(b2) && b1 != b2 && TrySkyFlipDays(b1, b2, out double sd))
                            totalDays = sd;
                        else
                            totalDays = durS / 86400.0;
                    }
                    if (!string.IsNullOrEmpty(from) && !string.IsNullOrEmpty(to) && totalDays > 0.0)
                    {
                        string key = from + "->" + to;
                        if (!routeDaysByPair.TryGetValue(key, out double existing) || totalDays < existing)
                            routeDaysByPair[key] = totalDays;
                    }
                }
                else if (kind == "port")
                {
                    string portId = kv.Key;
                    string venue = def.Str("venue", portId);
                    locByPort[portId] = def.Str("location", portId);
                    var vendors = def["vendors"].AsArray();
                    if (vendors == null) continue;
                    for (int v = 0; v < vendors.Count; v++)
                    {
                        var vend = vendors[v];
                        if (!vend.IsObject) continue;
                        var asks = vend["asks"].AsArray();
                        if (asks != null)
                        {
                            for (int a = 0; a < asks.Count; a++)
                            {
                                string g = asks[a].Str("good", string.Empty);
                                double p = asks[a].Double("price_major", 0.0);
                                if (string.IsNullOrEmpty(g) || p <= 0.0) continue;
                                if (!asksByGood.TryGetValue(g, out var list)) { list = new List<Quote>(); asksByGood[g] = list; }
                                list.Add(new Quote { PortId = portId, Venue = venue, PriceCr = p, Intake = 0 });
                            }
                        }
                        var bids = vend["bids"].AsArray();
                        if (bids != null)
                        {
                            for (int b = 0; b < bids.Count; b++)
                            {
                                string g = bids[b].Str("good", string.Empty);
                                double p = bids[b].Double("price_major", 0.0);
                                if (string.IsNullOrEmpty(g) || p <= 0.0) continue;
                                if (!bidsByGood.TryGetValue(g, out var list)) { list = new List<Quote>(); bidsByGood[g] = list; }
                                list.Add(new Quote { PortId = portId, Venue = venue, PriceCr = p, Intake = bids[b].Int("intake", 0) });
                            }
                        }
                    }
                }
            }

            // Days between two ports, or null when no route joins them either way.
            double? DaysBetween(string buyPortId, string sellPortId)
            {
                locByPort.TryGetValue(buyPortId, out string buyLoc);
                locByPort.TryGetValue(sellPortId, out string sellLoc);
                if (string.IsNullOrEmpty(buyLoc) || string.IsNullOrEmpty(sellLoc)) return null;
                if (routeDaysByPair.TryGetValue(buyLoc + "->" + sellLoc, out double there)) return there;
                if (routeDaysByPair.TryGetValue(sellLoc + "->" + buyLoc, out double back)) return back;
                return null;
            }

            foreach (var kv in asksByGood)
            {
                string goodId = kv.Key;
                if (!bidsByGood.TryGetValue(goodId, out var bids) || bids.Count == 0) continue;
                var asks = kv.Value;
                // The widest spread between two ports a route joins. When no route joins any two of them,
                // the widest spread of all is shown with no route days, and the audit does not count it.
                asks.Sort((a, b) =>
                {
                    int c = a.PriceCr.CompareTo(b.PriceCr);
                    return c != 0 ? c : string.CompareOrdinal(a.PortId, b.PortId);
                });
                bids.Sort((a, b) =>
                {
                    int c = b.PriceCr.CompareTo(a.PriceCr);
                    if (c == 0) c = b.Intake.CompareTo(a.Intake);
                    return c != 0 ? c : string.CompareOrdinal(a.PortId, b.PortId);
                });
                Quote bestBuy = asks[0];
                Quote bestSell = bids[0];
                double widest = double.NegativeInfinity;
                for (int i = 0; i < asks.Count; i++)
                {
                    for (int j = 0; j < bids.Count; j++)
                    {
                        if (bids[j].PortId != asks[i].PortId && !DaysBetween(asks[i].PortId, bids[j].PortId).HasValue) continue;
                        if (bids[j].PriceCr - asks[i].PriceCr > widest)
                        {
                            widest = bids[j].PriceCr - asks[i].PriceCr;
                            bestBuy = asks[i];
                            bestSell = bids[j];
                        }
                        break;
                    }
                }

                double unitMargin = Math.Round(bestSell.PriceCr - bestBuy.PriceCr, 2, MidpointRounding.AwayFromZero);
                double marginPct = bestBuy.PriceCr > 0.0 ? Math.Round((unitMargin / bestBuy.PriceCr) * 100.0, 1, MidpointRounding.AwayFromZero) : 0.0;

                double massKg = 1000.0;
                double volL = 1000.0;
                string stow = "stow.bulk";
                string label = goodId;
                if (goodsById.TryGetValue(goodId, out StudioGoodEntry gm))
                {
                    if (!string.IsNullOrEmpty(gm.Label)) label = gm.Label;
                    if (!string.IsNullOrEmpty(gm.Stowage)) stow = gm.Stowage;
                    if (gm.Measures.TryGetValue("si.mass_kg", out double mk) && mk > 0.0) massKg = mk;
                    if (gm.Measures.TryGetValue("si.volume_l", out double vl) && vl > 0.0) volL = vl;
                }

                var hold = TacSimContentStudioModel.ComputeHoldStowage(massKg, volL, stow);
                bool useDrayP = hold.DrayMaxUnits == 0 && hold.DrayPMaxUnits > 0;
                int cap = useDrayP ? hold.DrayPMaxUnits : Math.Max(1, hold.DrayMaxUnits);
                // B-133: cap saleable load by destination bid intake when intake is declared.
                int tradeableUnits = bestSell.Intake > 0 ? Math.Min(cap, bestSell.Intake) : cap;
                int fullProfit = (int)Math.Round(unitMargin * tradeableUnits, MidpointRounding.AwayFromZero);

                double? routeDays = DaysBetween(bestBuy.PortId, bestSell.PortId);
                if (routeDays.HasValue) routeDays = Math.Round(routeDays.Value, 1, MidpointRounding.AwayFromZero);

                rows.Add(new CorridorArbitrageRow
                {
                    GoodId = goodId,
                    GoodLabel = label,
                    BuyPortId = bestBuy.PortId,
                    BuyVenue = bestBuy.Venue,
                    AskPriceCr = bestBuy.PriceCr,
                    SellPortId = bestSell.PortId,
                    SellVenue = bestSell.Venue,
                    BidPriceCr = bestSell.PriceCr,
                    BidIntake = bestSell.Intake,
                    UnitMarginCr = unitMargin,
                    MarginPct = marginPct,
                    HoldCapacityUnits = cap,
                    HoldShipLabel = useDrayP ? "Dray-P" : "Dray",
                    FullHoldProfitCr = fullProfit,
                    RouteDays = routeDays,
                    ProfitPerDayCr = routeDays.HasValue && routeDays.Value > 0.0 ? (int?)Math.Round(fullProfit / routeDays.Value, MidpointRounding.AwayFromZero) : null,
                    IsSamePortLoop = string.Equals(bestBuy.PortId, bestSell.PortId, StringComparison.Ordinal) && unitMargin > 0.0,
                });
            }

            rows.Sort((a, b) =>
            {
                int cmp = b.FullHoldProfitCr.CompareTo(a.FullHoldProfitCr);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.GoodId, b.GoodId);
            });
            return rows;
        }

        public static List<ClaimBlockState> ExtractClaimBlocks(JsonNode portDef)
        {
            var list = new List<ClaimBlockState>(16);
            if (portDef == null || !portDef.IsObject || !portDef["site"].IsObject) return list;
            var site = portDef["site"];
            string defTenure = site["tenure"].IsObject ? site["tenure"].Str("default", "open") : "open";
            var blocksObj = site["blocks"];

            for (int i = 0; i < BlockLetters.Length; i++)
            {
                string id = BlockLetters[i];
                var b = blocksObj.IsObject ? blocksObj[id] : null;
                list.Add(new ClaimBlockState
                {
                    Id = id,
                    Tenure = b != null && b.IsObject ? b.Str("tenure", defTenure) : defTenure,
                    Holder = b != null && b.IsObject ? b.Str("holder", string.Empty) : string.Empty,
                    WorkedPermille = b != null && b.IsObject ? b.Int("worked_permille", 0) : 0,
                });
            }
            return list;
        }

        /// <summary>The orgs of the lane, one of which a held block names.</summary>
        public static List<string> ClaimHolders(JsonNode doc)
        {
            var orgs = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var entry in doc["entries"].AsObject() ?? new Dictionary<string, JsonNode>())
                foreach (var org in entry.Value["def"]["orgs"].AsArray() ?? new List<JsonNode>())
                    if (!string.IsNullOrEmpty(org.Str("id"))) orgs.Add(org.Str("id"));
            return new List<string>(orgs);
        }

        /// <summary>
        /// Set who may work a block, by the loader's rules (SiteDef::check, YardDef::check): a held block
        /// names its holder and no other block does, a filed paper stands only over an open block, and the
        /// yard's org holds the blocks that the yard works.
        /// </summary>
        public static JsonNode SetClaimBlockTenure(
            JsonNode doc, string portId, string blockId, string tenure, string holder, out string refusal)
        {
            refusal = null;
            bool held = tenure == "held";
            var siteNow = doc["entries"][portId]["def"]["site"];
            var blockNow = siteNow["blocks"][blockId];
            string yardOrg = siteNow["yard"].Str("org", string.Empty);
            bool yardWorks = (siteNow["yard"]["blocks"].AsArray() ?? new List<JsonNode>()).Exists(b => b.AsString() == blockId);
            if (held == string.IsNullOrEmpty(holder))
                refusal = $"Block {blockId}: a held block names its holder, and only a held block does.";
            else if (tenure != "open" && blockNow["paper"].IsObject)
                refusal = $"Block {blockId} stays open: the paper {blockNow["paper"].Str("contract", string.Empty)} is filed over it. Take the paper off first.";
            else if (yardWorks && (!held || holder != yardOrg))
                refusal = $"Block {blockId} stays held by {yardOrg}: its yard works it.";
            if (refusal != null) return doc;

            var clone = doc.Clone();
            var site = clone["entries"][portId]["def"]["site"];
            if (!site["blocks"].IsObject) site["blocks"] = JsonNode.NewObject();
            if (!site["blocks"][blockId].IsObject) site["blocks"][blockId] = JsonNode.NewObject();
            var block = site["blocks"][blockId];
            block["tenure"] = JsonNode.FromString(tenure);
            if (held) block["holder"] = JsonNode.FromString(holder);
            else block.RemoveKey("holder");
            return clone;
        }

        public sealed class StudioCorridorArbitrageStabilityOptions
        {
            public int MaxMarginPct = 250;
            public int MaxDepletionPermille = 800;
        }

        public sealed class StudioCorridorArbitrageStabilityFinding
        {
            public string Code = string.Empty;
            public string Severity = "warn";
            public string PortId = string.Empty;
            public string GoodId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioCorridorArbitrageStabilityReport
        {
            public int PortCount;
            public int CommercialPortCount;
            public int MiningSiteCount;
            public int PricedCommodityCount;
            public int ProfitableCommodityCount;
            public int IntraPortLoopCount;
            public int RunawaySpreadCount;
            public int InvertedSpreadCount;
            public int ZeroIntakeBidCount;
            public int NonPositivePriceCount;
            public int LockedMiningSiteCount;
            public int DepletedMiningSiteCount;
            public double MaxMarginPctObserved;
            public int TotalPositiveHoldProfitCr;
            public string TopGoodId;
            public double TopProfitSharePct;
            public int ErrorCount;
            public int WarnCount;
            public int Score = 100;
            public string Grade = "A";
            public bool Ready = true;
            public readonly List<StudioCorridorArbitrageStabilityFinding> Findings = new List<StudioCorridorArbitrageStabilityFinding>();
            public string Summary = string.Empty;
        }

        private static (int maxMarginPct, int maxDepletionPermille) ResolveStabilityOptions(
            StudioCorridorArbitrageStabilityOptions options)
        {
            int maxMargin = options != null ? Math.Max(10, Math.Min(1000, options.MaxMarginPct)) : 250;
            int maxDepl = options != null ? Math.Max(100, Math.Min(1000, options.MaxDepletionPermille)) : 800;
            return (maxMargin, maxDepl);
        }

        private static string GradeFromScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        public static StudioCorridorArbitrageStabilityReport AuditArbitrageStability(
            JsonNode doc,
            IReadOnlyList<StudioGoodEntry> goodsCatalog = null,
            StudioCorridorArbitrageStabilityOptions options = null)
        {
            var opts = ResolveStabilityOptions(options);
            var report = new StudioCorridorArbitrageStabilityReport();
            var portIds = new List<string>();
            if (doc != null && doc.IsObject && doc["entries"].IsObject)
            {
                foreach (var kv in doc["entries"].AsObject())
                {
                    if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "port")
                        portIds.Add(kv.Key);
                }
            }
            portIds.Sort(StringComparer.Ordinal);

            for (int pi = 0; pi < portIds.Count; pi++)
            {
                string portId = portIds[pi];
                var entry = doc["entries"][portId];
                var def = entry["def"];
                if (!def.IsObject) continue;
                report.PortCount++;

                bool isSite = def["site"].IsObject;
                if (isSite)
                {
                    report.MiningSiteCount++;
                    var site = def["site"];
                    string defTenure = site["tenure"].IsObject ? site["tenure"].Str("default", "open") : "open";
                    if (string.IsNullOrEmpty(defTenure)) defTenure = "open";
                    var blocksObj = site["blocks"];
                    int openOrCommons = 0;
                    int sumWorked = 0;
                    for (int bi = 0; bi < BlockLetters.Length; bi++)
                    {
                        var blk = blocksObj.IsObject ? blocksObj[BlockLetters[bi]] : null;
                        string tenure = blk != null && blk.IsObject ? blk.Str("tenure", defTenure) : defTenure;
                        if (string.IsNullOrEmpty(tenure)) tenure = defTenure;
                        if (!string.Equals(tenure, "held", StringComparison.Ordinal)) openOrCommons++;
                        int w = blk != null && blk.IsObject ? (int)Math.Round(blk.Double("worked_permille", 0.0), MidpointRounding.AwayFromZero) : 0;
                        w = Math.Max(0, Math.Min(1000, w));
                        sumWorked += w;
                    }
                    int avgWorked = (int)Math.Round(sumWorked / (double)BlockLetters.Length, MidpointRounding.AwayFromZero);
                    if (openOrCommons == 0)
                    {
                        report.LockedMiningSiteCount++;
                        report.Findings.Add(new StudioCorridorArbitrageStabilityFinding
                        {
                            Code = "LOCKED_MINING_SITE",
                            Severity = "error",
                            PortId = portId,
                            GoodId = string.Empty,
                            Message = $"Mining site '{portId}' has all 16 claim blocks held and zero open or commons blocks.",
                        });
                    }
                    if (avgWorked >= opts.maxDepletionPermille)
                    {
                        report.DepletedMiningSiteCount++;
                        report.Findings.Add(new StudioCorridorArbitrageStabilityFinding
                        {
                            Code = "DEPLETED_MINING_SITE",
                            Severity = "warn",
                            PortId = portId,
                            GoodId = string.Empty,
                            Message = $"Mining site '{portId}' average depletion is {avgWorked} permille (ceiling {opts.maxDepletionPermille}).",
                        });
                    }
                }

                var vendors = def["vendors"].AsArray();
                if (!isSite && vendors != null && vendors.Count > 0) report.CommercialPortCount++;

                var localMinAsk = new Dictionary<string, double>(StringComparer.Ordinal);
                var localMaxBid = new Dictionary<string, double>(StringComparer.Ordinal);

                if (vendors != null)
                {
                    for (int vi = 0; vi < vendors.Count; vi++)
                    {
                        var vend = vendors[vi];
                        if (!vend.IsObject) continue;
                        var asks = vend["asks"].AsArray();
                        if (asks != null)
                        {
                            for (int ai = 0; ai < asks.Count; ai++)
                            {
                                string good = asks[ai].Str("good", string.Empty).Trim();
                                if (string.IsNullOrEmpty(good)) continue;
                                double price = asks[ai].Double("price_major", 0.0);
                                if (double.IsNaN(price) || double.IsInfinity(price) || price <= 0.0)
                                {
                                    report.NonPositivePriceCount++;
                                    report.Findings.Add(new StudioCorridorArbitrageStabilityFinding
                                    {
                                        Code = "NON_POSITIVE_PRICE",
                                        Severity = "error",
                                        PortId = portId,
                                        GoodId = good,
                                        Message = $"Vendor ask for '{good}' at '{portId}' has non-positive price ({(double.IsNaN(price) || double.IsInfinity(price) ? 0 : price)} cr).",
                                    });
                                }
                                else if (!localMinAsk.TryGetValue(good, out double prev) || price < prev)
                                {
                                    localMinAsk[good] = price;
                                }
                            }
                        }

                        var bids = vend["bids"].AsArray();
                        if (bids != null)
                        {
                            for (int bi = 0; bi < bids.Count; bi++)
                            {
                                string good = bids[bi].Str("good", string.Empty).Trim();
                                if (string.IsNullOrEmpty(good)) continue;
                                double price = bids[bi].Double("price_major", 0.0);
                                double intake = bids[bi].Double("intake", 0.0);
                                if (double.IsNaN(price) || double.IsInfinity(price) || price <= 0.0)
                                {
                                    report.NonPositivePriceCount++;
                                    report.Findings.Add(new StudioCorridorArbitrageStabilityFinding
                                    {
                                        Code = "NON_POSITIVE_PRICE",
                                        Severity = "error",
                                        PortId = portId,
                                        GoodId = good,
                                        Message = $"Vendor bid for '{good}' at '{portId}' has non-positive price ({(double.IsNaN(price) || double.IsInfinity(price) ? 0 : price)} cr).",
                                    });
                                }
                                else if (!localMaxBid.TryGetValue(good, out double prev) || price > prev)
                                {
                                    localMaxBid[good] = price;
                                }

                                if (double.IsNaN(intake) || double.IsInfinity(intake) || intake <= 0.0)
                                {
                                    report.ZeroIntakeBidCount++;
                                    report.Findings.Add(new StudioCorridorArbitrageStabilityFinding
                                    {
                                        Code = "ZERO_INTAKE_BID",
                                        Severity = "warn",
                                        PortId = portId,
                                        GoodId = good,
                                        Message = $"Vendor bid for '{good}' at '{portId}' has non-positive intake ({(double.IsNaN(intake) || double.IsInfinity(intake) ? 0 : intake)}).",
                                    });
                                }
                            }
                        }
                    }
                }

                var localGoods = new List<string>(localMinAsk.Keys);
                localGoods.Sort(StringComparer.Ordinal);
                for (int gi = 0; gi < localGoods.Count; gi++)
                {
                    string good = localGoods[gi];
                    double minAsk = localMinAsk[good];
                    if (localMaxBid.TryGetValue(good, out double maxBid) && maxBid > minAsk)
                    {
                        report.IntraPortLoopCount++;
                        report.Findings.Add(new StudioCorridorArbitrageStabilityFinding
                        {
                            Code = "INTRA_PORT_ARBITRAGE_LOOP",
                            Severity = "error",
                            PortId = portId,
                            GoodId = good,
                            Message = $"Same-port arbitrage loop at '{portId}' for '{good}': local ask {minAsk} cr < local bid {maxBid} cr.",
                        });
                    }
                }
            }

            var rows = ComputeCorridorArbitrage(doc, goodsCatalog);
            report.PricedCommodityCount = rows.Count;
            int topProfit = -1;

            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                // No route joins these two ports, so nobody can fly the spread.
                if (!row.RouteDays.HasValue && row.BuyPortId != row.SellPortId) continue;
                if (row.MarginPct > report.MaxMarginPctObserved) report.MaxMarginPctObserved = row.MarginPct;
                if (row.UnitMarginCr > 0.0 && !row.IsSamePortLoop)
                {
                    report.ProfitableCommodityCount++;
                    int posProfit = Math.Max(0, row.FullHoldProfitCr);
                    report.TotalPositiveHoldProfitCr += posProfit;
                    if (posProfit > topProfit ||
                        (posProfit == topProfit && report.TopGoodId != null && string.CompareOrdinal(row.GoodId, report.TopGoodId) < 0))
                    {
                        topProfit = posProfit;
                        report.TopGoodId = row.GoodId;
                    }
                }
                if (row.MarginPct > opts.maxMarginPct)
                {
                    report.RunawaySpreadCount++;
                    report.Findings.Add(new StudioCorridorArbitrageStabilityFinding
                    {
                        Code = "RUNAWAY_MARGIN_SPREAD",
                        Severity = "warn",
                        PortId = row.SellPortId,
                        GoodId = row.GoodId,
                        Message = $"Runaway margin on '{row.GoodId}' ({row.BuyPortId} {row.AskPriceCr} cr -> {row.SellPortId} {row.BidPriceCr} cr, {row.MarginPct}% > {opts.maxMarginPct}% cap).",
                    });
                }
                if (row.UnitMarginCr <= 0.0)
                {
                    report.InvertedSpreadCount++;
                    report.Findings.Add(new StudioCorridorArbitrageStabilityFinding
                    {
                        Code = "INVERTED_CORRIDOR_SPREAD",
                        Severity = "warn",
                        PortId = row.SellPortId,
                        GoodId = row.GoodId,
                        Message = $"Non-profitable corridor spread on '{row.GoodId}' ({row.BuyPortId} {row.AskPriceCr} cr -> {row.SellPortId} {row.BidPriceCr} cr, {row.MarginPct}%).",
                    });
                }
            }

            if (report.CommercialPortCount >= 2 && report.ProfitableCommodityCount == 0)
            {
                report.Findings.Add(new StudioCorridorArbitrageStabilityFinding
                {
                    Code = "NO_PROFITABLE_TRADE_LANES",
                    Severity = "error",
                    PortId = string.Empty,
                    GoodId = string.Empty,
                    Message = $"Corridor has {report.CommercialPortCount} commercial ports but zero profitable cross-port commodities.",
                });
            }

            report.Findings.Sort((a, b) =>
            {
                int sa = a.Severity == "error" ? 0 : 1;
                int sb = b.Severity == "error" ? 0 : 1;
                if (sa != sb) return sa.CompareTo(sb);
                int cc = string.CompareOrdinal(a.Code, b.Code);
                if (cc != 0) return cc;
                int pc = string.CompareOrdinal(a.PortId, b.PortId);
                if (pc != 0) return pc;
                return string.CompareOrdinal(a.GoodId, b.GoodId);
            });

            int penalty = 0;
            for (int i = 0; i < report.Findings.Count; i++)
            {
                var f = report.Findings[i];
                if (f.Severity == "error") report.ErrorCount++;
                else report.WarnCount++;
                if (f.Code == "INTRA_PORT_ARBITRAGE_LOOP") penalty += 22;
                else if (f.Code == "NON_POSITIVE_PRICE") penalty += 18;
                else if (f.Code == "NO_PROFITABLE_TRADE_LANES") penalty += 30;
                else if (f.Code == "LOCKED_MINING_SITE") penalty += 15;
                else if (f.Code == "RUNAWAY_MARGIN_SPREAD") penalty += 8;
                else if (f.Code == "ZERO_INTAKE_BID") penalty += 6;
                else if (f.Code == "DEPLETED_MINING_SITE") penalty += 7;
                else if (f.Code == "INVERTED_CORRIDOR_SPREAD") penalty += 3;
            }

            report.Score = Math.Max(0, 100 - Math.Min(100, penalty));
            report.Grade = GradeFromScore(report.Score);
            report.Ready = report.ErrorCount == 0;
            report.TopProfitSharePct = report.TotalPositiveHoldProfitCr > 0 && topProfit > 0
                ? Math.Round((topProfit / (double)report.TotalPositiveHoldProfitCr) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 0.0;
            report.Summary = $"Advice score {report.Score}%: {report.ProfitableCommodityCount}/{report.PricedCommodityCount} profitable goods, {report.IntraPortLoopCount} same-port loops, {report.RunawaySpreadCount} runaway spreads ({report.ErrorCount} errors, {report.WarnCount} warnings)";
            return report;
        }

    }
}
