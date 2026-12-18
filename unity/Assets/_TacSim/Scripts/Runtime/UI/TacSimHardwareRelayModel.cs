using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioDieChainLine
    {
        public string Good = string.Empty;
        public int Units;
        public double UnitPriceCr;
        public double LineTotalCr;
        public bool Known;
    }

    public sealed class StudioHardwareClassTier
    {
        public int ClassIndex;
        public string ClassLabel = string.Empty;
        public long CoreMinor;
        public double CorePriceCr;
        public double CorePctOfTank;
        public double IntegrationFeeCr;
        public int MonthlyDies;
        public double MonthlyCapValueCr;
        public double MaterialCostCr;
        public double GrossMarginCr;
        public double MarginPct;
        public readonly List<StudioDieChainLine> DieChain = new List<StudioDieChainLine>();
    }

    public sealed class StudioGovernedHardwareReport
    {
        public string TankUnitId = string.Empty;
        public double TankPriceCr;
        public double FittingFeeCr;
        public double UngovernFeeCr;
        public int IntegrationPermille;
        public readonly List<StudioHardwareClassTier> Tiers = new List<StudioHardwareClassTier>();
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioHardwareRecipeReport
    {
        public string Label = string.Empty;
        public string Process = string.Empty;
        public readonly int[] WorkUnits = new int[3];
        public double ScaleClass2;
        public double ScaleClass3;
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioRelayTopologyNode
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string PlacePack = string.Empty;
        public string PlaceEntry = string.Empty;
        public int CoveredRoomCount;
        public int StationCount;
        public int Degree;
        public double TotalBandwidth;
        public bool IsHub;
        public bool IsIsolated;
    }

    public sealed class StudioRelayTopologyLink
    {
        public string Id = string.Empty;
        public string NodeA = string.Empty;
        public string NodeB = string.Empty;
        public double CapacityUnitsPerIcSecond;
        public string ClassPolicy = "exchange";
        public bool BrokenEndpoint;
    }

    public sealed class StudioRelayNetworkReport
    {
        public string OperatorName = string.Empty;
        public readonly List<StudioRelayTopologyNode> Nodes = new List<StudioRelayTopologyNode>();
        public readonly List<StudioRelayTopologyLink> Links = new List<StudioRelayTopologyLink>();
        public double TotalBandwidth;
        public int TotalCoveredRooms;
        public int DistinctStations;
        public string SinglePointOfFailureNode = string.Empty;
        public readonly List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Pure C# parity analyzer for Governed Hardware (`hardware/governed_hardware.json`) and
    /// Entanglement Relay Networks (`relays/luna_ceres.json`) — mirrors
    /// `web/src/lib/content/hardware-relay-studio.ts`.
    /// </summary>
    public static class TacSimHardwareRelayModel
    {
        private static readonly string[] ClassLabels = { "Class I", "Class II", "Class III" };

        public static StudioGovernedHardwareReport AnalyzeGovernedHardware(
            JsonNode def,
            IReadOnlyList<StudioGoodEntry> goodsCatalog)
        {
            var report = new StudioGovernedHardwareReport();
            if (def == null || !def.IsObject) return report;

            int scale = Math.Max(0, def.Int("scale", 2));
            double divisor = Math.Pow(10.0, scale);
            report.TankUnitId = def.Str("tank", "tacsim.unit.line_tank");
            report.TankPriceCr = def.Long("tank_minor", 10000000L) / divisor;
            report.FittingFeeCr = def.Long("fitting_minor", 10000L) / divisor;
            report.UngovernFeeCr = def.Long("ungovern_minor", 10000L) / divisor;
            report.IntegrationPermille = def.Int("integration_permille", 100);

            var prices = new Dictionary<string, double>(StringComparer.Ordinal);
            if (goodsCatalog != null)
            {
                for (int i = 0; i < goodsCatalog.Count; i++)
                    prices[goodsCatalog[i].Id] = goodsCatalog[i].ReferenceMajor;
            }

            long[] coreMinor = ReadThreeLongs(def["core_minor"], 300000L, 800000L, 2500000L);
            long[] monthlyDies = ReadThreeLongs(def["monthly_dies"], 64L, 16L, 4L);
            var rawChain = def["die_chain"].AsArray();

            for (int i = 0; i < 3; i++)
            {
                var tier = new StudioHardwareClassTier
                {
                    ClassIndex = i,
                    ClassLabel = ClassLabels[i],
                    CoreMinor = coreMinor[i],
                    CorePriceCr = coreMinor[i] / divisor,
                    MonthlyDies = (int)monthlyDies[i],
                };
                tier.CorePctOfTank = report.TankPriceCr > 0.0
                    ? Math.Round((tier.CorePriceCr / report.TankPriceCr) * 100.0, 1)
                    : 0.0;
                tier.IntegrationFeeCr = Math.Round((tier.CorePriceCr * report.IntegrationPermille) / 1000.0, 2);
                tier.MonthlyCapValueCr = Math.Round(tier.MonthlyDies * tier.CorePriceCr, 0);

                double matCost = 0.0;
                if (rawChain != null && i < rawChain.Count)
                {
                    var lines = rawChain[i].AsArray();
                    if (lines != null)
                    {
                        for (int j = 0; j < lines.Count; j++)
                        {
                            var item = lines[j];
                            if (!item.IsObject) continue;
                            string good = item.Str("good", string.Empty);
                            int units = Math.Max(0, item.Int("units", 0));
                            bool known = prices.TryGetValue(good, out double unitCr);
                            double lineTotal = unitCr * units;
                            matCost += lineTotal;
                            tier.DieChain.Add(new StudioDieChainLine
                            {
                                Good = good,
                                Units = units,
                                UnitPriceCr = unitCr,
                                LineTotalCr = lineTotal,
                                Known = known,
                            });
                            if (prices.Count > 0 && !known && !string.IsNullOrEmpty(good))
                                report.Warnings.Add($"{ClassLabels[i]} die chain references unknown commodity \"{good}\".");
                        }
                    }
                }

                tier.MaterialCostCr = Math.Round(matCost, 2);
                tier.GrossMarginCr = Math.Round(tier.CorePriceCr - matCost, 2);
                tier.MarginPct = tier.CorePriceCr > 0.0
                    ? Math.Round((tier.GrossMarginCr / tier.CorePriceCr) * 100.0, 1)
                    : 0.0;

                if (tier.MonthlyDies <= 0)
                    report.Warnings.Add($"{ClassLabels[i]} monthly die quota is zero.");
                if (tier.GrossMarginCr < 0.0)
                    report.Warnings.Add($"{ClassLabels[i]} core price is below material cost.");

                report.Tiers.Add(tier);
            }

            if (report.Tiers[1].CoreMinor <= report.Tiers[0].CoreMinor ||
                report.Tiers[2].CoreMinor <= report.Tiers[1].CoreMinor)
            {
                report.Warnings.Add("Core tier prices are not strictly increasing across Classes I -> II -> III.");
            }

            return report;
        }

        public static StudioHardwareRecipeReport AnalyzeHardwareRecipe(JsonNode def)
        {
            var res = new StudioHardwareRecipeReport();
            if (def == null || !def.IsObject) return res;
            res.Label = def.Str("label", string.Empty);
            res.Process = def.Str("process", "integrate");
            long[] wu = ReadThreeLongs(def["work_units"], 1L, 2L, 4L);
            for (int i = 0; i < 3; i++) res.WorkUnits[i] = (int)wu[i];
            double baseU = Math.Max(1.0, res.WorkUnits[0]);
            res.ScaleClass2 = Math.Round(res.WorkUnits[1] / baseU, 2);
            res.ScaleClass3 = Math.Round(res.WorkUnits[2] / baseU, 2);
            if (res.WorkUnits[0] <= 0 || res.WorkUnits[1] <= 0 || res.WorkUnits[2] <= 0)
                res.Warnings.Add("Every hardware class should require at least 1 work unit.");
            if (res.WorkUnits[1] < res.WorkUnits[0] || res.WorkUnits[2] < res.WorkUnits[1])
                res.Warnings.Add("Work units decrease on a higher hardware class.");
            return res;
        }

        public static JsonNode UpdateHardwareClassTuple(
            JsonNode doc,
            string entryId,
            string field,
            int classIndex,
            long nextValue)
        {
            if (doc == null || !doc.IsObject || classIndex < 0 || classIndex > 2) return doc;
            var clone = doc.Clone();
            var entry = clone["entries"][entryId];
            if (!entry.IsObject || !entry["def"].IsObject) return doc;
            var def = entry["def"];
            long[] cur = ReadThreeLongs(def[field], 1L, 2L, 4L);
            cur[classIndex] = Math.Max(0L, nextValue);
            var arr = JsonNode.NewArray();
            for (int i = 0; i < 3; i++) arr.Add(JsonNode.FromLong(cur[i]));
            def[field] = arr;
            return clone;
        }

        public static StudioRelayNetworkReport AnalyzeRelayNetwork(JsonNode def)
        {
            var report = new StudioRelayNetworkReport();
            if (def == null || !def.IsObject) return report;
            report.OperatorName = def.Str("operator_name", "Relay Operator");

            var nodesObj = def["nodes"].AsObject();
            var pairsObj = def["pairs"].AsObject();
            var nodeIds = new List<string>();
            if (nodesObj != null)
            {
                foreach (var kv in nodesObj) nodeIds.Add(kv.Key);
                nodeIds.Sort(StringComparer.Ordinal);
            }

            var degree = new Dictionary<string, int>(StringComparer.Ordinal);
            var bw = new Dictionary<string, double>(StringComparer.Ordinal);
            var adj = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < nodeIds.Count; i++)
            {
                degree[nodeIds[i]] = 0;
                bw[nodeIds[i]] = 0.0;
                adj[nodeIds[i]] = new HashSet<string>(StringComparer.Ordinal);
            }

            if (pairsObj != null)
            {
                foreach (var kv in pairsObj)
                {
                    var p = kv.Value;
                    if (!p.IsObject) continue;
                    double cap = Math.Max(0.0, p.Double("capacity_units_per_ic_second", 0.0));
                    string policy = p.Str("class_policy", "exchange");
                    var halves = p["halves"].AsArray();
                    string nodeA = halves != null && halves.Count > 0 ? halves[0].Str("node", string.Empty) : string.Empty;
                    string nodeB = halves != null && halves.Count > 1 ? halves[1].Str("node", string.Empty) : string.Empty;
                    bool broken = string.IsNullOrEmpty(nodeA) || string.IsNullOrEmpty(nodeB) ||
                                  nodesObj == null || !nodesObj.ContainsKey(nodeA) || !nodesObj.ContainsKey(nodeB);
                    if (broken)
                    {
                        report.Warnings.Add($"Relay pair \"{kv.Key}\" references missing endpoint.");
                    }
                    else
                    {
                        degree[nodeA]++;
                        degree[nodeB]++;
                        bw[nodeA] += cap;
                        bw[nodeB] += cap;
                        adj[nodeA].Add(nodeB);
                        adj[nodeB].Add(nodeA);
                    }
                    if (cap <= 0.0) report.Warnings.Add($"Relay pair \"{kv.Key}\" has zero bandwidth.");
                    report.TotalBandwidth += cap;
                    report.Links.Add(new StudioRelayTopologyLink
                    {
                        Id = kv.Key,
                        NodeA = nodeA,
                        NodeB = nodeB,
                        CapacityUnitsPerIcSecond = cap,
                        ClassPolicy = policy,
                        BrokenEndpoint = broken,
                    });
                }
            }

            string hubId = string.Empty;
            int maxDeg = 1;
            for (int i = 0; i < nodeIds.Count; i++)
            {
                if (degree[nodeIds[i]] > maxDeg)
                {
                    maxDeg = degree[nodeIds[i]];
                    hubId = nodeIds[i];
                }
            }

            var allStations = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < nodeIds.Count; i++)
            {
                string id = nodeIds[i];
                var raw = nodesObj[id];
                var nodeStations = new HashSet<string>(StringComparer.Ordinal);
                string placePack = raw["place"].IsObject ? raw["place"].Str("pack", string.Empty) : string.Empty;
                string placeEntry = raw["place"].IsObject ? raw["place"].Str("entry", string.Empty) : string.Empty;
                if (!string.IsNullOrEmpty(placePack))
                {
                    nodeStations.Add(placePack);
                    allStations.Add(placePack);
                }
                var cov = raw["coverage"].AsArray();
                int covCount = cov != null ? cov.Count : 0;
                if (cov != null)
                {
                    for (int c = 0; c < cov.Count; c++)
                    {
                        string sp = cov[c].Str("pack", string.Empty);
                        if (!string.IsNullOrEmpty(sp))
                        {
                            nodeStations.Add(sp);
                            allStations.Add(sp);
                        }
                    }
                }
                report.TotalCoveredRooms += covCount;
                bool isolated = degree[id] == 0;
                if (isolated) report.Warnings.Add($"Relay node \"{id}\" has no active pair links.");
                report.Nodes.Add(new StudioRelayTopologyNode
                {
                    Id = id,
                    Label = raw.Str("label", id),
                    PlacePack = placePack,
                    PlaceEntry = placeEntry,
                    CoveredRoomCount = covCount,
                    StationCount = nodeStations.Count,
                    Degree = degree[id],
                    TotalBandwidth = bw[id],
                    IsHub = id == hubId,
                    IsIsolated = isolated,
                });
            }
            report.DistinctStations = allStations.Count;

            if (!string.IsNullOrEmpty(hubId) && nodeIds.Count >= 3)
            {
                var remaining = new List<string>();
                for (int i = 0; i < nodeIds.Count; i++)
                    if (nodeIds[i] != hubId) remaining.Add(nodeIds[i]);
                var visited = new HashSet<string>(StringComparer.Ordinal);
                var q = new Queue<string>();
                if (remaining.Count > 0) q.Enqueue(remaining[0]);
                while (q.Count > 0)
                {
                    string cur = q.Dequeue();
                    if (!visited.Add(cur)) continue;
                    foreach (var next in adj[cur])
                        if (next != hubId && !visited.Contains(next)) q.Enqueue(next);
                }
                if (visited.Count < remaining.Count)
                {
                    report.SinglePointOfFailureNode = hubId;
                    report.Warnings.Add($"Hub \"{hubId}\" is a single point of failure.");
                }
            }

            return report;
        }

        private static long[] ReadThreeLongs(JsonNode node, long d0, long d1, long d2)
        {
            var arr = node.AsArray();
            return new[]
            {
                arr != null && arr.Count > 0 ? arr[0].AsLong(d0) : d0,
                arr != null && arr.Count > 1 ? arr[1].AsLong(d1) : d1,
                arr != null && arr.Count > 2 ? arr[2].AsLong(d2) : d2,
            };
        }
    }
}
