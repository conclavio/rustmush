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
        public readonly List<StudioSensorEwFinding> Findings = new List<StudioSensorEwFinding>();
        public int ErrorCount;
        public int WarningCount;
    }

    public static class TacSimSensorEwMatrixModel
    {
        private const int RefSightClearGroundM = 540;
        private const int RefSightAttenuation = 40;
        private const int RefJamAttenuation = 25;
        private const int RefJamSigPermille = 150;
        private const int RefFilterAttenuation = 25;
        private const int RefFilterSigPermille = 75;
        private const int LightWoodsOpacity = 25;
        private const int HeavyWoodsOpacity = 60;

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
                int attenCost = Math.Max(0, jam.Int("attenuation_cost", 25));
                int sigPm = Math.Max(0, jam.Int("signature_permille", 150));

                if (radiusCells <= 0)
                    AddFinding(rep, "error", "JAMMER_RADIUS_ZERO", "Jamming bubble radius_cells must be positive.");
                if (sigPm > 750)
                    AddFinding(rep, "warn", "JAMMER_SIG_TOO_WEAK", $"Jamming signature factor ({sigPm} permille) barely hides targets.");

                rep.ClearRangeM = RefSightClearGroundM;
                rep.JammedOnePodRangeM = (rep.ClearRangeM * sigPm) / 1000;
                rep.BurnThroughOnePodRangeM = (rep.ClearRangeM * Math.Min(1000, sigPm + RefFilterSigPermille)) / 1000;
                int twoPm = (int)Math.Round(sigPm * sigPm / 1000.0);
                rep.BurnThroughTwoPodsRangeM = (rep.ClearRangeM * Math.Min(1000, twoPm + RefFilterSigPermille)) / 1000;
                rep.PiercesLightWoodsClear = true;
                rep.RestoresLightWoodsUnderJamming = Math.Max(0, RefSightAttenuation - attenCost) + RefFilterAttenuation >= LightWoodsOpacity;
            }
            else if (rep.Role == "filter")
            {
                var em = def["emission"];
                int attenRec = em.Int("attenuation_recovery", 0);
                int sigRec = em.Int("signature_recovery_permille", 0);

                if (attenRec <= 0 && sigRec <= 0)
                    AddFinding(rep, "error", "NON_POSITIVE_RECOVERY", "Counter-filter must recover positive attenuation or signature permille.");
                if (sigRec >= 850)
                    AddFinding(rep, "warn", "OVER_RECOVERY_FILTER", $"Signature recovery ({sigRec} permille) completely negates a jamming pod.");

                rep.ClearRangeM = RefSightClearGroundM;
                rep.JammedOnePodRangeM = (rep.ClearRangeM * RefJamSigPermille) / 1000;
                rep.BurnThroughOnePodRangeM = (rep.ClearRangeM * Math.Min(1000, RefJamSigPermille + Math.Max(0, sigRec))) / 1000;
                int twoPm = (int)Math.Round(RefJamSigPermille * RefJamSigPermille / 1000.0);
                rep.BurnThroughTwoPodsRangeM = (rep.ClearRangeM * Math.Min(1000, twoPm + Math.Max(0, sigRec))) / 1000;
                rep.PiercesLightWoodsClear = true;
                rep.RestoresLightWoodsUnderJamming = RefSightAttenuation - RefJamAttenuation + Math.Max(0, attenRec) >= LightWoodsOpacity;
            }
            else
            {
                int maxCells = Math.Max(1, def.Int("max_range_cells", 60));
                int maxAtten = def.Int("max_attenuation", 0);
                int shareCells = def.Int("share_range_cells", 0);

                if (shareCells > maxCells)
                    AddFinding(rep, "warn", "SHARE_EXCEEDS_RANGE", $"Share range ({shareCells} cells) exceeds max range ({maxCells} cells).");
                if (maxAtten <= 0)
                    AddFinding(rep, "warn", "ZERO_ATTENUATION_SIGHT", "Sight max_attenuation is 0.");

                int groundStoppedPm = 900;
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
                        if (cls == "ground") groundStoppedPm = stp;
                        if (stp > mov)
                            AddFinding(rep, "warn", "STOPPED_EXCEEDS_MOVING", $"Terrain '{cls}' stopped signature ({stp}) exceeds moving ({mov}).");
                    }
                }

                int maxRangeM = maxCells * 10;
                rep.ClearRangeM = (maxRangeM * groundStoppedPm) / 1000;
                rep.JammedOnePodRangeM = (rep.ClearRangeM * RefJamSigPermille) / 1000;
                rep.BurnThroughOnePodRangeM = (rep.ClearRangeM * Math.Min(1000, RefJamSigPermille + RefFilterSigPermille)) / 1000;
                int twoPm = (int)Math.Round(RefJamSigPermille * RefJamSigPermille / 1000.0);
                rep.BurnThroughTwoPodsRangeM = (rep.ClearRangeM * Math.Min(1000, twoPm + RefFilterSigPermille)) / 1000;
                rep.PiercesLightWoodsClear = maxAtten >= LightWoodsOpacity;
                rep.PiercesHeavyWoodsClear = maxAtten >= HeavyWoodsOpacity;
                rep.RestoresLightWoodsUnderJamming = maxAtten - RefJamAttenuation + RefFilterAttenuation >= LightWoodsOpacity;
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
                if (jam.Int("radius_cells", 0) <= 0) { jam["radius_cells"] = JsonNode.FromLong(6L); fixedCount++; }
                if (jam.Int("signature_permille", 150) > 750) { jam["signature_permille"] = JsonNode.FromLong(750L); fixedCount++; }
            }
            else if (def["emission"].IsObject)
            {
                var em = def["emission"];
                if (em.Int("attenuation_recovery", 0) <= 0) { em["attenuation_recovery"] = JsonNode.FromLong(25L); fixedCount++; }
                int rec = em.Int("signature_recovery_permille", 75);
                if (rec <= 0 || rec >= 850) { em["signature_recovery_permille"] = JsonNode.FromLong(Math.Max(25, Math.Min(500, rec == 0 ? 75 : rec))); fixedCount++; }
            }
            else
            {
                int maxCells = Math.Max(1, def.Int("max_range_cells", 60));
                if (def.Int("share_range_cells", 0) > maxCells) { def["share_range_cells"] = JsonNode.FromLong(maxCells); fixedCount++; }
                if (def.Int("max_attenuation", 0) <= 0) { def["max_attenuation"] = JsonNode.FromLong(25L); fixedCount++; }
                var sig = def["signature"].AsArray();
                if (sig != null)
                {
                    for (int i = 0; i < sig.Count; i++)
                    {
                        if (!sig[i].IsObject) continue;
                        int mov = sig[i].Int("moving_permille", 1000);
                        int stp = sig[i].Int("stopped_permille", 1000);
                        if (stp > mov) { sig[i]["stopped_permille"] = JsonNode.FromLong(mov); fixedCount++; }
                    }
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
