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
