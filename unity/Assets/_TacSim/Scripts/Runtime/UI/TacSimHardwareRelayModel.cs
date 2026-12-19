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
        public readonly List<string> ArticulationNodes = new List<string>();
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
        public const int MaxMonthlyDies = 1024;
        public const int MaxDieChainLines = 4;
        public const int MaxDieChainUnits = 1000;
        public const string ForbiddenDieChainGood = "tacsim.electronics";
        public const long RequiredTankMinor = 10000000L;
        public const long RequiredFittingMinor = 10000L;
        public const long MaxFinishedMinor = 10000000000L;
        public const int MinIntegrationPermille = 1;
        public const int MaxIntegrationPermille = 999;
        public const int MaxHardwareRecipeWorkUnits = 167;
        private static readonly HashSet<string> KnownHardwareProcesses = new HashSet<string>(StringComparer.Ordinal)
        {
            "integrate", "refit", "ungovern"
        };
        public const int MaxRelayNodes = 32;
        public const int MaxRelayPairs = 64;
        public const int MaxRelayCoverage = 64;
        public const double MaxRelayCapacity = 1000000.0;
        public const int MaxRelayOperatorChars = 80;
        public const int MaxRelayLabelChars = 128;

        public static StudioGovernedHardwareReport AnalyzeGovernedHardware(
            JsonNode def,
            IReadOnlyList<StudioGoodEntry> goodsCatalog)
        {
            var report = new StudioGovernedHardwareReport();
            if (def == null || !def.IsObject) return report;

            int scale = Math.Max(0, def.Int("scale", 2));
            double divisor = Math.Pow(10.0, scale);
            report.TankUnitId = def.Str("tank", "tacsim.unit.line_tank");
            long tankMinor = def.Long("tank_minor", RequiredTankMinor);
            long fittingMinor = def.Long("fitting_minor", RequiredFittingMinor);
            long ungovernMinor = def.Long("ungovern_minor", RequiredFittingMinor);
            report.TankPriceCr = tankMinor / divisor;
            report.FittingFeeCr = fittingMinor / divisor;
            report.UngovernFeeCr = ungovernMinor / divisor;
            report.IntegrationPermille = def.Int("integration_permille", 100);

            if (tankMinor <= 0L)
                report.Warnings.Add("Tank reference price (tank_minor) must be positive.");
            if (report.FittingFeeCr < 0.0 || report.UngovernFeeCr < 0.0)
                report.Warnings.Add("Hardware fitting and ungovern fees cannot be negative.");
            if (ungovernMinor < 1L || (tankMinor > 0L && ungovernMinor > tankMinor))
                report.Warnings.Add($"Ungovern fee ({ungovernMinor} minor) must lie in 1..{tankMinor}.");
            if (fittingMinor != RequiredFittingMinor)
                report.Warnings.Add($"Fitting fee ({fittingMinor} minor) must match v1 protocol ({RequiredFittingMinor}).");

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
                    ? Math.Round((tier.CorePriceCr / report.TankPriceCr) * 100.0, 1, MidpointRounding.AwayFromZero)
                    : 0.0;
                // Matches Rust `CorePrices::integration_minor`: integer floor division `(finished_minor * integration_permille) / 1000`.
                long integrationMinor = (coreMinor[i] > 0L && report.IntegrationPermille > 0)
                    ? (coreMinor[i] * report.IntegrationPermille) / 1000L
                    : 0L;
                long dieMinor = coreMinor[i] - integrationMinor;
                tier.IntegrationFeeCr = Math.Round(integrationMinor / divisor, 2, MidpointRounding.AwayFromZero);
                tier.MonthlyCapValueCr = Math.Round(tier.MonthlyDies * tier.CorePriceCr, 0, MidpointRounding.AwayFromZero);
                if (coreMinor[i] < 1L || coreMinor[i] > MaxFinishedMinor)
                    report.Warnings.Add($"{ClassLabels[i]} core_minor ({coreMinor[i]}) must lie in 1..{MaxFinishedMinor}.");
                else if (report.IntegrationPermille >= MinIntegrationPermille &&
                         report.IntegrationPermille <= MaxIntegrationPermille &&
                         (integrationMinor < 1L || dieMinor < 1L))
                    report.Warnings.Add($"{ClassLabels[i]} core_minor ({coreMinor[i]}) splits below 1 minor unit at {report.IntegrationPermille} permille.");

                double matCost = 0.0;
                bool hasInvalidLine = false;
                bool outOfOrder = false;
                string prevGood = null;
                var seenGoods = new HashSet<string>(StringComparer.Ordinal);
                if (rawChain != null && i < rawChain.Count)
                {
                    var lines = rawChain[i].AsArray();
                    if (lines != null)
                    {
                        if (lines.Count > MaxDieChainLines)
                            report.Warnings.Add($"{ClassLabels[i]} die chain names {lines.Count} goods (loader max {MaxDieChainLines}).");
                        for (int j = 0; j < lines.Count; j++)
                        {
                            var item = lines[j];
                            if (!item.IsObject)
                            {
                                hasInvalidLine = true;
                                continue;
                            }
                            string good = item.Str("good", string.Empty).Trim();
                            int rawUnits = item.Int("units", 0);
                            if (string.IsNullOrEmpty(good) || rawUnits <= 0)
                                hasInvalidLine = true;
                            if (rawUnits > MaxDieChainUnits)
                                report.Warnings.Add($"{ClassLabels[i]} die chain \"{good}\" takes {rawUnits} units (loader max {MaxDieChainUnits}).");
                            if (string.Equals(good, ForbiddenDieChainGood, StringComparison.Ordinal))
                                report.Warnings.Add($"{ClassLabels[i]} die chain cannot require \"{ForbiddenDieChainGood}\".");
                            int units = Math.Max(0, rawUnits);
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
                            if (!string.IsNullOrEmpty(good))
                            {
                                if (!seenGoods.Add(good))
                                {
                                    report.Warnings.Add($"{ClassLabels[i]} die chain repeats commodity \"{good}\".");
                                }
                                else
                                {
                                    if (prevGood != null && string.CompareOrdinal(prevGood, good) >= 0)
                                        outOfOrder = true;
                                    prevGood = good;
                                }
                            }
                            if (prices.Count > 0 && !known && !string.IsNullOrEmpty(good))
                                report.Warnings.Add($"{ClassLabels[i]} die chain references unknown commodity \"{good}\".");
                        }
                    }
                }
                if (outOfOrder)
                    report.Warnings.Add($"{ClassLabels[i]} die chain commodities must be in strictly ascending order.");
                if (hasInvalidLine)
                    report.Warnings.Add($"{ClassLabels[i]} die chain contains a line with missing commodity or non-positive units.");

                tier.MaterialCostCr = Math.Round(matCost, 2, MidpointRounding.AwayFromZero);
                tier.GrossMarginCr = Math.Round(tier.CorePriceCr - matCost, 2, MidpointRounding.AwayFromZero);
                tier.MarginPct = tier.CorePriceCr > 0.0
                    ? Math.Round((tier.GrossMarginCr / tier.CorePriceCr) * 100.0, 1, MidpointRounding.AwayFromZero)
                    : 0.0;

                if (tier.MonthlyDies <= 0)
                    report.Warnings.Add($"{ClassLabels[i]} monthly die quota is zero.");
                else if (tier.MonthlyDies > MaxMonthlyDies)
                    report.Warnings.Add($"{ClassLabels[i]} monthly die quota ({tier.MonthlyDies}) exceeds loader max {MaxMonthlyDies}.");
                if (tier.GrossMarginCr < 0.0)
                    report.Warnings.Add($"{ClassLabels[i]} core price is below material cost.");

                report.Tiers.Add(tier);
            }

            if (report.Tiers[1].CoreMinor <= report.Tiers[0].CoreMinor ||
                report.Tiers[2].CoreMinor <= report.Tiers[1].CoreMinor)
            {
                report.Warnings.Add("Core tier prices are not strictly increasing across Classes I -> II -> III.");
            }
            if (report.Tiers[1].MonthlyDies > report.Tiers[0].MonthlyDies ||
                report.Tiers[2].MonthlyDies > report.Tiers[1].MonthlyDies)
            {
                report.Warnings.Add("Monthly die quotas increase on a higher hardware class.");
            }
            if (report.IntegrationPermille < MinIntegrationPermille || report.IntegrationPermille > MaxIntegrationPermille)
            {
                report.Warnings.Add($"Integration markup ({report.IntegrationPermille} permille) must lie in {MinIntegrationPermille}..{MaxIntegrationPermille}.");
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
            res.ScaleClass2 = Math.Round(res.WorkUnits[1] / baseU, 2, MidpointRounding.AwayFromZero);
            res.ScaleClass3 = Math.Round(res.WorkUnits[2] / baseU, 2, MidpointRounding.AwayFromZero);
            if (!KnownHardwareProcesses.Contains(res.Process))
                res.Warnings.Add($"Unknown hardware process \"{res.Process}\" (expected integrate, refit, ungovern).");
            if (res.WorkUnits[0] <= 0 || res.WorkUnits[1] <= 0 || res.WorkUnits[2] <= 0)
                res.Warnings.Add("Every hardware class should require at least 1 work unit.");
            if (res.WorkUnits[0] > MaxHardwareRecipeWorkUnits || res.WorkUnits[1] > MaxHardwareRecipeWorkUnits || res.WorkUnits[2] > MaxHardwareRecipeWorkUnits)
                res.Warnings.Add($"Hardware recipe work units exceed loader max {MaxHardwareRecipeWorkUnits} (weekly cycle).");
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
            if (field == "monthly_dies")
                cur[classIndex] = Math.Max(1L, Math.Min(MaxMonthlyDies, nextValue));
            else if (field == "work_units")
                cur[classIndex] = Math.Max(1L, Math.Min(MaxHardwareRecipeWorkUnits, nextValue));
            else
                cur[classIndex] = Math.Max(1L, Math.Min(MaxFinishedMinor, nextValue));
            var arr = JsonNode.NewArray();
            for (int i = 0; i < 3; i++) arr.Add(JsonNode.FromLong(cur[i]));
            def[field] = arr;
            return clone;
        }

        public static JsonNode MutateDieChainLine(
            JsonNode doc,
            string entryId,
            int classIndex,
            string actionType,
            int lineIndex = -1,
            string good = null,
            int? units = null)
        {
            if (doc == null || !doc.IsObject || classIndex < 0 || classIndex > 2) return doc;
            var clone = doc.Clone();
            var entry = clone["entries"][entryId];
            if (!entry.IsObject || !entry["def"].IsObject) return doc;
            var def = entry["def"];

            var buckets = new List<(string good, int units)>[3];
            var rawChain = def["die_chain"].AsArray();
            for (int i = 0; i < 3; i++)
            {
                buckets[i] = new List<(string, int)>();
                if (rawChain != null && i < rawChain.Count)
                {
                    var arr = rawChain[i].AsArray();
                    if (arr != null)
                    {
                        for (int j = 0; j < arr.Count; j++)
                        {
                            if (!arr[j].IsObject) continue;
                            buckets[i].Add((arr[j].Str("good", string.Empty).Trim(), Math.Max(1, Math.Min(MaxDieChainUnits, arr[j].Int("units", 1)))));
                        }
                    }
                }
            }

            var bucket = buckets[classIndex];
            if (actionType == "add")
            {
                string g = !string.IsNullOrWhiteSpace(good) ? good.Trim() : "strategic_ore";
                if (string.Equals(g, ForbiddenDieChainGood, StringComparison.Ordinal)) return doc;
                int clamped = Math.Max(1, Math.Min(MaxDieChainUnits, units ?? 1));
                int matchIdx = bucket.FindIndex(l => string.Equals(l.good, g, StringComparison.Ordinal));
                if (matchIdx >= 0 || bucket.Count >= MaxDieChainLines) return doc;
                bucket.Add((g, clamped));
                bucket.Sort((a, b) => string.CompareOrdinal(a.good, b.good));
            }
            else if (actionType == "update" && lineIndex >= 0 && lineIndex < bucket.Count)
            {
                var cur = bucket[lineIndex];
                string nextG = good != null ? good.Trim() : cur.good;
                if (string.IsNullOrEmpty(nextG) || string.Equals(nextG, ForbiddenDieChainGood, StringComparison.Ordinal)) return doc;
                int nextU = units.HasValue ? Math.Max(1, Math.Min(MaxDieChainUnits, units.Value)) : cur.units;
                bucket[lineIndex] = (nextG, nextU);
                var merged = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int k = 0; k < bucket.Count; k++)
                {
                    string gk = bucket[k].good;
                    merged[gk] = Math.Min(MaxDieChainUnits, (merged.TryGetValue(gk, out int prevU) ? prevU : 0) + bucket[k].units);
                }
                var sortedKeys = new List<string>(merged.Keys);
                sortedKeys.Sort(StringComparer.Ordinal);
                bucket.Clear();
                for (int k = 0; k < sortedKeys.Count && k < MaxDieChainLines; k++)
                    bucket.Add((sortedKeys[k], merged[sortedKeys[k]]));
            }
            else if (actionType == "remove" && lineIndex >= 0 && lineIndex < bucket.Count)
            {
                bucket.RemoveAt(lineIndex);
            }

            var nextChain = JsonNode.NewArray();
            for (int i = 0; i < 3; i++)
            {
                var tierArr = JsonNode.NewArray();
                for (int j = 0; j < buckets[i].Count; j++)
                {
                    var obj = JsonNode.NewObject();
                    obj.AsObject()["good"] = JsonNode.FromString(buckets[i][j].good);
                    obj.AsObject()["units"] = JsonNode.FromLong(buckets[i][j].units);
                    tierArr.AsArray().Add(obj);
                }
                nextChain.AsArray().Add(tierArr);
            }
            def.AsObject()["die_chain"] = nextChain;
            return clone;
        }

        public static JsonNode RepairGovernedHardware(
            JsonNode doc,
            string entryId,
            IReadOnlyList<StudioGoodEntry> goodsCatalog,
            out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc["entries"].IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var clone = doc.Clone();
            var entry = clone["entries"][entryId];
            if (!entry.IsObject || !entry["def"].IsObject) return doc;
            string kind = entry.Str("kind", string.Empty);
            var def = entry["def"];
            var defObj = def.AsObject();

            if (kind == "hardware_recipe")
            {
                long[] rawWu = ReadThreeLongs(def["work_units"], 1L, 2L, 4L);
                long[] nextWu =
                {
                    Math.Max(1L, Math.Min(MaxHardwareRecipeWorkUnits, rawWu[0])),
                    Math.Max(1L, Math.Min(MaxHardwareRecipeWorkUnits, rawWu[1])),
                    Math.Max(1L, Math.Min(MaxHardwareRecipeWorkUnits, rawWu[2])),
                };
                if (nextWu[1] < nextWu[0]) nextWu[1] = nextWu[0];
                if (nextWu[2] < nextWu[1]) nextWu[2] = nextWu[1];
                if (nextWu[0] != rawWu[0] || nextWu[1] != rawWu[1] || nextWu[2] != rawWu[2])
                {
                    var arr = JsonNode.NewArray();
                    for (int i = 0; i < 3; i++) arr.AsArray().Add(JsonNode.FromLong(nextWu[i]));
                    defObj["work_units"] = arr;
                    fixedCount++;
                }
                return fixedCount > 0 ? clone : doc;
            }

            if (kind != "hardware_catalogue") return doc;

            int scale = Math.Max(0, def.Int("scale", 2));
            double divisor = Math.Pow(10.0, scale);
            var prices = new Dictionary<string, double>(StringComparer.Ordinal);
            if (goodsCatalog != null)
            {
                for (int i = 0; i < goodsCatalog.Count; i++)
                    prices[goodsCatalog[i].Id] = goodsCatalog[i].ReferenceMajor;
            }

            long rawTankMinor = def.Long("tank_minor", RequiredTankMinor);
            if (rawTankMinor <= 0L)
            {
                defObj["tank_minor"] = JsonNode.FromLong(RequiredTankMinor);
                rawTankMinor = RequiredTankMinor;
                fixedCount++;
            }
            long rawFitting = def.Long("fitting_minor", RequiredFittingMinor);
            if (rawFitting != RequiredFittingMinor)
            {
                defObj["fitting_minor"] = JsonNode.FromLong(RequiredFittingMinor);
                fixedCount++;
            }
            long rawUngovern = def.Long("ungovern_minor", RequiredFittingMinor);
            if (rawUngovern < 1L || rawUngovern > rawTankMinor)
            {
                long nextUngovern = rawUngovern > 0L ? Math.Min(rawTankMinor, rawUngovern) : RequiredFittingMinor;
                defObj["ungovern_minor"] = JsonNode.FromLong(Math.Max(1L, nextUngovern));
                fixedCount++;
            }

            int rawPerm = def.Int("integration_permille", 100);
            int clampedPerm = Math.Max(MinIntegrationPermille, Math.Min(MaxIntegrationPermille, rawPerm));
            if (clampedPerm != rawPerm)
            {
                defObj["integration_permille"] = JsonNode.FromLong(clampedPerm);
                fixedCount++;
            }

            var rawChain = def["die_chain"].AsArray();
            var nextChain = JsonNode.NewArray();
            double[] matCostsCr = new double[3];
            bool chainChanged = rawChain == null || rawChain.Count != 3;
            for (int i = 0; i < 3; i++)
            {
                var inputOrder = new List<string>();
                var sums = new Dictionary<string, int>(StringComparer.Ordinal);
                var lines = (rawChain != null && i < rawChain.Count) ? rawChain[i].AsArray() : null;
                if (lines != null)
                {
                    for (int j = 0; j < lines.Count; j++)
                    {
                        if (!lines[j].IsObject) { chainChanged = true; continue; }
                        string g = lines[j].Str("good", string.Empty).Trim();
                        int rawU = lines[j].Int("units", 1);
                        int u = Math.Max(1, Math.Min(MaxDieChainUnits, rawU));
                        if (string.IsNullOrEmpty(g) || string.Equals(g, ForbiddenDieChainGood, StringComparison.Ordinal)) { chainChanged = true; continue; }
                        if (u != rawU) chainChanged = true;
                        if (sums.ContainsKey(g)) { chainChanged = true; sums[g] = Math.Min(MaxDieChainUnits, sums[g] + u); }
                        else { inputOrder.Add(g); sums[g] = u; }
                    }
                }
                var sortedOrder = new List<string>(inputOrder);
                sortedOrder.Sort(StringComparer.Ordinal);
                if (sortedOrder.Count > MaxDieChainLines) chainChanged = true;
                for (int j = 0; j < sortedOrder.Count && j < inputOrder.Count; j++)
                {
                    if (!string.Equals(sortedOrder[j], inputOrder[j], StringComparison.Ordinal))
                    {
                        chainChanged = true;
                        break;
                    }
                }
                var tierArr = JsonNode.NewArray();
                double cost = 0.0;
                for (int j = 0; j < sortedOrder.Count && j < MaxDieChainLines; j++)
                {
                    string g = sortedOrder[j];
                    int u = sums[g];
                    if (prices.TryGetValue(g, out double p)) cost += p * u;
                    var obj = JsonNode.NewObject();
                    obj.AsObject()["good"] = JsonNode.FromString(g);
                    obj.AsObject()["units"] = JsonNode.FromLong(u);
                    tierArr.AsArray().Add(obj);
                }
                matCostsCr[i] = cost;
                nextChain.AsArray().Add(tierArr);
            }
            if (chainChanged)
            {
                defObj["die_chain"] = nextChain;
                fixedCount++;
            }

            long[] rawDies = ReadThreeLongs(def["monthly_dies"], 64L, 16L, 4L);
            long[] nextDies =
            {
                Math.Max(1L, Math.Min(MaxMonthlyDies, rawDies[0])),
                Math.Max(1L, Math.Min(MaxMonthlyDies, rawDies[1])),
                Math.Max(1L, Math.Min(MaxMonthlyDies, rawDies[2])),
            };
            if (nextDies[1] > nextDies[0]) nextDies[0] = nextDies[1];
            if (nextDies[2] > nextDies[1]) nextDies[1] = nextDies[2];
            if (nextDies[1] > nextDies[0]) nextDies[0] = nextDies[1];
            if (nextDies[0] != rawDies[0] || nextDies[1] != rawDies[1] || nextDies[2] != rawDies[2])
            {
                var arr = JsonNode.NewArray();
                for (int i = 0; i < 3; i++) arr.AsArray().Add(JsonNode.FromLong(nextDies[i]));
                defObj["monthly_dies"] = arr;
                fixedCount++;
            }

            long[] rawCores = ReadThreeLongs(def["core_minor"], 300000L, 800000L, 2500000L);
            long[] nextCores =
            {
                Math.Max(100L, Math.Min(MaxFinishedMinor, rawCores[0])),
                Math.Max(100L, Math.Min(MaxFinishedMinor, rawCores[1])),
                Math.Max(100L, Math.Min(MaxFinishedMinor, rawCores[2])),
            };
            long minForSplit = (1000L + clampedPerm - 1L) / Math.Max(1, clampedPerm);
            for (int i = 0; i < 3; i++)
            {
                long minForMargin = (long)Math.Ceiling(matCostsCr[i] * 1.2 * divisor);
                if (nextCores[i] < minForMargin) nextCores[i] = Math.Min(MaxFinishedMinor, minForMargin);
                if (nextCores[i] < minForSplit) nextCores[i] = Math.Min(MaxFinishedMinor, minForSplit);
            }
            if (nextCores[1] <= nextCores[0]) nextCores[1] = Math.Min(MaxFinishedMinor, nextCores[0] + Math.Max(10000L, (long)Math.Round(nextCores[0] * 0.5, MidpointRounding.AwayFromZero)));
            if (nextCores[2] <= nextCores[1]) nextCores[2] = Math.Min(MaxFinishedMinor, nextCores[1] + Math.Max(10000L, (long)Math.Round(nextCores[1] * 0.5, MidpointRounding.AwayFromZero)));
            if (nextCores[0] != rawCores[0] || nextCores[1] != rawCores[1] || nextCores[2] != rawCores[2])
            {
                var arr = JsonNode.NewArray();
                for (int i = 0; i < 3; i++) arr.AsArray().Add(JsonNode.FromLong(nextCores[i]));
                defObj["core_minor"] = arr;
                fixedCount++;
            }

            return fixedCount > 0 ? clone : doc;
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

            if (string.IsNullOrWhiteSpace(report.OperatorName) || report.OperatorName.Length > MaxRelayOperatorChars)
                report.Warnings.Add($"Relay operator_name must be 1..{MaxRelayOperatorChars} chars.");
            if (nodeIds.Count > MaxRelayNodes)
                report.Warnings.Add($"Relay network defines {nodeIds.Count} nodes (loader max {MaxRelayNodes}).");
            if (pairsObj != null && pairsObj.Count > MaxRelayPairs)
                report.Warnings.Add($"Relay network defines {pairsObj.Count} pairs (loader max {MaxRelayPairs}).");

            var seenPairKeys = new HashSet<string>(StringComparer.Ordinal);
            var seenHalfIds = new HashSet<string>(StringComparer.Ordinal);
            if (pairsObj != null)
            {
                foreach (var kv in pairsObj)
                {
                    var p = kv.Value;
                    if (!p.IsObject) continue;
                    double cap = Math.Max(0.0, p.Double("capacity_units_per_ic_second", 0.0));
                    string policy = p.Str("class_policy", "exchange");
                    var halves = p["halves"].AsArray();
                    string halfAId = halves != null && halves.Count > 0 ? halves[0].Str("id", string.Empty).Trim() : string.Empty;
                    string halfBId = halves != null && halves.Count > 1 ? halves[1].Str("id", string.Empty).Trim() : string.Empty;
                    if (!string.IsNullOrEmpty(halfAId) && !seenHalfIds.Add(halfAId))
                        report.Warnings.Add($"Relay pair \"{kv.Key}\" reuses half identity \"{halfAId}\".");
                    if (!string.IsNullOrEmpty(halfBId) && !seenHalfIds.Add(halfBId))
                        report.Warnings.Add($"Relay pair \"{kv.Key}\" reuses half identity \"{halfBId}\".");
                    string nodeA = halves != null && halves.Count > 0 ? halves[0].Str("node", string.Empty) : string.Empty;
                    string nodeB = halves != null && halves.Count > 1 ? halves[1].Str("node", string.Empty) : string.Empty;
                    bool selfLoop = !string.IsNullOrEmpty(nodeA) && string.Equals(nodeA, nodeB, StringComparison.Ordinal);
                    bool broken = string.IsNullOrEmpty(nodeA) || string.IsNullOrEmpty(nodeB) ||
                                  nodesObj == null || !nodesObj.ContainsKey(nodeA) || !nodesObj.ContainsKey(nodeB) || selfLoop;
                    if (selfLoop)
                    {
                        report.Warnings.Add($"Relay pair \"{kv.Key}\" loops node \"{nodeA}\" to itself.");
                    }
                    else if (broken)
                    {
                        report.Warnings.Add($"Relay pair \"{kv.Key}\" references missing endpoint.");
                    }
                    else
                    {
                        string pairKey = string.CompareOrdinal(nodeA, nodeB) < 0 ? (nodeA + "::" + nodeB) : (nodeB + "::" + nodeA);
                        if (!seenPairKeys.Add(pairKey))
                        {
                            report.Warnings.Add($"Relay pair \"{kv.Key}\" duplicates existing link between \"{nodeA}\" and \"{nodeB}\".");
                        }
                        else
                        {
                            degree[nodeA]++;
                            degree[nodeB]++;
                            adj[nodeA].Add(nodeB);
                            adj[nodeB].Add(nodeA);
                        }
                        bw[nodeA] += cap;
                        bw[nodeB] += cap;
                    }
                    if (cap <= 0.0) report.Warnings.Add($"Relay pair \"{kv.Key}\" has zero bandwidth.");
                    else if (cap > MaxRelayCapacity) report.Warnings.Add($"Relay pair \"{kv.Key}\" capacity ({cap:0}) exceeds loader max {MaxRelayCapacity:0}.");
                    if (!broken) report.TotalBandwidth += cap;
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
                string nodeLabel = raw.Str("label", id);
                if (string.IsNullOrWhiteSpace(nodeLabel) || nodeLabel.Length > MaxRelayLabelChars)
                    report.Warnings.Add($"Relay node \"{id}\" label must be 1..{MaxRelayLabelChars} chars.");
                if (covCount > MaxRelayCoverage)
                    report.Warnings.Add($"Relay node \"{id}\" lists {covCount} covered rooms (loader max {MaxRelayCoverage}).");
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

            int CountComponents(string excluded)
            {
                var vis = new HashSet<string>(StringComparer.Ordinal);
                int c = 0;
                for (int i = 0; i < nodeIds.Count; i++)
                {
                    string start = nodeIds[i];
                    if (start == excluded || degree[start] == 0 || !vis.Add(start)) continue;
                    c++;
                    var q = new Queue<string>();
                    q.Enqueue(start);
                    while (q.Count > 0)
                    {
                        string cur = q.Dequeue();
                        foreach (var nxt in adj[cur])
                            if (nxt != excluded && vis.Add(nxt)) q.Enqueue(nxt);
                    }
                }
                return c;
            }

            if (nodeIds.Count >= 3)
            {
                int baseComps = CountComponents(null);
                for (int i = 0; i < nodeIds.Count; i++)
                {
                    string cand = nodeIds[i];
                    if (degree[cand] < 2) continue;
                    if (CountComponents(cand) > baseComps)
                        report.ArticulationNodes.Add(cand);
                }
            }

            if (!string.IsNullOrEmpty(hubId) && report.ArticulationNodes.Contains(hubId))
                report.SinglePointOfFailureNode = hubId;
            else if (report.ArticulationNodes.Count > 0)
                report.SinglePointOfFailureNode = report.ArticulationNodes[0];

            if (!string.IsNullOrEmpty(report.SinglePointOfFailureNode))
                report.Warnings.Add($"Hub \"{report.SinglePointOfFailureNode}\" is a single point of failure.");
            for (int i = 0; i < report.ArticulationNodes.Count; i++)
            {
                if (report.ArticulationNodes[i] != report.SinglePointOfFailureNode)
                    report.Warnings.Add($"Relay node \"{report.ArticulationNodes[i]}\" is an additional bridge single point of failure.");
            }

            return report;
        }

        public sealed class StudioRelayNodeOutageImpact
        {
            public string FailedNodeId = string.Empty;
            public int RemainingNodeCount;
            public int MaxRemainingPairs;
            public int SurvivingReachablePairs;
            public double PairRetentionPct;
            public double SurvivingBandwidth;
            public double BandwidthRetentionPct;
            public int SurvivingComponents;
            public int IsolatedSurvivors;
            public bool PartitionsNetwork;
        }

        public sealed class StudioRelayFailoverReport
        {
            public int NodeCount;
            public double BaselineBandwidth;
            public int BaselineReachablePairs;
            public int TotalPossiblePairs;
            public readonly List<StudioRelayNodeOutageImpact> Scenarios = new List<StudioRelayNodeOutageImpact>();
            public StudioRelayNodeOutageImpact SelectedScenario;
            public string WorstCaseNodeId = string.Empty;
            public double WorstPairRetentionPct = 100.0;
            public double WorstBandwidthRetentionPct = 100.0;
            public int ResilienceScore;
            public string Grade = "FRAGILE";
        }

        public static StudioRelayFailoverReport SimulateRelayFailover(JsonNode def, string failedNodeId = null)
        {
            var report = new StudioRelayFailoverReport();
            if (def == null || !def.IsObject) return report;

            var nodesObj = def["nodes"].AsObject();
            var pairsObj = def["pairs"].AsObject();
            var nodeIds = new List<string>();
            if (nodesObj != null)
            {
                foreach (var kv in nodesObj) nodeIds.Add(kv.Key);
                nodeIds.Sort(StringComparer.Ordinal);
            }
            var nodeSet = new HashSet<string>(nodeIds, StringComparer.Ordinal);
            var adj = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < nodeIds.Count; i++) adj[nodeIds[i]] = new HashSet<string>(StringComparer.Ordinal);

            var validLinks = new List<(string a, string b, double cap)>();
            double baselineBw = 0.0;
            if (pairsObj != null)
            {
                foreach (var kv in pairsObj)
                {
                    var p = kv.Value;
                    if (!p.IsObject) continue;
                    double cap = Math.Max(0.0, p.Double("capacity_units_per_ic_second", 0.0));
                    var halves = p["halves"].AsArray();
                    string a = halves != null && halves.Count > 0 ? halves[0].Str("node", string.Empty) : string.Empty;
                    string b = halves != null && halves.Count > 1 ? halves[1].Str("node", string.Empty) : string.Empty;
                    if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || string.Equals(a, b, StringComparison.Ordinal) ||
                        !nodeSet.Contains(a) || !nodeSet.Contains(b))
                        continue;
                    baselineBw += cap;
                    validLinks.Add((a, b, cap));
                    adj[a].Add(b);
                    adj[b].Add(a);
                }
            }

            (int reachablePairs, int components, int isolated) MeasureGraph(string excluded)
            {
                var vis = new HashSet<string>(StringComparer.Ordinal);
                int pairs = 0;
                int comps = 0;
                int iso = 0;
                for (int i = 0; i < nodeIds.Count; i++)
                {
                    string start = nodeIds[i];
                    if (start == excluded || !vis.Add(start)) continue;
                    comps++;
                    int size = 0;
                    var q = new Queue<string>();
                    q.Enqueue(start);
                    while (q.Count > 0)
                    {
                        string cur = q.Dequeue();
                        size++;
                        foreach (var nxt in adj[cur])
                            if (nxt != excluded && vis.Add(nxt)) q.Enqueue(nxt);
                    }
                    if (size == 1) iso++;
                    pairs += (size * (size - 1)) / 2;
                }
                return (pairs, comps, iso);
            }

            int n = nodeIds.Count;
            report.NodeCount = n;
            report.BaselineBandwidth = baselineBw;
            report.TotalPossiblePairs = (n * (n - 1)) / 2;
            var baseline = MeasureGraph(null);
            report.BaselineReachablePairs = baseline.reachablePairs;

            StudioRelayNodeOutageImpact worst = null;
            for (int i = 0; i < nodeIds.Count; i++)
            {
                string cand = nodeIds[i];
                int remNodes = Math.Max(0, n - 1);
                int maxRemPairs = (remNodes * (remNodes - 1)) / 2;
                var after = MeasureGraph(cand);
                double pairPct = maxRemPairs > 0
                    ? Math.Round((after.reachablePairs / (double)maxRemPairs) * 100.0, 1, MidpointRounding.AwayFromZero)
                    : (remNodes <= 1 ? 100.0 : 0.0);
                double survBw = 0.0;
                for (int j = 0; j < validLinks.Count; j++)
                {
                    if (!string.Equals(validLinks[j].a, cand, StringComparison.Ordinal) &&
                        !string.Equals(validLinks[j].b, cand, StringComparison.Ordinal))
                        survBw += validLinks[j].cap;
                }
                double bwPct = baselineBw > 0.0
                    ? Math.Round((survBw / baselineBw) * 100.0, 1, MidpointRounding.AwayFromZero)
                    : 0.0;
                bool partitions = remNodes >= 2 && after.components > Math.Max(1, baseline.components);

                var scenario = new StudioRelayNodeOutageImpact
                {
                    FailedNodeId = cand,
                    RemainingNodeCount = remNodes,
                    MaxRemainingPairs = maxRemPairs,
                    SurvivingReachablePairs = after.reachablePairs,
                    PairRetentionPct = pairPct,
                    SurvivingBandwidth = survBw,
                    BandwidthRetentionPct = bwPct,
                    SurvivingComponents = after.components,
                    IsolatedSurvivors = after.isolated,
                    PartitionsNetwork = partitions,
                };
                report.Scenarios.Add(scenario);
                if (worst == null ||
                    scenario.PairRetentionPct < worst.PairRetentionPct ||
                    (scenario.PairRetentionPct == worst.PairRetentionPct &&
                     scenario.BandwidthRetentionPct < worst.BandwidthRetentionPct))
                {
                    worst = scenario;
                }
            }

            string cleanTarget = !string.IsNullOrWhiteSpace(failedNodeId) ? failedNodeId.Trim() : string.Empty;
            StudioRelayNodeOutageImpact matched = null;
            if (!string.IsNullOrEmpty(cleanTarget))
            {
                for (int i = 0; i < report.Scenarios.Count; i++)
                {
                    if (string.Equals(report.Scenarios[i].FailedNodeId, cleanTarget, StringComparison.Ordinal))
                    {
                        matched = report.Scenarios[i];
                        break;
                    }
                }
            }
            report.SelectedScenario = matched ?? worst;
            report.WorstCaseNodeId = worst != null ? worst.FailedNodeId : string.Empty;
            report.WorstPairRetentionPct = worst != null ? worst.PairRetentionPct : (n < 2 ? 100.0 : 0.0);
            report.WorstBandwidthRetentionPct = worst != null ? worst.BandwidthRetentionPct : (n < 2 ? 100.0 : 0.0);
            report.ResilienceScore = n >= 3
                ? Math.Max(0, Math.Min(100, (int)Math.Round(report.WorstPairRetentionPct * 0.7 + report.WorstBandwidthRetentionPct * 0.3, MidpointRounding.AwayFromZero)))
                : (baseline.reachablePairs > 0 ? 50 : 0);
            report.Grade = report.ResilienceScore >= 75 ? "RESILIENT" : report.ResilienceScore >= 40 ? "DEGRADED" : "FRAGILE";
            return report;
        }

        public static JsonNode HardenRelayRedundancy(
            JsonNode def,
            out int addedPairs,
            out List<string> addedPairIds,
            int defaultCapacity = 8,
            string defaultPolicy = "exchange")
        {
            addedPairs = 0;
            addedPairIds = new List<string>();
            if (def == null || !def.IsObject) return def;
            var nodesObj = def["nodes"].AsObject();
            if (nodesObj == null || nodesObj.Count < 3) return def;

            var nodeIds = new List<string>(nodesObj.Keys);
            nodeIds.Sort(StringComparer.Ordinal);

            var clone = def.Clone();
            if (!clone["pairs"].IsObject) clone["pairs"] = JsonNode.NewObject();
            var pairsObj = clone["pairs"].AsObject();

            var degree = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < nodeIds.Count; i++) degree[nodeIds[i]] = 0;
            var existingEdges = new HashSet<string>(StringComparer.Ordinal);
            var usedHalfIds = new HashSet<string>(StringComparer.Ordinal);

            foreach (var kv in pairsObj)
            {
                var p = kv.Value;
                if (!p.IsObject) continue;
                var halves = p["halves"].AsArray();
                string hid0 = halves != null && halves.Count > 0 ? halves[0].Str("id", string.Empty).Trim() : string.Empty;
                string hid1 = halves != null && halves.Count > 1 ? halves[1].Str("id", string.Empty).Trim() : string.Empty;
                if (!string.IsNullOrEmpty(hid0)) usedHalfIds.Add(hid0);
                if (!string.IsNullOrEmpty(hid1)) usedHalfIds.Add(hid1);
                string a = halves != null && halves.Count > 0 ? halves[0].Str("node", string.Empty) : string.Empty;
                string b = halves != null && halves.Count > 1 ? halves[1].Str("node", string.Empty) : string.Empty;
                if (!string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) &&
                    !string.Equals(a, b, StringComparison.Ordinal) &&
                    degree.ContainsKey(a) && degree.ContainsKey(b))
                {
                    string key = string.CompareOrdinal(a, b) < 0 ? (a + "::" + b) : (b + "::" + a);
                    if (existingEdges.Add(key))
                    {
                        degree[a]++;
                        degree[b]++;
                    }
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

            var nonHub = new List<string>();
            for (int i = 0; i < nodeIds.Count; i++)
                if (string.IsNullOrEmpty(hubId) || !string.Equals(nodeIds[i], hubId, StringComparison.Ordinal))
                    nonHub.Add(nodeIds[i]);
            var ringOrder = nonHub.Count >= 3 ? nonHub : nodeIds;

            long cap = Math.Max(1L, Math.Min((long)MaxRelayCapacity, defaultCapacity));
            string policy = !string.IsNullOrWhiteSpace(defaultPolicy) ? defaultPolicy.Trim() : "exchange";

            string AllocateHalfId(string baseId)
            {
                if (usedHalfIds.Add(baseId)) return baseId;
                int idx = 2;
                while (!usedHalfIds.Add($"{baseId}_{idx}")) idx++;
                return $"{baseId}_{idx}";
            }

            for (int i = 0; i < ringOrder.Count; i++)
            {
                if (pairsObj.Count >= MaxRelayPairs) break;
                string u = ringOrder[i];
                string v = ringOrder[(i + 1) % ringOrder.Count];
                if (string.Equals(u, v, StringComparison.Ordinal)) continue;
                string edgeKey = string.CompareOrdinal(u, v) < 0 ? (u + "::" + v) : (v + "::" + u);
                if (existingEdges.Contains(edgeKey)) continue;

                string basePairId = $"{u}_{v}";
                string pairId = basePairId;
                int suffix = 2;
                while (pairsObj.ContainsKey(pairId))
                {
                    pairId = $"{basePairId}_{suffix}";
                    suffix++;
                }

                string halfA = AllocateHalfId($"{pairId}.{u}");
                string halfB = AllocateHalfId($"{pairId}.{v}");
                var pairNode = JsonNode.NewObject();
                pairNode["capacity_units_per_ic_second"] = JsonNode.FromLong(cap);
                pairNode["class_policy"] = JsonNode.FromString(policy);
                var halvesArr = JsonNode.NewArray();
                var ha = JsonNode.NewObject();
                ha["id"] = JsonNode.FromString(halfA);
                ha["node"] = JsonNode.FromString(u);
                var hb = JsonNode.NewObject();
                hb["id"] = JsonNode.FromString(halfB);
                hb["node"] = JsonNode.FromString(v);
                halvesArr.Add(ha);
                halvesArr.Add(hb);
                pairNode["halves"] = halvesArr;

                pairsObj[pairId] = pairNode;
                existingEdges.Add(edgeKey);
                addedPairIds.Add(pairId);
            }

            addedPairs = addedPairIds.Count;
            return addedPairs > 0 ? clone : def;
        }

        public static JsonNode HardenRelayRedundancyPack(
            JsonNode doc,
            out int addedPairs,
            int defaultCapacity = 8,
            string defaultPolicy = "exchange")
        {
            addedPairs = 0;
            if (doc == null || !doc["entries"].IsObject) return doc;
            var clone = doc.Clone();
            foreach (var kv in clone["entries"].AsObject())
            {
                if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "relay_network" && kv.Value["def"].IsObject)
                {
                    var hardened = HardenRelayRedundancy(kv.Value["def"], out int added, out _, defaultCapacity, defaultPolicy);
                    if (added > 0)
                    {
                        kv.Value["def"] = hardened;
                        addedPairs += added;
                    }
                }
            }
            return addedPairs > 0 ? clone : doc;
        }

        public sealed class StudioGovernedFabFeedstockRow
        {
            public string Good = string.Empty;
            public int TotalUnits;
        }

        public sealed class StudioGovernedFabMonthReport
        {
            public int UtilizationPct = 100;
            public int TotalDiesProduced;
            public int FullLancesOutfitted;
            public double GrossRevenueCr;
            public double MaterialSpendCr;
            public double IntegrationFeesCr;
            public double NetFabProfitCr;
            public double BlendedMarginPct;
            public readonly List<StudioGovernedFabFeedstockRow> Feedstock = new List<StudioGovernedFabFeedstockRow>();
        }

        public static JsonNode ApplyGovernedHardwarePreset(JsonNode doc, string entryId, string presetId)
        {
            if (doc == null || !doc["entries"].IsObject || string.IsNullOrEmpty(entryId) || string.IsNullOrWhiteSpace(presetId))
                return doc;
            var probe = doc["entries"][entryId];
            if (!probe.IsObject || !probe["def"].IsObject) return doc;

            long[] cores;
            long[] dies;
            int permille;
            long ungovern;
            switch (presetId.Trim())
            {
                case "concord_standard":
                    cores = new[] { 300000L, 800000L, 2500000L };
                    dies = new[] { 64L, 16L, 4L };
                    permille = 100;
                    ungovern = 10000L;
                    break;
                case "wartime_surge":
                    cores = new[] { 280000L, 720000L, 2200000L };
                    dies = new[] { 128L, 32L, 8L };
                    permille = 75;
                    ungovern = 15000L;
                    break;
                case "frontier_ration":
                    cores = new[] { 360000L, 960000L, 3200000L };
                    dies = new[] { 32L, 8L, 2L };
                    permille = 150;
                    ungovern = 25000L;
                    break;
                default:
                    return doc;
            }

            var clone = doc.Clone();
            var def = clone["entries"][entryId]["def"];
            def["scale"] = JsonNode.FromLong(2);
            if (string.IsNullOrWhiteSpace(def.Str("tank", string.Empty)))
                def["tank"] = JsonNode.FromString("tacsim.unit.line_tank");
            def["tank_minor"] = JsonNode.FromLong(RequiredTankMinor);
            def["fitting_minor"] = JsonNode.FromLong(RequiredFittingMinor);
            def["ungovern_minor"] = JsonNode.FromLong(ungovern);
            def["integration_permille"] = JsonNode.FromLong(permille);

            var cArr = JsonNode.NewArray();
            var dArr = JsonNode.NewArray();
            for (int i = 0; i < 3; i++)
            {
                cArr.Add(JsonNode.FromLong(cores[i]));
                dArr.Add(JsonNode.FromLong(dies[i]));
            }
            def["core_minor"] = cArr;
            def["monthly_dies"] = dArr;

            var chain = JsonNode.NewArray();
            int[,] chainUnits = { { 1, 1 }, { 2, 1 }, { 4, 2 } };
            for (int i = 0; i < 3; i++)
            {
                var tier = JsonNode.NewArray();
                var l1 = JsonNode.NewObject();
                l1["good"] = JsonNode.FromString("instrument_boards");
                l1["units"] = JsonNode.FromLong(chainUnits[i, 0]);
                var l2 = JsonNode.NewObject();
                l2["good"] = JsonNode.FromString("strategic_ore");
                l2["units"] = JsonNode.FromLong(chainUnits[i, 1]);
                tier.Add(l1);
                tier.Add(l2);
                chain.Add(tier);
            }
            def["die_chain"] = chain;
            return clone;
        }

        public static JsonNode ApplyHardwareRecipePreset(JsonNode doc, string entryId, string presetId)
        {
            if (doc == null || !doc["entries"].IsObject || string.IsNullOrEmpty(entryId) || string.IsNullOrWhiteSpace(presetId))
                return doc;
            var probe = doc["entries"][entryId];
            if (!probe.IsObject || !probe["def"].IsObject) return doc;

            string label, process;
            long[] wu;
            switch (presetId.Trim())
            {
                case "integrate":
                    label = "Certified governed core integration"; process = "integrate"; wu = new[] { 24L, 48L, 96L };
                    break;
                case "refit":
                    label = "Governed line-tank core fitting"; process = "refit"; wu = new[] { 1L, 2L, 4L };
                    break;
                case "ungovern":
                    label = "Core fitting without the governor"; process = "ungovern"; wu = new[] { 1L, 2L, 4L };
                    break;
                default:
                    return doc;
            }

            var clone = doc.Clone();
            var def = clone["entries"][entryId]["def"];
            def["label"] = JsonNode.FromString(label);
            def["process"] = JsonNode.FromString(process);
            var arr = JsonNode.NewArray();
            for (int i = 0; i < 3; i++) arr.Add(JsonNode.FromLong(wu[i]));
            def["work_units"] = arr;
            return clone;
        }

        public static StudioGovernedFabMonthReport SimulateGovernedFabMonth(
            JsonNode def,
            IReadOnlyList<StudioGoodEntry> goodsCatalog = null,
            int utilizationPct = 100)
        {
            int utilPct = Math.Max(10, Math.Min(100, utilizationPct));
            var hw = AnalyzeGovernedHardware(def, goodsCatalog);
            var rep = new StudioGovernedFabMonthReport { UtilizationPct = utilPct };
            double gross = 0.0, mat = 0.0, integ = 0.0;
            var feed = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < hw.Tiers.Count; i++)
            {
                var tier = hw.Tiers[i];
                int produced = (Math.Max(0, tier.MonthlyDies) * utilPct) / 100;
                rep.TotalDiesProduced += produced;
                gross += produced * tier.CorePriceCr;
                mat += produced * tier.MaterialCostCr;
                integ += produced * tier.IntegrationFeeCr;
                for (int j = 0; j < tier.DieChain.Count; j++)
                {
                    var line = tier.DieChain[j];
                    if (string.IsNullOrEmpty(line.Good) || line.Units <= 0) continue;
                    feed[line.Good] = (feed.TryGetValue(line.Good, out int cur) ? cur : 0) + produced * line.Units;
                }
            }

            rep.FullLancesOutfitted = rep.TotalDiesProduced / 4;
            rep.GrossRevenueCr = Math.Round(gross, 2, MidpointRounding.AwayFromZero);
            rep.MaterialSpendCr = Math.Round(mat, 2, MidpointRounding.AwayFromZero);
            rep.IntegrationFeesCr = Math.Round(integ, 2, MidpointRounding.AwayFromZero);
            rep.NetFabProfitCr = Math.Round(rep.GrossRevenueCr - rep.MaterialSpendCr, 2, MidpointRounding.AwayFromZero);
            rep.BlendedMarginPct = rep.GrossRevenueCr > 0.0
                ? Math.Round((rep.NetFabProfitCr / rep.GrossRevenueCr) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 0.0;

            var keys = new List<string>(feed.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
                rep.Feedstock.Add(new StudioGovernedFabFeedstockRow { Good = keys[i], TotalUnits = feed[keys[i]] });

            return rep;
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
