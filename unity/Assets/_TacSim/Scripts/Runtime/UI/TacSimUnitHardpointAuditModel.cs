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
        public bool HasPowerPlant;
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
            var comps = def["components"].AsArray();
            int compCount = comps != null ? comps.Count : 0;
            for (int i = 0; i < compCount; i++)
            {
                var c = comps[i];
                if (!c.IsObject) continue;
                string slotId = c.Str("id", $"slot_{i}");
                string sec = c.Str("section", string.Empty);
                if (sections.Count > 0 && !sections.Contains(sec))
                    AddFinding(rep, "error", "ORPHAN_COMPONENT_SECTION", $"Component '{slotId}' is mounted in unknown section '{sec}'.");

                var role = c["role"];
                if (!role.IsObject) continue;
                string kind = role.Str("kind", string.Empty);
                if (kind == "weapon")
                {
                    rep.WeaponCount++;
                    string wRef = role.Str("weapon", string.Empty);
                    if (Weapons.TryGetValue(wRef, out WeaponSpec ws))
                    {
                        expected.Add(ws.PackId);
                        if (ws.CycleMs > 0.0)
                            rep.TotalHeatPerS = Math.Round(rep.TotalHeatPerS + (ws.HeatPerShot * 1000.0) / ws.CycleMs, 2);
                        rep.SalvoHeat += ws.HeatPerShot;
                        if (ws.MaxRangeM > rep.MaxWeaponRangeM) rep.MaxWeaponRangeM = ws.MaxRangeM;
                    }
                }
                else if (kind == "sensor")
                {
                    rep.SensorCount++;
                    string sRef = role.Str("sensor", string.Empty);
                    if (Sensors.TryGetValue(sRef, out SensorSpec ss))
                    {
                        expected.Add(ss.PackId);
                        if (ss.PrimarySight)
                        {
                            rep.HasPrimarySight = true;
                            if (ss.SightRangeM > rep.MaxSightRangeM) rep.MaxSightRangeM = ss.SightRangeM;
                        }
                    }
                }
                else if (kind == "power")
                {
                    rep.HasPowerPlant = true;
                    string pRef = role.Str("plant", string.Empty);
                    if (pRef.StartsWith("tacsim.plant.", StringComparison.Ordinal))
                        expected.Add("tacsim.pack.plants");
                }
                else if (kind == "core")
                {
                    string cRef = role.Str("core", string.Empty);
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

            var expectedSorted = new List<string>(expected);
            expectedSorted.Sort(StringComparer.Ordinal);
            for (int i = 0; i < expectedSorted.Count; i++)
            {
                if (!declared.Contains(expectedSorted[i]))
                    rep.MissingRequires.Add(expectedSorted[i]);
            }

            if (rep.MissingRequires.Count > 0)
                AddFinding(rep, "error", "MISSING_MANIFEST_REQUIRES", $"manifest.requires missing: {string.Join(", ", rep.MissingRequires)}.");

            rep.NetHeatPerS = Math.Round(rep.TotalHeatPerS - rep.HeatDissipationPerS, 2);
            rep.ThermallySustainable = rep.TotalHeatPerS <= 0.0 || rep.NetHeatPerS <= 0.0;
            rep.SustainableDutyPct = rep.TotalHeatPerS <= 0.0 || rep.HeatDissipationPerS >= rep.TotalHeatPerS
                ? 100
                : Math.Max(0, (int)Math.Round((rep.HeatDissipationPerS / rep.TotalHeatPerS) * 100.0));
            if (rep.TotalHeatPerS > 0.0 && rep.NetHeatPerS > 0.0)
                rep.SecondsToOverheat = rep.HeatMax <= 0.0 ? 0 : (int)Math.Round(rep.HeatMax / rep.NetHeatPerS);

            if (rep.TotalHeatPerS > 0.0 && (rep.HeatMax <= 0.0 || rep.HeatDissipationPerS <= 0.0))
                AddFinding(rep, "error", "MISSING_THERMAL_SINK", "Mounted energy weapons generate heat without a configured thermal sink.");
            else if (rep.TotalHeatPerS > 0.0 && (rep.SalvoHeat > rep.HeatMax || rep.SustainableDutyPct < 50))
                AddFinding(rep, "warning", "THERMAL_LOCKOUT_RISK", "Low thermal duty cycle risks rapid weapon lockout.");

            if (rep.WeaponCount > 0 && !isShip && !rep.HasPrimarySight)
                AddFinding(rep, "warning", "MISSING_PRIMARY_SIGHT", "Armed ground unit lacks a primary sight.");
            if (!rep.HasPowerPlant && compCount > 0)
                AddFinding(rep, "warning", "MISSING_POWER_PLANT", "Unit has components without a power plant.");

            rep.ReadinessScore = Math.Max(0, 100 - rep.ErrorCount * 20 - rep.WarningCount * 8);
            return rep;
        }

        public static JsonNode SyncManifestRequires(JsonNode doc, out int addedCount)
        {
            addedCount = 0;
            var rep = Analyze(doc);
            if (rep.MissingRequires.Count == 0 || doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!next["manifest"].IsObject) next["manifest"] = JsonNode.NewObject();
            if (!next["manifest"]["requires"].IsArray) next["manifest"]["requires"] = JsonNode.NewArray();
            var reqs = next["manifest"]["requires"].AsArray();
            for (int i = 0; i < rep.MissingRequires.Count; i++)
            {
                var item = JsonNode.NewObject();
                item["id"] = JsonNode.FromString(rep.MissingRequires[i]);
                item["version"] = JsonNode.FromLong(1L);
                reqs.Add(item);
                addedCount++;
            }
            return next;
        }

        public static JsonNode AutoTuneThermalSink(JsonNode doc, out long heatMax, out long dissipationPerS)
        {
            var rep = Analyze(doc);
            heatMax = Math.Max(60L, (long)Math.Round(rep.SalvoHeat * 3.0));
            dissipationPerS = Math.Max(3L, (long)Math.Ceiling(rep.TotalHeatPerS * 0.75));
            if (doc == null || !doc.IsObject) return doc;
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
    }
}
