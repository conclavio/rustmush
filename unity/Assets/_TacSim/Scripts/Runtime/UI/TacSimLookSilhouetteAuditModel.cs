// Unity Content Studio Unit Look Paper-Doll & Sprite Sheet Silhouette, Palette
// Contrast & Frame Auto-Center Auditor — parity with
// web/src/lib/content/look-silhouette-audit.ts (PR 49).
using System;
using System.Collections.Generic;
using System.Globalization;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioLookSilhouetteFinding
    {
        public string Severity = "warn";
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioFacingSilhouetteMetrics
    {
        public string Facing = string.Empty;
        public int FillPct;
        public int TeamColorPct;
        public int BboxWidth;
        public int BboxHeight;
        public int OffsetX;
        public int OffsetY;
        public bool IsEmpty;
    }

    public sealed class StudioLookSilhouetteAuditReport
    {
        public bool HasDoll;
        public int DollFillPct;
        public int DollSymmetryPct = 100;
        public int DollOffsetX;
        public int DollOffsetY;
        public bool HasSprites;
        public int DefinedFacingCount;
        public readonly List<StudioFacingSilhouetteMetrics> FacingMetrics = new List<StudioFacingSilhouetteMetrics>();
        public double LuminanceSpan;
        public int TeamPixelSharePct;
        public int FillConsistencySpreadPct;
        public int ReadabilityScore = 100;
        public readonly List<StudioLookSilhouetteFinding> Findings = new List<StudioLookSilhouetteFinding>();
        public int ErrorCount;
        public int WarningCount;
    }

    public sealed class StudioLookVisualReadinessReport
    {
        public StudioLookSilhouetteAuditReport Audit;
        public int ReadinessScore = 100;
        public string Grade = "A";
        public bool ReadyForRelease = true;
        public bool HasModel;
        public bool ModelValid = true;
        public readonly List<string> MissingRequiredFacings = new List<string>();
        public int EmptyFacingCount;
        public int OffCenterFacingCount;
        public readonly List<string> UnknownPaletteGlyphs = new List<string>();
        public int AutoFixableCount;
        public int ManualActionCount;
        public string NextPriorityAction = "Visual readiness checks passed";
    }

    public sealed class StudioLookVisualHealResult
    {
        public JsonNode Doc;
        public bool Changed;
        public int TotalFixes;
        public bool ModelRepaired;
        public bool ModelSizeSnapped;
        public bool DollCentered;
        public bool DollMirrored;
        public int UnknownGlyphsRegistered;
        public int EmptyFacingsRepaired;
        public int MissingFacingsSeeded;
        public int SpriteFramesCentered;
        public bool TeamLiveryBoosted;
        public bool ContrastEnhanced;
        public int BeforeScore;
        public int AfterScore;
        public string Summary = string.Empty;
    }

    public static class TacSimLookSilhouetteAuditModel
    {
        private static readonly string[] AllFacings =
        {
            "front", "front_right", "right", "rear_right",
            "rear", "rear_left", "left", "front_left"
        };

        private static readonly string[] RequiredFacings = { "front", "rear", "right" };

        private static readonly HashSet<string> KnownSpriteMaterials = new HashSet<string>(StringComparer.Ordinal)
        {
            "team-dark", "team", "team-light", "black",
            "steel-dark", "steel", "steel-light", "pale",
            "rubber", "rubber-light", "lamp"
        };

        private static readonly Dictionary<char, string> DefaultGlyphMaterial = new Dictionary<char, string>
        {
            ['d'] = "team-dark",
            ['t'] = "team",
            ['l'] = "team-light",
            ['k'] = "black",
            ['s'] = "steel-dark",
            ['m'] = "steel",
            ['h'] = "steel-light",
            ['p'] = "pale",
            ['r'] = "rubber",
            ['u'] = "rubber-light",
            ['g'] = "lamp"
        };

        private const string FreeGlyphPool = "kptlhdmrsug0123456789abcdefijnoqvwxyz";

        private static readonly HashSet<string> AutoFixableCodes = new HashSet<string>(StringComparer.Ordinal)
        {
            "OFF_CENTER_DOLL",
            "LOW_DOLL_SYMMETRY",
            "UNKNOWN_BAKED_MODEL",
            "MODEL_SIZE_MISMATCH",
            "UNKNOWN_PALETTE_GLYPH",
            "EMPTY_SPRITE_FRAME",
            "OFF_CENTER_SPRITE",
            "LOW_PALETTE_CONTRAST",
            "LOW_TEAM_LIVERY_SHARE"
        };

        /// <summary>Relative sRGB luminance matching web look-silhouette-audit.ts `relativeLuminance(resolveMaterialColor(m, "cobalt"))`.</summary>
        private static double MaterialRelativeLuminance(string material)
        {
            if (string.IsNullOrEmpty(material) || !KnownSpriteMaterials.Contains(material))
                return 0.5;
            var c = TacSimSpriteSheetModel.ResolveMaterialColor(material, "cobalt");
            return 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b;
        }

        private struct GridGeom
        {
            public int Opaque;
            public int Total;
            public int MinX, MaxX, MinY, MaxY;
            public int OffsetX, OffsetY;
            public int SymmetryPct;
        }

        public static StudioLookSilhouetteAuditReport Audit(JsonNode doc, IReadOnlyList<StudioModelCatalogEntry> models = null)
        {
            var rep = new StudioLookSilhouetteAuditReport();
            if (doc == null || !doc.IsObject) return rep;

            // Paper-doll
            var doll = doc["doll"];
            if (doll.IsObject && doll["rows"].IsArray)
            {
                var rows = ExtractStrings(doll["rows"]);
                int h = rows.Count;
                int w = MaxRowWidth(rows);
                if (w > 0 && h > 0)
                {
                    rep.HasDoll = true;
                    var g = AnalyzeGrid(rows, w, h);
                    rep.DollFillPct = (int)Math.Round(g.Opaque * 100.0 / Math.Max(1, g.Total), MidpointRounding.AwayFromZero);
                    rep.DollSymmetryPct = g.SymmetryPct;
                    rep.DollOffsetX = g.OffsetX;
                    rep.DollOffsetY = g.OffsetY;

                    if (Math.Abs(g.OffsetX) >= 2 || Math.Abs(g.OffsetY) >= 2)
                        AddFinding(rep, "warn", "OFF_CENTER_DOLL", $"Paper-doll silhouette is off-center by ({g.OffsetX}, {g.OffsetY}) px.");
                    if (g.Opaque > 0 && g.SymmetryPct < 75)
                        AddFinding(rep, "warn", "LOW_DOLL_SYMMETRY", $"Paper-doll horizontal silhouette symmetry is {g.SymmetryPct}%.");
                }
            }

            // Baked model check
            string modelId = doc.Str("model", string.Empty).Trim();
            if (!string.IsNullOrEmpty(modelId) && models != null && models.Count > 0)
            {
                StudioModelCatalogEntry matched = null;
                for (int i = 0; i < models.Count; i++)
                {
                    if (string.Equals(models[i].Id, modelId, StringComparison.Ordinal))
                    {
                        matched = models[i];
                        break;
                    }
                }
                if (matched == null)
                {
                    AddFinding(rep, "error", "UNKNOWN_BAKED_MODEL", $"Assigned baked model '{modelId}' is not in catalog.");
                }
                else if (matched.SizeWidthCm > 0 && matched.SizeHeightCm > 0 && doc["size_cm"].IsArray && doc["size_cm"].Count >= 2)
                {
                    long lw = Math.Max(0L, doc["size_cm"][0].AsLong());
                    long lh = Math.Max(0L, doc["size_cm"][1].AsLong());
                    long mw = matched.SizeWidthCm;
                    long mh = matched.SizeHeightCm;
                    if (lw > 0 && lh > 0)
                    {
                        bool heightRefused = Math.Abs(mh - lh) * 50L > lh;
                        bool widthRefused = mw * 2L < lw || mw > lw * 2L;
                        if (heightRefused || widthRefused)
                            AddFinding(rep, "error", "MODEL_SIZE_MISMATCH", $"Look dimensions ({lw}x{lh} cm) violate canonical model bounds for '{modelId}' ({mw}x{mh} cm; height within 2%, width within 0.5x-2x).");
                    }
                }
            }

            // Sprite sheet
            var sprites = doc["sprites"];
            if (sprites.IsObject && sprites["size"].IsArray && sprites["size"].Count >= 2)
            {
                int sW = sprites["size"][0].AsInt();
                int sH = sprites["size"][1].AsInt();
                if (sW > 0 && sH > 0)
                {
                    rep.HasSprites = true;
                    var matByGlyph = new Dictionary<char, string>();
                    if (sprites["palette"].IsObject)
                    {
                        foreach (var pk in sprites["palette"].AsObject())
                        {
                            if (!string.IsNullOrEmpty(pk.Key) && pk.Value.Kind == JsonKind.String)
                                matByGlyph[pk.Key[0]] = pk.Value.AsString();
                        }
                    }

                    var usedMats = new HashSet<string>(StringComparer.Ordinal);
                    int totalOpaque = 0, totalTeam = 0;
                    int minFill = 100, maxFill = 0, nonEmptyFacings = 0;

                    var facings = sprites["facings"];
                    if (facings.IsObject)
                    {
                        for (int i = 0; i < AllFacings.Length; i++)
                        {
                            string fn = AllFacings[i];
                            var fm = facings[fn];
                            if (!fm.IsObject) continue;
                            rep.DefinedFacingCount++;

                            var stillRows = ExtractStrings(fm["still"]);
                            var g = AnalyzeGrid(stillRows, sW, sH);
                            int fillPct = (int)Math.Round(g.Opaque * 100.0 / Math.Max(1, g.Total), MidpointRounding.AwayFromZero);

                            int facingTeam = 0;
                            var unknownGlyphs = new HashSet<char>();
                            for (int y = 0; y < sH; y++)
                            {
                                string row = y < stillRows.Count ? stillRows[y] : string.Empty;
                                for (int x = 0; x < sW; x++)
                                {
                                    char ch = x < row.Length ? row[x] : '.';
                                    if (!IsOpaque(ch)) continue;
                                    if (matByGlyph.TryGetValue(ch, out string mat))
                                    {
                                        usedMats.Add(mat);
                                        if (mat == "team" || mat == "team-dark" || mat == "team-light")
                                        {
                                            facingTeam++;
                                            totalTeam++;
                                        }
                                    }
                                    else
                                    {
                                        unknownGlyphs.Add(ch);
                                    }
                                }
                            }
                            if (unknownGlyphs.Count > 0)
                            {
                                var sortedGlyphs = new List<string>();
                                foreach (char ug in unknownGlyphs) sortedGlyphs.Add(ug.ToString());
                                sortedGlyphs.Sort(StringComparer.Ordinal);
                                AddFinding(rep, "error", "UNKNOWN_PALETTE_GLYPH", $"Sprite facing '{fn}' still frame uses glyph(s) absent from sprites.palette: {string.Join(", ", sortedGlyphs)}.");
                            }

                            int teamPct = g.Opaque > 0 ? (int)Math.Round(facingTeam * 100.0 / g.Opaque, MidpointRounding.AwayFromZero) : 0;
                            rep.FacingMetrics.Add(new StudioFacingSilhouetteMetrics
                            {
                                Facing = fn,
                                FillPct = fillPct,
                                TeamColorPct = teamPct,
                                BboxWidth = g.Opaque > 0 ? g.MaxX - g.MinX + 1 : 0,
                                BboxHeight = g.Opaque > 0 ? g.MaxY - g.MinY + 1 : 0,
                                OffsetX = g.OffsetX,
                                OffsetY = g.OffsetY,
                                IsEmpty = g.Opaque == 0,
                            });

                            totalOpaque += g.Opaque;
                            if (g.Opaque == 0)
                            {
                                AddFinding(rep, "error", "EMPTY_SPRITE_FRAME", $"Sprite facing '{fn}' still frame is empty.");
                            }
                            else
                            {
                                nonEmptyFacings++;
                                if (fillPct < minFill) minFill = fillPct;
                                if (fillPct > maxFill) maxFill = fillPct;
                                if (Math.Abs(g.OffsetX) >= 2)
                                    AddFinding(rep, "warn", "OFF_CENTER_SPRITE", $"Sprite facing '{fn}' is horizontally off-center by {g.OffsetX} px.");
                            }
                        }
                    }

                    if (usedMats.Count > 0)
                    {
                        double minLum = 1.0, maxLum = 0.0;
                        foreach (var m in usedMats)
                        {
                            double lum = MaterialRelativeLuminance(m);
                            if (lum < minLum) minLum = lum;
                            if (lum > maxLum) maxLum = lum;
                        }
                        rep.LuminanceSpan = Math.Round(maxLum - minLum, 2, MidpointRounding.AwayFromZero);
                        if (usedMats.Count >= 2 && rep.LuminanceSpan < 0.18)
                            AddFinding(rep, "warn", "LOW_PALETTE_CONTRAST", string.Format(CultureInfo.InvariantCulture, "Used sprite materials have low contrast span ({0:0.##}).", rep.LuminanceSpan));
                    }

                    rep.TeamPixelSharePct = totalOpaque > 0 ? (int)Math.Round(totalTeam * 100.0 / totalOpaque, MidpointRounding.AwayFromZero) : 0;
                    if (totalOpaque > 0 && rep.TeamPixelSharePct < 8)
                        AddFinding(rep, "warn", "LOW_TEAM_LIVERY_SHARE", $"Team-tinted pixels cover only {rep.TeamPixelSharePct}% of sprite.");

                    if (nonEmptyFacings >= 2)
                    {
                        rep.FillConsistencySpreadPct = maxFill - minFill;
                        if (rep.FillConsistencySpreadPct > 35)
                            AddFinding(rep, "warn", "FACING_SILHOUETTE_DRIFT", $"Sprite fill ratio swings by {rep.FillConsistencySpreadPct}% across facings.");
                    }
                }
            }

            rep.ReadabilityScore = Math.Max(0, 100 - rep.ErrorCount * 20 - rep.WarningCount * 8);
            return rep;
        }

        public static JsonNode AutoCenterLookFrames(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();

            var doll = next["doll"];
            if (doll.IsObject && doll["rows"].IsArray)
            {
                var rows = ExtractStrings(doll["rows"]);
                int h = rows.Count;
                int w = MaxRowWidth(rows);
                if (w > 0 && h > 0 && TryCenterGrid(rows, w, h, out var centered, out _, out _))
                {
                    doll["rows"] = ToJsonStringArray(centered);
                    fixedCount++;
                }
            }

            var sprites = next["sprites"];
            if (sprites.IsObject && sprites["size"].IsArray && sprites["size"].Count >= 2 && sprites["facings"].IsObject)
            {
                int sW = sprites["size"][0].AsInt();
                int sH = sprites["size"][1].AsInt();
                if (sW > 0 && sH > 0)
                {
                    int? anchorDx = null;
                    foreach (var kv in sprites["facings"].AsObject())
                    {
                        var fm = kv.Value;
                        if (!fm.IsObject) continue;
                        int facingDx = 0;
                        if (fm["still"].IsArray && TryCenterGrid(ExtractStrings(fm["still"]), sW, sH, out var cStill, out int dx, out _, centerY: false))
                        {
                            fm["still"] = ToJsonStringArray(cStill);
                            facingDx = dx;
                            fixedCount++;
                            if (string.Equals(kv.Key, "front", StringComparison.Ordinal) || !anchorDx.HasValue)
                                anchorDx = dx;
                            if (fm["muzzles"].IsObject)
                            {
                                var muzzlesObj = fm["muzzles"].AsObject();
                                var muzzleKeys = new List<string>(muzzlesObj.Keys);
                                for (int k = 0; k < muzzleKeys.Count; k++)
                                {
                                    string mKey = muzzleKeys[k];
                                    var pair = muzzlesObj[mKey].AsArray();
                                    if (pair != null && pair.Count >= 2)
                                    {
                                        int mx = Math.Max(0, Math.Min(sW - 1, pair[0].AsInt(0) + dx));
                                        int my = Math.Max(0, Math.Min(sH - 1, pair[1].AsInt(0)));
                                        var shifted = JsonNode.NewArray();
                                        shifted.Add(JsonNode.FromLong(mx));
                                        shifted.Add(JsonNode.FromLong(my));
                                        muzzlesObj[mKey] = shifted;
                                    }
                                }
                            }
                        }
                        if (fm["moving"].IsArray)
                        {
                            var mov = fm["moving"].AsArray();
                            for (int i = 0; i < mov.Count; i++)
                            {
                                if (!mov[i].IsArray) continue;
                                var mRows = ExtractStrings(mov[i]);
                                bool ok = facingDx != 0
                                    ? TryShiftGrid(mRows, sW, sH, facingDx, 0, out var cMov)
                                    : TryCenterGrid(mRows, sW, sH, out cMov, out _, out _, centerY: false);
                                if (ok)
                                {
                                    mov[i] = ToJsonStringArray(cMov);
                                    fixedCount++;
                                }
                            }
                        }
                        if (fm["wreck"].IsArray)
                        {
                            var wRows = ExtractStrings(fm["wreck"]);
                            bool ok = facingDx != 0
                                ? TryShiftGrid(wRows, sW, sH, facingDx, 0, out var cWreck)
                                : TryCenterGrid(wRows, sW, sH, out cWreck, out _, out _, centerY: false);
                            if (ok)
                            {
                                fm["wreck"] = ToJsonStringArray(cWreck);
                                fixedCount++;
                            }
                        }
                    }
                    if (sprites["wreck"].IsArray)
                    {
                        var wArr = sprites["wreck"].AsArray();
                        for (int i = 0; i < wArr.Count; i++)
                        {
                            if (!wArr[i].IsArray) continue;
                            var wRows = ExtractStrings(wArr[i]);
                            bool ok = anchorDx.HasValue && anchorDx.Value != 0
                                ? TryShiftGrid(wRows, sW, sH, anchorDx.Value, 0, out var cWreck)
                                : TryCenterGrid(wRows, sW, sH, out cWreck, out _, out _, centerY: false);
                            if (ok)
                            {
                                wArr[i] = ToJsonStringArray(cWreck);
                                fixedCount++;
                            }
                        }
                    }
                    if (anchorDx.HasValue && anchorDx.Value != 0 && sprites["anchor"].IsArray && sprites["anchor"].Count >= 2)
                    {
                        int baseAx = sprites["anchor"][0].AsInt(0);
                        int baseAy = sprites["anchor"][1].AsInt(0);
                        int nextAx = Math.Max(0, Math.Min(sW - 1, baseAx + anchorDx.Value));
                        int nextAy = Math.Max(0, Math.Min(sH - 1, baseAy));
                        if (nextAx != baseAx)
                        {
                            var nextAnchor = JsonNode.NewArray();
                            nextAnchor.Add(JsonNode.FromLong(nextAx));
                            nextAnchor.Add(JsonNode.FromLong(nextAy));
                            sprites["anchor"] = nextAnchor;
                        }
                    }
                }
            }

            return fixedCount > 0 ? next : doc;
        }

        public static JsonNode SyncLookSizeToModel(JsonNode doc, IReadOnlyList<StudioModelCatalogEntry> models, out bool changed)
        {
            changed = false;
            if (doc == null || !doc.IsObject || models == null || models.Count == 0) return doc;
            string modelId = doc.Str("model", string.Empty).Trim();
            if (string.IsNullOrEmpty(modelId)) return doc;
            StudioModelCatalogEntry matched = null;
            for (int i = 0; i < models.Count; i++)
            {
                if (string.Equals(models[i].Id, modelId, StringComparison.Ordinal)) { matched = models[i]; break; }
            }
            if (matched == null || matched.SizeWidthCm <= 0 || matched.SizeHeightCm <= 0) return doc;
            var cur = doc["size_cm"].AsArray();
            if (cur != null && cur.Count >= 2 && cur[0].AsLong() == matched.SizeWidthCm && cur[1].AsLong() == matched.SizeHeightCm)
                return doc;
            var next = doc.Clone();
            var sz = JsonNode.NewArray();
            sz.Add(JsonNode.FromLong(matched.SizeWidthCm));
            sz.Add(JsonNode.FromLong(matched.SizeHeightCm));
            next["size_cm"] = sz;
            changed = true;
            return next;
        }

        private static bool IsTeamSpriteMaterial(string mat)
        {
            return string.Equals(mat, "team", StringComparison.Ordinal)
                || string.Equals(mat, "team-dark", StringComparison.Ordinal)
                || string.Equals(mat, "team-light", StringComparison.Ordinal);
        }

        private static string GradeFromScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 65) return "C";
            if (score >= 50) return "D";
            return "F";
        }

        private static string OppositeHorizontalFacing(string facing)
        {
            switch (facing)
            {
                case "right": return "left";
                case "left": return "right";
                case "front_right": return "front_left";
                case "front_left": return "front_right";
                case "rear_right": return "rear_left";
                case "rear_left": return "rear_right";
                default: return null;
            }
        }

        private static List<string> PadOrCropRows(List<string> rows, int width, int height)
        {
            var result = new List<string>(height);
            for (int y = 0; y < height; y++)
            {
                string src = y < rows.Count ? (rows[y] ?? string.Empty) : string.Empty;
                if (src.Length >= width)
                    result.Add(src.Substring(0, width));
                else
                    result.Add(src + new string('.', width - src.Length));
            }
            return result;
        }

        private static List<string> MirrorSpriteRowsHorizontally(List<string> rows, int width, int height)
        {
            var padded = PadOrCropRows(rows, width, height);
            var mirrored = new List<string>(height);
            var buf = new char[width];
            for (int y = 0; y < height; y++)
            {
                string row = padded[y];
                for (int x = 0; x < width; x++)
                    buf[x] = row[width - 1 - x];
                mirrored.Add(new string(buf));
            }
            return mirrored;
        }

        private struct RawDollLegendItem
        {
            public char Glyph;
            public string Section;
            public string Facet;
        }

        private static List<RawDollLegendItem> ParseRawDollLegend(JsonNode legendNode)
        {
            var list = new List<RawDollLegendItem>();
            if (legendNode == null || !legendNode.IsObject) return list;
            foreach (var kv in legendNode.AsObject())
            {
                if (string.IsNullOrEmpty(kv.Key) || kv.Key.Length != 1) continue;
                char glyph = kv.Key[0];
                if (kv.Value.IsArray)
                {
                    var arr = kv.Value.AsArray();
                    string sec = arr.Count >= 1 && arr[0].Kind == JsonKind.String ? arr[0].AsString().Trim() : string.Empty;
                    string fac = arr.Count >= 2 && arr[1].Kind == JsonKind.String ? arr[1].AsString().Trim() : string.Empty;
                    list.Add(new RawDollLegendItem { Glyph = glyph, Section = sec, Facet = fac });
                }
                else if (kv.Value.IsObject)
                {
                    string sec = kv.Value.Str("section", string.Empty).Trim();
                    string fac = kv.Value.Str("facet", string.Empty).Trim();
                    list.Add(new RawDollLegendItem { Glyph = glyph, Section = sec, Facet = fac });
                }
            }
            return list;
        }

        private static string MirrorDollSideToken(string section)
        {
            if (section.StartsWith("left_", StringComparison.Ordinal)) return "right_" + section.Substring(5);
            if (section.StartsWith("right_", StringComparison.Ordinal)) return "left_" + section.Substring(6);
            if (section.StartsWith("port_", StringComparison.Ordinal)) return "starboard_" + section.Substring(5);
            if (section.StartsWith("starboard_", StringComparison.Ordinal)) return "port_" + section.Substring(10);
            return section;
        }

        private static string MirrorDollFacetToken(string facet)
        {
            if (string.Equals(facet, "left", StringComparison.Ordinal)) return "right";
            if (string.Equals(facet, "right", StringComparison.Ordinal)) return "left";
            if (string.Equals(facet, "port", StringComparison.Ordinal)) return "starboard";
            if (string.Equals(facet, "starboard", StringComparison.Ordinal)) return "port";
            return facet;
        }

        private static char ExpectedRawDollMirrorGlyph(List<RawDollLegendItem> legend, char glyph)
        {
            if (!IsOpaque(glyph)) return '.';
            int foundIdx = -1;
            for (int i = 0; i < legend.Count; i++)
            {
                if (legend[i].Glyph == glyph) { foundIdx = i; break; }
            }
            if (foundIdx < 0) return glyph;
            var item = legend[foundIdx];
            string mSec = MirrorDollSideToken(item.Section);
            string mFac = MirrorDollFacetToken(item.Facet);
            if (!string.Equals(mSec, item.Section, StringComparison.Ordinal) || !string.Equals(mFac, item.Facet, StringComparison.Ordinal))
            {
                for (int i = 0; i < legend.Count; i++)
                {
                    if (string.Equals(legend[i].Section, mSec, StringComparison.Ordinal) &&
                        string.Equals(legend[i].Facet, mFac, StringComparison.Ordinal))
                    {
                        return legend[i].Glyph;
                    }
                }
            }
            return glyph;
        }

        private static bool TryMirrorRawDollRows(List<string> rows, int width, int height, JsonNode legendNode, out List<string> mirrored)
        {
            mirrored = new List<string>(rows);
            if (width <= 1 || height <= 0) return false;
            var legend = ParseRawDollLegend(legendNode);
            var padded = PadOrCropRows(rows, width, height);
            int half = width / 2;
            bool changed = false;
            var outRows = new List<string>(height);

            for (int y = 0; y < height; y++)
            {
                string src = padded[y];
                var chars = src.ToCharArray();
                int leftOpaque = 0;
                int rightOpaque = 0;
                for (int x = 0; x < half; x++)
                {
                    if (IsOpaque(chars[x])) leftOpaque++;
                    if (IsOpaque(chars[width - 1 - x])) rightOpaque++;
                }
                if (leftOpaque == 0 && rightOpaque > 0)
                {
                    for (int x = 0; x < half; x++)
                        chars[x] = ExpectedRawDollMirrorGlyph(legend, chars[width - 1 - x]);
                }
                else
                {
                    for (int x = 0; x < half; x++)
                        chars[width - 1 - x] = ExpectedRawDollMirrorGlyph(legend, chars[x]);
                }
                string nextRow = new string(chars);
                if (!string.Equals(nextRow, src, StringComparison.Ordinal)) changed = true;
                outRows.Add(nextRow);
            }
            mirrored = outRows;
            return changed;
        }

        private static char EnsurePaletteGlyph(Dictionary<string, JsonNode> paletteObj, Func<string, bool> matcher, char preferredGlyph, string fallbackMaterial)
        {
            var keys = new List<string>(paletteObj.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                if (k.Length == 1 && paletteObj[k].Kind == JsonKind.String && matcher(paletteObj[k].AsString()))
                    return k[0];
            }
            string prefKey = preferredGlyph.ToString();
            if (!paletteObj.ContainsKey(prefKey))
            {
                paletteObj[prefKey] = JsonNode.FromString(fallbackMaterial);
                return preferredGlyph;
            }
            for (int i = 0; i < FreeGlyphPool.Length; i++)
            {
                string cand = FreeGlyphPool[i].ToString();
                if (!paletteObj.ContainsKey(cand))
                {
                    paletteObj[cand] = JsonNode.FromString(fallbackMaterial);
                    return FreeGlyphPool[i];
                }
            }
            paletteObj[prefKey] = JsonNode.FromString(fallbackMaterial);
            return preferredGlyph;
        }

        private static List<string> BuildMinimalStarterStill(int width, int height, int anchorY, char fillGlyph, char outlineGlyph)
        {
            var grid = new char[height, width];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++) grid[y, x] = '.';
            int bw = Math.Min(4, width);
            int bh = Math.Min(4, height);
            int x0 = (width - bw) / 2;
            int bottomY = Math.Max(bh - 1, Math.Min(height - 1, anchorY));
            int y0 = Math.Max(0, bottomY - bh + 1);
            for (int y = y0; y < y0 + bh; y++)
            {
                for (int x = x0; x < x0 + bw; x++)
                {
                    bool isBorder = bw >= 3 && bh >= 3 && (x == x0 || x == x0 + bw - 1 || y == y0 || y == y0 + bh - 1);
                    grid[y, x] = isBorder ? outlineGlyph : fillGlyph;
                }
            }
            var outRows = new List<string>(height);
            var buf = new char[width];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++) buf[x] = grid[y, x];
                outRows.Add(new string(buf));
            }
            return outRows;
        }

        public static StudioLookVisualReadinessReport AnalyzeVisualReadiness(JsonNode doc, IReadOnlyList<StudioModelCatalogEntry> models = null)
        {
            var audit = Audit(doc, models);
            var rep = new StudioLookVisualReadinessReport
            {
                Audit = audit,
            };

            string rawModel = doc != null && doc.IsObject ? doc.Str("model", string.Empty).Trim() : string.Empty;
            rep.HasModel = !string.IsNullOrEmpty(rawModel);
            rep.ModelValid = !rep.HasModel || !audit.Findings.Exists(f => f.Code == "UNKNOWN_BAKED_MODEL" || f.Code == "MODEL_SIZE_MISMATCH");

            var definedSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < audit.FacingMetrics.Count; i++)
            {
                var fm = audit.FacingMetrics[i];
                definedSet.Add(fm.Facing);
                if (fm.IsEmpty) rep.EmptyFacingCount++;
                else if (Math.Abs(fm.OffsetX) >= 2) rep.OffCenterFacingCount++;
            }
            if (audit.HasSprites)
            {
                for (int i = 0; i < RequiredFacings.Length; i++)
                {
                    if (!definedSet.Contains(RequiredFacings[i]))
                        rep.MissingRequiredFacings.Add(RequiredFacings[i]);
                }
            }

            if (doc != null && doc.IsObject)
            {
                var sprites = doc["sprites"];
                if (sprites.IsObject && sprites["size"].IsArray && sprites["size"].Count >= 2)
                {
                    int sW = sprites["size"][0].AsInt();
                    int sH = sprites["size"][1].AsInt();
                    if (sW > 0 && sH > 0)
                    {
                        var validGlyphs = new HashSet<char>();
                        if (sprites["palette"].IsObject)
                        {
                            foreach (var pk in sprites["palette"].AsObject())
                            {
                                if (pk.Key.Length == 1 && pk.Value.Kind == JsonKind.String && KnownSpriteMaterials.Contains(pk.Value.AsString()))
                                    validGlyphs.Add(pk.Key[0]);
                            }
                        }
                        var unknownSet = new HashSet<char>();
                        var facings = sprites["facings"];
                        if (facings.IsObject)
                        {
                            for (int i = 0; i < AllFacings.Length; i++)
                            {
                                var fNode = facings[AllFacings[i]];
                                if (!fNode.IsObject || !fNode["still"].IsArray) continue;
                                var stillRows = ExtractStrings(fNode["still"]);
                                for (int y = 0; y < sH; y++)
                                {
                                    string row = y < stillRows.Count ? stillRows[y] : string.Empty;
                                    for (int x = 0; x < sW; x++)
                                    {
                                        char ch = x < row.Length ? row[x] : '.';
                                        if (IsOpaque(ch) && !validGlyphs.Contains(ch))
                                            unknownSet.Add(ch);
                                    }
                                }
                            }
                        }
                        foreach (char ug in unknownSet) rep.UnknownPaletteGlyphs.Add(ug.ToString());
                        rep.UnknownPaletteGlyphs.Sort(StringComparer.Ordinal);
                    }
                }
            }

            int autoFixableFindings = 0;
            int driftFindings = 0;
            for (int i = 0; i < audit.Findings.Count; i++)
            {
                string code = audit.Findings[i].Code;
                if (AutoFixableCodes.Contains(code)) autoFixableFindings++;
                if (string.Equals(code, "FACING_SILHOUETTE_DRIFT", StringComparison.Ordinal)) driftFindings++;
            }
            int autoFixableMissingFacings = audit.HasSprites && audit.DefinedFacingCount > 0 ? rep.MissingRequiredFacings.Count : 0;
            rep.AutoFixableCount = autoFixableFindings + autoFixableMissingFacings;
            rep.ManualActionCount = driftFindings + (!rep.HasModel && !audit.HasSprites ? 1 : 0) + (!audit.HasDoll ? 1 : 0);

            int rawScore = audit.ReadabilityScore
                - (!rep.HasModel && !audit.HasSprites ? 25 : 0)
                - (!audit.HasDoll ? 10 : 0)
                - rep.MissingRequiredFacings.Count * 8;
            rep.ReadinessScore = Math.Max(0, Math.Min(100, rawScore));
            rep.Grade = GradeFromScore(rep.ReadinessScore);
            rep.ReadyForRelease = audit.ErrorCount == 0
                && rep.MissingRequiredFacings.Count == 0
                && (rep.HasModel || audit.HasSprites)
                && rep.ReadinessScore >= 80;

            if (rep.AutoFixableCount > 0)
                rep.NextPriorityAction = $"Heal {rep.AutoFixableCount} visual/silhouette defect(s) in 1 click";
            else if (!rep.HasModel && !audit.HasSprites)
                rep.NextPriorityAction = "Bind a baked 3D model or create a custom sprite sheet";
            else if (!audit.HasDoll)
                rep.NextPriorityAction = "Stamp or auto-fit a damage paper-doll";
            else if (driftFindings > 0)
                rep.NextPriorityAction = "Rebalance facing silhouette proportions manually";
            else
                rep.NextPriorityAction = "Visual readiness checks passed";

            return rep;
        }

        public static StudioLookVisualHealResult HealVisualQuality(JsonNode doc, IReadOnlyList<StudioModelCatalogEntry> models = null)
        {
            var beforeReport = AnalyzeVisualReadiness(doc, models);
            int beforeScore = beforeReport.ReadinessScore;
            if (doc == null || !doc.IsObject)
            {
                return new StudioLookVisualHealResult
                {
                    Doc = doc,
                    Changed = false,
                    BeforeScore = beforeScore,
                    AfterScore = beforeScore,
                    Summary = "Look visual quality is already clean (0 fixes needed)."
                };
            }

            var next = doc.Clone();
            bool modelRepaired = false;
            bool modelSizeSnapped = false;
            bool dollCentered = false;
            bool dollMirrored = false;
            int unknownGlyphsRegistered = 0;
            int emptyFacingsRepaired = 0;
            int missingFacingsSeeded = 0;
            int spriteFramesCentered = 0;
            bool teamLiveryBoosted = false;
            bool contrastEnhanced = false;

            bool hasValidSprites = false;
            var spInit = next["sprites"];
            if (spInit.IsObject && spInit["size"].IsArray && spInit["size"].Count >= 2)
            {
                hasValidSprites = spInit["size"][0].AsInt() > 0 && spInit["size"][1].AsInt() > 0;
            }

            // Stage 1: Baked model & size parity
            string rawModel = next.Str("model", string.Empty).Trim();
            if (!string.IsNullOrEmpty(rawModel) && models != null && models.Count > 0)
            {
                StudioModelCatalogEntry matched = null;
                for (int i = 0; i < models.Count; i++)
                {
                    if (string.Equals(models[i].Id, rawModel, StringComparison.Ordinal))
                    {
                        matched = models[i];
                        break;
                    }
                }
                if (matched == null)
                {
                    if (hasValidSprites)
                    {
                        next.AsObject().Remove("model");
                        modelRepaired = true;
                    }
                    else
                    {
                        var curSize = next["size_cm"].AsArray();
                        long lw = curSize != null && curSize.Count >= 1 && curSize[0].AsLong() > 0 ? curSize[0].AsLong() : 400L;
                        long lh = curSize != null && curSize.Count >= 2 && curSize[1].AsLong() > 0 ? curSize[1].AsLong() : 200L;
                        var pool = new List<StudioModelCatalogEntry>();
                        for (int i = 0; i < models.Count; i++)
                        {
                            if (models[i].SizeWidthCm > 0 && models[i].SizeHeightCm > 0)
                                pool.Add(models[i]);
                        }
                        if (pool.Count == 0)
                        {
                            for (int i = 0; i < models.Count; i++) pool.Add(models[i]);
                        }
                        pool.Sort((a, b) =>
                        {
                            long da = Math.Abs(a.SizeHeightCm - lh) * 2L + Math.Abs(a.SizeWidthCm - lw);
                            long db = Math.Abs(b.SizeHeightCm - lh) * 2L + Math.Abs(b.SizeWidthCm - lw);
                            int cmp = da.CompareTo(db);
                            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Id, b.Id);
                        });
                        if (pool.Count > 0)
                        {
                            var best = pool[0];
                            next["model"] = JsonNode.FromString(best.Id);
                            modelRepaired = true;
                            long curW = curSize != null && curSize.Count >= 1 ? curSize[0].AsLong() : 0L;
                            long curH = curSize != null && curSize.Count >= 2 ? curSize[1].AsLong() : 0L;
                            if (best.SizeWidthCm > 0 && best.SizeHeightCm > 0 && (curW != best.SizeWidthCm || curH != best.SizeHeightCm))
                            {
                                var sz = JsonNode.NewArray();
                                sz.Add(JsonNode.FromLong(best.SizeWidthCm));
                                sz.Add(JsonNode.FromLong(best.SizeHeightCm));
                                next["size_cm"] = sz;
                                modelSizeSnapped = true;
                            }
                        }
                    }
                }
                else if (matched.SizeWidthCm > 0 && matched.SizeHeightCm > 0)
                {
                    var curSize = next["size_cm"].AsArray();
                    long lw = curSize != null && curSize.Count >= 1 ? Math.Max(0L, curSize[0].AsLong()) : 0L;
                    long lh = curSize != null && curSize.Count >= 2 ? Math.Max(0L, curSize[1].AsLong()) : 0L;
                    long mw = matched.SizeWidthCm;
                    long mh = matched.SizeHeightCm;
                    bool heightRefused = lw > 0 && lh > 0 && Math.Abs(mh - lh) * 50L > lh;
                    bool widthRefused = lw > 0 && lh > 0 && (mw * 2L < lw || mw > lw * 2L);
                    if (heightRefused || widthRefused)
                    {
                        var sz = JsonNode.NewArray();
                        sz.Add(JsonNode.FromLong(mw));
                        sz.Add(JsonNode.FromLong(mh));
                        next["size_cm"] = sz;
                        modelSizeSnapped = true;
                    }
                }
            }

            // Stage 2: Paper-doll centering & semantic symmetry
            var doll = next["doll"];
            if (doll.IsObject && doll["rows"].IsArray)
            {
                var rows = ExtractStrings(doll["rows"]);
                int dh = rows.Count;
                int dw = MaxRowWidth(rows);
                if (dw > 0 && dh > 0)
                {
                    var dg = AnalyzeGrid(rows, dw, dh);
                    if (dg.Opaque > 0 && (Math.Abs(dg.OffsetX) >= 2 || Math.Abs(dg.OffsetY) >= 2))
                    {
                        if (TryCenterGrid(rows, dw, dh, out var centeredRows, out _, out _, centerY: true))
                        {
                            rows = centeredRows;
                            doll["rows"] = ToJsonStringArray(rows);
                            dollCentered = true;
                        }
                    }
                    var dgAfter = AnalyzeGrid(rows, dw, dh);
                    if (dgAfter.Opaque > 0 && dgAfter.SymmetryPct < 75)
                    {
                        if (TryMirrorRawDollRows(rows, dw, dh, doll["legend"], out var mirroredRows))
                        {
                            rows = mirroredRows;
                            doll["rows"] = ToJsonStringArray(rows);
                            dollMirrored = true;
                        }
                    }
                }
            }

            // Stages 3..7: Sprite sheet repairs
            var sprites = next["sprites"];
            if (sprites.IsObject && sprites["size"].IsArray && sprites["size"].Count >= 2)
            {
                int sW = sprites["size"][0].AsInt();
                int sH = sprites["size"][1].AsInt();
                if (sW > 0 && sH > 0)
                {
                    if (!sprites["palette"].IsObject) sprites["palette"] = JsonNode.NewObject();
                    if (!sprites["facings"].IsObject) sprites["facings"] = JsonNode.NewObject();
                    var paletteObj = sprites["palette"].AsObject();
                    var facingsObj = sprites["facings"].AsObject();

                    // Stage 3: Register unknown opaque glyphs across all sprite frames
                    var unknownGlyphs = new HashSet<char>();
                    Action<JsonNode> scanFrame = frameNode =>
                    {
                        if (frameNode == null || !frameNode.IsArray) return;
                        var fRows = ExtractStrings(frameNode);
                        for (int y = 0; y < sH; y++)
                        {
                            string row = y < fRows.Count ? fRows[y] : string.Empty;
                            for (int x = 0; x < sW; x++)
                            {
                                char ch = x < row.Length ? row[x] : '.';
                                if (!IsOpaque(ch)) continue;
                                string gKey = ch.ToString();
                                if (!paletteObj.TryGetValue(gKey, out var matNode) ||
                                    matNode.Kind != JsonKind.String ||
                                    !KnownSpriteMaterials.Contains(matNode.AsString()))
                                {
                                    unknownGlyphs.Add(ch);
                                }
                            }
                        }
                    };
                    for (int i = 0; i < AllFacings.Length; i++)
                    {
                        if (!facingsObj.TryGetValue(AllFacings[i], out var fNode) || !fNode.IsObject) continue;
                        scanFrame(fNode["still"]);
                        if (fNode["moving"].IsArray)
                        {
                            var mov = fNode["moving"].AsArray();
                            for (int m = 0; m < mov.Count; m++) scanFrame(mov[m]);
                        }
                        scanFrame(fNode["wreck"]);
                    }
                    if (sprites["wreck"].IsArray)
                    {
                        var swArr = sprites["wreck"].AsArray();
                        for (int w = 0; w < swArr.Count; w++) scanFrame(swArr[w]);
                    }
                    var sortedUnknown = new List<char>(unknownGlyphs);
                    sortedUnknown.Sort();
                    for (int i = 0; i < sortedUnknown.Count; i++)
                    {
                        char ug = sortedUnknown[i];
                        string defMat = DefaultGlyphMaterial.TryGetValue(ug, out var dm) ? dm : "steel";
                        paletteObj[ug.ToString()] = JsonNode.FromString(defMat);
                        unknownGlyphsRegistered++;
                    }

                    // Stage 4: Repair empty sprite frames & seed missing required facings
                    Func<string, bool> isNonEmptyFacing = fName =>
                    {
                        if (!facingsObj.TryGetValue(fName, out var fNode) || !fNode.IsObject || !fNode["still"].IsArray)
                            return false;
                        return AnalyzeGrid(ExtractStrings(fNode["still"]), sW, sH).Opaque > 0;
                    };

                    Func<string, bool, JsonNode> cloneFacingContent = (srcFacing, mirror) =>
                    {
                        var src = facingsObj[srcFacing];
                        var srcStill = ExtractStrings(src["still"]);
                        var builtStill = mirror ? MirrorSpriteRowsHorizontally(srcStill, sW, sH) : PadOrCropRows(srcStill, sW, sH);
                        var builtObj = JsonNode.NewObject();
                        builtObj["still"] = ToJsonStringArray(builtStill);
                        var builtMoving = JsonNode.NewArray();
                        if (src["moving"].IsArray)
                        {
                            var srcMov = src["moving"].AsArray();
                            for (int m = 0; m < srcMov.Count; m++)
                            {
                                if (!srcMov[m].IsArray) continue;
                                var mr = ExtractStrings(srcMov[m]);
                                var nextMr = mirror ? MirrorSpriteRowsHorizontally(mr, sW, sH) : PadOrCropRows(mr, sW, sH);
                                builtMoving.Add(ToJsonStringArray(nextMr));
                            }
                        }
                        builtObj["moving"] = builtMoving;
                        if (src["muzzles"].IsObject && src["muzzles"].AsObject().Count > 0)
                        {
                            var mOut = JsonNode.NewObject();
                            foreach (var mkv in src["muzzles"].AsObject())
                            {
                                var pair = mkv.Value.AsArray();
                                if (pair != null && pair.Count >= 2)
                                {
                                    int bx = pair[0].AsInt(0);
                                    int by = pair[1].AsInt(0);
                                    int mx = mirror ? Math.Max(0, Math.Min(sW - 1, sW - 1 - bx)) : Math.Max(0, Math.Min(sW - 1, bx));
                                    int my = Math.Max(0, Math.Min(sH - 1, by));
                                    var coord = JsonNode.NewArray();
                                    coord.Add(JsonNode.FromLong(mx));
                                    coord.Add(JsonNode.FromLong(my));
                                    mOut[mkv.Key] = coord;
                                }
                            }
                            if (mOut.AsObject().Count > 0) builtObj["muzzles"] = mOut;
                        }
                        return builtObj;
                    };

                    Func<string, Tuple<string, bool>> findSourceFacing = target =>
                    {
                        string opp = OppositeHorizontalFacing(target);
                        if (!string.IsNullOrEmpty(opp) && isNonEmptyFacing(opp))
                            return Tuple.Create(opp, true);
                        if (!string.Equals(target, "front", StringComparison.Ordinal) && isNonEmptyFacing("front"))
                            return Tuple.Create("front", false);
                        for (int i = 0; i < AllFacings.Length; i++)
                        {
                            string cand = AllFacings[i];
                            if (!string.Equals(cand, target, StringComparison.Ordinal) && isNonEmptyFacing(cand))
                                return Tuple.Create(cand, false);
                        }
                        return null;
                    };

                    var authoredFacings = new List<string>();
                    for (int i = 0; i < AllFacings.Length; i++)
                    {
                        if (facingsObj.TryGetValue(AllFacings[i], out var fn) && fn.IsObject)
                            authoredFacings.Add(AllFacings[i]);
                    }

                    // 4a: Repair authored empty facings
                    for (int i = 0; i < authoredFacings.Count; i++)
                    {
                        string fName = authoredFacings[i];
                        if (isNonEmptyFacing(fName)) continue;
                        var fm = facingsObj[fName];
                        var srcPair = findSourceFacing(fName);
                        if (srcPair != null)
                        {
                            var built = cloneFacingContent(srcPair.Item1, srcPair.Item2);
                            fm["still"] = built["still"];
                            if (!fm["moving"].IsArray || fm["moving"].Count == 0)
                                fm["moving"] = built["moving"];
                            if (built["muzzles"].IsObject && (!fm["muzzles"].IsObject || fm["muzzles"].AsObject().Count == 0))
                                fm["muzzles"] = built["muzzles"];
                        }
                        else
                        {
                            char fillGlyph = EnsurePaletteGlyph(paletteObj, IsTeamSpriteMaterial, 't', "team");
                            char darkGlyph = EnsurePaletteGlyph(paletteObj, m => MaterialRelativeLuminance(m) <= 0.2, 'k', "black");
                            int anchorY = sprites["anchor"].IsArray && sprites["anchor"].Count >= 2 ? sprites["anchor"][1].AsInt(sH - 1) : sH - 1;
                            fm["still"] = ToJsonStringArray(BuildMinimalStarterStill(sW, sH, anchorY, fillGlyph, darkGlyph));
                            if (!fm["moving"].IsArray) fm["moving"] = JsonNode.NewArray();
                        }
                        emptyFacingsRepaired++;
                    }

                    // 4b: Seed missing required facings when at least one facing is authored
                    if (authoredFacings.Count > 0)
                    {
                        for (int i = 0; i < RequiredFacings.Length; i++)
                        {
                            string req = RequiredFacings[i];
                            if (facingsObj.TryGetValue(req, out var existing) && existing.IsObject) continue;
                            var srcPair = findSourceFacing(req);
                            if (srcPair == null) continue;
                            facingsObj[req] = cloneFacingContent(srcPair.Item1, srcPair.Item2);
                            missingFacingsSeeded++;
                        }
                    }

                    // Stage 5: Horizontal auto-centering for off-center sprite facings (|offsetX| >= 2, B-129 grounded)
                    int? anchorDx = null;
                    for (int i = 0; i < AllFacings.Length; i++)
                    {
                        string fName = AllFacings[i];
                        if (!facingsObj.TryGetValue(fName, out var fm) || !fm.IsObject || !fm["still"].IsArray) continue;
                        var stillRows = ExtractStrings(fm["still"]);
                        var fg = AnalyzeGrid(stillRows, sW, sH);
                        if (fg.Opaque == 0 || Math.Abs(fg.OffsetX) < 2) continue;
                        if (!TryCenterGrid(stillRows, sW, sH, out var cStill, out int facingDx, out _, centerY: false)) continue;

                        fm["still"] = ToJsonStringArray(cStill);
                        spriteFramesCentered++;
                        if (string.Equals(fName, "front", StringComparison.Ordinal) || !anchorDx.HasValue)
                            anchorDx = facingDx;
                        if (fm["muzzles"].IsObject)
                        {
                            var muzzlesObj = fm["muzzles"].AsObject();
                            var muzzleKeys = new List<string>(muzzlesObj.Keys);
                            for (int k = 0; k < muzzleKeys.Count; k++)
                            {
                                string mKey = muzzleKeys[k];
                                var pair = muzzlesObj[mKey].AsArray();
                                if (pair != null && pair.Count >= 2)
                                {
                                    int mx = Math.Max(0, Math.Min(sW - 1, pair[0].AsInt(0) + facingDx));
                                    int my = Math.Max(0, Math.Min(sH - 1, pair[1].AsInt(0)));
                                    var shiftedCoord = JsonNode.NewArray();
                                    shiftedCoord.Add(JsonNode.FromLong(mx));
                                    shiftedCoord.Add(JsonNode.FromLong(my));
                                    muzzlesObj[mKey] = shiftedCoord;
                                }
                            }
                        }
                        if (fm["moving"].IsArray)
                        {
                            var mov = fm["moving"].AsArray();
                            for (int m = 0; m < mov.Count; m++)
                            {
                                if (!mov[m].IsArray) continue;
                                if (TryShiftGrid(ExtractStrings(mov[m]), sW, sH, facingDx, 0, out var cMov))
                                    mov[m] = ToJsonStringArray(cMov);
                            }
                        }
                        if (fm["wreck"].IsArray && TryShiftGrid(ExtractStrings(fm["wreck"]), sW, sH, facingDx, 0, out var cWreck))
                        {
                            fm["wreck"] = ToJsonStringArray(cWreck);
                        }
                    }
                    if (anchorDx.HasValue && anchorDx.Value != 0)
                    {
                        if (sprites["wreck"].IsArray)
                        {
                            var swArr = sprites["wreck"].AsArray();
                            for (int w = 0; w < swArr.Count; w++)
                            {
                                if (!swArr[w].IsArray) continue;
                                if (TryShiftGrid(ExtractStrings(swArr[w]), sW, sH, anchorDx.Value, 0, out var cSw))
                                    swArr[w] = ToJsonStringArray(cSw);
                            }
                        }
                        if (sprites["anchor"].IsArray && sprites["anchor"].Count >= 2)
                        {
                            int baseAx = sprites["anchor"][0].AsInt(0);
                            int baseAy = sprites["anchor"][1].AsInt(0);
                            int nextAx = Math.Max(0, Math.Min(sW - 1, baseAx + anchorDx.Value));
                            int nextAy = Math.Max(0, Math.Min(sH - 1, baseAy));
                            if (nextAx != baseAx)
                            {
                                var nextAnchor = JsonNode.NewArray();
                                nextAnchor.Add(JsonNode.FromLong(nextAx));
                                nextAnchor.Add(JsonNode.FromLong(nextAy));
                                sprites["anchor"] = nextAnchor;
                            }
                        }
                    }

                    // Stage 6: Team-livery visibility floor (LOW_TEAM_LIVERY_SHARE)
                    var auditBeforeTeam = Audit(next, models);
                    if (auditBeforeTeam.Findings.Exists(f => f.Code == "LOW_TEAM_LIVERY_SHARE"))
                    {
                        char teamGlyph = EnsurePaletteGlyph(paletteObj, IsTeamSpriteMaterial, 't', "team");
                        bool paintedAny = false;
                        for (int i = 0; i < AllFacings.Length; i++)
                        {
                            if (!facingsObj.TryGetValue(AllFacings[i], out var fm) || !fm.IsObject || !fm["still"].IsArray) continue;
                            var padded = PadOrCropRows(ExtractStrings(fm["still"]), sW, sH);
                            var grid = new char[sH, sW];
                            var opaque = new List<Tuple<int, int>>();
                            int curTeam = 0;
                            for (int y = 0; y < sH; y++)
                            {
                                for (int x = 0; x < sW; x++)
                                {
                                    char ch = padded[y][x];
                                    grid[y, x] = ch;
                                    if (!IsOpaque(ch)) continue;
                                    opaque.Add(Tuple.Create(x, y));
                                    if (paletteObj.TryGetValue(ch.ToString(), out var mn) && mn.Kind == JsonKind.String && IsTeamSpriteMaterial(mn.AsString()))
                                        curTeam++;
                                }
                            }
                            if (opaque.Count == 0) continue;
                            int targetTeam = Math.Max(1, (opaque.Count * 15 + 99) / 100);
                            if (curTeam >= targetTeam) continue;

                            var interior = new List<Tuple<int, int>>();
                            var border = new List<Tuple<int, int>>();
                            for (int p = 0; p < opaque.Count; p++)
                            {
                                int x = opaque[p].Item1;
                                int y = opaque[p].Item2;
                                char ch = grid[y, x];
                                if (paletteObj.TryGetValue(ch.ToString(), out var mn) && mn.Kind == JsonKind.String && IsTeamSpriteMaterial(mn.AsString()))
                                    continue;
                                bool isEdge = x == 0 || x == sW - 1 || y == 0 || y == sH - 1
                                    || !IsOpaque(grid[y - 1, x]) || !IsOpaque(grid[y + 1, x])
                                    || !IsOpaque(grid[y, x - 1]) || !IsOpaque(grid[y, x + 1]);
                                if (isEdge) border.Add(opaque[p]);
                                else interior.Add(opaque[p]);
                            }
                            var candidates = new List<Tuple<int, int>>(interior.Count + border.Count);
                            candidates.AddRange(interior);
                            candidates.AddRange(border);
                            bool modifiedFrame = false;
                            for (int c = 0; c < candidates.Count && curTeam < targetTeam; c++)
                            {
                                grid[candidates[c].Item2, candidates[c].Item1] = teamGlyph;
                                curTeam++;
                                modifiedFrame = true;
                                paintedAny = true;
                            }
                            if (modifiedFrame)
                            {
                                var outRows = new List<string>(sH);
                                var buf = new char[sW];
                                for (int y = 0; y < sH; y++)
                                {
                                    for (int x = 0; x < sW; x++) buf[x] = grid[y, x];
                                    outRows.Add(new string(buf));
                                }
                                fm["still"] = ToJsonStringArray(outRows);
                            }
                        }
                        if (paintedAny) teamLiveryBoosted = true;
                    }

                    // Stage 7: Palette luminance contrast (LOW_PALETTE_CONTRAST)
                    var auditBeforeContrast = Audit(next, models);
                    if (auditBeforeContrast.Findings.Exists(f => f.Code == "LOW_PALETTE_CONTRAST"))
                    {
                        double minLum = 1.0, maxLum = 0.0;
                        for (int i = 0; i < AllFacings.Length; i++)
                        {
                            if (!facingsObj.TryGetValue(AllFacings[i], out var fm) || !fm.IsObject || !fm["still"].IsArray) continue;
                            var sRows = ExtractStrings(fm["still"]);
                            for (int y = 0; y < sH; y++)
                            {
                                string row = y < sRows.Count ? sRows[y] : string.Empty;
                                for (int x = 0; x < sW; x++)
                                {
                                    char ch = x < row.Length ? row[x] : '.';
                                    if (!IsOpaque(ch)) continue;
                                    if (!paletteObj.TryGetValue(ch.ToString(), out var mn) || mn.Kind != JsonKind.String) continue;
                                    string mat = mn.AsString();
                                    if (!KnownSpriteMaterials.Contains(mat)) continue;
                                    double lum = MaterialRelativeLuminance(mat);
                                    if (lum < minLum) minLum = lum;
                                    if (lum > maxLum) maxLum = lum;
                                }
                            }
                        }
                        bool needDark = minLum > 0.2;
                        bool needBright = maxLum < 0.72;
                        char? darkGlyph = needDark ? EnsurePaletteGlyph(paletteObj, m => MaterialRelativeLuminance(m) <= 0.2, 'k', "black") : (char?)null;
                        char? brightGlyph = needBright ? EnsurePaletteGlyph(paletteObj, m => MaterialRelativeLuminance(m) >= 0.72, 'p', "pale") : (char?)null;

                        bool paintedContrast = false;
                        for (int i = 0; i < AllFacings.Length; i++)
                        {
                            if (!facingsObj.TryGetValue(AllFacings[i], out var fm) || !fm.IsObject || !fm["still"].IsArray) continue;
                            var padded = PadOrCropRows(ExtractStrings(fm["still"]), sW, sH);
                            var grid = new char[sH, sW];
                            var opaque = new List<Tuple<int, int>>();
                            int frameTeamCount = 0;
                            for (int y = 0; y < sH; y++)
                            {
                                for (int x = 0; x < sW; x++)
                                {
                                    char ch = padded[y][x];
                                    grid[y, x] = ch;
                                    if (!IsOpaque(ch)) continue;
                                    opaque.Add(Tuple.Create(x, y));
                                    if (paletteObj.TryGetValue(ch.ToString(), out var mn) && mn.Kind == JsonKind.String && IsTeamSpriteMaterial(mn.AsString()))
                                        frameTeamCount++;
                                }
                            }
                            if (opaque.Count < 2) continue;
                            int minTeamNeeded = Math.Max(1, (opaque.Count * 8 + 99) / 100);
                            int darkIndex = -1;
                            bool modifiedFrame = false;

                            if (darkGlyph.HasValue)
                            {
                                for (int p = opaque.Count - 1; p >= 0; p--)
                                {
                                    int x = opaque[p].Item1;
                                    int y = opaque[p].Item2;
                                    char ch = grid[y, x];
                                    string mat = paletteObj.TryGetValue(ch.ToString(), out var mn) && mn.Kind == JsonKind.String ? mn.AsString() : string.Empty;
                                    if (MaterialRelativeLuminance(mat) <= 0.2)
                                    {
                                        darkIndex = p;
                                        break;
                                    }
                                    bool isTeam = IsTeamSpriteMaterial(mat);
                                    if (!isTeam || frameTeamCount > minTeamNeeded)
                                    {
                                        grid[y, x] = darkGlyph.Value;
                                        if (isTeam) frameTeamCount--;
                                        darkIndex = p;
                                        modifiedFrame = true;
                                        paintedContrast = true;
                                        break;
                                    }
                                }
                            }

                            if (brightGlyph.HasValue)
                            {
                                bool placedBright = false;
                                for (int p = 0; p < opaque.Count; p++)
                                {
                                    if (p == darkIndex) continue;
                                    int x = opaque[p].Item1;
                                    int y = opaque[p].Item2;
                                    char ch = grid[y, x];
                                    string mat = paletteObj.TryGetValue(ch.ToString(), out var mn) && mn.Kind == JsonKind.String ? mn.AsString() : string.Empty;
                                    if (MaterialRelativeLuminance(mat) >= 0.72)
                                    {
                                        placedBright = true;
                                        break;
                                    }
                                    bool isTeam = IsTeamSpriteMaterial(mat);
                                    if (!isTeam || frameTeamCount > minTeamNeeded)
                                    {
                                        grid[y, x] = brightGlyph.Value;
                                        if (isTeam) frameTeamCount--;
                                        modifiedFrame = true;
                                        paintedContrast = true;
                                        placedBright = true;
                                        break;
                                    }
                                }
                                if (!placedBright)
                                {
                                    char teamBrightGlyph = EnsurePaletteGlyph(paletteObj, m => IsTeamSpriteMaterial(m) && MaterialRelativeLuminance(m) >= 0.72, 'l', "team-light");
                                    for (int p = 0; p < opaque.Count; p++)
                                    {
                                        if (p == darkIndex) continue;
                                        grid[opaque[p].Item2, opaque[p].Item1] = teamBrightGlyph;
                                        modifiedFrame = true;
                                        paintedContrast = true;
                                        break;
                                    }
                                }
                            }

                            if (modifiedFrame)
                            {
                                var outRows = new List<string>(sH);
                                var buf = new char[sW];
                                for (int y = 0; y < sH; y++)
                                {
                                    for (int x = 0; x < sW; x++) buf[x] = grid[y, x];
                                    outRows.Add(new string(buf));
                                }
                                fm["still"] = ToJsonStringArray(outRows);
                            }
                        }
                        if (paintedContrast) contrastEnhanced = true;
                    }
                }
            }

            int totalFixes = (modelRepaired ? 1 : 0)
                + (modelSizeSnapped ? 1 : 0)
                + (dollCentered ? 1 : 0)
                + (dollMirrored ? 1 : 0)
                + unknownGlyphsRegistered
                + emptyFacingsRepaired
                + missingFacingsSeeded
                + spriteFramesCentered
                + (teamLiveryBoosted ? 1 : 0)
                + (contrastEnhanced ? 1 : 0);

            if (totalFixes == 0)
            {
                return new StudioLookVisualHealResult
                {
                    Doc = doc,
                    Changed = false,
                    BeforeScore = beforeScore,
                    AfterScore = beforeScore,
                    Summary = "Look visual quality is already clean (0 fixes needed)."
                };
            }

            var afterReport = AnalyzeVisualReadiness(next, models);
            var summaryParts = new List<string>();
            if (modelRepaired) summaryParts.Add("repaired baked model");
            if (modelSizeSnapped) summaryParts.Add("snapped size_cm");
            if (dollCentered) summaryParts.Add("centered paper-doll");
            if (dollMirrored) summaryParts.Add("mirrored doll symmetry");
            if (unknownGlyphsRegistered > 0) summaryParts.Add($"registered {unknownGlyphsRegistered} glyph(s)");
            if (emptyFacingsRepaired > 0) summaryParts.Add($"filled {emptyFacingsRepaired} empty facing(s)");
            if (missingFacingsSeeded > 0) summaryParts.Add($"seeded {missingFacingsSeeded} required facing(s)");
            if (spriteFramesCentered > 0) summaryParts.Add($"centered {spriteFramesCentered} sprite facing(s)");
            if (teamLiveryBoosted) summaryParts.Add("boosted team livery");
            if (contrastEnhanced) summaryParts.Add("enhanced contrast");

            return new StudioLookVisualHealResult
            {
                Doc = next,
                Changed = true,
                TotalFixes = totalFixes,
                ModelRepaired = modelRepaired,
                ModelSizeSnapped = modelSizeSnapped,
                DollCentered = dollCentered,
                DollMirrored = dollMirrored,
                UnknownGlyphsRegistered = unknownGlyphsRegistered,
                EmptyFacingsRepaired = emptyFacingsRepaired,
                MissingFacingsSeeded = missingFacingsSeeded,
                SpriteFramesCentered = spriteFramesCentered,
                TeamLiveryBoosted = teamLiveryBoosted,
                ContrastEnhanced = contrastEnhanced,
                BeforeScore = beforeScore,
                AfterScore = afterReport.ReadinessScore,
                Summary = $"Healed look visuals ({string.Join(", ", summaryParts)}): {beforeScore}% -> {afterReport.ReadinessScore}% (Grade {afterReport.Grade})."
            };
        }

        private static bool IsOpaque(char c) => c != '.' && c != ' ';

        private static List<string> ExtractStrings(JsonNode arrNode)
        {
            var list = new List<string>();
            var arr = arrNode != null ? arrNode.AsArray() : null;
            if (arr == null) return list;
            for (int i = 0; i < arr.Count; i++)
                list.Add(arr[i].Kind == JsonKind.String ? arr[i].AsString() : string.Empty);
            return list;
        }

        private static int MaxRowWidth(List<string> rows)
        {
            int w = 0;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Length > w) w = rows[i].Length;
            return w;
        }

        private static JsonNode ToJsonStringArray(List<string> rows)
        {
            var arr = JsonNode.NewArray();
            for (int i = 0; i < rows.Count; i++) arr.Add(JsonNode.FromString(rows[i]));
            return arr;
        }

        private static GridGeom AnalyzeGrid(List<string> rows, int w, int h)
        {
            int opaque = 0, minX = w, maxX = -1, minY = h, maxY = -1, symAgree = 0, symPairs = 0;
            for (int y = 0; y < h; y++)
            {
                string row = y < rows.Count ? rows[y] : string.Empty;
                for (int x = 0; x < w; x++)
                {
                    char c = x < row.Length ? row[x] : '.';
                    bool op = IsOpaque(c);
                    if (op)
                    {
                        opaque++;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                    int mx = w - 1 - x;
                    if (x <= mx)
                    {
                        char mc = mx < row.Length ? row[mx] : '.';
                        symPairs++;
                        if (op == IsOpaque(mc)) symAgree++;
                    }
                }
            }
            if (opaque == 0)
            {
                return new GridGeom { Total = Math.Max(1, w * h), MaxX = -1, MaxY = -1, SymmetryPct = 100 };
            }
            double cx = (minX + maxX) / 2.0;
            double cy = (minY + maxY) / 2.0;
            return new GridGeom
            {
                Opaque = opaque,
                Total = Math.Max(1, w * h),
                MinX = minX,
                MaxX = maxX,
                MinY = minY,
                MaxY = maxY,
                OffsetX = (int)Math.Floor(cx - (w - 1) / 2.0 + 0.5),
                OffsetY = (int)Math.Floor(cy - (h - 1) / 2.0 + 0.5),
                SymmetryPct = (int)Math.Round(symAgree * 100.0 / Math.Max(1, symPairs), MidpointRounding.AwayFromZero)
            };
        }

        private static bool TryShiftGrid(List<string> rows, int w, int h, int dx, int dy, out List<string> shifted)
        {
            shifted = null;
            var g = AnalyzeGrid(rows, w, h);
            if (g.Opaque == 0 || (dx == 0 && dy == 0)) return false;
            if (g.MinX + dx < 0 || g.MaxX + dx >= w || g.MinY + dy < 0 || g.MaxY + dy >= h) return false;

            var grid = new char[h, w];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) grid[y, x] = '.';

            for (int y = 0; y < h; y++)
            {
                string row = y < rows.Count ? rows[y] : string.Empty;
                for (int x = 0; x < w; x++)
                {
                    char c = x < row.Length ? row[x] : '.';
                    if (!IsOpaque(c)) continue;
                    grid[y + dy, x + dx] = c;
                }
            }
            shifted = new List<string>(h);
            var buf = new char[w];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++) buf[x] = grid[y, x];
                shifted.Add(new string(buf));
            }
            return true;
        }

        private static bool TryCenterGrid(List<string> rows, int w, int h, out List<string> centered, out int dx, out int dy, bool centerY = true)
        {
            centered = null;
            dx = 0;
            dy = 0;
            var g = AnalyzeGrid(rows, w, h);
            if (g.Opaque == 0) return false;
            dx = -g.OffsetX;
            dy = centerY ? -g.OffsetY : 0;
            if (!TryShiftGrid(rows, w, h, dx, dy, out centered))
            {
                dx = 0;
                dy = 0;
                return false;
            }
            return true;
        }

        private static void AddFinding(StudioLookSilhouetteAuditReport rep, string sev, string code, string msg)
        {
            rep.Findings.Add(new StudioLookSilhouetteFinding { Severity = sev, Code = code, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }
    }
}
