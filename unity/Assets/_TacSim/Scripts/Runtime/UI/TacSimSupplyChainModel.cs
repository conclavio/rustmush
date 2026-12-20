using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public enum StudioCommodityTier
    {
        Raw = 0,
        Intermediate = 1,
        Finished = 2
    }

    public sealed class StudioSupplyCommodityNode
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public StudioCommodityTier Tier = StudioCommodityTier.Raw;
        public double? ReferenceCr;
        public readonly List<string> ProducedBy = new List<string>();
        public readonly List<string> ConsumedBy = new List<string>();
    }

    public sealed class StudioSupplyRecipeFlowItem
    {
        public string Commodity = string.Empty;
        public double Units;
    }

    public sealed class StudioSupplyRecipeNode
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public int WorkUnits = 1;
        public double InputCostCr;
        public double OutputValueCr;
        public double GrossMarginCr;
        public double MarginPct;
        public bool Underwater;
        public readonly List<StudioSupplyRecipeFlowItem> Inputs = new List<StudioSupplyRecipeFlowItem>();
        public readonly List<StudioSupplyRecipeFlowItem> Outputs = new List<StudioSupplyRecipeFlowItem>();
    }

    public sealed class StudioSupplyChainGraph
    {
        public readonly List<StudioSupplyCommodityNode> Commodities = new List<StudioSupplyCommodityNode>();
        public readonly List<StudioSupplyRecipeNode> Recipes = new List<StudioSupplyRecipeNode>();
        public readonly List<string> UnderwaterRecipeIds = new List<string>();
        public readonly List<string> UnpricedCommodities = new List<string>();
        public string BestMarginRecipeId = string.Empty;
        public double AverageMarginPct;
        public int EdgeCount;
    }

    /// <summary>
    /// Pure C# parity Commodity Supply-Chain Flow DAG analyzer for `industry/recipes-v2.json`
    /// and `industry/hulls-v2.json` (mirrors `web/src/lib/content/supply-chain-graph.ts`).
    /// </summary>
    public static class TacSimSupplyChainModel
    {
        public static StudioSupplyChainGraph Build(JsonNode doc, IReadOnlyList<StudioGoodEntry> goodsCatalog)
        {
            var graph = new StudioSupplyChainGraph();
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return graph;

            var goodLookup = new Dictionary<string, StudioGoodEntry>(StringComparer.Ordinal);
            if (goodsCatalog != null)
            {
                for (int i = 0; i < goodsCatalog.Count; i++)
                    goodLookup[goodsCatalog[i].Id] = goodsCatalog[i];
            }

            bool IsKitCommodity(string cid)
            {
                if (cid.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal)) return true;
                return goodLookup.TryGetValue(cid, out var meta) &&
                       string.Equals(meta.GoodClass, "kit", StringComparison.Ordinal);
            }

            var commMap = new Dictionary<string, StudioSupplyCommodityNode>(StringComparer.Ordinal);
            var unpricedSet = new HashSet<string>(StringComparer.Ordinal);

            StudioSupplyCommodityNode EnsureCommodity(string cid)
            {
                if (!commMap.TryGetValue(cid, out var node))
                {
                    goodLookup.TryGetValue(cid, out var meta);
                    node = new StudioSupplyCommodityNode
                    {
                        Id = cid,
                        Label = meta != null && !string.IsNullOrEmpty(meta.Label) ? meta.Label : cid,
                        ReferenceCr = meta != null ? (double?)meta.ReferenceMajor : null,
                    };
                    commMap[cid] = node;
                }
                return node;
            }

            var entriesObj = doc["entries"].AsObject();

            foreach (var kv in entriesObj)
            {
                var entry = kv.Value;
                if (!entry.IsObject || !string.Equals(entry.Str("kind", string.Empty), "recipe", StringComparison.Ordinal))
                    continue;
                var def = entry["def"];
                if (!def.IsObject) continue;

                var econ = TacSimComponentStudioModel.ComputeRecipeEconomics(def, goodsCatalog);
                for (int i = 0; i < econ.UnknownCommodities.Count; i++)
                {
                    string u = econ.UnknownCommodities[i];
                    if (!IsKitCommodity(u))
                        unpricedSet.Add(u);
                }

                bool outputsKit = false;
                for (int i = 0; i < econ.Outputs.Count; i++)
                {
                    if (IsKitCommodity(econ.Outputs[i].Commodity))
                    {
                        outputsKit = true;
                        break;
                    }
                }
                bool pricedBoth = !outputsKit && econ.InputCostCr > 0.0 && econ.OutputValueCr > 0.0;
                bool underwater = pricedBoth && econ.GrossMarginCr < 0.0;
                if (underwater)
                    graph.UnderwaterRecipeIds.Add(kv.Key);

                var recNode = new StudioSupplyRecipeNode
                {
                    Id = kv.Key,
                    Label = def.Str("label", kv.Key),
                    WorkUnits = econ.WorkUnits,
                    InputCostCr = econ.InputCostCr,
                    OutputValueCr = econ.OutputValueCr,
                    GrossMarginCr = econ.GrossMarginCr,
                    MarginPct = econ.MarginPct,
                    Underwater = underwater,
                };
                for (int i = 0; i < econ.Inputs.Count; i++)
                {
                    var cn = EnsureCommodity(econ.Inputs[i].Commodity);
                    if (!cn.ConsumedBy.Contains(kv.Key)) cn.ConsumedBy.Add(kv.Key);
                    recNode.Inputs.Add(new StudioSupplyRecipeFlowItem { Commodity = econ.Inputs[i].Commodity, Units = econ.Inputs[i].Units });
                    graph.EdgeCount++;
                }
                for (int i = 0; i < econ.Outputs.Count; i++)
                {
                    var cn = EnsureCommodity(econ.Outputs[i].Commodity);
                    if (!cn.ProducedBy.Contains(kv.Key)) cn.ProducedBy.Add(kv.Key);
                    recNode.Outputs.Add(new StudioSupplyRecipeFlowItem { Commodity = econ.Outputs[i].Commodity, Units = econ.Outputs[i].Units });
                    graph.EdgeCount++;
                }

                graph.Recipes.Add(recNode);
            }

            var rawNodes = new List<StudioSupplyCommodityNode>();
            var finishedNodes = new List<StudioSupplyCommodityNode>();
            foreach (var node in commMap.Values)
            {
                bool isHull = node.Id.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal);
                if (node.ProducedBy.Count > 0 && node.ConsumedBy.Count > 0 && !isHull)
                {
                    node.Tier = StudioCommodityTier.Intermediate;
                    rawNodes.Add(node);
                }
                else if (node.ProducedBy.Count > 0 || isHull)
                {
                    node.Tier = StudioCommodityTier.Finished;
                    finishedNodes.Add(node);
                }
                else
                {
                    node.Tier = StudioCommodityTier.Raw;
                    rawNodes.Add(node);
                }
            }

            rawNodes.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            finishedNodes.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            graph.Commodities.AddRange(rawNodes);
            graph.Commodities.AddRange(finishedNodes);
            graph.Recipes.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            graph.UnderwaterRecipeIds.Sort(StringComparer.Ordinal);

            double marginSum = 0.0;
            int pricedCount = 0;
            double bestMargin = double.NegativeInfinity;
            for (int i = 0; i < graph.Recipes.Count; i++)
            {
                var rec = graph.Recipes[i];
                bool outputsKit = false;
                for (int o = 0; o < rec.Outputs.Count; o++)
                {
                    if (IsKitCommodity(rec.Outputs[o].Commodity))
                    {
                        outputsKit = true;
                        break;
                    }
                }
                if (!outputsKit && rec.InputCostCr > 0.0 && rec.OutputValueCr > 0.0)
                {
                    marginSum += rec.MarginPct;
                    pricedCount++;
                    if (rec.MarginPct > bestMargin)
                    {
                        bestMargin = rec.MarginPct;
                        graph.BestMarginRecipeId = rec.Id;
                    }
                }
            }

            graph.UnpricedCommodities.AddRange(unpricedSet);
            graph.UnpricedCommodities.Sort(StringComparer.Ordinal);
            graph.AverageMarginPct = pricedCount > 0 ? Math.Round(marginSum / pricedCount, 1, MidpointRounding.AwayFromZero) : 0.0;
            return graph;
        }

        private static double Round1Away(double v) => Math.Round(v, 1, MidpointRounding.AwayFromZero);
        private static double Round2Away(double v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        public static StudioSupplyChainBomReport ExpandBom(
            StudioSupplyChainGraph graph,
            string targetCommodity,
            double targetUnits = 1.0)
        {
            double safeUnits = Math.Max(0.01, targetUnits);
            var report = new StudioSupplyChainBomReport
            {
                TargetCommodity = targetCommodity ?? string.Empty,
                TargetUnits = safeUnits,
            };
            if (graph == null || string.IsNullOrEmpty(report.TargetCommodity)) return report;

            var priceByComm = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < graph.Commodities.Count; i++)
            {
                var c = graph.Commodities[i];
                if (c.ReferenceCr.HasValue) priceByComm[c.Id] = c.ReferenceCr.Value;
            }

            var sortedRecipes = new List<StudioSupplyRecipeNode>(graph.Recipes);
            sortedRecipes.Sort((a, b) =>
            {
                int cmp = b.MarginPct.CompareTo(a.MarginPct);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Id, b.Id);
            });

            var bestProducer = new Dictionary<string, (StudioSupplyRecipeNode Recipe, double OutUnits)>(StringComparer.Ordinal);
            for (int i = 0; i < sortedRecipes.Count; i++)
            {
                var rec = sortedRecipes[i];
                for (int o = 0; o < rec.Outputs.Count; o++)
                {
                    var ol = rec.Outputs[o];
                    if (ol.Units <= 0.0) continue;
                    if (!bestProducer.ContainsKey(ol.Commodity))
                        bestProducer[ol.Commodity] = (rec, ol.Units);
                }
            }

            var rawUnits = new Dictionary<string, double>(StringComparer.Ordinal);
            var stepBatches = new Dictionary<string, double>(StringComparer.Ordinal);
            var stepWork = new Dictionary<string, double>(StringComparer.Ordinal);
            int maxDepth = 0;

            void Expand(string comm, double qty, int depth, HashSet<string> stack)
            {
                if (!bestProducer.TryGetValue(comm, out var prod) || stack.Contains(comm))
                {
                    if (bestProducer.ContainsKey(comm) && stack.Contains(comm)) report.HasCycle = true;
                    rawUnits[comm] = (rawUnits.TryGetValue(comm, out double prev) ? prev : 0.0) + qty;
                    return;
                }
                int nextDepth = depth + 1;
                if (nextDepth > maxDepth) maxDepth = nextDepth;
                double batches = qty / prod.OutUnits;
                double work = batches * Math.Max(0, prod.Recipe.WorkUnits);
                stepBatches[prod.Recipe.Id] = (stepBatches.TryGetValue(prod.Recipe.Id, out double pb) ? pb : 0.0) + batches;
                stepWork[prod.Recipe.Id] = (stepWork.TryGetValue(prod.Recipe.Id, out double pw) ? pw : 0.0) + work;

                var nextStack = new HashSet<string>(stack, StringComparer.Ordinal) { comm };
                for (int i = 0; i < prod.Recipe.Inputs.Count; i++)
                {
                    var inp = prod.Recipe.Inputs[i];
                    if (inp.Units <= 0.0) continue;
                    Expand(inp.Commodity, batches * inp.Units, nextDepth, nextStack);
                }
            }

            Expand(report.TargetCommodity, safeUnits, 0, new HashSet<string>(StringComparer.Ordinal));

            var rawKeys = new List<string>(rawUnits.Keys);
            rawKeys.Sort(StringComparer.Ordinal);
            double totalRawCost = 0.0;
            for (int i = 0; i < rawKeys.Count; i++)
            {
                string comm = rawKeys[i];
                double qty = rawUnits[comm];
                double unitPrice = priceByComm.TryGetValue(comm, out double up) ? up : 0.0;
                double cost = qty * unitPrice;
                totalRawCost += cost;
                report.RawFeedstock.Add(new StudioBomFeedstockLine
                {
                    Commodity = comm,
                    Units = Round2Away(qty),
                    UnitPriceCr = unitPrice,
                    TotalCostCr = Round1Away(cost),
                });
            }

            var stepKeys = new List<string>(stepBatches.Keys);
            stepKeys.Sort(StringComparer.Ordinal);
            double totalWork = 0.0;
            for (int i = 0; i < stepKeys.Count; i++)
            {
                string rid = stepKeys[i];
                totalWork += stepWork[rid];
                report.RecipeSteps.Add(new StudioBomRecipeStep
                {
                    RecipeId = rid,
                    Batches = Round2Away(stepBatches[rid]),
                    WorkUnits = Round1Away(stepWork[rid]),
                });
            }

            double targetPrice = priceByComm.TryGetValue(report.TargetCommodity, out double tp) ? tp : 0.0;
            double targetValue = safeUnits * targetPrice;
            double marginCr = targetValue - totalRawCost;
            double marginPct = totalRawCost > 0.0 ? (marginCr / totalRawCost) * 100.0 : 0.0;
            double crPerHr = totalWork > 0.0 ? marginCr / totalWork : 0.0;

            report.ChainDepth = maxDepth;
            report.TotalRawCostCr = Round1Away(totalRawCost);
            report.TargetValueCr = Round1Away(targetValue);
            report.EndToEndMarginCr = Round1Away(marginCr);
            report.EndToEndMarginPct = Round1Away(marginPct);
            report.TotalChainWorkUnits = Round1Away(totalWork);
            report.EndToEndCrPerHour = Round1Away(crPerHr);
            return report;
        }

        public static JsonNode RebalanceUnderwaterRecipes(
            JsonNode doc,
            IReadOnlyList<StudioGoodEntry> goodsCatalog,
            out List<string> fixedRecipeIds,
            double targetMarginPct = 25.0)
        {
            fixedRecipeIds = new List<string>();
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return doc;

            var goodLookup = new Dictionary<string, StudioGoodEntry>(StringComparer.Ordinal);
            if (goodsCatalog != null)
            {
                for (int i = 0; i < goodsCatalog.Count; i++)
                    goodLookup[goodsCatalog[i].Id] = goodsCatalog[i];
            }
            bool IsKit(string cid) =>
                cid.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal) ||
                (goodLookup.TryGetValue(cid, out var m) && string.Equals(m.GoodClass, "kit", StringComparison.Ordinal));

            double safeMargin = Math.Max(1.0, targetMarginPct);
            var clone = doc.Clone();
            var entriesObj = clone["entries"].AsObject();
            var keys = new List<string>(entriesObj.Keys);
            keys.Sort(StringComparer.Ordinal);

            for (int ki = 0; ki < keys.Count; ki++)
            {
                string id = keys[ki];
                var entry = entriesObj[id];
                if (entry == null || !entry.IsObject || !string.Equals(entry.Str("kind", string.Empty), "recipe", StringComparison.Ordinal) || !entry["def"].IsObject)
                    continue;
                var def = entry["def"];
                var econ = TacSimComponentStudioModel.ComputeRecipeEconomics(def, goodsCatalog);
                bool outputsKit = false;
                for (int o = 0; o < econ.Outputs.Count; o++)
                    if (IsKit(econ.Outputs[o].Commodity)) { outputsKit = true; break; }
                if (outputsKit || econ.InputCostCr <= 0.0 || econ.OutputValueCr <= 0.0 || econ.GrossMarginCr >= 0.0)
                    continue;

                var outArr = def["outputs"].AsArray();
                if (outArr == null || outArr.Count == 0) continue;

                int primaryIdx = -1;
                double primaryPrice = 0.0;
                double otherOutValue = 0.0;
                for (int oi = 0; oi < outArr.Count; oi++)
                {
                    var line = outArr[oi];
                    if (line == null || !line.IsObject) continue;
                    string comm = line.Str("commodity", string.Empty);
                    double price = goodLookup.TryGetValue(comm, out var g) ? g.ReferenceMajor : 0.0;
                    double units = line.Double("units", 0.0);
                    if (primaryIdx < 0 && price > 0.0)
                    {
                        primaryIdx = oi;
                        primaryPrice = price;
                    }
                    else if (price > 0.0)
                    {
                        otherOutValue += units * price;
                    }
                }
                if (primaryIdx < 0 || primaryPrice <= 0.0) continue;

                double targetOutCr = econ.InputCostCr * (1.0 + safeMargin / 100.0);
                double neededPrimaryCr = Math.Max(0.0, targetOutCr - otherOutValue);
                long nextUnits = Math.Max(1L, (long)Math.Ceiling(neededPrimaryCr / primaryPrice));
                var primaryLine = outArr[primaryIdx];
                if (primaryLine.Long("units", -1L) != nextUnits)
                {
                    primaryLine["units"] = JsonNode.FromLong(nextUnits);
                    fixedRecipeIds.Add(id);
                }
            }

            return fixedRecipeIds.Count > 0 ? clone : doc;
        }
    }

    public sealed class StudioBomFeedstockLine
    {
        public string Commodity = string.Empty;
        public double Units;
        public double UnitPriceCr;
        public double TotalCostCr;
    }

    public sealed class StudioBomRecipeStep
    {
        public string RecipeId = string.Empty;
        public double Batches;
        public double WorkUnits;
    }

    public sealed class StudioSupplyChainBomReport
    {
        public string TargetCommodity = string.Empty;
        public double TargetUnits = 1.0;
        public int ChainDepth;
        public bool HasCycle;
        public readonly List<StudioBomFeedstockLine> RawFeedstock = new List<StudioBomFeedstockLine>();
        public readonly List<StudioBomRecipeStep> RecipeSteps = new List<StudioBomRecipeStep>();
        public double TotalRawCostCr;
        public double TargetValueCr;
        public double EndToEndMarginCr;
        public double EndToEndMarginPct;
        public double TotalChainWorkUnits;
        public double EndToEndCrPerHour;
    }
}
