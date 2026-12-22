// Pure DOM-free C# parity model for Content Studio PR 6:
// Weapon dispersion cone / hit-probability & band CRUD, sensor/ECM detection
// profiles, space mount/fit telemetry & CRUD, industry recipe BOM & gross
// margin calculator, workshop tariff schedule & bay-ceiling check, cab
// templates editor, and mining tool calculators.
using System;
using System.Collections.Generic;
using System.Globalization;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class SensorTerrainPoint
    {
        public string Terrain = string.Empty;
        public int MovingPermille;
        public int StoppedPermille;
        public int MovingRangeM;
        public int StoppedRangeM;
    }

    public sealed class SensorProfileSummary
    {
        public bool IsJammer;
        public int MaxRangeM;
        public int ShareRangeM;
        public int MaxAttenuation;
        public double ClassifyAfterS;
        public bool SeesWrecks;
        public int JammingRadiusM;
        public int JammingAttenuation;
        public int JammingSignaturePct = 100;
        public readonly List<SensorTerrainPoint> TerrainPoints = new List<SensorTerrainPoint>();
    }

    public sealed class SpaceMountSummary
    {
        public string FamilyKind = "unknown";
        public string Headline = string.Empty;
        public string Secondary = string.Empty;
    }

    public sealed class RecipeLineCost
    {
        public string Commodity = string.Empty;
        public double Units;
        public double UnitPriceCr;
        public double LineTotalCr;
        public bool Known;
    }

    public sealed class RecipeEconomicsSummary
    {
        public readonly List<RecipeLineCost> Inputs = new List<RecipeLineCost>();
        public readonly List<RecipeLineCost> Outputs = new List<RecipeLineCost>();
        public double InputCostCr;
        public double OutputValueCr;
        public double GrossMarginCr;
        public double MarginPct;
        public int WorkUnits = 1;
        public double ValuePerWorkUnitCr;
        public readonly List<string> UnknownCommodities = new List<string>();
    }

    public sealed class WorkshopTariffPreview
    {
        public double RepairPointCr;
        public int RepairPointSec;
        public double ReconstructSectionCr;
        public double ReconstructSectionHours;
        public double RepairComponentCr;
        public double RepairComponentHours;
        public double ReplaceComponentCr;
        public double ReplaceComponentHours;
        public double AmmoRoundCr;
        public double RearmHours;
        public double MinMult;
        public double MaxMult;
        public double RefitMinCr;
        public double RefitMaxCr;
        public bool ExceedsBayCeiling;
    }

    public sealed class ToolRoleSummary
    {
        public string RoleKind = "unknown";
        public readonly List<string> Highlights = new List<string>();
    }

    public static class TacSimComponentStudioModel
    {
        /// <summary>
        public const int EngineHitPMinPermille = 10;
        public const int EngineHitPMaxPermille = 950;
        private static readonly int[,] EngineHitCurve =
        {
            { 0, 0 }, { 250, 50 }, { 500, 150 }, { 1000, 350 },
            { 2000, 600 }, { 4000, 820 }, { 8000, 940 }, { 16000, 980 }
        };

        public static int EvaluateEngineHitPermille(long xPermille)
        {
            if (xPermille <= 0) return EngineHitPMinPermille;
            int rows = EngineHitCurve.GetLength(0);
            for (int i = 1; i < rows; i++)
            {
                long x0 = EngineHitCurve[i - 1, 0];
                long y0 = EngineHitCurve[i - 1, 1];
                long x1 = EngineHitCurve[i, 0];
                long y1 = EngineHitCurve[i, 1];
                if (xPermille <= x1)
                {
                    long span = Math.Max(1L, x1 - x0);
                    long raw = y0 + ((y1 - y0) * (xPermille - x0)) / span;
                    return (int)Math.Max(EngineHitPMinPermille, Math.Min(EngineHitPMaxPermille, raw));
                }
            }
            return EngineHitPMaxPermille;
        }

        public static int ComputeEngineHitProbPct(double rangeM, double dispersionMrad, double targetWidthM = 3.5, double gunneryMrad = 1.0)
        {
            if (double.IsNaN(rangeM) || double.IsInfinity(rangeM) || rangeM <= 0.0)
                return (int)Math.Round(EngineHitPMaxPermille / 10.0, MidpointRounding.AwayFromZero);
            double wM = !double.IsNaN(targetWidthM) && !double.IsInfinity(targetWidthM) && targetWidthM > 0.0 ? targetWidthM : 3.5;
            long widthCm = Math.Max(1L, (long)Math.Round(wM * 100.0, MidpointRounding.AwayFromZero));
            long rangeCm = Math.Max(1L, (long)Math.Round(rangeM * 100.0, MidpointRounding.AwayFromZero));
            long angularUrad = (widthCm * 1_000_000L) / rangeCm;
            double safeDisp = !double.IsNaN(dispersionMrad) && !double.IsInfinity(dispersionMrad) && dispersionMrad > 0.0 ? dispersionMrad : 0.0;
            double safeGun = !double.IsNaN(gunneryMrad) && !double.IsInfinity(gunneryMrad) && gunneryMrad > 0.0 ? gunneryMrad : 0.0;
            long errorUrad = Math.Max(1L, (long)Math.Round((safeDisp + safeGun) * 1000.0, MidpointRounding.AwayFromZero));
            long xPermille = (angularUrad * 1000L) / errorUrad;
            return (int)Math.Round(EvaluateEngineHitPermille(xPermille) / 10.0, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Direct-fire hit probability (%) from dispersion radius vs target radius,
        /// backed by the canonical `resolution.json` `hit_curve`.
        /// </summary>
        public static int ComputeCircularHitProbPct(double dispersionRadiusM, double targetRadiusM = 2.5)
        {
            if (double.IsNaN(dispersionRadiusM) || double.IsInfinity(dispersionRadiusM) || dispersionRadiusM <= 0.01)
                return (int)Math.Round(EngineHitPMaxPermille / 10.0, MidpointRounding.AwayFromZero);
            double safeTargetWidthM = (!double.IsNaN(targetRadiusM) && !double.IsInfinity(targetRadiusM) && targetRadiusM > 0.0 ? targetRadiusM : 2.5) * 2.0;
            long xPermille = (long)Math.Floor((safeTargetWidthM * 1000.0) / dispersionRadiusM);
            return (int)Math.Round(EvaluateEngineHitPermille(xPermille) / 10.0, MidpointRounding.AwayFromZero);
        }

        public static double ComputeWeaponHeatPerMinute(JsonNode weaponDef)
        {
            if (weaponDef == null || !weaponDef.IsObject) return 0.0;
            long cycleMs = Math.Max(1000L, weaponDef.Long("cycle_ms", 6000L));
            double heat = Math.Max(0.0, weaponDef.Double("heat_per_shot", 0.0));
            return Math.Round((60000.0 / cycleMs) * heat, 1, MidpointRounding.AwayFromZero);
        }

        public static JsonNode AddWeaponBand(JsonNode doc, string entryId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            if (!doc["entries"][entryId].IsObject || !doc["entries"][entryId]["def"].IsObject) return doc;
            var clone = doc.Clone();
            var entry = clone["entries"][entryId];
            var def = entry["def"];
            var bands = def["bands"].IsArray ? def["bands"] : JsonNode.NewArray();
            long nextRangeCm = 100000L;
            double nextDisp = 3.0;
            if (bands.Count > 0)
            {
                var prev = bands[bands.Count - 1];
                nextRangeCm = prev.Long("max_range_cm", 100000L) + 100000L;
                nextDisp = prev.Double("dispersion_mrad", 3.0) + 3.0;
            }
            var next = JsonNode.NewObject();
            next["max_range_cm"] = JsonNode.FromLong(nextRangeCm);
            next["dispersion_mrad"] = JsonNode.FromDouble(nextDisp);
            bands.Add(next);
            def["bands"] = bands;
            return clone;
        }

        public static JsonNode AdjustWeaponCycleMs(JsonNode doc, string entryId, long deltaMs)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            if (!doc["entries"][entryId].IsObject || !doc["entries"][entryId]["def"].IsObject) return doc;
            var clone = doc.Clone();
            var entry = clone["entries"][entryId];
            long cur = entry["def"].Long("cycle_ms", 6000L);
            entry["def"]["cycle_ms"] = JsonNode.FromLong(Math.Max(5000L, cur + deltaMs));
            return clone;
        }

        public static SensorProfileSummary ComputeSensorProfile(JsonNode sensorDef)
        {
            var res = new SensorProfileSummary();
            if (sensorDef == null || !sensorDef.IsObject) return res;

            int maxRangeCells = sensorDef.Int("max_range_cells", 0);
            int shareCells = sensorDef.Int("share_range_cells", 0);
            res.MaxRangeM = maxRangeCells * 10;
            res.ShareRangeM = shareCells * 10;
            res.MaxAttenuation = sensorDef.Int("max_attenuation", 0);
            res.ClassifyAfterS = Math.Round(sensorDef.Double("classify_after_ms", 0.0) / 1000.0, 1, MidpointRounding.AwayFromZero);
            res.SeesWrecks = sensorDef.Bool("sees_wrecks", false);

            var jam = sensorDef["jamming"];
            bool hasJamming = jam.IsObject && jam.Int("radius_cells", 0) > 0;
            if (hasJamming)
            {
                res.JammingRadiusM = jam.Int("radius_cells", 0) * 10;
                res.JammingAttenuation = jam.Int("attenuation_cost", 0);
                res.JammingSignaturePct = (int)Math.Round(jam.Double("signature_permille", 1000.0) / 10.0, MidpointRounding.AwayFromZero);
            }

            var sig = sensorDef["signature"].AsArray();
            if (sig != null)
            {
                for (int i = 0; i < sig.Count; i++)
                {
                    var row = sig[i];
                    if (!row.IsObject) continue;
                    int mov = row.Int("moving_permille", 1000);
                    int stop = row.Int("stopped_permille", 1000);
                    res.TerrainPoints.Add(new SensorTerrainPoint
                    {
                        Terrain = row.Str("class", "ground"),
                        MovingPermille = mov,
                        StoppedPermille = stop,
                        MovingRangeM = (int)Math.Round((res.MaxRangeM * mov) / 1000.0, MidpointRounding.AwayFromZero),
                        StoppedRangeM = (int)Math.Round((res.MaxRangeM * stop) / 1000.0, MidpointRounding.AwayFromZero),
                    });
                }
            }

            res.IsJammer = hasJamming && res.TerrainPoints.Count == 0;
            return res;
        }

        public static SpaceMountSummary ParseSpaceMountSummary(JsonNode mountDef)
        {
            var res = new SpaceMountSummary();
            if (mountDef == null || !mountDef.IsObject || !mountDef["family"].IsObject)
            {
                res.Headline = "Custom mount family";
                return res;
            }
            var fam = mountDef["family"];
            if (fam["tubes"].IsObject)
            {
                var p = fam["tubes"];
                int salvo = p.Int("salvo", 1);
                int dmg = p.Int("warhead_damage", 0);
                double reloadS = p.Double("reload_ms", 8000.0) / 1000.0;
                double dvKms = p.Double("dv_mps", 0.0) / 1000.0;
                double accelG = p.Double("accel_mps2", 0.0) / 9.81;
                res.FamilyKind = "tubes";
                res.Headline = string.Format(CultureInfo.InvariantCulture, "Salvo {0} x {1} dmg ({2} alpha) | Reload {3:0.#} s", salvo, dmg, salvo * dmg, reloadS);
                res.Secondary = string.Format(CultureInfo.InvariantCulture, "Torpedo envelope: {0:0.#} km/s delta-V @ {1:0.#} g", dvKms, accelG);
            }
            else if (fam["laser"].IsObject)
            {
                var p = fam["laser"];
                int dmg = p.Int("base_damage", 0);
                double halfKm = p.Double("falloff_half_m", 25000.0) / 1000.0;
                double maxKm = p.Double("max_range_m", 100000.0) / 1000.0;
                double defKm = p.Double("defence_range_m", 45000.0) / 1000.0;
                res.FamilyKind = "laser";
                res.Headline = string.Format(CultureInfo.InvariantCulture, "{0} close dmg | 50% falloff @ {1:0} km | Max {2:0} km", dmg, halfKm, maxKm);
                res.Secondary = string.Format(CultureInfo.InvariantCulture, "Missile defense envelope {0:0} km | Heat {1} permille", defKm, p.Int("heat_per_shot_permille", 0));
            }
            else if (fam["spinal"].IsObject)
            {
                var p = fam["spinal"];
                double muzzleMps = Math.Max(1.0, p.Double("muzzle_mps", 12000.0));
                double maxM = p.Double("max_range_m", 250000.0);
                double flightS = maxM / muzzleMps;
                double cycleS = p.Double("cycle_ms", 6000.0) / 1000.0;
                res.FamilyKind = "spinal";
                res.Headline = string.Format(CultureInfo.InvariantCulture, "{0} dmg @ {1:0.#} km/s | Cycle {2:0.#} s", p.Int("round_damage", 0), muzzleMps / 1000.0, cycleS);
                res.Secondary = string.Format(CultureInfo.InvariantCulture, "Max range {0:0} km (flight {1:0.#} s) | Heat {2} permille", maxM / 1000.0, flightS, p.Int("heat_per_shot_permille", 0));
            }
            else if (fam["point_defence"].IsObject)
            {
                var p = fam["point_defence"];
                int cycleMs = Math.Max(100, p.Int("cycle_ms", 500));
                int dmgBurst = p.Int("damage_per_burst", 50);
                int dps = (int)Math.Round((1000.0 / cycleMs) * dmgBurst, MidpointRounding.AwayFromZero);
                double envKm = p.Double("envelope_m", 4000.0) / 1000.0;
                res.FamilyKind = "point_defence";
                res.Headline = string.Format(CultureInfo.InvariantCulture, "{0} dmg / {1} ms ({2} DPS) | Envelope {3:0.#} km", dmgBurst, cycleMs, dps, envKm);
                res.Secondary = string.Format(CultureInfo.InvariantCulture, "{0} rds/burst | Stops 100-integrity torpedo in {1} bursts", p.Int("burst_rounds", 50), (int)Math.Ceiling(100.0 / Math.Max(1, dmgBurst)));
            }
            else
            {
                res.Headline = "Custom mount family";
            }
            return res;
        }

        public static JsonNode AddSpaceFitMount(
            JsonNode doc,
            string entryId,
            string mountId,
            string mountRef,
            int magazine,
            string[] modes = null,
            string startMode = null)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            if (!doc["entries"][entryId].IsObject || !doc["entries"][entryId]["def"].IsObject) return doc;
            var clone = doc.Clone();
            var entry = clone["entries"][entryId];
            var mounts = entry["def"]["mounts"].IsArray ? entry["def"]["mounts"] : JsonNode.NewArray();
            var existingIds = new List<string>();
            for (int i = 0; i < mounts.Count; i++)
            {
                if (mounts[i].IsObject) existingIds.Add(mounts[i].Str("id", string.Empty));
            }
            string resolvedId = string.IsNullOrWhiteSpace(mountId) ? "mount_1" : mountId.Trim();
            if (existingIds.Contains(resolvedId))
            {
                resolvedId = NextUniqueMountId(existingIds, resolvedId);
            }

            bool isLaser = (modes != null && modes.Length > 0) ||
                (!string.IsNullOrEmpty(mountRef) && mountRef.IndexOf("laser", StringComparison.OrdinalIgnoreCase) >= 0);

            var m = JsonNode.NewObject();
            m["id"] = JsonNode.FromString(resolvedId);
            m["mount"] = JsonNode.FromString(mountRef);
            if (isLaser)
            {
                string[] resolvedModes = (modes != null && modes.Length > 0)
                    ? modes
                    : new[] { "offence", "defence" };
                var modesArr = JsonNode.NewArray();
                for (int i = 0; i < resolvedModes.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(resolvedModes[i]))
                        modesArr.Add(JsonNode.FromString(resolvedModes[i].Trim()));
                }
                m["modes"] = modesArr;
                string resolvedStart = !string.IsNullOrWhiteSpace(startMode)
                    ? startMode.Trim()
                    : resolvedModes[0];
                m["mode"] = JsonNode.FromString(resolvedStart);
            }
            else if (magazine > 0)
            {
                m["magazine"] = JsonNode.FromLong(magazine);
            }
            mounts.Add(m);
            entry["def"]["mounts"] = mounts;
            return clone;
        }

        /// <summary>Whether a space_mount row id names a laser.</summary>
        public static bool IsLaserSpaceMountId(string mountRef)
        {
            return mountRef != null && mountRef.IndexOf("laser", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsPointDefenceSpaceMountId(string mountRef)
        {
            string lower = mountRef.ToLowerInvariant();
            return lower.Contains("pd") || lower.Contains("rotary") || lower.Contains("point_defence");
        }

        /// <summary>The loader's magazine limit for a space_mount row id that is not a laser.</summary>
        public static long SpaceMountMagazineCap(string mountRef)
        {
            return IsPointDefenceSpaceMountId(mountRef) ? 1_000_000L : 60_000L;
        }

        /// <summary>
        /// Bring one slot within SpaceFitDef::check_against (crates/tacsim/src/definitions/space_mount.rs):
        /// 1:1 twin of web sanitizeSpaceFitMount.
        /// </summary>
        public static JsonNode SanitizeSpaceFitMount(JsonNode mount, ISet<string> otherIds)
        {
            var res = mount.Clone();
            string id = res.Str("id", string.Empty).Trim();
            if (id.Length == 0 || otherIds.Contains(id))
                id = NextUniqueMountId(otherIds, id.Length == 0 ? "mount" : id);
            res["id"] = JsonNode.FromString(id);
            string mountRef = res["mount"].Kind == JsonKind.String
                ? res["mount"].AsString().Trim()
                : "tacsim.space_mount.rotary_pd";
            res["mount"] = JsonNode.FromString(mountRef);

            if (IsLaserSpaceMountId(mountRef))
            {
                res.RemoveKey("magazine");
                var names = new List<string>();
                for (int i = 0; res["modes"].IsArray && i < res["modes"].Count; i++)
                {
                    string name = res["modes"][i].AsString();
                    if ((name == "offence" || name == "defence") && !names.Contains(name)) names.Add(name);
                }
                if (names.Count == 0) names.AddRange(new[] { "offence", "defence" });
                var modes = JsonNode.NewArray();
                foreach (string name in names) modes.Add(JsonNode.FromString(name));
                res["modes"] = modes;
                if (!names.Contains(res.Str("mode", string.Empty))) res["mode"] = JsonNode.FromString(names[0]);
                return res;
            }

            res.RemoveKey("modes");
            res.RemoveKey("mode");
            double magazine = res["magazine"].IsNumber
                ? res["magazine"].AsDouble()
                : IsPointDefenceSpaceMountId(mountRef) ? 2000.0 : mountRef.ToLowerInvariant().Contains("tube") ? 12.0 : 40.0;
            res["magazine"] = JsonNode.FromLong((long)Math.Max(0.0, Math.Min(
                SpaceMountMagazineCap(mountRef),
                Math.Round(magazine, MidpointRounding.AwayFromZero))));
            return res;
        }

        public static JsonNode AdjustSpaceFitDecoys(JsonNode doc, string entryId, int delta)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            if (!doc["entries"][entryId].IsObject || !doc["entries"][entryId]["def"].IsObject) return doc;
            var clone = doc.Clone();
            var entry = clone["entries"][entryId];
            int cur = entry["def"].Int("decoys", 0);
            entry["def"]["decoys"] = JsonNode.FromLong(Math.Max(0, cur + delta));
            return clone;
        }

        public static RecipeEconomicsSummary ComputeRecipeEconomics(
            JsonNode recipeDef,
            IReadOnlyList<StudioGoodEntry> goodsCatalog)
        {
            var res = new RecipeEconomicsSummary();
            if (recipeDef == null || !recipeDef.IsObject) return res;

            var prices = new Dictionary<string, double>(StringComparer.Ordinal);
            if (goodsCatalog != null)
            {
                for (int i = 0; i < goodsCatalog.Count; i++)
                    prices[goodsCatalog[i].Id] = goodsCatalog[i].ReferenceMajor;
            }

            void ReadLines(JsonNode arrNode, List<RecipeLineCost> target, out double total)
            {
                total = 0.0;
                var arr = arrNode.AsArray();
                if (arr == null) return;
                for (int i = 0; i < arr.Count; i++)
                {
                    var item = arr[i];
                    if (!item.IsObject) continue;
                    string cid = item.Str("commodity", string.Empty);
                    double units = item.Double("units", 0.0);
                    bool known = prices.TryGetValue(cid, out double price);
                    if (!known && !string.IsNullOrEmpty(cid) && !res.UnknownCommodities.Contains(cid))
                        res.UnknownCommodities.Add(cid);
                    double lineTotal = Math.Round(units * price, 2, MidpointRounding.AwayFromZero);
                    total += lineTotal;
                    target.Add(new RecipeLineCost
                    {
                        Commodity = cid,
                        Units = units,
                        UnitPriceCr = price,
                        LineTotalCr = lineTotal,
                        Known = known,
                    });
                }
            }

            ReadLines(recipeDef["inputs"], res.Inputs, out double inTotal);
            ReadLines(recipeDef["outputs"], res.Outputs, out double outTotal);

            res.InputCostCr = Math.Round(inTotal, 2, MidpointRounding.AwayFromZero);
            res.OutputValueCr = Math.Round(outTotal, 2, MidpointRounding.AwayFromZero);
            res.GrossMarginCr = Math.Round(res.OutputValueCr - res.InputCostCr, 2, MidpointRounding.AwayFromZero);
            res.MarginPct = res.InputCostCr > 0.0
                ? Math.Round((res.GrossMarginCr / res.InputCostCr) * 100.0, 1, MidpointRounding.AwayFromZero)
                : (res.OutputValueCr > 0.0 ? 100.0 : 0.0);
            res.WorkUnits = Math.Max(1, recipeDef.Int("work_units", 1));
            res.ValuePerWorkUnitCr = Math.Round(res.GrossMarginCr / res.WorkUnits, 1, MidpointRounding.AwayFromZero);
            return res;
        }

        public static JsonNode AddRecipeLine(JsonNode doc, string entryId, string side, string commodity, int units)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            if (!doc["entries"][entryId].IsObject || !doc["entries"][entryId]["def"].IsObject) return doc;
            var clone = doc.Clone();
            var entry = clone["entries"][entryId];
            var arr = entry["def"][side].IsArray ? entry["def"][side] : JsonNode.NewArray();
            var line = JsonNode.NewObject();
            line["commodity"] = JsonNode.FromString(commodity);
            line["units"] = JsonNode.FromLong(Math.Max(1, units));
            arr.Add(line);
            entry["def"][side] = arr;
            return clone;
        }

        public static JsonNode AdjustRecipeWorkUnits(JsonNode doc, string entryId, int delta)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            if (!doc["entries"][entryId].IsObject || !doc["entries"][entryId]["def"].IsObject) return doc;
            var clone = doc.Clone();
            var entry = clone["entries"][entryId];
            int cur = entry["def"].Int("work_units", 1);
            entry["def"]["work_units"] = JsonNode.FromLong(Math.Max(1, cur + delta));
            return clone;
        }

        public static WorkshopTariffPreview ComputeWorkshopTariffPreview(JsonNode doc)
        {
            var res = new WorkshopTariffPreview();
            if (doc == null || !doc.IsObject || !doc["tariff"].IsObject) return res;
            var t = doc["tariff"];
            res.RepairPointCr = t.Double("cost_per_structural_point_repair", 100.0) / 100.0;
            res.RepairPointSec = t.Int("duration_ic_per_structural_point_repair", 36);
            res.ReconstructSectionCr = t.Double("base_cost_reconstruct_section", 80000.0) / 100.0;
            res.ReconstructSectionHours = Math.Round(t.Double("base_duration_ic_reconstruct_section", 28800.0) / 3600.0, 2, MidpointRounding.AwayFromZero);
            res.RepairComponentCr = t.Double("cost_repair_component", 20000.0) / 100.0;
            res.RepairComponentHours = Math.Round(t.Double("duration_ic_repair_component", 7200.0) / 3600.0, 2, MidpointRounding.AwayFromZero);
            res.ReplaceComponentCr = t.Double("labor_cost_replace_component", 40000.0) / 100.0;
            res.ReplaceComponentHours = Math.Round(t.Double("duration_ic_replace_component", 14400.0) / 3600.0, 2, MidpointRounding.AwayFromZero);
            res.AmmoRoundCr = t.Double("cost_per_ammo_round", 25.0) / 100.0;
            res.RearmHours = Math.Round(t.Double("duration_ic_rearm_component", 1800.0) / 3600.0, 2, MidpointRounding.AwayFromZero);
            res.MinMult = t.Double("min_multiplier_permille", 500.0) / 1000.0;
            res.MaxMult = t.Double("max_multiplier_permille", 2000.0) / 1000.0;
            res.RefitMinCr = Math.Round(res.ReplaceComponentCr * res.MinMult, 2, MidpointRounding.AwayFromZero);
            res.RefitMaxCr = Math.Round(res.ReplaceComponentCr * res.MaxMult, 2, MidpointRounding.AwayFromZero);
            res.ExceedsBayCeiling = res.RefitMaxCr > 1000.0;
            return res;
        }

        public static JsonNode AdjustWorkshopTariffField(JsonNode doc, string field, long delta, long floor)
        {
            if (doc == null || !doc.IsObject || !doc["tariff"].IsObject) return doc;
            var clone = doc.Clone();
            long cur = clone["tariff"].Long(field, floor);
            clone["tariff"][field] = JsonNode.FromLong(Math.Max(floor, cur + delta));
            return clone;
        }

        public static JsonNode ToggleCabTemplateUnit(JsonNode doc, string templateKey, string unitId)
        {
            if (doc == null || !doc.IsObject || !doc["templates"].IsObject || string.IsNullOrEmpty(templateKey)) return doc;
            if (!doc["templates"][templateKey].IsObject) return doc;
            var clone = doc.Clone();
            var tmpl = clone["templates"][templateKey];
            var applies = tmpl["applies"].IsArray ? tmpl["applies"] : JsonNode.NewArray();
            var next = JsonNode.NewArray();
            bool existed = false;
            for (int i = 0; i < applies.Count; i++)
            {
                string val = applies[i].AsString();
                if (string.Equals(val, unitId, StringComparison.Ordinal))
                {
                    existed = true;
                    continue;
                }
                next.Add(JsonNode.FromString(val));
            }
            if (!existed) next.Add(JsonNode.FromString(unitId));
            tmpl["applies"] = next;
            return clone;
        }

        public static JsonNode AdjustCabTemplateLogistics(JsonNode doc, string templateKey, string field, long delta, long floor)
        {
            if (doc == null || !doc.IsObject || !doc["templates"].IsObject || string.IsNullOrEmpty(templateKey)) return doc;
            if (!doc["templates"][templateKey].IsObject) return doc;
            var clone = doc.Clone();
            var tmpl = clone["templates"][templateKey];
            if (!tmpl["logistics"].IsObject) tmpl["logistics"] = JsonNode.NewObject();
            long cur = tmpl["logistics"].Long(field, floor);
            tmpl["logistics"][field] = JsonNode.FromLong(Math.Max(floor, cur + delta));
            return clone;
        }

        public static ToolRoleSummary ComputeToolRoleSummary(JsonNode doc)
        {
            var res = new ToolRoleSummary();
            if (doc == null || !doc.IsObject || !doc["role"].IsObject) return res;
            var role = doc["role"];
            if (role["drill"].IsObject)
            {
                var p = role["drill"];
                res.RoleKind = "drill";
                double cycleMin = Math.Round(p.Double("cycle_s", 1800.0) / 60.0, 1, MidpointRounding.AwayFromZero);
                var y = p["yield_t"];
                res.Highlights.Add(string.Format(CultureInfo.InvariantCulture, "Cycle: {0:0.#} min | Draw: {1} cu | Rock factor: {2}", cycleMin, p.Int("energy_cu", 0), p.Int("rock_factor", 1)));
                res.Highlights.Add(string.Format(CultureInfo.InvariantCulture, "Yield lean/fair/rich: {0}/{1}/{2} t", y.Int("lean", 0), y.Int("fair", 0), y.Int("rich", 0)));
            }
            else if (role["battery"].IsObject)
            {
                var p = role["battery"];
                res.RoleKind = "battery";
                long cap = p.Long("capacity_cu", 100000L);
                long reserve = (long)Math.Round((cap * p.Double("reserve_permille", 50.0)) / 1000.0, MidpointRounding.AwayFromZero);
                long usable = Math.Max(0L, cap - reserve);
                double regolithPerKm = p.Double("drive_cu_per_nominal_cell", 15.0) * 1.5 * 100.0;
                double km = regolithPerKm > 0.0 ? Math.Round(usable / regolithPerKm, 1, MidpointRounding.AwayFromZero) : 0.0;
                res.Highlights.Add(string.Format(CultureInfo.InvariantCulture, "Usable: {0} cu (reserve {1} cu) | Recharge {2} cu/hr", usable, reserve, p.Long("bay_recharge_cu_per_ic_hour", 50000L)));
                res.Highlights.Add(string.Format(CultureInfo.InvariantCulture, "Regolith range: ~{0:0.#} km | ~{1} drill cycles", km, usable / 2000L));
            }
            else if (role["scanner"].IsObject)
            {
                var p = role["scanner"];
                res.RoleKind = "scanner";
                int scanSide = p.Int("scan_radius_cells", 48) * 2 + 1;
                int soundSide = p.Int("sound_radius_cells", 16) * 2 + 1;
                res.Highlights.Add(string.Format(CultureInfo.InvariantCulture, "Scan: {0}x{0} cells ({1} cu) | Mast: {2} cm", scanSide, p.Int("scan_cu", 1000), p.Int("mast_cm", 250)));
                res.Highlights.Add(string.Format(CultureInfo.InvariantCulture, "Sounding: {0}x{0} cells ({1} cu)", soundSide, p.Int("sound_cu", 2000)));
            }
            return res;
        }

        public static string NextUniqueCatalogKey(IEnumerable<string> existingKeys, string baseKey, string suffix = "_copy")
        {
            var existing = new HashSet<string>(StringComparer.Ordinal);
            if (existingKeys != null)
            {
                foreach (string k in existingKeys)
                    if (!string.IsNullOrEmpty(k)) existing.Add(k);
            }
            string cleanBase = string.IsNullOrWhiteSpace(baseKey) ? "entry" : baseKey.Trim();
            string suf = suffix ?? string.Empty;
            string first = cleanBase + suf;
            if (!existing.Contains(first)) return first;
            int n = 2;
            while (existing.Contains(first + "_" + n.ToString(CultureInfo.InvariantCulture))) n++;
            return first + "_" + n.ToString(CultureInfo.InvariantCulture);
        }

        public static string NextUniqueMountId(IEnumerable<string> existingIds, string prefix = "mount")
        {
            var existing = new HashSet<string>(StringComparer.Ordinal);
            if (existingIds != null)
            {
                foreach (string id in existingIds)
                    if (!string.IsNullOrEmpty(id)) existing.Add(id);
            }
            string cleanPrefix = string.IsNullOrWhiteSpace(prefix) ? "mount" : prefix.Trim();
            int n = 1;
            while (existing.Contains(cleanPrefix + "_" + n.ToString(CultureInfo.InvariantCulture))) n++;
            return cleanPrefix + "_" + n.ToString(CultureInfo.InvariantCulture);
        }

        public static JsonNode RemoveWeaponBand(JsonNode doc, string entryId, int bandIdx)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            if (!doc["entries"][entryId].IsObject || !doc["entries"][entryId]["def"].IsObject) return doc;
            var rawBands = doc["entries"][entryId]["def"]["bands"].AsArray();
            if (rawBands == null || rawBands.Count <= 1 || bandIdx < 0 || bandIdx >= rawBands.Count) return doc;
            var clone = doc.Clone();
            var oldBands = clone["entries"][entryId]["def"]["bands"].AsArray();
            var nextBands = JsonNode.NewArray();
            for (int i = 0; i < oldBands.Count; i++)
            {
                if (i == bandIdx) continue;
                nextBands.Add(oldBands[i]);
            }
            clone["entries"][entryId]["def"]["bands"] = nextBands;
            return clone;
        }

        public static JsonNode RemoveSpaceFitMount(JsonNode doc, string entryId, int mountIndex)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            if (!doc["entries"][entryId].IsObject || !doc["entries"][entryId]["def"].IsObject) return doc;
            var rawMounts = doc["entries"][entryId]["def"]["mounts"].AsArray();
            if (rawMounts == null || mountIndex < 0 || mountIndex >= rawMounts.Count) return doc;
            var clone = doc.Clone();
            var oldMounts = clone["entries"][entryId]["def"]["mounts"].AsArray();
            var nextMounts = JsonNode.NewArray();
            for (int i = 0; i < oldMounts.Count; i++)
            {
                if (i == mountIndex) continue;
                nextMounts.Add(oldMounts[i]);
            }
            clone["entries"][entryId]["def"]["mounts"] = nextMounts;
            return clone;
        }

        public static JsonNode RemoveRecipeLine(JsonNode doc, string entryId, string side, int lineIndex)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId) || string.IsNullOrEmpty(side)) return doc;
            if (!doc["entries"][entryId].IsObject || !doc["entries"][entryId]["def"].IsObject) return doc;
            var rawLines = doc["entries"][entryId]["def"][side].AsArray();
            if (rawLines == null || lineIndex < 0 || lineIndex >= rawLines.Count) return doc;
            var clone = doc.Clone();
            var oldLines = clone["entries"][entryId]["def"][side].AsArray();
            var nextLines = JsonNode.NewArray();
            for (int i = 0; i < oldLines.Count; i++)
            {
                if (i == lineIndex) continue;
                nextLines.Add(oldLines[i]);
            }
            clone["entries"][entryId]["def"][side] = nextLines;
            return clone;
        }

        public static JsonNode DuplicateRulesPackEntry(JsonNode doc, string entryId, out string newEntryId)
        {
            newEntryId = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var entriesObj = doc["entries"].AsObject();
            if (entriesObj == null || !entriesObj.TryGetValue(entryId, out JsonNode src) || !src.IsObject) return doc;
            newEntryId = NextUniqueCatalogKey(entriesObj.Keys, entryId, "_copy");
            var clone = doc.Clone();
            var clonedEntry = src.Clone();
            if (clonedEntry["def"].IsObject)
            {
                string label = clonedEntry["def"].Str("label", string.Empty);
                if (!string.IsNullOrWhiteSpace(label))
                    clonedEntry["def"]["label"] = JsonNode.FromString(label.Trim() + " (Copy)");
            }
            clone["entries"][newEntryId] = clonedEntry;
            return clone;
        }

        public static JsonNode RemoveRulesPackEntry(JsonNode doc, string entryId, out bool removed, out string nextEntryId)
        {
            removed = false;
            nextEntryId = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var entriesObj = doc["entries"].AsObject();
            if (entriesObj == null || !entriesObj.TryGetValue(entryId, out JsonNode src) || !src.IsObject) return doc;
            var keys = new List<string>(entriesObj.Keys);
            if (keys.Count <= 1)
            {
                nextEntryId = entryId;
                return doc;
            }
            int idx = keys.IndexOf(entryId);
            var clone = doc.Clone();
            clone["entries"].RemoveKey(entryId);
            keys.RemoveAt(idx);
            nextEntryId = keys[Math.Min(idx, keys.Count - 1)];
            removed = true;
            return clone;
        }

        public static JsonNode DuplicateGoodRow(JsonNode doc, string goodId, out string newGoodId)
        {
            newGoodId = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(goodId)) return doc;
            var rawGoods = doc["goods"].AsArray();
            if (rawGoods == null) return doc;
            int idx = -1;
            var existingIds = new List<string>(rawGoods.Count);
            for (int i = 0; i < rawGoods.Count; i++)
            {
                string id = rawGoods[i].IsObject ? rawGoods[i].Str("id", string.Empty) : string.Empty;
                existingIds.Add(id);
                if (idx < 0 && string.Equals(id, goodId, StringComparison.Ordinal)) idx = i;
            }
            if (idx < 0) return doc;
            newGoodId = NextUniqueCatalogKey(existingIds, goodId, "_copy");
            var clone = doc.Clone();
            var oldGoods = clone["goods"].AsArray();
            var clonedRow = oldGoods[idx].Clone();
            clonedRow["id"] = JsonNode.FromString(newGoodId);
            string label = clonedRow.Str("label", string.Empty);
            if (!string.IsNullOrWhiteSpace(label))
                clonedRow["label"] = JsonNode.FromString(label.Trim() + " (Copy)");
            var nextGoods = JsonNode.NewArray();
            for (int i = 0; i < oldGoods.Count; i++)
            {
                nextGoods.Add(oldGoods[i]);
                if (i == idx) nextGoods.Add(clonedRow);
            }
            clone["goods"] = nextGoods;
            return clone;
        }

        public static JsonNode RemoveGoodRow(JsonNode doc, string goodId, out bool removed, out string nextGoodId)
        {
            removed = false;
            nextGoodId = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(goodId)) return doc;
            var rawGoods = doc["goods"].AsArray();
            if (rawGoods == null) return doc;
            int idx = -1;
            for (int i = 0; i < rawGoods.Count; i++)
            {
                if (rawGoods[i].IsObject && string.Equals(rawGoods[i].Str("id", string.Empty), goodId, StringComparison.Ordinal))
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0) return doc;
            if (rawGoods.Count <= 1)
            {
                nextGoodId = goodId;
                return doc;
            }
            var clone = doc.Clone();
            var oldGoods = clone["goods"].AsArray();
            var nextGoods = JsonNode.NewArray();
            for (int i = 0; i < oldGoods.Count; i++)
            {
                if (i == idx) continue;
                nextGoods.Add(oldGoods[i]);
            }
            clone["goods"] = nextGoods;
            int nextIdx = Math.Min(idx, nextGoods.Count - 1);
            nextGoodId = nextIdx >= 0 && nextGoods[nextIdx].IsObject ? nextGoods[nextIdx].Str("id", string.Empty) : string.Empty;
            removed = true;
            return clone;
        }

        public static JsonNode DuplicateCabTemplate(JsonNode doc, string templateKey, out string newTemplateKey)
        {
            newTemplateKey = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(templateKey)) return doc;
            var templatesObj = doc["templates"].AsObject();
            if (templatesObj == null || !templatesObj.TryGetValue(templateKey, out JsonNode src) || !src.IsObject) return doc;
            newTemplateKey = NextUniqueCatalogKey(templatesObj.Keys, templateKey, "_copy");
            var clone = doc.Clone();
            var clonedTmpl = src.Clone();
            clonedTmpl["applies"] = JsonNode.NewArray();
            clone["templates"][newTemplateKey] = clonedTmpl;
            return clone;
        }

        public static JsonNode RemoveCabTemplate(JsonNode doc, string templateKey, out bool removed, out string nextTemplateKey)
        {
            removed = false;
            nextTemplateKey = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(templateKey)) return doc;
            var templatesObj = doc["templates"].AsObject();
            if (templatesObj == null || !templatesObj.TryGetValue(templateKey, out JsonNode src) || !src.IsObject) return doc;
            var keys = new List<string>(templatesObj.Keys);
            if (keys.Count <= 1)
            {
                nextTemplateKey = templateKey;
                return doc;
            }
            int idx = keys.IndexOf(templateKey);
            var clone = doc.Clone();
            clone["templates"].RemoveKey(templateKey);
            keys.RemoveAt(idx);
            nextTemplateKey = keys[Math.Min(idx, keys.Count - 1)];
            removed = true;
            return clone;
        }
    }
}
