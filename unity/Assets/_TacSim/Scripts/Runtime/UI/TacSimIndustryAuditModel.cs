// Unity Content Studio Industry Recipe Facility Load & Margin Balance Auditor
// — parity with web/src/lib/content/industry-facility-audit.ts (PR 43).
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
        public double MedianCrPerHour;
        public readonly List<StudioIndustryFacilitySummary> Facilities = new List<StudioIndustryFacilitySummary>();
        public readonly List<StudioIndustryFinding> Findings = new List<StudioIndustryFinding>();
        public int BalanceScore = 100;
    }

    public static class TacSimIndustryAuditModel
    {
        private sealed class EvalRow
        {
            public string Id;
            public string Label;
            public readonly List<string> Requires = new List<string>();
            public int WorkUnits;
            public double GrossMarginCr;
            public double MarginPct;
            public double CrPerHour;
            public int InputCount;
            public int OutputCount;
            public int UnknownCount;
        }

        public static StudioIndustryAuditReport Audit(JsonNode doc, IReadOnlyList<StudioGoodEntry> goods)
        {
            var rep = new StudioIndustryAuditReport();
            var entries = doc != null && doc.IsObject ? doc["entries"].AsObject() : null;
            if (entries == null) return rep;

            var evals = new List<EvalRow>();
            foreach (var kv in entries)
            {
                if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "recipe") continue;
                var def = kv.Value["def"];
                var econ = TacSimComponentStudioModel.ComputeRecipeEconomics(def, goods);
                var row = new EvalRow
                {
                    Id = kv.Key,
                    Label = def.Str("label", kv.Key),
                    WorkUnits = econ.WorkUnits,
                    GrossMarginCr = econ.GrossMarginCr,
                    MarginPct = econ.MarginPct,
                    CrPerHour = econ.ValuePerWorkUnitCr,
                    InputCount = econ.Inputs.Count,
                    OutputCount = econ.Outputs.Count,
                    UnknownCount = econ.UnknownCommodities.Count,
                };
                var reqs = def["requires"].AsArray();
                if (reqs != null)
                {
                    for (int i = 0; i < reqs.Count; i++)
                    {
                        string r = reqs[i].AsString();
                        if (!string.IsNullOrWhiteSpace(r)) row.Requires.Add(r);
                    }
                }
                evals.Add(row);
            }

            if (evals.Count == 0) return rep;
            rep.RecipeCount = evals.Count;

            var posRates = new List<double>();
            for (int i = 0; i < evals.Count; i++)
            {
                if (evals[i].UnknownCount == 0 && evals[i].CrPerHour > 0.0)
                    posRates.Add(evals[i].CrPerHour);
            }
            posRates.Sort();
            double med = 0.0;
            if (posRates.Count > 0)
            {
                int mid = posRates.Count / 2;
                med = posRates.Count % 2 == 1 ? posRates[mid] : (posRates[mid - 1] + posRates[mid]) * 0.5;
            }
            rep.MedianCrPerHour = Math.Round(med, 1);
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
                if (hasGoods && ev.UnknownCount == 0 && ev.GrossMarginCr < 0.0)
                {
                    rep.UnderwaterCount++;
                    errors++;
                    rep.Findings.Add(new StudioIndustryFinding { Severity = "error", Code = "UNDERWATER_RECIPE", RecipeId = ev.Id, Label = ev.Label, Message = $"{ev.Label} runs underwater ({ev.GrossMarginCr:0.##} cr)." });
                }
                else if (hasGoods && ev.UnknownCount == 0 && ev.CrPerHour > outlierCap)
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
                    AvgMarginPct = Math.Round(acc.mSum / acc.count, 1),
                    AvgCrPerHour = Math.Round(acc.rSum / acc.count, 1),
                });
            }

            rep.BalanceScore = Math.Max(0, 100 - errors * 15 - warnings * 6);
            return rep;
        }

        public static JsonNode RebalanceWorkUnits(JsonNode doc, string recipeId, IReadOnlyList<StudioGoodEntry> goods, out int nextWorkUnits, double targetCrPerHour = 120.0)
        {
            nextWorkUnits = 1;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var entry = next["entries"].IsObject ? next["entries"][recipeId] : null;
            if (entry == null || !entry.IsObject || entry.Str("kind", string.Empty) != "recipe") return doc;
            var def = entry["def"];
            var econ = TacSimComponentStudioModel.ComputeRecipeEconomics(def, goods);
            double baseVal = econ.GrossMarginCr > 0.0 ? econ.GrossMarginCr : econ.OutputValueCr;
            nextWorkUnits = Math.Max(1, (int)Math.Round(baseVal / Math.Max(10.0, targetCrPerHour)));
            def["work_units"] = JsonNode.FromLong(nextWorkUnits);
            return next;
        }
    }
}
