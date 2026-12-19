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
        public string Kind = "smelt";
        public string Ore = string.Empty;
        public string Into = string.Empty;
        public string WithGood = string.Empty;
        public int WithPerRatio;
        public int RatioOre = 1;
        public int RatioProduct = 1;
        public double YieldPct;
        public double BatchT;
        public double PerIcDayT;
        public double FloorT;
        public double DailyOutputT;
        public double OreUnitCostCr;
        public double WithUnitCostCr;
        public double ProductUnitPriceCr;
        public double MarginPerOutputCr;
        public int DailyProfitCr;
        public bool Profitable;
    }

    public sealed class StudioStorefrontSpreadLine
    {
        public string Good = string.Empty;
        public double? ReferenceCr;
        public double? AskCr;
        public double? BidCr;
        public double StockQty;
        public double IntakeQty;
        public double? SpreadPct;
        public bool Inverted;
        public bool AskWithoutStock;
        public bool UnpricedQuote;
    }

    public sealed class StudioVendorEconomics
    {
        public int VendorIndex;
        public string Org = string.Empty;
        public string Storefront = string.Empty;
        public string Signatory = string.Empty;
        public double OrgCapitalCr;
        public double StockValuationCr;
        public double BidLiabilityCr;
        public int CapitalCoveragePct;
        public int DailyMillProfitCr;
        public int InvertedSpreadCount;
        public int UnstockedAskCount;
        public int UnpricedQuoteCount;
        public readonly List<StudioStorefrontSpreadLine> Spreads = new List<StudioStorefrontSpreadLine>();
        public readonly List<StudioMillMetrics> Mills = new List<StudioMillMetrics>();
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioPortStorefrontEconomicsReport
    {
        public string Venue = string.Empty;
        public double TotalStockValuationCr;
        public double TotalBidLiabilityCr;
        public int TotalDailyMillProfitCr;
        public int TotalUnstockedAsks;
        public int TotalUnpricedQuotes;
        public int TotalWarnings;
        public readonly List<StudioVendorEconomics> Vendors = new List<StudioVendorEconomics>();
        public readonly List<string> SamePortArbitrageGoods = new List<string>();
    }

    public sealed class StudioStorefrontRepairReport
    {
        public int FixedSpreads;
        public int SeededStock;
        public int RepairedPrices;
        public int TotalFixed => FixedSpreads + SeededStock + RepairedPrices;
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
                // Pass 1: port-wide positive asks & bids for cross-vendor arbitrage and mill input resolution
                for (int vIdx = 0; vIdx < vendors.Count; vIdx++)
                {
                    var v = vendors[vIdx];
                    if (!v.IsObject) continue;
                    var aArr = v["asks"].AsArray();
                    if (aArr != null)
                    {
                        for (int i = 0; i < aArr.Count; i++)
                        {
                            if (!aArr[i].IsObject) continue;
                            string g = aArr[i].Str("good", string.Empty);
                            double p = aArr[i].Double("price_major", 0.0);
                            if (!string.IsNullOrEmpty(g) && p > 0.0)
                            {
                                if (!portMinAsk.TryGetValue(g, out double prev) || p < prev) portMinAsk[g] = p;
                            }
                        }
                    }
                    var bArr = v["bids"].AsArray();
                    if (bArr != null)
                    {
                        for (int i = 0; i < bArr.Count; i++)
                        {
                            if (!bArr[i].IsObject) continue;
                            string g = bArr[i].Str("good", string.Empty);
                            double p = bArr[i].Double("price_major", 0.0);
                            if (!string.IsNullOrEmpty(g) && p > 0.0)
                            {
                                if (!portMaxBid.TryGetValue(g, out double prev) || p > prev) portMaxBid[g] = p;
                            }
                        }
                    }
                }

                // Pass 2: per-vendor spreads, stock valuation, capital coverage, and mills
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

                    var unpricedGoods = new HashSet<string>(StringComparer.Ordinal);
                    var askByGood = new Dictionary<string, double>(StringComparer.Ordinal);
                    var aArr = v["asks"].AsArray();
                    if (aArr != null)
                    {
                        for (int i = 0; i < aArr.Count; i++)
                        {
                            if (!aArr[i].IsObject) continue;
                            string g = aArr[i].Str("good", string.Empty);
                            double p = aArr[i].Double("price_major", 0.0);
                            if (string.IsNullOrEmpty(g)) continue;
                            if (p > 0.0)
                            {
                                if (!askByGood.TryGetValue(g, out double prev) || prev <= 0.0 || p < prev)
                                    askByGood[g] = p;
                            }
                            else
                            {
                                if (!askByGood.ContainsKey(g)) askByGood[g] = 0.0;
                                unpricedGoods.Add(g);
                            }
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
                            double p = bArr[i].Double("price_major", 0.0);
                            double intake = Math.Max(0.0, bArr[i].Double("intake", 0.0));
                            if (string.IsNullOrEmpty(g)) continue;
                            if (p > 0.0)
                            {
                                if (!bidByGood.TryGetValue(g, out var prev) || p > prev.price)
                                    bidByGood[g] = (p, intake);
                                else if (p == prev.price)
                                    bidByGood[g] = (p, prev.intake + intake);
                            }
                            else
                            {
                                if (!bidByGood.ContainsKey(g)) bidByGood[g] = (0.0, intake);
                                unpricedGoods.Add(g);
                            }
                        }
                    }

                    var allGoodsList = new List<string>();
                    var seenGoods = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var k in stockQty.Keys) if (seenGoods.Add(k)) allGoodsList.Add(k);
                    foreach (var k in askByGood.Keys) if (seenGoods.Add(k)) allGoodsList.Add(k);
                    foreach (var k in bidByGood.Keys) if (seenGoods.Add(k)) allGoodsList.Add(k);
                    allGoodsList.Sort(StringComparer.Ordinal);

                    var ve = new StudioVendorEconomics
                    {
                        VendorIndex = vIdx,
                        Org = org,
                        Storefront = v.Str("storefront", string.Empty),
                        Signatory = v.Str("signatory", string.Empty),
                        OrgCapitalCr = cap,
                    };

                    for (int gIdx = 0; gIdx < allGoodsList.Count; gIdx++)
                    {
                        string g = allGoodsList[gIdx];
                        bool hasAsk = askByGood.TryGetValue(g, out double askP);
                        bool hasBid = bidByGood.TryGetValue(g, out var bidI);
                        stockQty.TryGetValue(g, out double qty);
                        bool hasRef = refByGood.TryGetValue(g, out double refP);

                        double unitVal = (hasAsk && askP > 0.0) ? askP : (hasRef ? refP : ((hasBid && bidI.price > 0.0) ? bidI.price : 0.0));
                        ve.StockValuationCr += qty * unitVal;
                        if (hasBid && bidI.price > 0.0) ve.BidLiabilityCr += bidI.price * bidI.intake;

                        bool unpriced = unpricedGoods.Contains(g);
                        bool inverted = hasAsk && askP > 0.0 && hasBid && bidI.price > 0.0 && bidI.price >= askP;
                        bool askWithoutStock = hasAsk && qty <= 0.0;
                        double? spreadPct = (hasAsk && askP > 0.0 && hasBid && bidI.price > 0.0)
                            ? (double?)Math.Round(((askP - bidI.price) / askP) * 100.0, 1, MidpointRounding.AwayFromZero)
                            : null;

                        if (unpriced)
                        {
                            ve.UnpricedQuoteCount++;
                            ve.Warnings.Add($"Unpriced quote for '{g}' (price_major <= 0) will not trade until priced.");
                        }
                        if (inverted)
                        {
                            ve.InvertedSpreadCount++;
                            ve.Warnings.Add($"Inverted spread on '{g}' (bid {bidI.price:0.#} >= ask {askP:0.#} cr).");
                        }
                        if (askWithoutStock)
                        {
                            ve.UnstockedAskCount++;
                            ve.Warnings.Add($"Ask listed for '{g}' with 0 stock.");
                        }

                        ve.Spreads.Add(new StudioStorefrontSpreadLine
                        {
                            Good = g,
                            ReferenceCr = hasRef ? (double?)refP : null,
                            AskCr = hasAsk ? (double?)askP : null,
                            BidCr = hasBid ? (double?)bidI.price : null,
                            StockQty = qty,
                            IntakeQty = hasBid ? bidI.intake : 0.0,
                            SpreadPct = spreadPct,
                            Inverted = inverted,
                            AskWithoutStock = askWithoutStock,
                            UnpricedQuote = unpriced,
                        });
                    }

                    double ResolveInputCost(string gid)
                    {
                        if (string.IsNullOrEmpty(gid)) return 0.0;
                        if (bidByGood.TryGetValue(gid, out var ob) && ob.price > 0.0) return ob.price;
                        if (refByGood.TryGetValue(gid, out double rp) && rp > 0.0) return rp;
                        if (askByGood.TryGetValue(gid, out double ap) && ap > 0.0) return ap;
                        if (portMaxBid.TryGetValue(gid, out double pmb) && pmb > 0.0) return pmb;
                        if (portMinAsk.TryGetValue(gid, out double pma) && pma > 0.0) return pma;
                        return 0.0;
                    }

                    double ResolveOutputPrice(string gid)
                    {
                        if (string.IsNullOrEmpty(gid)) return 0.0;
                        if (askByGood.TryGetValue(gid, out double ap) && ap > 0.0) return ap;
                        if (refByGood.TryGetValue(gid, out double rp) && rp > 0.0) return rp;
                        if (bidByGood.TryGetValue(gid, out var ob) && ob.price > 0.0) return ob.price;
                        if (portMinAsk.TryGetValue(gid, out double pma) && pma > 0.0) return pma;
                        if (portMaxBid.TryGetValue(gid, out double pmb) && pmb > 0.0) return pmb;
                        return 0.0;
                    }

                    var mArr = v["mill"].AsArray();
                    if (mArr != null)
                    {
                        for (int i = 0; i < mArr.Count; i++)
                        {
                            var m = mArr[i];
                            if (!m.IsObject) continue;
                            string mKind = m.Str("kind", "smelt");
                            string ore = m.Str("ore", string.Empty);
                            string into = m.Str("into", string.Empty);
                            var ratio = m["ratio"];
                            int rawROre = ratio.IsObject ? ratio.Int("ore", 1) : m.Int("ratio_ore", 1);
                            int rawRProd = ratio.IsObject ? ratio.Int("product", 1) : m.Int("ratio_product", 1);
                            int rOre = Math.Max(1, rawROre);
                            int rProd = Math.Max(1, rawRProd);
                            var withNode = m["with"];
                            string withGood = withNode.IsObject ? withNode.Str("good", string.Empty) : string.Empty;
                            int withPerRatio = !string.IsNullOrEmpty(withGood) ? Math.Max(0, withNode.Int("per_ratio", 1)) : 0;
                            double batchT = Math.Max(0.0, m.Double("batch_t", 0.0));
                            double rawPerDay = m.Double("per_ic_day_t", 0.0);
                            double perDay = Math.Max(0.0, rawPerDay);
                            double floorT = Math.Max(0.0, m.Double("floor_t", 0.0));

                            if (string.IsNullOrWhiteSpace(ore) || string.IsNullOrWhiteSpace(into))
                                ve.Warnings.Add($"Mill ({mKind}) is missing input ore or output product good id.");
                            else if (string.Equals(ore.Trim(), into.Trim(), StringComparison.Ordinal))
                                ve.Warnings.Add($"Mill '{ore} -> {into}' has identical input and output good.");
                            if (rawROre <= 0 || rawRProd <= 0 || rawPerDay <= 0.0)
                                ve.Warnings.Add($"Mill '{ore} -> {into}' requires positive ratio ({rawROre}:{rawRProd}) and per_ic_day_t ({rawPerDay:0.#}).");
                            double outT = Math.Round((perDay * rProd) / rOre, 2, MidpointRounding.AwayFromZero);

                            double oreCost = ResolveInputCost(ore);
                            double withCost = !string.IsNullOrEmpty(withGood) ? ResolveInputCost(withGood) : 0.0;
                            double prodPrice = ResolveOutputPrice(into);
                            double inputPerOut = ((double)rOre / rProd) * oreCost +
                                (!string.IsNullOrEmpty(withGood) && withPerRatio > 0 ? ((double)withPerRatio / rProd) * withCost : 0.0);
                            double margin = Math.Round(prodPrice - inputPerOut, 1, MidpointRounding.AwayFromZero);
                            int dailyProfit = (int)Math.Round(outT * margin, MidpointRounding.AwayFromZero);
                            ve.DailyMillProfitCr += dailyProfit;

                            if (margin < 0)
                            {
                                string inLbl = !string.IsNullOrEmpty(withGood) ? $"{ore} + {withGood}" : ore;
                                ve.Warnings.Add($"Mill {inLbl} -> {into} loses {Math.Abs(margin):0.#} cr per refined unit.");
                            }

                            ve.Mills.Add(new StudioMillMetrics
                            {
                                Kind = mKind,
                                Ore = ore,
                                Into = into,
                                WithGood = withGood,
                                WithPerRatio = withPerRatio,
                                RatioOre = rOre,
                                RatioProduct = rProd,
                                YieldPct = Math.Round((rProd / (double)rOre) * 100.0, 1, MidpointRounding.AwayFromZero),
                                BatchT = batchT,
                                PerIcDayT = perDay,
                                FloorT = floorT,
                                DailyOutputT = outT,
                                OreUnitCostCr = oreCost,
                                WithUnitCostCr = withCost,
                                ProductUnitPriceCr = prodPrice,
                                MarginPerOutputCr = margin,
                                DailyProfitCr = dailyProfit,
                                Profitable = margin >= 0.0,
                            });
                        }
                    }

                    ve.StockValuationCr = Math.Round(ve.StockValuationCr, MidpointRounding.AwayFromZero);
                    ve.BidLiabilityCr = Math.Round(ve.BidLiabilityCr, MidpointRounding.AwayFromZero);
                    if (cap > 0.0 && ve.BidLiabilityCr > cap * 5.0)
                    {
                        ve.Warnings.Add($"Bid intake liability ({ve.BidLiabilityCr:0} cr) exceeds 5x org capital ({cap:0} cr).");
                    }
                    ve.CapitalCoveragePct = ve.BidLiabilityCr > 0
                        ? (int)Math.Min(999, Math.Round((cap / ve.BidLiabilityCr) * 100.0, MidpointRounding.AwayFromZero))
                        : 100;

                    rep.TotalStockValuationCr += ve.StockValuationCr;
                    rep.TotalBidLiabilityCr += ve.BidLiabilityCr;
                    rep.TotalDailyMillProfitCr += ve.DailyMillProfitCr;
                    rep.TotalUnstockedAsks += ve.UnstockedAskCount;
                    rep.TotalUnpricedQuotes += ve.UnpricedQuoteCount;
                    rep.TotalWarnings += ve.Warnings.Count;
                    rep.Vendors.Add(ve);
                }
            }

            foreach (var kv in portMinAsk)
            {
                if (portMaxBid.TryGetValue(kv.Key, out double maxB) && maxB >= kv.Value)
                    rep.SamePortArbitrageGoods.Add(kv.Key);
            }
            rep.SamePortArbitrageGoods.Sort(StringComparer.Ordinal);
            rep.TotalWarnings += rep.SamePortArbitrageGoods.Count;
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
            if (vendors == null) return doc;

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
            var raiseAskFloorGoods = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < vendors.Count; i++)
            {
                var bids = vendors[i]["bids"].AsArray();
                if (bids == null) continue;
                for (int j = 0; j < bids.Count; j++)
                {
                    string g = bids[j].Str("good", string.Empty);
                    double curBid = bids[j].Double("price_major", 0.0);
                    if (minAsk.TryGetValue(g, out double ask) && curBid >= ask)
                    {
                        if (ask <= 1.0)
                        {
                            raiseAskFloorGoods.Add(g);
                            if (Math.Abs(curBid - 1.0) > 1e-6)
                            {
                                bids[j]["price_major"] = JsonNode.FromLong(1L);
                                fixedCount++;
                            }
                        }
                        else
                        {
                            long nextBid = Math.Max(1L, Math.Min((long)Math.Floor(ask) - 1L, (long)Math.Floor(ask * factor)));
                            bids[j]["price_major"] = JsonNode.FromLong(nextBid);
                            fixedCount++;
                        }
                    }
                }
            }
            if (raiseAskFloorGoods.Count > 0)
            {
                for (int i = 0; i < vendors.Count; i++)
                {
                    var asks = vendors[i]["asks"].AsArray();
                    if (asks == null) continue;
                    for (int j = 0; j < asks.Count; j++)
                    {
                        string g = asks[j].Str("good", string.Empty);
                        double p = asks[j].Double("price_major", 0.0);
                        if (raiseAskFloorGoods.Contains(g) && p > 0.0 && p <= 1.0)
                        {
                            asks[j]["price_major"] = JsonNode.FromLong(2L);
                            fixedCount++;
                        }
                    }
                }
            }
            return fixedCount > 0 ? next : doc;
        }

        public static JsonNode RepairPortStorefrontIssues(
            JsonNode doc,
            string portId,
            IReadOnlyList<StudioGoodEntry> goods,
            out StudioStorefrontRepairReport repairReport,
            double targetSpreadPct = 10.0,
            int starterStockQty = 100)
        {
            repairReport = new StudioStorefrontRepairReport();
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(portId)) return doc;
            var next = doc.Clone();
            var portDef = next["entries"][portId]["def"];
            if (!portDef.IsObject) return doc;

            var refByGood = new Dictionary<string, double>(StringComparer.Ordinal);
            if (goods != null)
            {
                for (int i = 0; i < goods.Count; i++)
                    if (goods[i].ReferenceMajor > 0) refByGood[goods[i].Id] = goods[i].ReferenceMajor;
            }

            var vendors = portDef["vendors"].AsArray();
            if (vendors == null) return doc;

            int qtySeed = Math.Max(1, starterStockQty);
            for (int vIdx = 0; vIdx < vendors.Count; vIdx++)
            {
                var v = vendors[vIdx];
                if (!v.IsObject) continue;

                var stockTotals = new Dictionary<string, double>(StringComparer.Ordinal);
                var stockNode = v["stock"];
                var stockArr = stockNode.AsArray();
                if (stockArr != null)
                {
                    for (int i = 0; i < stockArr.Count; i++)
                    {
                        if (!stockArr[i].IsObject) continue;
                        string g = stockArr[i].Str("good", string.Empty);
                        if (string.IsNullOrEmpty(g)) continue;
                        stockTotals.TryGetValue(g, out double cur);
                        stockTotals[g] = cur + Math.Max(0.0, stockArr[i].Double("qty", 0.0));
                    }
                }

                var asks = v["asks"].AsArray();
                if (asks != null)
                {
                    for (int i = 0; i < asks.Count; i++)
                    {
                        if (!asks[i].IsObject) continue;
                        string g = asks[i].Str("good", string.Empty);
                        if (string.IsNullOrEmpty(g)) continue;
                        if (asks[i].Double("price_major", 0.0) <= 0.0)
                        {
                            double refP = refByGood.TryGetValue(g, out double rp) ? rp : 100.0;
                            asks[i]["price_major"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(refP, MidpointRounding.AwayFromZero)));
                            repairReport.RepairedPrices++;
                        }
                        if (!stockTotals.TryGetValue(g, out double qty) || qty <= 0.0)
                        {
                            if (stockArr == null)
                            {
                                var created = JsonNode.NewArray();
                                v["stock"] = created;
                                stockArr = created.AsArray();
                            }
                            var item = JsonNode.NewObject();
                            item["good"] = JsonNode.FromString(g);
                            item["qty"] = JsonNode.FromLong(qtySeed);
                            item["grade"] = JsonNode.FromLong(50);
                            item["issue"] = JsonNode.FromLong(1);
                            stockArr.Add(item);
                            stockTotals[g] = qtySeed;
                            repairReport.SeededStock++;
                        }
                    }
                }

                var bids = v["bids"].AsArray();
                if (bids != null)
                {
                    for (int i = 0; i < bids.Count; i++)
                    {
                        if (!bids[i].IsObject) continue;
                        string g = bids[i].Str("good", string.Empty);
                        if (string.IsNullOrEmpty(g)) continue;
                        if (bids[i].Double("price_major", 0.0) <= 0.0)
                        {
                            double refP = refByGood.TryGetValue(g, out double rp) ? rp : 100.0;
                            bids[i]["price_major"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Floor(refP * 0.9)));
                            repairReport.RepairedPrices++;
                        }
                    }
                }
            }

            next = RepairPortInvertedSpreads(next, portId, targetSpreadPct, out int fixedSpreads);
            repairReport.FixedSpreads = fixedSpreads;
            return repairReport.TotalFixed > 0 ? next : doc;
        }
    }
}
