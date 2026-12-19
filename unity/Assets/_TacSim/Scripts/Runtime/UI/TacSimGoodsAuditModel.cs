// Unity Content Studio Goods Catalog Density, Stowage & Full-Hold Economy Auditor
// — parity with web/src/lib/content/goods-catalog-audit.ts (PR 45).
using System;
using System.Collections.Generic;
using System.Globalization;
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

    public sealed class StudioStowageBucketSummary
    {
        public string Stowage = string.Empty;
        public int Count;
        public int AvgCrPerTonne;
    }

    public sealed class StudioGoodsAuditReport
    {
        public int TotalGoods;
        public int StowageClassCount;
        public string TopHoldGoodLabel = string.Empty;
        public long TopHoldValueCr;
        public readonly List<StudioStowageBucketSummary> StowageBuckets = new List<StudioStowageBucketSummary>();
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
            var bucketAcc = new Dictionary<string, (int count, double crPerTSum)>(StringComparer.Ordinal);
            string topHoldGoodId = string.Empty;

            for (int i = 0; i < goods.Count; i++)
            {
                var g = goods[i];
                if (!g.IsObject) continue;
                string id = g.Str("id", string.Empty).Trim();
                string rawLabel = g.Str("label", string.Empty);
                string label = string.IsNullOrWhiteSpace(rawLabel) ? id : rawLabel;
                string rawStow = g.Str("stowage", string.Empty).Trim();
                string stow = string.IsNullOrEmpty(rawStow) ? "stow.bulk" : rawStow;
                string gClass = g.Str("class", "trade");
                bool isHullKit = string.Equals(gClass, "kit", StringComparison.Ordinal) ||
                    string.Equals(stow, "stow.kit", StringComparison.Ordinal);
                var measures = g["measures"];
                double massKg = measures.IsObject ? measures.StrictDouble("si.mass_kg", 0.0) : 0.0;
                double volL = measures.IsObject ? measures.StrictDouble("si.volume_l", 0.0) : 0.0;
                double price = g.StrictDouble("reference_major", 0.0);

                if (string.IsNullOrEmpty(id))
                    AddFinding(rep, "error", "EMPTY_GOOD_ID", "(empty)", $"Good entry '{label}' requires a non-empty id.");
                else if (!seenIds.Add(id))
                    AddFinding(rep, "error", "DUPLICATE_GOOD_ID", id, $"Duplicate good id '{id}'.");
                if (!string.IsNullOrEmpty(rawStow) && !rawStow.StartsWith("stow.", StringComparison.Ordinal))
                    AddFinding(rep, "warning", "UNKNOWN_STOWAGE_CLASS", id, $"{label} uses non-canonical stowage '{rawStow}'.");
                if (price <= 0.0)
                    AddFinding(rep, "error", "INVALID_PRICE", id, $"{label} has non-positive price.");
                if (!isHullKit && (massKg <= 0.0 || volL <= 0.0))
                    AddFinding(rep, "error", "INVALID_MEASURES", id, $"{label} requires positive mass and volume.");

                double safeMass = Math.Max(0.01, massKg);
                double safeVol = Math.Max(0.01, volL);
                double density = isHullKit ? 0.0 : safeMass / safeVol;
                double crPerTonne = isHullKit
                    ? 0.0
                    : Math.Round((Math.Max(0.0, price) / safeMass) * 1000.0, 1, MidpointRounding.AwayFromZero);
                if (!isHullKit && massKg > 0.0 && volL > 0.0 && (density > 25.0 || density < 0.01))
                    AddFinding(rep, "warning", "EXTREME_BULK_DENSITY", id, string.Format(CultureInfo.InvariantCulture, "{0} bulk density ({1:0.##} kg/L) outside 0.01-25 kg/L.", label, density));

                long holdVal = 0L;
                if (!isHullKit)
                {
                    var calc = TacSimContentStudioModel.ComputeHoldStowage(safeMass, safeVol, stow);
                    holdVal = (long)Math.Round(calc.DrayMaxUnits * Math.Max(0.0, price), MidpointRounding.AwayFromZero);
                    if (holdVal > rep.TopHoldValueCr ||
                        (holdVal == rep.TopHoldValueCr && holdVal > 0 &&
                         (string.IsNullOrEmpty(topHoldGoodId) || string.CompareOrdinal(id, topHoldGoodId) < 0)))
                    {
                        rep.TopHoldValueCr = holdVal;
                        rep.TopHoldGoodLabel = label;
                        topHoldGoodId = id;
                    }
                    if ((stow == "stow.bulk" || stow == "stow.ore") && gClass == "trade" && holdVal > 250000L)
                        AddFinding(rep, "warning", "HIGH_HOLD_VALUE_OUTLIER", id, $"{label} fills Dray hold to {holdVal} cr.");
                }

                bucketAcc.TryGetValue(stow, out var acc);
                bucketAcc[stow] = (acc.count + 1, acc.crPerTSum + crPerTonne);
            }

            var stowKeys = new List<string>(bucketAcc.Keys);
            stowKeys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < stowKeys.Count; i++)
            {
                string sk = stowKeys[i];
                var acc = bucketAcc[sk];
                rep.StowageBuckets.Add(new StudioStowageBucketSummary
                {
                    Stowage = sk,
                    Count = acc.count,
                    AvgCrPerTonne = acc.count > 0 ? (int)Math.Round(acc.crPerTSum / acc.count, MidpointRounding.AwayFromZero) : 0,
                });
            }

            rep.StowageClassCount = bucketAcc.Count;
            rep.EconomyScore = Math.Max(0, 100 - rep.ErrorCount * 15 - rep.WarningCount * 6);
            return rep;
        }

        public static JsonNode RepairInvalidMeasures(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var goods = next["goods"].AsArray();
            if (goods == null) return doc;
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
                if (g.StrictDouble("reference_major", 0.0) <= 0.0)
                {
                    g["reference_major"] = JsonNode.FromLong(10L);
                    fixedCount++;
                }
                bool isHullKit = string.Equals(g.Str("class", string.Empty), "kit", StringComparison.Ordinal) ||
                    string.Equals(g.Str("stowage", string.Empty).Trim(), "stow.kit", StringComparison.Ordinal);
                if (!isHullKit)
                {
                    if (!g["measures"].IsObject) g["measures"] = JsonNode.NewObject();
                    var m = g["measures"];
                    if (m.StrictDouble("si.mass_kg", 0.0) <= 0.0)
                    {
                        m["si.mass_kg"] = JsonNode.FromLong(1000L);
                        fixedCount++;
                    }
                    if (m.StrictDouble("si.volume_l", 0.0) <= 0.0)
                    {
                        m["si.volume_l"] = JsonNode.FromLong(1000L);
                        fixedCount++;
                    }
                }
            }
            return fixedCount > 0 ? next : doc;
        }

        private static void AddFinding(StudioGoodsAuditReport rep, string sev, string code, string gid, string msg)
        {
            rep.Findings.Add(new StudioGoodsFinding { Severity = sev, Code = code, GoodId = gid, Message = msg });
            if (sev == "error") rep.ErrorCount++;
            else rep.WarningCount++;
        }

        public sealed class StudioSingleGoodHoldLoad
        {
            public string GoodId = string.Empty;
            public string Label = string.Empty;
            public int Units;
            public long HoldValueCr;
            public double MassFillPct;
            public double VolumeFillPct;
            public string LimitingFactor = "balanced";
        }

        public sealed class StudioMixedCoLoadPlan
        {
            public string DenseGoodId = string.Empty;
            public string DenseLabel = string.Empty;
            public int DenseUnits;
            public string BulkyGoodId = string.Empty;
            public string BulkyLabel = string.Empty;
            public int BulkyUnits;
            public long TotalValueCr;
            public double MassFillPct;
            public double VolumeFillPct;
            public long ValueLiftCr;
            public double ValueLiftPct;
        }

        public sealed class StudioHoldCargoPlanReport
        {
            public string HullId = "dray";
            public string HullLabel = string.Empty;
            public double MaxMassKg;
            public double MaxVolumeL;
            public int EligibleCount;
            public int WeighOutCount;
            public int CubeOutCount;
            public int BalancedCount;
            public StudioSingleGoodHoldLoad BestSingle;
            public StudioMixedCoLoadPlan BestCoLoad;
        }

        public static JsonNode StampGoodPreset(JsonNode doc, string presetId, out string createdId)
        {
            createdId = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(presetId)) return doc;

            string baseId, label, family, gClass, lUnit, qUnit, stowage, note;
            long massKg, volL, refMajor;
            switch (presetId.Trim())
            {
                case "dense_bulk_trade":
                    baseId = "alloy_ingot"; label = "refined alloy bars"; family = "structural_alloys";
                    gClass = "trade"; lUnit = "t"; qUnit = "t"; massKg = 1000; volL = 350;
                    stowage = "stow.bulk"; refMajor = 350;
                    note = "Dense trade cargo (350 L/t) that weighs out a Dray hold before cubing out.";
                    break;
                case "bulky_crated_trade":
                    baseId = "crated_machinery"; label = "crated yard assemblies"; family = "industrial_parts";
                    gClass = "trade"; lUnit = "t"; qUnit = "t"; massKg = 1000; volL = 2400;
                    stowage = "stow.bulk"; refMajor = 480;
                    note = "Low-density crated fittings (2,400 L/t) that cube out a Dray hold before weighing out.";
                    break;
                case "raw_hopper_ore":
                    baseId = "cobalt_ore"; label = "run-of-mine ore"; family = "metals";
                    gClass = "trade"; lUnit = "t"; qUnit = "t"; massKg = 1000; volL = 600;
                    stowage = "stow.ore"; refMajor = 80;
                    note = "Run-of-mine ore requiring a Dray-P ore-rated hopper (stow.ore, 600 L/t).";
                    break;
                case "munitions_crate":
                    baseId = "ammo_crate"; label = "canistered cannon rounds"; family = "munitions";
                    gClass = "trade"; lUnit = "round"; qUnit = "round"; massKg = 25; volL = 35;
                    stowage = "stow.bulk"; refMajor = 60;
                    note = "Canistered munitions lot (25 kg / 35 L per round, within Dray value bounds).";
                    break;
                default:
                    return doc;
            }

            var next = doc.Clone();
            if (!next["goods"].IsArray) next["goods"] = JsonNode.NewArray();
            var list = next["goods"].AsArray();
            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                if (!list[i].IsObject) continue;
                string id = list[i].Str("id", string.Empty).Trim();
                if (!string.IsNullOrEmpty(id)) usedIds.Add(id);
            }
            createdId = baseId;
            int suffix = 2;
            while (usedIds.Contains(createdId)) createdId = $"{baseId}_{suffix++}";

            var row = JsonNode.NewObject();
            row["id"] = JsonNode.FromString(createdId);
            row["label"] = JsonNode.FromString(label);
            row["family"] = JsonNode.FromString(family);
            row["class"] = JsonNode.FromString(gClass);
            row["ledger_unit"] = JsonNode.FromString(lUnit);
            row["quote_unit"] = JsonNode.FromString(qUnit);
            var meas = JsonNode.NewObject();
            meas["si.mass_kg"] = JsonNode.FromLong(massKg);
            meas["si.volume_l"] = JsonNode.FromLong(volL);
            row["measures"] = meas;
            row["stowage"] = JsonNode.FromString(stowage);
            row["consumable"] = JsonNode.Null;
            row["reference_major"] = JsonNode.FromLong(refMajor);
            row["note"] = JsonNode.FromString(note);
            list.Add(row);
            return next;
        }

        public static StudioHoldCargoPlanReport PlanMixedHoldCargo(JsonNode doc, string hullId = "dray")
        {
            bool isDrayP = string.Equals(hullId, "dray_p", StringComparison.Ordinal);
            double maxMassKg = isDrayP ? 86000.0 : 100000.0;
            double maxVolumeL = isDrayP ? 103200.0 : 120000.0;
            var rep = new StudioHoldCargoPlanReport
            {
                HullId = isDrayP ? "dray_p" : "dray",
                HullLabel = isDrayP ? "Dray-P (86 t / 103.2 m3)" : "Dray (100 t / 120 m3)",
                MaxMassKg = maxMassKg,
                MaxVolumeL = maxVolumeL,
            };

            var goods = doc != null && doc.IsObject ? doc["goods"].AsArray() : null;
            if (goods == null || goods.Count == 0) return rep;

            var eligible = new List<(string id, string label, double mass, double vol, double price, double density)>();
            for (int i = 0; i < goods.Count; i++)
            {
                var g = goods[i];
                if (!g.IsObject) continue;
                string id = g.Str("id", string.Empty).Trim();
                string rawLbl = g.Str("label", string.Empty).Trim();
                string label = string.IsNullOrEmpty(rawLbl) ? id : rawLbl;
                string rawStow = g.Str("stowage", string.Empty).Trim();
                string stow = string.IsNullOrEmpty(rawStow) ? "stow.bulk" : rawStow;
                string gClass = g.Str("class", "trade");
                bool accepted = stow == "stow.bulk" || (isDrayP && stow == "stow.ore");
                if (string.IsNullOrEmpty(id) || gClass == "kit" || stow == "stow.kit" || !accepted) continue;
                var measures = g["measures"];
                double massKg = measures.IsObject ? measures.StrictDouble("si.mass_kg", 0.0) : 0.0;
                double volL = measures.IsObject ? measures.StrictDouble("si.volume_l", 0.0) : 0.0;
                double price = g.StrictDouble("reference_major", 0.0);
                if (massKg <= 0.0 || volL <= 0.0 || price <= 0.0) continue;
                eligible.Add((id, label, massKg, volL, price, massKg / volL));
            }
            eligible.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
            rep.EligibleCount = eligible.Count;

            for (int i = 0; i < eligible.Count; i++)
            {
                var g = eligible[i];
                int byMass = (int)Math.Floor(maxMassKg / g.mass);
                int byVol = (int)Math.Floor(maxVolumeL / g.vol);
                int units = Math.Min(byMass, byVol);
                string lim = byMass < byVol ? "weigh_out" : byVol < byMass ? "cube_out" : "balanced";
                if (lim == "weigh_out") rep.WeighOutCount++;
                else if (lim == "cube_out") rep.CubeOutCount++;
                else rep.BalancedCount++;

                long valCr = (long)Math.Round(units * g.price, MidpointRounding.AwayFromZero);
                double massPct = Math.Round(((units * g.mass) / maxMassKg) * 100.0, 1, MidpointRounding.AwayFromZero);
                double volPct = Math.Round(((units * g.vol) / maxVolumeL) * 100.0, 1, MidpointRounding.AwayFromZero);
                if (rep.BestSingle == null ||
                    valCr > rep.BestSingle.HoldValueCr ||
                    (valCr == rep.BestSingle.HoldValueCr && string.CompareOrdinal(g.id, rep.BestSingle.GoodId) < 0))
                {
                    rep.BestSingle = new StudioSingleGoodHoldLoad
                    {
                        GoodId = g.id,
                        Label = g.label,
                        Units = units,
                        HoldValueCr = valCr,
                        MassFillPct = massPct,
                        VolumeFillPct = volPct,
                        LimitingFactor = lim,
                    };
                }
            }

            double hullDensity = maxMassKg / maxVolumeL;
            for (int di = 0; di < eligible.Count; di++)
            {
                var d = eligible[di];
                if (d.density <= hullDensity) continue;
                for (int bi = 0; bi < eligible.Count; bi++)
                {
                    var b = eligible[bi];
                    if (b.density >= hullDensity) continue;
                    double det = d.mass * b.vol - d.vol * b.mass;
                    if (det <= 0.0) continue;
                    int qD = Math.Max(0, (int)Math.Floor((maxMassKg * b.vol - maxVolumeL * b.mass) / det));
                    int qB = Math.Max(0, (int)Math.Floor((d.mass * maxVolumeL - d.vol * maxMassKg) / det));

                    void TopOff(bool denseFirst)
                    {
                        double remM = maxMassKg - (qD * d.mass + qB * b.mass);
                        double remV = maxVolumeL - (qD * d.vol + qB * b.vol);
                        if (denseFirst)
                            qD += Math.Max(0, Math.Min((int)Math.Floor(remM / d.mass), (int)Math.Floor(remV / d.vol)));
                        else
                            qB += Math.Max(0, Math.Min((int)Math.Floor(remM / b.mass), (int)Math.Floor(remV / b.vol)));
                    }

                    if (b.price >= d.price) { TopOff(false); TopOff(true); }
                    else { TopOff(true); TopOff(false); }

                    if (qD <= 0 || qB <= 0) continue;
                    double usedM = qD * d.mass + qB * b.mass;
                    double usedV = qD * d.vol + qB * b.vol;
                    long totalCr = (long)Math.Round(qD * d.price + qB * b.price, MidpointRounding.AwayFromZero);
                    double massPct = Math.Round((usedM / maxMassKg) * 100.0, 1, MidpointRounding.AwayFromZero);
                    double volPct = Math.Round((usedV / maxVolumeL) * 100.0, 1, MidpointRounding.AwayFromZero);
                    long liftCr = rep.BestSingle != null ? totalCr - rep.BestSingle.HoldValueCr : totalCr;
                    double liftPct = rep.BestSingle != null && rep.BestSingle.HoldValueCr > 0
                        ? Math.Round((liftCr / (double)rep.BestSingle.HoldValueCr) * 100.0, 1, MidpointRounding.AwayFromZero)
                        : 0.0;

                    bool better = rep.BestCoLoad == null ||
                        totalCr > rep.BestCoLoad.TotalValueCr ||
                        (totalCr == rep.BestCoLoad.TotalValueCr &&
                         (massPct + volPct) > (rep.BestCoLoad.MassFillPct + rep.BestCoLoad.VolumeFillPct));
                    if (better)
                    {
                        rep.BestCoLoad = new StudioMixedCoLoadPlan
                        {
                            DenseGoodId = d.id,
                            DenseLabel = d.label,
                            DenseUnits = qD,
                            BulkyGoodId = b.id,
                            BulkyLabel = b.label,
                            BulkyUnits = qB,
                            TotalValueCr = totalCr,
                            MassFillPct = massPct,
                            VolumeFillPct = volPct,
                            ValueLiftCr = liftCr,
                            ValueLiftPct = liftPct,
                        };
                    }
                }
            }

            return rep;
        }
    }
}
