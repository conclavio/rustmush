// Unity Content Studio Doc 16 §9 Sensor Sight, Jamming Pod & Counter-Filter
// Matrix Analyzer — parity with web/src/lib/content/sensor-ew-matrix.ts (PR 53).
using System;
using System.Collections.Generic;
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
            if (def == null || !def.IsObject) return rep;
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

        public static JsonNode NormalizeBounds(JsonNode doc, string entryId, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var next = doc.Clone();
            var entry = next["entries"][entryId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "sensor" || !entry["def"].IsObject) return doc;
            var def = entry["def"];

            if (def["jamming"].IsObject)
            {
                var jam = def["jamming"];
                int rad = jam.Int("radius_cells", 0);
                if (rad <= 0) { jam["radius_cells"] = JsonNode.FromLong(6L); fixedCount++; }
                else if (rad > MaxJamRadiusCells) { jam["radius_cells"] = JsonNode.FromLong(MaxJamRadiusCells); fixedCount++; }
                int att = jam.Int("attenuation_cost", 25);
                if (att < 0 || att > MaxSensorAttenuation) { jam["attenuation_cost"] = JsonNode.FromLong(Math.Max(0, Math.Min(MaxSensorAttenuation, att))); fixedCount++; }
                int sig = jam.Int("signature_permille", 150);
                if (sig < 0 || sig > 750) { jam["signature_permille"] = JsonNode.FromLong(Math.Max(0, Math.Min(750, sig))); fixedCount++; }
            }
            else if (def["emission"].IsObject)
            {
                var em = def["emission"];
                int attRec = em.Int("attenuation_recovery", 0);
                int rec = em.Int("signature_recovery_permille", 0);
                if (attRec < 0 || attRec > MaxSensorAttenuation)
                {
                    attRec = Math.Max(0, Math.Min(MaxSensorAttenuation, attRec));
                    em["attenuation_recovery"] = JsonNode.FromLong(attRec);
                    fixedCount++;
                }
                if (rec < 0 || rec >= 850)
                {
                    rec = rec < 0 ? 0 : 500;
                    em["signature_recovery_permille"] = JsonNode.FromLong(rec);
                    fixedCount++;
                }
                if (attRec <= 0 && rec <= 0)
                {
                    em["attenuation_recovery"] = JsonNode.FromLong(25L);
                    em["signature_recovery_permille"] = JsonNode.FromLong(75L);
                    fixedCount++;
                }
            }
            else
            {
                int rawMaxCells = def.Int("max_range_cells", 60);
                if (rawMaxCells < 1 || rawMaxCells > MaxSensorRangeCells)
                {
                    int clampedMax = Math.Max(1, Math.Min(MaxSensorRangeCells, rawMaxCells <= 0 ? 60 : rawMaxCells));
                    def["max_range_cells"] = JsonNode.FromLong(clampedMax);
                    fixedCount++;
                }
                int maxCells = def.Int("max_range_cells", 60);
                int shareLimit = Math.Min(MaxSensorShareCells, maxCells);
                int rawShare = def.Int("share_range_cells", 0);
                if (rawShare < 0 || rawShare > shareLimit)
                {
                    def["share_range_cells"] = JsonNode.FromLong(Math.Max(0, Math.Min(shareLimit, rawShare)));
                    fixedCount++;
                }
                int rawAtten = def.Int("max_attenuation", 0);
                if (rawAtten <= 0) { def["max_attenuation"] = JsonNode.FromLong(25L); fixedCount++; }
                else if (rawAtten > MaxSensorAttenuation) { def["max_attenuation"] = JsonNode.FromLong(MaxSensorAttenuation); fixedCount++; }
                if (def.ContainsKey("classify_after_ms"))
                {
                    int clsMs = def.Int("classify_after_ms", 0);
                    if (clsMs < 0 || clsMs > MaxSensorClassifyMs) { def["classify_after_ms"] = JsonNode.FromLong(Math.Max(0, Math.Min(MaxSensorClassifyMs, clsMs))); fixedCount++; }
                }
                var sig = def["signature"].AsArray();
                if (sig != null)
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    var rebuilt = JsonNode.NewArray();
                    for (int i = 0; i < sig.Count; i++)
                    {
                        if (!sig[i].IsObject) continue;
                        string cls = sig[i].Str("class", string.Empty);
                        if (!string.IsNullOrEmpty(cls) && !seen.Add(cls)) { fixedCount++; continue; }
                        int mov = sig[i].Int("moving_permille", 1000);
                        int stp = sig[i].Int("stopped_permille", 1000);
                        if (mov < 0 || mov > MaxSensorSignaturePermille) { mov = Math.Max(0, Math.Min(MaxSensorSignaturePermille, mov)); sig[i]["moving_permille"] = JsonNode.FromLong(mov); fixedCount++; }
                        if (stp < 0 || stp > MaxSensorSignaturePermille) { stp = Math.Max(0, Math.Min(MaxSensorSignaturePermille, stp)); sig[i]["stopped_permille"] = JsonNode.FromLong(stp); fixedCount++; }
                        if (stp > mov) { sig[i]["stopped_permille"] = JsonNode.FromLong(mov); fixedCount++; }
                        rebuilt.Add(sig[i].Clone());
                    }
                    def["signature"] = rebuilt;
                }
            }
            return next;
        }

        private static void AddFinding(StudioSensorEwReport rep, string sev, string code, string msg)
        {
            rep.Findings.Add(new StudioSensorEwFinding { Severity = sev, Code = code, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }
    }
}
