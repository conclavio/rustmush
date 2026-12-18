using System;
using System.Collections.Generic;
using TacSim.Core;
using UnityEngine;

namespace TacSim.UI
{
    public struct StudioPixelCoord : IEquatable<StudioPixelCoord>
    {
        public int X;
        public int Y;

        public StudioPixelCoord(int x, int y)
        {
            X = x;
            Y = y;
        }

        public bool Equals(StudioPixelCoord other) => X == other.X && Y == other.Y;
        public override bool Equals(object obj) => obj is StudioPixelCoord other && Equals(other);
        public override int GetHashCode() => (X * 397) ^ Y;
        public override string ToString() => $"({X}, {Y})";
    }

    public sealed class StudioSpritePaletteEntry
    {
        public char Glyph;
        public string Material = "team";
    }

    public sealed class StudioSpriteFacingModel
    {
        public readonly List<string> Still = new List<string>();
        public readonly List<List<string>> Moving = new List<List<string>>();
        public List<string> Wreck;
        public readonly Dictionary<string, StudioPixelCoord> Muzzles = new Dictionary<string, StudioPixelCoord>(StringComparer.Ordinal);
    }

    public sealed class StudioSpriteSheetModel
    {
        public int Width = 16;
        public int Height = 14;
        public StudioPixelCoord Anchor = new StudioPixelCoord(8, 11);
        public readonly List<StudioSpritePaletteEntry> Palette = new List<StudioSpritePaletteEntry>();
        public readonly Dictionary<string, StudioSpriteFacingModel> Facings = new Dictionary<string, StudioSpriteFacingModel>(StringComparer.Ordinal);
        public readonly List<List<string>> Wreck = new List<List<string>>();
    }

    public sealed class StudioSpriteValidationIssue
    {
        public bool IsError;
        public string Message = string.Empty;
    }

    public sealed class StudioSpritePlaybackResult
    {
        public readonly List<string> Rows = new List<string>();
        public bool Mirrored;
    }

    /// <summary>
    /// Pure C# parity model for Unit Look Sprite Sheet Pixel Editor &amp; Live Animation Player
    /// (mirrors `web/src/lib/content/sprite-sheet-editor.ts` and `crates/mush-pixel/src/look.rs`).
    /// </summary>
    public static class TacSimSpriteSheetModel
    {
        public const int SpriteMax = 96;
        public const int MovingMinFrames = 2;
        public const int MovingMaxFrames = 4;

        public static readonly string[] AllFacings =
        {
            "front", "front_right", "right", "rear_right",
            "rear", "rear_left", "left", "front_left",
        };

        public static readonly string[] RequiredFacings = { "front", "rear", "right" };
        public static readonly string[] DiagonalFacings = { "front_right", "rear_right", "rear_left", "front_left" };

        private static readonly HashSet<string> ValidMaterials = new HashSet<string>(StringComparer.Ordinal)
        {
            "team-dark", "team", "team-light",
            "black", "steel-dark", "steel", "steel-light",
            "pale", "rubber", "rubber-light", "lamp",
        };

        private static readonly HashSet<string> ValidFacingSet = new HashSet<string>(AllFacings, StringComparer.Ordinal);

        public static StudioSpriteSheetModel Parse(JsonNode doc)
        {
            if (doc == null || !doc.IsObject || !doc["sprites"].IsObject) return null;
            var sp = doc["sprites"];
            var sheet = new StudioSpriteSheetModel();

            var sz = sp["size"].AsArray();
            if (sz != null && sz.Count >= 2)
            {
                sheet.Width = sz[0].AsInt(16);
                sheet.Height = sz[1].AsInt(14);
            }
            var anc = sp["anchor"].AsArray();
            if (anc != null && anc.Count >= 2)
            {
                sheet.Anchor = new StudioPixelCoord(anc[0].AsInt(0), anc[1].AsInt(0));
            }

            var palObj = sp["palette"].AsObject();
            if (palObj != null)
            {
                foreach (var kv in palObj)
                {
                    if (string.IsNullOrEmpty(kv.Key)) continue;
                    string mat = kv.Value.AsString(string.Empty);
                    if (ValidMaterials.Contains(mat))
                    {
                        sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = kv.Key[0], Material = mat });
                    }
                }
            }

