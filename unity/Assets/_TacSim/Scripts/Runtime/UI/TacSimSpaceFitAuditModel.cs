// Unity Content Studio Space Fit Torpedo Salvo Screen & 6-DOF RCS Damping Auditor
// — parity with web/src/lib/content/space-fit-audit.ts (PR 44).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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
        public int TorpedoTubes;
        public int SpinalGuns;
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
        private static int RatioPct(double n, double d) => d <= 0.0 ? 0 : (int)Math.Round((n / d) * 100.0, MidpointRounding.AwayFromZero);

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
                        var modesArr = m["modes"].AsArray();
                        bool declaredHasMode = modesArr == null || modesArr.Count == 0;
                        if (modesArr != null)
                        {
                            for (int k = 0; k < modesArr.Count; k++)
                                if (modesArr[k].Kind == JsonKind.String && modesArr[k].AsString() == mode) { declaredHasMode = true; break; }
                        }
                        if ((mode != "defence" && mode != "offence") || !declaredHasMode)
                        {
                            errors++;
                            rep.Findings.Add(new StudioSpaceFitFinding { Severity = "error", Code = "INVALID_LASER_MODE", Message = $"Laser mount '{id}' has invalid mode '{mode}'." });
                        }
                        if (mode == "defence") rep.DefenseLasers++;
                        else rep.OffenseLasers++;
                    }
                    else if (mRef.IndexOf("rotary_pd", StringComparison.Ordinal) >= 0)
                    {
                        rep.RotaryPds++;
                        totalPdc += Math.Max(0, mag);
                        if (mag <= 0)
                        {
                            errors++;
                            rep.Findings.Add(new StudioSpaceFitFinding { Severity = "error", Code = "EMPTY_WEAPON_MAGAZINE", Message = $"Rotary mount '{id}' has an empty magazine ({mag})." });
                        }
                        else if (mag < 1000)
                        {
                            warnings++;
                            rep.Findings.Add(new StudioSpaceFitFinding { Severity = "warning", Code = "LOW_PDC_MAGAZINE", Message = $"Rotary mount '{id}' carries only {mag} rounds." });
                        }
                    }
                    else if (mRef.IndexOf("tubes", StringComparison.Ordinal) >= 0)
                    {
                        rep.TorpedoTubes++;
                        totalTorp += Math.Max(0, mag);
                        if (mag <= 0)
                        {
                            errors++;
                            rep.Findings.Add(new StudioSpaceFitFinding { Severity = "error", Code = "EMPTY_WEAPON_MAGAZINE", Message = $"Torpedo mount '{id}' has an empty magazine ({mag})." });
                        }
                    }
                    else if (mRef.IndexOf("spinal", StringComparison.Ordinal) >= 0)
                    {
                        rep.SpinalGuns++;
                        totalSpinal += Math.Max(0, mag);
                        if (mag <= 0)
                        {
                            errors++;
                            rep.Findings.Add(new StudioSpaceFitFinding { Severity = "error", Code = "EMPTY_WEAPON_MAGAZINE", Message = $"Spinal mount '{id}' has an empty magazine ({mag})." });
                        }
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
            bool hasKgPulse = rcs.IsObject && rcs.ContainsKey("kg_per_pulse_batch") && !rcs["kg_per_pulse_batch"].IsNull;
            double kgPulse = hasKgPulse ? rcs.Double("kg_per_pulse_batch", 0.0) : 1.0;
            if (tDv <= 0.0 || aRate <= 0.0 || rRate <= 0.0 || (hasKgPulse && kgPulse <= 0.0))
            {
                errors++;
                rep.Findings.Add(new StudioSpaceFitFinding { Severity = "error", Code = "NON_POSITIVE_RCS_RATE", Message = "RCS authority rates and pulse propellant mass must be positive." });
            }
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

            rep.PdcBurstEnduranceS = (int)Math.Round((totalPdc / 50.0) * 0.5, MidpointRounding.AwayFromZero);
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
            if (tDv <= 0.0) { tDv = 40.0; rcs["trans_dv_mmps_per_frame"] = JsonNode.FromLong(40L); }
            if (aRate <= 0.0) { aRate = 200.0; rcs["attitude_rate_mdeg_s_per_frame"] = JsonNode.FromLong(200L); }
            if (rRate <= 0.0) { rRate = 240.0; rcs["roll_rate_mdeg_s_per_frame"] = JsonNode.FromLong(240L); }
            rcs["damp_trans_mmps_per_frame"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(tDv * 0.5, MidpointRounding.AwayFromZero)));
            rcs["damp_attitude_mdeg_s_per_frame"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(aRate * 0.5, MidpointRounding.AwayFromZero)));
            rcs["damp_roll_mdeg_s_per_frame"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(rRate * 0.5, MidpointRounding.AwayFromZero)));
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
                var modesArr = m["modes"].AsArray();
                bool supportsTarget = modesArr == null || modesArr.Count == 0;
                if (modesArr != null)
                {
                    for (int k = 0; k < modesArr.Count; k++)
                    {
                        if (modesArr[k].Kind == JsonKind.String && modesArr[k].AsString() == targetMode)
                        {
                            supportsTarget = true;
                            break;
                        }
                    }
                }
                if (mRef.IndexOf("laser", StringComparison.Ordinal) >= 0 && supportsTarget && m.Str("mode", "offence") != targetMode)
                {
                    m["mode"] = JsonNode.FromString(targetMode);
                    break;
                }
            }
            return next;
        }

        public static JsonNode RepairSpaceFit(JsonNode doc, string entryId, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var def = next["entries"].IsObject && next["entries"][entryId].IsObject ? next["entries"][entryId]["def"] : null;
            if (def == null || !def.IsObject) return doc;

            int changes = 0;
            var mounts = def["mounts"].AsArray();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (mounts != null)
            {
                for (int i = 0; i < mounts.Count; i++)
                {
                    var m = mounts[i];
                    if (!m.IsObject) continue;
                    string id = m.Str("id", string.Empty);
                    string mRef = m.Str("mount", string.Empty);
                    if (!string.IsNullOrEmpty(id))
                    {
                        if (!seen.Add(id))
                        {
                            int suffix = 2;
                            string cand = $"{id}_{suffix}";
                            while (!seen.Add(cand)) { suffix++; cand = $"{id}_{suffix}"; }
                            m["id"] = JsonNode.FromString(cand);
                            changes++;
                        }
                    }

                    if (mRef.IndexOf("laser", StringComparison.Ordinal) >= 0)
                    {
                        string mode = m.Str("mode", "offence");
                        var modesArr = m["modes"].AsArray();
                        bool declaredHas = modesArr == null || modesArr.Count == 0;
                        string firstValid = null;
                        if (modesArr != null)
                        {
                            for (int k = 0; k < modesArr.Count; k++)
                            {
                                if (modesArr[k].Kind != JsonKind.String) continue;
                                string mv = modesArr[k].AsString();
                                if (mv == mode) declaredHas = true;
                                if (firstValid == null && (mv == "defence" || mv == "offence")) firstValid = mv;
                            }
                        }
                        if ((mode != "defence" && mode != "offence") || !declaredHas)
                        {
                            m["mode"] = JsonNode.FromString(firstValid ?? "defence");
                            changes++;
                        }
                    }
                    else if (mRef.IndexOf("rotary_pd", StringComparison.Ordinal) >= 0)
                    {
                        if (m.Int("magazine", 0) < 1000)
                        {
                            m["magazine"] = JsonNode.FromLong(2000L);
                            changes++;
                        }
                    }
                    else if (mRef.IndexOf("tubes", StringComparison.Ordinal) >= 0)
                    {
                        if (m.Int("magazine", 0) <= 0)
                        {
                            m["magazine"] = JsonNode.FromLong(8L);
                            changes++;
                        }
                    }
                    else if (mRef.IndexOf("spinal", StringComparison.Ordinal) >= 0)
                    {
                        if (m.Int("magazine", 0) <= 0)
                        {
                            m["magazine"] = JsonNode.FromLong(20L);
                            changes++;
                        }
                    }
                }
            }

            if (def.Int("decoys", 0) <= 0)
            {
                def["decoys"] = JsonNode.FromLong(4L);
                changes++;
            }

            if (def["rcs"].IsObject)
            {
                var rcs = def["rcs"];
                if (rcs.Double("trans_dv_mmps_per_frame", 0.0) <= 0.0) { rcs["trans_dv_mmps_per_frame"] = JsonNode.FromLong(40L); changes++; }
                if (rcs.Double("attitude_rate_mdeg_s_per_frame", 0.0) <= 0.0) { rcs["attitude_rate_mdeg_s_per_frame"] = JsonNode.FromLong(200L); changes++; }
                if (rcs.Double("roll_rate_mdeg_s_per_frame", 0.0) <= 0.0) { rcs["roll_rate_mdeg_s_per_frame"] = JsonNode.FromLong(240L); changes++; }
                if (rcs.ContainsKey("kg_per_pulse_batch") && !rcs["kg_per_pulse_batch"].IsNull && rcs.Double("kg_per_pulse_batch", 0.0) <= 0.0)
                {
                    rcs["kg_per_pulse_batch"] = JsonNode.FromLong(15L);
                    changes++;
                }
                double tDv = rcs.Double("trans_dv_mmps_per_frame", 40.0);
                double aRate = rcs.Double("attitude_rate_mdeg_s_per_frame", 200.0);
                double rRate = rcs.Double("roll_rate_mdeg_s_per_frame", 240.0);
                int tp = RatioPct(rcs.Double("damp_trans_mmps_per_frame", 0.0), tDv);
                int ap = RatioPct(rcs.Double("damp_attitude_mdeg_s_per_frame", 0.0), aRate);
                int rp = RatioPct(rcs.Double("damp_roll_mdeg_s_per_frame", 0.0), rRate);
                if (tp < 35 || tp > 75 || ap < 35 || ap > 75 || rp < 35 || rp > 75)
                {
                    rcs["damp_trans_mmps_per_frame"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(tDv * 0.5, MidpointRounding.AwayFromZero)));
                    rcs["damp_attitude_mdeg_s_per_frame"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(aRate * 0.5, MidpointRounding.AwayFromZero)));
                    rcs["damp_roll_mdeg_s_per_frame"] = JsonNode.FromLong(Math.Max(1L, (long)Math.Round(rRate * 0.5, MidpointRounding.AwayFromZero)));
                    changes++;
                }
            }

            fixedCount = changes;
            return changes > 0 ? next : doc;
        }

        // =========================================================================
        // Space Fit Role Loadout Presets & Salvo Interception Simulator (PR 154)
        // =========================================================================

        public const int TorpedoWarheadDamage = 180;

        public sealed class StudioSalvoInterceptionReport
        {
            public int IncomingTorpedoes;
            public bool UseDecoy;
            public int DecoyDiverted;
            public int LaserIntercepted;
            public int PdcIntercepted;
            public int Leakers;
            public int LeakerDamage;
            public int InterceptPct;
            public string Verdict = "clean_stop"; // "clean_stop" | "partial_leak" | "overwhelmed"
        }

        private static JsonNode MakeRcs(long trans, long close, long att, long roll, long dTrans, long dAtt, long dRoll, long kgBatch)
        {
            var r = JsonNode.NewObject();
            r["trans_dv_mmps_per_frame"] = JsonNode.FromLong(trans);
            r["closure_dv_mmps_per_frame"] = JsonNode.FromLong(close);
            r["attitude_rate_mdeg_s_per_frame"] = JsonNode.FromLong(att);
            r["roll_rate_mdeg_s_per_frame"] = JsonNode.FromLong(roll);
            r["damp_trans_mmps_per_frame"] = JsonNode.FromLong(dTrans);
            r["damp_attitude_mdeg_s_per_frame"] = JsonNode.FromLong(dAtt);
            r["damp_roll_mdeg_s_per_frame"] = JsonNode.FromLong(dRoll);
            r["kg_per_pulse_batch"] = JsonNode.FromLong(kgBatch);
            return r;
        }

        private static JsonNode MakeLaserMount(string id, string mountRef, string mode)
        {
            var m = JsonNode.NewObject();
            m["id"] = JsonNode.FromString(id);
            m["mount"] = JsonNode.FromString(mountRef);
            var modes = JsonNode.NewArray();
            modes.AsArray().Add(JsonNode.FromString("offence"));
            modes.AsArray().Add(JsonNode.FromString("defence"));
            m["modes"] = modes;
            m["mode"] = JsonNode.FromString(mode);
            return m;
        }

        private static JsonNode MakeMagMount(string id, string mountRef, long mag)
        {
            var m = JsonNode.NewObject();
            m["id"] = JsonNode.FromString(id);
            m["mount"] = JsonNode.FromString(mountRef);
            m["magazine"] = JsonNode.FromLong(mag);
            return m;
        }

        public static JsonNode ApplySpaceFitPreset(JsonNode doc, string entryId, string presetId)
        {
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var entry = doc["entries"][entryId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "space_fit") return doc;

            var next = doc.Clone();
            var oldDef = next["entries"][entryId]["def"];
            string note = oldDef.IsObject ? oldDef.Str("note", string.Empty) : string.Empty;
            var def = JsonNode.NewObject();
            var mounts = JsonNode.NewArray();

            if (string.Equals(presetId, "corvette_escort", StringComparison.Ordinal))
            {
                def["label"] = JsonNode.FromString("Republic Customs corvette");
                def["unit"] = JsonNode.FromString("tacsim.unit.corvette");
                def["pixel_model"] = JsonNode.FromString("corvette");
                def["decoys"] = JsonNode.FromLong(6L);
                def["rcs"] = MakeRcs(40, 35, 240, 320, 20, 120, 160, 1);
                mounts.AsArray().Add(MakeMagMount("torp_bow", "tacsim.space_mount.twin_tubes", 8));
                mounts.AsArray().Add(MakeLaserMount("laser_1", "tacsim.space_mount.turret_laser_short", "offence"));
                mounts.AsArray().Add(MakeLaserMount("laser_2", "tacsim.space_mount.turret_laser", "defence"));
                mounts.AsArray().Add(MakeMagMount("rail_spinal", "tacsim.space_mount.spinal_gun", 24));
                mounts.AsArray().Add(MakeMagMount("pdc_port", "tacsim.space_mount.rotary_pd", 3000));
                mounts.AsArray().Add(MakeMagMount("pdc_stbd", "tacsim.space_mount.rotary_pd", 3000));
            }
            else if (string.Equals(presetId, "raider_heavy", StringComparison.Ordinal))
            {
                def["label"] = JsonNode.FromString("Belt raider");
                def["unit"] = JsonNode.FromString("tacsim.unit.raider_heavy");
                def["pixel_model"] = JsonNode.FromString("raider");
                def["decoys"] = JsonNode.FromLong(6L);
                def["rcs"] = MakeRcs(35, 30, 210, 280, 18, 105, 140, 1);
                mounts.AsArray().Add(MakeMagMount("torp_bow", "tacsim.space_mount.twin_tubes", 8));
                mounts.AsArray().Add(MakeLaserMount("laser_1", "tacsim.space_mount.turret_laser", "offence"));
                mounts.AsArray().Add(MakeLaserMount("laser_2", "tacsim.space_mount.turret_laser", "defence"));
                mounts.AsArray().Add(MakeMagMount("rail_spinal", "tacsim.space_mount.spinal_gun_slow", 24));
                mounts.AsArray().Add(MakeMagMount("pdc_port", "tacsim.space_mount.rotary_pd", 3000));
                mounts.AsArray().Add(MakeMagMount("pdc_stbd", "tacsim.space_mount.rotary_pd", 3000));
            }
            else if (string.Equals(presetId, "halcyon_cruiser", StringComparison.Ordinal))
            {
                def["label"] = JsonNode.FromString("Halcyon cruiser");
                def["unit"] = JsonNode.FromString("tacsim.unit.halcyon");
                def["pixel_model"] = JsonNode.FromString("halcyon");
                def["decoys"] = JsonNode.FromLong(8L);
                def["rcs"] = MakeRcs(18, 15, 100, 140, 9, 50, 70, 2);
                mounts.AsArray().Add(MakeMagMount("torp_bow", "tacsim.space_mount.twin_tubes", 16));
                mounts.AsArray().Add(MakeLaserMount("laser_dorsal", "tacsim.space_mount.turret_laser", "offence"));
                mounts.AsArray().Add(MakeLaserMount("laser_ventral", "tacsim.space_mount.turret_laser", "offence"));
                mounts.AsArray().Add(MakeMagMount("rail_spinal", "tacsim.space_mount.spinal_gun", 32));
                mounts.AsArray().Add(MakeMagMount("pdc_port", "tacsim.space_mount.rotary_pd", 4000));
                mounts.AsArray().Add(MakeMagMount("pdc_stbd", "tacsim.space_mount.rotary_pd", 4000));
                mounts.AsArray().Add(MakeMagMount("pdc_dorsal", "tacsim.space_mount.rotary_pd", 4000));
                mounts.AsArray().Add(MakeMagMount("pdc_ventral", "tacsim.space_mount.rotary_pd", 4000));
            }
            else
            {
                def["label"] = JsonNode.FromString("Dray bulk hauler");
                def["unit"] = JsonNode.FromString("tacsim.unit.dray");
                def["pixel_model"] = JsonNode.FromString("freighter");
                def["decoys"] = JsonNode.FromLong(4L);
                def["rcs"] = MakeRcs(30, 25, 180, 240, 15, 90, 120, 1);
                mounts.AsArray().Add(MakeLaserMount("laser_dorsal", "tacsim.space_mount.turret_laser", "offence"));
                mounts.AsArray().Add(MakeLaserMount("laser_ventral", "tacsim.space_mount.turret_laser", "offence"));
                mounts.AsArray().Add(MakeMagMount("pdc_dorsal", "tacsim.space_mount.rotary_pd", 2000));
                mounts.AsArray().Add(MakeMagMount("pdc_ventral", "tacsim.space_mount.rotary_pd", 2000));
            }

            def["mounts"] = mounts;
            if (!string.IsNullOrEmpty(note)) def["note"] = JsonNode.FromString(note);
            next["entries"][entryId]["def"] = def;
            return next;
        }

        public static StudioSalvoInterceptionReport SimulateSalvoInterception(
            JsonNode def,
            int incomingTorpedoes = 2,
            bool useDecoy = false)
        {
            int incoming = Math.Max(1, Math.Min(16, incomingTorpedoes));
            var audit = Analyze(def);
            int rem = incoming;
            int decoyDiv = useDecoy && audit.Decoys > 0 ? Math.Min(1, rem) : 0;
            rem -= decoyDiv;
            int laserInt = Math.Min(rem, audit.DefenseLasers);
            rem -= laserInt;
            int pdcInt = Math.Min(rem, audit.RotaryPds / 2);
            rem -= pdcInt;
            int leakers = rem;
            int pct = (int)Math.Round(((incoming - leakers) / (double)incoming) * 100.0, MidpointRounding.AwayFromZero);

            return new StudioSalvoInterceptionReport
            {
                IncomingTorpedoes = incoming,
                UseDecoy = useDecoy,
                DecoyDiverted = decoyDiv,
                LaserIntercepted = laserInt,
                PdcIntercepted = pdcInt,
                Leakers = leakers,
                LeakerDamage = leakers * TorpedoWarheadDamage,
                InterceptPct = pct,
                Verdict = leakers == 0 ? "clean_stop" : leakers < incoming ? "partial_leak" : "overwhelmed",
            };
        }

        // =========================================================================
        // Space Fit Fleet Readiness Scorecard & 1-Click 6-Stage Pack Healer (PR 201)
        // =========================================================================

        public const string CanonicalSpaceMountsPackId = "tacsim.pack.space_mounts";

        public static readonly string[] CanonicalSpaceMountIds =
        {
            "tacsim.space_mount.rotary_pd",
            "tacsim.space_mount.spinal_gun",
            "tacsim.space_mount.spinal_gun_slow",
            "tacsim.space_mount.turret_laser",
            "tacsim.space_mount.turret_laser_short",
            "tacsim.space_mount.twin_tubes",
        };

        public sealed class StudioSpaceFitPackReadinessReport
        {
            public bool IsSpaceFitPack;
            public int FitCount;
            public int WarshipCount;
            public int HaulerCount;
            public int UnscreenedCount;
            public readonly List<string> UnscreenedFitIds = new List<string>();
            public readonly List<string> UnbalancedRcsFitIds = new List<string>();
            public int UnknownMountRefCount;
            public readonly List<string> UnknownMountFitIds = new List<string>();
            public readonly List<string> UnknownUnitRefFitIds = new List<string>();
            public bool MissingSpaceMountsRequire;
            public int EligibleShipUnitCount;
            public int CoveredShipUnitCount;
            public readonly List<string> UncoveredShipUnitIds = new List<string>();
            public int FleetCoveragePct;
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public string NextPriorityAction = string.Empty;
        }

        public sealed class StudioSpaceFitPackHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int RepairedMountRefs;
            public int RepairedUnitRefs;
            public int RepairedFitFields;
            public int ScreenedHulls;
            public int SynthesizedFits;
            public int PinnedManifestRequires;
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

        public static bool IsSpaceFitEligibleShipUnit(StudioUnitCatalogEntry unit)
        {
            if (unit == null || !unit.IsShip) return false;
            string id = (unit.UnitId ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(id)) return false;
            string cls = (unit.UnitClass ?? string.Empty).Trim().ToLowerInvariant();
            if (cls == "station" || cls == "drone") return false;
            if (id.IndexOf("lifter", StringComparison.Ordinal) >= 0 ||
                id.IndexOf("station", StringComparison.Ordinal) >= 0 ||
                id.IndexOf("drone", StringComparison.Ordinal) >= 0 ||
                id.IndexOf("target", StringComparison.Ordinal) >= 0)
            {
                return false;
            }
            return true;
        }

        private static bool DocHasSpaceMountsRequire(JsonNode doc)
        {
            if (doc == null || !doc.IsObject || !doc["manifest"].IsObject) return false;
            var reqs = doc["manifest"]["requires"].AsArray();
            if (reqs == null) return false;
            for (int i = 0; i < reqs.Count; i++)
            {
                if (reqs[i].IsObject && string.Equals(reqs[i].Str("id", string.Empty).Trim(), CanonicalSpaceMountsPackId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static string InferCanonicalSpaceMountRef(string mountId, string rawRef)
        {
            string hay = $"{mountId} {rawRef}".ToLowerInvariant();
            if (hay.IndexOf("laser", StringComparison.Ordinal) >= 0 ||
                hay.IndexOf("beam", StringComparison.Ordinal) >= 0 ||
                hay.IndexOf("turret", StringComparison.Ordinal) >= 0)
            {
                return hay.IndexOf("short", StringComparison.Ordinal) >= 0
                    ? "tacsim.space_mount.turret_laser_short"
                    : "tacsim.space_mount.turret_laser";
            }
            if (hay.IndexOf("torp", StringComparison.Ordinal) >= 0 ||
                hay.IndexOf("tube", StringComparison.Ordinal) >= 0 ||
                hay.IndexOf("missile", StringComparison.Ordinal) >= 0)
            {
                return "tacsim.space_mount.twin_tubes";
            }
            if (hay.IndexOf("spinal", StringComparison.Ordinal) >= 0 ||
                hay.IndexOf("rail", StringComparison.Ordinal) >= 0 ||
                hay.IndexOf("coil", StringComparison.Ordinal) >= 0)
            {
                return hay.IndexOf("slow", StringComparison.Ordinal) >= 0
                    ? "tacsim.space_mount.spinal_gun_slow"
                    : "tacsim.space_mount.spinal_gun";
            }
            return "tacsim.space_mount.rotary_pd";
        }

        private static string PickPresetForUnit(string unitId, string unitClass)
        {
            string id = (unitId ?? string.Empty).ToLowerInvariant();
            string cls = (unitClass ?? string.Empty).ToLowerInvariant();
            if (id.IndexOf("halcyon", StringComparison.Ordinal) >= 0 || id.IndexOf("cruiser", StringComparison.Ordinal) >= 0)
                return "halcyon_cruiser";
            if (id.IndexOf("raider", StringComparison.Ordinal) >= 0)
                return "raider_heavy";
            if (id.IndexOf("corvette", StringComparison.Ordinal) >= 0 ||
                id.IndexOf("frigate", StringComparison.Ordinal) >= 0 ||
                id.IndexOf("destroyer", StringComparison.Ordinal) >= 0 ||
                id.IndexOf("escort", StringComparison.Ordinal) >= 0 ||
                id.IndexOf("picket", StringComparison.Ordinal) >= 0 ||
                cls == "capital")
                return "corvette_escort";
            return "dray_hauler";
        }

        private static string ResolveCanonicalShipUnitId(
            string fitId,
            HashSet<string> knownUnits,
            List<string> sortedKnownUnits,
            List<string> eligibleShipUnitIds)
        {
            const string prefix = "tacsim.space_fit.";
            string suffix = fitId.StartsWith(prefix, StringComparison.Ordinal) ? fitId.Substring(prefix.Length) : fitId;
            string lower = suffix.ToLowerInvariant();
            if (knownUnits.Count > 0)
            {
                string direct = "tacsim.unit." + suffix;
                if (knownUnits.Contains(direct)) return direct;
                string[] keywords = { "halcyon", "raider", "corvette", "dray_p", "dray" };
                for (int k = 0; k < keywords.Length; k++)
                {
                    string kw = keywords[k];
                    if (lower.IndexOf(kw, StringComparison.Ordinal) < 0) continue;
                    for (int i = 0; i < eligibleShipUnitIds.Count; i++)
                        if (eligibleShipUnitIds[i].ToLowerInvariant().IndexOf(kw, StringComparison.Ordinal) >= 0)
                            return eligibleShipUnitIds[i];
                    for (int i = 0; i < sortedKnownUnits.Count; i++)
                        if (sortedKnownUnits[i].ToLowerInvariant().IndexOf(kw, StringComparison.Ordinal) >= 0)
                            return sortedKnownUnits[i];
                }
                if (eligibleShipUnitIds.Count > 0) return eligibleShipUnitIds[0];
                return sortedKnownUnits[0];
            }
            if (lower.IndexOf("halcyon", StringComparison.Ordinal) >= 0) return "tacsim.unit.halcyon";
            if (lower.IndexOf("raider", StringComparison.Ordinal) >= 0) return "tacsim.unit.raider_heavy";
            if (lower.IndexOf("corvette", StringComparison.Ordinal) >= 0) return "tacsim.unit.corvette";
            if (lower.IndexOf("dray_p", StringComparison.Ordinal) >= 0) return "tacsim.unit.dray_p";
            return "tacsim.unit.dray";
        }

        private static string BuildEntrySlug(string unitId)
        {
            const string prefix = "tacsim.unit.";
            string stripped = unitId.StartsWith(prefix, StringComparison.Ordinal) ? unitId.Substring(prefix.Length) : unitId;
            var sb = new System.Text.StringBuilder(stripped.Length);
            bool prevUnderscore = false;
            for (int i = 0; i < stripped.Length; i++)
            {
                char ch = stripped[i];
                bool ok = (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '_';
                if (ok)
                {
                    sb.Append(ch);
                    prevUnderscore = ch == '_';
                }
                else if (!prevUnderscore)
                {
                    sb.Append('_');
                    prevUnderscore = true;
                }
            }
            string cleaned = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(cleaned) ? "ship" : cleaned;
        }

        private static JsonNode BuildPresetDef(string presetId)
        {
            var dummy = JsonNode.NewObject();
            var entries = JsonNode.NewObject();
            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString("space_fit");
            entry["def"] = JsonNode.NewObject();
            entries["_tmp"] = entry;
            dummy["entries"] = entries;
            var applied = ApplySpaceFitPreset(dummy, "_tmp", presetId);
            return applied["entries"]["_tmp"]["def"].Clone();
        }

        public static StudioSpaceFitPackReadinessReport AnalyzePackReadiness(
            JsonNode doc,
            IReadOnlyList<StudioUnitCatalogEntry> unitsCatalog = null,
            IReadOnlyList<string> knownMountIds = null)
        {
            var rep = new StudioSpaceFitPackReadinessReport();
            var validMounts = new HashSet<string>(CanonicalSpaceMountIds, StringComparer.Ordinal);
            if (knownMountIds != null)
            {
                for (int i = 0; i < knownMountIds.Count; i++)
                {
                    string m = (knownMountIds[i] ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(m)) validMounts.Add(m);
                }
            }

            var knownUnits = new HashSet<string>(StringComparer.Ordinal);
            var eligibleMap = new Dictionary<string, StudioUnitCatalogEntry>(StringComparer.Ordinal);
            if (unitsCatalog != null)
            {
                for (int i = 0; i < unitsCatalog.Count; i++)
                {
                    var u = unitsCatalog[i];
                    if (u == null) continue;
                    string uid = (u.UnitId ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(uid)) continue;
                    knownUnits.Add(uid);
                    if (IsSpaceFitEligibleShipUnit(u) && !eligibleMap.ContainsKey(uid))
                        eligibleMap[uid] = u;
                }
            }
            var eligibleShipUnitIds = new List<string>(eligibleMap.Keys);
            eligibleShipUnitIds.Sort(StringComparer.Ordinal);

            bool hasManifest = doc != null && doc.IsObject && doc["manifest"].IsObject && doc["manifest"].AsObject().Count > 0;
            string manifestId = hasManifest ? doc["manifest"].Str("id", string.Empty) : string.Empty;

            var fitIds = new List<string>();
            var entriesObj = doc != null && doc.IsObject && doc["entries"].IsObject ? doc["entries"].AsObject() : null;
            if (entriesObj != null)
            {
                foreach (var kv in entriesObj)
                {
                    if (kv.Value != null && kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "space_fit")
                        fitIds.Add(kv.Key);
                }
            }
            fitIds.Sort(StringComparer.Ordinal);

            var coveredUnits = new HashSet<string>(StringComparer.Ordinal);
            bool usesCanonicalSpaceMounts = false;

            for (int i = 0; i < fitIds.Count; i++)
            {
                string fitId = fitIds[i];
                var def = entriesObj[fitId]["def"];
                var fitRep = Analyze(def);

                if (fitRep.ScreenRating == "warship") rep.WarshipCount++;
                else if (fitRep.ScreenRating == "hauler") rep.HaulerCount++;
                else
                {
                    rep.UnscreenedCount++;
                    rep.UnscreenedFitIds.Add(fitId);
                }
                if (!fitRep.RcsBalanced) rep.UnbalancedRcsFitIds.Add(fitId);

                for (int f = 0; f < fitRep.Findings.Count; f++)
                {
                    if (fitRep.Findings[f].Severity == "error") rep.TotalErrors++;
                    else rep.TotalWarnings++;
                }

                string unitRef = def != null && def.IsObject ? def.Str("unit", string.Empty).Trim() : string.Empty;
                if (string.IsNullOrEmpty(unitRef) || (knownUnits.Count > 0 && !knownUnits.Contains(unitRef)))
                {
                    rep.UnknownUnitRefFitIds.Add(fitId);
                    rep.TotalErrors++;
                }
                else
                {
                    coveredUnits.Add(unitRef);
                }

                var mounts = def != null && def.IsObject ? def["mounts"].AsArray() : null;
                bool fitHasUnknownMount = false;
                if (mounts != null)
                {
                    for (int mIdx = 0; mIdx < mounts.Count; mIdx++)
                    {
                        var m = mounts[mIdx];
                        string mRef = m != null && m.IsObject ? m.Str("mount", string.Empty).Trim() : string.Empty;
                        if (mRef.StartsWith("tacsim.space_mount.", StringComparison.Ordinal))
                            usesCanonicalSpaceMounts = true;
                        if (string.IsNullOrEmpty(mRef) || !validMounts.Contains(mRef))
                        {
                            rep.UnknownMountRefCount++;
                            rep.TotalErrors++;
                            fitHasUnknownMount = true;
                        }
                    }
                }
                if (fitHasUnknownMount) rep.UnknownMountFitIds.Add(fitId);
            }

            rep.EligibleShipUnitCount = eligibleShipUnitIds.Count;
            for (int i = 0; i < eligibleShipUnitIds.Count; i++)
            {
                string uid = eligibleShipUnitIds[i];
                if (coveredUnits.Contains(uid))
                    rep.CoveredShipUnitCount++;
                else
                {
                    rep.UncoveredShipUnitIds.Add(uid);
                    rep.TotalWarnings++;
                }
            }

            rep.MissingSpaceMountsRequire = hasManifest && usesCanonicalSpaceMounts && !DocHasSpaceMountsRequire(doc);
            if (rep.MissingSpaceMountsRequire) rep.TotalWarnings++;

            rep.FitCount = fitIds.Count;
            rep.IsSpaceFitPack = rep.FitCount > 0 || manifestId.IndexOf("space_fit", StringComparison.Ordinal) >= 0;
            rep.FleetCoveragePct = rep.EligibleShipUnitCount == 0
                ? (rep.FitCount > 0 ? 100 : 0)
                : RatioPct(rep.CoveredShipUnitCount, rep.EligibleShipUnitCount);

            rep.ReadinessScore = rep.FitCount == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - rep.TotalErrors * 15 - rep.TotalWarnings * 6));
            rep.Grade = GradeFromScore(rep.ReadinessScore);
            rep.ReadyForRelease = rep.FitCount > 0 && rep.TotalErrors == 0 && rep.TotalWarnings == 0 && rep.ReadinessScore >= 90;
            rep.AutoFixableCount = (rep.FitCount > 0 || rep.UncoveredShipUnitIds.Count > 0) ? (rep.TotalErrors + rep.TotalWarnings) : 0;

            if (rep.FitCount == 0 && rep.UncoveredShipUnitIds.Count == 0)
                rep.NextPriorityAction = "Add a space_fit entry or apply a hull loadout preset.";
            else if (rep.FitCount == 0 && rep.UncoveredShipUnitIds.Count > 0)
                rep.NextPriorityAction = $"Synthesize space fits for {rep.UncoveredShipUnitIds.Count} uncovered ship hull(s).";
            else if (rep.UnknownMountRefCount > 0)
                rep.NextPriorityAction = $"Repair {rep.UnknownMountRefCount} dangling space mount reference(s) across {rep.UnknownMountFitIds.Count} fit(s).";
            else if (rep.UnknownUnitRefFitIds.Count > 0)
                rep.NextPriorityAction = $"Rebind {rep.UnknownUnitRefFitIds.Count} space fit(s) targeting unknown hull unit(s).";
            else if (rep.TotalErrors > 0)
                rep.NextPriorityAction = $"Fix {rep.TotalErrors} space fit compliance error(s) (modes, magazines, mount IDs, or RCS).";
            else if (rep.UnscreenedCount > 0)
                rep.NextPriorityAction = $"Screen {rep.UnscreenedCount} unscreened hull(s) to at least 1.0 torp/salvo capacity.";
            else if (rep.UnbalancedRcsFitIds.Count > 0)
                rep.NextPriorityAction = $"Balance 6-DOF RCS damping ratios on {rep.UnbalancedRcsFitIds.Count} fit(s).";
            else if (rep.UncoveredShipUnitIds.Count > 0)
                rep.NextPriorityAction = $"Add canonical space fits for {rep.UncoveredShipUnitIds.Count} uncovered ship hull(s).";
            else if (rep.MissingSpaceMountsRequire)
                rep.NextPriorityAction = "Pin tacsim.pack.space_mounts in manifest.requires.";
            else if (rep.TotalWarnings > 0)
                rep.NextPriorityAction = $"Resolve {rep.TotalWarnings} remaining space fit warning(s) (decoys or PDC magazines).";
            else
                rep.NextPriorityAction = $"All {rep.FitCount} space fit(s) pass Doc 49 salvo screen, RCS damping, and catalog checks.";

            return rep;
        }

        public static StudioSpaceFitPackHealResult HealPack(
            JsonNode doc,
            IReadOnlyList<StudioUnitCatalogEntry> unitsCatalog = null,
            IReadOnlyList<string> knownMountIds = null)
        {
            var before = AnalyzePackReadiness(doc, unitsCatalog, knownMountIds);
            if (doc == null || !doc.IsObject)
            {
                return new StudioSpaceFitPackHealResult
                {
                    Doc = doc,
                    Changed = false,
                    ScoreBefore = before.ReadinessScore,
                    ScoreAfter = before.ReadinessScore,
                    GradeBefore = before.Grade,
                    GradeAfter = before.Grade,
                    Summary = "No space-fit document available to heal.",
                };
            }

            var validMounts = new HashSet<string>(CanonicalSpaceMountIds, StringComparer.Ordinal);
            if (knownMountIds != null)
            {
                for (int i = 0; i < knownMountIds.Count; i++)
                {
                    string m = (knownMountIds[i] ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(m)) validMounts.Add(m);
                }
            }

            var knownUnits = new HashSet<string>(StringComparer.Ordinal);
            var eligibleMap = new Dictionary<string, StudioUnitCatalogEntry>(StringComparer.Ordinal);
            if (unitsCatalog != null)
            {
                for (int i = 0; i < unitsCatalog.Count; i++)
                {
                    var u = unitsCatalog[i];
                    if (u == null) continue;
                    string uid = (u.UnitId ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(uid)) continue;
                    knownUnits.Add(uid);
                    if (IsSpaceFitEligibleShipUnit(u) && !eligibleMap.ContainsKey(uid))
                        eligibleMap[uid] = u;
                }
            }
            var sortedKnownUnits = new List<string>(knownUnits);
            sortedKnownUnits.Sort(StringComparer.Ordinal);
            var eligibleShipUnitIds = new List<string>(eligibleMap.Keys);
            eligibleShipUnitIds.Sort(StringComparer.Ordinal);

            var workingDoc = doc.Clone();
            if (!workingDoc["entries"].IsObject) workingDoc["entries"] = JsonNode.NewObject();
            var entriesObj = workingDoc["entries"].AsObject();

            var existingFitIds = new List<string>();
            foreach (var kv in entriesObj)
            {
                if (kv.Value != null && kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "space_fit")
                    existingFitIds.Add(kv.Key);
            }
            existingFitIds.Sort(StringComparer.Ordinal);

            int repairedMountRefs = 0;
            int repairedUnitRefs = 0;
            int repairedFitFields = 0;
            int screenedHulls = 0;
            int synthesizedFits = 0;
            int pinnedManifestRequires = 0;

            // Stage 1: Repair dangling mounts[*].mount refs
            for (int i = 0; i < existingFitIds.Count; i++)
            {
                string fitId = existingFitIds[i];
                var def = workingDoc["entries"][fitId]["def"];
                if (def == null || !def.IsObject) continue;
                var mounts = def["mounts"].AsArray();
                if (mounts == null) continue;
                for (int mIdx = 0; mIdx < mounts.Count; mIdx++)
                {
                    var m = mounts[mIdx];
                    if (!m.IsObject) continue;
                    string mId = m.Str("id", string.Empty);
                    string mRef = m.Str("mount", string.Empty).Trim();
                    if (string.IsNullOrEmpty(mRef) || !validMounts.Contains(mRef))
                    {
                        string canonical = InferCanonicalSpaceMountRef(mId, mRef);
                        m["mount"] = JsonNode.FromString(canonical);
                        if (canonical.IndexOf("laser", StringComparison.Ordinal) >= 0)
                        {
                            var modesArr = m["modes"].AsArray();
                            bool hasDeclared = false;
                            if (modesArr != null)
                            {
                                for (int k = 0; k < modesArr.Count; k++)
                                    if (modesArr[k].Kind == JsonKind.String) { hasDeclared = true; break; }
                            }
                            if (!hasDeclared)
                            {
                                var modes = JsonNode.NewArray();
                                modes.AsArray().Add(JsonNode.FromString("offence"));
                                modes.AsArray().Add(JsonNode.FromString("defence"));
                                m["modes"] = modes;
                            }
                            string curMode = m.Str("mode", string.Empty);
                            if (curMode != "defence" && curMode != "offence")
                                m["mode"] = JsonNode.FromString("defence");
                        }
                        repairedMountRefs++;
                    }
                }
            }

            // Stage 2: Repair empty or unknown def.unit refs
            for (int i = 0; i < existingFitIds.Count; i++)
            {
                string fitId = existingFitIds[i];
                var entry = workingDoc["entries"][fitId];
                if (!entry["def"].IsObject) entry["def"] = JsonNode.NewObject();
                var def = entry["def"];
                string unitRef = def.Str("unit", string.Empty).Trim();
                if (string.IsNullOrEmpty(unitRef) || (knownUnits.Count > 0 && !knownUnits.Contains(unitRef)))
                {
                    string resolved = ResolveCanonicalShipUnitId(fitId, knownUnits, sortedKnownUnits, eligibleShipUnitIds);
                    def["unit"] = JsonNode.FromString(resolved);
                    repairedUnitRefs++;
                }
            }

            // Stage 3: Run RepairSpaceFit on every existing space_fit
            for (int i = 0; i < existingFitIds.Count; i++)
            {
                string fitId = existingFitIds[i];
                workingDoc = RepairSpaceFit(workingDoc, fitId, out int fixedCount);
                repairedFitFields += fixedCount;
            }

            // Stage 4: Screen any UNSCREENED_HULL fits to >= 1.0 torp/salvo
            string[] preferredPdcIds = { "pdc_dorsal", "pdc_ventral", "pdc_port", "pdc_stbd" };
            for (int i = 0; i < existingFitIds.Count; i++)
            {
                string fitId = existingFitIds[i];
                var def = workingDoc["entries"][fitId]["def"];
                var fitRep = Analyze(def);
                if (fitRep.ScreenRating != "unscreened") continue;

                var flipped = FlipDualModeLaserPosture(workingDoc, fitId, "defence");
                var flippedRep = Analyze(flipped["entries"][fitId]["def"]);
                if (flippedRep.ScreenCapacity > fitRep.ScreenCapacity)
                {
                    workingDoc = flipped;
                    def = workingDoc["entries"][fitId]["def"];
                    fitRep = flippedRep;
                }

                if (!def["mounts"].IsArray) def["mounts"] = JsonNode.NewArray();
                var mounts = def["mounts"].AsArray();
                var seenIds = new HashSet<string>(StringComparer.Ordinal);
                for (int mIdx = 0; mIdx < mounts.Count; mIdx++)
                {
                    if (mounts[mIdx].IsObject)
                    {
                        string id = mounts[mIdx].Str("id", string.Empty);
                        if (!string.IsNullOrEmpty(id)) seenIds.Add(id);
                    }
                }

                while (fitRep.ScreenCapacity < 1.0)
                {
                    string nextId = null;
                    for (int p = 0; p < preferredPdcIds.Length; p++)
                    {
                        if (!seenIds.Contains(preferredPdcIds[p]))
                        {
                            nextId = preferredPdcIds[p];
                            break;
                        }
                    }
                    if (nextId == null)
                    {
                        int idx = 1;
                        while (seenIds.Contains($"pdc_{idx}")) idx++;
                        nextId = $"pdc_{idx}";
                    }
                    seenIds.Add(nextId);
                    mounts.Add(MakeMagMount(nextId, "tacsim.space_mount.rotary_pd", 2000));
                    fitRep = Analyze(def);
                }
                screenedHulls++;
            }

            // Stage 5: Synthesize canonical space_fit entries for uncovered eligible ship hulls
            var entriesForSynth = workingDoc["entries"].AsObject();
            var coveredUnits = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in entriesForSynth)
            {
                if (kv.Value != null && kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "space_fit")
                {
                    string unitRef = kv.Value["def"].IsObject ? kv.Value["def"].Str("unit", string.Empty).Trim() : string.Empty;
                    if (!string.IsNullOrEmpty(unitRef)) coveredUnits.Add(unitRef);
                }
            }
            for (int i = 0; i < eligibleShipUnitIds.Count; i++)
            {
                string uid = eligibleShipUnitIds[i];
                if (coveredUnits.Contains(uid)) continue;
                var u = eligibleMap[uid];
                string presetId = PickPresetForUnit(uid, u.UnitClass);
                var synthDef = BuildPresetDef(presetId);
                synthDef["unit"] = JsonNode.FromString(uid);
                string label = !string.IsNullOrWhiteSpace(u.Label) ? u.Label.Trim() : uid;
                synthDef["label"] = JsonNode.FromString(label);

                string baseId = "tacsim.space_fit." + BuildEntrySlug(uid);
                string newId = baseId;
                int suffix = 2;
                while (entriesForSynth.ContainsKey(newId))
                {
                    newId = $"{baseId}_{suffix}";
                    suffix++;
                }
                var newEntry = JsonNode.NewObject();
                newEntry["kind"] = JsonNode.FromString("space_fit");
                newEntry["def"] = synthDef;
                workingDoc["entries"][newId] = newEntry;
                coveredUnits.Add(uid);
                synthesizedFits++;
            }

            // Stage 6: Pin tacsim.pack.space_mounts in manifest.requires if missing
            if (workingDoc["manifest"].IsObject && workingDoc["manifest"].AsObject().Count > 0 && !DocHasSpaceMountsRequire(workingDoc))
            {
                bool usesCanonicalMounts = false;
                foreach (var kv in workingDoc["entries"].AsObject())
                {
                    if (kv.Value == null || !kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "space_fit") continue;
                    var mounts = kv.Value["def"].IsObject ? kv.Value["def"]["mounts"].AsArray() : null;
                    if (mounts == null) continue;
                    for (int mIdx = 0; mIdx < mounts.Count; mIdx++)
                    {
                        string mRef = mounts[mIdx].IsObject ? mounts[mIdx].Str("mount", string.Empty).Trim() : string.Empty;
                        if (mRef.StartsWith("tacsim.space_mount.", StringComparison.Ordinal))
                        {
                            usesCanonicalMounts = true;
                            break;
                        }
                    }
                    if (usesCanonicalMounts) break;
                }
                if (usesCanonicalMounts)
                {
                    if (!workingDoc["manifest"]["requires"].IsArray)
                        workingDoc["manifest"]["requires"] = JsonNode.NewArray();
                    var req = JsonNode.NewObject();
                    req["id"] = JsonNode.FromString(CanonicalSpaceMountsPackId);
                    req["version"] = JsonNode.FromLong(1L);
                    workingDoc["manifest"]["requires"].AsArray().Add(req);
                    pinnedManifestRequires = 1;
                }
            }

            int totalActions = repairedMountRefs + repairedUnitRefs + repairedFitFields + screenedHulls + synthesizedFits + pinnedManifestRequires;
            bool changed = totalActions > 0;
            var outDoc = changed ? workingDoc : doc;
            var after = AnalyzePackReadiness(outDoc, unitsCatalog, knownMountIds);
            string summary = changed
                ? $"Healed space fit fleet pack ({totalActions} action(s): {repairedMountRefs} mount ref(s), {repairedUnitRefs} unit ref(s), {repairedFitFields} fit field(s), {screenedHulls} screened hull(s), {synthesizedFits} synthesized fit(s), {pinnedManifestRequires} manifest pin(s); {before.ReadinessScore}% {before.Grade} -> {after.ReadinessScore}% {after.Grade})."
                : $"Space fit fleet pack already clean ({after.ReadinessScore}% Grade {after.Grade}).";

            return new StudioSpaceFitPackHealResult
            {
                Doc = outDoc,
                Changed = changed,
                RepairedMountRefs = repairedMountRefs,
                RepairedUnitRefs = repairedUnitRefs,
                RepairedFitFields = repairedFitFields,
                ScreenedHulls = screenedHulls,
                SynthesizedFits = synthesizedFits,
                PinnedManifestRequires = pinnedManifestRequires,
                TotalActions = totalActions,
                ScoreBefore = before.ReadinessScore,
                ScoreAfter = after.ReadinessScore,
                GradeBefore = before.Grade,
                GradeAfter = after.Grade,
                Summary = summary,
            };
        }

        // =========================================================================
        // Multi-Pack Space Ship-Fit & Mount Cross-Pack Ordnance Compatibility Matrix
        // (PR 270 / Engine #152)
        // =========================================================================

        public sealed class StudioSpaceOrdnanceCatalogPackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
        }

        public sealed class StudioSpaceOrdnanceSuiteFinding
        {
            public string Severity = "warning"; // "error" | "warning"
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioSpaceFitOrdnanceRow
        {
            public string PackId = string.Empty;
            public string FitId = string.Empty;
            public string Label = string.Empty;
            public string UnitId = string.Empty;
            public string ScreenRating = "unscreened";
            public double ScreenCapacity;
            public bool RcsBalanced;
            public int MountCount;
            public int ResolvedMountCount;
            public int UnresolvedMountCount;
            public int CombinedSustainedDpm;
            public int FitReadinessScore;
            public int PackReadinessScore;
            public bool PackReady;
        }

        public sealed class StudioSpaceMountUsageRow
        {
            public string PackId = string.Empty;
            public string MountId = string.Empty;
            public string Label = string.Empty;
            public string FamilyKind = "unknown";
            public int SustainedDpm;
            public double MaxRangeKm;
            public int FittedSlotCount;
            public int ErrorCount;
            public int WarnCount;
            public int PackReadinessScore;
            public bool PackReady;
        }

        public sealed class StudioCatalogSpaceOrdnanceSuiteReport
        {
            public int TotalPacks;
            public int FitPackCount;
            public int MountPackCount;
            public int ReadyPackCount;
            public int BlockedPackCount;
            public int TotalFits;
            public int WarshipFitCount;
            public int HaulerFitCount;
            public int UnscreenedFitCount;
            public int TotalMounts;
            public int UsedMountCount;
            public int UnusedMountCount;
            public readonly List<string> CoveredFamilies = new List<string>();
            public readonly List<string> MissingFamilies = new List<string>();
            public int TotalSlotCount;
            public int ResolvedSlotCount;
            public int UnresolvedSlotCount;
            public int ErrorCount;
            public int WarningCount;
            public int SuiteScore;
            public string Grade = "F";
            public readonly List<StudioSpaceFitOrdnanceRow> Fits = new List<StudioSpaceFitOrdnanceRow>();
            public readonly List<StudioSpaceMountUsageRow> Mounts = new List<StudioSpaceMountUsageRow>();
            public readonly List<StudioSpaceOrdnanceSuiteFinding> Findings = new List<StudioSpaceOrdnanceSuiteFinding>();
            public string Summary = string.Empty;
            public string MarkdownReport = string.Empty;
        }

        private static readonly string[] CanonicalOrdnanceFamilies =
        {
            "tubes",
            "laser",
            "spinal",
            "point_defence",
        };

        private static double Round1AwaySpace(double val)
        {
            double scaled = val * 10.0;
            double r = scaled >= 0.0 ? Math.Floor(scaled + 0.5) : -Math.Floor(-scaled + 0.5);
            return r / 10.0;
        }

        private static string OrdnanceSuiteGradeForScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        public static bool IsSpaceFitPackDoc(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var entries = doc["entries"];
            if (entries == null || !entries.IsObject) return false;
            var dict = entries.AsObject();
            if (dict == null) return false;
            foreach (var kv in dict)
            {
                var rec = kv.Value;
                if (rec == null || !rec.IsObject) continue;
                if (string.Equals(rec.Str("kind", string.Empty), "space_fit", StringComparison.Ordinal) &&
                    rec["def"] != null && rec["def"].IsObject)
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsSpaceMountPackDoc(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var entries = doc["entries"];
            if (entries == null || !entries.IsObject) return false;
            var dict = entries.AsObject();
            if (dict == null) return false;
            foreach (var kv in dict)
            {
                var rec = kv.Value;
                if (rec == null || !rec.IsObject) continue;
                if (string.Equals(rec.Str("kind", string.Empty), "space_mount", StringComparison.Ordinal) &&
                    rec["def"] != null && rec["def"].IsObject)
                {
                    return true;
                }
            }
            return false;
        }

        private sealed class SpacePackStatusMeta
        {
            public string PackId = string.Empty;
            public int ReadinessScore;
            public string Grade = "F";
            public bool Ready;
            public int ErrorCount;
            public int WarningCount;
        }

        private sealed class SpaceValidPackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
            public bool HasFits;
            public bool HasMounts;
        }

        public static StudioCatalogSpaceOrdnanceSuiteReport AuditCatalogSpaceOrdnanceSuite(
            IReadOnlyList<StudioSpaceOrdnanceCatalogPackInput> inputs)
        {
            var rep = new StudioCatalogSpaceOrdnanceSuiteReport();
            var mountPackStatuses = new List<SpacePackStatusMeta>();
            var fitPackStatuses = new List<SpacePackStatusMeta>();
            var mountIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var fitIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var mountDefById = new Dictionary<string, (string familyKind, int sustainedDpm)>(StringComparer.Ordinal);
            var mountUsageCount = new Dictionary<string, int>(StringComparer.Ordinal);
            var crossFitFindingsByFit = new Dictionary<string, List<StudioSpaceOrdnanceSuiteFinding>>(StringComparer.Ordinal);
            var distinctPackKeys = new HashSet<string>(StringComparer.Ordinal);
            var readyPackKeys = new HashSet<string>(StringComparer.Ordinal);
            var blockedPackKeys = new HashSet<string>(StringComparer.Ordinal);
            var validPacks = new List<SpaceValidPackInput>();

            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    var input = inputs[i];
                    if (input == null || input.Doc == null) continue;
                    bool hasFits = IsSpaceFitPackDoc(input.Doc);
                    bool hasMounts = IsSpaceMountPackDoc(input.Doc);
                    if (!hasFits && !hasMounts) continue;
                    var manifest = input.Doc["manifest"];
                    string manifestId = manifest != null && manifest.IsObject ? manifest.Str("id", string.Empty).Trim() : string.Empty;
                    string trimmedPackId = (input.PackId ?? string.Empty).Trim();
                    string packId = !string.IsNullOrEmpty(trimmedPackId)
                        ? trimmedPackId
                        : (!string.IsNullOrEmpty(manifestId) ? manifestId : $"space_{i + 1}");
                    validPacks.Add(new SpaceValidPackInput { PackId = packId, Doc = input.Doc, HasFits = hasFits, HasMounts = hasMounts });
                    distinctPackKeys.Add($"{i}:{packId}");
                }
            }

            // Pass 1: collect all space_mount entries
            for (int idx = 0; idx < validPacks.Count; idx++)
            {
                var vp = validPacks[idx];
                if (!vp.HasMounts) continue;
                var mPack = TacSimSpaceMountBallisticsModel.AnalyzePackReadiness(vp.Doc);
                mountPackStatuses.Add(new SpacePackStatusMeta
                {
                    PackId = vp.PackId,
                    ReadinessScore = mPack.ReadinessScore,
                    Grade = mPack.Grade,
                    Ready = mPack.ReadyForRelease,
                    ErrorCount = mPack.TotalErrors,
                    WarningCount = mPack.TotalWarnings,
                });
                if (!mPack.ReadyForRelease) blockedPackKeys.Add($"{idx}:{vp.PackId}");

                var entriesObj = vp.Doc["entries"].AsObject();
                var mIds = new List<string>();
                if (entriesObj != null)
                {
                    foreach (var kv in entriesObj)
                    {
                        if (kv.Value != null && kv.Value.IsObject &&
                            string.Equals(kv.Value.Str("kind", string.Empty), "space_mount", StringComparison.Ordinal) &&
                            kv.Value["def"] != null && kv.Value["def"].IsObject)
                        {
                            mIds.Add(kv.Key);
                        }
                    }
                }
                mIds.Sort(StringComparer.Ordinal);

                for (int mi = 0; mi < mIds.Count; mi++)
                {
                    string mid = mIds[mi];
                    var def = entriesObj[mid]["def"];
                    var bal = TacSimSpaceMountBallisticsModel.Analyze(def);
                    string rawLabel = def.Str("label", string.Empty).Trim();
                    string label = !string.IsNullOrEmpty(rawLabel) ? rawLabel : mid;

                    if (!mountIdOwners.TryGetValue(mid, out var owners))
                    {
                        owners = new List<string>();
                        mountIdOwners[mid] = owners;
                    }
                    owners.Add(vp.PackId);

                    if (!mountDefById.ContainsKey(mid))
                        mountDefById[mid] = (bal.FamilyKind, bal.SustainedDpm);

                    rep.Mounts.Add(new StudioSpaceMountUsageRow
                    {
                        PackId = vp.PackId,
                        MountId = mid,
                        Label = label,
                        FamilyKind = bal.FamilyKind,
                        SustainedDpm = bal.SustainedDpm,
                        MaxRangeKm = Round1AwaySpace(bal.MaxRangeKm),
                        FittedSlotCount = 0,
                        ErrorCount = bal.ErrorCount,
                        WarnCount = bal.WarningCount,
                        PackReadinessScore = mPack.ReadinessScore,
                        PackReady = mPack.ReadyForRelease,
                    });
                }
            }

            var liveMountIds = new List<string>(mountDefById.Keys);
            liveMountIds.Sort(StringComparer.Ordinal);
            bool hasMountCatalog = rep.Mounts.Count > 0;

            int totalSlotCount = 0;
            int resolvedSlotCount = 0;
            int unresolvedSlotCount = 0;

            // Pass 2: collect all space_fit entries and cross-check against live mounts
            for (int idx = 0; idx < validPacks.Count; idx++)
            {
                var vp = validPacks[idx];
                if (!vp.HasFits) continue;
                var fPack = AnalyzePackReadiness(vp.Doc, null, liveMountIds);
                fitPackStatuses.Add(new SpacePackStatusMeta
                {
                    PackId = vp.PackId,
                    ReadinessScore = fPack.ReadinessScore,
                    Grade = fPack.Grade,
                    Ready = fPack.ReadyForRelease,
                    ErrorCount = fPack.TotalErrors,
                    WarningCount = fPack.TotalWarnings,
                });
                if (!fPack.ReadyForRelease) blockedPackKeys.Add($"{idx}:{vp.PackId}");

                var entriesObj = vp.Doc["entries"].AsObject();
                var fIds = new List<string>();
                if (entriesObj != null)
                {
                    foreach (var kv in entriesObj)
                    {
                        if (kv.Value != null && kv.Value.IsObject &&
                            string.Equals(kv.Value.Str("kind", string.Empty), "space_fit", StringComparison.Ordinal) &&
                            kv.Value["def"] != null && kv.Value["def"].IsObject)
                        {
                            fIds.Add(kv.Key);
                        }
                    }
                }
                fIds.Sort(StringComparer.Ordinal);

                for (int fi = 0; fi < fIds.Count; fi++)
                {
                    string fid = fIds[fi];
                    var def = entriesObj[fid]["def"];
                    var fitAudit = Analyze(def);
                    string rawLabel = def.Str("label", string.Empty).Trim();
                    string label = !string.IsNullOrEmpty(rawLabel) ? rawLabel : fid;
                    string unitId = def.Str("unit", string.Empty).Trim();

                    if (!fitIdOwners.TryGetValue(fid, out var owners))
                    {
                        owners = new List<string>();
                        fitIdOwners[fid] = owners;
                    }
                    owners.Add(vp.PackId);

                    var slotsArr = def["mounts"].AsArray();
                    int slotCount = slotsArr != null ? slotsArr.Count : 0;
                    int fitResolved = 0;
                    int fitUnresolved = 0;
                    int combinedSustainedDpm = 0;
                    var slotFindings = new List<StudioSpaceOrdnanceSuiteFinding>();

                    if (slotsArr != null)
                    {
                        for (int si = 0; si < slotsArr.Count; si++)
                        {
                            var slot = slotsArr[si];
                            string rawSlotId = slot != null && slot.IsObject ? slot.Str("id", string.Empty).Trim() : string.Empty;
                            string slotId = !string.IsNullOrEmpty(rawSlotId) ? rawSlotId : "slot";
                            string mountRef = slot != null && slot.IsObject ? slot.Str("mount", string.Empty).Trim() : string.Empty;
                            totalSlotCount++;

                            if (!hasMountCatalog) continue;

                            if (!mountDefById.TryGetValue(mountRef, out var mInfo))
                            {
                                fitUnresolved++;
                                unresolvedSlotCount++;
                                slotFindings.Add(new StudioSpaceOrdnanceSuiteFinding
                                {
                                    Severity = "error",
                                    Code = "UNKNOWN_MOUNT_REFERENCE",
                                    TargetId = fid,
                                    Message = $"Fit '{fid}' slot '{slotId}' references unknown space mount '{(!string.IsNullOrEmpty(mountRef) ? mountRef : "(empty)")}'.",
                                });
                                continue;
                            }

                            fitResolved++;
                            resolvedSlotCount++;
                            mountUsageCount[mountRef] = (mountUsageCount.TryGetValue(mountRef, out int uc) ? uc : 0) + 1;
                            combinedSustainedDpm += mInfo.sustainedDpm;

                            bool hasMag = slot != null && slot.IsObject && slot.ContainsKey("magazine") &&
                                          slot["magazine"].IsNumber &&
                                          slot["magazine"].AsDouble(0.0) > 0.0;
                            var modesArr = slot != null && slot.IsObject ? slot["modes"].AsArray() : null;
                            string modeStr = slot != null && slot.IsObject ? slot.Str("mode", string.Empty).Trim() : string.Empty;
                            bool hasModes = (modesArr != null && modesArr.Count > 0) || !string.IsNullOrEmpty(modeStr);

                            if (string.Equals(mInfo.familyKind, "laser", StringComparison.Ordinal))
                            {
                                if (hasMag)
                                {
                                    slotFindings.Add(new StudioSpaceOrdnanceSuiteFinding
                                    {
                                        Severity = "error",
                                        Code = "MOUNT_MODE_FAMILY_MISMATCH",
                                        TargetId = fid,
                                        Message = $"Fit '{fid}' slot '{slotId}' assigns an ammo magazine to laser mount '{mountRef}'.",
                                    });
                                }
                            }
                            else if (string.Equals(mInfo.familyKind, "tubes", StringComparison.Ordinal) ||
                                     string.Equals(mInfo.familyKind, "spinal", StringComparison.Ordinal) ||
                                     string.Equals(mInfo.familyKind, "point_defence", StringComparison.Ordinal))
                            {
                                if (hasModes)
                                {
                                    slotFindings.Add(new StudioSpaceOrdnanceSuiteFinding
                                    {
                                        Severity = "error",
                                        Code = "MOUNT_MODE_FAMILY_MISMATCH",
                                        TargetId = fid,
                                        Message = $"Fit '{fid}' slot '{slotId}' declares laser posture modes on '{mInfo.familyKind}' mount '{mountRef}'.",
                                    });
                                }
                                else if (!hasMag)
                                {
                                    slotFindings.Add(new StudioSpaceOrdnanceSuiteFinding
                                    {
                                        Severity = "error",
                                        Code = "MOUNT_MODE_FAMILY_MISMATCH",
                                        TargetId = fid,
                                        Message = $"Fit '{fid}' slot '{slotId}' omits a positive magazine for '{mInfo.familyKind}' mount '{mountRef}'.",
                                    });
                                }
                            }
                        }
                    }

                    if (slotFindings.Count > 0)
                    {
                        if (!crossFitFindingsByFit.TryGetValue(fid, out var prev))
                        {
                            prev = new List<StudioSpaceOrdnanceSuiteFinding>();
                            crossFitFindingsByFit[fid] = prev;
                        }
                        prev.AddRange(slotFindings);
                    }

                    rep.Fits.Add(new StudioSpaceFitOrdnanceRow
                    {
                        PackId = vp.PackId,
                        FitId = fid,
                        Label = label,
                        UnitId = unitId,
                        ScreenRating = fitAudit.ScreenRating,
                        ScreenCapacity = Round1AwaySpace(fitAudit.ScreenCapacity),
                        RcsBalanced = fitAudit.RcsBalanced,
                        MountCount = slotCount,
                        ResolvedMountCount = fitResolved,
                        UnresolvedMountCount = fitUnresolved,
                        CombinedSustainedDpm = combinedSustainedDpm,
                        FitReadinessScore = fitAudit.ReadinessScore,
                        PackReadinessScore = fPack.ReadinessScore,
                        PackReady = fPack.ReadyForRelease,
                    });
                }
            }

            foreach (var pk in distinctPackKeys)
            {
                if (!blockedPackKeys.Contains(pk)) readyPackKeys.Add(pk);
            }

            for (int i = 0; i < rep.Mounts.Count; i++)
            {
                rep.Mounts[i].FittedSlotCount = mountUsageCount.TryGetValue(rep.Mounts[i].MountId, out int cnt) ? cnt : 0;
            }

            // Sort weakest-first deterministically
            rep.Fits.Sort((a, b) =>
            {
                int c = b.UnresolvedMountCount.CompareTo(a.UnresolvedMountCount);
                if (c != 0) return c;
                c = (a.PackReady ? 1 : 0).CompareTo(b.PackReady ? 1 : 0);
                if (c != 0) return c;
                c = a.FitReadinessScore.CompareTo(b.FitReadinessScore);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.FitId, b.FitId);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            rep.Mounts.Sort((a, b) =>
            {
                int c = b.ErrorCount.CompareTo(a.ErrorCount);
                if (c != 0) return c;
                c = b.WarnCount.CompareTo(a.WarnCount);
                if (c != 0) return c;
                c = a.FittedSlotCount.CompareTo(b.FittedSlotCount);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.MountId, b.MountId);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            fitPackStatuses.Sort((a, b) =>
            {
                int c = a.ReadinessScore.CompareTo(b.ReadinessScore);
                return c != 0 ? c : string.CompareOrdinal(a.PackId, b.PackId);
            });
            mountPackStatuses.Sort((a, b) =>
            {
                int c = a.ReadinessScore.CompareTo(b.ReadinessScore);
                return c != 0 ? c : string.CompareOrdinal(a.PackId, b.PackId);
            });

            int totalPacks = distinctPackKeys.Count;
            int fitPackCount = fitPackStatuses.Count;
            int mountPackCount = mountPackStatuses.Count;
            int readyPackCount = readyPackKeys.Count;
            int blockedPackCount = totalPacks - readyPackCount;
            int totalFits = rep.Fits.Count;
            int warshipFitCount = 0;
            int haulerFitCount = 0;
            int unscreenedFitCount = 0;
            for (int i = 0; i < rep.Fits.Count; i++)
            {
                if (string.Equals(rep.Fits[i].ScreenRating, "warship", StringComparison.Ordinal)) warshipFitCount++;
                else if (string.Equals(rep.Fits[i].ScreenRating, "hauler", StringComparison.Ordinal)) haulerFitCount++;
                else unscreenedFitCount++;
            }
            int totalMounts = rep.Mounts.Count;
            int usedMountCount = 0;
            var familySet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rep.Mounts.Count; i++)
            {
                if (rep.Mounts[i].FittedSlotCount > 0) usedMountCount++;
                familySet.Add(rep.Mounts[i].FamilyKind);
            }
            int unusedMountCount = totalMounts - usedMountCount;

            for (int i = 0; i < CanonicalOrdnanceFamilies.Length; i++)
            {
                string fam = CanonicalOrdnanceFamilies[i];
                if (familySet.Contains(fam)) rep.CoveredFamilies.Add(fam);
                else rep.MissingFamilies.Add(fam);
            }

            if (totalFits == 0 && totalMounts == 0)
            {
                rep.Findings.Add(new StudioSpaceOrdnanceSuiteFinding
                {
                    Severity = "error",
                    Code = "EMPTY_SPACE_ORDNANCE_SUITE",
                    TargetId = "suite",
                    Message = "No valid space_fit or space_mount packs were supplied to audit.",
                });
            }
            else
            {
                for (int i = 0; i < fitPackStatuses.Count; i++)
                {
                    var fp = fitPackStatuses[i];
                    if (!fp.Ready)
                    {
                        rep.Findings.Add(new StudioSpaceOrdnanceSuiteFinding
                        {
                            Severity = "error",
                            Code = "SPACE_FIT_PACK_NOT_READY",
                            TargetId = fp.PackId,
                            Message = $"Space fit pack '{fp.PackId}' is not release-ready (Grade {fp.Grade} {fp.ReadinessScore}%, {fp.ErrorCount}e/{fp.WarningCount}w).",
                        });
                    }
                }
                for (int i = 0; i < mountPackStatuses.Count; i++)
                {
                    var mp = mountPackStatuses[i];
                    if (!mp.Ready)
                    {
                        rep.Findings.Add(new StudioSpaceOrdnanceSuiteFinding
                        {
                            Severity = "error",
                            Code = "SPACE_MOUNT_PACK_NOT_READY",
                            TargetId = mp.PackId,
                            Message = $"Space mount pack '{mp.PackId}' is not release-ready (Grade {mp.Grade} {mp.ReadinessScore}%, {mp.ErrorCount}e/{mp.WarningCount}w).",
                        });
                    }
                }

                var sortedFitIds = new List<string>(fitIdOwners.Keys);
                sortedFitIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedFitIds.Count; i++)
                {
                    string fid = sortedFitIds[i];
                    var owners = fitIdOwners[fid];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioSpaceOrdnanceSuiteFinding
                        {
                            Severity = "error",
                            Code = "DUPLICATE_SPACE_FIT_ID",
                            TargetId = fid,
                            Message = $"Duplicate space_fit '{fid}' declared across packs: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                var sortedMountIds = new List<string>(mountIdOwners.Keys);
                sortedMountIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedMountIds.Count; i++)
                {
                    string mid = sortedMountIds[i];
                    var owners = mountIdOwners[mid];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioSpaceOrdnanceSuiteFinding
                        {
                            Severity = "error",
                            Code = "DUPLICATE_SPACE_MOUNT_ID",
                            TargetId = mid,
                            Message = $"Duplicate space_mount '{mid}' declared across packs: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                var emittedFitCross = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < rep.Fits.Count; i++)
                {
                    string fid = rep.Fits[i].FitId;
                    if (!emittedFitCross.Add(fid)) continue;
                    if (crossFitFindingsByFit.TryGetValue(fid, out var cf))
                        rep.Findings.AddRange(cf);
                }

                if (totalFits > 0 && totalMounts == 0)
                {
                    rep.Findings.Add(new StudioSpaceOrdnanceSuiteFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_FIT_OR_MOUNT_HALF",
                        TargetId = "mounts",
                        Message = "Space fit packs were supplied without any space_mount catalog; stage mounts.json to cross-verify weapon slots.",
                    });
                }
                else if (totalMounts > 0 && totalFits == 0)
                {
                    rep.Findings.Add(new StudioSpaceOrdnanceSuiteFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_FIT_OR_MOUNT_HALF",
                        TargetId = "fits",
                        Message = "Space mount packs were supplied without any space_fit catalog; stage fits.json to verify hull adoption.",
                    });
                }

                if (totalMounts > 0)
                {
                    for (int i = 0; i < rep.MissingFamilies.Count; i++)
                    {
                        string mf = rep.MissingFamilies[i];
                        rep.Findings.Add(new StudioSpaceOrdnanceSuiteFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_SPACE_FAMILY",
                            TargetId = mf,
                            Message = $"Space mount catalog has zero '{mf}' entries across the 4 Doc 49 weapon families.",
                        });
                    }
                }

                if (totalFits > 0 && totalMounts > 0)
                {
                    var emittedUnused = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < rep.Mounts.Count; i++)
                    {
                        var mr = rep.Mounts[i];
                        if (mr.FittedSlotCount == 0 && emittedUnused.Add(mr.MountId))
                        {
                            rep.Findings.Add(new StudioSpaceOrdnanceSuiteFinding
                            {
                                Severity = "warning",
                                Code = "UNUSED_SPACE_MOUNT",
                                TargetId = mr.MountId,
                                Message = $"Space mount '{mr.MountId}' ({mr.FamilyKind}) is not fitted on any ship fit in the catalog.",
                            });
                        }
                    }
                }
            }

            int errorCount = 0;
            int warningCount = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (string.Equals(rep.Findings[i].Severity, "error", StringComparison.Ordinal)) errorCount++;
                else warningCount++;
            }

            int suiteScore = totalFits == 0 && totalMounts == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - errorCount * 15 - warningCount * 6));
            string grade = OrdnanceSuiteGradeForScore(suiteScore);

            rep.TotalPacks = totalPacks;
            rep.FitPackCount = fitPackCount;
            rep.MountPackCount = mountPackCount;
            rep.ReadyPackCount = readyPackCount;
            rep.BlockedPackCount = blockedPackCount;
            rep.TotalFits = totalFits;
            rep.WarshipFitCount = warshipFitCount;
            rep.HaulerFitCount = haulerFitCount;
            rep.UnscreenedFitCount = unscreenedFitCount;
            rep.TotalMounts = totalMounts;
            rep.UsedMountCount = usedMountCount;
            rep.UnusedMountCount = unusedMountCount;
            rep.TotalSlotCount = totalSlotCount;
            rep.ResolvedSlotCount = resolvedSlotCount;
            rep.UnresolvedSlotCount = unresolvedSlotCount;
            rep.ErrorCount = errorCount;
            rep.WarningCount = warningCount;
            rep.SuiteScore = suiteScore;
            rep.Grade = grade;
            rep.Summary = $"Space Ordnance Matrix Grade {grade} ({suiteScore}%) · {totalFits} fit(s) ({warshipFitCount} warship / {haulerFitCount} hauler) × {totalMounts} mount(s) ({rep.CoveredFamilies.Count}/4 families) · {resolvedSlotCount}/{totalSlotCount} slots linked · {errorCount}e/{warningCount}w";

            var md = new StringBuilder();
            md.Append("## Space Ship-Fit & Mount Cross-Pack Ordnance Matrix\n\n");
            md.Append($"- **Score:** Grade {grade} ({suiteScore}%) — {errorCount} error(s), {warningCount} warning(s)\n");
            md.Append($"- **Packs:** {totalPacks} pack(s) ({readyPackCount}/{totalPacks} release-ready · {fitPackCount} fit pack(s) / {mountPackCount} mount pack(s))\n");
            md.Append($"- **Ship Fits:** {totalFits} fit(s) ({warshipFitCount} warship / {haulerFitCount} hauler / {unscreenedFitCount} unscreened) · {resolvedSlotCount}/{totalSlotCount} mount slot(s) linked ({unresolvedSlotCount} unresolved)\n");
            md.Append($"- **Space Mounts:** {totalMounts} mount(s) ({usedMountCount} fitted / {unusedMountCount} unused) · Families {rep.CoveredFamilies.Count}/4 ({(rep.CoveredFamilies.Count > 0 ? string.Join(", ", rep.CoveredFamilies) : "none")})");

            if (rep.Fits.Count > 0)
            {
                md.Append("\n\n### Ship Fits (Weakest First)\n\n");
                md.Append("| Fit | Hull | Screen | Slots Linked | Sustained dmg/min | Fit Score |\n");
                md.Append("| :--- | :--- | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rep.Fits.Count; i++)
                {
                    var fr = rep.Fits[i];
                    string capStr = fr.ScreenCapacity.ToString("0.0", CultureInfo.InvariantCulture);
                    md.Append($"\n| `{fr.FitId}` ({fr.Label}) | `{(!string.IsNullOrEmpty(fr.UnitId) ? fr.UnitId : "-")}` | {fr.ScreenRating} ({capStr}) | {fr.ResolvedMountCount}/{fr.MountCount} | {fr.CombinedSustainedDpm} | {fr.FitReadinessScore}% |");
                }
            }

            if (rep.Mounts.Count > 0)
            {
                md.Append("\n\n### Space Mounts & Hull Adoption\n\n");
                md.Append("| Mount | Family | Sustained dmg/min | Max Range | Fitted Slots | Pack Score |\n");
                md.Append("| :--- | :---: | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rep.Mounts.Count; i++)
                {
                    var mr = rep.Mounts[i];
                    string rngStr = mr.MaxRangeKm.ToString("0.0", CultureInfo.InvariantCulture);
                    md.Append($"\n| `{mr.MountId}` ({mr.Label}) | {mr.FamilyKind} | {mr.SustainedDpm} | {rngStr} km | {mr.FittedSlotCount} | {mr.PackReadinessScore}% |");
                }
            }

            if (rep.Findings.Count > 0)
            {
                md.Append("\n\n### Findings\n");
                for (int i = 0; i < rep.Findings.Count; i++)
                {
                    var f = rep.Findings[i];
                    md.Append($"\n- **[{f.Severity.ToUpperInvariant()} / {f.Code}]** {f.Message}");
                }
            }

            rep.MarkdownReport = md.ToString();
            return rep;
        }
    }
}
