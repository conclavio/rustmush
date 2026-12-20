// Pure DOM-free Region Biome & Locality Pack Readiness Gate + 1-Click 5-Stage Healer
// for Unity Content Studio (parity with web/src/lib/content/region-biome-audit.ts — Engine #107).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public static class TacSimRegionBiomeAuditModel
    {
        public static readonly string[] ValidRegionKinds = { "surface", "orbital", "station", "system" };
        public static readonly string[] ValidLocalityKinds =
        {
            "port", "extraction", "facility", "outpost", "settlement", "depot", "relay",
        };
        public static readonly string[] Canonical2350BannedTerms =
        {
            "warp", "hyperspace", "FTL", "teleport", "alien", "android", "gravity plating", "you see",
        };
        public const string Canonical2350PovRules =
            "Present tense, no second person, no \"you see\"; no named NPCs in a room desc.";
        public const int MinGroundResolutionCm = 50;
        public const int MaxGroundResolutionCm = 10000;

        public sealed class StudioRegionBiomeFinding
        {
            public string Severity = "error";
            public string Code = string.Empty;
            public string EntryId = string.Empty;
            public bool AutoFixable;
            public string Message = string.Empty;
        }

        public sealed class StudioRegionBiomeReadinessReport
        {
            public int RegionCount;
            public int LocalityCount;
            public double TotalAreaKm2;
            public int BannedTermCount;
            public bool Has2350ThemeGuardrails;
            public int ErrorCount;
            public int WarningCount;
            public int AutoFixableCount;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public readonly List<StudioRegionBiomeFinding> Findings = new List<StudioRegionBiomeFinding>();
            public string NextPriorityAction = string.Empty;
        }

        public sealed class StudioRegionBiomeHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int SynthesizedRegions;
            public int RepairedRegions;
            public int RepairedThemes;
            public int RepairedLocalities;
            public int TotalActions;
            public StudioRegionBiomeReadinessReport BeforeReadiness;
            public StudioRegionBiomeReadinessReport AfterReadiness;
            public string Summary = string.Empty;
        }

        private static string GradeForScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static bool ContainsOrdinal(string[] arr, string val)
        {
            for (int i = 0; i < arr.Length; i++)
                if (string.Equals(arr[i], val, StringComparison.Ordinal)) return true;
            return false;
        }

        private static string HumanizeSlug(string rawId, string prefix)
        {
            string stripped = rawId != null && rawId.StartsWith(prefix, StringComparison.Ordinal)
                ? rawId.Substring(prefix.Length)
                : (rawId ?? string.Empty);
            var rawParts = stripped.Split(new[] { '_', '-', '.' }, StringSplitOptions.RemoveEmptyEntries);
            var parts = new List<string>();
            for (int i = 0; i < rawParts.Length; i++)
            {
                string p = rawParts[i].Trim();
                if (p.Length == 0) continue;
                parts.Add(char.ToUpperInvariant(p[0]) + (p.Length > 1 ? p.Substring(1) : string.Empty));
            }
            return parts.Count > 0 ? string.Join(" ", parts) : "Frontier Region";
        }

        private static bool TryParseExtent(JsonNode raw, out double x0, out double y0, out double x1, out double y1)
        {
            x0 = y0 = x1 = y1 = 0.0;
            if (raw == null || !raw.IsArray) return false;
            var arr = raw.AsArray();
            if (arr.Count != 2 || !arr[0].IsArray || !arr[1].IsArray) return false;
            var p0 = arr[0].AsArray();
            var p1 = arr[1].AsArray();
            if (p0.Count != 2 || p1.Count != 2) return false;
            if (!p0[0].IsNumber || !p0[1].IsNumber || !p1[0].IsNumber || !p1[1].IsNumber) return false;
            x0 = p0[0].AsDouble(double.NaN);
            y0 = p0[1].AsDouble(double.NaN);
            x1 = p1[0].AsDouble(double.NaN);
            y1 = p1[1].AsDouble(double.NaN);
            if (double.IsNaN(x0) || double.IsNaN(y0) || double.IsNaN(x1) || double.IsNaN(y1)) return false;
            return x1 > x0 && y1 > y0;
        }

        private static bool IsValidFootprint(JsonNode raw, bool hasExtent, double ex0, double ey0, double ex1, double ey1)
        {
            if (raw == null || !raw.IsArray) return false;
            var arr = raw.AsArray();
            if (arr.Count < 3) return false;
            double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
            double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
            for (int i = 0; i < arr.Count; i++)
            {
                if (!arr[i].IsArray) return false;
                var pt = arr[i].AsArray();
                if (pt.Count != 2 || !pt[0].IsNumber || !pt[1].IsNumber) return false;
                double x = pt[0].AsDouble(double.NaN);
                double y = pt[1].AsDouble(double.NaN);
                if (double.IsNaN(x) || double.IsNaN(y)) return false;
                if (hasExtent && (x < ex0 || x > ex1 || y < ey0 || y > ey1)) return false;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
            return maxX > minX && maxY > minY;
        }

        private static bool IsValidGroundResolution(JsonNode resNode)
        {
            if (resNode == null || !resNode.IsNumber) return false;
            double v = resNode.AsDouble(double.NaN);
            if (double.IsNaN(v) || double.IsInfinity(v) || Math.Floor(v) != v) return false;
            return v >= MinGroundResolutionCm && v <= MaxGroundResolutionCm;
        }

        private static bool Check2350Theme(JsonNode theme, out int totalTerms)
        {
            totalTerms = 0;
            if (theme == null || !theme.IsObject) return false;
            string name = theme.Str("name", string.Empty).Trim();
            string pov = theme.Str("pov_rules", string.Empty).Trim();
            var lowerSet = new HashSet<string>(StringComparer.Ordinal);
            if (theme["banned"].IsArray)
            {
                var arr = theme["banned"].AsArray();
                for (int i = 0; i < arr.Count; i++)
                {
                    string s = arr[i].AsString(string.Empty).Trim();
                    if (!string.IsNullOrEmpty(s)) lowerSet.Add(s.ToLowerInvariant());
                }
            }
            totalTerms = lowerSet.Count;
            int hits = 0;
            for (int i = 0; i < Canonical2350BannedTerms.Length; i++)
                if (lowerSet.Contains(Canonical2350BannedTerms[i].ToLowerInvariant())) hits++;
            return !string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(pov) && hits >= 4;
        }

        public static StudioRegionBiomeReadinessReport AnalyzeReadiness(JsonNode doc)
        {
            var rep = new StudioRegionBiomeReadinessReport();
            var entriesObj = doc != null && doc.IsObject && doc["entries"].IsObject ? doc["entries"].AsObject() : null;
            var regionIds = new List<string>();
            var localityIds = new List<string>();

            if (entriesObj != null)
            {
                var keys = new List<string>(entriesObj.Keys);
                keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < keys.Count; i++)
                {
                    var raw = entriesObj[keys[i]];
                    if (raw == null || !raw.IsObject || !raw["def"].IsObject) continue;
                    string k = raw.Str("kind", string.Empty);
                    if (k == "region") regionIds.Add(keys[i]);
                    else if (k == "locality") localityIds.Add(keys[i]);
                }
            }

            var extentByRegion = new Dictionary<string, double[]>(StringComparer.Ordinal);
            double totalAreaM2 = 0.0;
            bool allThemesValid = true;

            if (regionIds.Count == 0)
            {
                allThemesValid = false;
                rep.Findings.Add(new StudioRegionBiomeFinding
                {
                    Severity = "error",
                    Code = "MISSING_REGION_ENTRY",
                    EntryId = "pack",
                    AutoFixable = true,
                    Message = "Region pack contains no region entry.",
                });
            }

            for (int i = 0; i < regionIds.Count; i++)
            {
                string key = regionIds[i];
                var def = entriesObj[key]["def"];
                if (string.IsNullOrWhiteSpace(def.Str("name", string.Empty)))
                {
                    rep.Findings.Add(new StudioRegionBiomeFinding
                    {
                        Severity = "error",
                        Code = "BLANK_REGION_NAME",
                        EntryId = key,
                        AutoFixable = true,
                        Message = $"Region '{key}' has a blank display name.",
                    });
                }

                string rKind = def.Str("kind", string.Empty).Trim();
                if (!ContainsOrdinal(ValidRegionKinds, rKind))
                {
                    rep.Findings.Add(new StudioRegionBiomeFinding
                    {
                        Severity = "error",
                        Code = "INVALID_REGION_KIND",
                        EntryId = key,
                        AutoFixable = true,
                        Message = $"Region '{key}' has invalid kind '{rKind}'.",
                    });
                }

                if (!TryParseExtent(def["extent"], out double x0, out double y0, out double x1, out double y1))
                {
                    rep.Findings.Add(new StudioRegionBiomeFinding
                    {
                        Severity = "error",
                        Code = "INVALID_REGION_EXTENT",
                        EntryId = key,
                        AutoFixable = true,
                        Message = $"Region '{key}' has missing or degenerate extent bounds.",
                    });
                }
                else
                {
                    extentByRegion[key] = new[] { x0, y0, x1, y1 };
                    totalAreaM2 += (x1 - x0) * (y1 - y0);
                }

                var resNode = def["ground_resolution_cm"];
                bool resValid = IsValidGroundResolution(resNode);
                if (!resValid)
                {
                    rep.Findings.Add(new StudioRegionBiomeFinding
                    {
                        Severity = "error",
                        Code = "INVALID_GROUND_RESOLUTION",
                        EntryId = key,
                        AutoFixable = true,
                        Message = $"Region '{key}' ground_resolution_cm must be an integer between {MinGroundResolutionCm} and {MaxGroundResolutionCm}.",
                    });
                }

                var bg = def["background"];
                bool bgValid = bg != null && bg.IsObject &&
                               !string.IsNullOrWhiteSpace(bg.Str("surface", string.Empty)) &&
                               bg.Double("relief_period_cm", 0.0) > 0.0 &&
                               bg.Double("seed", 0.0) > 0.0;
                if (!bgValid)
                {
                    rep.Findings.Add(new StudioRegionBiomeFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_OR_INVALID_BACKGROUND",
                        EntryId = key,
                        AutoFixable = true,
                        Message = $"Region '{key}' is missing valid surface background relief/seed metadata.",
                    });
                }

                bool themeOk = Check2350Theme(def["theme"], out int terms);
                rep.BannedTermCount += terms;
                if (!themeOk)
                {
                    allThemesValid = false;
                    rep.Findings.Add(new StudioRegionBiomeFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_2350_THEME_GUARDRAILS",
                        EntryId = key,
                        AutoFixable = true,
                        Message = $"Region '{key}' is missing canonical TacSim 2350 theme prose guardrails.",
                    });
                }
            }

            var regionIdSet = new HashSet<string>(regionIds, StringComparer.Ordinal);
            for (int i = 0; i < localityIds.Count; i++)
            {
                string key = localityIds[i];
                var def = entriesObj[key]["def"];
                if (string.IsNullOrWhiteSpace(def.Str("name", string.Empty)))
                {
                    rep.Findings.Add(new StudioRegionBiomeFinding
                    {
                        Severity = "error",
                        Code = "LOCALITY_BLANK_NAME",
                        EntryId = key,
                        AutoFixable = true,
                        Message = $"Locality '{key}' has a blank display name.",
                    });
                }

                string lKind = def.Str("kind", string.Empty).Trim();
                if (!ContainsOrdinal(ValidLocalityKinds, lKind))
                {
                    rep.Findings.Add(new StudioRegionBiomeFinding
                    {
                        Severity = "warning",
                        Code = "LOCALITY_INVALID_KIND",
                        EntryId = key,
                        AutoFixable = true,
                        Message = $"Locality '{key}' has unrecognized kind '{lKind}'.",
                    });
                }

                string regRef = def.Str("region", string.Empty).Trim();
                if (string.IsNullOrEmpty(regRef) || !regionIdSet.Contains(regRef))
                {
                    rep.Findings.Add(new StudioRegionBiomeFinding
                    {
                        Severity = "error",
                        Code = "LOCALITY_ORPHAN_REGION_REF",
                        EntryId = key,
                        AutoFixable = true,
                        Message = $"Locality '{key}' references missing region '{regRef}'.",
                    });
                }

                bool hasExt = extentByRegion.TryGetValue(regRef, out var ext);
                if (!IsValidFootprint(def["footprint"], hasExt, hasExt ? ext[0] : 0, hasExt ? ext[1] : 0, hasExt ? ext[2] : 0, hasExt ? ext[3] : 0))
                {
                    rep.Findings.Add(new StudioRegionBiomeFinding
                    {
                        Severity = "error",
                        Code = "LOCALITY_INVALID_FOOTPRINT",
                        EntryId = key,
                        AutoFixable = true,
                        Message = $"Locality '{key}' has degenerate or out-of-extent footprint polygon.",
                    });
                }
            }

            rep.Findings.Sort((a, b) =>
            {
                int sev = (a.Severity == "error" ? 0 : 1).CompareTo(b.Severity == "error" ? 0 : 1);
                if (sev != 0) return sev;
                int c = string.CompareOrdinal(a.Code, b.Code);
                if (c != 0) return c;
                return string.CompareOrdinal(a.EntryId, b.EntryId);
            });

            int errs = 0, warns = 0, autoFix = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") errs++; else warns++;
                if (rep.Findings[i].AutoFixable) autoFix++;
            }

            int rawScore = Math.Max(0, 100 - errs * 20 - warns * 8);
            rep.RegionCount = regionIds.Count;
            rep.LocalityCount = localityIds.Count;
            rep.TotalAreaKm2 = Math.Round(totalAreaM2 / 1000000.0, 3, MidpointRounding.AwayFromZero);
            rep.Has2350ThemeGuardrails = regionIds.Count > 0 && allThemesValid;
            rep.ErrorCount = errs;
            rep.WarningCount = warns;
            rep.AutoFixableCount = autoFix;
            rep.ReadinessScore = errs > 0 ? Math.Min(rawScore, 74) : rawScore;
            rep.Grade = GradeForScore(rep.ReadinessScore);
            rep.ReadyForRelease = errs == 0 && rep.ReadinessScore >= 80;
            rep.NextPriorityAction = rep.Findings.Count > 0
                ? rep.Findings[0].Message
                : "Region biome and locality pack passes all schema and 2350 theme checks.";
            return rep;
        }

        private static JsonNode MakePair(double a, double b)
        {
            var arr = JsonNode.NewArray();
            arr.AsArray().Add(JsonNode.FromDouble(a));
            arr.AsArray().Add(JsonNode.FromDouble(b));
            return arr;
        }

        private static JsonNode MakeRectExtent(double x0, double y0, double x1, double y1)
        {
            var arr = JsonNode.NewArray();
            arr.AsArray().Add(MakePair(x0, y0));
            arr.AsArray().Add(MakePair(x1, y1));
            return arr;
        }

        private static JsonNode MakeRectFootprint(double x0, double y0, double x1, double y1)
        {
            var arr = JsonNode.NewArray();
            arr.AsArray().Add(MakePair(x0, y0));
            arr.AsArray().Add(MakePair(x1, y0));
            arr.AsArray().Add(MakePair(x1, y1));
            arr.AsArray().Add(MakePair(x0, y1));
            return arr;
        }

        public static StudioRegionBiomeHealResult HealPack(JsonNode doc)
        {
            var before = AnalyzeReadiness(doc);
            var cloned = doc != null ? doc.Clone() : JsonNode.NewObject();
            if (before.AutoFixableCount == 0 || doc == null || !doc.IsObject)
            {
                return new StudioRegionBiomeHealResult
                {
                    Doc = cloned,
                    Changed = false,
                    BeforeReadiness = before,
                    AfterReadiness = before,
                    Summary = "Region biome pack already satisfies all schema and 2350 theme checks.",
                };
            }

            var rootObj = cloned.AsObject();
            if (!rootObj.ContainsKey("entries") || !rootObj["entries"].IsObject)
                rootObj["entries"] = JsonNode.NewObject();
            var entriesObj = rootObj["entries"].AsObject();

            int synthesizedRegions = 0, repairedRegions = 0, repairedThemes = 0, repairedLocalities = 0;

            var regionIds = new List<string>();
            var allKeys = new List<string>(entriesObj.Keys);
            allKeys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < allKeys.Count; i++)
            {
                var raw = entriesObj[allKeys[i]];
                if (raw != null && raw.IsObject && raw.Str("kind", string.Empty) == "region" && raw["def"].IsObject)
                    regionIds.Add(allKeys[i]);
            }

            if (regionIds.Count == 0)
            {
                string manifestId = cloned["manifest"].IsObject ? cloned["manifest"].Str("id", string.Empty).Trim() : string.Empty;
                if (string.IsNullOrEmpty(manifestId)) manifestId = "region.custom_frontier";
                string regKey = manifestId.StartsWith("region.", StringComparison.Ordinal) ? manifestId : "region." + manifestId;

                var bg = JsonNode.NewObject();
                bg.AsObject()["surface"] = JsonNode.FromString("regolith");
                bg.AsObject()["mix"] = JsonNode.NewArray();
                bg.AsObject()["relief_cm"] = JsonNode.FromLong(0);
                bg.AsObject()["relief_period_cm"] = JsonNode.FromLong(1000);
                bg.AsObject()["seed"] = JsonNode.FromLong(2350);

                var banned = JsonNode.NewArray();
                for (int b = 0; b < Canonical2350BannedTerms.Length; b++)
                    banned.AsArray().Add(JsonNode.FromString(Canonical2350BannedTerms[b]));
                var theme = JsonNode.NewObject();
                theme.AsObject()["name"] = JsonNode.FromString("TacSim 2350");
                theme.AsObject()["banned"] = banned;
                theme.AsObject()["desc_length"] = JsonNode.FromString("medium");
                theme.AsObject()["pov_rules"] = JsonNode.FromString(Canonical2350PovRules);

                var def = JsonNode.NewObject();
                def.AsObject()["name"] = JsonNode.FromString(HumanizeSlug(regKey, "region."));
                def.AsObject()["kind"] = JsonNode.FromString("surface");
                def.AsObject()["body"] = JsonNode.FromString(regKey.StartsWith("region.", StringComparison.Ordinal) ? regKey.Substring(7) : regKey);
                def.AsObject()["extent"] = MakeRectExtent(0, 0, 400, 400);
                def.AsObject()["datum_m"] = JsonNode.FromLong(0);
                def.AsObject()["background"] = bg;
                def.AsObject()["ground_resolution_cm"] = JsonNode.FromLong(1000);
                def.AsObject()["theme"] = theme;

                var entry = JsonNode.NewObject();
                entry.AsObject()["kind"] = JsonNode.FromString("region");
                entry.AsObject()["def"] = def;
                entriesObj[regKey] = entry;
                regionIds.Add(regKey);
                synthesizedRegions++;
            }

            var extentByRegion = new Dictionary<string, double[]>(StringComparer.Ordinal);
            for (int i = 0; i < regionIds.Count; i++)
            {
                string key = regionIds[i];
                var def = entriesObj[key]["def"];
                var defObj = def.AsObject();

                if (string.IsNullOrWhiteSpace(def.Str("name", string.Empty)))
                {
                    defObj["name"] = JsonNode.FromString(HumanizeSlug(key, "region."));
                    repairedRegions++;
                }
                string rKind = def.Str("kind", string.Empty).Trim();
                if (!ContainsOrdinal(ValidRegionKinds, rKind))
                {
                    defObj["kind"] = JsonNode.FromString("surface");
                    repairedRegions++;
                }
                if (!TryParseExtent(def["extent"], out double x0, out double y0, out double x1, out double y1))
                {
                    x0 = 0; y0 = 0; x1 = 400; y1 = 400;
                    defObj["extent"] = MakeRectExtent(0, 0, 400, 400);
                    repairedRegions++;
                }
                extentByRegion[key] = new[] { x0, y0, x1, y1 };

                var resNode = def["ground_resolution_cm"];
                if (!IsValidGroundResolution(resNode))
                {
                    defObj["ground_resolution_cm"] = JsonNode.FromLong(1000);
                    repairedRegions++;
                }

                var bg = def["background"];
                string bgSurf = bg != null && bg.IsObject ? bg.Str("surface", string.Empty).Trim() : string.Empty;
                double bgPeriod = bg != null && bg.IsObject ? bg.Double("relief_period_cm", 0.0) : 0.0;
                double bgSeed = bg != null && bg.IsObject ? bg.Double("seed", 0.0) : 0.0;
                if (bg == null || !bg.IsObject || string.IsNullOrEmpty(bgSurf) || bgPeriod <= 0.0 || bgSeed <= 0.0)
                {
                    var nextBg = JsonNode.NewObject();
                    nextBg.AsObject()["surface"] = JsonNode.FromString(string.IsNullOrEmpty(bgSurf) ? "regolith" : bgSurf);
                    nextBg.AsObject()["mix"] = (bg != null && bg.IsObject && bg["mix"].IsArray) ? bg["mix"].Clone() : JsonNode.NewArray();
                    nextBg.AsObject()["relief_cm"] = JsonNode.FromDouble(bg != null && bg.IsObject ? bg.Double("relief_cm", 0.0) : 0.0);
                    nextBg.AsObject()["relief_period_cm"] = JsonNode.FromDouble(bgPeriod > 0.0 ? bgPeriod : 1000.0);
                    nextBg.AsObject()["seed"] = JsonNode.FromDouble(bgSeed > 0.0 ? bgSeed : 2350.0);
                    defObj["background"] = nextBg;
                    repairedRegions++;
                }

                if (!Check2350Theme(def["theme"], out _))
                {
                    var oldTheme = def["theme"];
                    var merged = JsonNode.NewArray();
                    var seenLower = new HashSet<string>(StringComparer.Ordinal);
                    if (oldTheme != null && oldTheme.IsObject && oldTheme["banned"].IsArray)
                    {
                        var arr = oldTheme["banned"].AsArray();
                        for (int b = 0; b < arr.Count; b++)
                        {
                            string s = arr[b].AsString(string.Empty).Trim();
                            if (!string.IsNullOrEmpty(s) && seenLower.Add(s.ToLowerInvariant()))
                                merged.AsArray().Add(JsonNode.FromString(s));
                        }
                    }
                    for (int b = 0; b < Canonical2350BannedTerms.Length; b++)
                    {
                        if (seenLower.Add(Canonical2350BannedTerms[b].ToLowerInvariant()))
                            merged.AsArray().Add(JsonNode.FromString(Canonical2350BannedTerms[b]));
                    }
                    string tName = oldTheme != null && oldTheme.IsObject ? oldTheme.Str("name", string.Empty).Trim() : string.Empty;
                    string tDesc = oldTheme != null && oldTheme.IsObject ? oldTheme.Str("desc_length", string.Empty).Trim() : string.Empty;
                    string tPov = oldTheme != null && oldTheme.IsObject ? oldTheme.Str("pov_rules", string.Empty).Trim() : string.Empty;
                    var nextTheme = JsonNode.NewObject();
                    nextTheme.AsObject()["name"] = JsonNode.FromString(string.IsNullOrEmpty(tName) ? "TacSim 2350" : tName);
                    nextTheme.AsObject()["banned"] = merged;
                    nextTheme.AsObject()["desc_length"] = JsonNode.FromString(string.IsNullOrEmpty(tDesc) ? "medium" : tDesc);
                    nextTheme.AsObject()["pov_rules"] = JsonNode.FromString(string.IsNullOrEmpty(tPov) ? Canonical2350PovRules : tPov);
                    defObj["theme"] = nextTheme;
                    repairedThemes++;
                }
            }

            string primaryRegionId = regionIds[0];
            var regionIdSet = new HashSet<string>(regionIds, StringComparer.Ordinal);
            var localityIds = new List<string>();
            for (int i = 0; i < allKeys.Count; i++)
            {
                var raw = entriesObj[allKeys[i]];
                if (raw != null && raw.IsObject && raw.Str("kind", string.Empty) == "locality" && raw["def"].IsObject)
                    localityIds.Add(allKeys[i]);
            }

            for (int i = 0; i < localityIds.Count; i++)
            {
                string key = localityIds[i];
                var def = entriesObj[key]["def"];
                var defObj = def.AsObject();
                if (string.IsNullOrWhiteSpace(def.Str("name", string.Empty)))
                {
                    defObj["name"] = JsonNode.FromString(HumanizeSlug(key, "locality."));
                    repairedLocalities++;
                }
                string lKind = def.Str("kind", string.Empty).Trim();
                if (!ContainsOrdinal(ValidLocalityKinds, lKind))
                {
                    defObj["kind"] = JsonNode.FromString("port");
                    repairedLocalities++;
                }
                string regRef = def.Str("region", string.Empty).Trim();
                if (string.IsNullOrEmpty(regRef) || !regionIdSet.Contains(regRef))
                {
                    defObj["region"] = JsonNode.FromString(primaryRegionId);
                    regRef = primaryRegionId;
                    repairedLocalities++;
                }
                var ext = extentByRegion.TryGetValue(regRef, out var foundExt) ? foundExt : new[] { 0.0, 0.0, 400.0, 400.0 };
                if (!IsValidFootprint(def["footprint"], true, ext[0], ext[1], ext[2], ext[3]))
                {
                    defObj["footprint"] = MakeRectFootprint(ext[0], ext[1], ext[2], ext[3]);
                    repairedLocalities++;
                }
            }

            int totalActions = synthesizedRegions + repairedRegions + repairedThemes + repairedLocalities;
            bool changed = totalActions > 0;
            var after = changed ? AnalyzeReadiness(cloned) : before;

            return new StudioRegionBiomeHealResult
            {
                Doc = cloned,
                Changed = changed,
                SynthesizedRegions = synthesizedRegions,
                RepairedRegions = repairedRegions,
                RepairedThemes = repairedThemes,
                RepairedLocalities = repairedLocalities,
                TotalActions = totalActions,
                BeforeReadiness = before,
                AfterReadiness = after,
                Summary = changed
                    ? $"Healed region biome pack ({totalActions} action(s): Grade {before.Grade} {before.ReadinessScore}% -> Grade {after.Grade} {after.ReadinessScore}%)."
                    : "Region biome pack already satisfies all schema and 2350 theme checks.",
            };
        }
    }
}