            var facingsObj = sp["facings"].AsObject();
            if (facingsObj != null)
            {
                foreach (var kv in facingsObj)
                {
                    if (!ValidFacingSet.Contains(kv.Key) || !kv.Value.IsObject) continue;
                    var f = new StudioSpriteFacingModel();
                    ReadRows(kv.Value["still"], f.Still);

                    var movArr = kv.Value["moving"].AsArray();
                    if (movArr != null)
                    {
                        for (int i = 0; i < movArr.Count; i++)
                        {
                            var frame = new List<string>();
                            ReadRows(movArr[i], frame);
                            f.Moving.Add(frame);
                        }
                    }

                    if (kv.Value["wreck"].IsArray)
                    {
                        f.Wreck = new List<string>();
                        ReadRows(kv.Value["wreck"], f.Wreck);
                    }

                    var muzObj = kv.Value["muzzles"].AsObject();
                    if (muzObj != null)
                    {
                        foreach (var mkv in muzObj)
                        {
                            var pair = mkv.Value.AsArray();
                            if (pair != null && pair.Count >= 2)
                                f.Muzzles[mkv.Key] = new StudioPixelCoord(pair[0].AsInt(0), pair[1].AsInt(0));
                        }
                    }
                    sheet.Facings[kv.Key] = f;
                }
            }

            var wrkArr = sp["wreck"].AsArray();
            if (wrkArr != null)
            {
                for (int i = 0; i < wrkArr.Count; i++)
                {
                    var frame = new List<string>();
                    ReadRows(wrkArr[i], frame);
                    sheet.Wreck.Add(frame);
                }
            }

