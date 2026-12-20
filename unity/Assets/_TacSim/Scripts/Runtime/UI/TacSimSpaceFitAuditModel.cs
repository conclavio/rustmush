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
    }
}
