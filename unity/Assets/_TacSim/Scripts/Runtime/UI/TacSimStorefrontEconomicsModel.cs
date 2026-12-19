// Pure C# parity Station Storefront Economics, Bid/Ask Spread Exploit Guard,
// Capital Coverage, and Ore Mill Daily Profit Analyzer
// (parity with web storefront-economics.ts, Content Studio PR 33).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioMillMetrics
    {
        public string Ore = string.Empty;
        public string Into = string.Empty;
        public int RatioOre = 1;
        public int RatioProduct = 1;
        public double YieldPct;
        public double DailyOutputT;
        public double MarginPerOutputCr;
        public int DailyProfitCr;
        public bool Profitable;
    }

    public sealed class StudioVendorEconomics
    {
        public int VendorIndex;
        public string Org = string.Empty;
        public double OrgCapitalCr;
        public double StockValuationCr;
        public double BidLiabilityCr;
        public int CapitalCoveragePct;
        public int DailyMillProfitCr;
        public int InvertedSpreadCount;
        public readonly List<StudioMillMetrics> Mills = new List<StudioMillMetrics>();
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioPortStorefrontEconomicsReport
    {
        public string Venue = string.Empty;
        public double TotalStockValuationCr;
        public double TotalBidLiabilityCr;
        public int TotalDailyMillProfitCr;
        public readonly List<StudioVendorEconomics> Vendors = new List<StudioVendorEconomics>();
        public readonly List<string> SamePortArbitrageGoods = new List<string>();
    }

    public static class TacSimStorefrontEconomicsModel
    {
        public static StudioPortStorefrontEconomicsReport AnalyzePort(
            JsonNode portDef,
            IReadOnlyList<StudioGoodEntry> goods = null)
        {
            var rep = new StudioPortStorefrontEconomicsReport();
            if (portDef == null || !portDef.IsObject) return rep;
            rep.Venue = portDef.Str("venue", "Port");

            var refByGood = new Dictionary<string, double>(StringComparer.Ordinal);
            if (goods != null)
            {
                for (int i = 0; i < goods.Count; i++)
                    if (goods[i].ReferenceMajor > 0) refByGood[goods[i].Id] = goods[i].ReferenceMajor;
            }

            var orgCap = new Dictionary<string, double>(StringComparer.Ordinal);
            var orgs = portDef["orgs"].AsArray();
            if (orgs != null)
            {
                for (int i = 0; i < orgs.Count; i++)
                {
                    if (!orgs[i].IsObject) continue;
                    string id = orgs[i].Str("id", string.Empty);
                    if (!string.IsNullOrEmpty(id)) orgCap[id] = Math.Max(0.0, orgs[i].Double("capital_major", 0.0));
                }
            }

            var portMinAsk = new Dictionary<string, double>(StringComparer.Ordinal);
            var portMaxBid = new Dictionary<string, double>(StringComparer.Ordinal);

            var vendors = portDef["vendors"].AsArray();
            if (vendors != null)
            {
                for (int vIdx = 0; vIdx < vendors.Count; vIdx++)
                {
                    var v = vendors[vIdx];
                    if (!v.IsObject) continue;
                    string org = v.Str("org", "vendor_" + (vIdx + 1));
                    orgCap.TryGetValue(org, out double cap);

                    var stockQty = new Dictionary<string, double>(StringComparer.Ordinal);
                    var stArr = v["stock"].AsArray();
                    if (stArr != null)
                    {
                        for (int i = 0; i < stArr.Count; i++)
                        {
                            if (!stArr[i].IsObject) continue;
                            string g = stArr[i].Str("good", string.Empty);
                            if (string.IsNullOrEmpty(g)) continue;
                            stockQty.TryGetValue(g, out double cur);
                            stockQty[g] = cur + Math.Max(0.0, stArr[i].Double("qty", 0.0));
                        }
                    }

                    var askByGood = new Dictionary<string, double>(StringComparer.Ordinal);
                    var aArr = v["asks"].AsArray();
                    if (aArr != null)
                    {
                        for (int i = 0; i < aArr.Count; i++)
                        {
                            if (!aArr[i].IsObject) continue;
                            string g = aArr[i].Str("good", string.Empty);
                            double p = Math.Max(0.0, aArr[i].Double("price_major", 0.0));
                            if (string.IsNullOrEmpty(g)) continue;
                            askByGood[g] = p;
                            if (!portMinAsk.TryGetValue(g, out double prev) || p < prev) portMinAsk[g] = p;
                        }
                    }

                    var bidByGood = new Dictionary<string, (double price, double intake)>(StringComparer.Ordinal);
                    var bArr = v["bids"].AsArray();
                    if (bArr != null)
                    {
                        for (int i = 0; i < bArr.Count; i++)
                        {
                            if (!bArr[i].IsObject) continue;
                            string g = bArr[i].Str("good", string.Empty);
                            double p = Math.Max(0.0, bArr[i].Double("price_major", 0.0));
                            double intake = Math.Max(0.0, bArr[i].Double("intake", 0.0));
                            if (string.IsNullOrEmpty(g)) continue;
                            bidByGood[g] = (p, intake);
                            if (!portMaxBid.TryGetValue(g, out double prev) || p > prev) portMaxBid[g] = p;
                        }
                    }

                    var allGoods = new HashSet<string>(stockQty.Keys, StringComparer.Ordinal);
                    foreach (var k in askByGood.Keys) allGoods.Add(k);
                    foreach (var k in bidByGood.Keys) allGoods.Add(k);

                    var ve = new StudioVendorEconomics
                    {
                        VendorIndex = vIdx,
                        Org = org,
                        OrgCapitalCr = cap,
                    };

                    foreach (string g in allGoods)
                    {
                        bool hasAsk = askByGood.TryGetValue(g, out double askP);
                        bool hasBid = bidByGood.TryGetValue(g, out var bidI);
                        stockQty.TryGetValue(g, out double qty);
                        refByGood.TryGetValue(g, out double refP);

                        double unitVal = hasAsk ? askP : (refP > 0 ? refP : (hasBid ? bidI.price : 0.0));
                        ve.StockValuationCr += qty * unitVal;
                        if (hasBid) ve.BidLiabilityCr += bidI.price * bidI.intake;

                        if (hasAsk && hasBid && bidI.price >= askP)
                        {
                            ve.InvertedSpreadCount++;
                            ve.Warnings.Add($"Inverted spread on '{g}' (bid {bidI.price:0.#} >= ask {askP:0.#} cr).");
                        }
                        if (hasAsk && qty <= 0.0)
                            ve.Warnings.Add($"Ask listed for '{g}' with 0 stock.");
                    }

                    var mArr = v["mill"].AsArray();
                    if (mArr != null)
                    {
                        for (int i = 0; i < mArr.Count; i++)
                        {
                            var m = mArr[i];
                            if (!m.IsObject) continue;
                            string ore = m.Str("ore", string.Empty);
                            string into = m.Str("into", string.Empty);
                            var ratio = m["ratio"];
                            int rOre = Math.Max(1, ratio.IsObject ? ratio.Int("ore", 1) : m.Int("ratio_ore", 1));
                            int rProd = Math.Max(1, ratio.IsObject ? ratio.Int("product", 1) : m.Int("ratio_product", 1));
                            double perDay = Math.Max(0.0, m.Double("per_ic_day_t", 0.0));
                            double outT = Math.Round((perDay * rProd) / rOre, 2);

                            double oreCost = bidByGood.TryGetValue(ore, out var ob) ? ob.price : (refByGood.TryGetValue(ore, out double orp) ? orp : 0.0);
                            double prodPrice = askByGood.TryGetValue(into, out double pa) ? pa : (refByGood.TryGetValue(into, out double prp) ? prp : 0.0);
                            double margin = Math.Round(prodPrice - ((double)rOre / rProd) * oreCost, 1);
                            int dailyProfit = (int)Math.Round(outT * margin);
                            ve.DailyMillProfitCr += dailyProfit;

                            if (margin < 0)
                                ve.Warnings.Add($"Mill {ore} -> {into} loses {Math.Abs(margin):0.#} cr per refined unit.");

                            ve.Mills.Add(new StudioMillMetrics
                            {
                                Ore = ore,
                                Into = into,
                                RatioOre = rOre,
                                RatioProduct = rProd,
                                YieldPct = Math.Round((rProd / (double)rOre) * 100.0, 1),
                                DailyOutputT = outT,
                                MarginPerOutputCr = margin,
                                DailyProfitCr = dailyProfit,
                                Profitable = margin >= 0.0,
                            });
                        }
                    }

                    ve.StockValuationCr = Math.Round(ve.StockValuationCr);
                    ve.BidLiabilityCr = Math.Round(ve.BidLiabilityCr);
                    ve.CapitalCoveragePct = ve.BidLiabilityCr > 0
                        ? (int)Math.Min(999, Math.Round((cap / ve.BidLiabilityCr) * 100.0))
                        : 100;

                    rep.TotalStockValuationCr += ve.StockValuationCr;
                    rep.TotalBidLiabilityCr += ve.BidLiabilityCr;
                    rep.TotalDailyMillProfitCr += ve.DailyMillProfitCr;
                    rep.Vendors.Add(ve);
                }
            }

            foreach (var kv in portMinAsk)
            {
                if (portMaxBid.TryGetValue(kv.Key, out double maxB) && maxB >= kv.Value)
                    rep.SamePortArbitrageGoods.Add(kv.Key);
            }
            rep.SamePortArbitrageGoods.Sort(StringComparer.Ordinal);
            return rep;
        }

        public static JsonNode RepairPortInvertedSpreads(JsonNode doc, string portId, double targetSpreadPct, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(portId)) return doc;
            var next = doc.Clone();
            var portDef = next["entries"][portId]["def"];
            if (!portDef.IsObject) return doc;

            var vendors = portDef["vendors"].AsArray();
            if (vendors == null) return next;

            var minAsk = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < vendors.Count; i++)
            {
                var asks = vendors[i]["asks"].AsArray();
                if (asks == null) continue;
                for (int j = 0; j < asks.Count; j++)
                {
                    string g = asks[j].Str("good", string.Empty);
                    double p = asks[j].Double("price_major", 0.0);
                    if (!string.IsNullOrEmpty(g) && p > 0 && (!minAsk.TryGetValue(g, out double prev) || p < prev))
                        minAsk[g] = p;
                }
            }

            double factor = Math.Max(0.5, Math.Min(0.98, 1.0 - targetSpreadPct / 100.0));
            for (int i = 0; i < vendors.Count; i++)
            {
                var bids = vendors[i]["bids"].AsArray();
                if (bids == null) continue;
                for (int j = 0; j < bids.Count; j++)
                {
                    string g = bids[j].Str("good", string.Empty);
                    if (minAsk.TryGetValue(g, out double ask) && bids[j].Double("price_major", 0.0) >= ask)
                    {
                        bids[j]["price_major"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Floor(ask * factor)));
                        fixedCount++;
                    }
                }
            }
            return next;
        }
    }
}