            return sheet;
        }

        public static JsonNode ApplyToDoc(JsonNode originalDoc, StudioSpriteSheetModel sheet)
        {
            var root = (originalDoc != null && originalDoc.IsObject) ? originalDoc.Clone() : JsonNode.NewObject();
            if (sheet == null)
            {
                var objMap = root.AsObject();
                objMap?.Remove("sprites");
                return root;
            }

            var sp = JsonNode.NewObject();
            var sz = JsonNode.NewArray();
            sz.Add(JsonNode.FromLong(sheet.Width));
            sz.Add(JsonNode.FromLong(sheet.Height));
            sp["size"] = sz;

            var anc = JsonNode.NewArray();
            anc.Add(JsonNode.FromLong(sheet.Anchor.X));
            anc.Add(JsonNode.FromLong(sheet.Anchor.Y));
            sp["anchor"] = anc;

            var pal = JsonNode.NewObject();
            for (int i = 0; i < sheet.Palette.Count; i++)
            {
                var p = sheet.Palette[i];
                if (p.Glyph != '.' && ValidMaterials.Contains(p.Material))
                    pal[p.Glyph.ToString()] = JsonNode.FromString(p.Material);
            }
            sp["palette"] = pal;

            var facings = JsonNode.NewObject();
            for (int i = 0; i < AllFacings.Length; i++)
            {
                string fName = AllFacings[i];
                if (!sheet.Facings.TryGetValue(fName, out var f)) continue;
                var fObj = JsonNode.NewObject();
                fObj["still"] = WriteRows(f.Still);
                var mov = JsonNode.NewArray();
                for (int m = 0; m < f.Moving.Count; m++) mov.Add(WriteRows(f.Moving[m]));
                fObj["moving"] = mov;
                if (f.Wreck != null && f.Wreck.Count > 0) fObj["wreck"] = WriteRows(f.Wreck);
                if (f.Muzzles.Count > 0)
                {
                    var muz = JsonNode.NewObject();
                    foreach (var kv in f.Muzzles)
                    {
                        if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                        var pair = JsonNode.NewArray();
                        pair.Add(JsonNode.FromLong(Math.Max(0, kv.Value.X)));
                        pair.Add(JsonNode.FromLong(Math.Max(0, kv.Value.Y)));
                        muz[kv.Key.Trim()] = pair;
                    }
                    fObj["muzzles"] = muz;
                }
                facings[fName] = fObj;
            }
            sp["facings"] = facings;

            if (sheet.Wreck.Count > 0)
            {
                var wrk = JsonNode.NewArray();
                for (int i = 0; i < sheet.Wreck.Count; i++) wrk.Add(WriteRows(sheet.Wreck[i]));
                sp["wreck"] = wrk;
            }

            root["sprites"] = sp;
            return root;
        }

        public static void PaintPixel(
            StudioSpriteSheetModel sheet,
            string facing,
            string pose,
            int frameIndex,
            int x,
            int y,
            char glyph,
            bool mirrorX)
        {
            if (sheet == null || x < 0 || x >= sheet.Width || y < 0 || y >= sheet.Height) return;
            List<string> target = ResolveEditableRows(sheet, facing, pose, frameIndex);
            if (target == null || y >= target.Count) return;

            char[] chars = target[y].ToCharArray();
            if (x >= chars.Length) return;
            chars[x] = glyph;
            if (mirrorX)
            {
                int mx = sheet.Width - 1 - x;
                if (mx >= 0 && mx < chars.Length) chars[mx] = glyph;
            }
            target[y] = new string(chars);
        }

        public static void SetAnchor(StudioSpriteSheetModel sheet, int x, int y)
        {
            if (sheet == null) return;
            sheet.Anchor = new StudioPixelCoord(
                Math.Max(0, Math.Min(sheet.Width - 1, x)),
                Math.Max(0, Math.Min(sheet.Height - 1, y)));
        }

        public static void SetMuzzle(StudioSpriteSheetModel sheet, string facing, string weaponId, int x, int y)
        {
            if (sheet == null || string.IsNullOrWhiteSpace(weaponId)) return;
            if (!sheet.Facings.TryGetValue(facing, out var f)) return;
            f.Muzzles[weaponId.Trim()] = new StudioPixelCoord(
                Math.Max(0, Math.Min(sheet.Width - 1, x)),
                Math.Max(0, Math.Min(sheet.Height - 1, y)));
        }

        public static bool AddMovingFrame(StudioSpriteSheetModel sheet, string facing)
        {
            if (sheet == null || !sheet.Facings.TryGetValue(facing, out var f)) return false;
            if (f.Moving.Count >= MovingMaxFrames) return false;
            var seed = f.Moving.Count > 0 ? f.Moving[f.Moving.Count - 1] : f.Still;
            f.Moving.Add(new List<string>(seed));
            return true;
        }

        public static bool RemoveMovingFrame(StudioSpriteSheetModel sheet, string facing, int index)
        {
            if (sheet == null || !sheet.Facings.TryGetValue(facing, out var f)) return false;
            if (f.Moving.Count <= MovingMinFrames || index < 0 || index >= f.Moving.Count) return false;
            f.Moving.RemoveAt(index);
            return true;
        }

        public static void UpgradeToEightFacings(StudioSpriteSheetModel sheet)
        {
            if (sheet == null) return;
            if (!sheet.Facings.TryGetValue("right", out var right)) return;
            if (!sheet.Facings.ContainsKey("left"))
                sheet.Facings["left"] = CloneFacing(right, sheet.Width, true);
            var left = sheet.Facings["left"];
            if (!sheet.Facings.ContainsKey("front_right"))
                sheet.Facings["front_right"] = CloneFacing(right, sheet.Width, false);
            if (!sheet.Facings.ContainsKey("rear_right"))
                sheet.Facings["rear_right"] = CloneFacing(right, sheet.Width, false);
            if (!sheet.Facings.ContainsKey("front_left"))
                sheet.Facings["front_left"] = CloneFacing(left, sheet.Width, false);
            if (!sheet.Facings.ContainsKey("rear_left"))
                sheet.Facings["rear_left"] = CloneFacing(left, sheet.Width, false);
        }

        public static void ResizeSheet(StudioSpriteSheetModel sheet, int nextW, int nextH)
        {
            if (sheet == null) return;
            int w = Math.Max(1, Math.Min(SpriteMax, nextW));
            int h = Math.Max(1, Math.Min(SpriteMax, nextH));
            sheet.Width = w;
            sheet.Height = h;
            sheet.Anchor = new StudioPixelCoord(
                Math.Max(0, Math.Min(w - 1, sheet.Anchor.X)),
                Math.Max(0, Math.Min(h - 1, sheet.Anchor.Y)));
            foreach (var f in sheet.Facings.Values)
            {
                ResizeRowsInPlace(f.Still, w, h);
                for (int i = 0; i < f.Moving.Count; i++) ResizeRowsInPlace(f.Moving[i], w, h);
                if (f.Wreck != null) ResizeRowsInPlace(f.Wreck, w, h);
                var keys = new List<string>(f.Muzzles.Keys);
                for (int i = 0; i < keys.Count; i++)
                {
                    var m = f.Muzzles[keys[i]];
                    f.Muzzles[keys[i]] = new StudioPixelCoord(Math.Max(0, Math.Min(w - 1, m.X)), Math.Max(0, Math.Min(h - 1, m.Y)));
                }
            }
            for (int i = 0; i < sheet.Wreck.Count; i++) ResizeRowsInPlace(sheet.Wreck[i], w, h);
        }

        public static StudioSpritePlaybackResult ResolvePlaybackFrame(
            StudioSpriteSheetModel sheet,
            string facing,
            string mode,
            int step)
        {
            if (sheet == null || sheet.Facings.Count == 0) return null;
            StudioSpriteFacingModel f;
            bool mirrored = false;
            if (!sheet.Facings.TryGetValue(facing, out f))
            {
                if (facing == "left" && sheet.Facings.TryGetValue("right", out var right))
                {
                    f = right;
                    mirrored = true;
                }
                else if (!sheet.Facings.TryGetValue("front", out f))
                {
                    foreach (var any in sheet.Facings.Values) { f = any; break; }
                }
            }
            if (f == null) return null;

            List<string> src;
            int safeStep = Math.Max(0, step);
            if (mode == "wreck")
            {
                src = f.Wreck != null && f.Wreck.Count > 0
                    ? f.Wreck
                    : (sheet.Wreck.Count > 0 ? sheet.Wreck[safeStep % sheet.Wreck.Count] : f.Still);
            }
            else if (mode == "moving" && f.Moving.Count > 0)
            {
                src = f.Moving[safeStep % f.Moving.Count];
            }
            else
            {
                src = f.Still;
            }

            var res = new StudioSpritePlaybackResult { Mirrored = mirrored };
            for (int i = 0; i < src.Count; i++)
                res.Rows.Add(mirrored ? ReverseString(src[i]) : src[i]);
            return res;
        }

        public static Color ResolveMaterialColor(string material, string teamPreset = "cobalt")
        {
            Color teamDark = new Color(0.11f, 0.31f, 0.54f);
            Color teamMid = new Color(0.23f, 0.51f, 0.96f);
            Color teamLight = new Color(0.58f, 0.77f, 0.99f);
            if (teamPreset == "crimson")
            {
                teamDark = new Color(0.53f, 0.11f, 0.17f);
                teamMid = new Color(0.88f, 0.11f, 0.28f);
                teamLight = new Color(0.99f, 0.64f, 0.69f);
            }
            else if (teamPreset == "amber")
            {
                teamDark = new Color(0.57f, 0.25f, 0.05f);
                teamMid = new Color(0.96f, 0.62f, 0.04f);
                teamLight = new Color(0.99f, 0.90f, 0.54f);
            }
            else if (teamPreset == "emerald")
            {
                teamDark = new Color(0.02f, 0.37f, 0.27f);
                teamMid = new Color(0.06f, 0.73f, 0.51f);
                teamLight = new Color(0.43f, 0.91f, 0.72f);
            }

            switch (material)
            {
                case "team-dark": return teamDark;
                case "team": return teamMid;
                case "team-light": return teamLight;
                case "black": return new Color(0.07f, 0.09f, 0.12f);
                case "steel-dark": return new Color(0.27f, 0.32f, 0.38f);
                case "steel": return new Color(0.49f, 0.55f, 0.62f);
                case "steel-light": return new Color(0.74f, 0.78f, 0.83f);
                case "pale": return new Color(0.93f, 0.96f, 0.98f);
                case "rubber": return new Color(0.17f, 0.19f, 0.23f);
                case "rubber-light": return new Color(0.29f, 0.32f, 0.37f);
                case "lamp": return new Color(1.00f, 0.84f, 0.35f);
                default: return new Color(0.75f, 0.15f, 0.20f);
            }
        }

        public static List<StudioSpriteValidationIssue> Validate(StudioSpriteSheetModel sheet)
        {
            var issues = new List<StudioSpriteValidationIssue>();
            if (sheet == null) return issues;

            if (sheet.Width < 1 || sheet.Width > SpriteMax || sheet.Height < 1 || sheet.Height > SpriteMax)
                issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"Frame size {sheet.Width}x{sheet.Height} must be within 1..={SpriteMax}." });

            if (sheet.Anchor.X < 0 || sheet.Anchor.X >= sheet.Width || sheet.Anchor.Y < 0 || sheet.Anchor.Y >= sheet.Height)
                issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"Ground anchor ({sheet.Anchor.X}, {sheet.Anchor.Y}) must lie inside frame." });

            var palKeys = new HashSet<char>();
            for (int i = 0; i < sheet.Palette.Count; i++)
            {
                var p = sheet.Palette[i];
                if (p.Glyph == '.' || !ValidMaterials.Contains(p.Material))
                    issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"Invalid palette entry '{p.Glyph}' -> '{p.Material}'." });
                else
                    palKeys.Add(p.Glyph);
            }

            for (int i = 0; i < RequiredFacings.Length; i++)
            {
                if (!sheet.Facings.ContainsKey(RequiredFacings[i]))
                    issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"Required facing '{RequiredFacings[i]}' is missing." });
            }

            bool hasDiagonal = false;
            for (int i = 0; i < DiagonalFacings.Length; i++)
                if (sheet.Facings.ContainsKey(DiagonalFacings[i])) hasDiagonal = true;
            if (hasDiagonal)
            {
                for (int i = 0; i < AllFacings.Length; i++)
                {
                    if (!sheet.Facings.ContainsKey(AllFacings[i]))
                        issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"Eight-facing sheet is missing '{AllFacings[i]}'." });
                }
            }

            int presentFacings = 0;
            int facingWrecks = 0;
            foreach (var kv in sheet.Facings)
            {
                presentFacings++;
                var f = kv.Value;
                CheckFrame(f.Still, $"{kv.Key} still", sheet.Width, sheet.Height, palKeys, issues);
                if (f.Moving.Count < MovingMinFrames || f.Moving.Count > MovingMaxFrames)
                    issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"Facing '{kv.Key}' needs {MovingMinFrames}..={MovingMaxFrames} moving frames." });
                for (int m = 0; m < f.Moving.Count; m++)
                    CheckFrame(f.Moving[m], $"{kv.Key} moving[{m}]", sheet.Width, sheet.Height, palKeys, issues);
                if (f.Wreck != null)
                {
                    facingWrecks++;
                    CheckFrame(f.Wreck, $"{kv.Key} wreck", sheet.Width, sheet.Height, palKeys, issues);
                }
                foreach (var mkv in f.Muzzles)
                {
                    if (mkv.Value.X < 0 || mkv.Value.X >= sheet.Width || mkv.Value.Y < 0 || mkv.Value.Y >= sheet.Height)
                        issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"Facing '{kv.Key}' muzzle '{mkv.Key}' is outside frame." });
                }
            }

            for (int i = 0; i < sheet.Wreck.Count; i++)
                CheckFrame(sheet.Wreck[i], $"wreck[{i}]", sheet.Width, sheet.Height, palKeys, issues);

            bool allHaveFacingWreck = presentFacings > 0 && facingWrecks == presentFacings;
            if (!allHaveFacingWreck && sheet.Wreck.Count == 0)
                issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = "Provide at least one wreck frame." });

            return issues;
        }

        public static StudioSpriteSheetModel BuildStarterSheet(string kind = "vehicle", string weaponId = "cannon")
        {
            var sheet = new StudioSpriteSheetModel { Width = 16, Height = 14, Anchor = new StudioPixelCoord(8, 11) };
            sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = 'd', Material = "team-dark" });
            sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = 't', Material = "team" });
            sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = 'l', Material = "team-light" });
            sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = 'k', Material = "black" });
            sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = 's', Material = "steel-dark" });
            sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = 'm', Material = "steel" });
            sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = 'h', Material = "steel-light" });
            sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = 'p', Material = "pale" });
            sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = 'r', Material = "rubber" });
            sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = 'u', Material = "rubber-light" });
            sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = 'g', Material = "lamp" });

            string[] frontStill = kind == "walker"
                ? new[]
                {
                    "......kkkk......", ".....kllllk.....", ".....ktggtk.....", "....kkttttkk....",
                    "...kdtlttltdk...", "...kdmttttmdk...", "...kdkddddkdk...", ".....kkddkk.....",
                    ".....ks..sk.....", "....ksm..msk....", "....kdk..kdk....", "....krk..krk....",
                    "...krrk..krrk...", "...kkkk..kkkk...",
                }
                : new[]
                {
                    "................", "......kkkk......", ".....kllllk.....", ".....ktmmtk.....",
                    "....kkttttkk....", "..kkddttttddkk..", ".krkdtlggltdkrk.", ".kukdttttttdkuk.",
                    ".krkddddddddkrk.", ".kukkkkkkkkkkuk.", ".krk........krk.", ".kuk........kuk.",
                    ".kkk........kkk.", "................",
                };
            string[] frontMove = kind == "walker"
                ? new[]
                {
                    "......kkkk......", ".....kllllk.....", ".....ktggtk.....", "....kkttttkk....",
                    "...kdtlttltdk...", "...kdmttttmdk...", "...kdkddddkdk...", ".....kkddkk.....",
                    "....ks....sk....", "....ksm..msk....", "...kdk....kdk...", "...krk....krk...",
                    "..krrk....krrk..", "..kkkk....kkkk..",
                }
                : new[]
                {
                    "................", "......kkkk......", ".....kllllk.....", ".....ktmmtk.....",
                    "....kkttttkk....", "..kkddttttddkk..", ".kukdtlggltdkuk.", ".krkdttttttdkrk.",
                    ".kukddddddddkuk.", ".krkkkkkkkkkkrk.", ".kuk........kuk.", ".krk........krk.",
                    ".kkk........kkk.", "................",
                };
            string[] sideStill =
            {
                "................", "................", ".....kkkkk......", "....klllltkhhhhk",
                "....ktttttkkkkk.", "..kkdttttttdkk..", ".kddttttttttggk.", ".kddddddddddddk.",
                ".kkkkkkkkkkkkkk.", ".krurururururuk.", ".krurururururuk.", "..kkkkkkkkkkkk..",
                "................", "................",
            };
            string[] wreck =
            {
                "................", "................", "................", "................",
                "................", "....kk....kk....", "...kssk..kdkk...", "..kddsskkddssk..",
                ".kddssddddssddk.", ".krrkksssskkrrk.", ".krrururururrrk.", "..kkkkkkkkkkkk..",
                "................", "................",
            };

            string wKey = string.IsNullOrWhiteSpace(weaponId) ? "cannon" : weaponId.Trim();
            var fFront = new StudioSpriteFacingModel();
            fFront.Still.AddRange(frontStill);
            fFront.Moving.Add(new List<string>(frontMove));
            fFront.Moving.Add(new List<string>(frontStill));
            fFront.Muzzles[wKey] = new StudioPixelCoord(8, 3);

            var fRear = new StudioSpriteFacingModel();
            fRear.Still.AddRange(frontStill);
            fRear.Moving.Add(new List<string>(frontMove));
            fRear.Moving.Add(new List<string>(frontStill));

            var fRight = new StudioSpriteFacingModel();
            fRight.Still.AddRange(sideStill);
            fRight.Moving.Add(new List<string>(sideStill));
            fRight.Moving.Add(new List<string>(sideStill));
            fRight.Muzzles[wKey] = new StudioPixelCoord(15, 3);

            sheet.Facings["front"] = fFront;
            sheet.Facings["rear"] = fRear;
            sheet.Facings["right"] = fRight;
            sheet.Wreck.Add(new List<string>(wreck));
            return sheet;
        }

        private static List<string> ResolveEditableRows(StudioSpriteSheetModel sheet, string facing, string pose, int index)
        {
            if (pose == "wreck")
            {
                if (sheet.Facings.TryGetValue(facing, out var fw) && fw.Wreck != null) return fw.Wreck;
                return index >= 0 && index < sheet.Wreck.Count ? sheet.Wreck[index] : null;
            }
            if (!sheet.Facings.TryGetValue(facing, out var f)) return null;
            if (pose == "moving") return index >= 0 && index < f.Moving.Count ? f.Moving[index] : null;
            return f.Still;
        }

        private static StudioSpriteFacingModel CloneFacing(StudioSpriteFacingModel src, int width, bool mirror)
        {
            var copy = new StudioSpriteFacingModel();
            for (int i = 0; i < src.Still.Count; i++)
                copy.Still.Add(mirror ? ReverseString(src.Still[i]) : src.Still[i]);
            for (int m = 0; m < src.Moving.Count; m++)
            {
                var frame = new List<string>();
                for (int r = 0; r < src.Moving[m].Count; r++)
                    frame.Add(mirror ? ReverseString(src.Moving[m][r]) : src.Moving[m][r]);
                copy.Moving.Add(frame);
            }
            if (src.Wreck != null)
            {
                copy.Wreck = new List<string>();
                for (int r = 0; r < src.Wreck.Count; r++)
                    copy.Wreck.Add(mirror ? ReverseString(src.Wreck[r]) : src.Wreck[r]);
            }
            foreach (var kv in src.Muzzles)
                copy.Muzzles[kv.Key] = mirror ? new StudioPixelCoord(Math.Max(0, width - 1 - kv.Value.X), kv.Value.Y) : kv.Value;
            return copy;
        }

        private static void CheckFrame(
            List<string> rows,
            string label,
            int w,
            int h,
            HashSet<char> palKeys,
            List<StudioSpriteValidationIssue> issues)
        {
            if (rows.Count != h)
            {
                issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"{label} has {rows.Count} rows, expected {h}." });
                return;
            }
            for (int y = 0; y < rows.Count; y++)
            {
                if (rows[y].Length != w)
                    issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"{label} row {y} is {rows[y].Length} wide, expected {w}." });
                for (int x = 0; x < rows[y].Length; x++)
                {
                    char c = rows[y][x];
                    if (c != '.' && !palKeys.Contains(c))
                    {
                        issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"{label} uses unmapped palette glyph '{c}'." });
                        return;
                    }
                }
            }
        }

        private static void ReadRows(JsonNode node, List<string> dest)
        {
            var arr = node.AsArray();
            if (arr == null) return;
            for (int i = 0; i < arr.Count; i++) dest.Add(arr[i].AsString(string.Empty));
        }

        private static JsonNode WriteRows(List<string> rows)
        {
            var arr = JsonNode.NewArray();
            for (int i = 0; i < rows.Count; i++) arr.Add(JsonNode.FromString(rows[i]));
            return arr;
        }

        private static void ResizeRowsInPlace(List<string> rows, int w, int h)
        {
            var next = new List<string>(h);
            for (int y = 0; y < h; y++)
            {
                string src = y < rows.Count ? rows[y] : string.Empty;
                next.Add(src.Length >= w ? src.Substring(0, w) : src + new string('.', w - src.Length));
            }
            rows.Clear();
            rows.AddRange(next);
        }

        private static string ReverseString(string s)
        {
            char[] arr = s.ToCharArray();
            Array.Reverse(arr);
            return new string(arr);
        }
    }
}
