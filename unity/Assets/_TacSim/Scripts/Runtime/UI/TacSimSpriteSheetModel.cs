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
        /// <summary>Palette entries whose material the game does not know, as written. Only the author can mend them.</summary>
        public readonly Dictionary<string, JsonNode> UnknownPalette = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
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

    public sealed class StudioSpriteMuzzleFinding
    {
        public string Code = string.Empty;
        public string Facing = string.Empty;
        public string WeaponId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioSpriteMuzzleAuditReport
    {
        public readonly List<string> BoundWeaponSlots = new List<string>();
        public readonly List<string> PinnedWeapons = new List<string>();
        public readonly List<StudioSpriteMuzzleFinding> Findings = new List<StudioSpriteMuzzleFinding>();
        public int Score = 100;
    }

    public sealed class StudioSpriteContrastReport
    {
        public int FilledPixels;
        public int MinLuma;
        public int MaxLuma;
        public int LuminanceSpan;
        public bool HasDarkOutline;
        public bool HasHighlight;
        public int TeamPixelPct;
        public int ContrastScore;
        public readonly List<string> Warnings = new List<string>();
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
            else
            {
                sheet.Anchor = new StudioPixelCoord(sheet.Width / 2, Math.Max(0, sheet.Height - 1));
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
                    else
                    {
                        sheet.UnknownPalette[kv.Key] = kv.Value.Clone();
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

        /// <summary>Write a sheet into the look it was read from. A field that the model does not know stays.</summary>
        public static JsonNode ApplyToDoc(JsonNode originalDoc, StudioSpriteSheetModel sheet)
        {
            var root = (originalDoc != null && originalDoc.IsObject) ? originalDoc.Clone() : JsonNode.NewObject();
            if (sheet == null)
            {
                var objMap = root.AsObject();
                objMap?.Remove("sprites");
                return root;
            }

            if (!root["sprites"].IsObject) root["sprites"] = JsonNode.NewObject();
            var sp = root["sprites"];
            var sz = JsonNode.NewArray();
            sz.Add(JsonNode.FromLong(sheet.Width));
            sz.Add(JsonNode.FromLong(sheet.Height));
            sp["size"] = sz;

            var anc = JsonNode.NewArray();
            anc.Add(JsonNode.FromLong(sheet.Anchor.X));
            anc.Add(JsonNode.FromLong(sheet.Anchor.Y));
            sp["anchor"] = anc;

            var pal = JsonNode.NewObject();
            foreach (var kv in sheet.UnknownPalette) pal[kv.Key] = kv.Value.Clone();
            for (int i = 0; i < sheet.Palette.Count; i++)
            {
                var p = sheet.Palette[i];
                if (p.Glyph != '.' && ValidMaterials.Contains(p.Material))
                    pal[p.Glyph.ToString()] = JsonNode.FromString(p.Material);
            }
            sp["palette"] = pal;

            if (!sp["facings"].IsObject) sp["facings"] = JsonNode.NewObject();
            var facings = sp["facings"];
            for (int i = 0; i < AllFacings.Length; i++)
            {
                string fName = AllFacings[i];
                if (!sheet.Facings.TryGetValue(fName, out var f))
                {
                    facings.RemoveKey(fName);
                    continue;
                }
                var fObj = facings[fName].IsObject ? facings[fName] : JsonNode.NewObject();
                fObj["still"] = WriteRows(f.Still);
                var mov = JsonNode.NewArray();
                for (int m = 0; m < f.Moving.Count; m++) mov.Add(WriteRows(f.Moving[m]));
                fObj["moving"] = mov;
                if (f.Wreck != null && f.Wreck.Count > 0) fObj["wreck"] = WriteRows(f.Wreck);
                else fObj.RemoveKey("wreck");
                fObj.RemoveKey("muzzles");
                if (f.Muzzles.Count > 0)
                {
                    var muz = JsonNode.NewObject();
                    int writtenMuzzles = 0;
                    foreach (var kv in f.Muzzles)
                    {
                        if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                        var pair = JsonNode.NewArray();
                        pair.Add(JsonNode.FromLong(Math.Max(0, kv.Value.X)));
                        pair.Add(JsonNode.FromLong(Math.Max(0, kv.Value.Y)));
                        muz[kv.Key.Trim()] = pair;
                        writtenMuzzles++;
                    }
                    if (writtenMuzzles > 0) fObj["muzzles"] = muz;
                }
                facings[fName] = fObj;
            }

            sp.RemoveKey("wreck");
            if (sheet.Wreck.Count > 0)
            {
                var wrk = JsonNode.NewArray();
                for (int i = 0; i < sheet.Wreck.Count; i++) wrk.Add(WriteRows(sheet.Wreck[i]));
                sp["wreck"] = wrk;
            }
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
            if (target == null) return;
            string blankRow = new string('.', sheet.Width);
            while (target.Count < sheet.Height) target.Add(blankRow);

            string row = target[y] ?? string.Empty;
            if (row.Length < sheet.Width) row = row + new string('.', sheet.Width - row.Length);
            char[] chars = row.ToCharArray();
            chars[x] = glyph;
            if (mirrorX)
            {
                int mx = sheet.Width - 1 - x;
                if (mx >= 0 && mx < chars.Length) chars[mx] = glyph;
            }
            target[y] = new string(chars);
        }

        public static char SamplePixel(StudioSpriteSheetModel sheet, string facing, string pose, int frameIndex, int x, int y)
        {
            if (sheet == null || x < 0 || x >= sheet.Width || y < 0 || y >= sheet.Height) return '.';
            List<string> target = ResolveEditableRows(sheet, facing, pose, frameIndex);
            if (target == null || y >= target.Count) return '.';
            string row = target[y] ?? string.Empty;
            return x < row.Length ? row[x] : '.';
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

        public static bool RemoveMuzzle(StudioSpriteSheetModel sheet, string facing, string weaponId)
        {
            if (sheet == null || string.IsNullOrWhiteSpace(weaponId)) return false;
            if (!sheet.Facings.TryGetValue(facing, out var f)) return false;
            return f.Muzzles.Remove(weaponId.Trim());
        }

        public static void FloodFill(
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
            if (target == null) return;
            ResizeRowsInPlace(target, sheet.Width, sheet.Height);

            char[][] grid = new char[sheet.Height][];
            for (int r = 0; r < sheet.Height; r++) grid[r] = target[r].ToCharArray();

            char srcGlyph = grid[y][x];
            if (srcGlyph == glyph) return;

            FloodFillFrom(grid, sheet.Width, sheet.Height, x, y, srcGlyph, glyph);
            if (mirrorX)
                FloodFillFrom(grid, sheet.Width, sheet.Height, sheet.Width - 1 - x, y, srcGlyph, glyph);

            for (int r = 0; r < sheet.Height; r++) target[r] = new string(grid[r]);
        }

        public static void ShiftFrame(
            StudioSpriteSheetModel sheet,
            string facing,
            string pose,
            int frameIndex,
            int dx,
            int dy)
        {
            if (sheet == null || (dx == 0 && dy == 0)) return;
            List<string> target = ResolveEditableRows(sheet, facing, pose, frameIndex);
            if (target == null) return;
            ResizeRowsInPlace(target, sheet.Width, sheet.Height);

            var next = new List<string>(sheet.Height);
            for (int y = 0; y < sheet.Height; y++)
            {
                int sy = y - dy;
                char[] row = new char[sheet.Width];
                for (int x = 0; x < sheet.Width; x++)
                {
                    int sx = x - dx;
                    row[x] = (sy >= 0 && sy < sheet.Height && sx >= 0 && sx < sheet.Width)
                        ? target[sy][sx]
                        : '.';
                }
                next.Add(new string(row));
            }
            target.Clear();
            target.AddRange(next);
        }

        public static void FlipFrameHorizontal(
            StudioSpriteSheetModel sheet,
            string facing,
            string pose,
            int frameIndex)
        {
            if (sheet == null) return;
            List<string> target = ResolveEditableRows(sheet, facing, pose, frameIndex);
            if (target == null) return;
            ResizeRowsInPlace(target, sheet.Width, sheet.Height);
            for (int y = 0; y < target.Count; y++)
                target[y] = ReverseString(target[y]);
        }

        public static bool CopyStillToMovingFrame(StudioSpriteSheetModel sheet, string facing, int index)
        {
            if (sheet == null || !sheet.Facings.TryGetValue(facing, out var f)) return false;
            if (index < 0 || index >= f.Moving.Count) return false;
            f.Moving[index] = new List<string>(f.Still);
            return true;
        }

        private static HashSet<char> UnknownGlyphs(StudioSpriteSheetModel sheet)
        {
            var glyphs = new HashSet<char>();
            foreach (string key in sheet.UnknownPalette.Keys)
                if (key.Length == 1) glyphs.Add(key[0]);
            return glyphs;
        }

        public static int RepairSheet(StudioSpriteSheetModel sheet)
        {
            if (sheet == null) return 0;
            int fixedCount = 0;

            int w = Math.Max(1, Math.Min(SpriteMax, sheet.Width <= 0 ? 16 : sheet.Width));
            int h = Math.Max(1, Math.Min(SpriteMax, sheet.Height <= 0 ? 14 : sheet.Height));
            if (w != sheet.Width || h != sheet.Height)
            {
                sheet.Width = w;
                sheet.Height = h;
                fixedCount++;
            }

            int ax = Math.Max(0, Math.Min(w - 1, sheet.Anchor.X));
            int ay = Math.Max(0, Math.Min(h - 1, sheet.Anchor.Y));
            if (ax != sheet.Anchor.X || ay != sheet.Anchor.Y)
            {
                sheet.Anchor = new StudioPixelCoord(ax, ay);
                fixedCount++;
            }

            // The pixels of a glyph with an unknown material stay: the material may be a slip of the pen.
            var seenPalette = UnknownGlyphs(sheet);
            var cleanPalette = new List<StudioSpritePaletteEntry>();
            for (int i = 0; i < sheet.Palette.Count; i++)
            {
                var p = sheet.Palette[i];
                if (p.Glyph != '.' && ValidMaterials.Contains(p.Material) && seenPalette.Add(p.Glyph))
                    cleanPalette.Add(p);
                else
                    fixedCount++;
            }
            if (cleanPalette.Count == 0 && sheet.UnknownPalette.Count == 0)
            {
                AddDefaultPalette(cleanPalette);
                for (int i = 0; i < cleanPalette.Count; i++) seenPalette.Add(cleanPalette[i].Glyph);
                fixedCount++;
            }
            sheet.Palette.Clear();
            sheet.Palette.AddRange(cleanPalette);

            foreach (var kv in sheet.Facings)
            {
                var f = kv.Value;
                fixedCount += SanitizeFrameInPlace(f.Still, w, h, seenPalette);
                for (int m = 0; m < f.Moving.Count; m++)
                    fixedCount += SanitizeFrameInPlace(f.Moving[m], w, h, seenPalette);
                while (f.Moving.Count < MovingMinFrames)
                {
                    f.Moving.Add(new List<string>(f.Still));
                    fixedCount++;
                }
                while (f.Moving.Count > MovingMaxFrames)
                {
                    f.Moving.RemoveAt(f.Moving.Count - 1);
                    fixedCount++;
                }
                if (f.Wreck != null)
                    fixedCount += SanitizeFrameInPlace(f.Wreck, w, h, seenPalette);
                var mKeys = new List<string>(f.Muzzles.Keys);
                var cleanedMuzzles = new Dictionary<string, StudioPixelCoord>(StringComparer.Ordinal);
                for (int i = 0; i < mKeys.Count; i++)
                {
                    string rawKey = mKeys[i];
                    var mc = f.Muzzles[rawKey];
                    string cleanKey = (rawKey ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(cleanKey))
                    {
                        fixedCount++;
                        continue;
                    }
                    int cx = Math.Max(0, Math.Min(w - 1, mc.X));
                    int cy = Math.Max(0, Math.Min(h - 1, mc.Y));
                    if (cleanKey != rawKey || cx != mc.X || cy != mc.Y)
                        fixedCount++;
                    cleanedMuzzles[cleanKey] = new StudioPixelCoord(cx, cy);
                }
                f.Muzzles.Clear();
                foreach (var mkv in cleanedMuzzles) f.Muzzles[mkv.Key] = mkv.Value;
            }

            List<string> fallbackStill = null;
            if (sheet.Facings.TryGetValue("front", out var ff)) fallbackStill = ff.Still;
            else if (sheet.Facings.TryGetValue("right", out var fr)) fallbackStill = fr.Still;
            else if (sheet.Facings.TryGetValue("rear", out var fb)) fallbackStill = fb.Still;
            if (fallbackStill == null)
            {
                fallbackStill = new List<string>(h);
                string blank = new string('.', w);
                for (int r = 0; r < h; r++) fallbackStill.Add(blank);
            }

            for (int i = 0; i < RequiredFacings.Length; i++)
            {
                string req = RequiredFacings[i];
                if (!sheet.Facings.ContainsKey(req))
                {
                    var nf = new StudioSpriteFacingModel();
                    nf.Still.AddRange(fallbackStill);
                    nf.Moving.Add(new List<string>(fallbackStill));
                    nf.Moving.Add(new List<string>(fallbackStill));
                    sheet.Facings[req] = nf;
                    fixedCount++;
                }
            }

            for (int i = 0; i < sheet.Wreck.Count; i++)
                fixedCount += SanitizeFrameInPlace(sheet.Wreck[i], w, h, seenPalette);

            bool hasDiagonal = false;
            for (int i = 0; i < DiagonalFacings.Length; i++)
                if (sheet.Facings.ContainsKey(DiagonalFacings[i])) hasDiagonal = true;
            if (hasDiagonal && sheet.Facings.Count < AllFacings.Length)
            {
                int beforeCount = sheet.Facings.Count;
                UpgradeToEightFacings(sheet);
                fixedCount += Math.Max(0, sheet.Facings.Count - beforeCount);
            }

            int facingWrecks = 0;
            foreach (var f in sheet.Facings.Values)
                if (f.Wreck != null && f.Wreck.Count > 0) facingWrecks++;
            if (facingWrecks < sheet.Facings.Count && sheet.Wreck.Count == 0)
            {
                sheet.Wreck.Add(new List<string>(sheet.Facings["front"].Still));
                fixedCount++;
            }

            return fixedCount;
        }

        public static StudioSpriteMuzzleAuditReport AuditMuzzlesAgainstUnits(
            StudioSpriteSheetModel sheet,
            IList<string> boundWeaponSlots)
        {
            var report = new StudioSpriteMuzzleAuditReport();
            if (sheet == null) return report;

            var slotSet = new HashSet<string>(StringComparer.Ordinal);
            if (boundWeaponSlots != null)
            {
                for (int i = 0; i < boundWeaponSlots.Count; i++)
                {
                    string s = boundWeaponSlots[i] != null ? boundWeaponSlots[i].Trim() : string.Empty;
                    if (!string.IsNullOrEmpty(s) && slotSet.Add(s))
                        report.BoundWeaponSlots.Add(s);
                }
            }

            var pinnedSet = new HashSet<string>(StringComparer.Ordinal);
            for (int fIdx = 0; fIdx < AllFacings.Length; fIdx++)
            {
                string fName = AllFacings[fIdx];
                if (!sheet.Facings.TryGetValue(fName, out var f)) continue;
                foreach (var kv in f.Muzzles)
                {
                    if (pinnedSet.Add(kv.Key)) report.PinnedWeapons.Add(kv.Key);
                    if (slotSet.Count > 0 && !slotSet.Contains(kv.Key))
                    {
                        report.Findings.Add(new StudioSpriteMuzzleFinding
                        {
                            Code = "UNKNOWN_MUZZLE_WEAPON",
                            Facing = fName,
                            WeaponId = kv.Key,
                            Message = $"Facing '{fName}' pins muzzle '{kv.Key}' which is not a weapon slot on bound unit(s).",
                        });
                    }
                }
            }

            string[] primaryFacings = { "front", "right" };
            for (int sIdx = 0; sIdx < report.BoundWeaponSlots.Count; sIdx++)
            {
                string slot = report.BoundWeaponSlots[sIdx];
                for (int pIdx = 0; pIdx < primaryFacings.Length; pIdx++)
                {
                    string fName = primaryFacings[pIdx];
                    if (!sheet.Facings.TryGetValue(fName, out var f)) continue;
                    if (!f.Muzzles.ContainsKey(slot))
                    {
                        report.Findings.Add(new StudioSpriteMuzzleFinding
                        {
                            Code = "MISSING_PRIMARY_MUZZLE",
                            Facing = fName,
                            WeaponId = slot,
                            Message = $"Bound unit weapon slot '{slot}' has no muzzle pin on facing '{fName}'.",
                        });
                    }
                }
            }

            report.Score = Math.Max(0, 100 - report.Findings.Count * 15);
            return report;
        }

        public static int SyncMuzzlesToUnits(StudioSpriteSheetModel sheet, IList<string> boundWeaponSlots)
        {
            if (sheet == null || boundWeaponSlots == null || boundWeaponSlots.Count == 0) return 0;
            var uniqueSlots = new List<string>();
            var slotSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < boundWeaponSlots.Count; i++)
            {
                string s = boundWeaponSlots[i] != null ? boundWeaponSlots[i].Trim() : string.Empty;
                if (!string.IsNullOrEmpty(s) && slotSet.Add(s)) uniqueSlots.Add(s);
            }
            if (uniqueSlots.Count == 0) return 0;

            int fixedCount = 0;
            for (int fIdx = 0; fIdx < AllFacings.Length; fIdx++)
            {
                string fName = AllFacings[fIdx];
                if (!sheet.Facings.TryGetValue(fName, out var f)) continue;
                var kept = new Dictionary<string, StudioPixelCoord>(StringComparer.Ordinal);
                var unknownCoords = new List<StudioPixelCoord>();
                foreach (var kv in f.Muzzles)
                {
                    if (slotSet.Contains(kv.Key)) kept[kv.Key] = kv.Value;
                    else
                    {
                        unknownCoords.Add(kv.Value);
                        fixedCount++;
                    }
                }

                bool isPrimary = fName == "front" || fName == "right";
                int reusedIdx = 0;
                for (int i = 0; i < uniqueSlots.Count; i++)
                {
                    string slot = uniqueSlots[i];
                    if (kept.ContainsKey(slot)) continue;
                    if (reusedIdx < unknownCoords.Count)
                    {
                        kept[slot] = unknownCoords[reusedIdx++];
                    }
                    else if (isPrimary)
                    {
                        kept[slot] = fName == "right"
                            ? new StudioPixelCoord(Math.Max(0, sheet.Width - 2), Math.Max(0, (int)Math.Floor(sheet.Height * 0.3)))
                            : new StudioPixelCoord(Math.Max(0, sheet.Width / 2), Math.Max(0, (int)Math.Floor(sheet.Height * 0.25)));
                        fixedCount++;
                    }
                }

                f.Muzzles.Clear();
                foreach (var kv in kept) f.Muzzles[kv.Key] = kv.Value;
            }
            return fixedCount;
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

        public static string OppositeHorizontalFacing(string facing)
        {
            switch (facing)
            {
                case "right": return "left";
                case "left": return "right";
                case "front_right": return "front_left";
                case "front_left": return "front_right";
                case "rear_right": return "rear_left";
                case "rear_left": return "rear_right";
                default: return string.Empty;
            }
        }

        public static bool MirrorFacing(StudioSpriteSheetModel sheet, string fromFacing, string toFacing)
        {
            if (sheet == null || string.IsNullOrEmpty(fromFacing) || string.IsNullOrEmpty(toFacing)) return false;
            if (string.Equals(fromFacing, toFacing, StringComparison.Ordinal)) return false;
            if (!sheet.Facings.TryGetValue(fromFacing, out var src)) return false;

            var mirrored = new StudioSpriteFacingModel();
            for (int r = 0; r < src.Still.Count; r++)
                mirrored.Still.Add(ReverseString(src.Still[r]));
            for (int m = 0; m < src.Moving.Count; m++)
            {
                var mf = new List<string>(src.Moving[m].Count);
                for (int r = 0; r < src.Moving[m].Count; r++)
                    mf.Add(ReverseString(src.Moving[m][r]));
                mirrored.Moving.Add(mf);
            }
            if (src.Wreck != null)
            {
                mirrored.Wreck = new List<string>(src.Wreck.Count);
                for (int r = 0; r < src.Wreck.Count; r++)
                    mirrored.Wreck.Add(ReverseString(src.Wreck[r]));
            }
            foreach (var kv in src.Muzzles)
            {
                int mx = Math.Max(0, Math.Min(sheet.Width - 1, sheet.Width - 1 - kv.Value.X));
                mirrored.Muzzles[kv.Key] = new StudioPixelCoord(mx, kv.Value.Y);
            }
            sheet.Facings[toFacing] = mirrored;
            return true;
        }

        public static void UpgradeToEightFacings(StudioSpriteSheetModel sheet)
        {
            if (sheet == null) return;
            if (!sheet.Facings.ContainsKey("front") || !sheet.Facings.ContainsKey("rear") ||
                !sheet.Facings.TryGetValue("right", out var right)) return;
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

        private static int CardinalWreckIndex(string facing)
        {
            switch (facing)
            {
                case "front": return 0;
                case "rear": return 1;
                case "right":
                case "front_right":
                case "rear_right": return 2;
                case "left":
                case "front_left":
                case "rear_left": return 3;
                default: return 0;
            }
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
            int NormStep(int len) => ((step % len) + len) % len;
            if (mode == "wreck")
            {
                if (f.Wreck != null && f.Wreck.Count > 0)
                {
                    src = f.Wreck;
                }
                else if (sheet.Wreck.Count > 0)
                {
                    src = sheet.Wreck[CardinalWreckIndex(facing) % sheet.Wreck.Count];
                    mirrored = false;
                }
                else
                {
                    src = f.Still;
                }
            }
            else if (mode == "moving" && f.Moving.Count > 0)
            {
                src = f.Moving[NormStep(f.Moving.Count)];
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
            Color teamDark = new Color(0x1d / 255f, 0x4f / 255f, 0x8a / 255f);
            Color teamMid = new Color(0x3b / 255f, 0x82 / 255f, 0xf6 / 255f);
            Color teamLight = new Color(0x93 / 255f, 0xc5 / 255f, 0xfd / 255f);
            if (teamPreset == "crimson")
            {
                teamDark = new Color(0x88 / 255f, 0x1b / 255f, 0x2c / 255f);
                teamMid = new Color(0xe1 / 255f, 0x1d / 255f, 0x48 / 255f);
                teamLight = new Color(0xfd / 255f, 0xa4 / 255f, 0xaf / 255f);
            }
            else if (teamPreset == "amber")
            {
                teamDark = new Color(0x92 / 255f, 0x40 / 255f, 0x0e / 255f);
                teamMid = new Color(0xf5 / 255f, 0x9e / 255f, 0x0b / 255f);
                teamLight = new Color(0xfd / 255f, 0xe6 / 255f, 0x8a / 255f);
            }
            else if (teamPreset == "emerald")
            {
                teamDark = new Color(0x06 / 255f, 0x5f / 255f, 0x46 / 255f);
                teamMid = new Color(0x10 / 255f, 0xb9 / 255f, 0x81 / 255f);
                teamLight = new Color(0x6e / 255f, 0xe7 / 255f, 0xb7 / 255f);
            }
            else if (teamPreset == "ghost")
            {
                teamDark = new Color(0x47 / 255f, 0x55 / 255f, 0x69 / 255f);
                teamMid = new Color(0x94 / 255f, 0xa3 / 255f, 0xb8 / 255f);
                teamLight = new Color(0xe2 / 255f, 0xe8 / 255f, 0xf0 / 255f);
            }

            switch (material)
            {
                case "team-dark": return teamDark;
                case "team": return teamMid;
                case "team-light": return teamLight;
                case "black": return new Color(0x11 / 255f, 0x16 / 255f, 0x1f / 255f);
                case "steel-dark": return new Color(0x46 / 255f, 0x51 / 255f, 0x60 / 255f);
                case "steel": return new Color(0x7d / 255f, 0x8b / 255f, 0x9e / 255f);
                case "steel-light": return new Color(0xbc / 255f, 0xc6 / 255f, 0xd4 / 255f);
                case "pale": return new Color(0xee / 255f, 0xf4 / 255f, 0xfb / 255f);
                case "rubber": return new Color(0x2c / 255f, 0x31 / 255f, 0x3a / 255f);
                case "rubber-light": return new Color(0x49 / 255f, 0x51 / 255f, 0x5e / 255f);
                case "lamp": return new Color(0xff / 255f, 0xd6 / 255f, 0x59 / 255f);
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
                else if (!palKeys.Add(p.Glyph))
                    issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"Duplicate palette key '{p.Glyph}'." });
            }
            foreach (var kv in sheet.UnknownPalette)
                issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"Palette key \"{kv.Key}\" has the unknown material {kv.Value.ToJson()}. Give it one of: {string.Join(", ", ValidMaterials)}." });
            palKeys.UnionWith(UnknownGlyphs(sheet));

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
            string wKey = string.IsNullOrWhiteSpace(weaponId) ? "cannon" : weaponId.Trim();
            var sheet = new StudioSpriteSheetModel { Width = 16, Height = 14, Anchor = new StudioPixelCoord(8, 11) };
            AddDefaultPalette(sheet.Palette);

            if (string.Equals(kind, "drone", StringComparison.OrdinalIgnoreCase))
            {
                sheet.Anchor = new StudioPixelCoord(8, 10);
                string[] droneStill =
                {
                    "................", "..kkk......kkk..", ".kmmmk....kmmmk.", "...kskkkkkksk...",
                    "....kkllllkk....", "...kdtggggtdk...", "...kdttttttdk...", "....kkddddkk....",
                    ".....ksmmsk.....", "......kssk......", "................", "................",
                    "................", "................",
                };
                string[] droneMove =
                {
                    "................", ".kmmmk....kmmmk.", "..kkk......kkk..", "...kskkkkkksk...",
                    "....kkllllkk....", "...kdtggggtdk...", "...kdttttttdk...", "....kkddddkk....",
                    ".....ksmmsk.....", "......kggk......", "................", "................",
                    "................", "................",
                };
                string[] droneWreck =
                {
                    "................", "................", "................", "................",
                    "................", "................", "................", "................",
                    "....kkkkkkkk....", "...ksddssddsk...", "..kksmmkkddskk..", "..kkkkkkkkkkkk..",
                    "................", "................",
                };
                var df = new StudioSpriteFacingModel();
                df.Still.AddRange(droneStill);
                df.Moving.Add(new List<string>(droneMove));
                df.Moving.Add(new List<string>(droneStill));
                df.Muzzles[wKey] = new StudioPixelCoord(8, 8);

                var dr = new StudioSpriteFacingModel();
                dr.Still.AddRange(droneStill);
                dr.Moving.Add(new List<string>(droneMove));
                dr.Moving.Add(new List<string>(droneStill));

                var dSide = new StudioSpriteFacingModel();
                dSide.Still.AddRange(droneStill);
                dSide.Moving.Add(new List<string>(droneMove));
                dSide.Moving.Add(new List<string>(droneStill));
                dSide.Muzzles[wKey] = new StudioPixelCoord(12, 6);

                sheet.Facings["front"] = df;
                sheet.Facings["rear"] = dr;
                sheet.Facings["right"] = dSide;
                sheet.Wreck.Add(new List<string>(droneWreck));
                return sheet;
            }

            if (string.Equals(kind, "corvette", StringComparison.OrdinalIgnoreCase))
            {
                sheet.Anchor = new StudioPixelCoord(8, 12);
                string[] cFront =
                {
                    ".......kk.......", "......khhk......", ".....kllllk.....", ".....ktggtk.....",
                    "....kdtlltdk....", "...kkttttttkk...", "..ksmttttttmsk..", ".kssddttttddssk.",
                    ".kkddddttttddkk.", "..kkddddddddkk..", "....kssssssk....", "....ksk..ksk....",
                    "....kkk..kkk....", "................",
                };
                var cFrontMove = new List<string>(cFront);
                cFrontMove[12] = "....kgk..kgk....";
                cFrontMove[13] = "....kpk..kpk....";
                string[] cSide =
                {
                    "................", "................", "................", ".....kkkkk......",
                    "....klllltk.....", "...kddttttttkk..", "..ksddttttttghhk", "..ksddddtttttttk",
                    "...kdddddddddkk.", "....ksssssskk...", ".....kkkkkk.....", "................",
                    "................", "................",
                };
                var cSideMove = new List<string>(cSide);
                cSideMove[6] = ".gksddttttttghhk";
                cSideMove[7] = ".pksddddtttttttk";
                string[] cWreck =
                {
                    "................", "................", "................", "................",
                    "................", ".....kk..kk.....", "...ksddkkddsk...", "..kddsskkssddk..",
                    ".kssddksskkddsk.", "..kkkkkkkkkkkk..", "................", "................",
                    "................", "................",
                };
                var cf = new StudioSpriteFacingModel();
                cf.Still.AddRange(cFront);
                cf.Moving.Add(new List<string>(cFrontMove));
                cf.Moving.Add(new List<string>(cFront));
                cf.Muzzles[wKey] = new StudioPixelCoord(8, 1);

                var cr = new StudioSpriteFacingModel();
                cr.Still.AddRange(cFront);
                cr.Moving.Add(new List<string>(cFrontMove));
                cr.Moving.Add(new List<string>(cFront));

                var cs = new StudioSpriteFacingModel();
                cs.Still.AddRange(cSide);
                cs.Moving.Add(new List<string>(cSideMove));
                cs.Moving.Add(new List<string>(cSide));
                cs.Muzzles[wKey] = new StudioPixelCoord(14, 6);

                sheet.Facings["front"] = cf;
                sheet.Facings["rear"] = cr;
                sheet.Facings["right"] = cs;
                sheet.Wreck.Add(new List<string>(cWreck));
                return sheet;
            }

            if (string.Equals(kind, "freighter", StringComparison.OrdinalIgnoreCase))
            {
                sheet.Anchor = new StudioPixelCoord(8, 12);
                string[] frFront =
                {
                    "................", ".....kkkkkk.....", "....kllggllk....", "....kttttttk....",
                    "..kkkddddddkkk..", ".kmmkttttttkmmk.", ".kmhkttttttkhmk.", ".kmmkddddddkmmk.",
                    ".ksskddddddkssk.", ".kmmkttttttkmmk.", ".kssksssssskssk.", "..kkksskksskkk..",
                    "....kkk..kkk....", "................",
                };
                var frFrontMove = new List<string>(frFront);
                frFrontMove[12] = "....kgk..kgk....";
                frFrontMove[13] = "....kpk..kpk....";
                string[] frSide =
                {
                    "................", "................", "................", "...kkkkkkkkkk...",
                    "..kmmkmmkllllk..", ".ksddkmmktttggk.", ".ksddkhhktttttk.", ".ksddkmmkdddddk.",
                    "..kssksskddddk..", "...kkkkkkkkkk...", "................", "................",
                    "................", "................",
                };
                var frSideMove = new List<string>(frSide);
                frSideMove[5] = "gksddkmmktttggk.";
                frSideMove[6] = "pksddkhhktttttk.";
                string[] frWreck =
                {
                    "................", "................", "................", "................",
                    "................", "...kkk....kkk...", "..kmmksskkmmk...", ".kssddkmmkddssk.",
                    ".kmmkssddkssmmk.", "..kkkkkkkkkkkk..", "................", "................",
                    "................", "................",
                };
                var ff = new StudioSpriteFacingModel();
                ff.Still.AddRange(frFront);
                ff.Moving.Add(new List<string>(frFrontMove));
                ff.Moving.Add(new List<string>(frFront));
                ff.Muzzles[wKey] = new StudioPixelCoord(8, 2);

                var fr = new StudioSpriteFacingModel();
                fr.Still.AddRange(frFront);
                fr.Moving.Add(new List<string>(frFrontMove));
                fr.Moving.Add(new List<string>(frFront));

                var fs = new StudioSpriteFacingModel();
                fs.Still.AddRange(frSide);
                fs.Moving.Add(new List<string>(frSideMove));
                fs.Moving.Add(new List<string>(frSide));
                fs.Muzzles[wKey] = new StudioPixelCoord(14, 5);

                sheet.Facings["front"] = ff;
                sheet.Facings["rear"] = fr;
                sheet.Facings["right"] = fs;
                sheet.Wreck.Add(new List<string>(frWreck));
                return sheet;
            }

            if (string.Equals(kind, "turret", StringComparison.OrdinalIgnoreCase))
            {
                sheet.Anchor = new StudioPixelCoord(8, 12);
                string[] tFront =
                {
                    "................", "......khhk......", "......kmmk......", ".....kkmmkk.....",
                    "....kllllllk....", "...kdtlggltdk...", "...kdttttttdk...", "...kddddddddk...",
                    "..kksssssssskk..", ".ksmmddddddmmsk.", ".kssddddddddssk.", ".kssssssssssssk.",
                    "..kkkkkkkkkkkk..", "................",
                };
                var tFrontMove = new List<string>(tFront);
                tFrontMove[1] = "................";
                tFrontMove[2] = "......khhk......";
                tFrontMove[3] = ".....kkggkk.....";
                string[] tSide =
                {
                    "................", "................", "................", "....kkkkkk......",
                    "...kllllttk.....", "...kdtttttkhhhhk", "...kdtttttkkkkk.", "...kddddddk.....",
                    "..kksssssskk....", ".ksmmddddmmsk...", ".kssddddddssk...", ".kssssssssssk...",
                    "..kkkkkkkkkk....", "................",
                };
                var tSideMove = new List<string>(tSide);
                tSideMove[5] = "...kdttttkggk...";
                string[] tWreck =
                {
                    "................", "................", "................", "................",
                    "................", "................", "....kk....kk....", "...kssk..kddk...",
                    "..kddsskkssddk..", ".ksmmddssddmmsk.", ".kssssssssssssk.", "..kkkkkkkkkkkk..",
                    "................", "................",
                };
                var tf = new StudioSpriteFacingModel();
                tf.Still.AddRange(tFront);
                tf.Moving.Add(new List<string>(tFrontMove));
                tf.Moving.Add(new List<string>(tFront));
                tf.Muzzles[wKey] = new StudioPixelCoord(8, 1);

                var tr = new StudioSpriteFacingModel();
                tr.Still.AddRange(tFront);
                tr.Moving.Add(new List<string>(tFrontMove));
                tr.Moving.Add(new List<string>(tFront));

                var ts = new StudioSpriteFacingModel();
                ts.Still.AddRange(tSide);
                ts.Moving.Add(new List<string>(tSideMove));
                ts.Moving.Add(new List<string>(tSide));
                ts.Muzzles[wKey] = new StudioPixelCoord(15, 5);

                sheet.Facings["front"] = tf;
                sheet.Facings["rear"] = tr;
                sheet.Facings["right"] = ts;
                sheet.Wreck.Add(new List<string>(tWreck));
                return sheet;
            }

            bool isWalker = string.Equals(kind, "walker", StringComparison.OrdinalIgnoreCase);
            if (isWalker) sheet.Anchor = new StudioPixelCoord(6, 13);

            string[] frontStill = isWalker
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
                    ".krkddddddddkrk.", ".kukkkkkkkkkkuk.", ".krkksssssskkrk.", ".kuk........kuk.",
                    ".kkk........kkk.", "................",
                };
            string[] frontMove = isWalker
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
                    ".kukddddddddkuk.", ".krkkkkkkkkkkrk.", ".kukksssssskkuk.", ".krk........krk.",
                    ".kkk........kkk.", "................",
                };
            string[] sideStill = isWalker
                ? new[]
                {
                    "......kkkk......", ".....kllllk.....", ".....ktttggk....", "....kkttttkk....",
                    "....kdttttmhhk..", "....kdttttmkk...", "....kkddddkk....", "......kddk......",
                    "......kssk......", ".....ksmsk......", ".....kdkdk......", ".....krkrk......",
                    "....krrkrrk.....", "....kkkkkkk.....",
                }
                : new[]
                {
                    "................", "................", ".....kkkkk......", "....klllltkhhhhk",
                    "....ktttttkkkkk.", "..kkdttttttdkk..", ".kddttttttttggk.", ".kddddddddddddk.",
                    ".kkkkkkkkkkkkkk.", ".krurururururuk.", ".krurururururuk.", "..kkkkkkkkkkkk..",
                    "................", "................",
                };
            string[] sideMove = isWalker
                ? new[]
                {
                    "......kkkk......", ".....kllllk.....", ".....ktttggk....", "....kkttttkk....",
                    "....kdttttmhhk..", "....kdttttmkk...", "....kkddddkk....", "......kddk......",
                    ".....ks..sk.....", "....ksm..msk....", "...kdk....kdk...", "...krk....krk...",
                    "..krrk....krrk..", "..kkkk....kkkk..",
                }
                : new[]
                {
                    "................", "................", ".....kkkkk......", "....klllltkhhhhk",
                    "....ktttttkkkkk.", "..kkdttttttdkk..", ".kddttttttttggk.", ".kddddddddddddk.",
                    ".kkkkkkkkkkkkkk.", ".kururururururk.", ".kururururururk.", "..kkkkkkkkkkkk..",
                    "................", "................",
                };
            string[] wreck = isWalker
                ? new[]
                {
                    "................", "................", "................", "................",
                    "................", "................", "................", "....kk....kk....",
                    "...kssk..kdkk...", "..kddsskkddsk...", ".kkrrddssddrrk..", ".krrkddkkddkrrk.",
                    ".kkkkkkkkkkkkkk.", "................",
                }
                : new[]
                {
                    "................", "................", "................", "................",
                    "................", "....kk....kk....", "...kssk..kdkk...", "..kddsskkddssk..",
                    ".kddssddddssddk.", ".krrkksssskkrrk.", ".krrururururrrk.", "..kkkkkkkkkkkk..",
                    "................", "................",
                };

            var fFront = new StudioSpriteFacingModel();
            fFront.Still.AddRange(frontStill);
            fFront.Moving.Add(new List<string>(frontMove));
            fFront.Moving.Add(new List<string>(frontStill));
            fFront.Muzzles[wKey] = isWalker ? new StudioPixelCoord(12, 5) : new StudioPixelCoord(8, 3);

            var fRear = new StudioSpriteFacingModel();
            fRear.Still.AddRange(frontStill);
            fRear.Moving.Add(new List<string>(frontMove));
            fRear.Moving.Add(new List<string>(frontStill));

            var fRight = new StudioSpriteFacingModel();
            fRight.Still.AddRange(sideStill);
            fRight.Moving.Add(new List<string>(sideMove));
            fRight.Moving.Add(new List<string>(sideStill));
            fRight.Muzzles[wKey] = isWalker ? new StudioPixelCoord(13, 4) : new StudioPixelCoord(15, 3);

            sheet.Facings["front"] = fFront;
            sheet.Facings["rear"] = fRear;
            sheet.Facings["right"] = fRight;
            sheet.Wreck.Add(new List<string>(wreck));
            return sheet;
        }

        private static void AddDefaultPalette(List<StudioSpritePaletteEntry> palette)
        {
            palette.Add(new StudioSpritePaletteEntry { Glyph = 'd', Material = "team-dark" });
            palette.Add(new StudioSpritePaletteEntry { Glyph = 't', Material = "team" });
            palette.Add(new StudioSpritePaletteEntry { Glyph = 'l', Material = "team-light" });
            palette.Add(new StudioSpritePaletteEntry { Glyph = 'k', Material = "black" });
            palette.Add(new StudioSpritePaletteEntry { Glyph = 's', Material = "steel-dark" });
            palette.Add(new StudioSpritePaletteEntry { Glyph = 'm', Material = "steel" });
            palette.Add(new StudioSpritePaletteEntry { Glyph = 'h', Material = "steel-light" });
            palette.Add(new StudioSpritePaletteEntry { Glyph = 'p', Material = "pale" });
            palette.Add(new StudioSpritePaletteEntry { Glyph = 'r', Material = "rubber" });
            palette.Add(new StudioSpritePaletteEntry { Glyph = 'u', Material = "rubber-light" });
            palette.Add(new StudioSpritePaletteEntry { Glyph = 'g', Material = "lamp" });
        }

        private static void FloodFillFrom(char[][] grid, int w, int h, int sx, int sy, char targetGlyph, char brush)
        {
            if (sx < 0 || sx >= w || sy < 0 || sy >= h || grid[sy][sx] != targetGlyph) return;
            var queue = new Queue<StudioPixelCoord>();
            queue.Enqueue(new StudioPixelCoord(sx, sy));
            grid[sy][sx] = brush;
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                int[] dxs = { -1, 1, 0, 0 };
                int[] dys = { 0, 0, -1, 1 };
                for (int i = 0; i < 4; i++)
                {
                    int nx = cur.X + dxs[i];
                    int ny = cur.Y + dys[i];
                    if (nx >= 0 && nx < w && ny >= 0 && ny < h && grid[ny][nx] == targetGlyph)
                    {
                        grid[ny][nx] = brush;
                        queue.Enqueue(new StudioPixelCoord(nx, ny));
                    }
                }
            }
        }

        private static int SanitizeFrameInPlace(List<string> rows, int w, int h, HashSet<char> palKeys)
        {
            int fixes = rows.Count != h ? 1 : 0;
            var next = new List<string>(h);
            for (int y = 0; y < h; y++)
            {
                string src = y < rows.Count ? rows[y] : string.Empty;
                bool dirty = y >= rows.Count || src.Length != w;
                char[] chars = new char[w];
                for (int x = 0; x < w; x++)
                {
                    char c = x < src.Length ? src[x] : '.';
                    if (c != '.' && !palKeys.Contains(c))
                    {
                        c = '.';
                        dirty = true;
                    }
                    chars[x] = c;
                }
                if (dirty) fixes++;
                next.Add(new string(chars));
            }
            rows.Clear();
            rows.AddRange(next);
            return fixes;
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
                copy.Muzzles[kv.Key] = mirror
                    ? new StudioPixelCoord(Math.Max(0, Math.Min(width - 1, width - 1 - kv.Value.X)), kv.Value.Y)
                    : kv.Value;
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
            var badChars = new HashSet<char>();
            for (int y = 0; y < rows.Count; y++)
            {
                if (rows[y].Length != w)
                    issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"{label} row {y} is {rows[y].Length} wide, expected {w}." });
                for (int x = 0; x < rows[y].Length; x++)
                {
                    char c = rows[y][x];
                    if (c != '.' && !palKeys.Contains(c))
                        badChars.Add(c);
                }
            }
            if (badChars.Count > 0)
            {
                var sorted = new List<string>();
                foreach (char bc in badChars) sorted.Add(bc.ToString());
                sorted.Sort(StringComparer.Ordinal);
                issues.Add(new StudioSpriteValidationIssue { IsError = true, Message = $"{label} uses unmapped palette glyph(s): {string.Join(", ", sorted)}." });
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

        private static readonly Dictionary<string, int> MaterialLuma = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["black"] = 22,
            ["rubber"] = 49,
            ["team-dark"] = 71,
            ["steel-dark"] = 79,
            ["rubber-light"] = 80,
            ["team"] = 122,
            ["steel"] = 137,
            ["team-light"] = 188,
            ["steel-light"] = 197,
            ["lamp"] = 212,
            ["pale"] = 243,
        };

        private static bool IsTeamMaterial(string mat)
        {
            return mat == "team-dark" || mat == "team" || mat == "team-light";
        }

        public static StudioSpriteContrastReport AnalyzeContrast(StudioSpriteSheetModel sheet)
        {
            var rep = new StudioSpriteContrastReport();
            if (sheet == null || sheet.Facings.Count == 0)
            {
                rep.Warnings.Add("No front still frame authored.");
                return rep;
            }
            if (!sheet.Facings.TryGetValue("front", out var front))
            {
                foreach (var any in sheet.Facings.Values) { front = any; break; }
            }
            if (front == null || front.Still.Count == 0)
            {
                rep.Warnings.Add("No front still frame authored.");
                return rep;
            }

            var matByGlyph = new Dictionary<char, string>();
            for (int i = 0; i < sheet.Palette.Count; i++)
                matByGlyph[sheet.Palette[i].Glyph] = sheet.Palette[i].Material;

            int filled = 0;
            int teamPixels = 0;
            int minL = 255;
            int maxL = 0;
            bool hasDark = false;
            bool hasLight = false;

            for (int y = 0; y < front.Still.Count; y++)
            {
                string row = front.Still[y] ?? string.Empty;
                for (int x = 0; x < row.Length; x++)
                {
                    char c = row[x];
                    if (c == '.') continue;
                    if (!matByGlyph.TryGetValue(c, out string mat)) continue;
                    if (!MaterialLuma.TryGetValue(mat, out int lum)) continue;
                    filled++;
                    if (lum < minL) minL = lum;
                    if (lum > maxL) maxL = lum;
                    if (lum <= 75) hasDark = true;
                    if (lum >= 185) hasLight = true;
                    if (IsTeamMaterial(mat)) teamPixels++;
                }
            }

            if (filled == 0)
            {
                rep.Warnings.Add("Front still frame has zero painted pixels.");
                return rep;
            }

            int span = Math.Max(0, maxL - minL);
            int teamPct = (int)Math.Round((teamPixels / (double)filled) * 100.0, MidpointRounding.AwayFromZero);
            int score = 100;
            if (!hasDark) { score -= 30; rep.Warnings.Add("Missing dark outline material."); }
            if (!hasLight) { score -= 25; rep.Warnings.Add("Missing highlight material."); }
            if (teamPct < 10) { score -= 20; rep.Warnings.Add($"Low faction color coverage ({teamPct}%)."); }
            if (span < 100) { score -= 25; rep.Warnings.Add($"Narrow luminance span ({span})."); }
            else if (span < 140) { score -= 10; rep.Warnings.Add($"Moderate luminance span ({span})."); }

            rep.FilledPixels = filled;
            rep.MinLuma = minL;
            rep.MaxLuma = maxL;
            rep.LuminanceSpan = span;
            rep.HasDarkOutline = hasDark;
            rep.HasHighlight = hasLight;
            rep.TeamPixelPct = teamPct;
            rep.ContrastScore = Math.Max(0, score);
            return rep;
        }

        public static int EnhanceContrast(StudioSpriteSheetModel sheet)
        {
            if (sheet == null) return 0;
            var used = UnknownGlyphs(sheet);
            for (int i = 0; i < sheet.Palette.Count; i++) used.Add(sheet.Palette[i].Glyph);

            char EnsureMaterial(Func<string, bool> pred, char pref, string fallbackMat)
            {
                for (int i = 0; i < sheet.Palette.Count; i++)
                {
                    if (pred(sheet.Palette[i].Material)) return sheet.Palette[i].Glyph;
                }
                char g = pref;
                if (used.Contains(g))
                {
                    const string cands = "kltdhsmrupgabcxyz";
                    for (int i = 0; i < cands.Length; i++)
                    {
                        if (!used.Contains(cands[i])) { g = cands[i]; break; }
                    }
                }
                used.Add(g);
                sheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = g, Material = fallbackMat });
                return g;
            }

            char darkGlyph = EnsureMaterial(m => MaterialLuma.TryGetValue(m, out int l) && l <= 75, 'k', "black");
            char lightGlyph = EnsureMaterial(m => MaterialLuma.TryGetValue(m, out int l) && l >= 185, 'l', "team-light");
            char teamGlyph = EnsureMaterial(IsTeamMaterial, 't', "team");

            var matByGlyph = new Dictionary<char, string>();
            for (int i = 0; i < sheet.Palette.Count; i++)
                matByGlyph[sheet.Palette[i].Glyph] = sheet.Palette[i].Material;

            int modified = 0;

            void EnhanceFrame(List<string> rows)
            {
                ResizeRowsInPlace(rows, sheet.Width, sheet.Height);
                char[][] grid = new char[sheet.Height][];
                for (int y = 0; y < sheet.Height; y++) grid[y] = rows[y].ToCharArray();

                var filled = new List<(int x, int y)>();
                bool hasDark = false;
                bool hasLight = false;
                int teamCount = 0;

                for (int y = 0; y < sheet.Height; y++)
                {
                    for (int x = 0; x < sheet.Width; x++)
                    {
                        char c = grid[y][x];
                        if (c == '.') continue;
                        if (!matByGlyph.TryGetValue(c, out string mat)) continue;
                        if (!MaterialLuma.TryGetValue(mat, out int lum)) continue;
                        filled.Add((x, y));
                        if (lum <= 75) hasDark = true;
                        if (lum >= 185) hasLight = true;
                        if (IsTeamMaterial(mat)) teamCount++;
                    }
                }
                if (filled.Count == 0) return;

                var border = new List<(int x, int y)>();
                var interior = new List<(int x, int y)>();
                for (int i = 0; i < filled.Count; i++)
                {
                    var (x, y) = filled[i];
                    bool isEdge =
                        x == 0 || x == sheet.Width - 1 || y == 0 || y == sheet.Height - 1 ||
                        grid[y - 1][x] == '.' || grid[y + 1][x] == '.' ||
                        grid[y][x - 1] == '.' || grid[y][x + 1] == '.';
                    if (isEdge) border.Add((x, y));
                    else interior.Add((x, y));
                }

                if (!hasDark)
                {
                    if (interior.Count > 0)
                    {
                        for (int i = 0; i < border.Count; i++)
                        {
                            var (x, y) = border[i];
                            if (grid[y][x] != darkGlyph) { grid[y][x] = darkGlyph; modified++; }
                        }
                    }
                    else
                    {
                        int maxY = filled[filled.Count - 1].y;
                        for (int i = 0; i < filled.Count; i++)
                        {
                            var (x, y) = filled[i];
                            if (y == maxY && grid[y][x] != darkGlyph) { grid[y][x] = darkGlyph; modified++; }
                        }
                    }
                }

                if (!hasLight)
                {
                    var cands = interior.Count > 0 ? interior : filled.FindAll(p => grid[p.y][p.x] != darkGlyph);
                    if (cands.Count == 0) cands = filled;
                    int lim = Math.Min(2, cands.Count);
                    for (int i = 0; i < lim; i++)
                    {
                        var (x, y) = cands[i];
                        if (grid[y][x] != lightGlyph) { grid[y][x] = lightGlyph; modified++; }
                    }
                }

                bool needTeam = (int)Math.Round((teamCount / (double)filled.Count) * 100.0, MidpointRounding.AwayFromZero) < 10;
                if (needTeam)
                {
                    int paintedTeam = 0;
                    for (int i = 0; i < interior.Count; i++)
                    {
                        var (x, y) = interior[i];
                        char cur = grid[y][x];
                        if (cur != darkGlyph && cur != lightGlyph && cur != teamGlyph)
                        {
                            grid[y][x] = teamGlyph;
                            modified++;
                            paintedTeam++;
                        }
                    }
                    if (paintedTeam == 0)
                    {
                        for (int i = 0; i < filled.Count; i++)
                        {
                            var (x, y) = filled[i];
                            char cur = grid[y][x];
                            if (cur != darkGlyph && cur != lightGlyph && cur != teamGlyph)
                            {
                                grid[y][x] = teamGlyph;
                                modified++;
                                break;
                            }
                        }
                    }
                }

                for (int y = 0; y < sheet.Height; y++) rows[y] = new string(grid[y]);
            }

            for (int fIdx = 0; fIdx < AllFacings.Length; fIdx++)
            {
                if (!sheet.Facings.TryGetValue(AllFacings[fIdx], out var f)) continue;
                EnhanceFrame(f.Still);
                for (int m = 0; m < f.Moving.Count; m++) EnhanceFrame(f.Moving[m]);
            }

            return modified;
        }

        public sealed class StudioSpriteFacingConsistencyRow
        {
            public string Facing = string.Empty;
            public int FilledPixels;
            public int MovingFrameCount;
            public int AnimatedPixelDelta;
            public int MuzzleCount;
        }

        public sealed class StudioSpriteConsistencyFinding
        {
            public string Code = string.Empty;
            public string Facing = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioSpriteFacingConsistencyReport
        {
            public int AuthoredFacingCount;
            public bool HasAllEightFacings;
            public bool HasWreckFrames;
            public int FrontFilledPixels;
            public int MinFacingPixels;
            public int MaxFacingPixels;
            public int ScaleDriftPct;
            public int TotalMuzzleCount;
            public readonly List<string> StaticAnimationFacings = new List<string>();
            public int ConsistencyScore = 100;
            public readonly List<StudioSpriteFacingConsistencyRow> Facings = new List<StudioSpriteFacingConsistencyRow>();
            public readonly List<StudioSpriteConsistencyFinding> Findings = new List<StudioSpriteConsistencyFinding>();
        }

        /// <summary>What each livery paints a material of the stock sheet with. A material that it leaves alone is not listed.</summary>
        private static readonly Dictionary<string, Dictionary<string, string>> LiveryPaint = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
        {
            ["standard_hull"] = new Dictionary<string, string>(),
            ["faction_parade"] = new Dictionary<string, string>
            {
                ["steel-dark"] = "team-dark", ["steel"] = "team", ["steel-light"] = "team-light", ["rubber-light"] = "pale",
            },
            ["gunmetal_stealth"] = new Dictionary<string, string>
            {
                ["team-light"] = "steel", ["team"] = "steel-dark", ["steel-light"] = "steel", ["pale"] = "steel", ["rubber-light"] = "rubber",
            },
            ["high_vis_industrial"] = new Dictionary<string, string>
            {
                ["team-dark"] = "team", ["team"] = "team-light", ["steel-dark"] = "steel", ["steel"] = "steel-light",
                ["steel-light"] = "pale", ["rubber"] = "rubber-light",
            },
        };

        /// <summary>
        /// Paint the palette in a livery. An entry of the stock sheet, in whatever livery it wears, is
        /// painted from its stock material. An entry of the author's own is painted from what it is now,
        /// once: a second press changes nothing.
        /// </summary>
        public static IEnumerable<string> LiveryIds => LiveryPaint.Keys;

        public static int ApplyMaterialLivery(StudioSpriteSheetModel sheet, string schemeId)
        {
            if (sheet == null || !LiveryPaint.TryGetValue((schemeId ?? string.Empty).Trim(), out var paint)) return 0;
            var stockPalette = new List<StudioSpritePaletteEntry>();
            AddDefaultPalette(stockPalette);
            string Painted(Dictionary<string, string> with, string mat) => with.TryGetValue(mat, out string next) ? next : mat;
            string Remap(char glyph, string mat)
            {
                string stock = stockPalette.Find(e => e.Glyph == glyph)?.Material;
                if (stock != null)
                    foreach (var worn in LiveryPaint.Values)
                        if (Painted(worn, stock) == mat) return Painted(paint, stock);
                return paint.ContainsValue(mat) ? mat : Painted(paint, mat);
            }

            int changed = 0;
            for (int i = 0; i < sheet.Palette.Count; i++)
            {
                var entry = sheet.Palette[i];
                string mat = entry.Material;
                // Painting an entry of the author's own can make it look like a stock one, so it is painted again.
                string nextMat = Remap(entry.Glyph, Remap(entry.Glyph, mat));
                if (!string.Equals(nextMat, mat, StringComparison.Ordinal))
                {
                    entry.Material = nextMat;
                    changed++;
                }
            }
            return changed;
        }

        private static int CountNonEmptyPixels(List<string> rows)
        {
            if (rows == null) return 0;
            int n = 0;
            for (int y = 0; y < rows.Count; y++)
            {
                string row = rows[y] ?? string.Empty;
                for (int x = 0; x < row.Length; x++)
                    if (row[x] != '.') n++;
            }
            return n;
        }

        private static int DiffFramePixels(List<string> a, List<string> b, int width, int height)
        {
            int diff = 0;
            for (int y = 0; y < height; y++)
            {
                string ra = a != null && y < a.Count ? (a[y] ?? string.Empty) : string.Empty;
                string rb = b != null && y < b.Count ? (b[y] ?? string.Empty) : string.Empty;
                for (int x = 0; x < width; x++)
                {
                    char ca = x < ra.Length ? ra[x] : '.';
                    char cb = x < rb.Length ? rb[x] : '.';
                    if (ca != cb) diff++;
                }
            }
            return diff;
        }

        public static StudioSpriteFacingConsistencyReport AuditFacingConsistency(StudioSpriteSheetModel sheet)
        {
            var rep = new StudioSpriteFacingConsistencyReport();
            if (sheet == null) return rep;

            bool hasFacingWreck = false;
            int minPx = int.MaxValue;
            int maxPx = 0;
            bool hasFront = sheet.Facings.ContainsKey("front");

            for (int i = 0; i < AllFacings.Length; i++)
            {
                string fName = AllFacings[i];
                if (!sheet.Facings.TryGetValue(fName, out var f)) continue;
                int filled = CountNonEmptyPixels(f.Still);
                if (fName == "front" || (!hasFront && rep.FrontFilledPixels == 0))
                    rep.FrontFilledPixels = filled;
                if (filled < minPx) minPx = filled;
                if (filled > maxPx) maxPx = filled;
                if (f.Wreck != null && f.Wreck.Count > 0) hasFacingWreck = true;

                int maxDelta = 0;
                for (int m = 0; m < f.Moving.Count; m++)
                {
                    int d = DiffFramePixels(f.Still, f.Moving[m], sheet.Width, sheet.Height);
                    if (d > maxDelta) maxDelta = d;
                }
                if (f.Moving.Count > 0 && maxDelta == 0)
                    rep.StaticAnimationFacings.Add(fName);

                int muzzles = f.Muzzles.Count;
                rep.TotalMuzzleCount += muzzles;
                rep.Facings.Add(new StudioSpriteFacingConsistencyRow
                {
                    Facing = fName,
                    FilledPixels = filled,
                    MovingFrameCount = f.Moving.Count,
                    AnimatedPixelDelta = maxDelta,
                    MuzzleCount = muzzles,
                });
            }

            rep.AuthoredFacingCount = rep.Facings.Count;
            rep.HasAllEightFacings = rep.AuthoredFacingCount == AllFacings.Length;
            rep.HasWreckFrames = sheet.Wreck.Count > 0 || hasFacingWreck;
            rep.MinFacingPixels = rep.AuthoredFacingCount > 0 ? minPx : 0;
            rep.MaxFacingPixels = maxPx;
            rep.ScaleDriftPct = rep.FrontFilledPixels > 0
                ? (int)Math.Round(((maxPx - rep.MinFacingPixels) / (double)rep.FrontFilledPixels) * 100.0, MidpointRounding.AwayFromZero)
                : 0;

            int score = 100;
            if (!rep.HasAllEightFacings)
            {
                score -= 15;
                rep.Findings.Add(new StudioSpriteConsistencyFinding
                {
                    Code = "INCOMPLETE_8_FACINGS",
                    Message = $"Only {rep.AuthoredFacingCount}/8 directional facings authored; upgrade to 8-way facings for smooth rotation.",
                });
            }
            if (!rep.HasWreckFrames)
            {
                score -= 15;
                rep.Findings.Add(new StudioSpriteConsistencyFinding
                {
                    Code = "MISSING_WRECK_FRAME",
                    Message = "No wreck sprite frame authored for destroyed-hull rendering.",
                });
            }
            int staticPen = 0;
            for (int i = 0; i < rep.StaticAnimationFacings.Count; i++)
            {
                staticPen = Math.Min(30, staticPen + 10);
                rep.Findings.Add(new StudioSpriteConsistencyFinding
                {
                    Code = "STATIC_MOVING_ANIMATION",
                    Facing = rep.StaticAnimationFacings[i],
                    Message = $"Facing '{rep.StaticAnimationFacings[i]}' moving frames are identical to still (0 animated pixels).",
                });
            }
            score -= staticPen;
            if (rep.ScaleDriftPct > 60)
            {
                score -= 15;
                rep.Findings.Add(new StudioSpriteConsistencyFinding
                {
                    Code = "SILHOUETTE_SCALE_DRIFT",
                    Message = $"Facing silhouette area varies by {rep.ScaleDriftPct}% ({rep.MinFacingPixels}..{rep.MaxFacingPixels} px vs {rep.FrontFilledPixels} px front).",
                });
            }
            if (rep.TotalMuzzleCount == 0)
            {
                score -= 10;
                rep.Findings.Add(new StudioSpriteConsistencyFinding
                {
                    Code = "MISSING_MUZZLE_ANCHORS",
                    Message = "No weapon muzzle anchors pinned on any facing.",
                });
            }

            rep.ConsistencyScore = Math.Max(0, score);
            return rep;
        }

        public static int AutoAnimateStaticFacings(StudioSpriteSheetModel sheet, out int animatedFacingsCount)
        {
            animatedFacingsCount = 0;
            if (sheet == null) return 0;

            char rubberG = '\0', rubberLightG = '\0', lampG = '\0', paleG = '\0';
            for (int i = 0; i < sheet.Palette.Count; i++)
            {
                var e = sheet.Palette[i];
                if (e.Material == "rubber" && rubberG == '\0') rubberG = e.Glyph;
                else if (e.Material == "rubber-light" && rubberLightG == '\0') rubberLightG = e.Glyph;
                else if (e.Material == "lamp" && lampG == '\0') lampG = e.Glyph;
                else if (e.Material == "pale" && paleG == '\0') paleG = e.Glyph;
            }

            int totalModified = 0;
            for (int i = 0; i < AllFacings.Length; i++)
            {
                string fName = AllFacings[i];
                if (!sheet.Facings.TryGetValue(fName, out var f) || f.Moving.Count == 0) continue;
                int maxDelta = 0;
                for (int m = 0; m < f.Moving.Count; m++)
                {
                    int d = DiffFramePixels(f.Still, f.Moving[m], sheet.Width, sheet.Height);
                    if (d > maxDelta) maxDelta = d;
                }
                if (maxDelta > 0) continue;

                var baseRows = new List<string>(f.Still);
                ResizeRowsInPlace(baseRows, sheet.Width, sheet.Height);
                char[][] grid = new char[sheet.Height][];
                for (int y = 0; y < sheet.Height; y++) grid[y] = baseRows[y].ToCharArray();

                int changed = 0;
                for (int y = 0; y < sheet.Height; y++)
                {
                    for (int x = 0; x < sheet.Width; x++)
                    {
                        char ch = grid[y][x];
                        if (rubberG != '\0' && rubberLightG != '\0' && ch == rubberG) { grid[y][x] = rubberLightG; changed++; }
                        else if (rubberG != '\0' && rubberLightG != '\0' && ch == rubberLightG) { grid[y][x] = rubberG; changed++; }
                        else if (lampG != '\0' && paleG != '\0' && ch == lampG) { grid[y][x] = paleG; changed++; }
                        else if (lampG != '\0' && paleG != '\0' && ch == paleG) { grid[y][x] = lampG; changed++; }
                    }
                }

                if (changed == 0 && sheet.Width > 1)
                {
                    for (int y = sheet.Height - 1; y >= 0; y--)
                    {
                        bool hasPainted = false;
                        for (int x = 0; x < sheet.Width; x++) if (grid[y][x] != '.') { hasPainted = true; break; }
                        if (!hasPainted) continue;
                        char last = grid[y][sheet.Width - 1];
                        for (int x = sheet.Width - 1; x > 0; x--) grid[y][x] = grid[y][x - 1];
                        grid[y][0] = last;
                        var nextRows = new List<string>(sheet.Height);
                        for (int r = 0; r < sheet.Height; r++) nextRows.Add(new string(grid[r]));
                        changed = DiffFramePixels(baseRows, nextRows, sheet.Width, sheet.Height);
                        break;
                    }
                }

                if (changed > 0)
                {
                    var outRows = new List<string>(sheet.Height);
                    for (int r = 0; r < sheet.Height; r++) outRows.Add(new string(grid[r]));
                    f.Moving[0] = outRows;
                    animatedFacingsCount++;
                    totalModified += changed;
                }
            }
            return totalModified;
        }
    }
}
