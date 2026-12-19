// Unity Content Studio Space Fit Torpedo Salvo Screen & 6-DOF RCS Damping Auditor
// — parity with web/src/lib/content/space-fit-audit.ts (PR 44).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioSpaceFitFinding
    {
        public string Severity = "warning";
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioSpaceFitAuditReport
    {
        public int MountCount;
        public int DefenseLasers;
        public int OffenseLasers;
        public int RotaryPds;
        public int Decoys;
        public double ScreenCapacity;
        public string ScreenRating = "unscreened"; // "warship" | "hauler" | "unscreened"
        public int PdcBurstEnduranceS;
        public int TorpedoSalvos;
        public int SpinalEnduranceS;
        public int TransDampPct;
        public int AttitudeDampPct;
        public int RollDampPct;
        public bool RcsBalanced = true;
        public readonly List<StudioSpaceFitFinding> Findings = new List<StudioSpaceFitFinding>();
        public int ReadinessScore = 100;
    }

    public static class TacSimSpaceFitAuditModel
    {
        private static int RatioPct(double n, double d) => d <= 0.0 ? 0 : (int)Math.Round((n / d) * 100.0);

        public static StudioSpaceFitAuditReport Analyze(JsonNode def)
        {
            var rep = new StudioSpaceFitAuditReport();
            if (def == null || !def.IsObject) return rep;

            rep.Decoys = def.Int("decoys", 0);
            var mounts = def["mounts"].AsArray();
            rep.MountCount = mounts != null ? mounts.Count : 0;

            int totalPdc = 0;
            int totalTorp = 0;
            int totalSpinal = 0;
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            int errors = 0;
            int warnings = 0;

            if (mounts != null)
            {
                for (int i = 0; i < mounts.Count; i++)
                {
                    var m = mounts[i];
                    if (!m.IsObject) continue;
                    string id = m.Str("id", string.Empty);
                    string mRef = m.Str("mount", string.Empty);
                    int mag = m.Int("magazine", 0);
                    string mode = m.Str("mode", "offence");

                    if (!string.IsNullOrEmpty(id) && !seenIds.Add(id))
                    {
                        errors++;
                        rep.Findings.Add(new StudioSpaceFitFinding { Severity = "error", Code = "DUPLICATE_MOUNT_ID", Message = $"Duplicate mount id '{id}'." });
                    }

                    if (mRef.IndexOf("laser", StringComparison.Ordinal) >= 0)
                    {
                        if (mode == "defence") rep.DefenseLasers++;
                        else rep.OffenseLasers++;
                    }
                    else if (mRef.IndexOf("rotary_pd", StringComparison.Ordinal) >= 0)
                    {
                        rep.RotaryPds++;
                        totalPdc += mag;
                        if (mag < 1000)
                        {
                            warnings++;
                            rep.Findings.Add(new StudioSpaceFitFinding { Severity = "warning", Code = "LOW_PDC_MAGAZINE", Message = $"Rotary mount '{id}' carries only {mag} rounds." });
                        }
                    }
                    else if (mRef.IndexOf("tubes", StringComparison.Ordinal) >= 0)
                    {
                        totalTorp += mag;
                    }
                    else if (mRef.IndexOf("spinal", StringComparison.Ordinal) >= 0)
                    {
                        totalSpinal += mag;
                    }
                }
            }

            rep.ScreenCapacity = Math.Round(rep.DefenseLasers * 1.0 + rep.RotaryPds * 0.5, 1);
            rep.ScreenRating = rep.ScreenCapacity >= 2.0 ? "warship" : rep.ScreenCapacity >= 1.0 ? "hauler" : "unscreened";
            if (rep.ScreenRating == "unscreened")
            {
                warnings++;
                rep.Findings.Add(new StudioSpaceFitFinding { Severity = "warning", Code = "UNSCREENED_HULL", Message = "Torpedo screen capacity below hauler minimum." });
            }
            if (rep.Decoys <= 0)
            {
                warnings++;
                rep.Findings.Add(new StudioSpaceFitFinding { Severity = "warning", Code = "NO_DECOYS", Message = "Space fit has zero decoys." });
            }

            var rcs = def["rcs"];
            double tDv = rcs.IsObject ? rcs.Double("trans_dv_mmps_per_frame", 30.0) : 30.0;
            double aRate = rcs.IsObject ? rcs.Double("attitude_rate_mdeg_s_per_frame", 180.0) : 180.0;
            double rRate = rcs.IsObject ? rcs.Double("roll_rate_mdeg_s_per_frame", 240.0) : 240.0;
            double dt = rcs.IsObject ? rcs.Double("damp_trans_mmps_per_frame", 15.0) : 15.0;
            double da = rcs.IsObject ? rcs.Double("damp_attitude_mdeg_s_per_frame", 90.0) : 90.0;
            double dr = rcs.IsObject ? rcs.Double("damp_roll_mdeg_s_per_frame", 120.0) : 120.0;

            rep.TransDampPct = RatioPct(dt, tDv);
            rep.AttitudeDampPct = RatioPct(da, aRate);
            rep.RollDampPct = RatioPct(dr, rRate);
            bool InBand(int p) => p >= 35 && p <= 75;
            rep.RcsBalanced = InBand(rep.TransDampPct) && InBand(rep.AttitudeDampPct) && InBand(rep.RollDampPct);
            if (!rep.RcsBalanced)
            {
                warnings++;
                rep.Findings.Add(new StudioSpaceFitFinding { Severity = "warning", Code = "RCS_DAMPING_UNBALANCED", Message = $"RCS damping ({rep.TransDampPct}%/{rep.AttitudeDampPct}%/{rep.RollDampPct}%) outside 35-75% band." });
            }

            rep.PdcBurstEnduranceS = (int)Math.Round((totalPdc / 50.0) * 0.5);
            rep.TorpedoSalvos = totalTorp / 2;
            rep.SpinalEnduranceS = totalSpinal * 6;
            rep.ReadinessScore = Math.Max(0, 100 - errors * 20 - warnings * 10);
            return rep;
        }

        public static JsonNode BalanceRcsDamping(JsonNode doc, string entryId)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var def = next["entries"].IsObject && next["entries"][entryId].IsObject ? next["entries"][entryId]["def"] : null;
            if (def == null || !def.IsObject) return doc;
            if (!def["rcs"].IsObject) def["rcs"] = JsonNode.NewObject();
            var rcs = def["rcs"];
            double tDv = rcs.Double("trans_dv_mmps_per_frame", 30.0);
            double aRate = rcs.Double("attitude_rate_mdeg_s_per_frame", 180.0);
            double rRate = rcs.Double("roll_rate_mdeg_s_per_frame", 240.0);
            rcs["damp_trans_mmps_per_frame"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(tDv * 0.5)));
            rcs["damp_attitude_mdeg_s_per_frame"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(aRate * 0.5)));
            rcs["damp_roll_mdeg_s_per_frame"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(rRate * 0.5)));
            return next;
        }

        public static JsonNode FlipDualModeLaserPosture(JsonNode doc, string entryId, string targetMode)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var def = next["entries"].IsObject && next["entries"][entryId].IsObject ? next["entries"][entryId]["def"] : null;
            var mounts = def != null && def.IsObject ? def["mounts"].AsArray() : null;
            if (mounts == null) return doc;
            for (int i = 0; i < mounts.Count; i++)
            {
                var m = mounts[i];
                if (!m.IsObject) continue;
                string mRef = m.Str("mount", string.Empty);
                if (mRef.IndexOf("laser", StringComparison.Ordinal) >= 0 && m.Str("mode", "offence") != targetMode)
                {
                    m["mode"] = JsonNode.FromString(targetMode);
                    break;
                }
            }
            return next;
        }
    }
}
