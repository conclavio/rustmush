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
        public string Kind = "mill";
        public string Ore = string.Empty;
        public string Into = string.Empty;
        /// <summary>The further inputs, joined for a label; <see cref="WithInputs"/> holds each.</summary>
        public string WithGood = string.Empty;
        public List<(string good, int perRatio)> WithInputs = new List<(string good, int perRatio)>();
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
                    // The capital with every raise (PortOrgDef::capital_total, crates/tacsim/src/port/def.rs).
                    double capital = orgs[i].Double("capital_major", 0.0);
                    var raises = orgs[i]["raises"].AsArray();
                    for (int r = 0; raises != null && r < raises.Count; r++)
                        if (raises[r].IsNumber) capital += raises[r].AsDouble();
                    if (!string.IsNullOrEmpty(id)) orgCap[id] = Math.Max(0.0, capital);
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
                            string mKind = m.Str("kind", "mill");
                            string ore = m.Str("ore", string.Empty);
                            string into = m.Str("into", string.Empty);
                            var ratio = m["ratio"];
                            int rawROre = ratio.IsObject ? ratio.Int("ore", 1) : m.Int("ratio_ore", 1);
                            int rawRProd = ratio.IsObject ? ratio.Int("product", 1) : m.Int("ratio_product", 1);
                            int rOre = Math.Max(1, rawROre);
                            int rProd = Math.Max(1, rawRProd);
                            // One further input reads as an object, several as a list (MillDef::with, port/def.rs).
                            var withNodes = m["with"].AsArray() ?? new List<JsonNode> { m["with"] };
                            var withInputs = new List<(string good, int perRatio)>();
                            foreach (var w in withNodes)
                            {
                                string good = w.IsObject ? w.Str("good", string.Empty) : string.Empty;
                                if (!string.IsNullOrEmpty(good)) withInputs.Add((good, Math.Max(0, w.Int("per_ratio", 1))));
                            }
                            string withGood = string.Join(" + ", withInputs.ConvertAll(w => w.good));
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
                            double withCost = 0.0, withPerOut = 0.0;
                            foreach (var w in withInputs)
                            {
                                double unit = ResolveInputCost(w.good);
                                withCost += unit;
                                withPerOut += ((double)w.perRatio / rProd) * unit;
                            }
                            double prodPrice = ResolveOutputPrice(into);
                            double inputPerOut = ((double)rOre / rProd) * oreCost + withPerOut;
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
                                WithInputs = withInputs,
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

        // =========================================================================
        // Storefront Vendor Archetype Presets & 30-Day Solvency Stress-Test (PR 149)
        // =========================================================================

        public sealed class StudioStorefrontVendorPresetMeta
        {
            public string Id = string.Empty;
            public string Label = string.Empty;
            public string OrgName = string.Empty;
            public string Faction = "freeport";
            public long CapitalMajor;
            public string Summary = string.Empty;
        }

        public static readonly StudioStorefrontVendorPresetMeta[] StorefrontVendorPresets = new[]
        {
            new StudioStorefrontVendorPresetMeta
            {
                Id = "water_chandlery",
                Label = "Water Chandlery",
                OrgName = "Water & Propellant Chandlery",
                Faction = "freeport",
                CapitalMajor = 250000L,
                Summary = "Volatiles & propellant asks, ice ore intake, 5:2 ice smelter (+200 cr/day).",
            },
            new StudioStorefrontVendorPresetMeta
            {
                Id = "ore_smelter",
                Label = "Ore Smelter",
                OrgName = "Ore Smelter & Exchange",
                Faction = "freeport",
                CapitalMajor = 400000L,
                Summary = "Metals concentrate asks, metal ore intake, 5:2 ore smelter (+400 cr/day).",
            },
            new StudioStorefrontVendorPresetMeta
            {
                Id = "alloy_foundry",
                Label = "Alloy Foundry",
                OrgName = "Structural Alloy Foundry",
                Faction = "freeport",
                CapitalMajor = 600000L,
                Summary = "Structural alloys & industrial parts asks, metals intake, 2:1 alloy refinery (+600 cr/day).",
            },
            new StudioStorefrontVendorPresetMeta
            {
                Id = "munitions_commissary",
                Label = "Commissary",
                OrgName = "Provisions & Munitions Commissary",
                Faction = "freeport",
                CapitalMajor = 300000L,
                Summary = "Crew provisions & 30mm/105mm ammo asks, industrial parts chandlery intake.",
            },
        };

        /// <summary>Whether a port is a mining site. The loader lets a site have no orgs and no vendors.</summary>
        public static bool IsSitePort(JsonNode portDef) => portDef != null && portDef["site"].IsObject;

        /// <summary>
        /// Why a preset cannot stand at this port, or null: a mining site keeps no vendor, and only the
        /// operator of the port's refinery may run a `refine` mill.
        /// </summary>
        public static string StorefrontPresetBlocker(JsonNode portDef, string presetId)
        {
            if (IsSitePort(portDef)) return "A mining site keeps no vendors.";
            if (presetId != "alloy_foundry") return null;
            string op = portDef["refinery"].Str("operator", string.Empty).Trim();
            if (op.Length == 0) return "A foundry needs the port's refinery, and this port has none.";
            var vendors = portDef["vendors"].AsArray();
            if (vendors != null && vendors.Exists(v => v.Str("org", string.Empty).Trim() == op))
                return $"Only the refinery's operator, {op}, may run a foundry, and they already keep a storefront here.";
            return null;
        }

        private static StudioStorefrontVendorPresetMeta ResolvePreset(string presetId)
        {
            for (int i = 0; i < StorefrontVendorPresets.Length; i++)
            {
                if (string.Equals(StorefrontVendorPresets[i].Id, presetId, StringComparison.Ordinal))
                    return StorefrontVendorPresets[i];
            }
            return StorefrontVendorPresets[0];
        }

        private static string SlugifyPort(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "port";
            var sb = new System.Text.StringBuilder();
            bool prevUnderscore = false;
            string lowered = raw.Trim().ToLowerInvariant();
            for (int i = 0; i < lowered.Length; i++)
            {
                char c = lowered[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
                if (ok)
                {
                    if (c == '_')
                    {
                        if (!prevUnderscore && sb.Length > 0) sb.Append('_');
                        prevUnderscore = true;
                    }
                    else
                    {
                        sb.Append(c);
                        prevUnderscore = false;
                    }
                }
                else
                {
                    if (!prevUnderscore && sb.Length > 0) sb.Append('_');
                    prevUnderscore = true;
                }
            }
            string res = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(res) ? "port" : res;
        }

        private static string AllocateUniqueOrgId(JsonNode portDef, string baseId)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            var orgs = portDef["orgs"].AsArray();
            if (orgs != null)
            {
                for (int i = 0; i < orgs.Count; i++)
                {
                    if (!orgs[i].IsObject) continue;
                    string id = orgs[i].Str("id", string.Empty);
                    if (!string.IsNullOrEmpty(id)) used.Add(id);
                }
            }
            var vendors = portDef["vendors"].AsArray();
            if (vendors != null)
            {
                for (int i = 0; i < vendors.Count; i++)
                {
                    if (!vendors[i].IsObject) continue;
                    string id = vendors[i].Str("org", string.Empty);
                    if (!string.IsNullOrEmpty(id)) used.Add(id);
                }
            }
            if (!used.Contains(baseId)) return baseId;
            int suffix = 2;
            while (used.Contains(baseId + "_" + suffix)) suffix++;
            return baseId + "_" + suffix;
        }

        private static JsonNode MakeStockRow(string good, long qty)
        {
            var row = JsonNode.NewObject();
            row["good"] = JsonNode.FromString(good);
            row["qty"] = JsonNode.FromLong(qty);
            row["grade"] = JsonNode.FromLong(50L);
            row["issue"] = JsonNode.FromLong(1L);
            return row;
        }

        private static JsonNode MakeAskRow(string good, long priceMajor, JsonNode boards)
        {
            var row = JsonNode.NewObject();
            row["good"] = JsonNode.FromString(good);
            row["price_major"] = JsonNode.FromLong(priceMajor);
            row["boards"] = boards.Clone();
            return row;
        }

        private static JsonNode MakeBidRow(string good, long priceMajor, long intake, JsonNode boards, long perIcDay)
        {
            var row = JsonNode.NewObject();
            row["good"] = JsonNode.FromString(good);
            row["price_major"] = JsonNode.FromLong(priceMajor);
            row["intake"] = JsonNode.FromLong(intake);
            row["boards"] = boards.Clone();
            var refresh = JsonNode.NewObject();
            refresh["per_ic_day"] = JsonNode.FromLong(perIcDay);
            refresh["cap"] = JsonNode.FromLong(intake);
            row["refresh"] = refresh;
            return row;
        }

        private static JsonNode MakeMillRow(string ore, string into, long ratioOre, long ratioProduct, long batchT, long perIcDayT)
        {
            var row = JsonNode.NewObject();
            row["ore"] = JsonNode.FromString(ore);
            row["into"] = JsonNode.FromString(into);
            var ratio = JsonNode.NewObject();
            ratio["ore"] = JsonNode.FromLong(ratioOre);
            ratio["product"] = JsonNode.FromLong(ratioProduct);
            row["ratio"] = ratio;
            row["batch_t"] = JsonNode.FromLong(batchT);
            row["per_ic_day_t"] = JsonNode.FromLong(perIcDayT);
            return row;
        }

        /// <summary>
        /// Stamps a storefront vendor, and the org that backs it, onto a copy of a port definition. A
        /// foundry's org is the refinery's operator. The counter and the signatory are objects that the
        /// author picked: the server refuses a vendor that names one nothing creates.
        /// </summary>
        public static JsonNode StampStorefrontVendorPresetDef(
            JsonNode portDef,
            string presetId,
            string portId,
            string storefront,
            string signatory,
            out string createdOrgId)
        {
            createdOrgId = string.Empty;
            if (portDef == null || !portDef.IsObject) return portDef;
            var meta = ResolvePreset(presetId);
            if (StorefrontPresetBlocker(portDef, meta.Id) != null) return portDef;
            var nextDef = portDef.Clone();
            string op = meta.Id == "alloy_foundry" ? nextDef["refinery"].Str("operator", string.Empty).Trim() : string.Empty;
            string orgId = op.Length > 0 ? op : AllocateUniqueOrgId(nextDef, meta.Id);
            createdOrgId = orgId;
            var exchange = JsonNode.NewArray();
            if (nextDef["rooms"].ContainsKey("exchange")) exchange.Add(JsonNode.FromString("exchange"));
            var chandlery = JsonNode.NewArray();
            if (nextDef["rooms"].ContainsKey("chandlery")) chandlery.Add(JsonNode.FromString("chandlery"));
            string portSlug = SlugifyPort(!string.IsNullOrEmpty(portId) ? portId : nextDef.Str("venue", "port"));

            var orgsNode = nextDef["orgs"];
            if (orgsNode.AsArray() == null)
            {
                orgsNode = JsonNode.NewArray();
                nextDef["orgs"] = orgsNode;
            }
            var orgObj = JsonNode.NewObject();
            orgObj["id"] = JsonNode.FromString(orgId);
            orgObj["name"] = JsonNode.FromString(meta.OrgName);
            orgObj["capital_major"] = JsonNode.FromLong(meta.CapitalMajor);
            orgObj["faction"] = JsonNode.FromString(meta.Faction);
            var roles = JsonNode.NewArray();
            roles.AsArray().Add(JsonNode.FromString("acceptor"));
            orgObj["roles"] = roles;
            if (!orgsNode.AsArray().Exists(o => o.Str("id", string.Empty) == orgId)) orgsNode.AsArray().Add(orgObj);

            var vendor = JsonNode.NewObject();
            vendor["org"] = JsonNode.FromString(orgId);
            vendor["storefront"] = JsonNode.FromString(storefront ?? string.Empty);
            // Every vendor of a port names the port's one stock clerk.
            string clerk = nextDef["vendors"].Count > 0 ? nextDef["vendors"][0].Str("agent", string.Empty).Trim() : string.Empty;
            vendor["agent"] = JsonNode.FromString(clerk.Length > 0 ? clerk : $"{portSlug}.clerk");
            vendor["signatory"] = JsonNode.FromString(signatory ?? string.Empty);

            var stock = JsonNode.NewArray();
            var asks = JsonNode.NewArray();
            var bids = JsonNode.NewArray();

            if (string.Equals(meta.Id, "water_chandlery", StringComparison.Ordinal))
            {
                stock.AsArray().Add(MakeStockRow("volatiles", 2400L));
                stock.AsArray().Add(MakeStockRow("propellant", 3000L));
                asks.AsArray().Add(MakeAskRow("volatiles", 100L, exchange));
                asks.AsArray().Add(MakeAskRow("propellant", 40L, exchange));
                bids.AsArray().Add(MakeBidRow("ice_ore", 35L, 240L, exchange, 40L));
                var mills = JsonNode.NewArray();
                mills.AsArray().Add(MakeMillRow("ice_ore", "volatiles", 5L, 2L, 20L, 40L));
                vendor["mill"] = mills;
            }
            else if (string.Equals(meta.Id, "ore_smelter", StringComparison.Ordinal))
            {
                stock.AsArray().Add(MakeStockRow("metals", 2000L));
                asks.AsArray().Add(MakeAskRow("metals", 200L, exchange));
                bids.AsArray().Add(MakeBidRow("metal_ore", 70L, 240L, exchange, 40L));
                var mills = JsonNode.NewArray();
                mills.AsArray().Add(MakeMillRow("metal_ore", "metals", 5L, 2L, 20L, 40L));
                vendor["mill"] = mills;
            }
            else if (string.Equals(meta.Id, "alloy_foundry", StringComparison.Ordinal))
            {
                stock.AsArray().Add(MakeStockRow("structural_alloys", 1200L));
                stock.AsArray().Add(MakeStockRow("industrial_parts", 600L));
                asks.AsArray().Add(MakeAskRow("structural_alloys", 400L, exchange));
                asks.AsArray().Add(MakeAskRow("industrial_parts", 420L, exchange));
                bids.AsArray().Add(MakeBidRow("metals", 180L, 200L, exchange, 30L));
                var mills = JsonNode.NewArray();
                var refine = MakeMillRow("metals", "structural_alloys", 2L, 1L, 10L, 30L);
                refine["kind"] = JsonNode.FromString("refine");
                mills.AsArray().Add(refine);
                vendor["mill"] = mills;
            }
            else
            {
                stock.AsArray().Add(MakeStockRow("provisions", 2600L));
                stock.AsArray().Add(MakeStockRow("ammo_ap_30", 4800L));
                stock.AsArray().Add(MakeStockRow("ammo_he_105", 600L));
                asks.AsArray().Add(MakeAskRow("provisions", 10L, chandlery));
                asks.AsArray().Add(MakeAskRow("ammo_ap_30", 12L, chandlery));
                asks.AsArray().Add(MakeAskRow("ammo_he_105", 150L, chandlery));
                bids.AsArray().Add(MakeBidRow("industrial_parts", 360L, 120L, chandlery, 20L));
            }

            vendor["stock"] = stock;
            vendor["asks"] = asks;
            vendor["bids"] = bids;

            var vendorsNode = nextDef["vendors"];
            if (vendorsNode.AsArray() == null)
            {
                vendorsNode = JsonNode.NewArray();
                nextDef["vendors"] = vendorsNode;
            }
            vendorsNode.AsArray().Add(vendor);
            return nextDef;
        }

        public static JsonNode StampStorefrontVendorPreset(
            JsonNode doc,
            string portId,
            string presetId,
            string storefront,
            string signatory,
            out string createdOrgId)
        {
            createdOrgId = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(portId)) return doc;
            var entry = doc["entries"][portId];
            if (!entry.IsObject || !string.Equals(entry.Str("kind", string.Empty), "port", StringComparison.Ordinal) || !entry["def"].IsObject)
                return doc;
            var nextDef = StampStorefrontVendorPresetDef(entry["def"], presetId, portId, storefront, signatory, out createdOrgId);
            if (string.IsNullOrEmpty(createdOrgId)) return doc;
            var next = doc.Clone();
            next["entries"][portId]["def"] = nextDef;
            return next;
        }

        public sealed class StudioVendorStockout
        {
            public string Good = string.Empty;
            public int StockoutDay;
        }

        public sealed class StudioVendorSolvency
        {
            public int VendorIndex;
            public string Org = string.Empty;
            public long StartingCapitalCr;
            public long ProjectedEndingCapitalCr;
            public long MinCashCr;
            public long NetDailyCashflowCr;
            public int? DaysToInsolvency;
            public string Status = "healthy";
            public readonly List<StudioVendorStockout> StockoutGoods = new List<StudioVendorStockout>();
        }

        public sealed class StudioPortSolvencyReport
        {
            public string Venue = string.Empty;
            public int HorizonDays;
            public int DemandFillPct;
            public int HealthyVendorCount;
            public int StockoutVendorCount;
            public int InsolventVendorCount;
            public long TotalNetDailyCashflowCr;
            public long TotalProjectedEndingCapitalCr;
            public int SolvencyHealthScore = 100;
            public readonly List<StudioVendorSolvency> Vendors = new List<StudioVendorSolvency>();
        }

        private static long RoundAwayFromZero(double val)
        {
            return (long)Math.Round(val, MidpointRounding.AwayFromZero);
        }

        public static StudioPortSolvencyReport SimulatePortSolvencyStress(
            JsonNode portDef,
            IReadOnlyList<StudioGoodEntry> goods = null,
            int horizonDays = 30,
            int demandFillPct = 50)
        {
            int horizon = Math.Max(1, Math.Min(365, horizonDays));
            int fillPct = Math.Max(10, Math.Min(100, demandFillPct));
            var econ = AnalyzePort(portDef, goods);
            var rep = new StudioPortSolvencyReport
            {
                Venue = econ.Venue,
                HorizonDays = horizon,
                DemandFillPct = fillPct,
            };

            var rawVendors = portDef != null && portDef.IsObject ? portDef["vendors"].AsArray() : null;

            for (int vIdx = 0; vIdx < econ.Vendors.Count; vIdx++)
            {
                var v = econ.Vendors[vIdx];
                var refreshByGood = new Dictionary<string, double>(StringComparer.Ordinal);
                if (rawVendors != null && v.VendorIndex >= 0 && v.VendorIndex < rawVendors.Count)
                {
                    var rawV = rawVendors[v.VendorIndex];
                    var bArr = rawV.IsObject ? rawV["bids"].AsArray() : null;
                    if (bArr != null)
                    {
                        for (int i = 0; i < bArr.Count; i++)
                        {
                            if (!bArr[i].IsObject) continue;
                            string g = bArr[i].Str("good", string.Empty);
                            if (string.IsNullOrEmpty(g)) continue;
                            var refNode = bArr[i]["refresh"];
                            double perDay = refNode.IsObject ? Math.Max(0.0, refNode.Double("per_ic_day", 0.0)) : 0.0;
                            if (perDay > 0.0)
                            {
                                refreshByGood.TryGetValue(g, out double prev);
                                refreshByGood[g] = prev + perDay;
                            }
                        }
                    }
                }

                long startingCap = RoundAwayFromZero(v.OrgCapitalCr);
                long cash = startingCap;
                var stock = new Dictionary<string, long>(StringComparer.Ordinal);
                var askPrice = new Dictionary<string, double>(StringComparer.Ordinal);
                var dailyAskQty = new Dictionary<string, long>(StringComparer.Ordinal);
                var bidPrice = new Dictionary<string, double>(StringComparer.Ordinal);
                var dailyBidQty = new Dictionary<string, long>(StringComparer.Ordinal);
                var bidHasRefresh = new Dictionary<string, bool>(StringComparer.Ordinal);
                var remainingBidIntake = new Dictionary<string, long>(StringComparer.Ordinal);

                for (int sIdx = 0; sIdx < v.Spreads.Count; sIdx++)
                {
                    var s = v.Spreads[sIdx];
                    stock[s.Good] = Math.Max(0L, (long)Math.Floor(s.StockQty));
                    if (s.AskCr.HasValue && s.AskCr.Value > 0.0)
                    {
                        askPrice[s.Good] = s.AskCr.Value;
                        long baseAsk = Math.Max(1L, (long)Math.Floor(s.StockQty * 0.05));
                        dailyAskQty[s.Good] = Math.Max(1L, (baseAsk * fillPct + 50L) / 100L);
                    }
                    if (s.BidCr.HasValue && s.BidCr.Value > 0.0 && s.IntakeQty > 0.0)
                    {
                        bidPrice[s.Good] = s.BidCr.Value;
                        refreshByGood.TryGetValue(s.Good, out double explicitRef);
                        bool hasRef = explicitRef > 0.0;
                        bidHasRefresh[s.Good] = hasRef;
                        long baseBid = hasRef
                            ? (long)Math.Floor(explicitRef)
                            : Math.Max(1L, (long)Math.Floor(s.IntakeQty / 6.0));
                        dailyBidQty[s.Good] = Math.Max(1L, (baseBid * fillPct + 50L) / 100L);
                        remainingBidIntake[s.Good] = (long)Math.Floor(s.IntakeQty);
                    }
                }

                var bidGoods = new List<string>(bidPrice.Keys);
                bidGoods.Sort(StringComparer.Ordinal);
                var askGoods = new List<string>(askPrice.Keys);
                askGoods.Sort(StringComparer.Ordinal);
                var stockoutDayByGood = new Dictionary<string, int>(StringComparer.Ordinal);
                int? daysToInsolvency = null;
                long minCashCr = cash;

                for (int day = 1; day <= horizon; day++)
                {
                    // 1. Bid deliveries arrive
                    for (int i = 0; i < bidGoods.Count; i++)
                    {
                        string g = bidGoods[i];
                        long target = dailyBidQty[g];
                        bool hasRef = bidHasRefresh[g];
                        long rem = remainingBidIntake[g];
                        long buyQty = hasRef ? target : Math.Min(target, rem);
                        if (buyQty > 0L)
                        {
                            cash -= RoundAwayFromZero(buyQty * bidPrice[g]);
                            stock.TryGetValue(g, out long cur);
                            stock[g] = cur + buyQty;
                            if (!hasRef) remainingBidIntake[g] = rem - buyQty;
                        }
                    }

                    // 2. Mills refine available ore stock into finished goods
                    for (int i = 0; i < v.Mills.Count; i++)
                    {
                        var m = v.Mills[i];
                        if (string.IsNullOrEmpty(m.Ore) || string.IsNullOrEmpty(m.Into) || m.PerIcDayT <= 0.0) continue;
                        stock.TryGetValue(m.Ore, out long rawOre);
                        long availOre = Math.Max(0L, rawOre);
                        long maxOre = Math.Min((long)Math.Floor(m.PerIcDayT), availOre);
                        long cycles = maxOre / m.RatioOre;
                        foreach (var w in m.WithInputs)
                        {
                            if (w.perRatio <= 0) continue;
                            stock.TryGetValue(w.good, out long rawWith);
                            cycles = Math.Min(cycles, Math.Max(0L, rawWith) / w.perRatio);
                        }
                        if (cycles > 0L)
                        {
                            stock[m.Ore] = availOre - cycles * m.RatioOre;
                            foreach (var w in m.WithInputs)
                            {
                                if (w.perRatio <= 0) continue;
                                stock.TryGetValue(w.good, out long curW);
                                stock[w.good] = curW - cycles * w.perRatio;
                            }
                            stock.TryGetValue(m.Into, out long curOut);
                            stock[m.Into] = curOut + cycles * m.RatioProduct;
                        }
                    }

                    // 3. Ask sales depart
                    for (int i = 0; i < askGoods.Count; i++)
                    {
                        string g = askGoods[i];
                        stock.TryGetValue(g, out long cur);
                        long avail = Math.Max(0L, cur);
                        long target = dailyAskQty[g];
                        long soldQty = Math.Min(avail, target);
                        if (soldQty > 0L)
                        {
                            cash += RoundAwayFromZero(soldQty * askPrice[g]);
                            stock[g] = avail - soldQty;
                        }
                        stock.TryGetValue(g, out long afterQty);
                        if (afterQty <= 0L && !stockoutDayByGood.ContainsKey(g))
                        {
                            stockoutDayByGood[g] = day;
                        }
                    }

                    // 4. Solvency check
                    if (cash < minCashCr) minCashCr = cash;
                    if (cash < 0L && !daysToInsolvency.HasValue)
                    {
                        daysToInsolvency = day;
                    }
                }

                var stockoutList = new List<string>(stockoutDayByGood.Keys);
                stockoutList.Sort(StringComparer.Ordinal);
                long netDaily = RoundAwayFromZero((double)(cash - startingCap) / horizon);
                string status = daysToInsolvency.HasValue
                    ? "insolvent"
                    : stockoutList.Count > 0 ? "stockout" : "healthy";

                if (status == "insolvent") rep.InsolventVendorCount++;
                else if (status == "stockout") rep.StockoutVendorCount++;
                else rep.HealthyVendorCount++;

                rep.TotalNetDailyCashflowCr += netDaily;
                rep.TotalProjectedEndingCapitalCr += cash;

                var vs = new StudioVendorSolvency
                {
                    VendorIndex = v.VendorIndex,
                    Org = v.Org,
                    StartingCapitalCr = startingCap,
                    ProjectedEndingCapitalCr = cash,
                    MinCashCr = minCashCr,
                    NetDailyCashflowCr = netDaily,
                    DaysToInsolvency = daysToInsolvency,
                    Status = status,
                };
                for (int i = 0; i < stockoutList.Count; i++)
                {
                    vs.StockoutGoods.Add(new StudioVendorStockout
                    {
                        Good = stockoutList[i],
                        StockoutDay = stockoutDayByGood[stockoutList[i]],
                    });
                }
                rep.Vendors.Add(vs);
            }

            rep.SolvencyHealthScore = rep.Vendors.Count == 0
                ? 100
                : Math.Max(0, 100 - rep.InsolventVendorCount * 35 - rep.StockoutVendorCount * 15);
            return rep;
        }

        // =========================================================================
        // Advice on a port's storefronts: spreads, mills, stock, backing orgs and solvency
        // =========================================================================

        public sealed class StudioStorefrontReadinessFinding
        {
            public bool IsError;
            public string Code = string.Empty;
            public string VendorOrg = string.Empty;
            public string Good = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioPortStorefrontReadinessReport
        {
            public StudioPortStorefrontEconomicsReport Economics = new StudioPortStorefrontEconomicsReport();
            public StudioPortSolvencyReport Solvency = new StudioPortSolvencyReport();
            public string Venue = "Port";
            public int VendorCount;
            public int ArbitrageLoopCount;
            public int UnpricedQuoteCount;
            public int UnstockedAskCount;
            public int InvalidMillCount;
            public int UnprofitableMillCount;
            public int OrphanOrgCount;
            public int InsolventVendorCount;
            public int StockoutVendorCount;
            public int TotalErrors;
            public int TotalWarnings;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public readonly List<StudioStorefrontReadinessFinding> Findings = new List<StudioStorefrontReadinessFinding>();
            public string NextPriorityAction = string.Empty;
        }

        private static string GradeFromStorefrontScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        public static StudioPortStorefrontReadinessReport AnalyzePortReadiness(
            JsonNode portDef,
            IReadOnlyList<StudioGoodEntry> goods = null,
            int horizonDays = 30,
            int demandFillPct = 50)
        {
            var economics = AnalyzePort(portDef, goods);
            var solvency = SimulatePortSolvencyStress(portDef, goods, horizonDays, demandFillPct);
            var rep = new StudioPortStorefrontReadinessReport
            {
                Economics = economics,
                Solvency = solvency,
                Venue = economics.Venue,
                VendorCount = economics.Vendors.Count,
                ArbitrageLoopCount = economics.SamePortArbitrageGoods.Count,
                UnpricedQuoteCount = economics.TotalUnpricedQuotes,
                UnstockedAskCount = economics.TotalUnstockedAsks,
                InsolventVendorCount = solvency.InsolventVendorCount,
                StockoutVendorCount = solvency.StockoutVendorCount,
            };

            var declaredOrgs = new HashSet<string>(StringComparer.Ordinal);
            var rawOrgs = portDef != null && portDef.IsObject ? portDef["orgs"].AsArray() : null;
            if (rawOrgs != null)
            {
                for (int i = 0; i < rawOrgs.Count; i++)
                {
                    if (!rawOrgs[i].IsObject) continue;
                    string id = rawOrgs[i].Str("id", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(id)) declaredOrgs.Add(id);
                }
            }

            // The loader refuses a vendor at a mining site, so a site without one lacks nothing.
            if (economics.Vendors.Count == 0 && !IsSitePort(portDef))
            {
                rep.Findings.Add(new StudioStorefrontReadinessFinding
                {
                    IsError = true,
                    Code = "EMPTY_STOREFRONT_PORT",
                    Message = $"Port \"{economics.Venue}\" has no storefront.",
                });
            }

            for (int i = 0; i < economics.SamePortArbitrageGoods.Count; i++)
            {
                string g = economics.SamePortArbitrageGoods[i];
                rep.Findings.Add(new StudioStorefrontReadinessFinding
                {
                    IsError = true,
                    Code = "SAME_PORT_ARBITRAGE",
                    Good = g,
                    Message = $"Same-port bid/ask arbitrage loop detected on \"{g}\".",
                });
            }

            var rawVendors = portDef != null && portDef.IsObject ? portDef["vendors"].AsArray() : null;
            for (int vi = 0; vi < economics.Vendors.Count; vi++)
            {
                var v = economics.Vendors[vi];
                if (string.IsNullOrEmpty(v.Org) || !declaredOrgs.Contains(v.Org))
                {
                    rep.OrphanOrgCount++;
                    rep.Findings.Add(new StudioStorefrontReadinessFinding
                    {
                        IsError = true,
                        Code = "ORPHAN_VENDOR_ORG",
                        VendorOrg = v.Org,
                        Message = $"Vendor org \"{v.Org}\" is missing from port orgs table.",
                    });
                }

                for (int si = 0; si < v.Spreads.Count; si++)
                {
                    var sp = v.Spreads[si];
                    if (sp.UnpricedQuote)
                    {
                        rep.Findings.Add(new StudioStorefrontReadinessFinding
                        {
                            IsError = true,
                            Code = "UNPRICED_QUOTE",
                            VendorOrg = v.Org,
                            Good = sp.Good,
                            Message = $"Vendor \"{v.Org}\" has unpriced quote (<= 0 cr) on \"{sp.Good}\".",
                        });
                    }
                    if (sp.AskWithoutStock)
                    {
                        rep.Findings.Add(new StudioStorefrontReadinessFinding
                        {
                            IsError = false,
                            Code = "UNSTOCKED_ASK",
                            VendorOrg = v.Org,
                            Good = sp.Good,
                            Message = $"Vendor \"{v.Org}\" lists ask for \"{sp.Good}\" with 0 stock.",
                        });
                    }
                }

                var rawV = rawVendors != null && v.VendorIndex >= 0 && v.VendorIndex < rawVendors.Count
                    ? rawVendors[v.VendorIndex]
                    : null;
                var rawMills = rawV != null && rawV.IsObject ? rawV["mill"].AsArray() : null;
                if (rawMills != null)
                {
                    int mIdx = 0;
                    for (int mi = 0; mi < rawMills.Count; mi++)
                    {
                        var m = rawMills[mi];
                        if (!m.IsObject) continue;
                        var metrics = mIdx < v.Mills.Count ? v.Mills[mIdx] : null;
                        mIdx++;
                        string ore = m.Str("ore", string.Empty).Trim();
                        string into = m.Str("into", string.Empty).Trim();
                        var ratio = m["ratio"];
                        double rawOre = ratio.IsObject && ratio.ContainsKey("ore") ? ratio.Double("ore", 1.0) : m.Double("ratio_ore", 1.0);
                        double rawProd = ratio.IsObject && ratio.ContainsKey("product") ? ratio.Double("product", 1.0) : m.Double("ratio_product", 1.0);
                        double rawPerDay = m.Double("per_ic_day_t", 0.0);

                        bool millInvalid = false;
                        if (string.IsNullOrEmpty(ore) || string.IsNullOrEmpty(into) || ore == into)
                        {
                            rep.InvalidMillCount++;
                            millInvalid = true;
                            rep.Findings.Add(new StudioStorefrontReadinessFinding
                            {
                                IsError = true,
                                Code = "INVALID_MILL_SCHEMA",
                                VendorOrg = v.Org,
                                Good = !string.IsNullOrEmpty(into) ? into : ore,
                                Message = $"Vendor \"{v.Org}\" mill has missing or identical ore/output (\"{ore}\" -> \"{into}\").",
                            });
                        }
                        if (rawOre <= 0.0 || rawProd <= 0.0 || rawPerDay <= 0.0)
                        {
                            rep.InvalidMillCount++;
                            millInvalid = true;
                            rep.Findings.Add(new StudioStorefrontReadinessFinding
                            {
                                IsError = true,
                                Code = "INVALID_MILL_BOUNDS",
                                VendorOrg = v.Org,
                                Good = !string.IsNullOrEmpty(into) ? into : ore,
                                Message = $"Vendor \"{v.Org}\" mill requires positive ratio and per_ic_day_t.",
                            });
                        }
                        if (!millInvalid && metrics != null && !metrics.Profitable)
                        {
                            rep.UnprofitableMillCount++;
                            rep.Findings.Add(new StudioStorefrontReadinessFinding
                            {
                                IsError = false,
                                Code = "UNPROFITABLE_MILL",
                                VendorOrg = v.Org,
                                Good = metrics.Into,
                                Message = $"Vendor \"{v.Org}\" mill {metrics.Ore} -> {metrics.Into} loses {Math.Abs(metrics.MarginPerOutputCr):0.#} cr/unit.",
                            });
                        }
                    }
                }

                if (v.BidLiabilityCr > 0.0 && (v.OrgCapitalCr <= 0.0 || v.BidLiabilityCr > v.OrgCapitalCr * 5.0))
                {
                    rep.Findings.Add(new StudioStorefrontReadinessFinding
                    {
                        IsError = false,
                        Code = "EXCESS_BID_LIABILITY",
                        VendorOrg = v.Org,
                        Message = $"Vendor \"{v.Org}\" bid liability ({v.BidLiabilityCr:0} cr) exceeds 5x org capital ({v.OrgCapitalCr:0} cr).",
                    });
                }
            }

            for (int i = 0; i < solvency.Vendors.Count; i++)
            {
                var vs = solvency.Vendors[i];
                if (vs.DaysToInsolvency.HasValue)
                {
                    rep.Findings.Add(new StudioStorefrontReadinessFinding
                    {
                        IsError = true,
                        Code = "VENDOR_INSOLVENT",
                        VendorOrg = vs.Org,
                        Message = $"Vendor \"{vs.Org}\" becomes insolvent on day {vs.DaysToInsolvency.Value} under {solvency.DemandFillPct}% traffic.",
                    });
                }
                else if (vs.StockoutGoods.Count > 0)
                {
                    rep.Findings.Add(new StudioStorefrontReadinessFinding
                    {
                        IsError = false,
                        Code = "VENDOR_STOCKOUT",
                        VendorOrg = vs.Org,
                        Good = vs.StockoutGoods[0].Good,
                        Message = $"Vendor \"{vs.Org}\" stocks out on {vs.StockoutGoods.Count} good(s) during {solvency.HorizonDays}d stress.",
                    });
                }
            }

            int errs = 0;
            int warns = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].IsError) errs++;
                else warns++;
            }
            rep.TotalErrors = errs;
            rep.TotalWarnings = warns;
            rep.ReadinessScore = Math.Max(0, 100 - errs * 15 - warns * 6);
            rep.Grade = GradeFromStorefrontScore(rep.ReadinessScore);
            rep.ReadyForRelease = errs == 0 && rep.ReadinessScore >= 80;
            var first = rep.Findings.Find(f => f.IsError) ?? (rep.Findings.Count > 0 ? rep.Findings[0] : null);
            rep.NextPriorityAction = first != null ? first.Message : "This advice finds nothing to look at in the storefronts.";

            return rep;
        }

    }
}
