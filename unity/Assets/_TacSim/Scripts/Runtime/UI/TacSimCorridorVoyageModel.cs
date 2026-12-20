// Pure C# parity Corridor Voyage Profit, Dijkstra Route Pathing, Propellant
// Operating Cost, Hazard Risk & Economy Outlier Simulator
// (parity with web corridor-voyage-sim.ts, Content Studio PR 36).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioVoyageLegSummary
    {
        public string GoodId = string.Empty;
        public string GoodLabel = string.Empty;
        public string Stowage = string.Empty;
        public string BuyPortId = string.Empty;
        public string BuyVenue = string.Empty;
        public string SellPortId = string.Empty;
        public string SellVenue = string.Empty;
        public double AskCr;
        public double BidCr;
        public int BuyStockQty;
        public int SellBidIntake;
        public int UnitsLoaded;
        public int HopCount;
        public double EffectiveDays;
        public double CumulativeHazard;
        public double CumulativeInterdiction;
        public int GrossProfitCr;
        public int OperatingCostCr;
        public int NetProfitCr;
        public int NetProfitPerDayCr;
        public int RiskAdjustedPerDayCr;
        public int CapitalRequiredCr;
        public double RoiPct;
        public int? BreakEvenFillPct;
        public bool IsSamePortLoop;
        public bool IsDominantOutlier;
        public bool StowageIncompatible;
        public bool UsedReverseFallback;
        public bool UnreachableRoute;
        public bool ThinMarket;
    }

    public sealed class StudioCorridorVoyageReport
    {
        public string HullId = "dray";
        public string HullLabel = "Dray Freighter (100t)";
        public int HoldFillPct = 100;
        public double FuelCostMultiplier = 1.0;
        public int ProfitableLegCount;
        public int MedianNetPerDayCr;
        public StudioVoyageLegSummary BestLeg;
        public int OutlierCount;
        public int IncompatibleLegCount;
        public int UnreachableLegCount;
        public readonly List<StudioVoyageLegSummary> Legs = new List<StudioVoyageLegSummary>();
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioCorridorTradeLoop
    {
        public string Kind = "round_trip"; // "round_trip" | "triangular"
        public readonly List<string> PortIds = new List<string>();
        public readonly List<string> PortVenues = new List<string>();
        public readonly List<StudioVoyageLegSummary> Legs = new List<StudioVoyageLegSummary>();
        public double TotalDays;
        public int TotalNetProfitCr;
        public int LoopNetPerDayCr;
        public int PeakCapitalRequiredCr;
        public double TotalHazard;
        public int RiskAdjustedPerDayCr;
        public int LoadedLegsCount;
    }

    public sealed class StudioDeadheadLegCandidate
    {
        public StudioVoyageLegSummary Leg;
        public int DeadheadRoundTripNetCr;
        public int DeadheadNetPerDayCr;
    }

    public sealed class StudioCorridorTradeLoopReport
    {
        public int RoundTripCount;
        public int TriangularLoopCount;
        public readonly List<StudioCorridorTradeLoop> Loops = new List<StudioCorridorTradeLoop>();
        public StudioCorridorTradeLoop BestLoop;
        public readonly List<StudioDeadheadLegCandidate> DeadheadRoutes = new List<StudioDeadheadLegCandidate>();
        public int TwoWayBalanceScore;
        public readonly List<string> Warnings = new List<string>();
    }

    public static class TacSimCorridorVoyageModel
    {
        private struct HullSpec
        {
            public string Id;
            public string Label;
            public double HoldMassKg;
            public double HoldVolL;
            public double DailyCostCr;
            public double TimeFactor;
            public string[] AcceptsStowage;
        }

        private static HullSpec GetHull(string hullId)
        {
            if (string.Equals(hullId, "dray_p", StringComparison.Ordinal))
                return new HullSpec { Id = "dray_p", Label = "Dray-P Fast Trader (86t)", HoldMassKg = 86000, HoldVolL = 103200, DailyCostCr = 1250, TimeFactor = 0.65, AcceptsStowage = new[] { "stow.bulk", "stow.ore" } };
            if (string.Equals(hullId, "corvette", StringComparison.Ordinal))
                return new HullSpec { Id = "corvette", Label = "Corvette Armed Runner (100t)", HoldMassKg = 100000, HoldVolL = 120000, DailyCostCr = 2400, TimeFactor = 0.45, AcceptsStowage = new[] { "stow.bulk" } };
            return new HullSpec { Id = "dray", Label = "Dray Freighter (100t)", HoldMassKg = 100000, HoldVolL = 120000, DailyCostCr = 800, TimeFactor = 1.0, AcceptsStowage = new[] { "stow.bulk" } };
        }

        private static bool HullAccepts(HullSpec hull, string stowage)
        {
            if (string.IsNullOrEmpty(stowage) || hull.AcceptsStowage == null) return true;
            for (int i = 0; i < hull.AcceptsStowage.Length; i++)
                if (string.Equals(hull.AcceptsStowage[i], stowage, StringComparison.Ordinal)) return true;
            return false;
        }

        private sealed class PortData
        {
            public string PortId = string.Empty;
            public string Venue = string.Empty;
            public string Location = string.Empty;
            public readonly Dictionary<string, double> Asks = new Dictionary<string, double>(StringComparer.Ordinal);
            public readonly Dictionary<string, (double price, int intake)> Bids = new Dictionary<string, (double, int)>(StringComparer.Ordinal);
            public readonly Dictionary<string, double> Stock = new Dictionary<string, double>(StringComparer.Ordinal);
        }

        private static bool TryShortestPath(
            Dictionary<string, List<(string to, double days, double hazard, double interdiction)>> adj,
            string startLoc,
            string endLoc,
            out double days,
            out double hazard,
            out double interdiction,
            out int hops)
        {
            days = 0; hazard = 0; interdiction = 0; hops = 0;
            if (string.IsNullOrEmpty(startLoc) || string.IsNullOrEmpty(endLoc)) return false;
            if (string.Equals(startLoc, endLoc, StringComparison.Ordinal)) return true;

            var best = new Dictionary<string, (double d, double h, double intr, int hops)>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            best[startLoc] = (0, 0, 0, 0);

            while (true)
            {
                string cur = null;
                double curD = double.PositiveInfinity;
                foreach (var kv in best)
                {
                    if (!visited.Contains(kv.Key) && kv.Value.d < curD)
                    {
                        cur = kv.Key;
                        curD = kv.Value.d;
                    }
                }
                if (cur == null) break;
                if (string.Equals(cur, endLoc, StringComparison.Ordinal))
                {
                    var ans = best[cur];
                    days = ans.d; hazard = ans.h; interdiction = ans.intr; hops = ans.hops;
                    return true;
                }
                visited.Add(cur);
                var st = best[cur];
                if (!adj.TryGetValue(cur, out var edges)) continue;
                for (int i = 0; i < edges.Count; i++)
                {
                    double nd = st.d + edges[i].days;
                    if (!best.TryGetValue(edges[i].to, out var prev) || nd < prev.d)
                        best[edges[i].to] = (nd, st.h + edges[i].hazard, st.intr + edges[i].interdiction, st.hops + 1);
                }
            }
            return false;
        }

        public static StudioCorridorVoyageReport Simulate(
            JsonNode corridorDoc,
            IReadOnlyList<StudioGoodEntry> goods = null,
            string hullId = "dray",
            int holdFillPct = 100,
            double fuelCostMultiplier = 1.0)
        {
            var hull = GetHull(hullId);
            int clampedFill = Math.Max(10, Math.Min(100, holdFillPct));
            double clampedFuel = Math.Round(Math.Max(0.25, Math.Min(4.0, double.IsNaN(fuelCostMultiplier) ? 1.0 : fuelCostMultiplier)), 2, MidpointRounding.AwayFromZero);
            var rep = new StudioCorridorVoyageReport
            {
                HullId = hull.Id,
                HullLabel = hull.Label,
                HoldFillPct = clampedFill,
                FuelCostMultiplier = clampedFuel,
            };
            if (corridorDoc == null || !corridorDoc.IsObject) return rep;
            var entries = corridorDoc["entries"].AsObject();
            if (entries == null) return rep;

            var goodLabel = new Dictionary<string, string>(StringComparer.Ordinal);
            var goodMass = new Dictionary<string, double>(StringComparer.Ordinal);
            var goodVol = new Dictionary<string, double>(StringComparer.Ordinal);
            var goodStow = new Dictionary<string, string>(StringComparer.Ordinal);
            if (goods != null)
            {
                for (int i = 0; i < goods.Count; i++)
                {
                    goodLabel[goods[i].Id] = string.IsNullOrEmpty(goods[i].Label) ? goods[i].Id : goods[i].Label;
                    double mKg = goods[i].Measures.TryGetValue("si.mass_kg", out double mv) && mv > 0 ? mv : 1000.0;
                    double vL = goods[i].Measures.TryGetValue("si.volume_l", out double vv) && vv > 0 ? vv : 1000.0;
                    goodMass[goods[i].Id] = Math.Max(1.0, mKg);
                    goodVol[goods[i].Id] = Math.Max(1.0, vL);
                    goodStow[goods[i].Id] = string.IsNullOrEmpty(goods[i].Stowage) ? string.Empty : goods[i].Stowage.Trim();
                }
            }

            var directedAdj = new Dictionary<string, List<(string to, double days, double hazard, double interdiction)>>(StringComparer.Ordinal);
            var undirectedAdj = new Dictionary<string, List<(string to, double days, double hazard, double interdiction)>>(StringComparer.Ordinal);
            void AddEdge(Dictionary<string, List<(string to, double days, double hazard, double interdiction)>> map, string a, string b, double d, double h, double intr)
            {
                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return;
                if (!map.TryGetValue(a, out var list)) { list = new List<(string, double, double, double)>(); map[a] = list; }
                list.Add((b, Math.Max(0.25, d), Math.Max(0.0, h), Math.Max(0.0, intr)));
            }

            var ports = new List<PortData>();
            var allGoods = new HashSet<string>(StringComparer.Ordinal);

            foreach (var kv in entries)
            {
                var entry = kv.Value;
                if (!entry.IsObject) continue;
                string kind = entry.Str("kind", string.Empty);
                var def = entry["def"];
                if (!def.IsObject) continue;

                if (kind == "route")
                {
                    string f = def.Str("from", def.Str("origin", string.Empty));
                    string t = def.Str("to", def.Str("destination", string.Empty));
                    double d = def.Double("duration_days", 0.0);
                    if (d <= 0.0) d = def.Double("base_days", 0.0);
                    if (d <= 0.0) d = def.Double("days", 0.0);
                    if (d <= 0.0)
                    {
                        double durS = def.Double("duration_seconds", 0.0);
                        if (durS > 0.0) d = durS / 86400.0;
                    }
                    double legS = 0.0;
                    double legH = 0.0;
                    double legIntr = 0.0;
                    var legsArr = def["legs"].AsArray();
                    if (legsArr != null)
                    {
                        for (int i = 0; i < legsArr.Count; i++)
                        {
                            if (!legsArr[i].IsObject) continue;
                            legS += Math.Max(0.0, legsArr[i].Double("base_s", 0.0));
                            legH += Math.Max(0.0, legsArr[i].Double("hazard", 0.0));
                            legIntr += Math.Max(0.0, legsArr[i].Double("interdiction", 0.0));
                        }
                    }
                    if (d <= 0.0 && legS > 0.0) d = legS / 86400.0;
                    if (d <= 0.0) d = 2.0;

                    double topH = Math.Max(def.Double("hazard", 0.0), Math.Max(def.Double("max_hazard", 0.0), def.Double("risk", 0.0)));
                    double topIntr = Math.Max(def.Double("interdiction", 0.0), def.Double("max_interdiction", 0.0));
                    double h = Math.Max(topH, legH);
                    double intr = Math.Max(topIntr, legIntr);

                    AddEdge(directedAdj, f, t, d, h, intr);
                    AddEdge(undirectedAdj, f, t, d, h, intr);
                    AddEdge(undirectedAdj, t, f, d, h, intr);
                }
                else if (kind == "port")
                {
                    var pd = new PortData
                    {
                        PortId = kv.Key,
                        Venue = def.Str("venue", kv.Key),
                        Location = def.Str("location", kv.Key),
                    };
                    var vendors = def["vendors"].AsArray();
                    if (vendors != null)
                    {
                        for (int i = 0; i < vendors.Count; i++)
                        {
                            var stock = vendors[i]["stock"].AsArray();
                            if (stock != null)
                            {
                                for (int j = 0; j < stock.Count; j++)
                                {
                                    string g = stock[j].Str("good", string.Empty);
                                    double qty = Math.Max(0.0, stock[j].Double("qty", 0.0));
                                    if (!string.IsNullOrEmpty(g) && qty > 0.0)
                                    {
                                        pd.Stock.TryGetValue(g, out double cur);
                                        pd.Stock[g] = cur + qty;
                                    }
                                }
                            }
                            var asks = vendors[i]["asks"].AsArray();
                            if (asks != null)
                            {
                                for (int j = 0; j < asks.Count; j++)
                                {
                                    string g = asks[j].Str("good", string.Empty);
                                    double p = asks[j].Double("price_major", 0.0);
                                    if (!string.IsNullOrEmpty(g) && p > 0)
                                    {
                                        allGoods.Add(g);
                                        if (!pd.Asks.TryGetValue(g, out double prev) || p < prev) pd.Asks[g] = p;
                                    }
                                }
                            }
                            var bids = vendors[i]["bids"].AsArray();
                            if (bids != null)
                            {
                                for (int j = 0; j < bids.Count; j++)
                                {
                                    string g = bids[j].Str("good", string.Empty);
                                    double p = bids[j].Double("price_major", 0.0);
                                    int intake = Math.Max(0, bids[j].Int("intake", 0));
                                    if (!string.IsNullOrEmpty(g) && p > 0)
                                    {
                                        allGoods.Add(g);
                                        if (!pd.Bids.TryGetValue(g, out var prev) || p > prev.price) pd.Bids[g] = (p, intake);
                                        else if (p == prev.price) pd.Bids[g] = (p, prev.intake + intake);
                                    }
                                }
                            }
                        }
                    }
                    ports.Add(pd);
                }
            }

            ports.Sort((a, b) => string.CompareOrdinal(a.PortId, b.PortId));

            foreach (string g in allGoods)
            {
                PortData buyPort = null; double buyPrice = double.PositiveInfinity;
                PortData sellPort = null; double sellPrice = double.NegativeInfinity; int sellIntake = 0;
                for (int i = 0; i < ports.Count; i++)
                {
                    if (ports[i].Asks.TryGetValue(g, out double a) && a < buyPrice) { buyPrice = a; buyPort = ports[i]; }
                    if (ports[i].Bids.TryGetValue(g, out var b) && b.price > sellPrice) { sellPrice = b.price; sellPort = ports[i]; sellIntake = b.intake; }
                }
                if (buyPort == null || sellPort == null || sellPrice <= buyPrice) continue;

                double mKg = goodMass.TryGetValue(g, out double mm) ? mm : 1000.0;
                double vL = goodVol.TryGetValue(g, out double vv) ? vv : 1000.0;
                string stow = goodStow.TryGetValue(g, out string st) ? st : string.Empty;
                int holdUnits = Math.Max(1, Math.Min((int)Math.Floor(hull.HoldMassKg / mKg), (int)Math.Floor(hull.HoldVolL / vL)));
                bool stowIncompatible = !HullAccepts(hull, stow);

                bool sameLoop = string.Equals(buyPort.PortId, sellPort.PortId, StringComparison.Ordinal);
                bool usedReverseFallback = false;
                bool found = TryShortestPath(directedAdj, buyPort.Location, sellPort.Location, out double rawDays, out double haz, out double intr, out int hops);
                if (!found && !sameLoop)
                {
                    found = TryShortestPath(undirectedAdj, buyPort.Location, sellPort.Location, out rawDays, out haz, out intr, out hops);
                    if (found) usedReverseFallback = true;
                }
                bool unreachableRoute = !found && !sameLoop;
                if (!found) { rawDays = sameLoop ? 0.5 : 4.0; haz = 0; intr = 0; hops = sameLoop ? 0 : 1; }
                double effDays = Math.Round(Math.Max(0.5, (sameLoop ? 0.5 : rawDays) * hull.TimeFactor), 2, MidpointRounding.AwayFromZero);
                buyPort.Stock.TryGetValue(g, out double buyStock);
                int effectiveHold = Math.Max(1, (int)Math.Floor(holdUnits * clampedFill / 100.0));
                bool thinMarket = sellIntake > 0 && sellIntake < effectiveHold;
                // B-132: cap saleable load by destination bid intake when intake is declared.
                int units = sellIntake > 0 ? Math.Min(effectiveHold, sellIntake) : effectiveHold;
                double unitMargin = sellPrice - buyPrice;
                int gross = (int)Math.Round(units * unitMargin, MidpointRounding.AwayFromZero);
                int opCost = (int)Math.Round(effDays * hull.DailyCostCr * clampedFuel, MidpointRounding.AwayFromZero);
                int net = gross - opCost;
                int netDay = (int)Math.Round(net / Math.Max(0.5, effDays), MidpointRounding.AwayFromZero);
                int riskAdj = (int)Math.Round(netDay / (1.0 + haz * 0.15 + intr * 0.1), MidpointRounding.AwayFromZero);
                int capReq = (int)Math.Round(units * buyPrice, MidpointRounding.AwayFromZero);
                double roiPct = capReq > 0 ? Math.Round(net * 100.0 / capReq, 1, MidpointRounding.AwayFromZero) : 0.0;
                int beUnits = unitMargin > 0 ? (int)Math.Ceiling(opCost / unitMargin) : int.MaxValue;
                int? beFill = beUnits <= holdUnits ? (int?)Math.Min(100, (int)Math.Ceiling(beUnits * 100.0 / holdUnits)) : null;

                rep.Legs.Add(new StudioVoyageLegSummary
                {
                    GoodId = g,
                    GoodLabel = goodLabel.TryGetValue(g, out string gl) ? gl : g,
                    Stowage = stow,
                    BuyPortId = buyPort.PortId,
                    BuyVenue = buyPort.Venue,
                    SellPortId = sellPort.PortId,
                    SellVenue = sellPort.Venue,
                    AskCr = buyPrice,
                    BidCr = sellPrice,
                    BuyStockQty = (int)Math.Round(buyStock, MidpointRounding.AwayFromZero),
                    SellBidIntake = sellIntake,
                    UnitsLoaded = units,
                    HopCount = hops,
                    EffectiveDays = effDays,
                    CumulativeHazard = Math.Round(haz, 1, MidpointRounding.AwayFromZero),
                    CumulativeInterdiction = Math.Round(intr, 1, MidpointRounding.AwayFromZero),
                    GrossProfitCr = gross,
                    OperatingCostCr = opCost,
                    NetProfitCr = net,
                    NetProfitPerDayCr = netDay,
                    RiskAdjustedPerDayCr = riskAdj,
                    CapitalRequiredCr = capReq,
                    RoiPct = roiPct,
                    BreakEvenFillPct = beFill,
                    IsSamePortLoop = sameLoop,
                    StowageIncompatible = stowIncompatible,
                    UsedReverseFallback = usedReverseFallback,
                    UnreachableRoute = unreachableRoute,
                    ThinMarket = thinMarket,
                });
            }

            rep.Legs.Sort((a, b) =>
            {
                int cmp = b.NetProfitPerDayCr.CompareTo(a.NetProfitPerDayCr);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.GoodId, b.GoodId);
            });
            rep.BestLeg = rep.Legs.Count > 0 ? rep.Legs[0] : null;

            var pos = new List<int>();
            for (int i = 0; i < rep.Legs.Count; i++)
                if (rep.Legs[i].NetProfitPerDayCr > 0) pos.Add(rep.Legs[i].NetProfitPerDayCr);
            pos.Sort();
            rep.MedianNetPerDayCr = pos.Count > 0 ? pos[pos.Count / 2] : 0;

            for (int i = 0; i < rep.Legs.Count; i++)
            {
                var leg = rep.Legs[i];
                if (leg.NetProfitCr > 0) rep.ProfitableLegCount++;
                if (leg.IsSamePortLoop)
                {
                    leg.IsDominantOutlier = true;
                    rep.OutlierCount++;
                    rep.Warnings.Add($"Same-port arbitrage loop on '{leg.GoodLabel}'.");
                }
                else if (pos.Count >= 3 && rep.MedianNetPerDayCr > 0 && leg.NetProfitPerDayCr > rep.MedianNetPerDayCr * 3)
                {
                    leg.IsDominantOutlier = true;
                    rep.OutlierCount++;
                    rep.Warnings.Add($"Dominant trade outlier on '{leg.GoodLabel}' ({leg.NetProfitPerDayCr} cr/day).");
                }
                if (leg.StowageIncompatible)
                {
                    rep.IncompatibleLegCount++;
                    rep.Warnings.Add($"Hold mismatch: '{leg.GoodLabel}' ({leg.Stowage}) is not accepted by {hull.Label}.");
                }
                if (leg.UsedReverseFallback)
                {
                    rep.Warnings.Add($"No directed route from {leg.BuyVenue} to {leg.SellVenue} for '{leg.GoodLabel}'; transit estimated via reverse leg.");
                }
                else if (leg.UnreachableRoute)
                {
                    rep.UnreachableLegCount++;
                    rep.Warnings.Add($"No corridor route connects {leg.BuyVenue} to {leg.SellVenue} for '{leg.GoodLabel}'.");
                }
            }

            return rep;
        }

        /// <summary>
        /// Author or rebalance a cross-port commodity trade leg by upserting an ask + stock
        /// on the buy port's primary vendor and a bid + intake on the sell port's primary vendor
        /// (exact parity with web upsertCorridorTradeLeg).
        /// </summary>
        public static JsonNode UpsertCorridorTradeLeg(
            JsonNode corridorDoc,
            string buyPortId,
            string sellPortId,
            string goodId,
            double askCr,
            double bidCr,
            out bool applied,
            int stockQty = 100,
            int bidIntake = 80)
        {
            applied = false;
            string buyId = (buyPortId ?? string.Empty).Trim();
            string sellId = (sellPortId ?? string.Empty).Trim();
            string good = (goodId ?? string.Empty).Trim();
            if (corridorDoc == null || !corridorDoc.IsObject ||
                string.IsNullOrEmpty(buyId) || string.IsNullOrEmpty(sellId) || string.IsNullOrEmpty(good) ||
                string.Equals(buyId, sellId, StringComparison.Ordinal) ||
                !(askCr > 0.0) || !(bidCr > 0.0))
            {
                return corridorDoc;
            }

            var clone = corridorDoc.Clone();
            var entries = clone["entries"];
            if (!entries.IsObject) return corridorDoc;
            var buyEntry = entries[buyId];
            var sellEntry = entries[sellId];
            if (!buyEntry.IsObject || !string.Equals(buyEntry.Str("kind", string.Empty), "port", StringComparison.Ordinal) ||
                !sellEntry.IsObject || !string.Equals(sellEntry.Str("kind", string.Empty), "port", StringComparison.Ordinal))
            {
                return corridorDoc;
            }

            var buyVendors = buyEntry["def"]["vendors"].AsArray();
            var sellVendors = sellEntry["def"]["vendors"].AsArray();
            if (buyVendors == null || buyVendors.Count == 0 || sellVendors == null || sellVendors.Count == 0)
                return corridorDoc;

            int safeStock = Math.Max(1, stockQty);
            int safeIntake = Math.Max(1, bidIntake);
            double askPrice = Math.Round(askCr, 2, MidpointRounding.AwayFromZero);
            double bidPrice = Math.Round(bidCr, 2, MidpointRounding.AwayFromZero);

            var bv = buyVendors[0];
            if (!bv["asks"].IsArray) bv["asks"] = JsonNode.NewArray();
            var asks = bv["asks"].AsArray();
            bool updatedAsk = false;
            for (int i = 0; i < asks.Count; i++)
            {
                if (asks[i].IsObject && string.Equals(asks[i].Str("good", string.Empty), good, StringComparison.Ordinal))
                {
                    asks[i]["price_major"] = JsonNode.FromDouble(askPrice);
                    updatedAsk = true;
                    break;
                }
            }
            if (!updatedAsk)
            {
                var a = JsonNode.NewObject();
                a["good"] = JsonNode.FromString(good);
                a["price_major"] = JsonNode.FromDouble(askPrice);
                bv["asks"].Add(a);
            }

            if (!bv["stock"].IsArray) bv["stock"] = JsonNode.NewArray();
            var stock = bv["stock"].AsArray();
            bool updatedStock = false;
            for (int i = 0; i < stock.Count; i++)
            {
                if (stock[i].IsObject && string.Equals(stock[i].Str("good", string.Empty), good, StringComparison.Ordinal))
                {
                    int curQty = Math.Max(0, stock[i].Int("qty", 0));
                    stock[i]["qty"] = JsonNode.FromLong(Math.Max(curQty, safeStock));
                    updatedStock = true;
                    break;
                }
            }
            if (!updatedStock)
            {
                var s = JsonNode.NewObject();
                s["good"] = JsonNode.FromString(good);
                s["qty"] = JsonNode.FromLong(safeStock);
                bv["stock"].Add(s);
            }

            var sv = sellVendors[0];
            if (!sv["bids"].IsArray) sv["bids"] = JsonNode.NewArray();
            var bids = sv["bids"].AsArray();
            bool updatedBid = false;
            for (int i = 0; i < bids.Count; i++)
            {
                if (bids[i].IsObject && string.Equals(bids[i].Str("good", string.Empty), good, StringComparison.Ordinal))
                {
                    bids[i]["price_major"] = JsonNode.FromDouble(bidPrice);
                    bids[i]["intake"] = JsonNode.FromLong(safeIntake);
                    updatedBid = true;
                    break;
                }
            }
            if (!updatedBid)
            {
                var b = JsonNode.NewObject();
                b["good"] = JsonNode.FromString(good);
                b["price_major"] = JsonNode.FromDouble(bidPrice);
                b["intake"] = JsonNode.FromLong(safeIntake);
                sv["bids"].Add(b);
            }

            applied = true;
            return clone;
        }

        public static StudioCorridorTradeLoopReport PlanTradeLoops(StudioCorridorVoyageReport voyageReport)
        {
            var rep = new StudioCorridorTradeLoopReport();
            if (voyageReport == null || voyageReport.Legs.Count == 0) return rep;

            var bestPairLeg = new Dictionary<string, StudioVoyageLegSummary>(StringComparer.Ordinal);
            var portSet = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < voyageReport.Legs.Count; i++)
            {
                var leg = voyageReport.Legs[i];
                if (leg.IsSamePortLoop || leg.StowageIncompatible || leg.UnreachableRoute || leg.NetProfitCr <= 0)
                    continue;
                portSet.Add(leg.BuyPortId);
                portSet.Add(leg.SellPortId);
                string key = leg.BuyPortId + "|" + leg.SellPortId;
                if (!bestPairLeg.TryGetValue(key, out var existing) ||
                    leg.NetProfitPerDayCr > existing.NetProfitPerDayCr ||
                    (leg.NetProfitPerDayCr == existing.NetProfitPerDayCr && leg.NetProfitCr > existing.NetProfitCr) ||
                    (leg.NetProfitPerDayCr == existing.NetProfitPerDayCr && leg.NetProfitCr == existing.NetProfitCr &&
                     string.CompareOrdinal(leg.GoodId, existing.GoodId) < 0))
                {
                    bestPairLeg[key] = leg;
                }
            }

            var ports = new List<string>(portSet);
            ports.Sort(StringComparer.Ordinal);
            var coveredPairKeys = new HashSet<string>(StringComparer.Ordinal);

            StudioCorridorTradeLoop BuildLoop(string kind, params StudioVoyageLegSummary[] cycleLegs)
            {
                var loop = new StudioCorridorTradeLoop { Kind = kind, LoadedLegsCount = cycleLegs.Length };
                double totalDaysRaw = 0.0;
                double totalHazardRaw = 0.0;
                for (int idx = 0; idx < cycleLegs.Length; idx++)
                {
                    var l = cycleLegs[idx];
                    loop.PortIds.Add(l.BuyPortId);
                    loop.PortVenues.Add(l.BuyVenue);
                    loop.Legs.Add(l);
                    totalDaysRaw += l.EffectiveDays;
                    loop.TotalNetProfitCr += l.NetProfitCr;
                    if (l.CapitalRequiredCr > loop.PeakCapitalRequiredCr) loop.PeakCapitalRequiredCr = l.CapitalRequiredCr;
                    totalHazardRaw += l.CumulativeHazard;
                }
                loop.TotalDays = Math.Round(totalDaysRaw, 1, MidpointRounding.AwayFromZero);
                loop.TotalHazard = Math.Round(totalHazardRaw, 1, MidpointRounding.AwayFromZero);
                loop.LoopNetPerDayCr = (int)Math.Round(loop.TotalNetProfitCr / Math.Max(0.25, loop.TotalDays), MidpointRounding.AwayFromZero);
                loop.RiskAdjustedPerDayCr = (int)Math.Round(loop.LoopNetPerDayCr / (1.0 + loop.TotalHazard * 0.04), MidpointRounding.AwayFromZero);
                return loop;
            }

            for (int i = 0; i < ports.Count; i++)
            {
                string a = ports[i];
                for (int j = i + 1; j < ports.Count; j++)
                {
                    string b = ports[j];
                    if (bestPairLeg.TryGetValue(a + "|" + b, out var ab) &&
                        bestPairLeg.TryGetValue(b + "|" + a, out var ba))
                    {
                        rep.Loops.Add(BuildLoop("round_trip", ab, ba));
                        rep.RoundTripCount++;
                        coveredPairKeys.Add(a + "|" + b);
                        coveredPairKeys.Add(b + "|" + a);
                    }
                }
            }

            for (int i = 0; i < ports.Count; i++)
            {
                string a = ports[i];
                for (int j = i + 1; j < ports.Count; j++)
                {
                    string b = ports[j];
                    if (!bestPairLeg.TryGetValue(a + "|" + b, out var ab)) continue;
                    for (int k = i + 1; k < ports.Count; k++)
                    {
                        if (k == j) continue;
                        string c = ports[k];
                        if (bestPairLeg.TryGetValue(b + "|" + c, out var bc) &&
                            bestPairLeg.TryGetValue(c + "|" + a, out var ca))
                        {
                            rep.Loops.Add(BuildLoop("triangular", ab, bc, ca));
                            rep.TriangularLoopCount++;
                            coveredPairKeys.Add(a + "|" + b);
                            coveredPairKeys.Add(b + "|" + c);
                            coveredPairKeys.Add(c + "|" + a);
                        }
                    }
                }
            }

            rep.Loops.Sort((x, y) =>
            {
                int cmp = y.LoopNetPerDayCr.CompareTo(x.LoopNetPerDayCr);
                if (cmp != 0) return cmp;
                cmp = y.TotalNetProfitCr.CompareTo(x.TotalNetProfitCr);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(string.Join(">", x.PortIds), string.Join(">", y.PortIds));
            });
            rep.BestLoop = rep.Loops.Count > 0 ? rep.Loops[0] : null;

            foreach (var kv in bestPairLeg)
            {
                if (coveredPairKeys.Contains(kv.Key)) continue;
                var leg = kv.Value;
                int dhNet = leg.NetProfitCr - leg.OperatingCostCr;
                int dhPerDay = (int)Math.Round(dhNet / Math.Max(0.25, leg.EffectiveDays * 2.0), MidpointRounding.AwayFromZero);
                rep.DeadheadRoutes.Add(new StudioDeadheadLegCandidate
                {
                    Leg = leg,
                    DeadheadRoundTripNetCr = dhNet,
                    DeadheadNetPerDayCr = dhPerDay,
                });
            }
            rep.DeadheadRoutes.Sort((x, y) =>
            {
                int cmp = y.Leg.NetProfitPerDayCr.CompareTo(x.Leg.NetProfitPerDayCr);
                if (cmp != 0) return cmp;
                cmp = string.CompareOrdinal(x.Leg.BuyPortId, y.Leg.BuyPortId);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(x.Leg.SellPortId, y.Leg.SellPortId);
            });

            int validPairs = bestPairLeg.Count;
            rep.TwoWayBalanceScore = validPairs > 0
                ? (int)Math.Round((coveredPairKeys.Count / (double)validPairs) * 100.0, MidpointRounding.AwayFromZero)
                : 0;

            if (rep.DeadheadRoutes.Count > 0)
            {
                rep.Warnings.Add($"{rep.DeadheadRoutes.Count} profitable corridor(s) lack a loaded return or triangular backhaul (deadhead risk).");
            }

            return rep;
        }

        public static JsonNode SeedBackhaulReturnLeg(
            JsonNode corridorDoc,
            StudioDeadheadLegCandidate deadhead,
            out bool applied,
            string goodId = "industrial_parts",
            double baseAskCr = 180.0,
            double targetMarginPct = 35.0)
        {
            applied = false;
            if (corridorDoc == null || deadhead == null || deadhead.Leg == null) return corridorDoc;
            double safeAsk = Math.Max(1.0, Math.Round(baseAskCr, 1, MidpointRounding.AwayFromZero));
            double safeMargin = Math.Max(5.0, Math.Min(200.0, targetMarginPct));
            double bidCr = Math.Max(safeAsk + 1.0, Math.Round(safeAsk * (1.0 + safeMargin / 100.0), MidpointRounding.AwayFromZero));
            return UpsertCorridorTradeLeg(
                corridorDoc,
                deadhead.Leg.SellPortId,
                deadhead.Leg.BuyPortId,
                goodId,
                safeAsk,
                bidCr,
                out applied,
                stockQty: 120,
                bidIntake: 100);
        }

        private static readonly string[] CanonicalHullIds = { "dray", "dray_p", "corvette" };

        private sealed class HullLegCandidate
        {
            public string HullId = string.Empty;
            public string GoodId = string.Empty;
            public string GoodLabel = string.Empty;
            public string BuyPortId = string.Empty;
            public string SellPortId = string.Empty;
            public int RiskAdjPerDayCr;
            public int NetPerDayCr;
        }

        public static StudioFleetTradeAssignmentMatrix BuildFleetTradeAssignmentMatrix(
            JsonNode corridorDoc,
            IReadOnlyList<StudioGoodEntry> goods = null,
            int holdFillPct = 100,
            double fuelCostMultiplier = 1.0)
        {
            var sims = new List<(string hullId, StudioCorridorVoyageReport sim, StudioCorridorTradeLoopReport loops)>();
            for (int i = 0; i < CanonicalHullIds.Length; i++)
            {
                string hid = CanonicalHullIds[i];
                var sim = Simulate(corridorDoc, goods, hid, holdFillPct, fuelCostMultiplier);
                var loops = PlanTradeLoops(sim);
                sims.Add((hid, sim, loops));
            }

            var rep = new StudioFleetTradeAssignmentMatrix
            {
                HoldFillPct = sims.Count > 0 ? sims[0].sim.HoldFillPct : 100,
                FuelCostMultiplier = sims.Count > 0 ? sims[0].sim.FuelCostMultiplier : 1.0,
            };

            var legsByKey = new Dictionary<string, List<HullLegCandidate>>(StringComparer.Ordinal);
            for (int i = 0; i < sims.Count; i++)
            {
                string hid = sims[i].hullId;
                var legs = sims[i].sim.Legs;
                for (int j = 0; j < legs.Count; j++)
                {
                    var leg = legs[j];
                    if (leg.IsSamePortLoop || leg.UnreachableRoute || leg.StowageIncompatible || leg.NetProfitCr <= 0)
                        continue;
                    string key = leg.BuyPortId + "|" + leg.SellPortId + "|" + leg.GoodId;
                    if (!legsByKey.TryGetValue(key, out var list))
                    {
                        list = new List<HullLegCandidate>();
                        legsByKey[key] = list;
                    }
                    list.Add(new HullLegCandidate
                    {
                        HullId = hid,
                        GoodId = leg.GoodId,
                        GoodLabel = leg.GoodLabel,
                        BuyPortId = leg.BuyPortId,
                        SellPortId = leg.SellPortId,
                        RiskAdjPerDayCr = leg.RiskAdjustedPerDayCr,
                        NetPerDayCr = leg.NetProfitPerDayCr,
                    });
                }
            }

            var wonCountByHull = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < CanonicalHullIds.Length; i++) wonCountByHull[CanonicalHullIds[i]] = 0;

            foreach (var list in legsByKey.Values)
            {
                list.Sort((a, b) =>
                {
                    int cmp = b.RiskAdjPerDayCr.CompareTo(a.RiskAdjPerDayCr);
                    if (cmp != 0) return cmp;
                    cmp = b.NetPerDayCr.CompareTo(a.NetPerDayCr);
                    if (cmp != 0) return cmp;
                    return string.CompareOrdinal(a.HullId, b.HullId);
                });
                var winner = list[0];
                var runnerUp = list.Count > 1 ? list[1] : null;
                wonCountByHull[winner.HullId] = wonCountByHull[winner.HullId] + 1;
                int advPct = runnerUp != null
                    ? (int)Math.Round(((winner.RiskAdjPerDayCr - runnerUp.RiskAdjPerDayCr) / (double)Math.Max(1, runnerUp.RiskAdjPerDayCr)) * 100.0, MidpointRounding.AwayFromZero)
                    : 100;
                rep.Assignments.Add(new StudioFleetLegHullAssignment
                {
                    GoodId = winner.GoodId,
                    GoodLabel = winner.GoodLabel,
                    BuyPortId = winner.BuyPortId,
                    SellPortId = winner.SellPortId,
                    RecommendedHullId = winner.HullId,
                    BestRiskAdjPerDayCr = winner.RiskAdjPerDayCr,
                    BestNetPerDayCr = winner.NetPerDayCr,
                    RunnerUpHullId = runnerUp != null ? runnerUp.HullId : string.Empty,
                    AdvantagePct = advPct,
                });
            }

            rep.Assignments.Sort((a, b) =>
            {
                int cmp = b.BestRiskAdjPerDayCr.CompareTo(a.BestRiskAdjPerDayCr);
                if (cmp != 0) return cmp;
                cmp = b.BestNetPerDayCr.CompareTo(a.BestNetPerDayCr);
                if (cmp != 0) return cmp;
                cmp = string.CompareOrdinal(a.GoodId, b.GoodId);
                if (cmp != 0) return cmp;
                cmp = string.CompareOrdinal(a.BuyPortId, b.BuyPortId);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.SellPortId, b.SellPortId);
            });

            rep.TotalAssignedLegs = rep.Assignments.Count;

            for (int i = 0; i < sims.Count; i++)
            {
                var item = sims[i];
                var validLegs = new List<StudioVoyageLegSummary>();
                for (int j = 0; j < item.sim.Legs.Count; j++)
                {
                    var l = item.sim.Legs[j];
                    if (!l.IsSamePortLoop && !l.UnreachableRoute && !l.StowageIncompatible && l.NetProfitCr > 0)
                        validLegs.Add(l);
                }
                validLegs.Sort((a, b) =>
                {
                    int cmp = b.RiskAdjustedPerDayCr.CompareTo(a.RiskAdjustedPerDayCr);
                    if (cmp != 0) return cmp;
                    cmp = b.NetProfitPerDayCr.CompareTo(a.NetProfitPerDayCr);
                    if (cmp != 0) return cmp;
                    cmp = string.CompareOrdinal(a.GoodId, b.GoodId);
                    if (cmp != 0) return cmp;
                    cmp = string.CompareOrdinal(a.BuyPortId, b.BuyPortId);
                    if (cmp != 0) return cmp;
                    return string.CompareOrdinal(a.SellPortId, b.SellPortId);
                });
                var best = validLegs.Count > 0 ? validLegs[0] : null;
                int won = wonCountByHull[item.hullId];
                bool obsolete = rep.TotalAssignedLegs > 0 && won == 0;
                if (won > 0) rep.ActiveHullCount++;
                if (obsolete) rep.ObsoleteHullIds.Add(item.hullId);
                if (best != null) rep.CombinedConvoyDailyNetCr += best.RiskAdjustedPerDayCr;

                rep.HullRows.Add(new StudioFleetHullTradeRow
                {
                    HullId = item.hullId,
                    HullLabel = item.sim.HullLabel,
                    ProfitableLegCount = item.sim.ProfitableLegCount,
                    IncompatibleLegCount = item.sim.IncompatibleLegCount,
                    MedianNetPerDayCr = item.sim.MedianNetPerDayCr,
                    BestLegGoodId = best != null ? best.GoodId : string.Empty,
                    BestLegBuyPortId = best != null ? best.BuyPortId : string.Empty,
                    BestLegSellPortId = best != null ? best.SellPortId : string.Empty,
                    BestLegNetPerDayCr = best != null ? best.NetProfitPerDayCr : 0,
                    BestLegRiskAdjPerDayCr = best != null ? best.RiskAdjustedPerDayCr : 0,
                    BestLoopNetPerDayCr = item.loops.BestLoop != null ? item.loops.BestLoop.LoopNetPerDayCr : 0,
                    WonLegCount = won,
                    Obsolete = obsolete,
                });
            }

            rep.ObsoleteHullIds.Sort(StringComparer.Ordinal);

            var ranked = new List<StudioFleetHullTradeRow>(rep.HullRows);
            ranked.Sort((a, b) =>
            {
                int cmp = b.WonLegCount.CompareTo(a.WonLegCount);
                if (cmp != 0) return cmp;
                cmp = b.BestLegRiskAdjPerDayCr.CompareTo(a.BestLegRiskAdjPerDayCr);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.HullId, b.HullId);
            });
            var topHull = ranked.Count > 0 ? ranked[0] : null;
            rep.DominantHullId = rep.TotalAssignedLegs > 0 && topHull != null ? topHull.HullId : string.Empty;
            rep.DominantHullSharePct = rep.TotalAssignedLegs > 0 && topHull != null
                ? (int)Math.Round(topHull.WonLegCount * 100.0 / rep.TotalAssignedLegs, MidpointRounding.AwayFromZero)
                : 0;

            int rawDiv = rep.TotalAssignedLegs == 0
                ? 0
                : (int)Math.Round((rep.ActiveHullCount / (double)CanonicalHullIds.Length) * 70.0, MidpointRounding.AwayFromZero) +
                  (rep.DominantHullSharePct <= 60 ? 30 : (rep.DominantHullSharePct <= 80 ? 15 : 0));
            rep.HullDiversityScore = Math.Max(0, Math.Min(100, rawDiv));
            rep.Grade = rep.HullDiversityScore >= 90 ? "A"
                : (rep.HullDiversityScore >= 75 ? "B"
                : (rep.HullDiversityScore >= 60 ? "C"
                : (rep.HullDiversityScore >= 40 ? "D" : "F")));

            rep.Summary = rep.TotalAssignedLegs == 0
                ? "Fleet Convoy Matrix: Grade F (0%) · No profitable trade legs."
                : $"Fleet Hull Mix Grade {rep.Grade} ({rep.HullDiversityScore}%) · {rep.ActiveHullCount}/{CanonicalHullIds.Length} active hulls · {rep.TotalAssignedLegs} leg(s) · Combined {rep.CombinedConvoyDailyNetCr} cr/d · Top: {rep.DominantHullId} ({rep.DominantHullSharePct}%)";

            var sb = new StringBuilder();
            sb.Append($"### Multi-Hull Fleet Convoy Profitability Matrix (Grade {rep.Grade} · {rep.HullDiversityScore}%)\n");
            sb.Append($"- **Active Hulls**: {rep.ActiveHullCount}/{CanonicalHullIds.Length} · **Assigned Legs**: {rep.TotalAssignedLegs} · **Combined Convoy**: {rep.CombinedConvoyDailyNetCr} cr/d\n");
            sb.Append($"- **Dominant Hull**: {(string.IsNullOrEmpty(rep.DominantHullId) ? "none" : rep.DominantHullId)} ({rep.DominantHullSharePct}%) · **Obsolete**: {(rep.ObsoleteHullIds.Count > 0 ? string.Join(", ", rep.ObsoleteHullIds) : "none")}\n\n");
            sb.Append("| Hull | Won Legs | Profitable | Median cr/d | Best Risk-Adj cr/d | Best Loop cr/d | Status |\n");
            sb.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :---: |");
            for (int i = 0; i < rep.HullRows.Count; i++)
            {
                var h = rep.HullRows[i];
                sb.Append($"\n| `{h.HullId}` | {h.WonLegCount} | {h.ProfitableLegCount} | {h.MedianNetPerDayCr} | {h.BestLegRiskAdjPerDayCr} | {h.BestLoopNetPerDayCr} | {(h.Obsolete ? "obsolete" : "active")} |");
            }
            rep.MarkdownMatrix = sb.ToString();
            return rep;
        }
    }

    public sealed class StudioFleetHullTradeRow
    {
        public string HullId = string.Empty;
        public string HullLabel = string.Empty;
        public int ProfitableLegCount;
        public int IncompatibleLegCount;
        public int MedianNetPerDayCr;
        public string BestLegGoodId = string.Empty;
        public string BestLegBuyPortId = string.Empty;
        public string BestLegSellPortId = string.Empty;
        public int BestLegNetPerDayCr;
        public int BestLegRiskAdjPerDayCr;
        public int BestLoopNetPerDayCr;
        public int WonLegCount;
        public bool Obsolete;
    }

    public sealed class StudioFleetLegHullAssignment
    {
        public string GoodId = string.Empty;
        public string GoodLabel = string.Empty;
        public string BuyPortId = string.Empty;
        public string SellPortId = string.Empty;
        public string RecommendedHullId = string.Empty;
        public int BestRiskAdjPerDayCr;
        public int BestNetPerDayCr;
        public string RunnerUpHullId = string.Empty;
        public int AdvantagePct;
    }

    public sealed class StudioFleetTradeAssignmentMatrix
    {
        public int HoldFillPct = 100;
        public double FuelCostMultiplier = 1.0;
        public int TotalAssignedLegs;
        public int ActiveHullCount;
        public readonly List<string> ObsoleteHullIds = new List<string>();
        public string DominantHullId = string.Empty;
        public int DominantHullSharePct;
        public int CombinedConvoyDailyNetCr;
        public int HullDiversityScore;
        public string Grade = "F";
        public readonly List<StudioFleetHullTradeRow> HullRows = new List<StudioFleetHullTradeRow>();
        public readonly List<StudioFleetLegHullAssignment> Assignments = new List<StudioFleetLegHullAssignment>();
        public string Summary = string.Empty;
        public string MarkdownMatrix = string.Empty;
    }
}
