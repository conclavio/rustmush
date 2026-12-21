// Unity Content Studio Goods Catalog Density, Stowage & Full-Hold Economy Auditor
// — parity with web/src/lib/content/goods-catalog-audit.ts (PR 45).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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

        public const double OreToRefinedMillRatio = 2.5;
        public const double TargetRefinedMarginMult = 2.85;
        public const long DrayHoldValueCeilingCr = 250000L;

        public sealed class StudioGoodsValueChainLink
        {
            public string Family = string.Empty;
            public string OreId = string.Empty;
            public string RefinedId = string.Empty;
            public double OreCrPerTonne;
            public double RefinedCrPerTonne;
            public double MillRatio;
            public int BreakEvenCrPerTonne;
            public int RecommendedRefMajor;
            public string Status = "healthy";
        }

        public sealed class StudioGoodsHoldOutlierRow
        {
            public string GoodId = string.Empty;
            public string Label = string.Empty;
            public string Stowage = "stow.bulk";
            public double ReferenceMajor;
            public int DrayMaxUnits;
            public long DrayHoldValueCr;
            public int MaxSafeRefMajor;
        }

        public sealed class StudioGoodsValueChainReport
        {
            public int TotalAnalyzedGoods;
            public int OreCount;
            public int RefinedCount;
            public int OreAvgCrPerTonne;
            public int RefinedAvgCrPerTonne;
            public double OverallRefinedToOreRatio;
            public readonly List<StudioGoodsValueChainLink> Links = new List<StudioGoodsValueChainLink>();
            public readonly List<StudioGoodsHoldOutlierRow> HoldOutliers = new List<StudioGoodsHoldOutlierRow>();
            public int HealthyLinkCount;
            public int UnderBreakEvenCount;
            public int InvertedLinkCount;
            public int HoldOutlierCount;
            public int ValueChainScore = 100;
            public string ValueChainGrade = "A";
            public bool NeedsNormalization;
        }

        public sealed class StudioGoodsPriceNormalizeResult
        {
            public int AdjustedCount;
            public readonly List<string> AdjustedGoodIds = new List<string>();
            public int ScoreBefore = 100;
            public int ScoreAfter = 100;
        }

        private sealed class ParsedValueGood
        {
            public string Id;
            public string Label;
            public string Family;
            public string GoodClass;
            public string Stowage;
            public double MassKg;
            public double VolumeL;
            public double ReferenceMajor;
            public double CrPerTonne;
            public int DrayMaxUnits;
            public long DrayHoldValueCr;
        }

        private static int CeilTick5(double val)
        {
            if (val <= 5.0) return Math.Max(1, (int)Math.Ceiling(val - 1e-9));
            return (int)Math.Ceiling((val - 1e-9) / 5.0) * 5;
        }

        private static int FloorTick5(double val)
        {
            if (val < 5.0) return Math.Max(1, (int)Math.Floor(val + 1e-9));
            return Math.Max(5, (int)Math.Floor((val + 1e-9) / 5.0) * 5);
        }

        public static StudioGoodsValueChainReport AnalyzeValueChain(JsonNode doc)
        {
            var rep = new StudioGoodsValueChainReport();
            var rawGoods = doc != null && doc.IsObject ? doc["goods"].AsArray() : null;
            if (rawGoods == null || rawGoods.Count == 0) return rep;

            var parsed = new List<ParsedValueGood>();
            for (int i = 0; i < rawGoods.Count; i++)
            {
                var g = rawGoods[i];
                if (!g.IsObject) continue;
                string id = g.Str("id", string.Empty).Trim();
                if (string.IsNullOrEmpty(id)) continue;
                string rawLabel = g.Str("label", string.Empty);
                string label = string.IsNullOrWhiteSpace(rawLabel) ? id : rawLabel;
                string family = g.Str("family", string.Empty).Trim();
                string goodClass = g.Str("class", "trade").Trim();
                string rawStow = g.Str("stowage", string.Empty).Trim();
                string stowage = string.IsNullOrEmpty(rawStow) ? "stow.bulk" : rawStow;
                if (string.Equals(goodClass, "kit", StringComparison.Ordinal) ||
                    string.Equals(stowage, "stow.kit", StringComparison.Ordinal))
                    continue;
                bool isMunitions = string.Equals(family, "munitions", StringComparison.Ordinal) ||
                    (g.ContainsKey("munitions") && !g["munitions"].IsNull);
                if (isMunitions) continue;

                var measures = g["measures"];
                double massKg = measures.IsObject ? measures.StrictDouble("si.mass_kg", 0.0) : 0.0;
                double volL = measures.IsObject ? measures.StrictDouble("si.volume_l", 0.0) : 0.0;
                double price = g.StrictDouble("reference_major", 0.0);
                if (massKg <= 0.0 || volL <= 0.0 || price <= 0.0) continue;

                double crPerT = Math.Round((price / massKg) * 1000.0, 1, MidpointRounding.AwayFromZero);
                var calc = TacSimContentStudioModel.ComputeHoldStowage(massKg, volL, stowage);
                long holdVal = (long)Math.Round(calc.DrayMaxUnits * price, MidpointRounding.AwayFromZero);
                parsed.Add(new ParsedValueGood
                {
                    Id = id,
                    Label = label,
                    Family = family,
                    GoodClass = goodClass,
                    Stowage = stowage,
                    MassKg = massKg,
                    VolumeL = volL,
                    ReferenceMajor = price,
                    CrPerTonne = crPerT,
                    DrayMaxUnits = calc.DrayMaxUnits,
                    DrayHoldValueCr = holdVal,
                });
            }

            var byFamily = new Dictionary<string, List<ParsedValueGood>>(StringComparer.Ordinal);
            double oreSum = 0.0;
            double refSum = 0.0;
            for (int i = 0; i < parsed.Count; i++)
            {
                var p = parsed[i];
                if (p.Stowage == "stow.ore")
                {
                    rep.OreCount++;
                    oreSum += p.CrPerTonne;
                }
                else if (p.Stowage == "stow.bulk" && p.GoodClass == "trade")
                {
                    rep.RefinedCount++;
                    refSum += p.CrPerTonne;
                }
                if (!string.IsNullOrEmpty(p.Family))
                {
                    if (!byFamily.TryGetValue(p.Family, out var bucket))
                    {
                        bucket = new List<ParsedValueGood>();
                        byFamily[p.Family] = bucket;
                    }
                    bucket.Add(p);
                }
                if ((p.Stowage == "stow.bulk" || p.Stowage == "stow.ore") &&
                    p.GoodClass == "trade" &&
                    p.DrayHoldValueCr > DrayHoldValueCeilingCr)
                {
                    int maxSafe = p.DrayMaxUnits > 0
                        ? FloorTick5(DrayHoldValueCeilingCr / (double)p.DrayMaxUnits)
                        : (int)Math.Round(p.ReferenceMajor, MidpointRounding.AwayFromZero);
                    rep.HoldOutliers.Add(new StudioGoodsHoldOutlierRow
                    {
                        GoodId = p.Id,
                        Label = p.Label,
                        Stowage = p.Stowage,
                        ReferenceMajor = p.ReferenceMajor,
                        DrayMaxUnits = p.DrayMaxUnits,
                        DrayHoldValueCr = p.DrayHoldValueCr,
                        MaxSafeRefMajor = maxSafe,
                    });
                }
            }

            rep.HoldOutliers.Sort((a, b) =>
            {
                int c = b.DrayHoldValueCr.CompareTo(a.DrayHoldValueCr);
                return c != 0 ? c : string.CompareOrdinal(a.GoodId, b.GoodId);
            });

            var famKeys = new List<string>(byFamily.Keys);
            famKeys.Sort(StringComparer.Ordinal);
            for (int fi = 0; fi < famKeys.Count; fi++)
            {
                string fam = famKeys[fi];
                var members = byFamily[fam];
                var ores = new List<ParsedValueGood>();
                var refineds = new List<ParsedValueGood>();
                for (int i = 0; i < members.Count; i++)
                {
                    if (members[i].Stowage == "stow.ore") ores.Add(members[i]);
                    else if (members[i].Stowage == "stow.bulk" && members[i].GoodClass == "trade") refineds.Add(members[i]);
                }
                ores.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                refineds.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));

                for (int oi = 0; oi < ores.Count; oi++)
                {
                    var ore = ores[oi];
                    for (int ri = 0; ri < refineds.Count; ri++)
                    {
                        var rf = refineds[ri];
                        double millRatio = ore.CrPerTonne > 0.0
                            ? Math.Round(rf.CrPerTonne / ore.CrPerTonne, 2, MidpointRounding.AwayFromZero)
                            : 0.0;
                        int breakEven = (int)Math.Ceiling(ore.CrPerTonne * OreToRefinedMillRatio - 1e-9);
                        int recRef = CeilTick5((ore.CrPerTonne * TargetRefinedMarginMult * rf.MassKg) / 1000.0);
                        string status = rf.CrPerTonne <= ore.CrPerTonne + 1e-6
                            ? "inverted"
                            : rf.CrPerTonne < ore.CrPerTonne * OreToRefinedMillRatio - 1e-6
                                ? "under_break_even"
                                : "healthy";
                        if (status == "healthy") rep.HealthyLinkCount++;
                        else if (status == "under_break_even") rep.UnderBreakEvenCount++;
                        else rep.InvertedLinkCount++;
                        rep.Links.Add(new StudioGoodsValueChainLink
                        {
                            Family = fam,
                            OreId = ore.Id,
                            RefinedId = rf.Id,
                            OreCrPerTonne = ore.CrPerTonne,
                            RefinedCrPerTonne = rf.CrPerTonne,
                            MillRatio = millRatio,
                            BreakEvenCrPerTonne = breakEven,
                            RecommendedRefMajor = recRef,
                            Status = status,
                        });
                    }
                }
            }

            rep.TotalAnalyzedGoods = parsed.Count;
            rep.HoldOutlierCount = rep.HoldOutliers.Count;
            rep.OreAvgCrPerTonne = rep.OreCount > 0 ? (int)Math.Round(oreSum / rep.OreCount, MidpointRounding.AwayFromZero) : 0;
            rep.RefinedAvgCrPerTonne = rep.RefinedCount > 0 ? (int)Math.Round(refSum / rep.RefinedCount, MidpointRounding.AwayFromZero) : 0;
            rep.OverallRefinedToOreRatio = rep.OreAvgCrPerTonne > 0
                ? Math.Round(rep.RefinedAvgCrPerTonne / (double)rep.OreAvgCrPerTonne, 2, MidpointRounding.AwayFromZero)
                : 0.0;

            int penalty = rep.InvertedLinkCount * 25 + rep.UnderBreakEvenCount * 15 + rep.HoldOutlierCount * 12;
            rep.ValueChainScore = Math.Max(0, Math.Min(100, 100 - penalty));
            rep.ValueChainGrade = rep.ValueChainScore >= 90 ? "A" : rep.ValueChainScore >= 75 ? "B" : rep.ValueChainScore >= 60 ? "C" : rep.ValueChainScore >= 40 ? "D" : "F";
            rep.NeedsNormalization = rep.InvertedLinkCount > 0 || rep.UnderBreakEvenCount > 0 || rep.HoldOutlierCount > 0;
            return rep;
        }

        public static JsonNode NormalizePriceTiers(JsonNode doc, out StudioGoodsPriceNormalizeResult result)
        {
            var before = AnalyzeValueChain(doc);
            result = new StudioGoodsPriceNormalizeResult
            {
                ScoreBefore = before.ValueChainScore,
                ScoreAfter = before.ValueChainScore,
            };
            if (!before.NeedsNormalization || doc == null || !doc.IsObject) return doc;

            var cloned = doc.Clone();
            var goods = cloned["goods"].AsArray();
            if (goods == null) return doc;

            var goodById = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            for (int i = 0; i < goods.Count; i++)
            {
                var g = goods[i];
                if (!g.IsObject) continue;
                string id = g.Str("id", string.Empty).Trim();
                if (!string.IsNullOrEmpty(id) && !goodById.ContainsKey(id)) goodById[id] = g;
            }

            var adjusted = new HashSet<string>(StringComparer.Ordinal);

            // Phase 1: Raise inverted / sub-break-even refined goods to recommended 2.85x tier
            var targetRefFloor = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < before.Links.Count; i++)
            {
                var link = before.Links[i];
                if (link.Status == "healthy") continue;
                if (!targetRefFloor.TryGetValue(link.RefinedId, out int prev) || link.RecommendedRefMajor > prev)
                    targetRefFloor[link.RefinedId] = link.RecommendedRefMajor;
            }
            foreach (var kv in targetRefFloor)
            {
                if (!goodById.TryGetValue(kv.Key, out var g)) continue;
                double cur = g.StrictDouble("reference_major", 0.0);
                if (cur < kv.Value)
                {
                    g.AsObject()["reference_major"] = JsonNode.FromLong(kv.Value);
                    adjusted.Add(kv.Key);
                }
            }

            // Phase 2: Clamp any Dray hold-value outlier <= 250,000 cr
            var afterP1 = AnalyzeValueChain(cloned);
            for (int i = 0; i < afterP1.HoldOutliers.Count; i++)
            {
                var o = afterP1.HoldOutliers[i];
                if (!goodById.TryGetValue(o.GoodId, out var g)) continue;
                if (g.StrictDouble("reference_major", 0.0) > o.MaxSafeRefMajor)
                {
                    g.AsObject()["reference_major"] = JsonNode.FromLong(o.MaxSafeRefMajor);
                    adjusted.Add(o.GoodId);
                }
            }

            // Phase 3: If clamping a refined outlier re-compressed its family ore spread, step ore down cleanly
            var afterP2 = AnalyzeValueChain(cloned);
            for (int i = 0; i < afterP2.Links.Count; i++)
            {
                var link = afterP2.Links[i];
                if (link.Status == "healthy") continue;
                if (!goodById.TryGetValue(link.OreId, out var ore)) continue;
                double oreMassKg = ore["measures"].IsObject ? ore["measures"].StrictDouble("si.mass_kg", 1000.0) : 1000.0;
                int maxOreCr = FloorTick5((link.RefinedCrPerTonne / TargetRefinedMarginMult) * (oreMassKg / 1000.0));
                if (ore.StrictDouble("reference_major", 0.0) > maxOreCr)
                {
                    ore.AsObject()["reference_major"] = JsonNode.FromLong(maxOreCr);
                    adjusted.Add(link.OreId);
                }
            }

            result.AdjustedGoodIds.AddRange(adjusted);
            result.AdjustedGoodIds.Sort(StringComparer.Ordinal);
            result.AdjustedCount = result.AdjustedGoodIds.Count;
            if (result.AdjustedCount == 0) return doc;

            var after = AnalyzeValueChain(cloned);
            result.ScoreAfter = after.ValueChainScore;
            return cloned;
        }

        // =========================================================================
        // Unified Goods Catalog Economy, Measures & Value-Chain Readiness Scorecard
        // & 1-Click 4-Stage Full Catalog Healer (PR 212 / Engine #94)
        // =========================================================================

        public sealed class StudioGoodsCatalogReadinessFinding
        {
            public bool IsError;
            public string Code = string.Empty;
            public string GoodId = string.Empty;
            public bool AutoFixable;
            public string Message = string.Empty;
        }

        public sealed class StudioGoodsCatalogReadinessReport
        {
            public bool IsGoodsTable;
            public int TotalGoods;
            public int EligibleDrayGoods;
            public int WeighOutCount;
            public int CubeOutCount;
            public int OreCount;
            public int RefinedCount;
            public bool HasRequiredMeasures;
            public bool HasPropellant;
            public bool HasProvisions;
            public int EconomyScore;
            public int ValueChainScore;
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ManualActionCount;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public readonly List<StudioGoodsCatalogReadinessFinding> Findings = new List<StudioGoodsCatalogReadinessFinding>();
        }

        public sealed class StudioGoodsCatalogFullHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int SynthesizedMeasuresAndConsumables;
            public int RepairedMeasuresAndIds;
            public int ClampedExtremeDensities;
            public int NormalizedPriceTiers;
            public int TotalActions;
            public StudioGoodsCatalogReadinessReport BeforeReadiness;
            public StudioGoodsCatalogReadinessReport AfterReadiness;
        }

        private static string ComputeGoodsReadinessGrade(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        public static StudioGoodsCatalogReadinessReport AnalyzeCatalogReadiness(JsonNode doc)
        {
            var res = new StudioGoodsCatalogReadinessReport();
            if (doc == null || !doc.IsObject || !doc["goods"].IsArray)
                return res;

            res.IsGoodsTable = true;
            var rawGoods = doc["goods"].AsArray();
            var rawMeasures = doc["measures"].IsArray ? doc["measures"].AsArray() : null;
            var measureIds = new HashSet<string>(StringComparer.Ordinal);
            if (rawMeasures != null)
            {
                for (int i = 0; i < rawMeasures.Count; i++)
                {
                    if (!rawMeasures[i].IsObject) continue;
                    string mid = rawMeasures[i].Str("id", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(mid)) measureIds.Add(mid);
                }
            }
            bool hasMass = measureIds.Contains("si.mass_kg");
            bool hasVol = measureIds.Contains("si.volume_l");
            res.HasRequiredMeasures = hasMass && hasVol;

            bool hasProp = false;
            bool hasProv = false;
            for (int i = 0; i < rawGoods.Count; i++)
            {
                if (!rawGoods[i].IsObject) continue;
                string cons = rawGoods[i].Str("consumable", string.Empty).Trim();
                if (cons == "propellant") hasProp = true;
                if (cons == "provisions") hasProv = true;
            }
            res.HasPropellant = hasProp;
            res.HasProvisions = hasProv;

            var audit = Audit(doc);
            var holdPlan = PlanMixedHoldCargo(doc, "dray");
            var valueChain = AnalyzeValueChain(doc);

            res.TotalGoods = rawGoods.Count;
            res.EligibleDrayGoods = holdPlan.EligibleCount;
            res.WeighOutCount = holdPlan.WeighOutCount;
            res.CubeOutCount = holdPlan.CubeOutCount;
            res.OreCount = valueChain.OreCount;
            res.RefinedCount = valueChain.RefinedCount;
            res.EconomyScore = audit.EconomyScore;
            res.ValueChainScore = valueChain.ValueChainScore;

            int penalty = 0;
            void Push(bool isError, string code, string goodId, bool autoFixable, string msg, int pts)
            {
                res.Findings.Add(new StudioGoodsCatalogReadinessFinding
                {
                    IsError = isError,
                    Code = code,
                    GoodId = goodId ?? string.Empty,
                    AutoFixable = autoFixable,
                    Message = msg,
                });
                penalty += pts;
            }

            if (!hasMass)
                Push(true, "MISSING_REQUIRED_MEASURE", "si.mass_kg", true, "Goods catalog is missing required measure 'si.mass_kg'.", 18);
            if (!hasVol)
                Push(true, "MISSING_REQUIRED_MEASURE", "si.volume_l", true, "Goods catalog is missing required measure 'si.volume_l'.", 18);
            if (rawGoods.Count == 0)
                Push(true, "EMPTY_GOODS_CATALOG", "goods", true, "Goods catalog defines zero commodities.", 30);
            if (!hasProp)
                Push(true, "MISSING_PROPELLANT_CONSUMABLE", "propellant", true, "Goods catalog has no 'propellant' voyage consumable.", 18);
            if (!hasProv)
                Push(true, "MISSING_PROVISIONS_CONSUMABLE", "provisions", true, "Goods catalog has no 'provisions' voyage consumable.", 18);

            for (int i = 0; i < audit.Findings.Count; i++)
            {
                var f = audit.Findings[i];
                if (string.Equals(f.Code, "HIGH_HOLD_VALUE_OUTLIER", StringComparison.Ordinal)) continue;
                bool isErr = string.Equals(f.Severity, "error", StringComparison.Ordinal);
                Push(isErr, f.Code, f.GoodId, true, f.Message, isErr ? 15 : 6);
            }

            for (int i = 0; i < valueChain.Links.Count; i++)
            {
                var link = valueChain.Links[i];
                if (link.Status == "inverted")
                    Push(true, "INVERTED_VALUE_CHAIN", link.RefinedId, true, $"{link.Family}: refined '{link.RefinedId}' is priced at or below raw ore '{link.OreId}'.", 18);
                else if (link.Status == "under_break_even")
                    Push(false, "UNDER_BREAK_EVEN_VALUE_CHAIN", link.RefinedId, true, $"{link.Family}: '{link.OreId}' -> '{link.RefinedId}' spread ({link.MillRatio}x) is below 2.5x milling break-even.", 10);
            }
            for (int i = 0; i < valueChain.HoldOutliers.Count; i++)
            {
                var outlier = valueChain.HoldOutliers[i];
                Push(false, "HOLD_VALUE_OUTLIER", outlier.GoodId, true, $"{outlier.Label} fills a Dray hold to {outlier.DrayHoldValueCr} cr (> 250,000 cr trade ceiling).", 10);
            }

            int errs = 0;
            int autoCount = 0;
            for (int i = 0; i < res.Findings.Count; i++)
            {
                if (res.Findings[i].IsError) errs++;
                if (res.Findings[i].AutoFixable) autoCount++;
            }
            res.TotalErrors = errs;
            res.TotalWarnings = res.Findings.Count - errs;
            res.AutoFixableCount = autoCount;
            res.ManualActionCount = res.Findings.Count - autoCount;
            res.ReadinessScore = Math.Max(0, Math.Min(100, 100 - penalty));
            res.Grade = ComputeGoodsReadinessGrade(res.ReadinessScore);
            res.ReadyForRelease = errs == 0 && res.ReadinessScore >= 85;
            return res;
        }

        public static StudioGoodsCatalogFullHealResult HealCatalogFull(JsonNode doc)
        {
            var before = AnalyzeCatalogReadiness(doc);
            if (!before.IsGoodsTable || before.AutoFixableCount == 0)
            {
                return new StudioGoodsCatalogFullHealResult
                {
                    Doc = doc != null ? doc.Clone() : JsonNode.NewObject(),
                    Changed = false,
                    BeforeReadiness = before,
                    AfterReadiness = before,
                };
            }

            var workingDoc = doc.Clone();
            int synthesizedMeasuresAndConsumables = 0;
            int repairedMeasuresAndIds = 0;
            int clampedExtremeDensities = 0;
            int normalizedPriceTiers = 0;

            // Stage 1: Required measures, empty starter set, and voyage consumables
            {
                if (!workingDoc["measures"].IsArray) workingDoc["measures"] = JsonNode.NewArray();
                var measures = workingDoc["measures"].AsArray();
                var mIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < measures.Count; i++)
                    if (measures[i].IsObject) mIds.Add(measures[i].Str("id", string.Empty).Trim());
                if (!mIds.Contains("si.mass_kg"))
                {
                    var m = JsonNode.NewObject();
                    m["id"] = JsonNode.FromString("si.mass_kg");
                    m["unit"] = JsonNode.FromString("kg");
                    m["word"] = JsonNode.FromString("mass");
                    measures.Add(m);
                    synthesizedMeasuresAndConsumables++;
                }
                if (!mIds.Contains("si.volume_l"))
                {
                    var m = JsonNode.NewObject();
                    m["id"] = JsonNode.FromString("si.volume_l");
                    m["unit"] = JsonNode.FromString("L");
                    m["word"] = JsonNode.FromString("packed volume");
                    measures.Add(m);
                    synthesizedMeasuresAndConsumables++;
                }

                if (!workingDoc["goods"].IsArray) workingDoc["goods"] = JsonNode.NewArray();
                if (workingDoc["goods"].AsArray().Count == 0)
                {
                    workingDoc = StampGoodPreset(workingDoc, "dense_bulk_trade", out _);
                    workingDoc = StampGoodPreset(workingDoc, "bulky_crated_trade", out _);
                    workingDoc = StampGoodPreset(workingDoc, "raw_hopper_ore", out _);
                    synthesizedMeasuresAndConsumables += 3;
                }

                var goods = workingDoc["goods"].AsArray();
                bool hasProp = false;
                bool hasProv = false;
                var usedIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < goods.Count; i++)
                {
                    if (!goods[i].IsObject) continue;
                    string id = goods[i].Str("id", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(id)) usedIds.Add(id);
                    string cons = goods[i].Str("consumable", string.Empty).Trim();
                    if (cons == "propellant") hasProp = true;
                    if (cons == "provisions") hasProv = true;
                }
                string PickUnique(string baseId)
                {
                    string cand = baseId;
                    int n = 2;
                    while (usedIds.Contains(cand)) cand = $"{baseId}_{n++}";
                    usedIds.Add(cand);
                    return cand;
                }

                if (!hasProp)
                {
                    var g = JsonNode.NewObject();
                    g["id"] = JsonNode.FromString(PickUnique("propellant"));
                    g["label"] = JsonNode.FromString("reaction mass");
                    g["family"] = JsonNode.FromString("propellant");
                    g["class"] = JsonNode.FromString("trade");
                    g["ledger_unit"] = JsonNode.FromString("t");
                    g["quote_unit"] = JsonNode.FromString("t");
                    var gm = JsonNode.NewObject();
                    gm["si.mass_kg"] = JsonNode.FromLong(1000);
                    gm["si.volume_l"] = JsonNode.FromLong(1000);
                    g["measures"] = gm;
                    g["stowage"] = JsonNode.FromString("stow.propellant");
                    g["consumable"] = JsonNode.FromString("propellant");
                    g["reference_major"] = JsonNode.FromLong(40);
                    g["note"] = JsonNode.FromString("Reaction mass burned at departure.");
                    goods.Add(g);
                    synthesizedMeasuresAndConsumables++;
                }
                if (!hasProv)
                {
                    var g = JsonNode.NewObject();
                    g["id"] = JsonNode.FromString(PickUnique("provisions"));
                    g["label"] = JsonNode.FromString("voyage provisions");
                    g["family"] = JsonNode.Null;
                    g["class"] = JsonNode.FromString("ship_supply");
                    g["ledger_unit"] = JsonNode.FromString("crew_day");
                    g["quote_unit"] = JsonNode.FromString("crew_day");
                    var gm = JsonNode.NewObject();
                    gm["si.mass_kg"] = JsonNode.FromLong(4);
                    gm["si.volume_l"] = JsonNode.FromLong(10);
                    g["measures"] = gm;
                    g["stowage"] = JsonNode.FromString("stow.provisions");
                    g["consumable"] = JsonNode.FromString("provisions");
                    g["reference_major"] = JsonNode.FromLong(10);
                    g["note"] = JsonNode.FromString("One crew-day of voyage provisions.");
                    goods.Add(g);
                    synthesizedMeasuresAndConsumables++;
                }
            }

            // Stage 2: Repair blank/dup IDs, non-canonical stowage, non-positive prices & measures
            workingDoc = RepairInvalidMeasures(workingDoc, out int repFixes);
            repairedMeasuresAndIds += repFixes;

            // Stage 3: Clamp extreme bulk densities (< 0.01 or > 25 kg/L)
            {
                var goods = workingDoc["goods"].AsArray();
                if (goods != null)
                {
                    for (int i = 0; i < goods.Count; i++)
                    {
                        var g = goods[i];
                        if (!g.IsObject) continue;
                        string stow = g.Str("stowage", "stow.bulk").Trim();
                        string cls = g.Str("class", "trade");
                        if (cls == "kit" || stow == "stow.kit") continue;
                        if (!g["measures"].IsObject) continue;
                        double massKg = g["measures"].StrictDouble("si.mass_kg", 0.0);
                        double volL = g["measures"].StrictDouble("si.volume_l", 0.0);
                        if (massKg <= 0.0 || volL <= 0.0) continue;
                        double density = massKg / volL;
                        if (density > 25.0)
                        {
                            long nextVol = Math.Max(1L, (long)Math.Ceiling(massKg / 20.0));
                            g["measures"]["si.volume_l"] = JsonNode.FromLong(nextVol);
                            clampedExtremeDensities++;
                        }
                        else if (density < 0.01)
                        {
                            long nextVol = Math.Max(1L, (long)Math.Floor(massKg / 0.05));
                            g["measures"]["si.volume_l"] = JsonNode.FromLong(nextVol);
                            clampedExtremeDensities++;
                        }
                    }
                }
            }

            // Stage 4: Normalize value-chain price tiers and hold-value outliers
            workingDoc = NormalizePriceTiers(workingDoc, out var normRes);
            normalizedPriceTiers += normRes.AdjustedCount;

            var after = AnalyzeCatalogReadiness(workingDoc);
            int totalActions =
                synthesizedMeasuresAndConsumables +
                repairedMeasuresAndIds +
                clampedExtremeDensities +
                normalizedPriceTiers;
            return new StudioGoodsCatalogFullHealResult
            {
                Doc = workingDoc,
                Changed = totalActions > 0,
                SynthesizedMeasuresAndConsumables = synthesizedMeasuresAndConsumables,
                RepairedMeasuresAndIds = repairedMeasuresAndIds,
                ClampedExtremeDensities = clampedExtremeDensities,
                NormalizedPriceTiers = normalizedPriceTiers,
                TotalActions = totalActions,
                BeforeReadiness = before,
                AfterReadiness = after,
            };
        }

        public sealed class StudioGoodsDensityEntryMetric
        {
            public string Id = string.Empty;
            public string Label = string.Empty;
            public string Family = string.Empty;
            public string Stowage = "stow.bulk";
            public string GoodClass = "trade";
            public double DensityKgPerL;
            public int CrPerTonne;
            public int CrPerM3;
            public string PriceTier = "staple";
            public string LimitingAxis = "mass";
        }

        public sealed class StudioGoodsStowageBenchmarkRow
        {
            public string Stowage = string.Empty;
            public int Count;
            public int MedianCrPerTonne;
            public int MedianCrPerM3;
            public double MeanDensityKgPerL;
            public string HighestValueGoodId = string.Empty;
            public string LowestValueGoodId = string.Empty;
        }

        public sealed class StudioGoodsEconomyDensityBenchmark
        {
            public int TotalBenchmarkedGoods;
            public int StapleCount;
            public int IndustrialCount;
            public int SpecialtyCount;
            public int LuxuryHighCount;
            public int TiersCoveredCount;
            public int MassLimitedCount;
            public int VolumeLimitedCount;
            public int BalancedAxisCount;
            public string TopCrPerTonneGoodId = string.Empty;
            public int TopCrPerTonne;
            public string TopCrPerM3GoodId = string.Empty;
            public int TopCrPerM3;
            public int MinCrPerTonne;
            public int MedianCrPerTonne;
            public double PriceSpreadRatio;
            public int DiversityScore;
            public string DiversityGrade = "F";
            public readonly List<StudioGoodsStowageBenchmarkRow> StowageRows = new List<StudioGoodsStowageBenchmarkRow>();
            public readonly List<StudioGoodsDensityEntryMetric> Entries = new List<StudioGoodsDensityEntryMetric>();
            public string Summary = string.Empty;
            public string Markdown = string.Empty;
        }

        private static double Round2Away(double val)
        {
            double s = val * 100.0;
            return (s >= 0.0 ? Math.Floor(s + 0.5) : -Math.Floor(-s + 0.5)) / 100.0;
        }

        private static int MedianIntGoods(List<int> sortedAsc)
        {
            int n = sortedAsc.Count;
            if (n == 0) return 0;
            int mid = n / 2;
            if (n % 2 == 1) return sortedAsc[mid];
            return (int)Math.Round((sortedAsc[mid - 1] + sortedAsc[mid]) / 2.0, MidpointRounding.AwayFromZero);
        }

        public static StudioGoodsEconomyDensityBenchmark BenchmarkEconomyDensity(JsonNode doc)
        {
            var rep = new StudioGoodsEconomyDensityBenchmark();
            var rawGoods = doc != null && doc.IsObject && doc["goods"].IsArray ? doc["goods"].AsArray() : null;

            if (rawGoods != null)
            {
                for (int i = 0; i < rawGoods.Count; i++)
                {
                    var g = rawGoods[i];
                    if (!g.IsObject) continue;
                    string id = g.Str("id", string.Empty).Trim();
                    if (string.IsNullOrEmpty(id)) continue;
                    string rawLabel = g.Str("label", string.Empty).Trim();
                    string label = !string.IsNullOrEmpty(rawLabel) ? rawLabel : id;
                    string family = g.Str("family", string.Empty).Trim();
                    string rawStow = g.Str("stowage", string.Empty).Trim();
                    string stowage = !string.IsNullOrEmpty(rawStow) ? rawStow : "stow.bulk";
                    string rawClass = g.Str("class", string.Empty).Trim();
                    string goodClass = !string.IsNullOrEmpty(rawClass) ? rawClass : "trade";
                    double massKg = g["measures"].IsObject ? g["measures"].StrictDouble("si.mass_kg", 0.0) : 0.0;
                    double volL = g["measures"].IsObject ? g["measures"].StrictDouble("si.volume_l", 0.0) : 0.0;
                    double refMajor = g.StrictDouble("reference_major", 0.0);
                    if (massKg <= 0.0 || volL <= 0.0 || refMajor <= 0.0) continue;

                    double densityKgPerL = Round2Away(massKg / volL);
                    int crPerTonne = (int)Math.Round((refMajor * 1000.0) / massKg, MidpointRounding.AwayFromZero);
                    int crPerM3 = (int)Math.Round((refMajor * 1000.0) / volL, MidpointRounding.AwayFromZero);
                    string priceTier = crPerTonne < 100
                        ? "staple"
                        : crPerTonne < 500
                            ? "industrial"
                            : crPerTonne < 2000
                                ? "specialty"
                                : "luxury_high";

                    double massProd = massKg * 120000.0;
                    double volProd = volL * 100000.0;
                    string limitingAxis = Math.Abs(massProd - volProd) < 1e-6
                        ? "balanced"
                        : massProd > volProd
                            ? "mass"
                            : "volume";

                    rep.Entries.Add(new StudioGoodsDensityEntryMetric
                    {
                        Id = id,
                        Label = label,
                        Family = family,
                        Stowage = stowage,
                        GoodClass = goodClass,
                        DensityKgPerL = densityKgPerL,
                        CrPerTonne = crPerTonne,
                        CrPerM3 = crPerM3,
                        PriceTier = priceTier,
                        LimitingAxis = limitingAxis,
                    });
                }
            }

            rep.Entries.Sort((a, b) =>
            {
                int cmp = b.CrPerTonne.CompareTo(a.CrPerTonne);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.Id, b.Id);
            });

            var byStowage = new Dictionary<string, List<StudioGoodsDensityEntryMetric>>(StringComparer.Ordinal);
            var allCrAsc = new List<int>(rep.Entries.Count);

            for (int i = 0; i < rep.Entries.Count; i++)
            {
                var e = rep.Entries[i];
                allCrAsc.Add(e.CrPerTonne);
                if (e.PriceTier == "staple") rep.StapleCount++;
                else if (e.PriceTier == "industrial") rep.IndustrialCount++;
                else if (e.PriceTier == "specialty") rep.SpecialtyCount++;
                else rep.LuxuryHighCount++;

                if (e.LimitingAxis == "mass") rep.MassLimitedCount++;
                else if (e.LimitingAxis == "volume") rep.VolumeLimitedCount++;
                else rep.BalancedAxisCount++;

                if (string.IsNullOrEmpty(rep.TopCrPerTonneGoodId) ||
                    e.CrPerTonne > rep.TopCrPerTonne ||
                    (e.CrPerTonne == rep.TopCrPerTonne && string.CompareOrdinal(e.Id, rep.TopCrPerTonneGoodId) < 0))
                {
                    rep.TopCrPerTonne = e.CrPerTonne;
                    rep.TopCrPerTonneGoodId = e.Id;
                }
                if (string.IsNullOrEmpty(rep.TopCrPerM3GoodId) ||
                    e.CrPerM3 > rep.TopCrPerM3 ||
                    (e.CrPerM3 == rep.TopCrPerM3 && string.CompareOrdinal(e.Id, rep.TopCrPerM3GoodId) < 0))
                {
                    rep.TopCrPerM3 = e.CrPerM3;
                    rep.TopCrPerM3GoodId = e.Id;
                }

                if (!byStowage.TryGetValue(e.Stowage, out var bucket))
                {
                    bucket = new List<StudioGoodsDensityEntryMetric>();
                    byStowage[e.Stowage] = bucket;
                }
                bucket.Add(e);
            }

            allCrAsc.Sort();
            if (allCrAsc.Count > 0) rep.MinCrPerTonne = allCrAsc[0];
            rep.MedianCrPerTonne = MedianIntGoods(allCrAsc);
            rep.PriceSpreadRatio = rep.MinCrPerTonne > 0
                ? Round2Away((double)rep.TopCrPerTonne / rep.MinCrPerTonne)
                : 0.0;

            var stowKeys = new List<string>(byStowage.Keys);
            stowKeys.Sort(StringComparer.Ordinal);
            for (int si = 0; si < stowKeys.Count; si++)
            {
                string stow = stowKeys[si];
                var bucket = byStowage[stow];
                var crT = new List<int>(bucket.Count);
                var crM = new List<int>(bucket.Count);
                double densSum = 0.0;
                StudioGoodsDensityEntryMetric hi = null;
                StudioGoodsDensityEntryMetric lo = null;
                for (int bi = 0; bi < bucket.Count; bi++)
                {
                    var b = bucket[bi];
                    crT.Add(b.CrPerTonne);
                    crM.Add(b.CrPerM3);
                    densSum += b.DensityKgPerL;
                    if (hi == null || b.CrPerTonne > hi.CrPerTonne ||
                        (b.CrPerTonne == hi.CrPerTonne && string.CompareOrdinal(b.Id, hi.Id) < 0))
                        hi = b;
                    if (lo == null || b.CrPerTonne < lo.CrPerTonne ||
                        (b.CrPerTonne == lo.CrPerTonne && string.CompareOrdinal(b.Id, lo.Id) < 0))
                        lo = b;
                }
                crT.Sort();
                crM.Sort();
                rep.StowageRows.Add(new StudioGoodsStowageBenchmarkRow
                {
                    Stowage = stow,
                    Count = bucket.Count,
                    MedianCrPerTonne = MedianIntGoods(crT),
                    MedianCrPerM3 = MedianIntGoods(crM),
                    MeanDensityKgPerL = Round2Away(densSum / bucket.Count),
                    HighestValueGoodId = hi != null ? hi.Id : string.Empty,
                    LowestValueGoodId = lo != null ? lo.Id : string.Empty,
                });
            }

            rep.TiersCoveredCount =
                (rep.StapleCount > 0 ? 1 : 0) +
                (rep.IndustrialCount > 0 ? 1 : 0) +
                (rep.SpecialtyCount > 0 ? 1 : 0) +
                (rep.LuxuryHighCount > 0 ? 1 : 0);

            rep.TotalBenchmarkedGoods = rep.Entries.Count;
            if (rep.TotalBenchmarkedGoods > 0)
            {
                int tierPts = rep.TiersCoveredCount * 15;
                int axisPts = (rep.MassLimitedCount > 0 ? 10 : 0) + (rep.VolumeLimitedCount > 0 ? 10 : 0);
                int stowPts = Math.Min(20, rep.StowageRows.Count * 5);
                rep.DiversityScore = Math.Max(0, Math.Min(100, tierPts + axisPts + stowPts));
            }
            rep.DiversityGrade = ComputeGoodsReadinessGrade(rep.DiversityScore);

            rep.Summary = rep.TotalBenchmarkedGoods == 0
                ? "No valid priced commodities to benchmark."
                : $"Economy Density {rep.DiversityGrade} ({rep.DiversityScore}%): {rep.TotalBenchmarkedGoods} goods · Tiers {rep.TiersCoveredCount}/4 ({rep.StapleCount} staple / {rep.IndustrialCount} ind / {rep.SpecialtyCount} spec / {rep.LuxuryHighCount} high) · Axis {rep.MassLimitedCount}M/{rep.VolumeLimitedCount}V · Spread {rep.PriceSpreadRatio.ToString("0.00", CultureInfo.InvariantCulture)}x";

            var sb = new StringBuilder();
            sb.Append("### Goods Economy Value-Density & Stowage Benchmark\n\n");
            sb.Append(rep.Summary);
            if (rep.StowageRows.Count > 0)
            {
                sb.Append("\n\n| Stowage | Goods | Med cr/t | Med cr/m3 | Avg kg/L | Top Good |\n");
                sb.Append("| --- | ---: | ---: | ---: | ---: | --- |");
                for (int i = 0; i < rep.StowageRows.Count; i++)
                {
                    var r = rep.StowageRows[i];
                    sb.Append($"\n| {r.Stowage} | {r.Count} | {r.MedianCrPerTonne} | {r.MedianCrPerM3} | {r.MeanDensityKgPerL.ToString("0.00", CultureInfo.InvariantCulture)} | {r.HighestValueGoodId} |");
                }
            }
            rep.Markdown = sb.ToString();
            return rep;
        }
    }
}
