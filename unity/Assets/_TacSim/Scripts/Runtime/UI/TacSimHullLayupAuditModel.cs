// Shipyard Hull Layup Bill-of-Materials & Dry-Mass Parity Auditor (doc 39 s4.7-4.8, doc 48 PL.6).
// Pure model + 1-click deterministic repair matching Web hull-layup-audit.ts.
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioHullLayupFinding
    {
        public string Severity = "warning";
        public string Code = string.Empty;
        public string EntryId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioHullLayupRow
    {
        public string EntryId = string.Empty;
        public string Label = string.Empty;
        public string KitCommodity = string.Empty;
        public string UnitId = string.Empty;
        public bool MatchedUnit;
        public string UnitClass = "vehicle";
        public double DryMassT;
        public int AlloysT;
        public int FittingsT;
        public int TotalBulkT;
        public int AlloySharePct;
        public int ExpectedSharePct;
        public int WorkUnits;
        public double BuildDays;
        public int? ExpectedDays;
        public int? ExpectedWorkUnits;
        public string YardTier = "missing";
        public string ExpectedYardTier = "heavy";
        public string OutputLots = "pooled";
        public long MaterialsCr;
        public long LaborAndMarginCr;
        public long TotalHullBillCr;
        public long CostPerDryTonneCr;
    }

    public sealed class StudioHullLayupAuditReport
    {
        public bool IsHullPack;
        public int HullCount;
        public int LightHullCount;
        public int HeavyHullCount;
        public int MatchedUnitCount;
        public int TotalSlipwayHours;
        public long AvgCostPerTonneCr;
        public int ErrorCount;
        public int WarningCount;
        public int HealthScore = 100;
        public readonly List<StudioHullLayupRow> Rows = new List<StudioHullLayupRow>();
        public readonly List<StudioHullLayupFinding> Findings = new List<StudioHullLayupFinding>();
    }

    public static class TacSimHullLayupAuditModel
    {
        public const string HullKitPrefix = "tacsim.hull_kit.";
        public const string YardCapability = "tacsim.yard";
        public const string YardHeavyCapability = "tacsim.yard.heavy";
        public const int WorkUnitsPerDay = 24;
        public const double YardWorkUnitCr = 68.75;
        public const double YardMarginRate = 0.25;
        public const double DefaultAlloysPriceCr = 450.0;
        public const double DefaultFittingsPriceCr = 520.0;

        private static readonly HashSet<string> LightHullIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "dray",
            "dray_p",
            "tv_prospector",
            "tv_escort",
            "tv_tender",
            "tv_wrecker",
        };

        public static int ExpectedStructureSharePct(string unitClass)
        {
            string c = (unitClass ?? string.Empty).Trim().ToLowerInvariant();
            if (c == "walker") return 70;
            if (c == "drone") return 65;
            return 75;
        }

        public static string ExpectedYardTier(string entryId)
        {
            return LightHullIds.Contains(entryId ?? string.Empty) ? "standard" : "heavy";
        }

        public static int ExpectedBuildDays(double dryMassT)
        {
            if (double.IsNaN(dryMassT) || double.IsInfinity(dryMassT) || dryMassT <= 0.0) return 2;
            int days = (int)Math.Ceiling(dryMassT / 20.0);
            return days < 2 ? 2 : days;
        }

        private static bool IsHullRecipeDef(JsonNode def)
        {
            if (def == null || !def.IsObject) return false;
            var outputs = def["outputs"].AsArray();
            if (outputs != null)
            {
                for (int i = 0; i < outputs.Count; i++)
                {
                    if (outputs[i].Str("commodity", string.Empty).StartsWith(HullKitPrefix, StringComparison.Ordinal))
                        return true;
                }
            }
            var reqs = def["requires"].AsArray();
            if (reqs != null)
            {
                for (int i = 0; i < reqs.Count; i++)
                {
                    if (reqs[i].AsString(string.Empty) == YardCapability)
                        return true;
                }
            }
            return false;
        }

        public static StudioHullLayupAuditReport Audit(
            JsonNode doc,
            IReadOnlyList<StudioUnitCatalogEntry> unitsCatalog = null,
            IReadOnlyList<StudioGoodEntry> goodsCatalog = null)
        {
            var report = new StudioHullLayupAuditReport();
            if (doc == null || !doc["entries"].IsObject) return report;

            var unitById = new Dictionary<string, StudioUnitCatalogEntry>(StringComparer.Ordinal);
            if (unitsCatalog != null)
            {
                for (int i = 0; i < unitsCatalog.Count; i++)
                {
                    var u = unitsCatalog[i];
                    if (u != null && !string.IsNullOrEmpty(u.UnitId)) unitById[u.UnitId] = u;
                }
            }

            double alloysPrice = DefaultAlloysPriceCr;
            double fittingsPrice = DefaultFittingsPriceCr;
            if (goodsCatalog != null)
            {
                for (int i = 0; i < goodsCatalog.Count; i++)
                {
                    var g = goodsCatalog[i];
                    if (g == null || g.ReferenceMajor <= 0.0) continue;
                    if (g.Id == "structural_alloys") alloysPrice = g.ReferenceMajor;
                    else if (g.Id == "industrial_parts") fittingsPrice = g.ReferenceMajor;
                }
            }

            long costPerTonneSum = 0;
            int pricedCount = 0;

            foreach (var kv in doc["entries"].AsObject())
            {
                string entryId = kv.Key;
                var entry = kv.Value;
                if (entry == null || !entry.IsObject || entry.Str("kind", string.Empty) != "recipe")
                    continue;
                var def = entry["def"];
                if (!IsHullRecipeDef(def)) continue;

                string label = def.Str("label", entryId);
                var outputs = def["outputs"].AsArray();
                string kitCommodity = string.Empty;
                int outUnits = 0;
                if (outputs != null && outputs.Count > 0 && outputs[0].IsObject)
                {
                    kitCommodity = outputs[0].Str("commodity", string.Empty);
                    outUnits = outputs[0].Int("units", 0);
                }
                string expectedKit = HullKitPrefix + entryId;

                int alloysT = 0;
                int fittingsT = 0;
                bool hasBadInputLine = false;
                var seenInputComms = new HashSet<string>(StringComparer.Ordinal);
                var dupInputComms = new List<string>();
                var inputs = def["inputs"].AsArray();
                if (inputs != null)
                {
                    for (int i = 0; i < inputs.Count; i++)
                    {
                        var line = inputs[i];
                        if (!line.IsObject)
                        {
                            hasBadInputLine = true;
                            continue;
                        }
                        string comm = line.Str("commodity", string.Empty).Trim();
                        int rawQty = line.Int("units", 0);
                        if (string.IsNullOrEmpty(comm) || rawQty <= 0)
                            hasBadInputLine = true;
                        int qty = Math.Max(0, rawQty);
                        if (!string.IsNullOrEmpty(comm) && !seenInputComms.Add(comm) && !dupInputComms.Contains(comm))
                            dupInputComms.Add(comm);
                        if (comm == "structural_alloys") alloysT += qty;
                        else if (comm == "industrial_parts") fittingsT += qty;
                    }
                }

                int totalBulkT = alloysT + fittingsT;
                string unitId = "tacsim.unit." + entryId;
                unitById.TryGetValue(unitId, out var unit);
                string rawClass = unit != null && !string.IsNullOrEmpty(unit.UnitClass) ? unit.UnitClass.Trim() : string.Empty;
                string unitClass = entryId.StartsWith("biped_", StringComparison.Ordinal) &&
                    (string.IsNullOrEmpty(rawClass) || rawClass == "armour" || rawClass == "armor")
                    ? "walker"
                    : (!string.IsNullOrEmpty(rawClass) ? rawClass : (entryId.StartsWith("biped_", StringComparison.Ordinal) ? "walker" : "vehicle"));
                double dryMassT = unit != null ? unit.DryMassT : 0.0;
                int expectedShare = ExpectedStructureSharePct(unitClass);
                int alloySharePct = totalBulkT > 0 ? (int)Math.Round(alloysT * 100.0 / totalBulkT, MidpointRounding.AwayFromZero) : 0;

                int workUnits = Math.Max(0, def.Int("work_units", 0));
                double buildDays = Math.Round(workUnits / (double)WorkUnitsPerDay, 1, MidpointRounding.AwayFromZero);
                int? expectedDays = dryMassT > 0.0 ? (int?)ExpectedBuildDays(dryMassT) : null;
                int? expectedWu = expectedDays.HasValue ? (int?)(expectedDays.Value * WorkUnitsPerDay) : null;

                bool hasYard = false;
                bool hasHeavy = false;
                var reqs = def["requires"].AsArray();
                if (reqs != null)
                {
                    for (int i = 0; i < reqs.Count; i++)
                    {
                        string r = reqs[i].AsString(string.Empty);
                        if (r == YardCapability) hasYard = true;
                        else if (r == YardHeavyCapability) hasHeavy = true;
                    }
                }
                string yardTier = !hasYard ? "missing" : (hasHeavy ? "heavy" : "standard");
                string expectedTier = ExpectedYardTier(entryId);
                string outputLots = def.Str("output_lots", "pooled");

                long materialsCr = (long)Math.Round(alloysT * alloysPrice + fittingsT * fittingsPrice, MidpointRounding.AwayFromZero);
                long laborAndMarginCr = (long)Math.Round(workUnits * YardWorkUnitCr * (1.0 + YardMarginRate), MidpointRounding.AwayFromZero);
                long totalHullBillCr = materialsCr + laborAndMarginCr;
                long costPerTonne = dryMassT > 0.0 ? (long)Math.Round(totalHullBillCr / dryMassT, MidpointRounding.AwayFromZero) : 0L;
                if (costPerTonne > 0)
                {
                    costPerTonneSum += costPerTonne;
                    pricedCount++;
                }

                report.Rows.Add(new StudioHullLayupRow
                {
                    EntryId = entryId,
                    Label = label,
                    KitCommodity = kitCommodity,
                    UnitId = unitId,
                    MatchedUnit = unit != null,
                    UnitClass = unitClass,
                    DryMassT = dryMassT,
                    AlloysT = alloysT,
                    FittingsT = fittingsT,
                    TotalBulkT = totalBulkT,
                    AlloySharePct = alloySharePct,
                    ExpectedSharePct = expectedShare,
                    WorkUnits = workUnits,
                    BuildDays = buildDays,
                    ExpectedDays = expectedDays,
                    ExpectedWorkUnits = expectedWu,
                    YardTier = yardTier,
                    ExpectedYardTier = expectedTier,
                    OutputLots = outputLots,
                    MaterialsCr = materialsCr,
                    LaborAndMarginCr = laborAndMarginCr,
                    TotalHullBillCr = totalHullBillCr,
                    CostPerDryTonneCr = costPerTonne,
                });

                if (yardTier == "standard") report.LightHullCount++;
                else if (yardTier == "heavy") report.HeavyHullCount++;
                if (unit != null) report.MatchedUnitCount++;
                report.TotalSlipwayHours += workUnits;

                if (unitById.Count > 0 && unit == null)
                {
                    report.Findings.Add(new StudioHullLayupFinding
                    {
                        Severity = "error",
                        Code = "MISSING_HULL_UNIT",
                        EntryId = entryId,
                        Message = $"{entryId}: unit design \"{unitId}\" was not found in the active catalog.",
                    });
                }
                int outputCount = outputs != null ? outputs.Count : 0;
                if (outputCount != 1 || kitCommodity != expectedKit || outUnits != 1)
                {
                    report.Findings.Add(new StudioHullLayupFinding
                    {
                        Severity = "error",
                        Code = "KIT_OUTPUT_ID_MISMATCH",
                        EntryId = entryId,
                        Message = $"{entryId}: hull recipe output should produce 1 x \"{expectedKit}\".",
                    });
                }
                if (outputLots != "each")
                {
                    report.Findings.Add(new StudioHullLayupFinding
                    {
                        Severity = "error",
                        Code = "HULL_OUTPUT_NOT_EACH",
                        EntryId = entryId,
                        Message = $"{entryId}: hull kit output_lots is \"{outputLots}\" (must be \"each\").",
                    });
                }
                if (!hasYard)
                {
                    report.Findings.Add(new StudioHullLayupFinding
                    {
                        Severity = "error",
                        Code = "MISSING_YARD_CAPABILITY",
                        EntryId = entryId,
                        Message = $"{entryId}: missing required \"{YardCapability}\" capability.",
                    });
                }
                else if (yardTier != expectedTier)
                {
                    report.Findings.Add(new StudioHullLayupFinding
                    {
                        Severity = "warning",
                        Code = "HEAVY_YARD_TIER_MISMATCH",
                        EntryId = entryId,
                        Message = $"{entryId}: requires {yardTier} yard instead of {expectedTier} yard.",
                    });
                }
                if (alloysT <= 0 || fittingsT <= 0)
                {
                    report.Findings.Add(new StudioHullLayupFinding
                    {
                        Severity = "error",
                        Code = "MISSING_BULK_LINE",
                        EntryId = entryId,
                        Message = $"{entryId}: hull layup requires positive structural_alloys and industrial_parts lines.",
                    });
                }
                else if (Math.Abs(alloySharePct - expectedShare) > 8)
                {
                    report.Findings.Add(new StudioHullLayupFinding
                    {
                        Severity = "warning",
                        Code = "ALLOY_FITTING_RATIO_DRIFT",
                        EntryId = entryId,
                        Message = $"{entryId}: alloy share is {alloySharePct}% vs {expectedShare}% expected for {unitClass}.",
                    });
                }
                if (hasBadInputLine)
                {
                    report.Findings.Add(new StudioHullLayupFinding
                    {
                        Severity = "error",
                        Code = "NON_POSITIVE_INPUT_UNITS",
                        EntryId = entryId,
                        Message = $"{entryId}: hull recipe contains an input line with missing commodity or non-positive units.",
                    });
                }
                if (dupInputComms.Count > 0)
                {
                    report.Findings.Add(new StudioHullLayupFinding
                    {
                        Severity = "warning",
                        Code = "DUPLICATE_INPUT_COMMODITY",
                        EntryId = entryId,
                        Message = $"{entryId}: duplicate input commodity line(s): {string.Join(", ", dupInputComms)}.",
                    });
                }
                if (workUnits <= 0)
                {
                    report.Findings.Add(new StudioHullLayupFinding
                    {
                        Severity = "error",
                        Code = "NON_POSITIVE_WORK_UNITS",
                        EntryId = entryId,
                        Message = $"{entryId}: work_units ({workUnits}h) must be positive.",
                    });
                }
                else if (expectedWu.HasValue && workUnits != expectedWu.Value)
                {
                    report.Findings.Add(new StudioHullLayupFinding
                    {
                        Severity = "error",
                        Code = "WORK_UNITS_DRY_MASS_DRIFT",
                        EntryId = entryId,
                        Message = $"{entryId}: work_units {workUnits}h drifts from {expectedWu.Value}h for {dryMassT:0.#}t dry mass.",
                    });
                }
                if (dryMassT > 0.0 && totalBulkT > (int)Math.Ceiling(dryMassT * 1.05) + 2)
                {
                    report.Findings.Add(new StudioHullLayupFinding
                    {
                        Severity = "warning",
                        Code = "BULK_EXCEEDS_DRY_MASS",
                        EntryId = entryId,
                        Message = $"{entryId}: bulk inputs ({totalBulkT}t) exceed dry mass ({dryMassT:0.#}t) plus assembly loss.",
                    });
                }
            }

            report.HullCount = report.Rows.Count;
            report.IsHullPack = report.HullCount > 0;
            report.AvgCostPerTonneCr = pricedCount > 0
                ? (long)Math.Round((double)costPerTonneSum / pricedCount, MidpointRounding.AwayFromZero)
                : 0L;
            for (int i = 0; i < report.Findings.Count; i++)
            {
                if (report.Findings[i].Severity == "error") report.ErrorCount++;
                else report.WarningCount++;
            }
            report.HealthScore = Math.Max(0, 100 - report.ErrorCount * 15 - report.WarningCount * 6);
            return report;
        }

        public static JsonNode Repair(
            JsonNode doc,
            IReadOnlyList<StudioUnitCatalogEntry> unitsCatalog,
            out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc["entries"].IsObject) return doc;
            var cloned = doc.Clone();
            var entries = cloned["entries"].AsObject();
            if (entries == null) return doc;

            var unitById = new Dictionary<string, StudioUnitCatalogEntry>(StringComparer.Ordinal);
            if (unitsCatalog != null)
            {
                for (int i = 0; i < unitsCatalog.Count; i++)
                {
                    var u = unitsCatalog[i];
                    if (u != null && !string.IsNullOrEmpty(u.UnitId)) unitById[u.UnitId] = u;
                }
            }

            foreach (var kv in entries)
            {
                string entryId = kv.Key;
                var entry = kv.Value;
                if (entry == null || !entry.IsObject || entry.Str("kind", string.Empty) != "recipe")
                    continue;
                var def = entry["def"];
                if (!IsHullRecipeDef(def)) continue;
                var defObj = def.AsObject();
                if (defObj == null) continue;

                unitById.TryGetValue("tacsim.unit." + entryId, out var unit);
                double dryMassT = unit != null ? unit.DryMassT : 0.0;
                string rawClass = unit != null && !string.IsNullOrEmpty(unit.UnitClass) ? unit.UnitClass.Trim() : string.Empty;
                string unitClass = entryId.StartsWith("biped_", StringComparison.Ordinal) &&
                    (string.IsNullOrEmpty(rawClass) || rawClass == "armour" || rawClass == "armor")
                    ? "walker"
                    : (!string.IsNullOrEmpty(rawClass) ? rawClass : (entryId.StartsWith("biped_", StringComparison.Ordinal) ? "walker" : "vehicle"));
                int expectedShare = ExpectedStructureSharePct(unitClass);

                if (def.Str("output_lots", "pooled") != "each")
                {
                    defObj["output_lots"] = JsonNode.FromString("each");
                    fixedCount++;
                }

                string expectedKit = HullKitPrefix + entryId;
                var outputs = def["outputs"].AsArray();
                bool kitOk = outputs != null && outputs.Count == 1 && outputs[0].IsObject
                    && outputs[0].Str("commodity", string.Empty) == expectedKit
                    && outputs[0].Int("units", 0) == 1;
                if (!kitOk)
                {
                    var outArr = JsonNode.NewArray();
                    var line = JsonNode.NewObject();
                    line.AsObject()["commodity"] = JsonNode.FromString(expectedKit);
                    line.AsObject()["units"] = JsonNode.FromLong(1L);
                    outArr.AsArray().Add(line);
                    defObj["outputs"] = outArr;
                    fixedCount++;
                }

                string expectedTier = ExpectedYardTier(entryId);
                var expectedReqs = expectedTier == "standard"
                    ? new[] { YardCapability }
                    : new[] { YardCapability, YardHeavyCapability };
                var curReqs = def["requires"].AsArray();
                bool reqsOk = curReqs != null && curReqs.Count == expectedReqs.Length;
                if (reqsOk)
                {
                    for (int i = 0; i < expectedReqs.Length; i++)
                    {
                        if (curReqs[i].AsString(string.Empty) != expectedReqs[i])
                        {
                            reqsOk = false;
                            break;
                        }
                    }
                }
                if (!reqsOk)
                {
                    var reqArr = JsonNode.NewArray();
                    for (int i = 0; i < expectedReqs.Length; i++)
                        reqArr.AsArray().Add(JsonNode.FromString(expectedReqs[i]));
                    defObj["requires"] = reqArr;
                    fixedCount++;
                }

                if (dryMassT > 0.0)
                {
                    int expectedWu = ExpectedBuildDays(dryMassT) * WorkUnitsPerDay;
                    if (def.Int("work_units", 0) != expectedWu)
                    {
                        defObj["work_units"] = JsonNode.FromLong(expectedWu);
                        fixedCount++;
                    }
                }
                else if (def.Int("work_units", 0) <= 0)
                {
                    defObj["work_units"] = JsonNode.FromLong(2L * WorkUnitsPerDay);
                    fixedCount++;
                }

                int alloysT = 0;
                int fittingsT = 0;
                int alloyLines = 0;
                int fittingLines = 0;
                var otherOrder = new List<string>();
                var otherByComm = new Dictionary<string, int>(StringComparer.Ordinal);
                bool hadDupOther = false;
                bool hadBadInput = false;
                var inputs = def["inputs"].AsArray();
                if (inputs != null)
                {
                    for (int i = 0; i < inputs.Count; i++)
                    {
                        var line = inputs[i];
                        if (!line.IsObject)
                        {
                            hadBadInput = true;
                            continue;
                        }
                        string comm = line.Str("commodity", string.Empty).Trim();
                        int rawQty = line.Int("units", 0);
                        if (string.IsNullOrEmpty(comm) || rawQty <= 0)
                            hadBadInput = true;
                        int qty = Math.Max(0, rawQty);
                        if (comm == "structural_alloys") { alloysT += qty; alloyLines++; }
                        else if (comm == "industrial_parts") { fittingsT += qty; fittingLines++; }
                        else if (!string.IsNullOrEmpty(comm))
                        {
                            if (otherByComm.ContainsKey(comm)) { hadDupOther = true; otherByComm[comm] += qty; }
                            else { otherOrder.Add(comm); otherByComm[comm] = qty; }
                        }
                    }
                }
                int totalBulkT = alloysT + fittingsT;
                int currentShare = totalBulkT > 0 ? (int)Math.Round(alloysT * 100.0 / totalBulkT, MidpointRounding.AwayFromZero) : 0;
                bool overMass = dryMassT > 0.0 && totalBulkT > (int)Math.Ceiling(dryMassT * 1.05) + 2;
                bool hasDupBulk = alloyLines > 1 || fittingLines > 1 || hadDupOther;
                bool needsRebalance = alloysT <= 0 || fittingsT <= 0 || Math.Abs(currentShare - expectedShare) > 8 || overMass;

                if (needsRebalance || hasDupBulk || hadBadInput)
                {
                    int targetTotal = overMass
                        ? Math.Max(4, (int)Math.Round(dryMassT * 0.92, MidpointRounding.AwayFromZero))
                        : (totalBulkT > 0 ? totalBulkT : (dryMassT > 0.0 ? Math.Max(4, (int)Math.Round(dryMassT * 0.92, MidpointRounding.AwayFromZero)) : 4));
                    int nextAlloys = needsRebalance ? Math.Max(1, (int)Math.Round(targetTotal * expectedShare / 100.0, MidpointRounding.AwayFromZero)) : alloysT;
                    int nextFittings = needsRebalance ? Math.Max(1, targetTotal - nextAlloys) : fittingsT;

                    var nextInputs = JsonNode.NewArray();
                    var alloyLine = JsonNode.NewObject();
                    alloyLine.AsObject()["commodity"] = JsonNode.FromString("structural_alloys");
                    alloyLine.AsObject()["units"] = JsonNode.FromLong(nextAlloys);
                    nextInputs.AsArray().Add(alloyLine);

                    var partLine = JsonNode.NewObject();
                    partLine.AsObject()["commodity"] = JsonNode.FromString("industrial_parts");
                    partLine.AsObject()["units"] = JsonNode.FromLong(nextFittings);
                    nextInputs.AsArray().Add(partLine);

                    for (int i = 0; i < otherOrder.Count; i++)
                    {
                        var oLine = JsonNode.NewObject();
                        oLine.AsObject()["commodity"] = JsonNode.FromString(otherOrder[i]);
                        oLine.AsObject()["units"] = JsonNode.FromLong(Math.Max(1, otherByComm[otherOrder[i]]));
                        nextInputs.AsArray().Add(oLine);
                    }

                    defObj["inputs"] = nextInputs;
                    fixedCount++;
                }
            }

            return fixedCount > 0 ? cloned : doc;
        }

        public sealed class StudioShipyardQueueReport
        {
            public int StandardSlipways;
            public int HeavySlipways;
            public int TotalHulls;
            public int StandardHulls;
            public int HeavyHulls;
            public int StandardMakespanHours;
            public double StandardMakespanDays;
            public int HeavyMakespanHours;
            public double HeavyMakespanDays;
            public int FleetMakespanHours;
            public double FleetMakespanDays;
            public string BottleneckTier = "balanced";
            public int TotalAlloysT;
            public int TotalFittingsT;
            public long TotalFleetBillCr;
        }

        public static JsonNode StampHullLayupPreset(JsonNode doc, string presetId, out string createdId)
        {
            createdId = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(presetId)) return doc;

            string baseId, label;
            int alloysT, fittingsT, workUnits;
            switch (presetId.Trim())
            {
                case "dray_hauler":
                    baseId = "dray"; label = "Dray hull"; alloysT = 163; fittingsT = 55; workUnits = 288;
                    break;
                case "prospector_rig":
                    baseId = "tv_prospector"; label = "Prospector hull"; alloysT = 5; fittingsT = 2; workUnits = 48;
                    break;
                case "line_tank":
                    baseId = "line_tank"; label = "Line tank hull"; alloysT = 20; fittingsT = 7; workUnits = 48;
                    break;
                case "biped_walker":
                    baseId = "biped_mk1"; label = "Mk1 biped hull"; alloysT = 34; fittingsT = 15; workUnits = 72;
                    break;
                default:
                    return doc;
            }

            var cloned = doc.Clone();
            if (!cloned["entries"].IsObject) cloned["entries"] = JsonNode.NewObject();
            var entries = cloned["entries"].AsObject();

            createdId = baseId;
            int suffix = 2;
            while (entries.ContainsKey(createdId)) createdId = $"{baseId}_{suffix++}";

            string tier = ExpectedYardTier(createdId);
            var reqArr = JsonNode.NewArray();
            reqArr.Add(JsonNode.FromString(YardCapability));
            if (tier != "standard") reqArr.Add(JsonNode.FromString(YardHeavyCapability));

            var inputs = JsonNode.NewArray();
            var aLine = JsonNode.NewObject();
            aLine["commodity"] = JsonNode.FromString("structural_alloys");
            aLine["units"] = JsonNode.FromLong(alloysT);
            inputs.Add(aLine);
            var fLine = JsonNode.NewObject();
            fLine["commodity"] = JsonNode.FromString("industrial_parts");
            fLine["units"] = JsonNode.FromLong(fittingsT);
            inputs.Add(fLine);

            var outputs = JsonNode.NewArray();
            var oLine = JsonNode.NewObject();
            oLine["commodity"] = JsonNode.FromString(HullKitPrefix + createdId);
            oLine["units"] = JsonNode.FromLong(1);
            outputs.Add(oLine);

            var def = JsonNode.NewObject();
            def["label"] = JsonNode.FromString(label);
            def["output_lots"] = JsonNode.FromString("each");
            def["inputs"] = inputs;
            def["outputs"] = outputs;
            def["requires"] = reqArr;
            def["work_units"] = JsonNode.FromLong(workUnits);

            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString("recipe");
            entry["def"] = def;
            entries[createdId] = entry;
            return cloned;
        }

        private static int LptMakespanHours(List<StudioHullLayupRow> rows, int slipwayCount)
        {
            if (rows.Count == 0 || slipwayCount <= 0) return 0;
            var sorted = new List<StudioHullLayupRow>(rows);
            sorted.Sort((a, b) =>
            {
                int cmp = b.WorkUnits.CompareTo(a.WorkUnits);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.EntryId, b.EntryId);
            });
            int[] loads = new int[slipwayCount];
            for (int i = 0; i < sorted.Count; i++)
            {
                int minIdx = 0;
                for (int j = 1; j < loads.Length; j++)
                    if (loads[j] < loads[minIdx]) minIdx = j;
                loads[minIdx] += Math.Max(0, sorted[i].WorkUnits);
            }
            int max = 0;
            for (int i = 0; i < loads.Length; i++)
                if (loads[i] > max) max = loads[i];
            return max;
        }

        public static StudioShipyardQueueReport ScheduleShipyardQueue(
            JsonNode doc,
            int standardSlipways = 2,
            int heavySlipways = 1,
            IReadOnlyList<StudioUnitCatalogEntry> unitsCatalog = null,
            IReadOnlyList<StudioGoodEntry> goodsCatalog = null)
        {
            int stdCap = Math.Max(1, Math.Min(8, standardSlipways));
            int hvyCap = Math.Max(1, Math.Min(8, heavySlipways));
            var audit = Audit(doc, unitsCatalog, goodsCatalog);

            var stdRows = new List<StudioHullLayupRow>();
            var heavyRows = new List<StudioHullLayupRow>();
            int totalAlloys = 0;
            int totalFittings = 0;
            long totalBill = 0;
            for (int i = 0; i < audit.Rows.Count; i++)
            {
                var r = audit.Rows[i];
                if (r.YardTier == "standard") stdRows.Add(r);
                else heavyRows.Add(r);
                totalAlloys += r.AlloysT;
                totalFittings += r.FittingsT;
                totalBill += r.TotalHullBillCr;
            }

            int stdHrs = LptMakespanHours(stdRows, stdCap);
            int hvyHrs = LptMakespanHours(heavyRows, hvyCap);
            int fleetHrs = Math.Max(stdHrs, hvyHrs);

            return new StudioShipyardQueueReport
            {
                StandardSlipways = stdCap,
                HeavySlipways = hvyCap,
                TotalHulls = audit.Rows.Count,
                StandardHulls = stdRows.Count,
                HeavyHulls = heavyRows.Count,
                StandardMakespanHours = stdHrs,
                StandardMakespanDays = Math.Round(stdHrs / (double)WorkUnitsPerDay, 1, MidpointRounding.AwayFromZero),
                HeavyMakespanHours = hvyHrs,
                HeavyMakespanDays = Math.Round(hvyHrs / (double)WorkUnitsPerDay, 1, MidpointRounding.AwayFromZero),
                FleetMakespanHours = fleetHrs,
                FleetMakespanDays = Math.Round(fleetHrs / (double)WorkUnitsPerDay, 1, MidpointRounding.AwayFromZero),
                BottleneckTier = stdHrs > hvyHrs ? "standard" : hvyHrs > stdHrs ? "heavy" : "balanced",
                TotalAlloysT = totalAlloys,
                TotalFittingsT = totalFittings,
                TotalFleetBillCr = totalBill,
            };
        }

        // =========================================================================
        // Shipyard Hull Layup Fleet Coverage & Slipway Readiness + 1-Click Full
        // Fleet Hull Sync & BOM Healer (Engine #81 / PR 199)
        // =========================================================================

        public sealed class StudioHullLayupReadinessReport
        {
            public StudioHullLayupAuditReport Audit;
            public StudioShipyardQueueReport Queue;
            public readonly List<string> EligibleFleetUnitIds = new List<string>();
            public readonly List<string> UncoveredUnitIds = new List<string>();
            public readonly List<string> OrphanHullEntryIds = new List<string>();
            public int FleetCoveragePct = 100;
            public int StdSlipwayUtilizationPct = 100;
            public int HeavySlipwayUtilizationPct = 100;
            public int BomFindingsCount;
            public int AutoFixableCount;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease;
            public string NextPriorityAction = "Shipyard hull layup fleet checks passed";
        }

        public sealed class StudioHullLayupFleetHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int TotalFixes;
            public int BomFixes;
            public readonly List<string> PrunedOrphanIds = new List<string>();
            public readonly List<string> SynthesizedEntryIds = new List<string>();
            public int BeforeScore;
            public int AfterScore;
            public string Summary = string.Empty;
        }

        private static readonly string[] ExemptShipyardPatterns =
        {
            "drone", "carrier", "target", "relay",
            "corvette", "halcyon", "raider", "station"
        };

        private static readonly HashSet<string> ExemptShipyardClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "capital", "station", "drone"
        };

        public static bool IsShipyardBuildableUnit(StudioUnitCatalogEntry unit)
        {
            if (unit == null || string.IsNullOrEmpty(unit.UnitId) || !unit.UnitId.StartsWith("tacsim.unit.", StringComparison.Ordinal))
                return false;
            string cls = (unit.UnitClass ?? string.Empty).Trim();
            if (ExemptShipyardClasses.Contains(cls)) return false;
            string low = unit.UnitId.ToLowerInvariant();
            for (int i = 0; i < ExemptShipyardPatterns.Length; i++)
            {
                if (low.Contains(ExemptShipyardPatterns[i])) return false;
            }
            return true;
        }

        private static string GradeFromScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 65) return "C";
            if (score >= 50) return "D";
            return "F";
        }

        private static string ResolveHullUnitClass(string entryId, string rawClass)
        {
            string c = (rawClass ?? string.Empty).Trim();
            if (entryId.StartsWith("biped_", StringComparison.Ordinal) &&
                (string.IsNullOrEmpty(c) || c == "armour" || c == "armor"))
                return "walker";
            return !string.IsNullOrEmpty(c) ? c : (entryId.StartsWith("biped_", StringComparison.Ordinal) ? "walker" : "vehicle");
        }

        private static JsonNode BuildSynthesizedHullRecipe(string entryId, StudioUnitCatalogEntry unit)
        {
            string unitClass = ResolveHullUnitClass(entryId, unit.UnitClass);
            double dryMassT = !double.IsNaN(unit.DryMassT) && !double.IsInfinity(unit.DryMassT) && unit.DryMassT > 0.0
                ? unit.DryMassT
                : 40.0;
            int expectedShare = ExpectedStructureSharePct(unitClass);
            int targetTotal = Math.Max(4, (int)Math.Round(dryMassT * 0.92, MidpointRounding.AwayFromZero));
            int alloysT = Math.Max(1, (int)Math.Round((targetTotal * expectedShare) / 100.0, MidpointRounding.AwayFromZero));
            int fittingsT = Math.Max(1, targetTotal - alloysT);
            int workUnits = ExpectedBuildDays(dryMassT) * WorkUnitsPerDay;
            string tier = ExpectedYardTier(entryId);

            string rawLabel = (unit.Label ?? string.Empty).Trim();
            string label = !string.IsNullOrEmpty(rawLabel)
                ? (rawLabel.EndsWith("hull", StringComparison.OrdinalIgnoreCase) ? rawLabel : rawLabel + " hull")
                : entryId + " hull";

            var reqArr = JsonNode.NewArray();
            reqArr.Add(JsonNode.FromString(YardCapability));
            if (tier != "standard") reqArr.Add(JsonNode.FromString(YardHeavyCapability));

            var inputs = JsonNode.NewArray();
            var aLine = JsonNode.NewObject();
            aLine["commodity"] = JsonNode.FromString("structural_alloys");
            aLine["units"] = JsonNode.FromLong(alloysT);
            inputs.Add(aLine);
            var fLine = JsonNode.NewObject();
            fLine["commodity"] = JsonNode.FromString("industrial_parts");
            fLine["units"] = JsonNode.FromLong(fittingsT);
            inputs.Add(fLine);

            var outputs = JsonNode.NewArray();
            var oLine = JsonNode.NewObject();
            oLine["commodity"] = JsonNode.FromString(HullKitPrefix + entryId);
            oLine["units"] = JsonNode.FromLong(1L);
            outputs.Add(oLine);

            var def = JsonNode.NewObject();
            def["label"] = JsonNode.FromString(label);
            def["output_lots"] = JsonNode.FromString("each");
            def["inputs"] = inputs;
            def["outputs"] = outputs;
            def["requires"] = reqArr;
            def["work_units"] = JsonNode.FromLong(workUnits);

            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString("recipe");
            entry["def"] = def;
            return entry;
        }

        public static StudioHullLayupReadinessReport AnalyzeReadiness(
            JsonNode doc,
            IReadOnlyList<StudioUnitCatalogEntry> unitsCatalog = null,
            IReadOnlyList<StudioGoodEntry> goodsCatalog = null,
            int standardSlipways = 2,
            int heavySlipways = 1)
        {
            var audit = Audit(doc, unitsCatalog, goodsCatalog);
            var queue = ScheduleShipyardQueue(doc, standardSlipways, heavySlipways, unitsCatalog, goodsCatalog);
            var rep = new StudioHullLayupReadinessReport
            {
                Audit = audit,
                Queue = queue,
            };

            var authoredIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < audit.Rows.Count; i++)
                authoredIds.Add(audit.Rows[i].EntryId);

            if (unitsCatalog != null && unitsCatalog.Count > 0)
            {
                for (int i = 0; i < unitsCatalog.Count; i++)
                {
                    var u = unitsCatalog[i];
                    if (IsShipyardBuildableUnit(u))
                        rep.EligibleFleetUnitIds.Add(u.UnitId);
                }
                rep.EligibleFleetUnitIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < rep.EligibleFleetUnitIds.Count; i++)
                {
                    string uid = rep.EligibleFleetUnitIds[i];
                    string entryId = uid.Substring("tacsim.unit.".Length);
                    if (!authoredIds.Contains(entryId))
                        rep.UncoveredUnitIds.Add(uid);
                }

                for (int i = 0; i < audit.Rows.Count; i++)
                {
                    if (!audit.Rows[i].MatchedUnit)
                        rep.OrphanHullEntryIds.Add(audit.Rows[i].EntryId);
                }
                rep.OrphanHullEntryIds.Sort(StringComparer.Ordinal);
            }

            rep.FleetCoveragePct = rep.EligibleFleetUnitIds.Count > 0
                ? (int)Math.Round(((rep.EligibleFleetUnitIds.Count - rep.UncoveredUnitIds.Count) * 100.0) / rep.EligibleFleetUnitIds.Count, MidpointRounding.AwayFromZero)
                : 100;

            rep.StdSlipwayUtilizationPct = queue.FleetMakespanHours > 0
                ? (int)Math.Round((queue.StandardMakespanHours * 100.0) / queue.FleetMakespanHours, MidpointRounding.AwayFromZero)
                : 100;
            rep.HeavySlipwayUtilizationPct = queue.FleetMakespanHours > 0
                ? (int)Math.Round((queue.HeavyMakespanHours * 100.0) / queue.FleetMakespanHours, MidpointRounding.AwayFromZero)
                : 100;

            int bomFindings = 0;
            for (int i = 0; i < audit.Findings.Count; i++)
            {
                if (audit.Findings[i].Code != "MISSING_HULL_UNIT") bomFindings++;
            }
            rep.BomFindingsCount = bomFindings;
            rep.AutoFixableCount = bomFindings + rep.UncoveredUnitIds.Count + rep.OrphanHullEntryIds.Count;

            rep.ReadinessScore = Math.Max(0, Math.Min(100, audit.HealthScore - rep.UncoveredUnitIds.Count * 10));
            rep.Grade = GradeFromScore(rep.ReadinessScore);
            rep.ReadyForRelease = audit.IsHullPack
                && audit.ErrorCount == 0
                && rep.UncoveredUnitIds.Count == 0
                && rep.ReadinessScore >= 80;

            if (rep.AutoFixableCount > 0)
                rep.NextPriorityAction = $"Heal {rep.AutoFixableCount} shipyard hull layup issue(s) in 1 click";
            else if (!audit.IsHullPack)
                rep.NextPriorityAction = "Stamp a shipyard hull layup recipe to initialize this pack";
            else
                rep.NextPriorityAction = "Shipyard hull layup fleet checks passed";

            return rep;
        }

        public static StudioHullLayupFleetHealResult HealFleetPack(
            JsonNode doc,
            IReadOnlyList<StudioUnitCatalogEntry> unitsCatalog = null,
            IReadOnlyList<StudioGoodEntry> goodsCatalog = null)
        {
            var before = AnalyzeReadiness(doc, unitsCatalog, goodsCatalog);
            int beforeScore = before.ReadinessScore;
            if (doc == null || !doc.IsObject)
            {
                return new StudioHullLayupFleetHealResult
                {
                    Doc = doc,
                    Changed = false,
                    BeforeScore = beforeScore,
                    AfterScore = beforeScore,
                    Summary = "Shipyard hull layup fleet pack is already clean (0 fixes needed)."
                };
            }

            var baseRepaired = Repair(doc, unitsCatalog, out int bomFixes);
            var working = bomFixes > 0 ? baseRepaired : doc.Clone();
            if (!working["entries"].IsObject) working["entries"] = JsonNode.NewObject();
            var entries = working["entries"].AsObject();

            var res = new StudioHullLayupFleetHealResult
            {
                BeforeScore = beforeScore,
                BomFixes = bomFixes,
            };

            for (int i = 0; i < before.OrphanHullEntryIds.Count; i++)
            {
                string orphanId = before.OrphanHullEntryIds[i];
                if (entries.Remove(orphanId))
                    res.PrunedOrphanIds.Add(orphanId);
            }

            var unitById = new Dictionary<string, StudioUnitCatalogEntry>(StringComparer.Ordinal);
            if (unitsCatalog != null)
            {
                for (int i = 0; i < unitsCatalog.Count; i++)
                {
                    if (unitsCatalog[i] != null && !string.IsNullOrEmpty(unitsCatalog[i].UnitId))
                        unitById[unitsCatalog[i].UnitId] = unitsCatalog[i];
                }
            }
            for (int i = 0; i < before.UncoveredUnitIds.Count; i++)
            {
                string uid = before.UncoveredUnitIds[i];
                string entryId = uid.Substring("tacsim.unit.".Length);
                if (!unitById.TryGetValue(uid, out var unit) || entries.ContainsKey(entryId)) continue;
                entries[entryId] = BuildSynthesizedHullRecipe(entryId, unit);
                res.SynthesizedEntryIds.Add(entryId);
            }

            res.TotalFixes = bomFixes + res.PrunedOrphanIds.Count + res.SynthesizedEntryIds.Count;
            if (res.TotalFixes == 0)
            {
                res.Doc = doc;
                res.Changed = false;
                res.AfterScore = beforeScore;
                res.Summary = "Shipyard hull layup fleet pack is already clean (0 fixes needed).";
                return res;
            }

            var after = AnalyzeReadiness(working, unitsCatalog, goodsCatalog);
            var summaryParts = new List<string>();
            if (bomFixes > 0) summaryParts.Add($"repaired {bomFixes} BOM/tier invariant(s)");
            if (res.PrunedOrphanIds.Count > 0) summaryParts.Add($"pruned {res.PrunedOrphanIds.Count} orphan hull(s)");
            if (res.SynthesizedEntryIds.Count > 0) summaryParts.Add($"synthesized {res.SynthesizedEntryIds.Count} missing hull(s)");

            res.Doc = working;
            res.Changed = true;
            res.AfterScore = after.ReadinessScore;
            res.Summary = $"Healed shipyard hull pack ({string.Join(", ", summaryParts)}): {beforeScore}% -> {after.ReadinessScore}% (Grade {after.Grade}).";
            return res;
        }
    }
}
