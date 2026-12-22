// Unity Content Studio Industry Recipe Facility Load, Canonical Schema & Margin Balance Auditor
// The scores here are advice. In parity with web/src/lib/content/industry-facility-audit.ts.
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioIndustryFacilitySummary
    {
        public string Facility = string.Empty;
        public int RecipeCount;
        public int TotalWorkUnits;
        public double AvgMarginPct;
        public double AvgCrPerHour;
    }

    public sealed class StudioIndustryFinding
    {
        public string Severity = "warning";
        public string Code = string.Empty;
        public string RecipeId = string.Empty;
        public string Label = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioIndustryAuditReport
    {
        public int RecipeCount;
        public int UnderwaterCount;
        public int OutlierCount;
        public int ErrorCount;
        public int WarningCount;
        public double MedianCrPerHour;
        public readonly List<StudioIndustryFacilitySummary> Facilities = new List<StudioIndustryFacilitySummary>();
        public readonly List<StudioIndustryFinding> Findings = new List<StudioIndustryFinding>();
        public int BalanceScore = 100;
    }

    public static class TacSimIndustryAuditModel
    {
        public const int MaxRecipeLines = 16;
        public const long MaxRecipeUnits = 1000000000L;

        private sealed class EvalRow
        {
            public string Id;
            public string Label;
            public readonly List<string> Requires = new List<string>();
            public long RawWorkUnits;
            public int WorkUnits;
            public string OutputLots;
            public readonly List<string> DuplicateIo = new List<string>();
            public readonly List<string> NonPositiveUnitComms = new List<string>();
            public readonly List<string> OverMaxUnitComms = new List<string>();
            public readonly List<string> SelfCycleComms = new List<string>();
            public bool OutputsKit;
            public double GrossMarginCr;
            public double MarginPct;
            public double CrPerHour;
            public int InputCount;
            public int OutputCount;
            public int UnknownCount;
        }

        private static void CollectDuplicateCommodities(JsonNode arrNode, List<string> dupsOut)
        {
            var arr = arrNode.AsArray();
            if (arr == null) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < arr.Count; i++)
            {
                if (!arr[i].IsObject) continue;
                string comm = arr[i].Str("commodity", string.Empty).Trim();
                if (string.IsNullOrEmpty(comm)) continue;
                if (!seen.Add(comm) && !dupsOut.Contains(comm)) dupsOut.Add(comm);
            }
        }

        private static void CollectNonPositiveUnits(JsonNode arrNode, List<string> badOut)
        {
            var arr = arrNode.AsArray();
            if (arr == null) return;
            for (int i = 0; i < arr.Count; i++)
            {
                if (!arr[i].IsObject) continue;
                string comm = arr[i].Str("commodity", string.Empty).Trim();
                double units = arr[i].Double("units", 0.0);
                if (!string.IsNullOrEmpty(comm) && units <= 0.0 && !badOut.Contains(comm))
                    badOut.Add(comm);
            }
        }

        private static void CollectOverMaxUnits(JsonNode arrNode, List<string> badOut)
        {
            var arr = arrNode.AsArray();
            if (arr == null) return;
            for (int i = 0; i < arr.Count; i++)
            {
                if (!arr[i].IsObject) continue;
                string comm = arr[i].Str("commodity", string.Empty).Trim();
                double units = arr[i].Double("units", 0.0);
                if (!string.IsNullOrEmpty(comm) && units > MaxRecipeUnits && !badOut.Contains(comm))
                    badOut.Add(comm);
            }
        }

        private static void CollectSelfCycle(JsonNode inputsNode, JsonNode outputsNode, List<string> overlapOut)
        {
            var ins = inputsNode.AsArray();
            var outs = outputsNode.AsArray();
            if (ins == null || outs == null) return;
            var inSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ins.Count; i++)
            {
                if (!ins[i].IsObject) continue;
                string comm = ins[i].Str("commodity", string.Empty).Trim();
                if (!string.IsNullOrEmpty(comm)) inSet.Add(comm);
            }
            for (int i = 0; i < outs.Count; i++)
            {
                if (!outs[i].IsObject) continue;
                string comm = outs[i].Str("commodity", string.Empty).Trim();
                if (!string.IsNullOrEmpty(comm) && inSet.Contains(comm) && !overlapOut.Contains(comm))
                    overlapOut.Add(comm);
            }
        }

        public static StudioIndustryAuditReport Audit(JsonNode doc, IReadOnlyList<StudioGoodEntry> goods)
        {
            var rep = new StudioIndustryAuditReport();
            var entries = doc != null && doc.IsObject ? doc["entries"].AsObject() : null;
            if (entries == null) return rep;

            var goodLookup = new Dictionary<string, StudioGoodEntry>(StringComparer.Ordinal);
            if (goods != null)
            {
                for (int i = 0; i < goods.Count; i++)
                    goodLookup[goods[i].Id] = goods[i];
            }

            bool IsKitCommodity(string cid)
            {
                if (cid.StartsWith("tacsim.hull_kit.", StringComparison.Ordinal)) return true;
                return goodLookup.TryGetValue(cid, out var meta) &&
                       string.Equals(meta.GoodClass, "kit", StringComparison.Ordinal);
            }

            var evals = new List<EvalRow>();
            foreach (var kv in entries)
            {
                if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "recipe") continue;
                var def = kv.Value["def"];
                var econ = TacSimComponentStudioModel.ComputeRecipeEconomics(def, goods);
                string rawLabel = def.Str("label", string.Empty);
                bool outputsKit = false;
                for (int oi = 0; oi < econ.Outputs.Count; oi++)
                {
                    if (IsKitCommodity(econ.Outputs[oi].Commodity))
                    {
                        outputsKit = true;
                        break;
                    }
                }
                var row = new EvalRow
                {
                    Id = kv.Key,
                    Label = !string.IsNullOrEmpty(rawLabel) ? rawLabel : kv.Key,
                    RawWorkUnits = def.Long("work_units", 0L),
                    WorkUnits = econ.WorkUnits,
                    OutputLots = def["output_lots"] != null && def["output_lots"].Kind == JsonKind.String
                        ? def.Str("output_lots", string.Empty)
                        : null,
                    OutputsKit = outputsKit,
                    GrossMarginCr = econ.GrossMarginCr,
                    MarginPct = econ.MarginPct,
                    CrPerHour = econ.ValuePerWorkUnitCr,
                    InputCount = econ.Inputs.Count,
                    OutputCount = econ.Outputs.Count,
                    UnknownCount = econ.UnknownCommodities.Count,
                };
                CollectDuplicateCommodities(def["inputs"], row.DuplicateIo);
                CollectDuplicateCommodities(def["outputs"], row.DuplicateIo);
                CollectNonPositiveUnits(def["inputs"], row.NonPositiveUnitComms);
                CollectNonPositiveUnits(def["outputs"], row.NonPositiveUnitComms);
                CollectOverMaxUnits(def["inputs"], row.OverMaxUnitComms);
                CollectOverMaxUnits(def["outputs"], row.OverMaxUnitComms);
                CollectSelfCycle(def["inputs"], def["outputs"], row.SelfCycleComms);
                var reqs = def["requires"].AsArray();
                if (reqs != null)
                {
                    var seenReqs = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < reqs.Count; i++)
                    {
                        string r = reqs[i].AsString().Trim();
                        if (!string.IsNullOrEmpty(r) && seenReqs.Add(r)) row.Requires.Add(r);
                    }
                }
                evals.Add(row);
            }

            if (evals.Count == 0) return rep;
            rep.RecipeCount = evals.Count;

            var posRates = new List<double>();
            for (int i = 0; i < evals.Count; i++)
            {
                if (!evals[i].OutputsKit && evals[i].UnknownCount == 0 && evals[i].CrPerHour > 0.0)
                    posRates.Add(evals[i].CrPerHour);
            }
            posRates.Sort();
            double med = 0.0;
            if (posRates.Count > 0)
            {
                int mid = posRates.Count / 2;
                med = posRates.Count % 2 == 1 ? posRates[mid] : (posRates[mid - 1] + posRates[mid]) * 0.5;
            }
            rep.MedianCrPerHour = Math.Round(med, 1, MidpointRounding.AwayFromZero);
            double outlierCap = posRates.Count >= 3 ? Math.Max(500.0, rep.MedianCrPerHour * 3.0) : 500.0;

            bool hasGoods = goods != null && goods.Count > 0;
            var facAcc = new Dictionary<string, (int count, int wu, double mSum, double rSum)>(StringComparer.Ordinal);
            int errors = 0;
            int warnings = 0;

            for (int i = 0; i < evals.Count; i++)
            {
                var ev = evals[i];
                var facs = ev.Requires.Count > 0 ? ev.Requires : new List<string> { "unassigned" };
                for (int f = 0; f < facs.Count; f++)
                {
                    string fac = facs[f];
                    facAcc.TryGetValue(fac, out var cur);
                    facAcc[fac] = (cur.count + 1, cur.wu + ev.WorkUnits, cur.mSum + ev.MarginPct, cur.rSum + ev.CrPerHour);
                }

                if (ev.InputCount == 0 || ev.OutputCount == 0)
                {
                    errors++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "error", Code = "EMPTY_RECIPE_IO", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} missing inputs or outputs." });
                }
                if (ev.InputCount > MaxRecipeLines || ev.OutputCount > MaxRecipeLines)
                {
                    errors++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "error", Code = "TOO_MANY_RECIPE_LINES", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} exceeds loader limit of {MaxRecipeLines} lines per side." });
                }
                if (ev.RawWorkUnits <= 0L)
                {
                    errors++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "error", Code = "NON_POSITIVE_WORK_UNITS", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} has non-positive work_units ({ev.RawWorkUnits})." });
                }
                else if (ev.RawWorkUnits > MaxRecipeUnits)
                {
                    errors++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "error", Code = "WORK_UNITS_EXCEEDS_MAX", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} work_units ({ev.RawWorkUnits}) exceeds loader max {MaxRecipeUnits}." });
                }
                if (ev.DuplicateIo.Count > 0)
                {
                    warnings++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "warning", Code = "DUPLICATE_RECIPE_IO", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} repeats commodity line(s): {string.Join(", ", ev.DuplicateIo)}." });
                }
                if (ev.NonPositiveUnitComms.Count > 0)
                {
                    errors++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "error", Code = "NON_POSITIVE_IO_UNITS", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} has non-positive units on: {string.Join(", ", ev.NonPositiveUnitComms)}." });
                }
                if (ev.OverMaxUnitComms.Count > 0)
                {
                    errors++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "error", Code = "IO_UNITS_EXCEEDS_MAX", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} exceeds loader max {MaxRecipeUnits} units on: {string.Join(", ", ev.OverMaxUnitComms)}." });
                }
                if (ev.SelfCycleComms.Count > 0)
                {
                    warnings++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "warning", Code = "SELF_CYCLE_RECIPE", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} lists {string.Join(", ", ev.SelfCycleComms)} in both inputs and outputs." });
                }
                if (ev.OutputLots != null && ev.OutputLots != "pooled" && ev.OutputLots != "each")
                {
                    errors++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "error", Code = "INVALID_OUTPUT_LOTS", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} has invalid output_lots \"{ev.OutputLots}\"." });
                }
                if (ev.Requires.Count == 0)
                {
                    warnings++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "warning", Code = "MISSING_FACILITY_REQ", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} declares no required facility." });
                }
                if (hasGoods && ev.UnknownCount > 0)
                {
                    warnings++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "warning", Code = "UNPRICED_COMMODITY", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} references unpriced commodity." });
                }
                if (!ev.OutputsKit && hasGoods && ev.UnknownCount == 0 && ev.GrossMarginCr < 0.0)
                {
                    rep.UnderwaterCount++;
                    warnings++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "warning", Code = "UNDERWATER_RECIPE", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} runs underwater at global reference prices ({ev.GrossMarginCr:0.##} cr)." });
                }
                else if (!ev.OutputsKit && hasGoods && ev.UnknownCount == 0 && ev.CrPerHour > outlierCap)
                {
                    rep.OutlierCount++;
                    warnings++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "warning", Code = "CR_PER_HOUR_OUTLIER", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} yields {ev.CrPerHour:0.#} cr/hr (> {outlierCap:0} ceiling)." });
                }
            }

            var keys = new List<string>(facAcc.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                var acc = facAcc[keys[i]];
                rep.Facilities.Add(new StudioIndustryFacilitySummary
                {
                    Facility = keys[i],
                    RecipeCount = acc.count,
                    TotalWorkUnits = acc.wu,
                    AvgMarginPct = Math.Round(acc.mSum / acc.count, 1, MidpointRounding.AwayFromZero),
                    AvgCrPerHour = Math.Round(acc.rSum / acc.count, 1, MidpointRounding.AwayFromZero),
                });
            }

            rep.ErrorCount = errors;
            rep.WarningCount = warnings;
            rep.BalanceScore = Math.Max(0, 100 - errors * 15 - warnings * 6);
            return rep;
        }

        // =========================================================================
        // Industry Recipe Archetype Presets & Supply-Chain Bottleneck Balancer (PR 151)
        // =========================================================================

        public sealed class StudioSupplyBottleneckRow
        {
            public string Commodity = string.Empty;
            public double ProducedPerHour;
            public double ConsumedPerHour;
            public double NetPerHour;
            public int CoveragePct;
            public bool Bottlenecked;
            public int ProducerCount;
            public int ConsumerCount;
        }

        public sealed class StudioSupplyBottleneckReport
        {
            public readonly List<StudioSupplyBottleneckRow> Intermediates = new List<StudioSupplyBottleneckRow>();
            public int BottleneckCount;
            public string WorstBottleneckCommodity = string.Empty;
            public int BalancedChainScore = 100;
        }

        private static JsonNode MakeIoLine(string commodity, long units)
        {
            var obj = JsonNode.NewObject();
            obj["commodity"] = JsonNode.FromString(commodity);
            obj["units"] = JsonNode.FromLong(units);
            return obj;
        }

        public static JsonNode StampIndustryRecipePreset(JsonNode doc, string presetId, out string createdRecipeId)
        {
            createdRecipeId = string.Empty;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!next["entries"].IsObject) next["entries"] = JsonNode.NewObject();
            var entries = next["entries"].AsObject();

            string baseId;
            string label;
            string facility;
            string outputLots;
            long workUnits;
            var ins = JsonNode.NewArray();
            var outs = JsonNode.NewArray();

            switch (presetId)
            {
                case "alloy_smelting":
                    baseId = "alloy_smelting";
                    label = "Structural Alloy Smelting";
                    facility = "tacsim.works";
                    outputLots = "pooled";
                    workUnits = 4L;
                    ins.AsArray().Add(MakeIoLine("metals", 5L));
                    ins.AsArray().Add(MakeIoLine("carbon_ore", 2L));
                    outs.AsArray().Add(MakeIoLine("structural_alloys", 4L));
                    break;
                case "munitions_run":
                    baseId = "munitions_run";
                    label = "105 mm HE Munitions Run";
                    facility = "tacsim.works";
                    outputLots = "pooled";
                    workUnits = 45L;
                    ins.AsArray().Add(MakeIoLine("structural_alloys", 1L));
                    ins.AsArray().Add(MakeIoLine("carbon_ore", 1L));
                    ins.AsArray().Add(MakeIoLine("volatiles", 1L));
                    outs.AsArray().Add(MakeIoLine("ammo_he_105", 40L));
                    break;
                case "cannon_assembly":
                    baseId = "cannon_assembly";
                    label = "105 mm Cannon Mount Assembly";
                    facility = "tacsim.yard";
                    outputLots = "each";
                    workUnits = 120L;
                    ins.AsArray().Add(MakeIoLine("structural_alloys", 20L));
                    ins.AsArray().Add(MakeIoLine("industrial_parts", 15L));
                    outs.AsArray().Add(MakeIoLine("tacsim.part.weapon.cannon_105", 1L));
                    break;
                default:
                    baseId = "ore_milling";
                    label = "Metal Ore Milling";
                    facility = "tacsim.works";
                    outputLots = "pooled";
                    workUnits = 2L;
                    ins.AsArray().Add(MakeIoLine("metal_ore", 10L));
                    outs.AsArray().Add(MakeIoLine("metals", 4L));
                    break;
            }

            string id = baseId;
            if (entries.ContainsKey(id))
            {
                int suffix = 2;
                while (entries.ContainsKey(baseId + "_" + suffix)) suffix++;
                id = baseId + "_" + suffix;
            }
            createdRecipeId = id;

            var def = JsonNode.NewObject();
            def["label"] = JsonNode.FromString(label);
            var reqs = JsonNode.NewArray();
            reqs.AsArray().Add(JsonNode.FromString(facility));
            def["requires"] = reqs;
            def["work_units"] = JsonNode.FromLong(workUnits);
            def["output_lots"] = JsonNode.FromString(outputLots);
            def["inputs"] = ins;
            def["outputs"] = outs;

            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString("recipe");
            entry["def"] = def;
            entries[id] = entry;
            return next;
        }

        public static StudioSupplyBottleneckReport AnalyzeSupplyChainBottlenecks(JsonNode doc)
        {
            var rep = new StudioSupplyBottleneckReport();
            var entries = doc != null && doc.IsObject ? doc["entries"].AsObject() : null;
            if (entries == null) return rep;

            var flow = new Dictionary<string, (double prod, double cons, int prodCount, int consCount)>(StringComparer.Ordinal);
            foreach (var kv in entries)
            {
                if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "recipe") continue;
                var def = kv.Value["def"];
                if (!def.IsObject) continue;
                double wu = Math.Max(1.0, def.Double("work_units", 1.0));

                var ins = def["inputs"].AsArray();
                if (ins != null)
                {
                    var seenIn = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < ins.Count; i++)
                    {
                        if (!ins[i].IsObject) continue;
                        string comm = ins[i].Str("commodity", string.Empty).Trim();
                        double u = Math.Max(0.0, ins[i].Double("units", 0.0));
                        if (string.IsNullOrEmpty(comm) || u <= 0.0) continue;
                        flow.TryGetValue(comm, out var cur);
                        int nextCons = seenIn.Add(comm) ? cur.consCount + 1 : cur.consCount;
                        flow[comm] = (cur.prod, cur.cons + (u / wu), cur.prodCount, nextCons);
                    }
                }

                var outs = def["outputs"].AsArray();
                if (outs != null)
                {
                    var seenOut = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < outs.Count; i++)
                    {
                        if (!outs[i].IsObject) continue;
                        string comm = outs[i].Str("commodity", string.Empty).Trim();
                        double u = Math.Max(0.0, outs[i].Double("units", 0.0));
                        if (string.IsNullOrEmpty(comm) || u <= 0.0) continue;
                        flow.TryGetValue(comm, out var cur);
                        int nextProd = seenOut.Add(comm) ? cur.prodCount + 1 : cur.prodCount;
                        flow[comm] = (cur.prod + (u / wu), cur.cons, nextProd, cur.consCount);
                    }
                }
            }

            var keys = new List<string>(flow.Keys);
            keys.Sort(StringComparer.Ordinal);
            int worstPct = int.MaxValue;
            for (int i = 0; i < keys.Count; i++)
            {
                string comm = keys[i];
                var f = flow[comm];
                if (f.prodCount <= 0 || f.consCount <= 0) continue;
                int cov = f.cons > 0.0
                    ? Math.Min(999, (int)Math.Round((f.prod / f.cons) * 100.0, MidpointRounding.AwayFromZero))
                    : 100;
                bool bn = f.prod + 1e-9 < f.cons;
                if (bn)
                {
                    rep.BottleneckCount++;
                    if (cov < worstPct)
                    {
                        worstPct = cov;
                        rep.WorstBottleneckCommodity = comm;
                    }
                }
                rep.Intermediates.Add(new StudioSupplyBottleneckRow
                {
                    Commodity = comm,
                    ProducedPerHour = Math.Round(f.prod, 2, MidpointRounding.AwayFromZero),
                    ConsumedPerHour = Math.Round(f.cons, 2, MidpointRounding.AwayFromZero),
                    NetPerHour = Math.Round(f.prod - f.cons, 2, MidpointRounding.AwayFromZero),
                    CoveragePct = cov,
                    Bottlenecked = bn,
                    ProducerCount = f.prodCount,
                    ConsumerCount = f.consCount,
                });
            }

            rep.BalancedChainScore = rep.Intermediates.Count == 0
                ? 100
                : Math.Max(0, 100 - rep.BottleneckCount * 20);
            return rep;
        }

        // =========================================================================
        // Industry facility and supply-chain advice (PR 213, Engine #95)
        // =========================================================================

        public sealed class StudioIndustryReadinessFinding
        {
            public string Severity = "warning";
            public string Code = string.Empty;
            public string RecipeId = string.Empty;
            public string Label = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioIndustryPackReadinessReport
        {
            public StudioIndustryAuditReport Audit = new StudioIndustryAuditReport();
            public StudioSupplyChainGraph Supply = new StudioSupplyChainGraph();
            public StudioSupplyBottleneckReport Bottlenecks = new StudioSupplyBottleneckReport();
            public int RecipeCount;
            public int FacilityCount;
            public int CommodityCount;
            public int EdgeCount;
            public int IntermediateCount;
            public int BottleneckCount;
            public int UnderwaterCount;
            public int OutlierCount;
            public int UnpricedCommodityCount;
            public int MaxChainDepth;
            public readonly List<string> BomCycleCommodities = new List<string>();
            public double AverageMarginPct;
            public double MedianCrPerHour;
            public int TotalErrors;
            public int TotalWarnings;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public readonly List<StudioIndustryReadinessFinding> Findings = new List<StudioIndustryReadinessFinding>();
            public string NextPriorityAction = string.Empty;
        }

        private static string GradeFromReadinessScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        private static List<string> ExtractValidCommodities(JsonNode arrNode)
        {
            var res = new List<string>();
            var arr = arrNode != null ? arrNode.AsArray() : null;
            if (arr == null) return res;
            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] == null || !arr[i].IsObject) continue;
                string comm = arr[i].Str("commodity", string.Empty).Trim();
                if (!string.IsNullOrEmpty(comm)) res.Add(comm);
            }
            return res;
        }

        public static StudioIndustryPackReadinessReport AnalyzePackReadiness(
            JsonNode doc,
            IReadOnlyList<StudioGoodEntry> goods)
        {
            var audit = Audit(doc, goods);
            var supply = TacSimSupplyChainModel.Build(doc, goods);
            var bottlenecks = AnalyzeSupplyChainBottlenecks(doc);

            var selfCycleCommsAll = new HashSet<string>(StringComparer.Ordinal);

            var entries = doc != null && doc.IsObject ? doc["entries"].AsObject() : null;
            if (entries != null)
            {
                foreach (var kv in entries)
                {
                    if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "recipe") continue;
                    var def = kv.Value["def"];
                    if (!def.IsObject) continue;
                    var inComms = ExtractValidCommodities(def["inputs"]);
                    var outComms = ExtractValidCommodities(def["outputs"]);
                    var inSet = new HashSet<string>(inComms, StringComparer.Ordinal);
                    for (int i = 0; i < outComms.Count; i++)
                    {
                        if (inSet.Contains(outComms[i])) selfCycleCommsAll.Add(outComms[i]);
                    }
                }
            }

            var producedSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < supply.Recipes.Count; i++)
            {
                var rec = supply.Recipes[i];
                for (int o = 0; o < rec.Outputs.Count; o++)
                {
                    var ol = rec.Outputs[o];
                    if (!string.IsNullOrEmpty(ol.Commodity) && ol.Units > 0.0)
                        producedSet.Add(ol.Commodity);
                }
            }
            var producedSorted = new List<string>(producedSet);
            producedSorted.Sort(StringComparer.Ordinal);

            int maxChainDepth = 0;
            var rep = new StudioIndustryPackReadinessReport
            {
                Audit = audit,
                Supply = supply,
                Bottlenecks = bottlenecks,
                RecipeCount = audit.RecipeCount,
                FacilityCount = audit.Facilities.Count,
                CommodityCount = supply.Commodities.Count,
                EdgeCount = supply.EdgeCount,
                IntermediateCount = bottlenecks.Intermediates.Count,
                BottleneckCount = bottlenecks.BottleneckCount,
                UnderwaterCount = audit.UnderwaterCount,
                OutlierCount = audit.OutlierCount,
                UnpricedCommodityCount = supply.UnpricedCommodities.Count,
                AverageMarginPct = supply.AverageMarginPct,
                MedianCrPerHour = audit.MedianCrPerHour,
            };

            StudioSupplyChainGraph supplyNoSelfLoop = supply;
            if (selfCycleCommsAll.Count > 0)
            {
                supplyNoSelfLoop = new StudioSupplyChainGraph
                {
                    BestMarginRecipeId = supply.BestMarginRecipeId,
                    AverageMarginPct = supply.AverageMarginPct,
                    EdgeCount = supply.EdgeCount,
                };
                supplyNoSelfLoop.Commodities.AddRange(supply.Commodities);
                supplyNoSelfLoop.UnderwaterRecipeIds.AddRange(supply.UnderwaterRecipeIds);
                supplyNoSelfLoop.UnpricedCommodities.AddRange(supply.UnpricedCommodities);
                for (int i = 0; i < supply.Recipes.Count; i++)
                {
                    var rec = supply.Recipes[i];
                    var outSet = new HashSet<string>(StringComparer.Ordinal);
                    for (int o = 0; o < rec.Outputs.Count; o++) outSet.Add(rec.Outputs[o].Commodity);
                    var cloneRec = new StudioSupplyRecipeNode
                    {
                        Id = rec.Id,
                        Label = rec.Label,
                        WorkUnits = rec.WorkUnits,
                        InputCostCr = rec.InputCostCr,
                        OutputValueCr = rec.OutputValueCr,
                        GrossMarginCr = rec.GrossMarginCr,
                        MarginPct = rec.MarginPct,
                        Underwater = rec.Underwater,
                    };
                    for (int ii = 0; ii < rec.Inputs.Count; ii++)
                    {
                        if (!outSet.Contains(rec.Inputs[ii].Commodity))
                            cloneRec.Inputs.Add(rec.Inputs[ii]);
                    }
                    cloneRec.Outputs.AddRange(rec.Outputs);
                    supplyNoSelfLoop.Recipes.Add(cloneRec);
                }
            }

            for (int i = 0; i < producedSorted.Count; i++)
            {
                string comm = producedSorted[i];
                var bom = TacSimSupplyChainModel.ExpandBom(supplyNoSelfLoop, comm, 1.0);
                if (bom.ChainDepth > maxChainDepth) maxChainDepth = bom.ChainDepth;
                if (bom.HasCycle)
                    rep.BomCycleCommodities.Add(comm);
            }
            rep.MaxChainDepth = maxChainDepth;

            for (int i = 0; i < audit.Findings.Count; i++)
            {
                var f = audit.Findings[i];
                rep.Findings.Add(new StudioIndustryReadinessFinding
                {
                    Severity = f.Severity,
                    Code = f.Code,
                    RecipeId = f.RecipeId,
                    Label = f.Label,
                    Message = f.Message,
                });
            }

            if (audit.RecipeCount == 0)
            {
                rep.Findings.Add(new StudioIndustryReadinessFinding
                {
                    Severity = "error",
                    Code = "EMPTY_INDUSTRY_PACK",
                    RecipeId = string.Empty,
                    Label = "Industry Pack",
                    Message = "Industry pack contains no recipes.",
                });
            }

            for (int i = 0; i < bottlenecks.Intermediates.Count; i++)
            {
                var row = bottlenecks.Intermediates[i];
                if (!row.Bottlenecked) continue;
                rep.Findings.Add(new StudioIndustryReadinessFinding
                {
                    Severity = "warning",
                    Code = "SUPPLY_CHAIN_BOTTLENECK",
                    RecipeId = string.Empty,
                    Label = row.Commodity,
                    Message = $"{row.Commodity} supply bottleneck ({row.ProducedPerHour:0.##}/hr produced vs {row.ConsumedPerHour:0.##}/hr consumed, {row.CoveragePct}% coverage).",
                });
            }

            for (int i = 0; i < rep.BomCycleCommodities.Count; i++)
            {
                string comm = rep.BomCycleCommodities[i];
                rep.Findings.Add(new StudioIndustryReadinessFinding
                {
                    Severity = "error",
                    Code = "MULTI_HOP_BOM_CYCLE",
                    RecipeId = string.Empty,
                    Label = comm,
                    Message = $"Multi-hop cyclic BOM detected for {comm}; break circular recipe dependency.",
                });
            }

            int errs = 0;
            int warns = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                var f = rep.Findings[i];
                if (f.Severity == "error") errs++;
                else warns++;
            }

            rep.TotalErrors = errs;
            rep.TotalWarnings = warns;
            rep.ReadinessScore = Math.Max(0, 100 - errs * 15 - warns * 6);
            rep.Grade = GradeFromReadinessScore(rep.ReadinessScore);
            rep.ReadyForRelease = errs == 0 && rep.ReadinessScore >= 80;

            if (errs == 0 && warns == 0)
            {
                rep.NextPriorityAction = "This audit found nothing to change.";
            }
            else if (audit.RecipeCount == 0)
            {
                rep.NextPriorityAction = "Add a recipe.";
            }
            else if (rep.BomCycleCommodities.Count > 0)
            {
                rep.NextPriorityAction = $"Break circular multi-hop BOM dependency on {rep.BomCycleCommodities[0]}.";
            }
            else if (bottlenecks.BottleneckCount > 0)
            {
                rep.NextPriorityAction = $"Expand producer capacity or tune work_units for bottlenecked intermediate {bottlenecks.WorstBottleneckCommodity}.";
            }
            else if (supply.UnpricedCommodities.Count > 0)
            {
                rep.NextPriorityAction = $"Register reference prices in market/goods.json for {supply.UnpricedCommodities.Count} unpriced commodity(s).";
            }
            else
            {
                rep.NextPriorityAction = $"Review {rep.Findings.Count} industry audit finding(s).";
            }

            return rep;
        }

    }
}
