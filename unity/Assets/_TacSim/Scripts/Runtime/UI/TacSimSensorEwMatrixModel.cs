// Unity Content Studio Doc 16 §9 Sensor Sight, Jamming Pod & Counter-Filter
// Matrix Analyzer — parity with web/src/lib/content/sensor-ew-matrix.ts (PR 53).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioSensorEwFinding
    {
        public string Severity = "warn";
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioCounterDetectionScenario
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public int RangeM;
        public bool LightWoodsPierced;
    }

    public sealed class StudioSensorEwReport
    {
        public string Label = string.Empty;
        public string Role = "sight"; // "sight" | "jammer" | "filter"
        public int ClearRangeM;
        public int JammedOnePodRangeM;
        public int BurnThroughOnePodRangeM;
        public int BurnThroughTwoPodsRangeM;
        public bool PiercesLightWoodsClear;
        public bool PiercesHeavyWoodsClear;
        public bool RestoresLightWoodsUnderJamming;
        public readonly List<StudioCounterDetectionScenario> Scenarios = new List<StudioCounterDetectionScenario>();
        public readonly List<StudioSensorEwFinding> Findings = new List<StudioSensorEwFinding>();
        public int ErrorCount;
        public int WarningCount;
    }

    public static class TacSimSensorEwMatrixModel
    {
        public const int MaxSensorRangeCells = 1_024;
        public const int MaxSensorAttenuation = 100;
        public const int MaxSensorClassifyMs = 600_000;
        public const int MaxSensorShareCells = 256;
        public const int MaxSensorSignaturePermille = 1_000;
        public const int MaxJamRadiusCells = 256;

        private const int RefSightClearGroundM = 540;
        private const int RefSightAttenuation = 40;
        private const int RefJamAttenuation = 25;
        private const int RefJamSigPermille = 150;
        private const int RefFilterAttenuation = 25;
        private const int RefFilterSigPermille = 75;
        private const int LightWoodsOpacity = 25;
        private const int HeavyWoodsOpacity = 60;

        /// <summary>Exact attenuation budget matching crates/tacsim/src/arena/perception.rs:541-558.</summary>
        private static int JammedAttenuationBudget(int sightAtten, int totalJamCost, int filterAttenRec)
        {
            int effectiveCost = Math.Max(0, totalJamCost - Math.Max(0, filterAttenRec));
            return Math.Max(0, sightAtten - effectiveCost);
        }

        public static StudioSensorEwReport Analyze(JsonNode def)
        {
            var rep = new StudioSensorEwReport();
            // An entry with no definition is checked as an empty one, as on the web.
            if (def == null || !def.IsObject) def = JsonNode.NewObject();
            rep.Label = def.Str("label", "Sensor");

            bool hasJam = def["jamming"].IsObject;
            bool hasEm = def["emission"].IsObject;
            rep.Role = hasJam ? "jammer" : hasEm ? "filter" : "sight";

            if (rep.Role == "jammer")
            {
                var jam = def["jamming"];
                int radiusCells = jam.Int("radius_cells", 0);
                int attenCost = jam.Int("attenuation_cost", 25);
                int sigPm = jam.Int("signature_permille", 150);

                if (radiusCells <= 0)
                    AddFinding(rep, "error", "JAMMER_RADIUS_ZERO", "Jamming bubble radius_cells must be positive.");
                else if (radiusCells > MaxJamRadiusCells)
                    AddFinding(rep, "error", "JAMMER_OUT_OF_BOUNDS", $"Jamming bubble radius_cells ({radiusCells}) exceeds {MaxJamRadiusCells}.");
                if (attenCost < 0 || attenCost > MaxSensorAttenuation)
                    AddFinding(rep, "error", "JAMMER_OUT_OF_BOUNDS", $"Jamming attenuation_cost ({attenCost}) must be within 0..{MaxSensorAttenuation}.");
                if (sigPm < 0 || sigPm > MaxSensorSignaturePermille)
                    AddFinding(rep, "error", "JAMMER_OUT_OF_BOUNDS", $"Jamming signature_permille ({sigPm}) must be within 0..{MaxSensorSignaturePermille}.");
                else if (sigPm > 750)
                    AddFinding(rep, "warn", "JAMMER_SIG_TOO_WEAK", $"Jamming signature factor ({sigPm} permille) barely hides targets.");

                int clampedAtten = Math.Max(0, Math.Min(MaxSensorAttenuation, attenCost));
                int clampedSig = Math.Max(0, Math.Min(MaxSensorSignaturePermille, sigPm));
                rep.ClearRangeM = RefSightClearGroundM;
                rep.JammedOnePodRangeM = (rep.ClearRangeM * clampedSig) / 1000;
                rep.BurnThroughOnePodRangeM = (rep.ClearRangeM * Math.Min(1000, clampedSig + RefFilterSigPermille)) / 1000;
                int twoPm = (clampedSig * clampedSig) / 1000;
                rep.BurnThroughTwoPodsRangeM = (rep.ClearRangeM * Math.Min(1000, twoPm + RefFilterSigPermille)) / 1000;
                int jam1Budget = JammedAttenuationBudget(RefSightAttenuation, clampedAtten, 0);
                int jam1FilterBudget = JammedAttenuationBudget(RefSightAttenuation, clampedAtten, RefFilterAttenuation);
                int jam2FilterBudget = JammedAttenuationBudget(RefSightAttenuation, clampedAtten * 2, RefFilterAttenuation);
                rep.PiercesLightWoodsClear = true;
                rep.RestoresLightWoodsUnderJamming = jam1FilterBudget >= LightWoodsOpacity;
                rep.Scenarios.Add(new StudioCounterDetectionScenario { Id = "clear", Label = "Baseline Mk1 Sight", RangeM = rep.ClearRangeM, LightWoodsPierced = true });
                rep.Scenarios.Add(new StudioCounterDetectionScenario { Id = "jam1", Label = "Inside 1x Jamming Bubble", RangeM = rep.JammedOnePodRangeM, LightWoodsPierced = jam1Budget >= LightWoodsOpacity });
                rep.Scenarios.Add(new StudioCounterDetectionScenario { Id = "jam1_filter", Label = "1x Bubble vs Mk1 Filter", RangeM = rep.BurnThroughOnePodRangeM, LightWoodsPierced = rep.RestoresLightWoodsUnderJamming });
                rep.Scenarios.Add(new StudioCounterDetectionScenario { Id = "jam2_filter", Label = "2x Stacked Bubbles vs Filter", RangeM = rep.BurnThroughTwoPodsRangeM, LightWoodsPierced = jam2FilterBudget >= LightWoodsOpacity });
            }
            else if (rep.Role == "filter")
            {
                var em = def["emission"];
                int attenRec = em.Int("attenuation_recovery", 0);
                int sigRec = em.Int("signature_recovery_permille", 0);

                if (attenRec <= 0 && sigRec <= 0)
                    AddFinding(rep, "error", "NON_POSITIVE_RECOVERY", "Counter-filter must recover positive attenuation or signature permille.");
                if (attenRec < 0 || attenRec > MaxSensorAttenuation)
                    AddFinding(rep, "error", "FILTER_OUT_OF_BOUNDS", $"Counter-filter attenuation_recovery ({attenRec}) must be within 0..{MaxSensorAttenuation}.");
                if (sigRec < 0 || sigRec > MaxSensorSignaturePermille)
                    AddFinding(rep, "error", "FILTER_OUT_OF_BOUNDS", $"Counter-filter signature_recovery_permille ({sigRec}) must be within 0..{MaxSensorSignaturePermille}.");
                else if (sigRec >= 850)
                    AddFinding(rep, "warn", "OVER_RECOVERY_FILTER", $"Signature recovery ({sigRec} permille) completely negates a jamming pod.");

                rep.ClearRangeM = RefSightClearGroundM;
                rep.JammedOnePodRangeM = (rep.ClearRangeM * RefJamSigPermille) / 1000;
                rep.BurnThroughOnePodRangeM = (rep.ClearRangeM * Math.Min(1000, RefJamSigPermille + Math.Max(0, sigRec))) / 1000;
                int twoPm = (RefJamSigPermille * RefJamSigPermille) / 1000;
                rep.BurnThroughTwoPodsRangeM = (rep.ClearRangeM * Math.Min(1000, twoPm + Math.Max(0, sigRec))) / 1000;
                int jam1RecBudget = JammedAttenuationBudget(RefSightAttenuation, RefJamAttenuation, attenRec);
                int jam2RecBudget = JammedAttenuationBudget(RefSightAttenuation, RefJamAttenuation * 2, attenRec);
                rep.PiercesLightWoodsClear = true;
                rep.RestoresLightWoodsUnderJamming = jam1RecBudget >= LightWoodsOpacity;
                rep.Scenarios.Add(new StudioCounterDetectionScenario { Id = "jam1_raw", Label = "Unfiltered in 1x Bubble", RangeM = rep.JammedOnePodRangeM, LightWoodsPierced = false });
                rep.Scenarios.Add(new StudioCounterDetectionScenario { Id = "jam1_rec", Label = "Burn-Through 1x Bubble", RangeM = rep.BurnThroughOnePodRangeM, LightWoodsPierced = rep.RestoresLightWoodsUnderJamming });
                rep.Scenarios.Add(new StudioCounterDetectionScenario { Id = "jam2_rec", Label = "Burn-Through 2x Bubbles", RangeM = rep.BurnThroughTwoPodsRangeM, LightWoodsPierced = jam2RecBudget >= LightWoodsOpacity });
            }
            else
            {
                int rawMaxCells = def.Int("max_range_cells", 60);
                int maxCells = Math.Max(1, rawMaxCells);
                int maxAtten = def.Int("max_attenuation", 0);
                int classifyMs = def.Int("classify_after_ms", 0);
                int shareCells = def.Int("share_range_cells", 0);

                if (rawMaxCells < 1 || rawMaxCells > MaxSensorRangeCells)
                    AddFinding(rep, "error", "RANGE_OUT_OF_BOUNDS", $"max_range_cells ({rawMaxCells}) must be within 1..{MaxSensorRangeCells}.");
                if (maxAtten < 0 || maxAtten > MaxSensorAttenuation)
                    AddFinding(rep, "error", "ATTENUATION_OUT_OF_BOUNDS", $"max_attenuation ({maxAtten}) must be within 0..{MaxSensorAttenuation}.");
                else if (maxAtten == 0)
                    AddFinding(rep, "warn", "ZERO_ATTENUATION_SIGHT", "Sight max_attenuation is 0.");
                if (classifyMs < 0 || classifyMs > MaxSensorClassifyMs)
                    AddFinding(rep, "error", "CLASSIFY_OUT_OF_BOUNDS", $"classify_after_ms ({classifyMs}) must be within 0..{MaxSensorClassifyMs}.");
                if (shareCells < 0 || shareCells > MaxSensorShareCells)
                    AddFinding(rep, "error", "SHARE_OUT_OF_BOUNDS", $"share_range_cells ({shareCells}) must be within 0..{MaxSensorShareCells}.");
                else if (shareCells > maxCells)
                    AddFinding(rep, "warn", "SHARE_EXCEEDS_RANGE", $"Share range ({shareCells} cells) exceeds max range ({maxCells} cells).");

                int groundStoppedPm = 900;
                var seenClasses = new HashSet<string>(StringComparer.Ordinal);
                var sigArr = def["signature"].AsArray();
                if (sigArr != null)
                {
                    for (int i = 0; i < sigArr.Count; i++)
                    {
                        var row = sigArr[i];
                        if (!row.IsObject) continue;
                        string cls = row.Str("class", string.Empty);
                        int mov = row.Int("moving_permille", 1000);
                        int stp = row.Int("stopped_permille", 1000);
                        if (!string.IsNullOrEmpty(cls) && !seenClasses.Add(cls))
                            AddFinding(rep, "error", "DUPLICATE_SIGNATURE_CLASS", $"Signature table names terrain class '{cls}' more than once.");
                        if (mov < 0 || mov > MaxSensorSignaturePermille || stp < 0 || stp > MaxSensorSignaturePermille)
                            AddFinding(rep, "error", "SIGNATURE_OVER_1000", $"Terrain '{cls}' signature factors ({mov}/{stp}) must be within 0..{MaxSensorSignaturePermille}.");
                        if (cls == "ground") groundStoppedPm = Math.Max(0, Math.Min(MaxSensorSignaturePermille, stp));
                        if (stp > mov)
                            AddFinding(rep, "warn", "STOPPED_EXCEEDS_MOVING", $"Terrain '{cls}' stopped signature ({stp}) exceeds moving ({mov}).");
                    }
                }

                int maxRangeM = maxCells * 10;
                rep.ClearRangeM = (maxRangeM * groundStoppedPm) / 1000;
                rep.JammedOnePodRangeM = (rep.ClearRangeM * RefJamSigPermille) / 1000;
                rep.BurnThroughOnePodRangeM = (rep.ClearRangeM * Math.Min(1000, RefJamSigPermille + RefFilterSigPermille)) / 1000;
                int twoPm = (RefJamSigPermille * RefJamSigPermille) / 1000;
                rep.BurnThroughTwoPodsRangeM = (rep.ClearRangeM * Math.Min(1000, twoPm + RefFilterSigPermille)) / 1000;
                int sightJam1Budget = JammedAttenuationBudget(maxAtten, RefJamAttenuation, 0);
                int sightJam1FilterBudget = JammedAttenuationBudget(maxAtten, RefJamAttenuation, RefFilterAttenuation);
                int sightJam2FilterBudget = JammedAttenuationBudget(maxAtten, RefJamAttenuation * 2, RefFilterAttenuation);
                rep.PiercesLightWoodsClear = maxAtten >= LightWoodsOpacity;
                rep.PiercesHeavyWoodsClear = maxAtten >= HeavyWoodsOpacity;
                rep.RestoresLightWoodsUnderJamming = sightJam1FilterBudget >= LightWoodsOpacity;
                rep.Scenarios.Add(new StudioCounterDetectionScenario { Id = "clear", Label = "Open Ground (Stopped)", RangeM = rep.ClearRangeM, LightWoodsPierced = rep.PiercesLightWoodsClear });
                rep.Scenarios.Add(new StudioCounterDetectionScenario { Id = "jam1", Label = "Inside 1x Jamming Bubble", RangeM = rep.JammedOnePodRangeM, LightWoodsPierced = sightJam1Budget >= LightWoodsOpacity });
                rep.Scenarios.Add(new StudioCounterDetectionScenario { Id = "jam1_filter", Label = "1x Bubble + Mk1 Filter", RangeM = rep.BurnThroughOnePodRangeM, LightWoodsPierced = rep.RestoresLightWoodsUnderJamming });
                rep.Scenarios.Add(new StudioCounterDetectionScenario { Id = "jam2_filter", Label = "2x Bubbles + Mk1 Filter", RangeM = rep.BurnThroughTwoPodsRangeM, LightWoodsPierced = sightJam2FilterBudget >= LightWoodsOpacity });
            }

            return rep;
        }

        /// <summary>
        /// Put back in bounds the figures of one sensor that the server's loader refuses, and drop a second row
        /// for the same ground (Q-53-21). What it takes stays as written: a sight that no cover blocks, a share
        /// radius past the sight's own range, a weak jammer, a filter that undoes a whole bubble.
        /// </summary>
        public static JsonNode NormalizeBounds(JsonNode doc, string entryId, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var next = doc.Clone();
            var entry = next["entries"][entryId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "sensor" || !entry["def"].IsObject) return doc;
            var def = entry["def"];
            int count = 0;
            // `low` is what a figure under the minimum becomes.
            void Bound(JsonNode of, string field, int min, int max, int low)
            {
                if (!IsNumericNode(of[field])) return;
                double value = of[field].AsDouble(0.0);
                if (value < min) of[field] = JsonNode.FromLong(low);
                else if (value > max) of[field] = JsonNode.FromLong(max);
                else return;
                count++;
            }

            var jam = def["jamming"];
            var em = def["emission"];
            Bound(def, "max_range_cells", 1, MaxSensorRangeCells, jam.IsObject || em.IsObject ? 1 : 60);
            Bound(def, "max_attenuation", 0, MaxSensorAttenuation, 0);
            Bound(def, "classify_after_ms", 0, MaxSensorClassifyMs, 0);
            Bound(def, "share_range_cells", 0, MaxSensorShareCells, 0);
            if (jam.IsObject)
            {
                Bound(jam, "radius_cells", 1, MaxJamRadiusCells, 6);
                Bound(jam, "attenuation_cost", 0, MaxSensorAttenuation, 0);
                Bound(jam, "signature_permille", 0, MaxSensorSignaturePermille, 0);
            }
            // A key that the server does not know may hold the figure, so the block stays as written.
            bool emKnown = em.IsObject;
            if (emKnown)
                foreach (string key in em.AsObject().Keys)
                    emKnown &= key == "attenuation_recovery" || key == "signature_recovery_permille";
            if (emKnown)
            {
                Bound(em, "attenuation_recovery", 0, MaxSensorAttenuation, 0);
                Bound(em, "signature_recovery_permille", 0, MaxSensorSignaturePermille, 0);
                if (em.Double("attenuation_recovery", 0.0) == 0.0 && em.Double("signature_recovery_permille", 0.0) == 0.0)
                {
                    em["attenuation_recovery"] = JsonNode.FromLong(25L);
                    em["signature_recovery_permille"] = JsonNode.FromLong(75L);
                    count++;
                }
            }
            var signature = def["signature"].AsArray();
            if (signature != null)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var rows = JsonNode.NewArray();
                foreach (var row in signature)
                {
                    string ground = row.Str("class", string.Empty);
                    if (ground.Length > 0 && !seen.Add(ground)) { count++; continue; }
                    if (row.IsObject)
                    {
                        Bound(row, "moving_permille", 0, MaxSensorSignaturePermille, 0);
                        Bound(row, "stopped_permille", 0, MaxSensorSignaturePermille, 0);
                    }
                    rows.Add(row.Clone());
                }
                def["signature"] = rows;
            }
            fixedCount = count;
            return count > 0 ? next : doc;
        }

        private static void AddFinding(StudioSensorEwReport rep, string sev, string code, string msg)
        {
            rep.Findings.Add(new StudioSensorEwFinding { Severity = sev, Code = code, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }

        // =========================================================================
        // Sensor / EW Archetype Presets & Terrain Jamming Envelope Simulator (PR 153)
        // =========================================================================

        public sealed class StudioSensorTerrainEnvelopeRow
        {
            public string Terrain = string.Empty;
            public int MovingRangeM;
            public int StoppedRangeM;
            public int TerrainOpacity;
            public bool PiercesCover;
        }

        public sealed class StudioSensorEnvelopeReport
        {
            public string Role = "sight";
            public int JamPodCount;
            public bool HasFilter;
            public int EffectiveSigPermille = 1000;
            public int AttenuationBudget;
            public int PiercedCoverCount;
            public readonly List<StudioSensorTerrainEnvelopeRow> Rows = new List<StudioSensorTerrainEnvelopeRow>();
        }

        private static readonly (string terrain, int mov, int stp)[] VisualSigRows =
        {
            ("road", 1000, 1000),
            ("ground", 1000, 900),
            ("grass", 1000, 800),
            ("rubble", 950, 700),
            ("woods_light", 900, 650),
            ("woods_heavy", 800, 500),
        };

        private static readonly (string terrain, int mov, int stp)[] ThermalSigRows =
        {
            ("road", 1000, 1000),
            ("ground", 1000, 980),
            ("grass", 1000, 960),
            ("rubble", 1000, 950),
            ("woods_light", 960, 920),
            ("woods_heavy", 920, 880),
        };

        private static readonly (string terrain, int opacity)[] CanonicalTerrainOpacity =
        {
            ("road", 0),
            ("ground", 0),
            ("grass", 0),
            ("rubble", 10),
            ("woods_light", 25),
            ("woods_heavy", 60),
        };

        private static JsonNode BuildSigArray((string terrain, int mov, int stp)[] rows)
        {
            var arr = JsonNode.NewArray();
            for (int i = 0; i < rows.Length; i++)
            {
                var o = JsonNode.NewObject();
                o["class"] = JsonNode.FromString(rows[i].terrain);
                o["moving_permille"] = JsonNode.FromLong(rows[i].mov);
                o["stopped_permille"] = JsonNode.FromLong(rows[i].stp);
                arr.AsArray().Add(o);
            }
            return arr;
        }

        public static JsonNode ApplySensorEwPreset(JsonNode doc, string entryId, string presetId)
        {
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var entry = doc["entries"][entryId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "sensor") return doc;

            var next = doc.Clone();
            var oldDef = next["entries"][entryId]["def"];
            string note = oldDef.IsObject ? oldDef.Str("note", string.Empty) : string.Empty;
            var def = JsonNode.NewObject();

            if (string.Equals(presetId, "thermal_mk1", StringComparison.Ordinal))
            {
                def["label"] = JsonNode.FromString("Mk1 thermal sight");
                def["max_range_cells"] = JsonNode.FromLong(45L);
                def["max_attenuation"] = JsonNode.FromLong(30L);
                def["classify_after_ms"] = JsonNode.FromLong(5000L);
                def["sees_wrecks"] = JsonNode.FromBool(false);
                def["share_range_cells"] = JsonNode.FromLong(30L);
                def["signature"] = BuildSigArray(ThermalSigRows);
                def["emission"] = JsonNode.Null;
                def["jamming"] = JsonNode.Null;
            }
            else if (string.Equals(presetId, "ecm_mk1", StringComparison.Ordinal))
            {
                def["label"] = JsonNode.FromString("Mk1 jamming pod");
                def["max_range_cells"] = JsonNode.FromLong(1L);
                def["max_attenuation"] = JsonNode.FromLong(0L);
                def["classify_after_ms"] = JsonNode.FromLong(0L);
                def["sees_wrecks"] = JsonNode.FromBool(false);
                def["share_range_cells"] = JsonNode.FromLong(0L);
                def["signature"] = JsonNode.NewArray();
                def["emission"] = JsonNode.Null;
                var jam = JsonNode.NewObject();
                jam["radius_cells"] = JsonNode.FromLong(6L);
                jam["attenuation_cost"] = JsonNode.FromLong(25L);
                jam["signature_permille"] = JsonNode.FromLong(150L);
                def["jamming"] = jam;
            }
            else if (string.Equals(presetId, "eccm_mk1", StringComparison.Ordinal))
            {
                def["label"] = JsonNode.FromString("Mk1 counter-filter");
                def["max_range_cells"] = JsonNode.FromLong(1L);
                def["max_attenuation"] = JsonNode.FromLong(0L);
                def["classify_after_ms"] = JsonNode.FromLong(0L);
                def["sees_wrecks"] = JsonNode.FromBool(false);
                def["share_range_cells"] = JsonNode.FromLong(0L);
                def["signature"] = JsonNode.NewArray();
                var em = JsonNode.NewObject();
                em["attenuation_recovery"] = JsonNode.FromLong(25L);
                em["signature_recovery_permille"] = JsonNode.FromLong(75L);
                def["emission"] = em;
                def["jamming"] = JsonNode.Null;
            }
            else
            {
                def["label"] = JsonNode.FromString("Mk1 visual sight");
                def["max_range_cells"] = JsonNode.FromLong(60L);
                def["max_attenuation"] = JsonNode.FromLong(40L);
                def["classify_after_ms"] = JsonNode.FromLong(3000L);
                def["sees_wrecks"] = JsonNode.FromBool(false);
                def["share_range_cells"] = JsonNode.FromLong(30L);
                def["signature"] = BuildSigArray(VisualSigRows);
                def["emission"] = JsonNode.Null;
                def["jamming"] = JsonNode.Null;
            }

            if (!string.IsNullOrEmpty(note)) def["note"] = JsonNode.FromString(note);
            next["entries"][entryId]["def"] = def;
            return next;
        }

        public static StudioSensorEnvelopeReport SimulateDetectionEnvelope(
            JsonNode def,
            int jamPodCount = 1,
            bool hasFilter = false)
        {
            var rep = new StudioSensorEnvelopeReport
            {
                JamPodCount = Math.Max(0, Math.Min(3, jamPodCount)),
                HasFilter = hasFilter,
            };
            bool hasJam = def != null && def.IsObject && def["jamming"].IsObject;
            bool hasEm = def != null && def.IsObject && def["emission"].IsObject;
            rep.Role = hasJam ? "jammer" : hasEm ? "filter" : "sight";

            int maxRangeM = 600;
            int sightAtten = RefSightAttenuation;
            int podAttenCost = RefJamAttenuation;
            int podSigPm = RefJamSigPermille;
            int filterAttenRec = RefFilterAttenuation;
            int filterSigRecPm = RefFilterSigPermille;

            var sigByTerrain = new Dictionary<string, (int mov, int stp)>(StringComparer.Ordinal);
            if (rep.Role == "sight")
            {
                maxRangeM = Math.Max(1, def != null && def.IsObject ? def.Int("max_range_cells", 60) : 60) * 10;
                sightAtten = Math.Max(0, Math.Min(MaxSensorAttenuation, def != null && def.IsObject ? def.Int("max_attenuation", 0) : 0));
                var sigArr = def != null && def.IsObject ? def["signature"].AsArray() : null;
                if (sigArr != null)
                {
                    for (int i = 0; i < sigArr.Count; i++)
                    {
                        if (!sigArr[i].IsObject) continue;
                        string cls = sigArr[i].Str("class", string.Empty);
                        if (string.IsNullOrEmpty(cls)) continue;
                        int mov = Math.Max(0, Math.Min(MaxSensorSignaturePermille, sigArr[i].Int("moving_permille", 1000)));
                        int stp = Math.Max(0, Math.Min(MaxSensorSignaturePermille, sigArr[i].Int("stopped_permille", 1000)));
                        sigByTerrain[cls] = (mov, stp);
                    }
                }
            }
            else
            {
                for (int i = 0; i < VisualSigRows.Length; i++)
                    sigByTerrain[VisualSigRows[i].terrain] = (VisualSigRows[i].mov, VisualSigRows[i].stp);
                if (rep.Role == "jammer")
                {
                    var jam = def["jamming"];
                    podAttenCost = Math.Max(0, Math.Min(MaxSensorAttenuation, jam.Int("attenuation_cost", 25)));
                    podSigPm = Math.Max(0, Math.Min(MaxSensorSignaturePermille, jam.Int("signature_permille", 150)));
                }
                else
                {
                    var em = def["emission"];
                    filterAttenRec = Math.Max(0, Math.Min(MaxSensorAttenuation, em.Int("attenuation_recovery", 0)));
                    filterSigRecPm = Math.Max(0, Math.Min(MaxSensorSignaturePermille, em.Int("signature_recovery_permille", 0)));
                }
            }

            int jamPm = 1000;
            for (int i = 0; i < rep.JamPodCount; i++)
                jamPm = (jamPm * podSigPm) / 1000;
            rep.EffectiveSigPermille = rep.JamPodCount > 0 && hasFilter
                ? Math.Min(1000, jamPm + filterSigRecPm)
                : jamPm;
            rep.AttenuationBudget = JammedAttenuationBudget(
                sightAtten,
                rep.JamPodCount * podAttenCost,
                rep.JamPodCount > 0 && hasFilter ? filterAttenRec : 0);

            for (int i = 0; i < CanonicalTerrainOpacity.Length; i++)
            {
                var t = CanonicalTerrainOpacity[i];
                var sig = sigByTerrain.TryGetValue(t.terrain, out var found) ? found : (1000, 1000);
                int clearMov = (maxRangeM * sig.Item1) / 1000;
                int clearStp = (maxRangeM * sig.Item2) / 1000;
                int movM = (clearMov * rep.EffectiveSigPermille) / 1000;
                int stpM = (clearStp * rep.EffectiveSigPermille) / 1000;
                bool pierces = rep.AttenuationBudget >= t.opacity;
                if (pierces) rep.PiercedCoverCount++;
                rep.Rows.Add(new StudioSensorTerrainEnvelopeRow
                {
                    Terrain = t.terrain,
                    MovingRangeM = movM,
                    StoppedRangeM = stpM,
                    TerrainOpacity = t.opacity,
                    PiercesCover = pierces,
                });
            }

            return rep;
        }

        // =========================================================================
        // Sensor & EW Pack Readiness Scorecard & Pack Healer (PR 203)
        // =========================================================================

        public sealed class StudioSensorEwPackReadinessReport
        {
            public bool IsSensorPack;
            public int SensorCount;
            public int SightCount;
            public int JammerCount;
            public int FilterCount;
            public bool HasFullEwTriad;
            public readonly List<string> DualRoleConflictIds = new List<string>();
            public readonly List<string> EwFloorDriftIds = new List<string>();
            public readonly List<string> OverCancellingFilterIds = new List<string>();
            public int TriadClearRangeM;
            public int TriadJammedRangeM;
            public int TriadBurnThroughRangeM;
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public string NextPriorityAction = string.Empty;
        }

        public sealed class StudioSensorEwPackHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int TotalActions;
            public int ScoreBefore;
            public int ScoreAfter;
            public string GradeBefore = "F";
            public string GradeAfter = "F";
            public string Summary = string.Empty;
        }

        private static string GradeFromScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        private static bool IsNumericNode(JsonNode node)
        {
            return node != null && (node.Kind == JsonKind.Int || node.Kind == JsonKind.Float);
        }

        private static bool HasEwFloorDrift(JsonNode def)
        {
            if (def == null || !def.IsObject) return false;
            if (def.ContainsKey("max_range_cells") && !def["max_range_cells"].IsNull)
            {
                if (!IsNumericNode(def["max_range_cells"])) return true;
                int r = def.Int("max_range_cells", 0);
                if (r < 1 || r > MaxSensorRangeCells) return true;
            }
            if (def.ContainsKey("max_attenuation") && !def["max_attenuation"].IsNull)
            {
                if (!IsNumericNode(def["max_attenuation"])) return true;
                int a = def.Int("max_attenuation", -1);
                if (a < 0 || a > MaxSensorAttenuation) return true;
            }
            if (def.ContainsKey("classify_after_ms") && !def["classify_after_ms"].IsNull)
            {
                if (!IsNumericNode(def["classify_after_ms"])) return true;
                int c = def.Int("classify_after_ms", -1);
                if (c < 0 || c > MaxSensorClassifyMs) return true;
            }
            if (def.ContainsKey("share_range_cells") && !def["share_range_cells"].IsNull)
            {
                if (!IsNumericNode(def["share_range_cells"])) return true;
                int s = def.Int("share_range_cells", -1);
                if (s < 0 || s > MaxSensorShareCells) return true;
            }
            return false;
        }

        public static StudioSensorEwPackReadinessReport AnalyzePackReadiness(JsonNode doc)
        {
            var rep = new StudioSensorEwPackReadinessReport();
            string manifestId = doc != null && doc.IsObject && doc["manifest"].IsObject
                ? doc["manifest"].Str("id", string.Empty).ToLowerInvariant()
                : string.Empty;

            var sensorIds = new List<string>();
            var entriesObj = doc != null && doc.IsObject && doc["entries"].IsObject ? doc["entries"].AsObject() : null;
            if (entriesObj != null)
            {
                foreach (var kv in entriesObj)
                {
                    if (kv.Value != null && kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "sensor")
                        sensorIds.Add(kv.Key);
                }
            }
            sensorIds.Sort(StringComparer.Ordinal);

            var filterSigByEntry = new List<(string id, int sigRec)>();
            int maxSightClearRangeM = 0;
            int minJamSigPm = MaxSensorSignaturePermille;
            int maxJamSigPm = 0;
            int maxFilterSigRecPm = 0;

            for (int i = 0; i < sensorIds.Count; i++)
            {
                string id = sensorIds[i];
                var def = entriesObj[id]["def"];
                bool hasJam = def != null && def.IsObject && def["jamming"].IsObject;
                bool hasEm = def != null && def.IsObject && def["emission"].IsObject;
                var sRep = Analyze(def);

                rep.TotalErrors += sRep.ErrorCount;
                rep.TotalWarnings += sRep.WarningCount;

                if (hasJam && hasEm)
                {
                    rep.DualRoleConflictIds.Add(id);
                    rep.TotalErrors++;
                }

                if (sRep.Role == "jammer")
                {
                    rep.JammerCount++;
                    if (HasEwFloorDrift(def))
                    {
                        rep.EwFloorDriftIds.Add(id);
                        rep.TotalErrors++;
                    }
                    int sig = Math.Max(0, Math.Min(MaxSensorSignaturePermille, def["jamming"].Int("signature_permille", RefJamSigPermille)));
                    if (sig < minJamSigPm) minJamSigPm = sig;
                    if (sig > maxJamSigPm) maxJamSigPm = sig;
                }
                else if (sRep.Role == "filter")
                {
                    rep.FilterCount++;
                    if (HasEwFloorDrift(def))
                    {
                        rep.EwFloorDriftIds.Add(id);
                        rep.TotalErrors++;
                    }
                    int sigRec = Math.Max(0, Math.Min(MaxSensorSignaturePermille, def["emission"].Int("signature_recovery_permille", 0)));
                    filterSigByEntry.Add((id, sigRec));
                    if (sigRec > maxFilterSigRecPm) maxFilterSigRecPm = sigRec;
                }
                else
                {
                    rep.SightCount++;
                    if (sRep.ClearRangeM > maxSightClearRangeM) maxSightClearRangeM = sRep.ClearRangeM;
                }
            }

            if (rep.JammerCount > 0 && rep.FilterCount > 0)
            {
                for (int i = 0; i < filterSigByEntry.Count; i++)
                {
                    if (maxJamSigPm + filterSigByEntry[i].sigRec >= MaxSensorSignaturePermille)
                    {
                        rep.OverCancellingFilterIds.Add(filterSigByEntry[i].id);
                        rep.TotalWarnings++;
                    }
                }
            }

            rep.TriadClearRangeM = rep.SightCount > 0 ? maxSightClearRangeM : RefSightClearGroundM;
            int activeJamSigPm = rep.JammerCount > 0 ? minJamSigPm : RefJamSigPermille;
            int activeFilterSigRecPm = rep.FilterCount > 0 ? maxFilterSigRecPm : RefFilterSigPermille;
            rep.TriadJammedRangeM = (rep.TriadClearRangeM * activeJamSigPm) / 1000;
            rep.TriadBurnThroughRangeM = (rep.TriadClearRangeM * Math.Min(1000, activeJamSigPm + activeFilterSigRecPm)) / 1000;

            rep.SensorCount = sensorIds.Count;
            rep.IsSensorPack = rep.SensorCount > 0 ||
                manifestId.IndexOf("sensor", StringComparison.Ordinal) >= 0 ||
                manifestId.IndexOf("visual", StringComparison.Ordinal) >= 0 ||
                manifestId.IndexOf("thermal", StringComparison.Ordinal) >= 0 ||
                manifestId.IndexOf("ecm", StringComparison.Ordinal) >= 0 ||
                manifestId.IndexOf("eccm", StringComparison.Ordinal) >= 0;
            rep.HasFullEwTriad = rep.SightCount > 0 && rep.JammerCount > 0 && rep.FilterCount > 0;
            rep.ReadinessScore = rep.SensorCount == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - rep.TotalErrors * 15 - rep.TotalWarnings * 6));
            rep.Grade = GradeFromScore(rep.ReadinessScore);
            rep.ReadyForRelease = rep.SensorCount > 0 && rep.TotalErrors == 0 && rep.TotalWarnings == 0 && rep.ReadinessScore >= 90;
            MendPack(doc, out rep.AutoFixableCount);

            if (rep.SensorCount == 0)
                rep.NextPriorityAction = "Add a sensor sight, jamming pod, or counter-filter entry.";
            else if (rep.DualRoleConflictIds.Count > 0)
                rep.NextPriorityAction = $"Resolve {rep.DualRoleConflictIds.Count} dual-role sensor(s) declaring both jamming and emission blocks.";
            else if (rep.EwFloorDriftIds.Count > 0)
                rep.NextPriorityAction = $"Restore Doc 16 schema floor bounds on {rep.EwFloorDriftIds.Count} jammer/filter entry(s).";
            else if (rep.TotalErrors > 0)
                rep.NextPriorityAction = $"Fix {rep.TotalErrors} Doc 16 sensor/EW loader-bound error(s).";
            else if (rep.OverCancellingFilterIds.Count > 0)
                rep.NextPriorityAction = $"Cap {rep.OverCancellingFilterIds.Count} counter-filter(s) that completely cancel pack jamming (partial burn-through required).";
            else if (rep.TotalWarnings > 0)
                rep.NextPriorityAction = $"Resolve {rep.TotalWarnings} sensor/EW balance warning(s) (signature order, share radius, or attenuation).";
            else
                rep.NextPriorityAction = $"All {rep.SensorCount} sensor/EW entry(s) pass Doc 16 attenuation, signature, and counter-detection checks.";

            return rep;
        }

        private static JsonNode MendPack(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            var entries = doc != null && doc.IsObject ? doc["entries"].AsObject() : null;
            if (entries == null) return doc;
            var mended = doc;
            foreach (string id in new List<string>(entries.Keys))
            {
                mended = NormalizeBounds(mended, id, out int count);
                fixedCount += count;
            }
            return mended;
        }

        /// <summary>NormalizeBounds on every sensor of a pack. A pack that the server takes comes back as it is.</summary>
        public static StudioSensorEwPackHealResult HealPack(JsonNode doc)
        {
            var before = AnalyzePackReadiness(doc);
            var healed = MendPack(doc, out int fixedCount);
            var after = fixedCount > 0 ? AnalyzePackReadiness(healed) : before;
            return new StudioSensorEwPackHealResult
            {
                Doc = healed,
                Changed = fixedCount > 0,
                TotalActions = fixedCount,
                ScoreBefore = before.ReadinessScore,
                ScoreAfter = after.ReadinessScore,
                GradeBefore = before.Grade,
                GradeAfter = after.Grade,
                Summary = fixedCount > 0
                    ? $"Mended {fixedCount} sensor figure(s) that the server refuses (advice score {before.ReadinessScore}% -> {after.ReadinessScore}%)."
                    : "No sensor figure here needs mending.",
            };
        }

        // =========================================================================
        // Multi-Pack Sensor & Electronic Warfare Suite Coverage & Countermeasure
        // Parity Matrix (PR 268 / Milestone Engine #150)
        // =========================================================================

        public sealed class StudioSensorEwCatalogPackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
        }

        public sealed class StudioSensorEwSuiteFinding
        {
            public string Severity = "error";
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioSensorEwCatalogRow
        {
            public string PackId = string.Empty;
            public string EntryId = string.Empty;
            public string Label = string.Empty;
            public string Role = "sight";
            public int ClearRangeM;
            public int JammedOnePodRangeM;
            public int BurnThroughOnePodRangeM;
            public int AttenuationMetric;
            public int SignaturePermille;
            public int ErrorCount;
            public int WarnCount;
            public int PackReadinessScore;
            public bool PackReady;
        }

        public sealed class StudioCatalogSensorEwSuiteReport
        {
            public int TotalPacks;
            public int ReadyPackCount;
            public int BlockedPackCount;
            public int TotalEntries;
            public int SightCount;
            public int JammerCount;
            public int FilterCount;
            public readonly List<string> CoveredRoles = new List<string>();
            public readonly List<string> MissingRoles = new List<string>();
            public bool HasFullEwTriad;
            public string LeadSightId = string.Empty;
            public string LeadJammerId = string.Empty;
            public string LeadFilterId = string.Empty;
            public int TriadClearRangeM;
            public int TriadJammedOnePodRangeM;
            public int TriadBurnThroughOnePodRangeM;
            public int TriadBurnThroughTwoPodsRangeM;
            public bool TriadRestoresLightWoods;
            public int FilterNetRecoveryPct;
            public bool CountermeasureBalanced;
            public int ErrorCount;
            public int WarningCount;
            public int SuiteScore;
            public string Grade = "F";
            public readonly List<StudioSensorEwCatalogRow> Entries = new List<StudioSensorEwCatalogRow>();
            public readonly List<StudioSensorEwSuiteFinding> Findings = new List<StudioSensorEwSuiteFinding>();
            public string Summary = string.Empty;
            public string MarkdownReport = string.Empty;
        }

        private static readonly string[] AllEwRoles = { "sight", "jammer", "filter" };

        private static int RoundIntAwaySensor(double v)
        {
            return v >= 0.0 ? (int)Math.Floor(v + 0.5) : -(int)Math.Floor(-v + 0.5);
        }

        private static string ComputeSensorSuiteGrade(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        public static bool IsSensorEwPackDoc(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var entries = doc["entries"];
            if (entries == null || !entries.IsObject) return false;
            foreach (var kv in entries.AsObject())
            {
                if (kv.Value != null && kv.Value.IsObject &&
                    kv.Value.Str("kind", string.Empty) == "sensor" &&
                    kv.Value["def"].IsObject)
                    return true;
            }
            return false;
        }

        private sealed class SensorPackMeta
        {
            public string PackId = string.Empty;
            public int ReadinessScore;
            public string Grade = "F";
            public bool Ready;
            public int ErrorCount;
            public int WarningCount;
        }

        public static StudioCatalogSensorEwSuiteReport AuditCatalogSensorEwSuite(
            IReadOnlyList<StudioSensorEwCatalogPackInput> inputs)
        {
            var rep = new StudioCatalogSensorEwSuiteReport();
            var sensorIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var labelOwners = new Dictionary<string, (string display, List<string> ids)>(StringComparer.Ordinal);
            var packMetas = new List<SensorPackMeta>();

            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    var input = inputs[i];
                    if (input == null || !IsSensorEwPackDoc(input.Doc)) continue;

                    var entriesObj = input.Doc["entries"].AsObject();
                    var manifest = input.Doc["manifest"];
                    string manifestId = manifest != null && manifest.IsObject ? manifest.Str("id", string.Empty).Trim() : string.Empty;
                    string trimmedPackId = (input.PackId ?? string.Empty).Trim();
                    string packId = !string.IsNullOrEmpty(trimmedPackId)
                        ? trimmedPackId
                        : (!string.IsNullOrEmpty(manifestId) ? manifestId : $"sensors_{i + 1}");

                    var packReadiness = AnalyzePackReadiness(input.Doc);
                    packMetas.Add(new SensorPackMeta
                    {
                        PackId = packId,
                        ReadinessScore = packReadiness.ReadinessScore,
                        Grade = packReadiness.Grade,
                        Ready = packReadiness.ReadyForRelease,
                        ErrorCount = packReadiness.TotalErrors,
                        WarningCount = packReadiness.TotalWarnings,
                    });

                    var sensorIds = new List<string>();
                    foreach (var kv in entriesObj)
                    {
                        if (kv.Value != null && kv.Value.IsObject &&
                            kv.Value.Str("kind", string.Empty) == "sensor" &&
                            kv.Value["def"].IsObject)
                            sensorIds.Add(kv.Key);
                    }
                    sensorIds.Sort(StringComparer.Ordinal);

                    for (int si = 0; si < sensorIds.Count; si++)
                    {
                        string eid = sensorIds[si];
                        var def = entriesObj[eid]["def"];
                        var ew = Analyze(def);
                        string rawLabel = def.Str("label", string.Empty).Trim();
                        string label = string.IsNullOrEmpty(rawLabel) ? eid : rawLabel;

                        int attenuationMetric;
                        int signaturePermille;
                        if (ew.Role == "jammer")
                        {
                            var jam = def["jamming"];
                            attenuationMetric = Math.Max(0, Math.Min(MaxSensorAttenuation, RoundIntAwaySensor(jam.IsObject ? jam.Double("attenuation_cost", RefJamAttenuation) : RefJamAttenuation)));
                            signaturePermille = Math.Max(0, Math.Min(MaxSensorSignaturePermille, RoundIntAwaySensor(jam.IsObject ? jam.Double("signature_permille", RefJamSigPermille) : RefJamSigPermille)));
                        }
                        else if (ew.Role == "filter")
                        {
                            var em = def["emission"];
                            attenuationMetric = Math.Max(0, Math.Min(MaxSensorAttenuation, RoundIntAwaySensor(em.IsObject ? em.Double("attenuation_recovery", 0) : 0)));
                            signaturePermille = Math.Max(0, Math.Min(MaxSensorSignaturePermille, RoundIntAwaySensor(em.IsObject ? em.Double("signature_recovery_permille", 0) : 0)));
                        }
                        else
                        {
                            attenuationMetric = Math.Max(0, Math.Min(MaxSensorAttenuation, RoundIntAwaySensor(def.Double("max_attenuation", 0))));
                            signaturePermille = 1000;
                        }

                        if (!sensorIdOwners.TryGetValue(eid, out var idBucket))
                        {
                            idBucket = new List<string>();
                            sensorIdOwners[eid] = idBucket;
                        }
                        idBucket.Add(packId);

                        string lowerLabel = label.ToLowerInvariant();
                        if (!labelOwners.TryGetValue(lowerLabel, out var lblBucket))
                        {
                            lblBucket = (label, new List<string>());
                            labelOwners[lowerLabel] = lblBucket;
                        }
                        lblBucket.ids.Add(eid);

                        rep.Entries.Add(new StudioSensorEwCatalogRow
                        {
                            PackId = packId,
                            EntryId = eid,
                            Label = label,
                            Role = ew.Role,
                            ClearRangeM = ew.ClearRangeM,
                            JammedOnePodRangeM = ew.JammedOnePodRangeM,
                            BurnThroughOnePodRangeM = ew.BurnThroughOnePodRangeM,
                            AttenuationMetric = attenuationMetric,
                            SignaturePermille = signaturePermille,
                            ErrorCount = ew.ErrorCount,
                            WarnCount = ew.WarningCount,
                            PackReadinessScore = packReadiness.ReadinessScore,
                            PackReady = packReadiness.ReadyForRelease,
                        });
                    }
                }
            }

            // Sort weakest-first deterministically
            rep.Entries.Sort((a, b) =>
            {
                int c = b.ErrorCount.CompareTo(a.ErrorCount);
                if (c != 0) return c;
                c = b.WarnCount.CompareTo(a.WarnCount);
                if (c != 0) return c;
                c = a.PackReadinessScore.CompareTo(b.PackReadinessScore);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.EntryId, b.EntryId);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            packMetas.Sort((a, b) =>
            {
                int c = a.ReadinessScore.CompareTo(b.ReadinessScore);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            StudioSensorEwCatalogRow leadSight = null;
            StudioSensorEwCatalogRow leadJammer = null;
            StudioSensorEwCatalogRow leadFilter = null;

            for (int i = 0; i < rep.Entries.Count; i++)
            {
                var r = rep.Entries[i];
                if (r.Role == "sight")
                {
                    rep.SightCount++;
                    if (leadSight == null ||
                        r.ClearRangeM > leadSight.ClearRangeM ||
                        (r.ClearRangeM == leadSight.ClearRangeM && string.CompareOrdinal(r.EntryId, leadSight.EntryId) < 0))
                        leadSight = r;
                }
                else if (r.Role == "jammer")
                {
                    rep.JammerCount++;
                    if (leadJammer == null ||
                        r.SignaturePermille < leadJammer.SignaturePermille ||
                        (r.SignaturePermille == leadJammer.SignaturePermille && r.AttenuationMetric > leadJammer.AttenuationMetric) ||
                        (r.SignaturePermille == leadJammer.SignaturePermille && r.AttenuationMetric == leadJammer.AttenuationMetric && string.CompareOrdinal(r.EntryId, leadJammer.EntryId) < 0))
                        leadJammer = r;
                }
                else
                {
                    rep.FilterCount++;
                    if (leadFilter == null ||
                        r.SignaturePermille > leadFilter.SignaturePermille ||
                        (r.SignaturePermille == leadFilter.SignaturePermille && r.AttenuationMetric > leadFilter.AttenuationMetric) ||
                        (r.SignaturePermille == leadFilter.SignaturePermille && r.AttenuationMetric == leadFilter.AttenuationMetric && string.CompareOrdinal(r.EntryId, leadFilter.EntryId) < 0))
                        leadFilter = r;
                }
            }

            rep.TotalPacks = packMetas.Count;
            for (int i = 0; i < packMetas.Count; i++)
                if (packMetas[i].Ready) rep.ReadyPackCount++;
            rep.BlockedPackCount = rep.TotalPacks - rep.ReadyPackCount;
            rep.TotalEntries = rep.Entries.Count;

            int RoleCount(string role) => role == "sight" ? rep.SightCount : role == "jammer" ? rep.JammerCount : rep.FilterCount;
            for (int i = 0; i < AllEwRoles.Length; i++)
            {
                string role = AllEwRoles[i];
                if (RoleCount(role) > 0) rep.CoveredRoles.Add(role);
                else rep.MissingRoles.Add(role);
            }

            rep.HasFullEwTriad = rep.SightCount > 0 && rep.JammerCount > 0 && rep.FilterCount > 0;
            rep.LeadSightId = leadSight != null ? leadSight.EntryId : string.Empty;
            rep.LeadJammerId = leadJammer != null ? leadJammer.EntryId : string.Empty;
            rep.LeadFilterId = leadFilter != null ? leadFilter.EntryId : string.Empty;

            int sightClearM = rep.TotalEntries == 0 ? 0 : (leadSight != null ? leadSight.ClearRangeM : RefSightClearGroundM);
            int sightAtten = leadSight != null ? leadSight.AttenuationMetric : RefSightAttenuation;
            int jamSigPm = leadJammer != null ? leadJammer.SignaturePermille : RefJamSigPermille;
            int jamAtten = leadJammer != null ? leadJammer.AttenuationMetric : RefJamAttenuation;
            int filterSigRecPm = leadFilter != null ? leadFilter.SignaturePermille : RefFilterSigPermille;
            int filterAtten = leadFilter != null ? leadFilter.AttenuationMetric : RefFilterAttenuation;

            rep.TriadClearRangeM = sightClearM;
            rep.TriadJammedOnePodRangeM = sightClearM > 0 ? (int)Math.Floor((sightClearM * (double)jamSigPm) / 1000.0) : 0;
            int onePodFilteredPm = Math.Min(1000, jamSigPm + filterSigRecPm);
            rep.TriadBurnThroughOnePodRangeM = sightClearM > 0 ? (int)Math.Floor((sightClearM * (double)onePodFilteredPm) / 1000.0) : 0;
            int twoPodJamPm = (int)Math.Floor((jamSigPm * (double)jamSigPm) / 1000.0);
            int twoPodFilteredPm = Math.Min(1000, twoPodJamPm + filterSigRecPm);
            rep.TriadBurnThroughTwoPodsRangeM = sightClearM > 0 ? (int)Math.Floor((sightClearM * (double)twoPodFilteredPm) / 1000.0) : 0;
            rep.TriadRestoresLightWoods = rep.TotalEntries > 0 && JammedAttenuationBudget(sightAtten, jamAtten, filterAtten) >= LightWoodsOpacity;
            rep.FilterNetRecoveryPct = sightClearM > 0
                ? RoundIntAwaySensor(((rep.TriadBurnThroughOnePodRangeM - rep.TriadJammedOnePodRangeM) / (double)sightClearM) * 100.0)
                : 0;
            rep.CountermeasureBalanced =
                rep.HasFullEwTriad &&
                sightClearM > 0 &&
                rep.TriadJammedOnePodRangeM <= (int)Math.Floor(sightClearM * 0.7) &&
                rep.TriadBurnThroughOnePodRangeM > rep.TriadJammedOnePodRangeM &&
                rep.TriadBurnThroughOnePodRangeM < sightClearM;

            if (rep.TotalEntries == 0)
            {
                rep.Findings.Add(new StudioSensorEwSuiteFinding
                {
                    Severity = "error",
                    Code = "EMPTY_SENSOR_EW_SUITE",
                    TargetId = "suite",
                    Message = "No valid sensor or electronic-warfare packs were supplied to audit.",
                });
            }
            else
            {
                for (int i = 0; i < packMetas.Count; i++)
                {
                    var pm = packMetas[i];
                    if (!pm.Ready)
                    {
                        rep.Findings.Add(new StudioSensorEwSuiteFinding
                        {
                            Severity = "error",
                            Code = "SENSOR_PACK_NOT_READY",
                            TargetId = pm.PackId,
                            Message = $"Sensor pack '{pm.PackId}' is not release-ready (Grade {pm.Grade} {pm.ReadinessScore}%, {pm.ErrorCount}e/{pm.WarningCount}w).",
                        });
                    }
                }

                var sortedIds = new List<string>(sensorIdOwners.Keys);
                sortedIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedIds.Count; i++)
                {
                    string sid = sortedIds[i];
                    var owners = sensorIdOwners[sid];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioSensorEwSuiteFinding
                        {
                            Severity = "error",
                            Code = "DUPLICATE_SENSOR_ID",
                            TargetId = sid,
                            Message = $"Duplicate sensor entry '{sid}' declared across packs: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                var sortedLbls = new List<string>(labelOwners.Keys);
                sortedLbls.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedLbls.Count; i++)
                {
                    string lk = sortedLbls[i];
                    var bucket = labelOwners[lk];
                    if (bucket.ids.Count > 1)
                    {
                        var sortedIdsForLbl = new List<string>(bucket.ids);
                        sortedIdsForLbl.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioSensorEwSuiteFinding
                        {
                            Severity = "warning",
                            Code = "DUPLICATE_SENSOR_LABEL",
                            TargetId = sortedIdsForLbl.Count > 0 ? sortedIdsForLbl[0] : lk,
                            Message = $"Duplicate sensor label '{bucket.display}' shared by: {string.Join(", ", sortedIdsForLbl)}.",
                        });
                    }
                }

                for (int i = 0; i < rep.MissingRoles.Count; i++)
                {
                    string mr = rep.MissingRoles[i];
                    rep.Findings.Add(new StudioSensorEwSuiteFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_EW_ROLE",
                        TargetId = mr,
                        Message = $"Sensor suite has zero '{mr}' entries; author sight, jammer, and burn-through filter packs for full Doc 16 coverage.",
                    });
                }

                if (rep.HasFullEwTriad && sightClearM > 0 && rep.TriadBurnThroughOnePodRangeM >= sightClearM)
                {
                    string fId = !string.IsNullOrEmpty(rep.LeadFilterId) ? rep.LeadFilterId : "filter";
                    rep.Findings.Add(new StudioSensorEwSuiteFinding
                    {
                        Severity = "warning",
                        Code = "FULL_CANCEL_FILTER_SUITE",
                        TargetId = fId,
                        Message = $"Lead filter '{fId}' fully cancels jamming ({rep.TriadBurnThroughOnePodRangeM}m >= {sightClearM}m clear); Doc 16 requires partial recovery only.",
                    });
                }

                if (rep.HasFullEwTriad && sightClearM > 0 && rep.TriadJammedOnePodRangeM > (int)Math.Floor(sightClearM * 0.7))
                {
                    string jId = !string.IsNullOrEmpty(rep.LeadJammerId) ? rep.LeadJammerId : "jammer";
                    rep.Findings.Add(new StudioSensorEwSuiteFinding
                    {
                        Severity = "warning",
                        Code = "WEAK_JAMMER_SUPPRESSION_SUITE",
                        TargetId = jId,
                        Message = $"Lead jammer '{jId}' leaves {rep.TriadJammedOnePodRangeM}m of {sightClearM}m clear detection (< 30% suppression).",
                    });
                }
            }

            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") rep.ErrorCount++;
                else rep.WarningCount++;
            }

            rep.SuiteScore = rep.TotalEntries == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - rep.ErrorCount * 18 - rep.WarningCount * 6));
            rep.Grade = ComputeSensorSuiteGrade(rep.SuiteScore);

            rep.Summary = $"Sensor EW Suite Grade {rep.Grade} ({rep.SuiteScore}%) · {rep.TotalEntries} entry(s) in {rep.TotalPacks} pack(s) · {rep.SightCount} sight / {rep.JammerCount} jammer / {rep.FilterCount} filter · Triad {rep.TriadClearRangeM}m -> {rep.TriadJammedOnePodRangeM}m -> {rep.TriadBurnThroughOnePodRangeM}m (+{rep.FilterNetRecoveryPct}%) · {rep.ErrorCount}e/{rep.WarningCount}w";

            var sb = new StringBuilder();
            sb.Append("## Sensor & Electronic Warfare Suite Coverage & Countermeasure Matrix\n\n");
            sb.Append($"- **Score:** Grade {rep.Grade} ({rep.SuiteScore}%) — {rep.ErrorCount} error(s), {rep.WarningCount} warning(s)\n");
            sb.Append($"- **Suite:** {rep.TotalEntries} entry(s) across {rep.TotalPacks} pack(s) ({rep.ReadyPackCount}/{rep.TotalPacks} release-ready) · {rep.SightCount} sight / {rep.JammerCount} jammer / {rep.FilterCount} filter\n");
            sb.Append($"- **Role Coverage:** {rep.CoveredRoles.Count}/3 ({(rep.CoveredRoles.Count > 0 ? string.Join(", ", rep.CoveredRoles) : "none")}) · full triad: {(rep.HasFullEwTriad ? "yes" : "no")}\n");
            sb.Append($"- **Cross-Pack Triad Duel:** {rep.TriadClearRangeM} m clear -> {rep.TriadJammedOnePodRangeM} m (1 pod) -> {rep.TriadBurnThroughOnePodRangeM} m (1 pod + filter, +{rep.FilterNetRecoveryPct}%) · 2 pods + filter: {rep.TriadBurnThroughTwoPodsRangeM} m · light woods restored: {(rep.TriadRestoresLightWoods ? "yes" : "no")} · balanced: {(rep.CountermeasureBalanced ? "yes" : "no")}");

            if (rep.Entries.Count > 0)
            {
                sb.Append("\n\n### Sensor & Countermeasure Roster (Weakest First)\n\n");
                sb.Append("| Entry | Role | Clear | 1-Pod Jammed | 1-Pod Filtered | Atten | Sig (pm) | Pack Score |\n");
                sb.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rep.Entries.Count; i++)
                {
                    var r = rep.Entries[i];
                    sb.Append($"\n| `{r.EntryId}` ({r.Label}) | {r.Role} | {r.ClearRangeM} m | {r.JammedOnePodRangeM} m | {r.BurnThroughOnePodRangeM} m | {r.AttenuationMetric} | {r.SignaturePermille} | {r.PackReadinessScore}% |");
                }
            }

            if (rep.Findings.Count > 0)
            {
                sb.Append("\n\n### Findings\n");
                for (int i = 0; i < rep.Findings.Count; i++)
                {
                    var f = rep.Findings[i];
                    sb.Append($"\n- **[{f.Severity.ToUpperInvariant()} / {f.Code}]** {f.Message}");
                }
            }

            rep.MarkdownReport = sb.ToString();
            return rep;
        }
    }
}
