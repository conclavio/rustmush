// Advice on region and locality packs. It changes nothing. Made for Unity Content Studio (parity with web/src/lib/content/region-biome-audit.ts — Engine #107).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TacSim.Core;

namespace TacSim.UI
{
    public static class TacSimRegionBiomeAuditModel
    {
        /// <summary>The kinds that `RegionDef::region_kind` takes.</summary>
        public static readonly string[] ValidRegionKinds = { "surface", "orbital", "system", "interstellar" };
        /// <summary>The resolutions that `RegionRec::validate` takes, in centimeters.</summary>
        public static readonly int[] GroundResolutionsCm = { 50, 100, 200, 500, 1000, 2500 };
        public static readonly string[] Canonical2350BannedTerms =
        {
            "warp", "hyperspace", "FTL", "teleport", "alien", "android", "gravity plating", "you see",
        };
        public const string Canonical2350PovRules =
            "Present tense, no second person, no \"you see\"; no named NPCs in a room desc.";

        public sealed class StudioRegionBiomeFinding
        {
            public string Severity = "error";
            public string Code = string.Empty;
            public string EntryId = string.Empty;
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
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public readonly List<StudioRegionBiomeFinding> Findings = new List<StudioRegionBiomeFinding>();
            public string NextPriorityAction = string.Empty;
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
            // The server's default is 1000.
            if (resNode == null || resNode.IsNull) return true;
            return resNode.IsNumber && Array.Exists(GroundResolutionsCm, cm => cm == resNode.AsDouble(double.NaN));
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
                        Message = $"Region '{key}' ground_resolution_cm must be one of {string.Join(", ", GroundResolutionsCm)}.",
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
                        Message = $"Locality '{key}' has a blank display name.",
                    });
                }

                string lKind = def.Str("kind", string.Empty).Trim();
                // A locality's kind is any word that `check_word` takes: `lot`, `district`, `port`.
                if (!Regex.IsMatch(lKind, "^[a-z0-9_.]+\\z"))
                {
                    rep.Findings.Add(new StudioRegionBiomeFinding
                    {
                        Severity = "error",
                        Code = "LOCALITY_INVALID_KIND",
                        EntryId = key,
                        Message = $"Locality '{key}' has a kind '{lKind}' that is not a lowercase word.",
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

            int errs = 0, warns = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") errs++; else warns++;
            }

            int rawScore = Math.Max(0, 100 - errs * 20 - warns * 8);
            rep.RegionCount = regionIds.Count;
            rep.LocalityCount = localityIds.Count;
            rep.TotalAreaKm2 = Math.Round(totalAreaM2 / 1000000.0, 3, MidpointRounding.AwayFromZero);
            rep.Has2350ThemeGuardrails = regionIds.Count > 0 && allThemesValid;
            rep.ErrorCount = errs;
            rep.WarningCount = warns;
            rep.ReadinessScore = errs > 0 ? Math.Min(rawScore, 74) : rawScore;
            rep.Grade = GradeForScore(rep.ReadinessScore);
            rep.ReadyForRelease = errs == 0 && rep.ReadinessScore >= 80;
            rep.NextPriorityAction = rep.Findings.Count > 0
                ? rep.Findings[0].Message
                : "Region biome and locality pack passes all schema and 2350 theme checks.";
            return rep;
        }

        // =========================================================================
        // Multi-Pack Region Biome Atlas & Celestial Body Coverage Matrix
        // (PR 264 / Engine #146)
        // =========================================================================

        public sealed class StudioRegionAtlasPackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
        }

        public sealed class StudioRegionAtlasFinding
        {
            public string Severity = "error";
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioRegionAtlasPackEntry
        {
            public string PackId = string.Empty;
            public string PrimaryRegionId = string.Empty;
            public string PrimaryName = string.Empty;
            public string Body = "unset";
            public string RegionKind = "unknown";
            public string Surface = "unset";
            public int GroundResolutionCm;
            public int RegionCount;
            public int LocalityCount;
            public double TotalAreaKm2;
            public bool Has2350ThemeGuardrails;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public int ErrorCount;
            public int WarningCount;
        }

        public sealed class StudioRegionAtlasBodySummary
        {
            public string Body = "unset";
            public int PackCount;
            public int RegionCount;
            public int LocalityCount;
            public double TotalAreaKm2;
            public readonly List<string> Surfaces = new List<string>();
            public int ReadyPackCount;
        }

        public sealed class StudioCatalogRegionAtlasReport
        {
            public int TotalPacks;
            public int ReadyPackCount;
            public int BlockedPackCount;
            public int TotalRegions;
            public int TotalLocalities;
            public int PacksWithoutLocalityCount;
            public double TotalAreaKm2;
            public int ThemeCompliantPackCount;
            public int AverageReadinessScore;
            public readonly List<string> DistinctBodies = new List<string>();
            public readonly List<string> DistinctSurfaces = new List<string>();
            public readonly List<string> DistinctRegionKinds = new List<string>();
            public readonly List<StudioRegionAtlasBodySummary> BodySummaries = new List<StudioRegionAtlasBodySummary>();
            public readonly List<StudioRegionAtlasPackEntry> Packs = new List<StudioRegionAtlasPackEntry>();
            public int ErrorCount;
            public int WarningCount;
            public int AtlasScore;
            public string Grade = "F";
            public readonly List<StudioRegionAtlasFinding> Findings = new List<StudioRegionAtlasFinding>();
            public string Summary = string.Empty;
            public string MarkdownReport = string.Empty;
        }

        private static int RoundIntAwayAtlas(double v)
        {
            return v >= 0.0 ? (int)Math.Floor(v + 0.5) : -(int)Math.Floor(-v + 0.5);
        }

        private static double Round3Atlas(double v)
        {
            return RoundIntAwayAtlas(v * 1000.0) / 1000.0;
        }

        private static string FormatAreaKm2(double v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        public static bool IsRegionBiomePackDoc(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var entries = doc["entries"];
            if (entries == null || !entries.IsObject) return false;
            bool hasRegion = false;
            foreach (var kv in entries.AsObject())
            {
                var val = kv.Value;
                if (val == null || !val.IsObject) continue;
                string kind = val.Str("kind", string.Empty);
                if (kind == "port" || kind == "route") return false;
                if (kind == "region" && val["def"].IsObject) hasRegion = true;
            }
            return hasRegion;
        }

        private sealed class BodyAccumulator
        {
            public int PackCount;
            public int RegionCount;
            public int LocalityCount;
            public double TotalAreaKm2;
            public readonly HashSet<string> Surfaces = new HashSet<string>(StringComparer.Ordinal);
            public int ReadyPackCount;
        }

        public static StudioCatalogRegionAtlasReport AuditCatalogRegionAtlas(
            IReadOnlyList<StudioRegionAtlasPackInput> inputs)
        {
            var rep = new StudioCatalogRegionAtlasReport();
            var allBodies = new HashSet<string>(StringComparer.Ordinal);
            var allSurfaces = new HashSet<string>(StringComparer.Ordinal);
            var allRegionKinds = new HashSet<string>(StringComparer.Ordinal);

            var regionIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var localityIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var bodyAgg = new Dictionary<string, BodyAccumulator>(StringComparer.Ordinal);

            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    var input = inputs[i];
                    if (input == null || !IsRegionBiomePackDoc(input.Doc)) continue;

                    var entriesObj = input.Doc["entries"].AsObject();
                    var manifest = input.Doc["manifest"];
                    string manifestId = manifest != null && manifest.IsObject ? manifest.Str("id", string.Empty).Trim() : string.Empty;

                    var regionKeys = new List<string>();
                    var localityKeys = new List<string>();
                    foreach (var kv in entriesObj)
                    {
                        if (kv.Value == null || !kv.Value.IsObject || !kv.Value["def"].IsObject) continue;
                        string knd = kv.Value.Str("kind", string.Empty);
                        if (knd == "region") regionKeys.Add(kv.Key);
                        else if (knd == "locality") localityKeys.Add(kv.Key);
                    }
                    regionKeys.Sort(StringComparer.Ordinal);
                    localityKeys.Sort(StringComparer.Ordinal);
                    if (regionKeys.Count == 0) continue;

                    string primaryRegionId = regionKeys[0];
                    var primaryDef = entriesObj[primaryRegionId]["def"];
                    string trimmedInputPackId = (input.PackId ?? string.Empty).Trim();
                    string packId = !string.IsNullOrEmpty(trimmedInputPackId)
                        ? trimmedInputPackId
                        : (!string.IsNullOrEmpty(manifestId)
                            ? manifestId
                            : (!string.IsNullOrEmpty(primaryRegionId) ? primaryRegionId : $"region_{i + 1}"));
                    string rawPrimaryName = primaryDef.Str("name", string.Empty).Trim();
                    string primaryName = string.IsNullOrEmpty(rawPrimaryName) ? primaryRegionId : rawPrimaryName;
                    string rawBody = primaryDef.Str("body", string.Empty).Trim().ToLowerInvariant();
                    string body = string.IsNullOrEmpty(rawBody) ? "unset" : rawBody;
                    string rawRegionKind = primaryDef.Str("kind", string.Empty).Trim();
                    string regionKind = string.IsNullOrEmpty(rawRegionKind) ? "unknown" : rawRegionKind;
                    var primaryBg = primaryDef["background"];
                    string rawSurface = primaryBg != null && primaryBg.IsObject
                        ? primaryBg.Str("surface", string.Empty).Trim().ToLowerInvariant()
                        : string.Empty;
                    string surface = string.IsNullOrEmpty(rawSurface) ? "unset" : rawSurface;
                    var resNode = primaryDef["ground_resolution_cm"];
                    int groundResolutionCm = resNode != null && resNode.IsNumber && !double.IsNaN(resNode.AsDouble(double.NaN)) && !double.IsInfinity(resNode.AsDouble(double.NaN))
                        ? RoundIntAwayAtlas(resNode.AsDouble(0.0))
                        : 0;

                    var packSurfaces = new HashSet<string>(StringComparer.Ordinal);
                    for (int r = 0; r < regionKeys.Count; r++)
                    {
                        string rk = regionKeys[r];
                        if (!regionIdOwners.TryGetValue(rk, out var rOwners))
                        {
                            rOwners = new List<string>();
                            regionIdOwners[rk] = rOwners;
                        }
                        rOwners.Add(packId);

                        var rDef = entriesObj[rk]["def"];
                        string rBody = rDef.Str("body", string.Empty).Trim().ToLowerInvariant();
                        if (!string.IsNullOrEmpty(rBody)) allBodies.Add(rBody);
                        string rKind = rDef.Str("kind", string.Empty).Trim();
                        if (!string.IsNullOrEmpty(rKind)) allRegionKinds.Add(rKind);
                        var rBg = rDef["background"];
                        string rSurf = rBg != null && rBg.IsObject ? rBg.Str("surface", string.Empty).Trim().ToLowerInvariant() : string.Empty;
                        if (!string.IsNullOrEmpty(rSurf))
                        {
                            allSurfaces.Add(rSurf);
                            packSurfaces.Add(rSurf);
                        }
                    }

                    for (int l = 0; l < localityKeys.Count; l++)
                    {
                        string lk = localityKeys[l];
                        if (!localityIdOwners.TryGetValue(lk, out var lOwners))
                        {
                            lOwners = new List<string>();
                            localityIdOwners[lk] = lOwners;
                        }
                        lOwners.Add(packId);
                    }

                    var readiness = AnalyzeReadiness(input.Doc);

                    if (!bodyAgg.TryGetValue(body, out var agg))
                    {
                        agg = new BodyAccumulator();
                        bodyAgg[body] = agg;
                    }
                    agg.PackCount += 1;
                    agg.RegionCount += readiness.RegionCount;
                    agg.LocalityCount += readiness.LocalityCount;
                    agg.TotalAreaKm2 += readiness.TotalAreaKm2;
                    foreach (var s in packSurfaces) agg.Surfaces.Add(s);
                    if (readiness.ReadyForRelease) agg.ReadyPackCount += 1;

                    rep.Packs.Add(new StudioRegionAtlasPackEntry
                    {
                        PackId = packId,
                        PrimaryRegionId = primaryRegionId,
                        PrimaryName = primaryName,
                        Body = body,
                        RegionKind = regionKind,
                        Surface = surface,
                        GroundResolutionCm = groundResolutionCm,
                        RegionCount = readiness.RegionCount,
                        LocalityCount = readiness.LocalityCount,
                        TotalAreaKm2 = readiness.TotalAreaKm2,
                        Has2350ThemeGuardrails = readiness.Has2350ThemeGuardrails,
                        ReadinessScore = readiness.ReadinessScore,
                        Grade = readiness.Grade,
                        ReadyForRelease = readiness.ReadyForRelease,
                        ErrorCount = readiness.ErrorCount,
                        WarningCount = readiness.WarningCount,
                    });
                }
            }

            // Sort weakest-first deterministically
            rep.Packs.Sort((a, b) =>
            {
                int c = a.ReadinessScore.CompareTo(b.ReadinessScore);
                if (c != 0) return c;
                c = a.LocalityCount.CompareTo(b.LocalityCount);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.PrimaryRegionId, b.PrimaryRegionId);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            rep.DistinctBodies.AddRange(allBodies);
            rep.DistinctBodies.Sort(StringComparer.Ordinal);
            rep.DistinctSurfaces.AddRange(allSurfaces);
            rep.DistinctSurfaces.Sort(StringComparer.Ordinal);
            rep.DistinctRegionKinds.AddRange(allRegionKinds);
            rep.DistinctRegionKinds.Sort(StringComparer.Ordinal);

            foreach (var kv in bodyAgg)
            {
                var bs = new StudioRegionAtlasBodySummary
                {
                    Body = kv.Key,
                    PackCount = kv.Value.PackCount,
                    RegionCount = kv.Value.RegionCount,
                    LocalityCount = kv.Value.LocalityCount,
                    TotalAreaKm2 = Round3Atlas(kv.Value.TotalAreaKm2),
                    ReadyPackCount = kv.Value.ReadyPackCount,
                };
                bs.Surfaces.AddRange(kv.Value.Surfaces);
                bs.Surfaces.Sort(StringComparer.Ordinal);
                rep.BodySummaries.Add(bs);
            }
            rep.BodySummaries.Sort((a, b) =>
            {
                int c = b.PackCount.CompareTo(a.PackCount);
                if (c != 0) return c;
                return string.CompareOrdinal(a.Body, b.Body);
            });

            if (rep.Packs.Count == 0)
            {
                rep.Findings.Add(new StudioRegionAtlasFinding
                {
                    Severity = "error",
                    Code = "EMPTY_REGION_ATLAS",
                    TargetId = "atlas",
                    Message = "No valid region biome packs were supplied to audit.",
                });
            }
            else
            {
                for (int i = 0; i < rep.Packs.Count; i++)
                {
                    var p = rep.Packs[i];
                    if (!p.ReadyForRelease)
                    {
                        rep.Findings.Add(new StudioRegionAtlasFinding
                        {
                            Severity = "error",
                            Code = "REGION_PACK_NOT_READY",
                            TargetId = p.PackId,
                            Message = $"Region pack '{p.PackId}' ({p.PrimaryName}) has findings to look at ({p.ErrorCount}e/{p.WarningCount}w).",
                        });
                    }
                }

                var sortedRegIds = new List<string>(regionIdOwners.Keys);
                sortedRegIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedRegIds.Count; i++)
                {
                    string rid = sortedRegIds[i];
                    var owners = regionIdOwners[rid];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioRegionAtlasFinding
                        {
                            Severity = "error",
                            Code = "DUPLICATE_REGION_ID",
                            TargetId = rid,
                            Message = $"Duplicate region entry '{rid}' declared across packs: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                var sortedLocIds = new List<string>(localityIdOwners.Keys);
                sortedLocIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedLocIds.Count; i++)
                {
                    string lid = sortedLocIds[i];
                    var owners = localityIdOwners[lid];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioRegionAtlasFinding
                        {
                            Severity = "error",
                            Code = "DUPLICATE_LOCALITY_ID",
                            TargetId = lid,
                            Message = $"Duplicate locality entry '{lid}' declared across packs: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                for (int i = 0; i < rep.Packs.Count; i++)
                {
                    var p = rep.Packs[i];
                    if (!p.Has2350ThemeGuardrails)
                    {
                        rep.Findings.Add(new StudioRegionAtlasFinding
                        {
                            Severity = "warning",
                            Code = "THEME_GUARDRAIL_GAP",
                            TargetId = p.PackId,
                            Message = $"Region pack '{p.PackId}' is missing canonical TacSim 2350 theme guardrails.",
                        });
                    }
                }

                for (int i = 0; i < rep.Packs.Count; i++)
                {
                    var p = rep.Packs[i];
                    if (p.Body == "unset")
                    {
                        rep.Findings.Add(new StudioRegionAtlasFinding
                        {
                            Severity = "warning",
                            Code = "UNSET_CELESTIAL_BODY",
                            TargetId = p.PackId,
                            Message = $"Region pack '{p.PackId}' does not declare a celestial body.",
                        });
                    }
                }

                for (int i = 0; i < rep.Packs.Count; i++)
                {
                    var p = rep.Packs[i];
                    if (p.LocalityCount == 0)
                    {
                        rep.Findings.Add(new StudioRegionAtlasFinding
                        {
                            Severity = "warning",
                            Code = "PACK_WITHOUT_LOCALITY",
                            TargetId = p.PackId,
                            Message = $"Region pack '{p.PackId}' defines zero localities; add a port, depot, relay, or outpost footprint.",
                        });
                    }
                }

                if (rep.Packs.Count >= 2 && rep.DistinctSurfaces.Count < 2)
                {
                    string surfTxt = rep.DistinctSurfaces.Count > 0 ? string.Join(", ", rep.DistinctSurfaces) : "none";
                    rep.Findings.Add(new StudioRegionAtlasFinding
                    {
                        Severity = "warning",
                        Code = "NARROW_SURFACE_BIOME_VARIETY",
                        TargetId = "atlas",
                        Message = $"Atlas packs share only {rep.DistinctSurfaces.Count} surface biome ({surfTxt}); diversify with rock, ice, or sand terrains.",
                    });
                }

                if (rep.Packs.Count >= 2 && rep.DistinctBodies.Count < 2)
                {
                    string bodyTxt = rep.DistinctBodies.Count > 0 ? string.Join(", ", rep.DistinctBodies) : "none";
                    rep.Findings.Add(new StudioRegionAtlasFinding
                    {
                        Severity = "warning",
                        Code = "NARROW_BODY_COVERAGE",
                        TargetId = "atlas",
                        Message = $"Atlas covers only {rep.DistinctBodies.Count} celestial body ({bodyTxt}); expand across Belt, Mars, or outer bodies.",
                    });
                }
            }

            int readyCount = 0;
            int totalRegions = 0;
            int totalLocalities = 0;
            int packsWithoutLocality = 0;
            double areaSum = 0.0;
            int themeCompliant = 0;
            int sumReadiness = 0;
            for (int i = 0; i < rep.Packs.Count; i++)
            {
                var p = rep.Packs[i];
                if (p.ReadyForRelease) readyCount += 1;
                totalRegions += p.RegionCount;
                totalLocalities += p.LocalityCount;
                if (p.LocalityCount == 0) packsWithoutLocality += 1;
                areaSum += p.TotalAreaKm2;
                if (p.Has2350ThemeGuardrails) themeCompliant += 1;
                sumReadiness += p.ReadinessScore;
            }

            rep.TotalPacks = rep.Packs.Count;
            rep.ReadyPackCount = readyCount;
            rep.BlockedPackCount = rep.TotalPacks - readyCount;
            rep.TotalRegions = totalRegions;
            rep.TotalLocalities = totalLocalities;
            rep.PacksWithoutLocalityCount = packsWithoutLocality;
            rep.TotalAreaKm2 = Round3Atlas(areaSum);
            rep.ThemeCompliantPackCount = themeCompliant;
            rep.AverageReadinessScore = rep.TotalPacks == 0 ? 0 : RoundIntAwayAtlas(sumReadiness / (double)rep.TotalPacks);

            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") rep.ErrorCount += 1;
                else rep.WarningCount += 1;
            }

            rep.AtlasScore = rep.TotalPacks == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - rep.ErrorCount * 18 - rep.WarningCount * 6));
            rep.Grade = GradeForScore(rep.AtlasScore);

            string totalAreaStr = FormatAreaKm2(rep.TotalAreaKm2);
            rep.Summary = $"Region Atlas advice {rep.AtlasScore}% · {rep.TotalPacks} pack(s) · {rep.DistinctBodies.Count} body(ies) · {rep.DistinctSurfaces.Count} surface(s) · {rep.TotalLocalities} locality(ies) · {totalAreaStr} km² · {rep.ErrorCount}e/{rep.WarningCount}w";

            var sb = new StringBuilder();
            sb.Append("## Region Biome Atlas & Celestial Body Coverage Matrix\n\n");
            sb.Append($"- **Advice score:** {rep.AtlasScore}% — {rep.ErrorCount} error(s), {rep.WarningCount} warning(s)\n");
            sb.Append($"- **Atlas Footprint:** {rep.TotalPacks} pack(s) · {rep.TotalRegions} region(s) · {rep.TotalLocalities} locality(ies) · {totalAreaStr} km² · average advice score {rep.AverageReadinessScore}%\n");
            sb.Append($"- **Celestial Bodies:** {rep.DistinctBodies.Count} ({(rep.DistinctBodies.Count > 0 ? string.Join(", ", rep.DistinctBodies) : "none")})\n");
            sb.Append($"- **Surface Biomes:** {rep.DistinctSurfaces.Count} ({(rep.DistinctSurfaces.Count > 0 ? string.Join(", ", rep.DistinctSurfaces) : "none")})\n");
            sb.Append($"- **2350 Guardrails:** {rep.ThemeCompliantPackCount}/{rep.TotalPacks} compliant");

            if (rep.BodySummaries.Count > 0)
            {
                sb.Append("\n\n### Celestial Body Coverage\n\n");
                sb.Append("| Body | Packs | Regions | Localities | Area (km²) | Surfaces |\n");
                sb.Append("| :--- | :---: | :---: | :---: | :---: | :--- |");
                for (int i = 0; i < rep.BodySummaries.Count; i++)
                {
                    var b = rep.BodySummaries[i];
                    string surfCol = b.Surfaces.Count > 0 ? string.Join(", ", b.Surfaces) : "unset";
                    sb.Append($"\n| `{b.Body}` | {b.PackCount} | {b.RegionCount} | {b.LocalityCount} | {FormatAreaKm2(b.TotalAreaKm2)} | {surfCol} |");
                }
            }

            if (rep.Packs.Count > 0)
            {
                sb.Append("\n\n### Region Packs (Weakest First)\n\n");
                sb.Append("| Pack | Body | Kind | Surface | Localities | Area (km²) | 2350 | Advice score |\n");
                sb.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rep.Packs.Count; i++)
                {
                    var p = rep.Packs[i];
                    sb.Append($"\n| `{p.PackId}` ({p.PrimaryName}) | {p.Body} | {p.RegionKind} | {p.Surface} | {p.LocalityCount} | {FormatAreaKm2(p.TotalAreaKm2)} | {(p.Has2350ThemeGuardrails ? "OK" : "Gap")} | {p.ReadinessScore}% |");
                }
            }

            if (rep.Findings.Count > 0)
            {
                sb.Append("\n\n### Findings\n");
                for (int i = 0; i < rep.Findings.Count; i++)
                {
                    var f = rep.Findings[i];
                    sb.Append($"\n- **[{f.Severity.ToUpperInvariant()} / {f.Code}]** {f.Message}");
                }
            }

            rep.MarkdownReport = sb.ToString();
            return rep;
        }
    }
}
