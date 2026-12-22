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
                rep.NextPriorityAction = $"Look at {rep.AutoFixableCount} visual/silhouette defect(s)";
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
