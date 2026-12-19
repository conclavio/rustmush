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
    }
}
