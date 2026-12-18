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
            double marginSum = 0.0;
            int pricedCount = 0;
            double bestMargin = double.NegativeInfinity;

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
                    if (!u.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal))
                        unpricedSet.Add(u);
                }

                bool pricedBoth = econ.InputCostCr > 0.0 && econ.OutputValueCr > 0.0;
                bool underwater = pricedBoth && econ.GrossMarginCr < 0.0;
                if (underwater)
                    graph.UnderwaterRecipeIds.Add(kv.Key);

                for (int i = 0; i < econ.Inputs.Count; i++)
                {
                    var cn = EnsureCommodity(econ.Inputs[i].Commodity);
                    if (!cn.ConsumedBy.Contains(kv.Key)) cn.ConsumedBy.Add(kv.Key);
                    graph.EdgeCount++;
                }
                for (int i = 0; i < econ.Outputs.Count; i++)
                {
                    var cn = EnsureCommodity(econ.Outputs[i].Commodity);
                    if (!cn.ProducedBy.Contains(kv.Key)) cn.ProducedBy.Add(kv.Key);
                    graph.EdgeCount++;
                }

                graph.Recipes.Add(new StudioSupplyRecipeNode
                {
                    Id = kv.Key,
                    Label = def.Str("label", kv.Key),
                    WorkUnits = econ.WorkUnits,
                    InputCostCr = econ.InputCostCr,
                    OutputValueCr = econ.OutputValueCr,
                    GrossMarginCr = econ.GrossMarginCr,
                    MarginPct = econ.MarginPct,
                    Underwater = underwater,
                });

                if (pricedBoth)
                {
                    marginSum += econ.MarginPct;
                    pricedCount++;
                    if (econ.MarginPct > bestMargin)
                    {
                        bestMargin = econ.MarginPct;
                        graph.BestMarginRecipeId = kv.Key;
                    }
                }
            }

            foreach (var node in commMap.Values)
            {
                bool isHull = node.Id.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal);
                if (node.ProducedBy.Count > 0 && node.ConsumedBy.Count > 0 && !isHull)
                    node.Tier = StudioCommodityTier.Intermediate;
                else if (node.ProducedBy.Count > 0 || isHull)
                    node.Tier = StudioCommodityTier.Finished;
                else
                    node.Tier = StudioCommodityTier.Raw;
                graph.Commodities.Add(node);
            }

            graph.UnpricedCommodities.AddRange(unpricedSet);
            graph.UnpricedCommodities.Sort(StringComparer.Ordinal);
            graph.AverageMarginPct = pricedCount > 0 ? Math.Round(marginSum / pricedCount, 1) : 0.0;
            return graph;
        }
    }
}
