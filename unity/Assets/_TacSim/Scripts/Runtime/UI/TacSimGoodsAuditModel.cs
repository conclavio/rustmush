// Unity Content Studio Goods Catalog Density, Stowage & Full-Hold Economy Auditor
// — parity with web/src/lib/content/goods-catalog-audit.ts (PR 45).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioGoodsFinding
    {
        public string Severity = "warning";
        public string Code = string.Empty;
        public string GoodId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioGoodsAuditReport
    {
        public int TotalGoods;
        public int StowageClassCount;
        public string TopHoldGoodLabel = string.Empty;
        public long TopHoldValueCr;
        public readonly List<StudioGoodsFinding> Findings = new List<StudioGoodsFinding>();
        public int ErrorCount;
        public int WarningCount;
        public int EconomyScore = 100;
    }

    public static class TacSimGoodsAuditModel
    {
        public static StudioGoodsAuditReport Audit(JsonNode doc)
        {
            var rep = new StudioGoodsAuditReport();
            var goods = doc != null && doc.IsObject ? doc["goods"].AsArray() : null;
            if (goods == null || goods.Count == 0) return rep;

            rep.TotalGoods = goods.Count;
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var stowSet = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < goods.Count; i++)
            {
                var g = goods[i];
                if (!g.IsObject) continue;
                string id = g.Str("id", string.Empty).Trim();
                string label = g.Str("label", id);
                string rawStow = g.Str("stowage", string.Empty).Trim();
                string stow = string.IsNullOrEmpty(rawStow) ? "stow.bulk" : rawStow;
                string gClass = g.Str("class", "trade");
                var measures = g["measures"];
                double massKg = measures.IsObject ? measures.Double("si.mass_kg", 0.0) : 0.0;
                double volL = measures.IsObject ? measures.Double("si.volume_l", 0.0) : 0.0;
                double price = g.Double("reference_major", 0.0);
                stowSet.Add(stow);

                if (string.IsNullOrEmpty(id))
                    AddFinding(rep, "error", "EMPTY_GOOD_ID", "(empty)", $"Good entry '{label}' requires a non-empty id.");
                else if (!seenIds.Add(id))
                    AddFinding(rep, "error", "DUPLICATE_GOOD_ID", id, $"Duplicate good id '{id}'.");
                if (!string.IsNullOrEmpty(rawStow) && !rawStow.StartsWith("stow.", StringComparison.Ordinal))
                    AddFinding(rep, "warning", "UNKNOWN_STOWAGE_CLASS", id, $"{label} uses non-canonical stowage '{rawStow}'.");
                if (price <= 0.0)
                    AddFinding(rep, "error", "INVALID_PRICE", id, $"{label} has non-positive price.");
                if (massKg <= 0.0 || volL <= 0.0)
                    AddFinding(rep, "error", "INVALID_MEASURES", id, $"{label} requires positive mass and volume.");

                double safeMass = Math.Max(0.01, massKg);
                double safeVol = Math.Max(0.01, volL);
                double density = safeMass / safeVol;
                if (massKg > 0.0 && volL > 0.0 && (density > 25.0 || density < 0.01))
                    AddFinding(rep, "warning", "EXTREME_BULK_DENSITY", id, $"{label} bulk density ({density:0.##} kg/L) outside 0.01-25 kg/L.");

                var calc = TacSimContentStudioModel.ComputeHoldStowage(safeMass, safeVol, stow);
                long holdVal = (long)Math.Round(calc.DrayMaxUnits * Math.Max(0.0, price));
                if (holdVal > rep.TopHoldValueCr)
                {
                    rep.TopHoldValueCr = holdVal;
                    rep.TopHoldGoodLabel = label;
                }
                if ((stow == "stow.bulk" || stow == "stow.ore") && gClass == "trade" && holdVal > 250000L)
                    AddFinding(rep, "warning", "HIGH_HOLD_VALUE_OUTLIER", id, $"{label} fills Dray hold to {holdVal} cr.");
            }

            rep.StowageClassCount = stowSet.Count;
            rep.EconomyScore = Math.Max(0, 100 - rep.ErrorCount * 15 - rep.WarningCount * 6);
            return rep;
        }

        public static JsonNode RepairInvalidMeasures(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var goods = next["goods"].AsArray();
            if (goods == null) return next;
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < goods.Count; i++)
            {
                var g = goods[i];
                if (!g.IsObject) continue;
                string rawId = g.Str("id", string.Empty);
                string baseId = string.IsNullOrWhiteSpace(rawId) ? $"good_{i + 1}" : rawId.Trim();
                string uniqueId = baseId;
                int suffix = 2;
                while (!seenIds.Add(uniqueId)) uniqueId = $"{baseId}_{suffix++}";
                if (!string.Equals(uniqueId, rawId, StringComparison.Ordinal))
                {
                    g["id"] = JsonNode.FromString(uniqueId);
                    fixedCount++;
                }
                string rawStow = g.Str("stowage", string.Empty).Trim();
                if (!string.IsNullOrEmpty(rawStow) && !rawStow.StartsWith("stow.", StringComparison.Ordinal))
                {
                    g["stowage"] = JsonNode.FromString("stow.bulk");
                    fixedCount++;
                }
                if (g.Double("reference_major", 0.0) <= 0.0)
                {
                    g["reference_major"] = JsonNode.FromLong(10L);
                    fixedCount++;
                }
                if (!g["measures"].IsObject) g["measures"] = JsonNode.NewObject();
                var m = g["measures"];
                if (m.Double("si.mass_kg", 0.0) <= 0.0)
                {
                    m["si.mass_kg"] = JsonNode.FromLong(1000L);
                    fixedCount++;
                }
                if (m.Double("si.volume_l", 0.0) <= 0.0)
                {
                    m["si.volume_l"] = JsonNode.FromLong(1000L);
                    fixedCount++;
                }
            }
            return next;
        }

        private static void AddFinding(StudioGoodsAuditReport rep, string sev, string code, string gid, string msg)
        {
            rep.Findings.Add(new StudioGoodsFinding { Severity = sev, Code = code, GoodId = gid, Message = msg });
            if (sev == "error") rep.ErrorCount++;
            else rep.WarningCount++;
        }
    }
}
