// Unity Content Studio Doc 49 CC.8 Space Mount Ballistics & Engagement Envelope
// Analyzer — parity with web/src/lib/content/space-mount-ballistics.ts (PR 52).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioSpaceMountFinding
    {
        public string Severity = "warn";
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioRangeEnvelopePoint
    {
        public double RangeKm;
        public string Label = string.Empty;
        public string MetricValue = string.Empty;
        public double NumericValue;
    }

    public sealed class StudioSpaceMountBallisticsReport
    {
        public string Label = string.Empty;
        public string FamilyKind = "unknown";
        public int SustainedDpm;
        public int HeatPerMinPermille;
        public double MaxRangeKm;
        public double AccelG;
        public double BurnDurationS;
        public int SalvoDamage;
        public int BurstsToKillTorpedo;
        public double KillTimeS;
        public int MaxInterceptSpeedMps;
        public readonly List<StudioRangeEnvelopePoint> Envelope = new List<StudioRangeEnvelopePoint>();
        public readonly List<StudioSpaceMountFinding> Findings = new List<StudioSpaceMountFinding>();
        public int ErrorCount;
        public int WarningCount;
    }

    public static class TacSimSpaceMountBallisticsModel
    {
        public static StudioSpaceMountBallisticsReport Analyze(JsonNode def)
        {
            var rep = new StudioSpaceMountBallisticsReport();
            if (def == null || !def.IsObject) return rep;
            rep.Label = def.Str("label", "Space mount");
            var family = def["family"];
            if (!family.IsObject) return rep;

            if (family["tubes"].IsObject)
            {
                rep.FamilyKind = "tubes";
                var t = family["tubes"];
                int salvo = Math.Max(1, t.Int("salvo", 2));
                double reloadMs = Math.Max(100.0, t.Double("reload_ms", 8000.0));
                double accel = Math.Max(1.0, t.Double("accel_mps2", 250.0));
                double dv = Math.Max(100.0, t.Double("dv_mps", 12000.0));
                int dmg = Math.Max(0, t.Int("warhead_damage", 180));

                rep.AccelG = Math.Round(accel / 9.81, 1, MidpointRounding.AwayFromZero);
                rep.BurnDurationS = Math.Round(dv / accel, 1, MidpointRounding.AwayFromZero);
                rep.SalvoDamage = salvo * dmg;
                rep.SustainedDpm = (int)Math.Round(rep.SalvoDamage * (60000.0 / reloadMs), MidpointRounding.AwayFromZero);
                rep.MaxRangeKm = 250.0;

                int[] probes = { 50, 100, 200 };
                for (int i = 0; i < probes.Length; i++)
                {
                    double tof = Math.Round(TorpedoTimeS(probes[i] * 1000.0, accel, dv), 1, MidpointRounding.AwayFromZero);
                    rep.Envelope.Add(new StudioRangeEnvelopePoint
                    {
                        RangeKm = probes[i],
                        Label = $"{probes[i]} km",
                        MetricValue = $"{tof:0.#}s flight",
                        NumericValue = tof
                    });
                }
                if (reloadMs < 4000.0)
                    AddFinding(rep, "warn", "FAST_RELOAD_FLOOR", $"Tube reload ({reloadMs:0} ms) below 4,000 ms floor.");
                if (dv < 4000.0)
                    AddFinding(rep, "warn", "LOW_TORPEDO_DV", $"Torpedo delta-v ({dv:0} m/s) below 4,000 m/s threshold.");
            }
            else if (family["laser"].IsObject)
            {
                rep.FamilyKind = "laser";
                var l = family["laser"];
                double baseDmg = Math.Max(0.0, l.Double("base_damage", 30.0));
                double halfM = Math.Max(1000.0, l.Double("falloff_half_m", 25000.0));
                double maxM = Math.Max(1000.0, l.Double("max_range_m", 150000.0));
                double defM = Math.Max(0.0, l.Double("defence_range_m", 45000.0));
                double heat = Math.Max(0.0, l.Double("heat_per_shot_permille", 140.0));
                var modes = l["modes"];
                double offCycle = modes.IsObject && modes["offence"].IsObject ? Math.Max(100.0, modes["offence"].Double("cycle_ms", 5000.0)) : 5000.0;
                double defCycle = modes.IsObject && modes["defence"].IsObject ? Math.Max(100.0, modes["defence"].Double("cycle_ms", 4000.0)) : 4000.0;

                rep.MaxRangeKm = Math.Round(maxM / 1000.0, 1, MidpointRounding.AwayFromZero);
                rep.SustainedDpm = (int)Math.Round(baseDmg * (60000.0 / offCycle), MidpointRounding.AwayFromZero);
                rep.HeatPerMinPermille = (int)Math.Round(heat * (60000.0 / Math.Min(offCycle, defCycle)), MidpointRounding.AwayFromZero);

                int[] probes = { 0, (int)Math.Round(halfM / 1000.0, MidpointRounding.AwayFromZero), (int)Math.Round(defM / 1000.0, MidpointRounding.AwayFromZero), (int)Math.Round(maxM / 1000.0, MidpointRounding.AwayFromZero) };
                Array.Sort(probes);
                int prev = -1;
                for (int i = 0; i < probes.Length; i++)
                {
                    if (probes[i] == prev) continue;
                    prev = probes[i];
                    double atten = Math.Round(baseDmg * Math.Pow(0.5, (probes[i] * 1000.0) / halfM), 1, MidpointRounding.AwayFromZero);
                    rep.Envelope.Add(new StudioRangeEnvelopePoint
                    {
                        RangeKm = probes[i],
                        Label = $"{probes[i]} km",
                        MetricValue = $"{atten:0.#} dmg",
                        NumericValue = atten
                    });
                }

                if (defM > maxM)
                    AddFinding(rep, "error", "DEFENSE_EXCEEDS_MAX_RANGE", $"Defense range ({defM / 1000.0:0} km) exceeds max range ({maxM / 1000.0:0} km).");
                if (offCycle < 5000.0 || defCycle < 1000.0)
                    AddFinding(rep, "error", "LASER_CYCLE_UNDER_FLOOR", $"Laser cycle ({offCycle:0} ms offense / {defCycle:0} ms defense) under Doc 49 floor.");
                if (rep.HeatPerMinPermille > 2400)
                    AddFinding(rep, "warn", "EXTREME_HEAT_RATE", $"Peak laser thermal load ({rep.HeatPerMinPermille} permille/min) saturates radiators.");
            }
            else if (family["spinal"].IsObject)
            {
                rep.FamilyKind = "spinal";
                var s = family["spinal"];
                double muzzle = Math.Max(100.0, s.Double("muzzle_mps", 20000.0));
                double maxM = Math.Max(1000.0, s.Double("max_range_m", 250000.0));
                double dmg = Math.Max(0.0, s.Double("round_damage", 145.0));
                double heat = Math.Max(0.0, s.Double("heat_per_shot_permille", 220.0));
                double cycle = Math.Max(100.0, s.Double("cycle_ms", 6000.0));

                rep.MaxRangeKm = Math.Round(maxM / 1000.0, 1, MidpointRounding.AwayFromZero);
                rep.SustainedDpm = (int)Math.Round(dmg * (60000.0 / cycle), MidpointRounding.AwayFromZero);
                rep.HeatPerMinPermille = (int)Math.Round(heat * (60000.0 / cycle), MidpointRounding.AwayFromZero);

                int[] probes = { 50, 100, (int)Math.Round(maxM / 1000.0, MidpointRounding.AwayFromZero) };
                Array.Sort(probes);
                int prevSpinal = -1;
                for (int i = 0; i < probes.Length; i++)
                {
                    if (probes[i] == prevSpinal) continue;
                    prevSpinal = probes[i];
                    double tof = Math.Round((probes[i] * 1000.0) / muzzle, 1, MidpointRounding.AwayFromZero);
                    int dodgeM = (int)Math.Round(0.5 * 20.0 * tof * tof, MidpointRounding.AwayFromZero);
                    rep.Envelope.Add(new StudioRangeEnvelopePoint
                    {
                        RangeKm = probes[i],
                        Label = $"{probes[i]} km",
                        MetricValue = $"{tof:0.#}s ({dodgeM}m 2g dodge)",
                        NumericValue = tof
                    });
                }
                if (cycle < 4000.0)
                    AddFinding(rep, "warn", "SPINAL_CYCLE_UNDER_FLOOR", $"Spinal cycle ({cycle:0} ms) under 4,000 ms floor.");
                if (muzzle < 5000.0)
                    AddFinding(rep, "warn", "LOW_MUZZLE_VELOCITY", $"Spinal velocity ({muzzle:0} m/s) too slow past 50 km.");
            }
            else if (family["point_defence"].IsObject)
            {
                rep.FamilyKind = "point_defence";
                var pd = family["point_defence"];
                double envM = pd.Double("envelope_m", 4000.0);
                double cycle = Math.Max(100.0, pd.Double("cycle_ms", 500.0));
                double burstDmg = pd.Double("damage_per_burst", 50.0);

                rep.MaxRangeKm = Math.Round(Math.Max(0.0, envM) / 1000.0, 1, MidpointRounding.AwayFromZero);
                rep.SustainedDpm = (int)Math.Round(Math.Max(0.0, burstDmg) * (60000.0 / cycle), MidpointRounding.AwayFromZero);
                if (burstDmg <= 0.0 || envM <= 0.0)
                {
                    AddFinding(rep, "error", "ZERO_BURST_DAMAGE", "Point-defense envelope and burst damage must be positive.");
                }
                else
                {
                    rep.BurstsToKillTorpedo = (int)Math.Ceiling(100.0 / burstDmg);
                    rep.KillTimeS = Math.Round(rep.BurstsToKillTorpedo * cycle / 1000.0, 2, MidpointRounding.AwayFromZero);
                    rep.MaxInterceptSpeedMps = (int)Math.Round(envM / Math.Max(0.1, rep.KillTimeS), MidpointRounding.AwayFromZero);
                    rep.Envelope.Add(new StudioRangeEnvelopePoint
                    {
                        RangeKm = rep.MaxRangeKm,
                        Label = "Intercept Window",
                        MetricValue = $"{rep.BurstsToKillTorpedo} bursts ({rep.KillTimeS:0.##}s)",
                        NumericValue = rep.KillTimeS
                    });
                    rep.Envelope.Add(new StudioRangeEnvelopePoint
                    {
                        RangeKm = rep.MaxRangeKm,
                        Label = "Max Target Speed",
                        MetricValue = $"{rep.MaxInterceptSpeedMps / 1000.0:0.#} km/s solo",
                        NumericValue = rep.MaxInterceptSpeedMps
                    });
                }
            }

            return rep;
        }

        private static bool IsNumeric(JsonNode node)
        {
            return node != null && (node.Kind == JsonKind.Int || node.Kind == JsonKind.Float);
        }

        public static JsonNode NormalizeBounds(JsonNode doc, string entryId, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var next = doc.Clone();
            var entry = next["entries"][entryId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "space_mount" || !entry["def"].IsObject) return doc;
            var family = entry["def"]["family"];
            if (!family.IsObject) return doc;

            if (family["tubes"].IsObject)
            {
                var t = family["tubes"];
                if ((t.ContainsKey("salvo") && !IsNumeric(t["salvo"])) || t.Int("salvo", 2) < 1) { t["salvo"] = JsonNode.FromLong(1L); fixedCount++; }
                if ((t.ContainsKey("reload_ms") && !IsNumeric(t["reload_ms"])) || t.Double("reload_ms", 8000.0) < 4000.0) { t["reload_ms"] = JsonNode.FromLong(4000L); fixedCount++; }
                if ((t.ContainsKey("dv_mps") && !IsNumeric(t["dv_mps"])) || t.Double("dv_mps", 12000.0) < 4000.0) { t["dv_mps"] = JsonNode.FromLong(4000L); fixedCount++; }
                if ((t.ContainsKey("warhead_damage") && !IsNumeric(t["warhead_damage"])) || t.Int("warhead_damage", 180) <= 0) { t["warhead_damage"] = JsonNode.FromLong(180L); fixedCount++; }
            }
            else if (family["laser"].IsObject)
            {
                var l = family["laser"];
                long maxM = Math.Max(1000L, (long)Math.Round(l.Double("max_range_m", 150000.0), MidpointRounding.AwayFromZero));
                if (l.ContainsKey("defence_range_m") && !IsNumeric(l["defence_range_m"]))
                {
                    l["defence_range_m"] = JsonNode.FromLong(0L);
                    fixedCount++;
                }
                else
                {
                    double defM = l.Double("defence_range_m", 0.0);
                    if (defM < 0.0)
                    {
                        l["defence_range_m"] = JsonNode.FromLong(0L);
                        fixedCount++;
                    }
                    else if (defM > maxM)
                    {
                        l["defence_range_m"] = JsonNode.FromLong(maxM);
                        fixedCount++;
                    }
                }
                if (l["modes"].IsObject)
                {
                    var modes = l["modes"];
                    if (modes["offence"].IsObject && ((modes["offence"].ContainsKey("cycle_ms") && !IsNumeric(modes["offence"]["cycle_ms"])) || modes["offence"].Double("cycle_ms", 5000.0) < 5000.0))
                    {
                        modes["offence"]["cycle_ms"] = JsonNode.FromLong(5000L);
                        fixedCount++;
                    }
                    if (modes["defence"].IsObject && ((modes["defence"].ContainsKey("cycle_ms") && !IsNumeric(modes["defence"]["cycle_ms"])) || modes["defence"].Double("cycle_ms", 4000.0) < 1000.0))
                    {
                        modes["defence"]["cycle_ms"] = JsonNode.FromLong(1000L);
                        fixedCount++;
                    }
                }
            }
            else if (family["spinal"].IsObject)
            {
                var s = family["spinal"];
                if ((s.ContainsKey("cycle_ms") && !IsNumeric(s["cycle_ms"])) || s.Double("cycle_ms", 6000.0) < 4000.0) { s["cycle_ms"] = JsonNode.FromLong(4000L); fixedCount++; }
                if ((s.ContainsKey("muzzle_mps") && !IsNumeric(s["muzzle_mps"])) || s.Double("muzzle_mps", 20000.0) < 5000.0) { s["muzzle_mps"] = JsonNode.FromLong(5000L); fixedCount++; }
                if ((s.ContainsKey("round_damage") && !IsNumeric(s["round_damage"])) || s.Double("round_damage", 145.0) <= 0.0) { s["round_damage"] = JsonNode.FromLong(145L); fixedCount++; }
            }
            else if (family["point_defence"].IsObject)
            {
                var pd = family["point_defence"];
                if ((pd.ContainsKey("envelope_m") && !IsNumeric(pd["envelope_m"])) || pd.Double("envelope_m", 0.0) <= 0.0) { pd["envelope_m"] = JsonNode.FromLong(4000L); fixedCount++; }
                if ((pd.ContainsKey("damage_per_burst") && !IsNumeric(pd["damage_per_burst"])) || pd.Double("damage_per_burst", 0.0) <= 0.0) { pd["damage_per_burst"] = JsonNode.FromLong(50L); fixedCount++; }
                if (pd.ContainsKey("cycle_ms") && (!IsNumeric(pd["cycle_ms"]) || pd.Double("cycle_ms", 500.0) < 100.0)) { pd["cycle_ms"] = JsonNode.FromLong(500L); fixedCount++; }
            }
            return fixedCount > 0 ? next : doc;
        }

        private static double TorpedoTimeS(double distM, double accel, double dv)
        {
            double burnS = dv / accel;
            double burnDist = 0.5 * accel * burnS * burnS;
            if (distM <= burnDist) return Math.Sqrt(2.0 * distM / accel);
            return burnS + (distM - burnDist) / dv;
        }

        private static void AddFinding(StudioSpaceMountBallisticsReport rep, string sev, string code, string msg)
        {
            rep.Findings.Add(new StudioSpaceMountFinding { Severity = sev, Code = code, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }
    }
}
