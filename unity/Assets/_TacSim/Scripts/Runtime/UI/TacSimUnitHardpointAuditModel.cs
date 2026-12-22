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

        /// <summary>The loader has no default for any field of a power role (ComponentRole::Power in definitions/unit.rs).</summary>
        private static bool IsWholePowerRole(JsonNode role)
        {
            var states = role["states"].AsArray();
            string initial = role.Str("initial", null);
            return !string.IsNullOrWhiteSpace(role.Str("capability", string.Empty)) &&
                initial != null && states != null &&
                states.Exists(s => string.Equals(s.AsString(), initial, StringComparison.Ordinal));
        }

        /// <summary>The shipped plant for a unit of this class.</summary>
        private static string PlantForClass(string unitClass)
        {
            string size;
            switch (unitClass)
            {
                case "hauler":
                case "capital":
                case "station":
                case "walker":
                    size = unitClass;
                    break;
                case "drone":
                    size = "light";
                    break;
                default:
                    size = "vehicle";
                    break;
            }
            return "tacsim.plant." + size + "_mk1";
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
                    if (!IsWholePowerRole(role))
                        AddFinding(rep, "error", "INCOMPLETE_POWER_ROLE", $"Power component '{slotId}' needs a capability, its states, and an initial state that is one of them.");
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

        /// <summary>
        /// Raise heat_max and heat_dissipation_per_s to suit the mounted energy weapons. A rack that makes no
        /// heat leaves the unit alone, and an authored figure is never lowered.
        /// </summary>
        public static JsonNode AutoTuneThermalSink(JsonNode doc, out long heatMax, out long dissipationPerS)
        {
            var rep = Analyze(doc);
            heatMax = (long)rep.HeatMax;
            dissipationPerS = (long)rep.HeatDissipationPerS;
            if (rep.TotalHeatPerS <= 0.0) return doc;
            heatMax = Math.Max(heatMax, Math.Max(60L, (long)Math.Round(rep.SalvoHeat * 3.0, MidpointRounding.AwayFromZero)));
            dissipationPerS = Math.Max(dissipationPerS, Math.Max(3L, (long)Math.Ceiling(rep.TotalHeatPerS * 0.75)));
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
            public bool ThermalSinkTuned;
            public int RequiresAdded;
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
                else if (code == "EMPTY_COMPONENT_REF" || code == "INCOMPLETE_POWER_ROLE") rep.EmptyRefCount++;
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
            rep.NeedsHealing = audit.ErrorCount > 0;
            return rep;
        }

        /// <summary>
        /// Mend the rack faults that the loader refuses (Q-53-21): repeated component ids, unknown sections,
        /// empty references, a power role with fields missing, and a heat gun with no heat pair. It also adds
        /// the pack pins that Check would add. It mounts nothing and tunes nothing: a unit with no sight or no
        /// plant is legal.
        /// </summary>
        public static JsonNode HealLoadout(JsonNode doc, out StudioUnitHardpointLoadoutHealResult result)
        {
            var before = AnalyzeLoadoutReadiness(doc);
            result = new StudioUnitHardpointLoadoutHealResult
            {
                ScoreBefore = before.LoadoutReadinessScore,
                ScoreAfter = before.LoadoutReadinessScore,
                Summary = "Nothing in this unit's rack needs mending.",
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
                    else if (kind == "power")
                    {
                        string plant = role.Str("plant", string.Empty);
                        bool hasPlant = !string.IsNullOrWhiteSpace(plant);
                        bool whole = IsWholePowerRole(role);
                        if (hasPlant && whole) continue;
                        if (!hasPlant) plant = PlantForClass(TacSimUnitDesignerModel.UnitClassOf(def));
                        if (whole) role["plant"] = JsonNode.FromString(plant);
                        else
                        {
                            foreach (var kv in TacSimUnitDesignerModel.PowerRole(plant).AsObject())
                                role[kv.Key] = kv.Value;
                        }
                        result.EmptyRefsFixed++;
                    }
                    else if (kind == "core" && string.IsNullOrWhiteSpace(role.Str("core", string.Empty)))
                    {
                        role["core"] = JsonNode.FromString("tacsim.core.line");
                        result.EmptyRefsFixed++;
                    }
                }
            }

            // Step 4: Give a heat gun's unit the half of the heat pair that it lacks
            var mid = AnalyzeLoadoutReadiness(next);
            if (mid.Audit.Findings.Exists(x => x.Code == "MISSING_THERMAL_SINK"))
            {
                if (mid.Audit.HeatMax <= 0.0) def["heat_max"] = JsonNode.FromLong(mid.RecommendedHeatMax);
                if (mid.Audit.HeatDissipationPerS <= 0.0) def["heat_dissipation_per_s"] = JsonNode.FromLong(mid.RecommendedDissipationPerS);
                result.ThermalSinkTuned = true;
            }

            // Step 5: Add the pack pins that Check adds (reconcile_requires in crates/tacsim/src/content_studio.rs)
            result.RequiresAdded = mid.Audit.MissingRequires.Count;
            if (result.RequiresAdded > 0)
            {
                if (!next["manifest"].IsObject) next["manifest"] = JsonNode.NewObject();
                if (!next["manifest"]["requires"].IsArray) next["manifest"]["requires"] = JsonNode.NewArray();
                for (int i = 0; i < mid.Audit.MissingRequires.Count; i++)
                {
                    var item = JsonNode.NewObject();
                    item["id"] = JsonNode.FromString(mid.Audit.MissingRequires[i]);
                    item["version"] = JsonNode.FromLong(1L);
                    next["manifest"]["requires"].Add(item);
                }
            }

            result.TotalFixes =
                result.IdsFixed +
                result.SectionsRebound +
                result.EmptyRefsFixed +
                (result.ThermalSinkTuned ? 1 : 0) +
                result.RequiresAdded;
            result.Healed = result.TotalFixes > 0;
            if (!result.Healed) return doc;

            result.ScoreAfter = AnalyzeLoadoutReadiness(next).LoadoutReadinessScore;
            result.Summary = $"Healed unit hardpoint loadout ({result.TotalFixes} fix(es): ids {result.IdsFixed}, sections {result.SectionsRebound}, refs {result.EmptyRefsFixed}, thermal {(result.ThermalSinkTuned ? "mended" : "ok")}, requires +{result.RequiresAdded}; score {result.ScoreBefore}% -> {result.ScoreAfter}%).";
            return next;
        }
    }
}
