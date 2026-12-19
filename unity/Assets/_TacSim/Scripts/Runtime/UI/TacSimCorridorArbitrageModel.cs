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

            foreach (var kv in asksByGood)
            {
                string goodId = kv.Key;
                if (!bidsByGood.TryGetValue(goodId, out var bids) || bids.Count == 0) continue;
                var asks = kv.Value;
                Quote bestBuy = asks[0];
                for (int i = 1; i < asks.Count; i++)
                    if (asks[i].PriceCr < bestBuy.PriceCr ||
                        (asks[i].PriceCr == bestBuy.PriceCr && string.CompareOrdinal(asks[i].PortId, bestBuy.PortId) < 0))
                        bestBuy = asks[i];
                Quote bestSell = bids[0];
                for (int i = 1; i < bids.Count; i++)
                    if (bids[i].PriceCr > bestSell.PriceCr ||
                        (bids[i].PriceCr == bestSell.PriceCr &&
                         (bids[i].Intake > bestSell.Intake ||
                          (bids[i].Intake == bestSell.Intake && string.CompareOrdinal(bids[i].PortId, bestSell.PortId) < 0))))
                        bestSell = bids[i];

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

                locByPort.TryGetValue(bestBuy.PortId, out string buyLoc);
                locByPort.TryGetValue(bestSell.PortId, out string sellLoc);
                double? routeDays = null;
                if (!string.IsNullOrEmpty(buyLoc) && !string.IsNullOrEmpty(sellLoc))
                {
                    if (routeDaysByPair.TryGetValue(buyLoc + "->" + sellLoc, out double d1))
                        routeDays = Math.Round(d1, 1, MidpointRounding.AwayFromZero);
                    else if (routeDaysByPair.TryGetValue(sellLoc + "->" + buyLoc, out double d2))
                        routeDays = Math.Round(d2, 1, MidpointRounding.AwayFromZero);
                }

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

        public static JsonNode CycleClaimBlockTenure(JsonNode doc, string portId, string blockId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(portId) || string.IsNullOrEmpty(blockId)) return doc;
            var clone = doc.Clone();
            var entry = clone["entries"][portId];
            if (!entry.IsObject || !entry["def"].IsObject || !entry["def"]["site"].IsObject) return clone;
            var site = entry["def"]["site"];
            string defTenure = site["tenure"].IsObject ? site["tenure"].Str("default", "open") : "open";
            if (!site["blocks"].IsObject) site["blocks"] = JsonNode.NewObject();
            if (!site["blocks"][blockId].IsObject) site["blocks"][blockId] = JsonNode.NewObject();
            var blk = site["blocks"][blockId];
            string cur = blk.Str("tenure", defTenure);
            string next = cur == "open" ? "commons" : (cur == "commons" ? "held" : "open");
            blk["tenure"] = JsonNode.FromString(next);
            return clone;
        }
    }
}
