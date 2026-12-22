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

        public static int ExpectedStructureSharePct(string unitClass)
        {
            string c = (unitClass ?? string.Empty).Trim().ToLowerInvariant();
            if (c == "walker") return 70;
            if (c == "drone") return 65;
            return 75;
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
                string unitClass = !string.IsNullOrEmpty(rawClass) ? rawClass : "vehicle";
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

        /// <summary>
        /// Put back in bounds the recipe figures that PinnedRecipe::new and RecipeLine::new refuse
        /// (crates/mush-industry/src/workorder.rs): a line of no units, a line that names no good, and a recipe
        /// of no work. Bills, build times and yard tiers stay as authored.
        /// </summary>
        private static JsonNode MendHullRecipes(
            JsonNode doc,
            IReadOnlyList<StudioUnitCatalogEntry> unitsCatalog,
            out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc["entries"].IsObject) return doc;
            var cloned = doc.Clone();
            foreach (var kv in cloned["entries"].AsObject())
            {
                var def = kv.Value["def"];
                if (kv.Value.Str("kind", string.Empty) != "recipe" || !IsHullRecipeDef(def)) continue;

                foreach (string side in new[] { "inputs", "outputs" })
                {
                    var lines = def[side].AsArray();
                    if (lines == null) continue;
                    int all = lines.Count;
                    if (lines.Exists(line => !string.IsNullOrWhiteSpace(line.Str("commodity", string.Empty))))
                        lines.RemoveAll(line => string.IsNullOrWhiteSpace(line.Str("commodity", string.Empty)));
                    fixedCount += all - lines.Count;
                    for (int i = 0; i < lines.Count; i++)
                    {
                        if (string.IsNullOrWhiteSpace(lines[i].Str("commodity", string.Empty)) || lines[i].Double("units", 0.0) > 0.0) continue;
                        lines[i]["units"] = JsonNode.FromLong(1L);
                        fixedCount++;
                    }
                }

                if (!def["work_units"].IsNull && def.Double("work_units", 0.0) <= 0.0)
                {
                    double dryMassT = 0.0;
                    for (int i = 0; unitsCatalog != null && i < unitsCatalog.Count; i++)
                        if (unitsCatalog[i] != null && unitsCatalog[i].UnitId == "tacsim.unit." + kv.Key) { dryMassT = unitsCatalog[i].DryMassT; break; }
                    def["work_units"] = JsonNode.FromLong((long)ExpectedBuildDays(dryMassT) * WorkUnitsPerDay);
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
            bool heavyYard;
            switch (presetId.Trim())
            {
                case "dray_hauler":
                    baseId = "dray"; label = "Dray hull"; alloysT = 163; fittingsT = 55; workUnits = 288; heavyYard = false;
                    break;
                case "prospector_rig":
                    baseId = "tv_prospector"; label = "Prospector hull"; alloysT = 5; fittingsT = 2; workUnits = 48; heavyYard = false;
                    break;
                case "line_tank":
                    baseId = "line_tank"; label = "Line tank hull"; alloysT = 20; fittingsT = 7; workUnits = 48; heavyYard = true;
                    break;
                case "biped_walker":
                    baseId = "biped_mk1"; label = "Mk1 biped hull"; alloysT = 34; fittingsT = 15; workUnits = 72; heavyYard = true;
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

            var reqArr = JsonNode.NewArray();
            reqArr.Add(JsonNode.FromString(YardCapability));
            if (heavyYard) reqArr.Add(JsonNode.FromString(YardHeavyCapability));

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
        // Shipyard Hull Layup Fleet Coverage & Slipway Readiness, and its heal
        // (Engine #81 / PR 199)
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
            public int AutoFixableCount;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease;
            public string NextPriorityAction = "No fault found in the hull recipes";
        }

        public sealed class StudioHullLayupFleetHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int TotalFixes;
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

            MendHullRecipes(doc, unitsCatalog, out rep.AutoFixableCount);

            rep.ReadinessScore = Math.Max(0, Math.Min(100, audit.HealthScore - rep.UncoveredUnitIds.Count * 10));
            rep.Grade = GradeFromScore(rep.ReadinessScore);
            rep.ReadyForRelease = audit.IsHullPack
                && audit.ErrorCount == 0
                && rep.UncoveredUnitIds.Count == 0
                && rep.ReadinessScore >= 80;

            if (rep.AutoFixableCount > 0)
                rep.NextPriorityAction = $"Mend {rep.AutoFixableCount} figure(s) that the server refuses";
            else if (!audit.IsHullPack)
                rep.NextPriorityAction = "Stamp a shipyard hull layup recipe to initialize this pack";
            else if (rep.OrphanHullEntryIds.Count > 0)
                rep.NextPriorityAction = $"Check the hulls whose unit is neither on the server nor staged: {string.Join(", ", rep.OrphanHullEntryIds)}";
            else if (audit.Findings.Count > 0)
                rep.NextPriorityAction = audit.Findings[0].Message;
            else if (rep.UncoveredUnitIds.Count > 0)
                rep.NextPriorityAction = $"{rep.UncoveredUnitIds.Count} unit(s) have no hull recipe, so no yard can build them";

            return rep;
        }

        /// <summary>
        /// Mend the hull recipe figures that the server refuses (Q-53-21). It deletes no recipe, writes no new one,
        /// and leaves every legal bill, build time and yard tier as authored. A hull with no unit is reported.
        /// </summary>
        public static StudioHullLayupFleetHealResult HealFleetPack(
            JsonNode doc,
            IReadOnlyList<StudioUnitCatalogEntry> unitsCatalog = null,
            IReadOnlyList<StudioGoodEntry> goodsCatalog = null)
        {
            var before = AnalyzeReadiness(doc, unitsCatalog, goodsCatalog);
            var mended = MendHullRecipes(doc, unitsCatalog, out int fixedCount);
            var res = new StudioHullLayupFleetHealResult
            {
                Doc = mended,
                Changed = fixedCount > 0,
                TotalFixes = fixedCount,
                BeforeScore = before.ReadinessScore,
                AfterScore = before.ReadinessScore,
                Summary = "No hull recipe figure here needs mending.",
            };
            if (fixedCount == 0) return res;
            res.AfterScore = AnalyzeReadiness(mended, unitsCatalog, goodsCatalog).ReadinessScore;
            res.Summary = $"Mended {fixedCount} hull recipe figure(s) that the server refuses: {res.BeforeScore}% -> {res.AfterScore}%.";
            return res;
        }
    }
}
