using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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

        private static string GradeFromResilienceScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        public static StudioSupplyChainResilienceReport AuditResilience(
            StudioSupplyChainGraph graph,
            int maxHealthyMarginPct = 300,
            int chokepointFanoutThreshold = 2)
        {
            var rep = new StudioSupplyChainResilienceReport();
            if (graph == null)
            {
                rep.Summary = "Supply Chain A (100%) \u00b7 0 recipes \u00b7 depth 0 \u00b7 0 chokepoints \u00b7 0 cycles \u00b7 0e/0w";
                rep.Resilient = true;
                return rep;
            }
            int marginCap = Math.Max(50, Math.Min(1000, maxHealthyMarginPct));
            int fanoutMin = Math.Max(2, Math.Min(10, chokepointFanoutThreshold));

            int rawCount = 0;
            int interCount = 0;
            int finCount = 0;
            var commById = new Dictionary<string, StudioSupplyCommodityNode>(StringComparer.Ordinal);
            for (int i = 0; i < graph.Commodities.Count; i++)
            {
                var c = graph.Commodities[i];
                commById[c.Id] = c;
                if (c.Tier == StudioCommodityTier.Raw) rawCount++;
                else if (c.Tier == StudioCommodityTier.Intermediate) interCount++;
                else finCount++;
            }

            // Directed commodity dependency graph: output -> inputs
            var deps = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < graph.Recipes.Count; i++)
            {
                var rec = graph.Recipes[i];
                for (int o = 0; o < rec.Outputs.Count; o++)
                {
                    var outLine = rec.Outputs[o];
                    if (outLine.Units <= 0 || string.IsNullOrEmpty(outLine.Commodity)) continue;
                    if (!deps.TryGetValue(outLine.Commodity, out var set))
                    {
                        set = new HashSet<string>(StringComparer.Ordinal);
                        deps[outLine.Commodity] = set;
                    }
                    for (int inp = 0; inp < rec.Inputs.Count; inp++)
                    {
                        var inLine = rec.Inputs[inp];
                        if (inLine.Units > 0 && !string.IsNullOrEmpty(inLine.Commodity))
                            set.Add(inLine.Commodity);
                    }
                }
            }

            var depKeys = new List<string>(deps.Keys);
            depKeys.Sort(StringComparer.Ordinal);
            for (int di = 0; di < depKeys.Count; di++)
            {
                string start = depKeys[di];
                var visited = new HashSet<string>(StringComparer.Ordinal);
                var queue = new Queue<string>(deps[start]);
                bool reachesSelf = false;
                while (queue.Count > 0)
                {
                    string cur = queue.Dequeue();
                    if (string.Equals(cur, start, StringComparison.Ordinal))
                    {
                        reachesSelf = true;
                        break;
                    }
                    if (!visited.Add(cur)) continue;
                    if (deps.TryGetValue(cur, out var nexts))
                    {
                        foreach (var nx in nexts)
                            if (!visited.Contains(nx)) queue.Enqueue(nx);
                    }
                }
                if (reachesSelf) rep.CycleCommodityIds.Add(start);
            }

            for (int i = 0; i < graph.Commodities.Count; i++)
            {
                var c = graph.Commodities[i];
                if (c.ProducedBy.Count == 1 && c.ConsumedBy.Count >= fanoutMin)
                    rep.ChokepointCommodityIds.Add(c.Id);
            }
            rep.ChokepointCommodityIds.Sort(StringComparer.Ordinal);

            int maxDepth = 0;
            string deepestId = string.Empty;
            var producedComms = new List<StudioSupplyCommodityNode>();
            for (int i = 0; i < graph.Commodities.Count; i++)
                if (graph.Commodities[i].ProducedBy.Count > 0) producedComms.Add(graph.Commodities[i]);
            producedComms.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            for (int i = 0; i < producedComms.Count; i++)
            {
                var bom = ExpandBom(graph, producedComms[i].Id, 1.0);
                if (bom.ChainDepth > maxDepth)
                {
                    maxDepth = bom.ChainDepth;
                    deepestId = producedComms[i].Id;
                }
            }

            rep.UnderwaterRecipeIds.AddRange(graph.UnderwaterRecipeIds);
            rep.UnderwaterRecipeIds.Sort(StringComparer.Ordinal);
            rep.UnpricedCommodities.AddRange(graph.UnpricedCommodities);
            rep.UnpricedCommodities.Sort(StringComparer.Ordinal);

            var sortedRecipes = new List<StudioSupplyRecipeNode>(graph.Recipes);
            sortedRecipes.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            var recById = new Dictionary<string, StudioSupplyRecipeNode>(StringComparer.Ordinal);
            for (int i = 0; i < sortedRecipes.Count; i++)
            {
                var rec = sortedRecipes[i];
                recById[rec.Id] = rec;
                if (rec.WorkUnits <= 0) rep.ZeroWorkRecipeIds.Add(rec.Id);
                bool outputsKit = false;
                for (int o = 0; o < rec.Outputs.Count; o++)
                {
                    if (rec.Outputs[o].Commodity.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal))
                    {
                        outputsKit = true;
                        break;
                    }
                }
                if (!outputsKit && rec.InputCostCr > 0 && rec.OutputValueCr > 0 && rec.MarginPct > marginCap)
                    rep.RunawayRecipeIds.Add(rec.Id);
            }

            for (int i = 0; i < rep.CycleCommodityIds.Count; i++)
            {
                string cid = rep.CycleCommodityIds[i];
                rep.Findings.Add(new StudioSupplyChainResilienceFinding
                {
                    Code = "CIRCULAR_CRAFT_CYCLE",
                    Severity = "error",
                    TargetId = cid,
                    Message = $"Commodity '{cid}' participates in a circular crafting dependency cycle.",
                });
            }
            for (int i = 0; i < rep.UnderwaterRecipeIds.Count; i++)
            {
                string rid = rep.UnderwaterRecipeIds[i];
                rep.Findings.Add(new StudioSupplyChainResilienceFinding
                {
                    Code = "UNDERWATER_RECIPE",
                    Severity = "error",
                    TargetId = rid,
                    Message = $"Recipe '{rid}' produces negative gross margin (input cost exceeds output value).",
                });
            }
            for (int i = 0; i < rep.ZeroWorkRecipeIds.Count; i++)
            {
                string rid = rep.ZeroWorkRecipeIds[i];
                rep.Findings.Add(new StudioSupplyChainResilienceFinding
                {
                    Code = "ZERO_WORK_RECIPE",
                    Severity = "error",
                    TargetId = rid,
                    Message = $"Recipe '{rid}' has non-positive work units (instant zero-labor exploit risk).",
                });
            }
            for (int i = 0; i < rep.ChokepointCommodityIds.Count; i++)
            {
                string cid = rep.ChokepointCommodityIds[i];
                commById.TryGetValue(cid, out var node);
                int fanout = node != null ? node.ConsumedBy.Count : fanoutMin;
                string prod = node != null && node.ProducedBy.Count > 0 ? node.ProducedBy[0] : string.Empty;
                rep.Findings.Add(new StudioSupplyChainResilienceFinding
                {
                    Code = "SINGLE_SOURCE_CHOKEPOINT",
                    Severity = "warn",
                    TargetId = cid,
                    Message = $"Intermediate '{cid}' feeds {fanout} downstream recipes via a single producer ('{prod}').",
                });
            }
            for (int i = 0; i < rep.RunawayRecipeIds.Count; i++)
            {
                string rid = rep.RunawayRecipeIds[i];
                double mp = recById.TryGetValue(rid, out var rec) ? rec.MarginPct : 0;
                rep.Findings.Add(new StudioSupplyChainResilienceFinding
                {
                    Code = "RUNAWAY_CRAFT_MARGIN",
                    Severity = "warn",
                    TargetId = rid,
                    Message = $"Recipe '{rid}' exceeds {marginCap}% margin cap ({mp.ToString(System.Globalization.CultureInfo.InvariantCulture)}%).",
                });
            }
            for (int i = 0; i < rep.UnpricedCommodities.Count; i++)
            {
                string cid = rep.UnpricedCommodities[i];
                rep.Findings.Add(new StudioSupplyChainResilienceFinding
                {
                    Code = "UNPRICED_COMMODITY",
                    Severity = "warn",
                    TargetId = cid,
                    Message = $"Commodity '{cid}' has no catalog reference price for BOM economics.",
                });
            }

            int errCount = 0;
            int warnCount = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") errCount++;
                else warnCount++;
            }

            rep.RecipeCount = graph.Recipes.Count;
            rep.RawCount = rawCount;
            rep.IntermediateCount = interCount;
            rep.FinishedCount = finCount;
            rep.TotalEdgeCount = graph.EdgeCount;
            rep.MaxChainDepth = maxDepth;
            rep.DeepestCommodityId = deepestId;
            rep.ErrorCount = errCount;
            rep.WarnCount = warnCount;
            rep.ResilienceScore = Math.Max(0, Math.Min(100, 100 - errCount * 18 - warnCount * 7));
            rep.Grade = GradeFromResilienceScore(rep.ResilienceScore);
            rep.Resilient = errCount == 0 && rep.CycleCommodityIds.Count == 0;
            rep.Summary = $"Supply Chain {rep.Grade} ({rep.ResilienceScore}%) \u00b7 {rep.RecipeCount} recipes \u00b7 depth {rep.MaxChainDepth} \u00b7 {rep.ChokepointCommodityIds.Count} chokepoints \u00b7 {rep.CycleCommodityIds.Count} cycles \u00b7 {rep.ErrorCount}e/{rep.WarnCount}w";
            return rep;
        }

        public static string FormatResilienceMarkdown(StudioSupplyChainResilienceReport report)
        {
            if (report == null) return string.Empty;
            var sb = new System.Text.StringBuilder();
            sb.Append("## Supply-Chain Resilience Audit\n\n");
            sb.Append($"- **Score**: Grade {report.Grade} ({report.ResilienceScore}%) \u2014 {(report.Resilient ? "Resilient" : "Action Required")}\n");
            string deepSuffix = !string.IsNullOrEmpty(report.DeepestCommodityId) ? $" ({report.DeepestCommodityId})" : string.Empty;
            sb.Append($"- **Topology**: {report.RecipeCount} recipes, {report.RawCount} raw / {report.IntermediateCount} intermediate / {report.FinishedCount} finished commodities, max BOM depth {report.MaxChainDepth}{deepSuffix}\n");
            sb.Append($"- **Diagnostics**: {report.ErrorCount} error(s), {report.WarnCount} warning(s) ({report.CycleCommodityIds.Count} cycles, {report.ChokepointCommodityIds.Count} chokepoints)\n");
            if (report.Findings.Count > 0)
            {
                sb.Append("\n### Findings\n");
                for (int i = 0; i < report.Findings.Count; i++)
                {
                    var f = report.Findings[i];
                    sb.Append($"- **[{f.Severity}] {f.Code}** (`{f.TargetId}`): {f.Message}\n");
                }
            }
            return sb.ToString().Replace("\r\n", "\n");
        }

        // =========================================================================
        // Cross-Catalog Goods & Multi-Pack Industry Economy Supply Network Matrix
        // (PR 271 / Engine #153)
        // =========================================================================

        public sealed class StudioEconomyNetworkPackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
        }

        public sealed class StudioEconomyNetworkFinding
        {
            public string Severity = "warning"; // "error" | "warning"
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioEconomyPackSummaryRow
        {
            public string PackId = string.Empty;
            public string PackKind = "recipes"; // "goods" | "recipes" | "hulls"
            public int EntryCount;
            public int UnderwaterCount;
            public int UnpricedRefCount;
            public double AverageMarginPct;
            public int TotalWorkUnits;
        }

        public sealed class StudioCatalogEconomyNetworkReport
        {
            public int TotalPacks;
            public int GoodsPackCount;
            public int RecipePackCount;
            public int HullPackCount;
            public int TotalGoods;
            public int ActiveGoodCount;
            public int UnusedGoodCount;
            public int TotalRecipes;
            public int StandardRecipeCount;
            public int HullKitRecipeCount;
            public int RawCount;
            public int IntermediateCount;
            public int FinishedCount;
            public int MaxChainDepth;
            public string DeepestCommodityId = string.Empty;
            public int ChokepointCount;
            public int UnderwaterCount;
            public int CycleCount;
            public int UnpricedCount;
            public readonly List<string> FacilityTags = new List<string>();
            public readonly List<string> UnusedGoodIds = new List<string>();
            public int ErrorCount;
            public int WarningCount;
            public int NetworkScore;
            public string Grade = "F";
            public readonly List<StudioEconomyPackSummaryRow> Packs = new List<StudioEconomyPackSummaryRow>();
            public readonly List<StudioEconomyNetworkFinding> Findings = new List<StudioEconomyNetworkFinding>();
            public string Summary = string.Empty;
            public string MarkdownReport = string.Empty;
        }

        private sealed class ValidEconPackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
            public bool HasGoods;
            public bool HasRecipes;
        }

        private static double Round1AwayEcon(double val)
        {
            double scaled = val * 10.0;
            double r = scaled >= 0.0 ? Math.Floor(scaled + 0.5) : -Math.Floor(-scaled + 0.5);
            return r / 10.0;
        }

        private static string EconomyGradeForScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        public static bool IsGoodsTableDoc(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var arr = doc["goods"].AsArray();
            if (arr == null) return false;
            for (int i = 0; i < arr.Count; i++)
            {
                var item = arr[i];
                if (item != null && item.IsObject && !string.IsNullOrEmpty(item.Str("id", string.Empty).Trim()))
                    return true;
            }
            return false;
        }

        public static bool IsRecipePackDoc(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var entries = doc["entries"];
            if (entries == null || !entries.IsObject) return false;
            var dict = entries.AsObject();
            if (dict == null) return false;
            foreach (var kv in dict)
            {
                var rec = kv.Value;
                if (rec != null && rec.IsObject &&
                    string.Equals(rec.Str("kind", string.Empty), "recipe", StringComparison.Ordinal) &&
                    rec["def"] != null && rec["def"].IsObject)
                {
                    return true;
                }
            }
            return false;
        }

        public static StudioCatalogEconomyNetworkReport AuditCatalogEconomyNetwork(
            IReadOnlyList<StudioEconomyNetworkPackInput> inputs,
            IReadOnlyList<StudioGoodEntry> fallbackGoods = null)
        {
            var rep = new StudioCatalogEconomyNetworkReport();
            var validPacks = new List<ValidEconPackInput>();

            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    var input = inputs[i];
                    if (input == null || input.Doc == null) continue;
                    bool hasGoods = IsGoodsTableDoc(input.Doc);
                    bool hasRecipes = IsRecipePackDoc(input.Doc);
                    if (!hasGoods && !hasRecipes) continue;
                    var manifest = input.Doc["manifest"];
                    string manifestId = manifest != null && manifest.IsObject ? manifest.Str("id", string.Empty).Trim() : string.Empty;
                    string trimmedPackId = (input.PackId ?? string.Empty).Trim();
                    string packId = !string.IsNullOrEmpty(trimmedPackId)
                        ? trimmedPackId
                        : (!string.IsNullOrEmpty(manifestId) ? manifestId : (hasGoods ? $"goods_{i + 1}" : $"industry_{i + 1}"));
                    validPacks.Add(new ValidEconPackInput { PackId = packId, Doc = input.Doc, HasGoods = hasGoods, HasRecipes = hasRecipes });
                }
            }

            var goodIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var mergedGoodById = new Dictionary<string, StudioGoodEntry>(StringComparer.Ordinal);
            int goodsPackCount = 0;

            // Pass 1: collect goods tables
            for (int pi = 0; pi < validPacks.Count; pi++)
            {
                var vp = validPacks[pi];
                if (!vp.HasGoods) continue;
                goodsPackCount++;
                var goodsArr = vp.Doc["goods"].AsArray();
                int countInPack = 0;
                int zeroPricedInPack = 0;

                if (goodsArr != null)
                {
                    for (int gi = 0; gi < goodsArr.Count; gi++)
                    {
                        var raw = goodsArr[gi];
                        if (raw == null || !raw.IsObject) continue;
                        string gid = raw.Str("id", string.Empty).Trim();
                        if (string.IsNullOrEmpty(gid)) continue;
                        countInPack++;

                        if (!goodIdOwners.TryGetValue(gid, out var owners))
                        {
                            owners = new List<string>();
                            goodIdOwners[gid] = owners;
                        }
                        owners.Add(vp.PackId);

                        string rawLabel = raw.Str("label", string.Empty).Trim();
                        string label = !string.IsNullOrEmpty(rawLabel) ? rawLabel : gid;
                        string family = raw.Str("family", string.Empty).Trim();
                        string cls = raw.Str("class", string.Empty).Trim();
                        string ledgerUnit = raw.Str("ledger_unit", string.Empty).Trim();
                        string quoteUnit = raw.Str("quote_unit", string.Empty).Trim();
                        string stowage = raw.Str("stowage", "stow.bulk").Trim();
                        if (string.IsNullOrEmpty(stowage)) stowage = "stow.bulk";
                        double refMajor = raw.ContainsKey("reference_major") && raw["reference_major"].IsNumber
                            ? raw["reference_major"].AsDouble(0.0)
                            : 0.0;
                        if (!string.Equals(cls, "kit", StringComparison.Ordinal) &&
                            !gid.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal) &&
                            refMajor <= 0.0)
                        {
                            zeroPricedInPack++;
                        }

                        if (!mergedGoodById.ContainsKey(gid))
                        {
                            mergedGoodById[gid] = new StudioGoodEntry
                            {
                                Id = gid,
                                Label = label,
                                Family = family,
                                GoodClass = cls,
                                LedgerUnit = ledgerUnit,
                                QuoteUnit = quoteUnit,
                                Stowage = stowage,
                                ReferenceMajor = refMajor,
                            };
                        }
                    }
                }

                rep.Packs.Add(new StudioEconomyPackSummaryRow
                {
                    PackId = vp.PackId,
                    PackKind = "goods",
                    EntryCount = countInPack,
                    UnderwaterCount = 0,
                    UnpricedRefCount = zeroPricedInPack,
                    AverageMarginPct = 0.0,
                    TotalWorkUnits = 0,
                });
            }

            if (fallbackGoods != null)
            {
                for (int fi = 0; fi < fallbackGoods.Count; fi++)
                {
                    var fg = fallbackGoods[fi];
                    if (fg == null || string.IsNullOrEmpty(fg.Id)) continue;
                    string gid = fg.Id.Trim();
                    if (string.IsNullOrEmpty(gid) || mergedGoodById.ContainsKey(gid)) continue;
                    mergedGoodById[gid] = fg;
                }
            }

            var mergedGoods = new List<StudioGoodEntry>(mergedGoodById.Values);
            mergedGoods.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));

            // Pass 2: collect recipe/hull packs and merge into unified network
            var recipeIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var mergedEntriesObj = JsonNode.NewObject();
            var facilityTagSet = new HashSet<string>(StringComparer.Ordinal);
            int recipePackCount = 0;
            int hullPackCount = 0;

            for (int pi = 0; pi < validPacks.Count; pi++)
            {
                var vp = validPacks[pi];
                if (!vp.HasRecipes) continue;
                var entriesDict = vp.Doc["entries"].AsObject();
                var rIds = new List<string>();
                if (entriesDict != null)
                {
                    foreach (var kv in entriesDict)
                    {
                        if (kv.Value != null && kv.Value.IsObject &&
                            string.Equals(kv.Value.Str("kind", string.Empty), "recipe", StringComparison.Ordinal) &&
                            kv.Value["def"] != null && kv.Value["def"].IsObject)
                        {
                            rIds.Add(kv.Key);
                        }
                    }
                }
                rIds.Sort(StringComparer.Ordinal);

                for (int ri = 0; ri < rIds.Count; ri++)
                {
                    string rid = rIds[ri];
                    var entry = entriesDict[rid];
                    var def = entry["def"];

                    if (!recipeIdOwners.TryGetValue(rid, out var owners))
                    {
                        owners = new List<string>();
                        recipeIdOwners[rid] = owners;
                    }
                    owners.Add(vp.PackId);

                    var reqsArr = def["requires"].AsArray();
                    if (reqsArr != null)
                    {
                        for (int q = 0; q < reqsArr.Count; q++)
                        {
                            if (reqsArr[q].Kind == JsonKind.String)
                            {
                                string tag = reqsArr[q].AsString(string.Empty).Trim();
                                if (!string.IsNullOrEmpty(tag)) facilityTagSet.Add(tag);
                            }
                        }
                    }

                    if (!mergedEntriesObj.ContainsKey(rid))
                        mergedEntriesObj[rid] = entry;
                }

                var subGraph = Build(vp.Doc, mergedGoods);
                bool allHullKits = subGraph.Recipes.Count > 0;
                for (int rIdx = 0; rIdx < subGraph.Recipes.Count && allHullKits; rIdx++)
                {
                    var rec = subGraph.Recipes[rIdx];
                    if (rec.Outputs.Count == 0) { allHullKits = false; break; }
                    for (int oIdx = 0; oIdx < rec.Outputs.Count; oIdx++)
                    {
                        if (!rec.Outputs[oIdx].Commodity.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal))
                        {
                            allHullKits = false;
                            break;
                        }
                    }
                }
                string packKind = allHullKits ? "hulls" : "recipes";
                if (packKind == "hulls") hullPackCount++;
                else recipePackCount++;

                int totalWorkUnits = 0;
                for (int rIdx = 0; rIdx < subGraph.Recipes.Count; rIdx++)
                    totalWorkUnits += subGraph.Recipes[rIdx].WorkUnits;

                rep.Packs.Add(new StudioEconomyPackSummaryRow
                {
                    PackId = vp.PackId,
                    PackKind = packKind,
                    EntryCount = subGraph.Recipes.Count,
                    UnderwaterCount = subGraph.UnderwaterRecipeIds.Count,
                    UnpricedRefCount = subGraph.UnpricedCommodities.Count,
                    AverageMarginPct = Round1AwayEcon(subGraph.AverageMarginPct),
                    TotalWorkUnits = totalWorkUnits,
                });
            }

            // Sort pack rows weakest-first deterministically
            rep.Packs.Sort((a, b) =>
            {
                int c = b.UnderwaterCount.CompareTo(a.UnderwaterCount);
                if (c != 0) return c;
                c = b.UnpricedRefCount.CompareTo(a.UnpricedRefCount);
                if (c != 0) return c;
                c = a.AverageMarginPct.CompareTo(b.AverageMarginPct);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            var mergedDoc = JsonNode.NewObject();
            mergedDoc["entries"] = mergedEntriesObj;
            var mergedGraph = Build(mergedDoc, mergedGoods);
            var resilience = AuditResilience(mergedGraph);

            var referencedCommodities = new HashSet<string>(StringComparer.Ordinal);
            int hullKitRecipeCount = 0;
            for (int i = 0; i < mergedGraph.Recipes.Count; i++)
            {
                var r = mergedGraph.Recipes[i];
                bool isHullKit = false;
                for (int j = 0; j < r.Inputs.Count; j++)
                    referencedCommodities.Add(r.Inputs[j].Commodity);
                for (int j = 0; j < r.Outputs.Count; j++)
                {
                    string outCid = r.Outputs[j].Commodity;
                    referencedCommodities.Add(outCid);
                    if (outCid.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal))
                        isHullKit = true;
                }
                if (isHullKit) hullKitRecipeCount++;
            }

            int totalGoods = mergedGoods.Count;
            int activeGoodCount = 0;
            for (int i = 0; i < mergedGoods.Count; i++)
            {
                var g = mergedGoods[i];
                if (referencedCommodities.Contains(g.Id))
                {
                    activeGoodCount++;
                }
                else if (!string.Equals(g.GoodClass, "kit", StringComparison.Ordinal) &&
                         !g.Id.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal))
                {
                    rep.UnusedGoodIds.Add(g.Id);
                }
            }
            int unusedGoodCount = rep.UnusedGoodIds.Count;
            int totalRecipes = mergedGraph.Recipes.Count;
            int standardRecipeCount = totalRecipes - hullKitRecipeCount;

            rep.FacilityTags.AddRange(facilityTagSet);
            rep.FacilityTags.Sort(StringComparer.Ordinal);

            int totalPacks = validPacks.Count;
            if (totalPacks == 0)
            {
                rep.Findings.Add(new StudioEconomyNetworkFinding
                {
                    Severity = "error",
                    Code = "EMPTY_ECONOMY_NETWORK",
                    TargetId = "network",
                    Message = "No valid market goods tables or industry recipe packs were supplied to audit.",
                });
            }
            else
            {
                var sortedGoodIds = new List<string>(goodIdOwners.Keys);
                sortedGoodIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedGoodIds.Count; i++)
                {
                    string gid = sortedGoodIds[i];
                    var owners = goodIdOwners[gid];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioEconomyNetworkFinding
                        {
                            Severity = "error",
                            Code = "DUPLICATE_GOOD_ID",
                            TargetId = gid,
                            Message = $"Duplicate commodity '{gid}' declared across goods tables: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                var sortedRecipeIds = new List<string>(recipeIdOwners.Keys);
                sortedRecipeIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedRecipeIds.Count; i++)
                {
                    string rid = sortedRecipeIds[i];
                    var owners = recipeIdOwners[rid];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioEconomyNetworkFinding
                        {
                            Severity = "error",
                            Code = "DUPLICATE_RECIPE_ID",
                            TargetId = rid,
                            Message = $"Duplicate recipe '{rid}' declared across industry packs: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                for (int i = 0; i < resilience.CycleCommodityIds.Count; i++)
                {
                    string cid = resilience.CycleCommodityIds[i];
                    rep.Findings.Add(new StudioEconomyNetworkFinding
                    {
                        Severity = "error",
                        Code = "CIRCULAR_SUPPLY_CYCLE",
                        TargetId = cid,
                        Message = $"Commodity '{cid}' participates in a circular cross-pack crafting cycle.",
                    });
                }

                for (int i = 0; i < resilience.ZeroWorkRecipeIds.Count; i++)
                {
                    string rid = resilience.ZeroWorkRecipeIds[i];
                    rep.Findings.Add(new StudioEconomyNetworkFinding
                    {
                        Severity = "error",
                        Code = "ZERO_WORK_RECIPE",
                        TargetId = rid,
                        Message = $"Recipe '{rid}' declares non-positive work units (zero-labor exploit risk).",
                    });
                }

                if (totalGoods > 0)
                {
                    for (int i = 0; i < resilience.UnpricedCommodities.Count; i++)
                    {
                        string cid = resilience.UnpricedCommodities[i];
                        rep.Findings.Add(new StudioEconomyNetworkFinding
                        {
                            Severity = "error",
                            Code = "UNPRICED_RECIPE_COMMODITY",
                            TargetId = cid,
                            Message = $"Recipe references commodity '{cid}' which has no reference price in the goods catalog.",
                        });
                    }
                }

                for (int i = 0; i < resilience.UnderwaterRecipeIds.Count; i++)
                {
                    string rid = resilience.UnderwaterRecipeIds[i];
                    rep.Findings.Add(new StudioEconomyNetworkFinding
                    {
                        Severity = "warning",
                        Code = "UNDERWATER_RECIPE",
                        TargetId = rid,
                        Message = $"Recipe '{rid}' has negative gross margin (input cost exceeds output reference value).",
                    });
                }

                for (int i = 0; i < resilience.ChokepointCommodityIds.Count; i++)
                {
                    string cid = resilience.ChokepointCommodityIds[i];
                    rep.Findings.Add(new StudioEconomyNetworkFinding
                    {
                        Severity = "warning",
                        Code = "SINGLE_SOURCE_CHOKEPOINT",
                        TargetId = cid,
                        Message = $"Intermediate '{cid}' feeds multiple downstream recipes via a single producer.",
                    });
                }

                if (totalGoods > 0 && totalRecipes == 0)
                {
                    rep.Findings.Add(new StudioEconomyNetworkFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_GOODS_OR_RECIPES_HALF",
                        TargetId = "recipes",
                        Message = "Goods catalog supplied without any industry recipe packs; stage recipes-v2.json or hulls-v2.json to audit supply flows.",
                    });
                }
                else if (totalRecipes > 0 && totalGoods == 0)
                {
                    rep.Findings.Add(new StudioEconomyNetworkFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_GOODS_OR_RECIPES_HALF",
                        TargetId = "goods",
                        Message = "Industry recipe packs supplied without any market goods catalog; stage market/goods.json to evaluate pricing and margins.",
                    });
                }
            }

            int errorCount = 0;
            int warningCount = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (string.Equals(rep.Findings[i].Severity, "error", StringComparison.Ordinal)) errorCount++;
                else warningCount++;
            }

            int networkScore = totalPacks == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - errorCount * 18 - warningCount * 5));
            string grade = EconomyGradeForScore(networkScore);

            int chokepointCount = resilience.ChokepointCommodityIds.Count;
            int underwaterCount = resilience.UnderwaterRecipeIds.Count;
            int cycleCount = resilience.CycleCommodityIds.Count;
            int unpricedCount = resilience.UnpricedCommodities.Count;

            rep.TotalPacks = totalPacks;
            rep.GoodsPackCount = goodsPackCount;
            rep.RecipePackCount = recipePackCount;
            rep.HullPackCount = hullPackCount;
            rep.TotalGoods = totalGoods;
            rep.ActiveGoodCount = activeGoodCount;
            rep.UnusedGoodCount = unusedGoodCount;
            rep.TotalRecipes = totalRecipes;
            rep.StandardRecipeCount = standardRecipeCount;
            rep.HullKitRecipeCount = hullKitRecipeCount;
            rep.RawCount = resilience.RawCount;
            rep.IntermediateCount = resilience.IntermediateCount;
            rep.FinishedCount = resilience.FinishedCount;
            rep.MaxChainDepth = resilience.MaxChainDepth;
            rep.DeepestCommodityId = resilience.DeepestCommodityId ?? string.Empty;
            rep.ChokepointCount = chokepointCount;
            rep.UnderwaterCount = underwaterCount;
            rep.CycleCount = cycleCount;
            rep.UnpricedCount = unpricedCount;
            rep.ErrorCount = errorCount;
            rep.WarningCount = warningCount;
            rep.NetworkScore = networkScore;
            rep.Grade = grade;
            rep.Summary = $"Economy Network Grade {grade} ({networkScore}%) · {totalGoods} goods × {totalRecipes} recipes ({standardRecipeCount} mfg / {hullKitRecipeCount} hull) · Depth {resilience.MaxChainDepth} · {chokepointCount} chokepoint(s) · {underwaterCount} underwater · {errorCount}e/{warningCount}w";

            var md = new StringBuilder();
            md.Append("## Cross-Catalog Goods & Industry Economy Network Matrix\n\n");
            md.Append($"- **Score:** Grade {grade} ({networkScore}%) — {errorCount} error(s), {warningCount} warning(s)\n");
            md.Append($"- **Packs:** {totalPacks} pack(s) ({goodsPackCount} goods / {recipePackCount} recipe / {hullPackCount} hull layup)\n");
            md.Append($"- **Commodities:** {totalGoods} total ({activeGoodCount} active in crafting / {unusedGoodCount} trade-only) · {resilience.RawCount} raw / {resilience.IntermediateCount} intermediate / {resilience.FinishedCount} finished\n");
            string deepTag = !string.IsNullOrEmpty(rep.DeepestCommodityId) ? $" ({rep.DeepestCommodityId})" : string.Empty;
            string facTag = rep.FacilityTags.Count > 0 ? string.Join(", ", rep.FacilityTags) : "none";
            md.Append($"- **Supply Topology:** {totalRecipes} recipe(s) ({standardRecipeCount} manufacturing / {hullKitRecipeCount} hull kits) · max depth {resilience.MaxChainDepth}{deepTag} · {chokepointCount} chokepoint(s) · {underwaterCount} underwater · {cycleCount} cycle(s) · facilities: {facTag}");

            if (rep.Packs.Count > 0)
            {
                md.Append("\n\n### Economy Packs (Weakest First)\n\n");
                md.Append("| Pack | Kind | Entries | Underwater | Unpriced / Zero | Avg Margin | Work Units |\n");
                md.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rep.Packs.Count; i++)
                {
                    var pr = rep.Packs[i];
                    string marginStr = pr.AverageMarginPct.ToString("0.0", CultureInfo.InvariantCulture);
                    md.Append($"\n| `{pr.PackId}` | {pr.PackKind} | {pr.EntryCount} | {pr.UnderwaterCount} | {pr.UnpricedRefCount} | {marginStr}% | {pr.TotalWorkUnits} |");
                }
            }

            if (rep.Findings.Count > 0)
            {
                md.Append("\n\n### Findings\n");
                for (int i = 0; i < rep.Findings.Count; i++)
                {
                    var f = rep.Findings[i];
                    md.Append($"\n- **[{f.Severity.ToUpperInvariant()} / {f.Code}]** {f.Message}");
                }
            }

            rep.MarkdownReport = md.ToString();
            return rep;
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

    public sealed class StudioSupplyChainResilienceFinding
    {
        public string Code = string.Empty;
        public string Severity = "warn";
        public string TargetId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioSupplyChainResilienceReport
    {
        public int RecipeCount;
        public int RawCount;
        public int IntermediateCount;
        public int FinishedCount;
        public int TotalEdgeCount;
        public int MaxChainDepth;
        public string DeepestCommodityId = string.Empty;
        public readonly List<string> CycleCommodityIds = new List<string>();
        public readonly List<string> ChokepointCommodityIds = new List<string>();
        public readonly List<string> UnderwaterRecipeIds = new List<string>();
        public readonly List<string> ZeroWorkRecipeIds = new List<string>();
        public readonly List<string> RunawayRecipeIds = new List<string>();
        public readonly List<string> UnpricedCommodities = new List<string>();
        public int ErrorCount;
        public int WarnCount;
        public int ResilienceScore = 100;
        public string Grade = "A";
        public bool Resilient;
        public readonly List<StudioSupplyChainResilienceFinding> Findings = new List<StudioSupplyChainResilienceFinding>();
        public string Summary = string.Empty;
    }
}
