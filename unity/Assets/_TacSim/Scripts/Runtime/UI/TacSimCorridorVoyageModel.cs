// Pure C# parity Corridor Voyage Profit, Dijkstra Route Pathing, Propellant
// Operating Cost, Hazard Risk & Economy Outlier Simulator
// (parity with web corridor-voyage-sim.ts, Content Studio PR 36).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioVoyageLegSummary
    {
        public string GoodId = string.Empty;
        public string GoodLabel = string.Empty;
        public string BuyPortId = string.Empty;
        public string SellPortId = string.Empty;
        public int UnitsLoaded;
        public int HopCount;
        public double EffectiveDays;
        public double CumulativeHazard;
        public int GrossProfitCr;
        public int OperatingCostCr;
        public int NetProfitCr;
        public int NetProfitPerDayCr;
        public int RiskAdjustedPerDayCr;
        public bool IsSamePortLoop;
        public bool IsDominantOutlier;
    }

    public sealed class StudioCorridorVoyageReport
    {
        public string HullId = "dray";
        public int MedianNetPerDayCr;
        public int OutlierCount;
        public readonly List<StudioVoyageLegSummary> Legs = new List<StudioVoyageLegSummary>();
        public readonly List<string> Warnings = new List<string>();
    }

    public static class TacSimCorridorVoyageModel
    {
        private struct HullSpec
        {
            public double HoldMassKg;
            public double HoldVolL;
            public double DailyCostCr;
            public double TimeFactor;
        }

        private static HullSpec GetHull(string hullId)
        {
            if (string.Equals(hullId, "dray_p", StringComparison.Ordinal))
                return new HullSpec { HoldMassKg = 86000, HoldVolL = 103200, DailyCostCr = 1250, TimeFactor = 0.65 };
            if (string.Equals(hullId, "corvette", StringComparison.Ordinal))
                return new HullSpec { HoldMassKg = 100000, HoldVolL = 120000, DailyCostCr = 2400, TimeFactor = 0.45 };
            return new HullSpec { HoldMassKg = 100000, HoldVolL = 120000, DailyCostCr = 800, TimeFactor = 1.0 };
        }

        private sealed class PortData
        {
            public string PortId = string.Empty;
            public string Venue = string.Empty;
            public string Location = string.Empty;
            public readonly Dictionary<string, double> Asks = new Dictionary<string, double>(StringComparer.Ordinal);
            public readonly Dictionary<string, double> Bids = new Dictionary<string, double>(StringComparer.Ordinal);
        }

        private static bool TryShortestPath(
            Dictionary<string, List<(string to, double days, double hazard)>> adj,
            string startLoc,
            string endLoc,
            out double days,
            out double hazard,
            out int hops)
        {
            days = 0; hazard = 0; hops = 0;
            if (string.IsNullOrEmpty(startLoc) || string.IsNullOrEmpty(endLoc)) return false;
            if (string.Equals(startLoc, endLoc, StringComparison.Ordinal)) return true;

            var best = new Dictionary<string, (double d, double h, int hops)>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            best[startLoc] = (0, 0, 0);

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
                    days = ans.d; hazard = ans.h; hops = ans.hops;
                    return true;
                }
                visited.Add(cur);
                var st = best[cur];
                if (!adj.TryGetValue(cur, out var edges)) continue;
                for (int i = 0; i < edges.Count; i++)
                {
                    double nd = st.d + edges[i].days;
                    if (!best.TryGetValue(edges[i].to, out var prev) || nd < prev.d)
                        best[edges[i].to] = (nd, st.h + edges[i].hazard, st.hops + 1);
                }
            }
            return false;
        }

        public static StudioCorridorVoyageReport Simulate(
            JsonNode corridorDoc,
            IReadOnlyList<StudioGoodEntry> goods = null,
            string hullId = "dray")
        {
            var rep = new StudioCorridorVoyageReport { HullId = hullId };
            if (corridorDoc == null || !corridorDoc.IsObject) return rep;
            var entries = corridorDoc["entries"].AsObject();
            if (entries == null) return rep;

            var hull = GetHull(hullId);
            var goodLabel = new Dictionary<string, string>(StringComparer.Ordinal);
            var goodMass = new Dictionary<string, double>(StringComparer.Ordinal);
            var goodVol = new Dictionary<string, double>(StringComparer.Ordinal);
            if (goods != null)
            {
                for (int i = 0; i < goods.Count; i++)
                {
                    goodLabel[goods[i].Id] = string.IsNullOrEmpty(goods[i].Label) ? goods[i].Id : goods[i].Label;
                    double mKg = goods[i].Measures.TryGetValue("si.mass_kg", out double mv) && mv > 0 ? mv : 1000.0;
                    double vL = goods[i].Measures.TryGetValue("si.volume_l", out double vv) && vv > 0 ? vv : 1000.0;
                    goodMass[goods[i].Id] = Math.Max(1.0, mKg);
                    goodVol[goods[i].Id] = Math.Max(1.0, vL);
                }
            }

            var adj = new Dictionary<string, List<(string to, double days, double hazard)>>(StringComparer.Ordinal);
            void AddEdge(string a, string b, double d, double h)
            {
                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return;
                if (!adj.TryGetValue(a, out var list)) { list = new List<(string, double, double)>(); adj[a] = list; }
                list.Add((b, Math.Max(0.25, d), Math.Max(0.0, h)));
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
                    string f = def.Str("from", string.Empty);
                    string t = def.Str("to", string.Empty);
                    double d = def.Double("duration_days", 0.0);
                    if (d <= 0) d = def.Double("base_days", 0.0);
                    if (d <= 0) d = def.Double("days", 2.0);
                    double h = Math.Max(def.Double("hazard", 0.0), def.Double("max_hazard", 0.0));
                    AddEdge(f, t, d, h);
                    AddEdge(t, f, d, h);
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
                                    if (!string.IsNullOrEmpty(g) && p > 0)
                                    {
                                        allGoods.Add(g);
                                        if (!pd.Bids.TryGetValue(g, out double prev) || p > prev) pd.Bids[g] = p;
                                    }
                                }
                            }
                        }
                    }
                    ports.Add(pd);
                }
            }

            foreach (string g in allGoods)
            {
                PortData buyPort = null; double buyPrice = double.PositiveInfinity;
                PortData sellPort = null; double sellPrice = double.NegativeInfinity;
                for (int i = 0; i < ports.Count; i++)
                {
                    if (ports[i].Asks.TryGetValue(g, out double a) && a < buyPrice) { buyPrice = a; buyPort = ports[i]; }
                    if (ports[i].Bids.TryGetValue(g, out double b) && b > sellPrice) { sellPrice = b; sellPort = ports[i]; }
                }
                if (buyPort == null || sellPort == null || sellPrice <= buyPrice) continue;

                double mKg = goodMass.TryGetValue(g, out double mm) ? mm : 1000.0;
                double vL = goodVol.TryGetValue(g, out double vv) ? vv : 1000.0;
                int units = Math.Max(1, Math.Min((int)Math.Floor(hull.HoldMassKg / mKg), (int)Math.Floor(hull.HoldVolL / vL)));

                bool sameLoop = string.Equals(buyPort.PortId, sellPort.PortId, StringComparison.Ordinal);
                bool found = TryShortestPath(adj, buyPort.Location, sellPort.Location, out double rawDays, out double haz, out int hops);
                if (!found) { rawDays = sameLoop ? 0.5 : 4.0; haz = 0; hops = sameLoop ? 0 : 1; }
                double effDays = Math.Round(Math.Max(0.5, (sameLoop ? 0.5 : rawDays) * hull.TimeFactor), 2);
                int gross = (int)Math.Round(units * (sellPrice - buyPrice));
                int opCost = (int)Math.Round(effDays * hull.DailyCostCr);
                int net = gross - opCost;
                int netDay = (int)Math.Round(net / Math.Max(0.5, effDays));
                int riskAdj = (int)Math.Round(netDay / (1.0 + haz * 0.15));

                rep.Legs.Add(new StudioVoyageLegSummary
                {
                    GoodId = g,
                    GoodLabel = goodLabel.TryGetValue(g, out string gl) ? gl : g,
                    BuyPortId = buyPort.PortId,
                    SellPortId = sellPort.PortId,
                    UnitsLoaded = units,
                    HopCount = hops,
                    EffectiveDays = effDays,
                    CumulativeHazard = Math.Round(haz, 1),
                    GrossProfitCr = gross,
                    OperatingCostCr = opCost,
                    NetProfitCr = net,
                    NetProfitPerDayCr = netDay,
                    RiskAdjustedPerDayCr = riskAdj,
                    IsSamePortLoop = sameLoop,
                });
            }

            rep.Legs.Sort((a, b) =>
            {
                int cmp = b.NetProfitPerDayCr.CompareTo(a.NetProfitPerDayCr);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.GoodId, b.GoodId);
            });

            var pos = new List<int>();
            for (int i = 0; i < rep.Legs.Count; i++)
                if (rep.Legs[i].NetProfitPerDayCr > 0) pos.Add(rep.Legs[i].NetProfitPerDayCr);
            pos.Sort();
            rep.MedianNetPerDayCr = pos.Count > 0 ? pos[pos.Count / 2] : 0;

            for (int i = 0; i < rep.Legs.Count; i++)
            {
                var leg = rep.Legs[i];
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
            }

            return rep;
        }
    }
}
