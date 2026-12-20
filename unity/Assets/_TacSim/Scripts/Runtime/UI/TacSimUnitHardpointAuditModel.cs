// Unity Content Studio Unit Hardpoint Thermal Budget, Weapon-Sensor Envelope
// & Manifest Requires Auditor — parity with web/src/lib/content/unit-hardpoint-audit.ts (PR 41).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioHardpointFinding
    {
        public string Severity = "warning";
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioUnitHardpointAuditReport
    {
        public int WeaponCount;
        public int SensorCount;
        public bool HasPrimarySight;
        public bool HasEcm;
        public bool HasEccm;
        public bool HasPowerPlant;
        public bool HasCore;
        public double TotalHeatPerS;
        public double SalvoHeat;
        public double HeatMax;
        public double HeatDissipationPerS;
        public double NetHeatPerS;
        public int SustainableDutyPct = 100;
        public int? SecondsToOverheat;
        public bool ThermallySustainable = true;
        public int MaxWeaponRangeM;
        public int MaxSightRangeM;
        public int BlindFireMarginM;
        public readonly List<string> ExpectedRequires = new List<string>();
        public readonly List<string> MissingRequires = new List<string>();
        public readonly List<string> UnusedRequires = new List<string>();
        public readonly List<StudioHardpointFinding> Findings = new List<StudioHardpointFinding>();
        public int ErrorCount;
        public int WarningCount;
        public int ReadinessScore = 100;
    }

    public static class TacSimUnitHardpointAuditModel
    {
        private readonly struct WeaponSpec
        {
            public readonly string PackId;
            public readonly double CycleMs;
            public readonly double HeatPerShot;
            public readonly int MaxRangeM;

            public WeaponSpec(string packId, double cycleMs, double heatPerShot, int maxRangeM)
            {
                PackId = packId;
                CycleMs = cycleMs;
                HeatPerShot = heatPerShot;
                MaxRangeM = maxRangeM;
            }
        }

        private readonly struct SensorSpec
        {
            public readonly string PackId;
            public readonly int SightRangeM;
            public readonly bool PrimarySight;

            public SensorSpec(string packId, int sightRangeM, bool primarySight)
            {
                PackId = packId;
                SightRangeM = sightRangeM;
                PrimarySight = primarySight;
            }
        }

        private static readonly Dictionary<string, WeaponSpec> Weapons = new Dictionary<string, WeaponSpec>(StringComparer.Ordinal)
        {
            { "tacsim.weapon.cannon_105", new WeaponSpec("tacsim.pack.cannon_105", 15000.0, 0.0, 3000) },
            { "tacsim.weapon.mg_coax", new WeaponSpec("tacsim.pack.mg_coax", 5000.0, 0.0, 1200) },
            { "tacsim.weapon.laser_mk1", new WeaponSpec("tacsim.pack.laser_mk1", 5000.0, 20.0, 2400) },
            { "tacsim.weapon.autocannon_30", new WeaponSpec("tacsim.pack.autocannon_30", 10000.0, 0.0, 2000) },
            { "tacsim.weapon.missile_lr", new WeaponSpec("tacsim.pack.missile_lr", 30000.0, 0.0, 3000) },
        };

        private static readonly Dictionary<string, SensorSpec> Sensors = new Dictionary<string, SensorSpec>(StringComparer.Ordinal)
        {
            { "tacsim.sensor.visual_mk1", new SensorSpec("tacsim.pack.visual_mk1", 600, true) },
            { "tacsim.sensor.thermal_mk1", new SensorSpec("tacsim.pack.thermal_mk1", 450, true) },
            { "tacsim.sensor.ecm_mk1", new SensorSpec("tacsim.pack.ecm_mk1", 0, false) },
            { "tacsim.sensor.eccm_mk1", new SensorSpec("tacsim.pack.eccm_mk1", 0, false) },
        };

        private static JsonNode FindUnitDef(JsonNode doc)
        {
            var entries = doc != null && doc.IsObject ? doc["entries"].AsObject() : null;
            if (entries == null) return null;
            foreach (var kv in entries)
            {
                if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "unit")
                    return kv.Value["def"];
            }
            return null;
        }

        public static StudioUnitHardpointAuditReport Analyze(JsonNode doc)
        {
            var rep = new StudioUnitHardpointAuditReport();
            var def = FindUnitDef(doc);
            if (def == null || !def.IsObject) return rep;

            string unitClass = def.Str("class", string.Empty);
            bool isShip = unitClass == "hauler" || unitClass == "capital" || (def["logistics"].IsObject && def["logistics"]["drive"].IsObject);

            var sections = new HashSet<string>(StringComparer.Ordinal);
            var secArr = def["sections"].AsArray();
            if (secArr != null)
            {
                for (int i = 0; i < secArr.Count; i++)
                {
                    string sid = secArr[i].Str("id", string.Empty);
                    if (!string.IsNullOrEmpty(sid)) sections.Add(sid);
                }
            }

            rep.HeatMax = def.Double("heat_max", 0.0);
            rep.HeatDissipationPerS = def.Double("heat_dissipation_per_s", 0.0);

            var expected = new HashSet<string>(StringComparer.Ordinal);
            var seenCompIds = new HashSet<string>(StringComparer.Ordinal);
            var comps = def["components"].AsArray();
            int compCount = comps != null ? comps.Count : 0;
            for (int i = 0; i < compCount; i++)
            {
                var c = comps[i];
                if (!c.IsObject) continue;
                string rawSlotId = c.Str("id", string.Empty).Trim();
                string slotId = string.IsNullOrEmpty(rawSlotId) ? $"slot_{i}" : rawSlotId;
                string sec = c.Str("section", string.Empty);
                if (!string.IsNullOrEmpty(rawSlotId) && !seenCompIds.Add(rawSlotId))
                    AddFinding(rep, "error", "DUPLICATE_COMPONENT_ID", $"Component id '{rawSlotId}' is declared more than once.");
                if (sections.Count > 0 && !sections.Contains(sec))
                    AddFinding(rep, "error", "ORPHAN_COMPONENT_SECTION", $"Component '{slotId}' is mounted in unknown section '{sec}'.");

                var role = c["role"];
                if (!role.IsObject) continue;
                string kind = role.Str("kind", string.Empty);
                if (kind == "weapon")
                {
                    rep.WeaponCount++;
                    string wRef = role.Str("weapon", string.Empty).Trim();
                    if (string.IsNullOrEmpty(wRef))
                        AddFinding(rep, "error", "EMPTY_COMPONENT_REF", $"Weapon component '{slotId}' is missing a weapon reference id.");
                    if (Weapons.TryGetValue(wRef, out WeaponSpec ws))
                    {
                        expected.Add(ws.PackId);
                        if (ws.CycleMs > 0.0)
                            rep.TotalHeatPerS = Math.Round(rep.TotalHeatPerS + (ws.HeatPerShot * 1000.0) / ws.CycleMs, 2, MidpointRounding.AwayFromZero);
                        rep.SalvoHeat += ws.HeatPerShot;
                        if (ws.MaxRangeM > rep.MaxWeaponRangeM) rep.MaxWeaponRangeM = ws.MaxRangeM;
                    }
                }
                else if (kind == "sensor" || kind == "ecm" || kind == "eccm")
                {
                    rep.SensorCount++;
                    string sRef = role.Str("sensor", string.Empty).Trim();
                    if (string.IsNullOrEmpty(sRef))
                        AddFinding(rep, "error", "EMPTY_COMPONENT_REF", $"Sensor component '{slotId}' is missing a sensor reference id.");
                    if (Sensors.TryGetValue(sRef, out SensorSpec ss))
                    {
                        expected.Add(ss.PackId);
                        if (kind == "sensor" && ss.PrimarySight)
                        {
                            rep.HasPrimarySight = true;
                            if (ss.SightRangeM > rep.MaxSightRangeM) rep.MaxSightRangeM = ss.SightRangeM;
                        }
                    }
                    if (kind == "ecm" || sRef == "tacsim.sensor.ecm_mk1") rep.HasEcm = true;
                    if (kind == "eccm" || sRef == "tacsim.sensor.eccm_mk1") rep.HasEccm = true;
                }
                else if (kind == "power")
                {
                    rep.HasPowerPlant = true;
                    string pRef = role.Str("plant", string.Empty).Trim();
                    if (string.IsNullOrEmpty(pRef))
                        AddFinding(rep, "error", "EMPTY_COMPONENT_REF", $"Power component '{slotId}' is missing a plant reference id.");
                    if (pRef.StartsWith("tacsim.plant.", StringComparison.Ordinal))
                        expected.Add("tacsim.pack.plants");
                }
                else if (kind == "core")
                {
                    rep.HasCore = true;
                    string cRef = role.Str("core", string.Empty).Trim();
                    if (string.IsNullOrEmpty(cRef))
                        AddFinding(rep, "error", "EMPTY_COMPONENT_REF", $"Core component '{slotId}' is missing a core reference id.");
                    if (cRef.StartsWith("tacsim.core.", StringComparison.Ordinal))
                        expected.Add("tacsim.pack.cores");
                }
            }

            var declared = new HashSet<string>(StringComparer.Ordinal);
            var reqArr = doc["manifest"].IsObject ? doc["manifest"]["requires"].AsArray() : null;
            if (reqArr != null)
            {
                for (int i = 0; i < reqArr.Count; i++)
                {
                    string pid = reqArr[i].Str("id", string.Empty);
                    if (!string.IsNullOrEmpty(pid)) declared.Add(pid);
                }
            }

            var managedPacks = new HashSet<string>(StringComparer.Ordinal)
            {
                "tacsim.pack.cores",
                "tacsim.pack.plants",
            };
            foreach (var ws in Weapons.Values) managedPacks.Add(ws.PackId);
            foreach (var ss in Sensors.Values) managedPacks.Add(ss.PackId);

            var expectedSorted = new List<string>(expected);
            expectedSorted.Sort(StringComparer.Ordinal);
            for (int i = 0; i < expectedSorted.Count; i++)
            {
                rep.ExpectedRequires.Add(expectedSorted[i]);
                if (!declared.Contains(expectedSorted[i]))
                    rep.MissingRequires.Add(expectedSorted[i]);
            }

            foreach (var pid in declared)
            {
                if (managedPacks.Contains(pid) && !expected.Contains(pid))
                    rep.UnusedRequires.Add(pid);
            }
            rep.UnusedRequires.Sort(StringComparer.Ordinal);

            if (rep.MissingRequires.Count > 0)
                AddFinding(rep, "error", "MISSING_MANIFEST_REQUIRES", $"manifest.requires missing: {string.Join(", ", rep.MissingRequires)}.");
            if (rep.UnusedRequires.Count > 0)
                AddFinding(rep, "warning", "UNUSED_MANIFEST_REQUIRES", $"manifest.requires retains unmounted component pack(s): {string.Join(", ", rep.UnusedRequires)}.");

            rep.NetHeatPerS = Math.Round(rep.TotalHeatPerS - rep.HeatDissipationPerS, 2, MidpointRounding.AwayFromZero);
            rep.ThermallySustainable = rep.TotalHeatPerS <= 0.0 || rep.NetHeatPerS <= 0.0;
            rep.SustainableDutyPct = rep.TotalHeatPerS <= 0.0 || rep.HeatDissipationPerS >= rep.TotalHeatPerS
                ? 100
                : Math.Max(0, (int)Math.Round((rep.HeatDissipationPerS / rep.TotalHeatPerS) * 100.0, MidpointRounding.AwayFromZero));
            if (rep.TotalHeatPerS > 0.0 && rep.NetHeatPerS > 0.0)
                rep.SecondsToOverheat = rep.HeatMax <= 0.0 ? 0 : (int)Math.Round(rep.HeatMax / rep.NetHeatPerS, MidpointRounding.AwayFromZero);

            if (rep.TotalHeatPerS > 0.0 && (rep.HeatMax <= 0.0 || rep.HeatDissipationPerS <= 0.0))
                AddFinding(rep, "error", "MISSING_THERMAL_SINK", "Mounted energy weapons generate heat without a configured thermal sink.");
            else if (rep.TotalHeatPerS > 0.0 && (rep.SalvoHeat > rep.HeatMax || rep.SustainableDutyPct < 50))
                AddFinding(rep, "warning", "THERMAL_LOCKOUT_RISK", "Low thermal duty cycle risks rapid weapon lockout.");

            if (rep.WeaponCount > 0 && !isShip && !rep.HasPrimarySight)
                AddFinding(rep, "warning", "MISSING_PRIMARY_SIGHT", "Armed ground unit lacks a primary sight.");
            if (!rep.HasPowerPlant && compCount > 0)
                AddFinding(rep, "warning", "MISSING_POWER_PLANT", "Unit has components without a power plant.");

            rep.BlindFireMarginM = Math.Max(0, rep.MaxWeaponRangeM - rep.MaxSightRangeM);
            rep.ReadinessScore = Math.Max(0, 100 - rep.ErrorCount * 20 - rep.WarningCount * 8);
            return rep;
        }

        public static JsonNode SyncManifestRequires(JsonNode doc, out int addedCount)
        {
            return SyncManifestRequires(doc, out addedCount, out _);
        }

        public static JsonNode SyncManifestRequires(JsonNode doc, out int addedCount, out int removedCount)
        {
            addedCount = 0;
            removedCount = 0;
            var rep = Analyze(doc);
            if ((rep.MissingRequires.Count == 0 && rep.UnusedRequires.Count == 0) || doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!next["manifest"].IsObject) next["manifest"] = JsonNode.NewObject();
            var unusedSet = new HashSet<string>(rep.UnusedRequires, StringComparer.Ordinal);
            var existing = next["manifest"]["requires"].AsArray();
            var filtered = JsonNode.NewArray();
            if (existing != null)
            {
                for (int i = 0; i < existing.Count; i++)
                {
                    string id = existing[i].IsObject ? existing[i].Str("id", string.Empty) : string.Empty;
                    if (!string.IsNullOrEmpty(id) && unusedSet.Contains(id))
                    {
                        removedCount++;
                        continue;
                    }
                    filtered.Add(existing[i]);
                }
            }
            for (int i = 0; i < rep.MissingRequires.Count; i++)
            {
                var item = JsonNode.NewObject();
                item["id"] = JsonNode.FromString(rep.MissingRequires[i]);
                item["version"] = JsonNode.FromLong(1L);
                filtered.Add(item);
                addedCount++;
            }
            next["manifest"]["requires"] = filtered;
            return next;
        }

        public static JsonNode AutoTuneThermalSink(JsonNode doc, out long heatMax, out long dissipationPerS)
        {
            var rep = Analyze(doc);
            heatMax = Math.Max(60L, (long)Math.Round(rep.SalvoHeat * 3.0, MidpointRounding.AwayFromZero));
            dissipationPerS = Math.Max(3L, (long)Math.Ceiling(rep.TotalHeatPerS * 0.75));
            if (doc == null || !doc.IsObject) return doc;
            var existingDef = FindUnitDef(doc);
            if (existingDef == null || !existingDef.IsObject) return doc;
            bool maxMatches = (existingDef["heat_max"].Kind == JsonKind.Int || existingDef["heat_max"].Kind == JsonKind.Float)
                && existingDef.Long("heat_max", -1L) == heatMax;
            bool dissMatches = (existingDef["heat_dissipation_per_s"].Kind == JsonKind.Int || existingDef["heat_dissipation_per_s"].Kind == JsonKind.Float)
                && existingDef.Long("heat_dissipation_per_s", -1L) == dissipationPerS;
            if (maxMatches && dissMatches) return doc;
            var next = doc.Clone();
            var def = FindUnitDef(next);
            if (def != null && def.IsObject)
            {
                def["heat_max"] = JsonNode.FromLong(heatMax);
                def["heat_dissipation_per_s"] = JsonNode.FromLong(dissipationPerS);
            }
            return next;
        }

        private static void AddFinding(StudioUnitHardpointAuditReport rep, string sev, string code, string msg)
        {
            rep.Findings.Add(new StudioHardpointFinding { Severity = sev, Code = code, Message = msg });
            if (sev == "error") rep.ErrorCount++;
            else rep.WarningCount++;
        }

        public sealed class StudioUnitLoadoutReadinessReport
        {
            public StudioUnitHardpointAuditReport Audit = new StudioUnitHardpointAuditReport();
            public bool IsShip;
            public int ComponentCount;
            public int DuplicateIdCount;
            public int OrphanSectionCount;
            public int EmptyRefCount;
            public double SensorSightCoveragePct = 100.0;
            public double SustainedThermalMarginPerS;
            public long RecommendedHeatMax;
            public long RecommendedDissipationPerS;
            public string EwProtectionTier = "unprotected";
            public int LoadoutReadinessScore = 100;
            public string LoadoutReadinessGrade = "A";
            public bool NeedsHealing;
        }

        public sealed class StudioUnitHardpointLoadoutHealResult
        {
            public bool Healed;
            public int IdsFixed;
            public int SectionsRebound;
            public int EmptyRefsFixed;
            public int EssentialsAdded;
            public bool ThermalSinkTuned;
            public int RequiresAdded;
            public int RequiresRemoved;
            public int TotalFixes;
            public int ScoreBefore = 100;
            public int ScoreAfter = 100;
            public string Summary = string.Empty;
        }

        public static StudioUnitLoadoutReadinessReport AnalyzeLoadoutReadiness(JsonNode doc)
        {
            var audit = Analyze(doc);
            var rep = new StudioUnitLoadoutReadinessReport { Audit = audit };
            var def = FindUnitDef(doc);
            if (def != null && def.IsObject)
            {
                string unitClass = def.Str("class", string.Empty);
                rep.IsShip = unitClass == "hauler" || unitClass == "capital" || (def["logistics"].IsObject && def["logistics"]["drive"].IsObject);
                var comps = def["components"].AsArray();
                rep.ComponentCount = comps != null ? comps.Count : 0;
            }

            bool hasThermalError = false;
            bool hasThermalWarn = false;
            bool missingPrimarySight = false;
            bool missingPowerPlant = false;
            for (int i = 0; i < audit.Findings.Count; i++)
            {
                string code = audit.Findings[i].Code;
                if (code == "DUPLICATE_COMPONENT_ID") rep.DuplicateIdCount++;
                else if (code == "ORPHAN_COMPONENT_SECTION") rep.OrphanSectionCount++;
                else if (code == "EMPTY_COMPONENT_REF") rep.EmptyRefCount++;
                else if (code == "MISSING_THERMAL_SINK") hasThermalError = true;
                else if (code == "THERMAL_LOCKOUT_RISK") hasThermalWarn = true;
                else if (code == "MISSING_PRIMARY_SIGHT") missingPrimarySight = true;
                else if (code == "MISSING_POWER_PLANT") missingPowerPlant = true;
            }

            rep.SensorSightCoveragePct = audit.MaxWeaponRangeM > 0
                ? Math.Min(100.0, Math.Round((audit.MaxSightRangeM / (double)audit.MaxWeaponRangeM) * 100.0, 1, MidpointRounding.AwayFromZero))
                : 100.0;
            rep.SustainedThermalMarginPerS = Math.Round(audit.HeatDissipationPerS - audit.TotalHeatPerS, 2, MidpointRounding.AwayFromZero);
            rep.RecommendedHeatMax = audit.TotalHeatPerS > 0.0
                ? Math.Max(60L, (long)Math.Round(audit.SalvoHeat * 3.0, MidpointRounding.AwayFromZero))
                : 0L;
            rep.RecommendedDissipationPerS = audit.TotalHeatPerS > 0.0
                ? Math.Max(3L, (long)Math.Ceiling(audit.TotalHeatPerS))
                : 0L;
            rep.EwProtectionTier = audit.HasEcm && audit.HasEccm
                ? "dual_ew"
                : audit.HasEcm
                    ? "ecm_only"
                    : audit.HasEccm
                        ? "eccm_only"
                        : "unprotected";

            int penalty = 0;
            penalty += Math.Min(35, rep.DuplicateIdCount * 15 + rep.OrphanSectionCount * 15 + rep.EmptyRefCount * 15);
            penalty += Math.Min(20, audit.MissingRequires.Count * 10 + audit.UnusedRequires.Count * 4);
            penalty += hasThermalError ? 20 : (hasThermalWarn ? 10 : 0);
            if (missingPrimarySight) penalty += 12;
            if (missingPowerPlant) penalty += 10;

            rep.LoadoutReadinessScore = Math.Max(0, Math.Min(100, 100 - penalty));
            rep.LoadoutReadinessGrade = rep.LoadoutReadinessScore >= 90
                ? "A"
                : rep.LoadoutReadinessScore >= 75
                    ? "B"
                    : rep.LoadoutReadinessScore >= 60
                        ? "C"
                        : rep.LoadoutReadinessScore >= 40
                            ? "D"
                            : "F";
            rep.NeedsHealing = audit.ErrorCount > 0 || audit.WarningCount > 0;
            return rep;
        }

        public static JsonNode HealLoadout(JsonNode doc, out StudioUnitHardpointLoadoutHealResult result)
        {
            var before = AnalyzeLoadoutReadiness(doc);
            result = new StudioUnitHardpointLoadoutHealResult
            {
                ScoreBefore = before.LoadoutReadinessScore,
                ScoreAfter = before.LoadoutReadinessScore,
                Summary = "Unit hardpoints, thermal sink, and manifest requires are already optimal.",
            };
            if (!before.NeedsHealing || doc == null || !doc.IsObject) return doc;

            var next = doc.Clone();
            var def = FindUnitDef(next);
            if (def == null || !def.IsObject) return doc;

            var sectionOrder = new List<string>();
            var sectionIds = new HashSet<string>(StringComparer.Ordinal);
            var secArr = def["sections"].AsArray();
            if (secArr != null)
            {
                for (int i = 0; i < secArr.Count; i++)
                {
                    string sid = secArr[i].Str("id", string.Empty);
                    if (!string.IsNullOrEmpty(sid) && sectionIds.Add(sid)) sectionOrder.Add(sid);
                }
            }

            string primarySection = string.Empty;
            string[] prefs = { "hull", "torso", "center_torso", "chassis" };
            for (int i = 0; i < prefs.Length; i++)
                if (sectionIds.Contains(prefs[i])) { primarySection = prefs[i]; break; }
            if (string.IsNullOrEmpty(primarySection))
                primarySection = sectionOrder.Count > 0 ? sectionOrder[0] : "hull";
            string mountSection = sectionIds.Contains("turret") ? "turret" : primarySection;

            if (!def["components"].IsArray) def["components"] = JsonNode.NewArray();
            var comps = def["components"].AsArray();

            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            string AllocUniqueId(string baseId)
            {
                string clean = string.IsNullOrWhiteSpace(baseId) ? "slot" : baseId.Trim();
                if (usedIds.Add(clean)) return clean;
                int idx = 2;
                while (usedIds.Contains(clean + "_" + idx)) idx++;
                string u = clean + "_" + idx;
                usedIds.Add(u);
                return u;
            }

            for (int i = 0; i < comps.Count; i++)
            {
                var c = comps[i];
                if (!c.IsObject) continue;
                string rawId = c.Str("id", string.Empty).Trim();
                string uniqueId = AllocUniqueId(string.IsNullOrEmpty(rawId) ? $"slot_{i + 1}" : rawId);
                if (!string.Equals(uniqueId, rawId, StringComparison.Ordinal))
                {
                    c["id"] = JsonNode.FromString(uniqueId);
                    result.IdsFixed++;
                }

                var role = c["role"];
                string kind = role.IsObject ? role.Str("kind", string.Empty) : string.Empty;
                string sec = c.Str("section", string.Empty);
                if (sectionIds.Count > 0 && !sectionIds.Contains(sec))
                {
                    c["section"] = JsonNode.FromString(kind == "weapon" || kind == "sensor" ? mountSection : primarySection);
                    result.SectionsRebound++;
                }

                if (role.IsObject)
                {
                    if (kind == "weapon" && string.IsNullOrWhiteSpace(role.Str("weapon", string.Empty)))
                    {
                        role["weapon"] = JsonNode.FromString("tacsim.weapon.cannon_105");
                        result.EmptyRefsFixed++;
                    }
                    else if (kind == "sensor" && string.IsNullOrWhiteSpace(role.Str("sensor", string.Empty)))
                    {
                        role["sensor"] = JsonNode.FromString("tacsim.sensor.visual_mk1");
                        result.EmptyRefsFixed++;
                    }
                    else if (kind == "ecm" && string.IsNullOrWhiteSpace(role.Str("sensor", string.Empty)))
                    {
                        role["sensor"] = JsonNode.FromString("tacsim.sensor.ecm_mk1");
                        result.EmptyRefsFixed++;
                    }
                    else if (kind == "eccm" && string.IsNullOrWhiteSpace(role.Str("sensor", string.Empty)))
                    {
                        role["sensor"] = JsonNode.FromString("tacsim.sensor.eccm_mk1");
                        result.EmptyRefsFixed++;
                    }
                    else if (kind == "power" && string.IsNullOrWhiteSpace(role.Str("plant", string.Empty)))
                    {
                        role["plant"] = JsonNode.FromString("tacsim.plant.vehicle_mk1");
                        result.EmptyRefsFixed++;
                    }
                    else if (kind == "core" && string.IsNullOrWhiteSpace(role.Str("core", string.Empty)))
                    {
                        role["core"] = JsonNode.FromString("tacsim.core.line");
                        result.EmptyRefsFixed++;
                    }
                }
            }

            // Step 4: Install missing essential primary sight & power plant
            var midAudit = Analyze(next);
            if (midAudit.WeaponCount > 0 && !before.IsShip && !midAudit.HasPrimarySight)
            {
                var sightObj = JsonNode.NewObject();
                sightObj["id"] = JsonNode.FromString(AllocUniqueId("sight_vis"));
                sightObj["section"] = JsonNode.FromString(mountSection);
                var sRole = JsonNode.NewObject();
                sRole["kind"] = JsonNode.FromString("sensor");
                sRole["sensor"] = JsonNode.FromString("tacsim.sensor.visual_mk1");
                sightObj["role"] = sRole;
                def["components"].Add(sightObj);
                result.EssentialsAdded++;
            }
            if (def["components"].Count > 0 && !midAudit.HasPowerPlant)
            {
                var pwrObj = JsonNode.NewObject();
                pwrObj["id"] = JsonNode.FromString(AllocUniqueId("power_plant"));
                pwrObj["section"] = JsonNode.FromString(primarySection);
                var pRole = JsonNode.NewObject();
                pRole["kind"] = JsonNode.FromString("power");
                pRole["plant"] = JsonNode.FromString("tacsim.plant.vehicle_mk1");
                pwrObj["role"] = pRole;
                def["components"].Add(pwrObj);
                result.EssentialsAdded++;
            }

            // Step 5: Size thermal sink for 100% sustained fire when thermal risk/missing sink exists
            var preThermal = AnalyzeLoadoutReadiness(next);
            bool thermalIssue = preThermal.Audit.Findings.Exists(
                f => f.Code == "MISSING_THERMAL_SINK" || f.Code == "THERMAL_LOCKOUT_RISK");
            if (thermalIssue && preThermal.Audit.TotalHeatPerS > 0.0)
            {
                double curMax = preThermal.Audit.HeatMax;
                double curDiss = preThermal.Audit.HeatDissipationPerS;
                long nextMax = (long)Math.Max(curMax, preThermal.RecommendedHeatMax);
                long nextDiss = (long)Math.Max(curDiss, preThermal.RecommendedDissipationPerS);
                if (Math.Abs(nextMax - curMax) > 1e-6 || Math.Abs(nextDiss - curDiss) > 1e-6)
                {
                    def["heat_max"] = JsonNode.FromLong(nextMax);
                    def["heat_dissipation_per_s"] = JsonNode.FromLong(nextDiss);
                    result.ThermalSinkTuned = true;
                }
            }

            // Step 6: Sync manifest.requires
            var finalDoc = SyncManifestRequires(next, out int reqAdded, out int reqRemoved);
            result.RequiresAdded = reqAdded;
            result.RequiresRemoved = reqRemoved;

            result.TotalFixes =
                result.IdsFixed +
                result.SectionsRebound +
                result.EmptyRefsFixed +
                result.EssentialsAdded +
                (result.ThermalSinkTuned ? 1 : 0) +
                result.RequiresAdded +
                result.RequiresRemoved;
            result.Healed = result.TotalFixes > 0;
            if (!result.Healed) return doc;

            var after = AnalyzeLoadoutReadiness(finalDoc);
            result.ScoreAfter = after.LoadoutReadinessScore;
            result.Summary = $"Healed unit hardpoint loadout ({result.TotalFixes} fix(es): ids {result.IdsFixed}, sections {result.SectionsRebound}, refs {result.EmptyRefsFixed}, essentials +{result.EssentialsAdded}, thermal {(result.ThermalSinkTuned ? "tuned" : "ok")}, requires +{result.RequiresAdded}/-{result.RequiresRemoved}; score {result.ScoreBefore}% -> {result.ScoreAfter}%).";
            return finalDoc;
        }
    }
}
